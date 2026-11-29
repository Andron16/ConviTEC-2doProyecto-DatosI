using System; //Action
using RabbitMQ.Client; //ConnectionFactory, IConnection, IModel, ExchangeType
using System.Text; //Encoding
using System.Text.Json; //JsonSerializer
using System.Threading; //Thread, Monitor
using RabbitMQ.Client.Events; //EventingBasicConsumer
using ConviTEC.Estructuras; //Cola y listaEnlazada


namespace ConviTEC.Mensajeria;

public class ClienteMensajeria //conexión de esta sede con el intermediario de mensajes (RabbitMQ)
{
    private const string Intercambio = "convitec"; //directo: routing key = código de la sede destino
    private const string IntercambioTodos = "convitec.todos"; //fanout: llega a todas las sedes

    private readonly string _host;
    private readonly string _usuario;
    private readonly string _clave;
    private readonly string _codigoSede; //ej. "ALA"
    private string NombreCola => "sede." + _codigoSede;
    private readonly object _candadoCanal = new object(); //IModel no es seguro en paralelo
    private IConnection _conexion;
    private IModel _canal;
    private volatile bool _conectado;
    private bool _activo; //false al cerrar: el hilo de trabajo termina
    private readonly Cola<Mensaje> _entrantes = new Cola<Mensaje>(); //mensajes pendientes de procesar
    private readonly object _candadoEntrantes = new object();
    private Thread _trabajador;
    private readonly ListaEnlazada<Espera> _esperas = new ListaEnlazada<Espera>(); //respuestas que esta sede espera
    private readonly object _candadoEsperas = new object();
    public ClienteMensajeria(string host, string usuario, string clave, string codigoSede)
    {
        _host = host;
        _usuario = usuario;
        _clave = clave;
        _codigoSede = codigoSede;
    }

    public bool Conectado => _conectado;
    public Action<Mensaje> AlRecibir { get; set; } //lo asigna D: qué hacer con cada mensaje que llega (excepto las respuestas que se están esperando)

    public bool Conectar() //abre la conexión y declara intercambios y cola; false si falla (nunca lanza)
    {
        try
        {
            ConnectionFactory fabrica = new ConnectionFactory { HostName = _host, UserName = _usuario, Password = _clave };
            _conexion = fabrica.CreateConnection();
            _conexion.ConnectionShutdown += (s, e) => _conectado = false;
            _canal = _conexion.CreateModel();

            _canal.ExchangeDeclare(Intercambio, ExchangeType.Direct, true);
            _canal.ExchangeDeclare(IntercambioTodos, ExchangeType.Fanout, true);
            _canal.QueueDeclare(NombreCola, true, false, false, null);
            _canal.QueueBind(NombreCola, Intercambio, _codigoSede);
            _canal.QueueBind(NombreCola, IntercambioTodos, "");

            EventingBasicConsumer consumidor = new EventingBasicConsumer(_canal);
            consumidor.Received += (s, ea) => AlLlegar(ea.Body.ToArray()); //ea.Body es byte[] en la versión 6
            _canal.BasicConsume(NombreCola, true, consumidor); //autoAck: se da por recibido al llegar

            _activo = true;
            _conectado = true;
            _trabajador = new Thread(BucleProcesamiento) { IsBackground = true };
            _trabajador.Start();
            return true;
        }
        catch (Exception e)
        {
            Console.WriteLine($"[aviso] No se pudo conectar a RabbitMQ en {_host}: {e.Message}");
            _conectado = false;
            return false;
        }
    }
    public void Enviar(Mensaje mensaje) => Publicar(Intercambio, mensaje == null ? null : mensaje.SedeDestino, mensaje); //a la cola de la sede destino

    public void Difundir(Mensaje mensaje) => Publicar(IntercambioTodos, "", mensaje); //a todas las sedes

    private void Publicar(string intercambio, string claveRuta, Mensaje mensaje) //serializa a JSON y publica
    {
        if (!_conectado || mensaje == null || claveRuta == null) return; //sin conexión o sin destino: no se envía
        try
        {
            byte[] cuerpo = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(mensaje));
            lock (_candadoCanal) { _canal.BasicPublish(intercambio, claveRuta, false, null, cuerpo); }
        }
        catch (Exception e) { Console.WriteLine($"[aviso] No se pudo enviar {mensaje.Tipo}: {e.Message}"); }
    }
    private void AlLlegar(byte[] cuerpo)
{
    Mensaje mensaje;
    try { mensaje = JsonSerializer.Deserialize<Mensaje>(Encoding.UTF8.GetString(cuerpo)); }
    catch (Exception e)
    {
        Console.WriteLine($"[aviso] Mensaje ilegible descartado: {e.Message}");
        return;
    }
    if (mensaje == null || mensaje.SedeOrigen == _codigoSede) return;
    if (mensaje.SedeDestino != null && mensaje.SedeDestino != _codigoSede) return;

    if (mensaje.RespuestaA != null) //las respuestas nunca llegan a AlRecibir
    {
        EntregarRespuesta(mensaje);
        return;
    }

    lock (_candadoEntrantes) { _entrantes.Encolar(mensaje); Monitor.Pulse(_candadoEntrantes); }
}

    private void BucleProcesamiento() //hilo de trabajo: entrega cada mensaje a AlRecibir
    {
        while (true)
        {
            Mensaje mensaje;
            lock (_candadoEntrantes)
            {
                while (_entrantes.EstaVacia && _activo) Monitor.Wait(_candadoEntrantes);
                if (!_activo) return;
                mensaje = _entrantes.Desencolar();
            }

            try
            {
                if (AlRecibir != null) AlRecibir(mensaje);
            }
            catch (Exception e) { Console.WriteLine($"[aviso] Error al procesar {mensaje.Tipo}: {e.Message}"); }
        }
    }
    public Mensaje EnviarYEsperar(Mensaje mensaje, int milisegundos) //envía y espera la respuesta; null si no llega a tiempo
    {
        if (!_conectado || mensaje == null) return null;

        Espera espera = new Espera(mensaje.Id);
        lock (_candadoEsperas) { _esperas.Agregar(espera); } //se registra ANTES de enviar
        try
        {
            Enviar(mensaje);
            espera.Evento.Wait(milisegundos); //bloquea hasta la respuesta o hasta agotar el tiempo
            return espera.Respuesta;
        }
        finally
        {
            lock (_candadoEsperas)
            {
                int indice = _esperas.IndiceDe(e => e == espera);
                if (indice != -1) _esperas.EliminarEn(indice);
            }
        }
    }

    private void EntregarRespuesta(Mensaje respuesta) //despierta a quien esperaba; si nadie espera, se descarta
    {
        lock (_candadoEsperas)
        {
            Espera espera = _esperas.Buscar(e => e.IdMensaje == respuesta.RespuestaA);
            if (espera == null) return;
            espera.Respuesta = respuesta;
            espera.Evento.Set();
        }
    }

    private class Espera //una respuesta esperada, identificada por el Id del mensaje enviado
    {
        public string IdMensaje { get; }
        public Mensaje Respuesta { get; set; }
        public ManualResetEventSlim Evento { get; } = new ManualResetEventSlim(false);

        public Espera(string idMensaje) { IdMensaje = idMensaje; }
    } //envía y espera la respuesta (RespuestaA == mensaje.Id); null si no llega a tiempo
    public void Cerrar() //cierre simple; se mejora en el commit 3
    {
        lock (_candadoEntrantes) { _activo = false; Monitor.PulseAll(_candadoEntrantes); }
        _conectado = false;
        try
        {
            if (_canal != null && _canal.IsOpen) _canal.Close();
            if (_conexion != null && _conexion.IsOpen) _conexion.Close();
        }
        catch (Exception e) { Console.WriteLine($"[aviso] Error al cerrar RabbitMQ: {e.Message}"); }
    }
}