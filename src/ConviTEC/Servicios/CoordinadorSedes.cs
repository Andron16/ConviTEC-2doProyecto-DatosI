using ConviTEC.Mensajeria; //ClienteMensajeria, Mensaje
using System; //Console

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
                default: break; //los demás tipos se agregan en el commit 6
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
        motivo = "La sede no respondió."; //temporal: se comporta como sede sin respuesta
        return false;
    }
    public void ConfirmarRemoto(string sede, string pedidoId) { } //la otra sede descuenta lo reservado
    public void LiberarRemoto(string sede, string pedidoId) { } //la otra sede devuelve lo reservado

    // Avisos a todas las sedes
    public void AnunciarExistencia(string codigo, int cantidad) { } //difunde InventarioActualizado con la existencia local nueva
    public void SolicitarInventarios() { } //al arrancar: pide a las demás sedes sus existencias
}