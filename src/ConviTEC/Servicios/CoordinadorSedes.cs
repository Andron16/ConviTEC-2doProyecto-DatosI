using ConviTEC.Mensajeria; //ClienteMensajeria, Mensaje
using System; //Console
using ConviTEC.Modelos; //ProductoLocal

namespace ConviTEC.Servicios;

public class CoordinadorSedes //protocolo entre sedes: atiende mensajes que llegan y hace solicitudes a otras sedes
{
    private const int TiempoEsperaMs = 3000; //si no responde en este tiempo, se considera caída

    private string _codigoSede;
    private ClienteMensajeria _mensajeria;
    private ServicioInventario _inventario;
    public CoordinadorSedes(string codigoSede, ClienteMensajeria mensajeria, ServicioInventario inventario)
    {
        _codigoSede = codigoSede;
        _mensajeria = mensajeria;
        _inventario = inventario;
    } //solo guarda las dependencias (lo implementa C)

    public void Procesar(Mensaje mensaje)
    {
        if (mensaje == null) return;
        lock (Sincronizacion.Candado)
        {
            switch (mensaje.Tipo)
            {
                case TipoMensaje.SolicitudReserva: AtenderReserva(mensaje); break;
                case TipoMensaje.Confirmar: _inventario.Confirmar(mensaje.PedidoId); break;
                case TipoMensaje.Liberar: _inventario.Liberar(mensaje.PedidoId); break;
                case TipoMensaje.InventarioActualizado: _inventario.ActualizarCopiaGlobal(mensaje.SedeOrigen, mensaje.Codigo, mensaje.Cantidad); break;
                case TipoMensaje.SolicitudInventario: EnviarInventario(mensaje.SedeOrigen); break;
                default: break; //RespuestaReserva solo llega como respuesta esperada
            }
        }
    } //se asigna a mensajeria.AlRecibir: atiende SolicitudReserva, Confirmar, Liberar, InventarioActualizado y SolicitudInventario
    private void AtenderReserva(Mensaje solicitud) //aparta en el inventario local y responde a quien pidió
    {
        bool aceptado = _inventario.Reservar(solicitud.PedidoId, solicitud.Codigo, solicitud.Cantidad);
        _mensajeria.Enviar(new Mensaje
        {
            Tipo = TipoMensaje.RespuestaReserva,
            RespuestaA = solicitud.Id,
            SedeOrigen = _codigoSede,
            SedeDestino = solicitud.SedeOrigen,
            PedidoId = solicitud.PedidoId,
            Codigo = solicitud.Codigo,
            Cantidad = solicitud.Cantidad,
            Aceptado = aceptado,
            Texto = aceptado ? null : "La sede " + _codigoSede + " no tiene unidades suficientes."
        });
    }
    // Solicitudes de esta sede hacia otra
    public bool ReservarRemoto(string sede, string pedidoId, string codigo, int cantidad, out string motivo) //true si la otra sede apartó las unidades
    {
        Mensaje respuesta = _mensajeria.EnviarYEsperar(new Mensaje
        {
            Tipo = TipoMensaje.SolicitudReserva,
            SedeOrigen = _codigoSede,
            SedeDestino = sede,
            PedidoId = pedidoId,
            Codigo = codigo,
            Cantidad = cantidad
        }, TiempoEsperaMs);

        if (respuesta == null)
        {
            motivo = "La sede " + sede + " no respondió.";
            return false;
        }
        if (!respuesta.Aceptado)
        {
            motivo = respuesta.Texto ?? "La sede rechazó la reserva.";
            return false;
        }
        motivo = null;
        return true;
    }
    public void ConfirmarRemoto(string sede, string pedidoId) //la otra sede descuenta lo reservado
    {
        _mensajeria.Enviar(new Mensaje { Tipo = TipoMensaje.Confirmar, SedeOrigen = _codigoSede, SedeDestino = sede, PedidoId = pedidoId });
    }

    public void LiberarRemoto(string sede, string pedidoId) //la otra sede devuelve lo reservado
    {
        _mensajeria.Enviar(new Mensaje { Tipo = TipoMensaje.Liberar, SedeOrigen = _codigoSede, SedeDestino = sede, PedidoId = pedidoId });
    }
    // Avisos a todas las sedes
    public void AnunciarExistencia(string codigo, int cantidad) //difunde la existencia local nueva
    {
        _mensajeria.Difundir(new Mensaje { Tipo = TipoMensaje.InventarioActualizado, SedeOrigen = _codigoSede, Codigo = codigo, Cantidad = cantidad });
    }
    public void SolicitarInventarios() //al arrancar: pide a las demás sedes sus existencias
    {
        _mensajeria.Difundir(new Mensaje { Tipo = TipoMensaje.SolicitudInventario, SedeOrigen = _codigoSede });
    }
    private void EnviarInventario(string destino) //una InventarioActualizado por producto a quien lo pidió
    {
        ProductoLocal[] productos = _inventario.Inventario();
        for (int i = 0; i < productos.Length; i++)
        {
            _mensajeria.Enviar(new Mensaje
            {
                Tipo = TipoMensaje.InventarioActualizado,
                SedeOrigen = _codigoSede,
                SedeDestino = destino,
                Codigo = productos[i].Codigo,
                Cantidad = productos[i].Disponible
            });
        }
    }
}