using System; //Action
using RabbitMQ.Client; //ConnectionFactory, IConnection, IModel, ExchangeType
using System.Text; //Encoding
using System.Text.Json; //JsonSerializer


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
            _conexion.ConnectionShutdown += (s, e) => _conectado = false; //si RabbitMQ se cae, Conectado lo refleja
            _canal = _conexion.CreateModel();

            _canal.ExchangeDeclare(Intercambio, ExchangeType.Direct, true);
            _canal.ExchangeDeclare(IntercambioTodos, ExchangeType.Fanout, true);
            _canal.QueueDeclare(NombreCola, true, false, false, null); //durable: sobrevive si la sede está apagada
            _canal.QueueBind(NombreCola, Intercambio, _codigoSede);
            _canal.QueueBind(NombreCola, IntercambioTodos, "");

            _conectado = true;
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
    public Mensaje EnviarYEsperar(Mensaje mensaje, int milisegundos) => null; //envía y espera la respuesta (RespuestaA == mensaje.Id); null si no llega a tiempo
    public void Cerrar() //cierre simple; se mejora en el commit 3
    {
        _conectado = false;
        try
        {
            if (_canal != null && _canal.IsOpen) _canal.Close();
            if (_conexion != null && _conexion.IsOpen) _conexion.Close();
        }
        catch (Exception e) { Console.WriteLine($"[aviso] Error al cerrar RabbitMQ: {e.Message}"); }
    }
}