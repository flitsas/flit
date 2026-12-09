namespace Flit.Comparendos.Api.Modulos.Comparendos.Seguimiento;

/// <summary>Lo que lee el PDF de seguimiento de un comparendo: la cabecera y las cuatro listas (las mismas de la pantalla).</summary>
public sealed record SeguimientoDatos(
    string Numero,
    string? Placa,
    DateOnly? FechaInfraccion,
    string? Organismo,
    string EstadoProceso,
    string? Empresa,
    IReadOnlyList<EventoLinea> Eventos,
    IReadOnlyList<CambioDeDato> Cambios,
    IReadOnlyList<CambioDeConductor> Conductores,
    IReadOnlyList<IntentoCambio> Intentos);

/// <summary>El comparendo tiene más eventos o cambios que el tope del PDF: se falla en vez de entregar un archivo parcial.</summary>
public sealed class SeguimientoDemasiadoGrandeException(string mensaje) : Exception(mensaje);
