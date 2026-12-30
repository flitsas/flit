using System.Diagnostics;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>La simulación o el motivo por el que no la hay. Nunca los dos.</summary>
/// <param name="Error">De <see cref="CotizacionErrores"/>, o <see cref="CotizacionFueraDeRangoException.Codigo"/>.</param>
/// <param name="Campo">Solo con <see cref="CotizacionErrores.DocumentoInvalido"/>: de quién es el documento.</param>
/// <param name="ReintentarEnSegundos">Solo con <see cref="CotizacionErrores.LimiteCotizaciones"/>.</param>
public sealed record SimularCotizacionResultado(
    QuoteSimulationDto? Simulacion, string? Error = null, string? Campo = null, int? ReintentarEnSegundos = null);

/// <summary>
/// HU #15310 — cotiza por placa sin trámite, con las reglas y tarifas de la gestora elegida. No recibe repositorios de
/// trámites ni de cotizaciones: no puede crear ni cambiar ninguno (SG-2). Lo único que queda es el rastro.
/// </summary>
/// <example>
/// <code>
/// var resultado = await handler.HandleAsync(new SimularCotizacionRequest { Plate = "ABC123", … }, actorId, ct);
/// </code>
/// </example>
public sealed class SimularCotizacionHandler(
    ISimulacionCotizacionCatalogo catalogo,
    ISimulacionCotizacionRastro rastro,
    CotizacionInsumosResolver insumos,
    ICotizacionLimitador limitador,
    CotizacionOpciones opciones,
    TimeProvider reloj,
    ILogger<SimularCotizacionHandler> logger)
{
    public async Task<SimularCotizacionResultado> HandleAsync(SimularCotizacionRequest? pedido, Guid actorId, CancellationToken ct)
    {
        var duracion = Stopwatch.StartNew();
        SimularCotizacionResultado resultado;
        try
        {
            resultado = await SimularAsync(pedido ?? new SimularCotizacionRequest(), actorId, ct).ConfigureAwait(false);
        }
        catch (CotizacionFueraDeRangoException)
        {
            resultado = Rechazo(CotizacionFueraDeRangoException.Codigo);
        }
        catch (Exception ex)
        {
            // Pudo haber pagado consultas: queda quién la pidió. El mensaje no se registra (SF-12).
            var motivo = $"{(ct.IsCancellationRequested ? "cancelada" : "error_inesperado")}:{ex.GetType().Name}";
            CotizacionSimuladaLog.Rechazada(logger, pedido?.CompanyTenantId, pedido?.ProcedureTypeId, actorId, motivo, duracion.ElapsedMilliseconds);
            throw;
        }

        if (resultado.Simulacion is not { } simulada)
        {
            CotizacionSimuladaLog.Rechazada(
                logger, pedido?.CompanyTenantId, pedido?.ProcedureTypeId, actorId, resultado.Error!, duracion.ElapsedMilliseconds);
            return resultado;
        }

        var rubros = CotizacionLog.Resumen(simulada.Lines);
        CotizacionSimuladaLog.Simulada(
            logger, simulada.Company.Id, simulada.ProcedureType.Id, actorId, pedido!.BuyerDocument is not null, pedido.SellerDocument is not null,
            rubros, duracion.ElapsedMilliseconds);
        return resultado;
    }

    private async Task<SimularCotizacionResultado> SimularAsync(SimularCotizacionRequest pedido, Guid actorId, CancellationToken ct)
    {
        if (!opciones.SimuladorHabilitado)
            return Rechazo(CotizacionErrores.CotizacionNoHabilitada);

        var (placa, errorDePlaca) = CotizacionSolicitudSimulada.LeerPlaca(pedido);
        if (placa is null)
            return Rechazo(errorDePlaca!);

        var tipo = pedido.ProcedureTypeId is { } tipoId ? await catalogo.BuscarTipoAsync(tipoId, ct).ConfigureAwait(false) : null;
        if (tipo is not { Activo: true })
            return Rechazo(tipo is null ? CotizacionErrores.TipoNoEncontrado : CotizacionErrores.TipoInactivo);
        var compania = pedido.CompanyTenantId is { } companiaId ? await catalogo.BuscarCompaniaAsync(companiaId, ct).ConfigureAwait(false) : null;
        if (compania is not { Gestiona: true })
            return Rechazo(compania is null ? CotizacionErrores.CompaniaNoEncontrada : CotizacionErrores.CompaniaNoAplica);

        var (solicitud, error, campo) = CotizacionSolicitudSimulada.Crear(pedido, placa, tipo, compania);
        if (solicitud is null)
            return new SimularCotizacionResultado(null, error, campo);

        // La placa solo va en la clave que se borra al liberar: la de la hora dura toda la ventana (SG-5).
        var delUsuario = $"sim:{actorId}";
        using var cupo = limitador.Tomar(
            new CotizacionPedidoCupo($"{delUsuario}:{placa}", delUsuario, opciones.Limites.SimulacionesPorUsuarioHora, actorId, compania.Id));
        if (cupo.Error is { } sinCupo)
            return new SimularCotizacionResultado(null, sinCupo, ReintentarEnSegundos: cupo.ReintentarEnSegundos);

        // Antes de consultar, y sin el token de la petición: cortarla no puede dejar una consulta sin rastro (CG-2, SG-4).
        await rastro.RegistrarAsync(new SimulacionCotizacionRegistro(
            actorId, compania.Id, tipo.Id, solicitud.Compradores.Count > 0, solicitud.Vendedores.Count > 0)).ConfigureAwait(false);

        var resueltos = await insumos.ResolverAsync(solicitud, reloj.GetUtcNow(), ct).ConfigureAwait(false);
        if (resueltos.Insumos is null)
        {
            // La placa ya se validó: lo que el proveedor echa en falta es el documento del propietario.
            return Rechazo(resueltos.Error == CotizacionErrores.VehiculoNoConsultable
                ? CotizacionErrores.DocumentoPropietarioRequerido
                : resueltos.Error!);
        }

        // Los mismos dos pasos de un trámite, en memoria: lo que se ve es lo que se habría guardado.
        var calculada = CotizadorCompaniaCalculator.Calcular(resueltos.Insumos);
        var cotizacion = CotizacionSnapshot.Crear(solicitud, resueltos.Insumos, calculada, actorId: null);
        var (organismo, clase) = await catalogo.LeerNombresAsync(cotizacion.TransitOfficeId, cotizacion.VehicleTariffClassId, ct).ConfigureAwait(false);
        var proyectada = CotizacionSnapshot.Proyectar(new CotizacionDelTramite(string.Empty, cotizacion, organismo, clase));
        return new SimularCotizacionResultado(Simulacion(proyectada, tipo, compania));
    }

    private static QuoteSimulationDto Simulacion(QuoteDto cotizacion, SimulacionTipoTramite tipo, SimulacionCompania compania) => new()
    {
        SimulatedAt = cotizacion.QuotedAt,
        ProcedureType = new QuoteSimulationRefDto(tipo.Id, tipo.Nombre),
        Company = new QuoteSimulationRefDto(compania.Id, compania.Nombre),
        TariffYear = cotizacion.TariffYear,
        TotalCop = cotizacion.TotalCop,
        TransitOffice = cotizacion.TransitOffice,
        RuntClass = cotizacion.RuntClass,
        CanonicalClass = cotizacion.CanonicalClass,
        SaleCop = cotizacion.SaleCop,
        AppraisalCop = cotizacion.AppraisalCop,
        SaleBelowAppraisal = cotizacion.SaleBelowAppraisal,
        TaxOrSemaforizacionNotice = cotizacion.TaxOrSemaforizacionNotice,
        HasFines = cotizacion.HasFines,
        Lines = cotizacion.Lines,
        OrganismBreakdown = cotizacion.OrganismBreakdown,
        Matrix = cotizacion.Matrix,
        AdditionalCharges = cotizacion.AdditionalCharges,
        FinesSources = cotizacion.FinesSources,
    };

    private static SimularCotizacionResultado Rechazo(string error) => new(null, error);
}
