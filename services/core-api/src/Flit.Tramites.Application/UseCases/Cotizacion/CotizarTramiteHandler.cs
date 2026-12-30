using System.Diagnostics;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Flit.Tramites.Domain.Tramites.Estados;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>La cotización o el motivo por el que no se guardó. Nunca los dos.</summary>
/// <param name="Error">De <see cref="CotizacionErrores"/>, o <see cref="CotizacionFueraDeRangoException.Codigo"/>.</param>
/// <param name="ReintentarEnSegundos">Solo con <see cref="CotizacionErrores.LimiteCotizaciones"/>.</param>
public sealed record CotizarTramiteResultado(QuoteDto? Cotizacion, string? Error = null, int? ReintentarEnSegundos = null);

/// <summary>
/// HU #15304 y #15305 — cotiza un trámite en borrador y deja el resultado como vigente. Recotizar es lo mismo: siempre
/// vuelve a consultar. Si algo falla, la vigente anterior no cambia.
/// </summary>
public sealed class CotizarTramiteHandler(
    IProcedureInstanceRepository tramites,
    IProcedureInstanceQuoteRepository cotizaciones,
    CotizacionInsumosResolver insumos,
    ICotizacionLimitador limitador,
    CotizacionOpciones opciones,
    TimeProvider reloj,
    ILogger<CotizarTramiteHandler> logger)
{
    /// <param name="vigenteEsperada">Id de la vigente que ve quien cotiza; null si no ve ninguna.</param>
    public async Task<CotizarTramiteResultado> HandleAsync(
        Guid tramiteId, Guid tenantId, Guid actorId, Guid? vigenteEsperada, CancellationToken ct)
    {
        var duracion = Stopwatch.StartNew();
        CotizarTramiteResultado resultado;
        try
        {
            resultado = await CotizarAsync(tramiteId, tenantId, actorId, vigenteEsperada, ct).ConfigureAwait(false);
        }
        catch (CotizacionFueraDeRangoException)
        {
            resultado = Rechazo(CotizacionFueraDeRangoException.Codigo);
        }
        catch (Exception ex)
        {
            // Pudo haber pagado consultas: queda quién la pidió. El mensaje no se registra (SF-12).
            var motivo = $"{(ct.IsCancellationRequested ? "cancelada" : "error_inesperado")}:{ex.GetType().Name}";
            CotizacionLog.Rechazada(logger, tramiteId, tenantId, actorId, motivo, duracion.ElapsedMilliseconds);
            throw;
        }

        if (resultado.Cotizacion is null)
        {
            CotizacionLog.Rechazada(logger, tramiteId, tenantId, actorId, resultado.Error!, duracion.ElapsedMilliseconds);
            return resultado;
        }

        var rubros = Resumen(resultado.Cotizacion);
        CotizacionLog.Guardada(logger, tramiteId, tenantId, actorId, rubros, duracion.ElapsedMilliseconds);
        return resultado;
    }

    private async Task<CotizarTramiteResultado> CotizarAsync(
        Guid tramiteId, Guid tenantId, Guid actorId, Guid? vigenteEsperada, CancellationToken ct)
    {
        var tramite = await tramites.GetByIdWithWizardGraphAsync(tramiteId, tenantId, ct).ConfigureAwait(false);
        var (solicitud, error) = CotizacionSolicitudTramite.Crear(tramite);
        if (solicitud is null)
            return Rechazo(error!);
        if (!opciones.Habilitada)
            return Rechazo(CotizacionErrores.CotizacionNoHabilitada);
        if (tramite!.Status != TramiteEstado.Borrador)
            return Rechazo(CotizacionErrores.CotizacionSoloBorrador);
        if (await cotizaciones.FindCurrentIdAsync(tramiteId, tenantId, ct).ConfigureAwait(false) != vigenteEsperada)
            return Rechazo(CotizacionErrores.ConflictoConcurrencia);
        if (CotizacionInsumosResolver.MotivoParaNoConsultar(solicitud) is { } motivo)
            return Rechazo(motivo);

        // Último paso antes de los proveedores, que cobran por consulta.
        var clave = $"tramite:{tramiteId}";
        using var cupo = limitador.Tomar(
            new CotizacionPedidoCupo(clave, clave, opciones.Limites.PorTramiteHora, actorId, solicitud.TenantId));
        if (cupo.Error is { } sinCupo)
            return new CotizarTramiteResultado(null, sinCupo, cupo.ReintentarEnSegundos);

        var resueltos = await insumos.ResolverAsync(solicitud, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        if (resueltos.Insumos is null)
            return Rechazo(resueltos.Error!);

        var nueva = CotizacionSnapshot.Crear(
            solicitud, resueltos.Insumos, CotizadorCompaniaCalculator.Calcular(resueltos.Insumos), actorId);
        var guardado = await cotizaciones.SaveAsync(
            nueva,
            vigenteEsperada,
            releido => CotizacionSolicitudTramite.Crear(releido).Solicitud is { } actual && actual.MismosDatosQue(solicitud),
            ct).ConfigureAwait(false);
        if (guardado != CotizacionGuardado.Guardada)
            return Rechazo(ErrorAlGuardar(guardado));

        // Se devuelve lo guardado: es lo mismo que verá el GET.
        var leida = await cotizaciones.GetCurrentAsync(tramiteId, tenantId, ct).ConfigureAwait(false);
        return leida?.Vigente is null
            ? Rechazo(CotizacionErrores.TramiteNoEncontrado)
            : new CotizarTramiteResultado(CotizacionSnapshot.Proyectar(leida));
    }

    private static string ErrorAlGuardar(CotizacionGuardado guardado) => guardado switch
    {
        CotizacionGuardado.TramiteNoEncontrado => CotizacionErrores.TramiteNoEncontrado,
        CotizacionGuardado.FueraDeBorrador => CotizacionErrores.CotizacionSoloBorrador,
        _ => CotizacionErrores.ConflictoConcurrencia,
    };

    private static CotizarTramiteResultado Rechazo(string error) => new(null, error);

    /// <summary>Estados y motivos, sin valores.</summary>
    private static string Resumen(QuoteDto cotizacion) =>
        string.Join(' ', cotizacion.Lines.Select(l => l.ReasonCode is null ? $"{l.Concept}={l.Status}" : $"{l.Concept}={l.Status}:{l.ReasonCode}"));
}
