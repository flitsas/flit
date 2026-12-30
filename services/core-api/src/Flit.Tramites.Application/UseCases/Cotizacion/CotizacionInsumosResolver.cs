using System.Diagnostics;
using System.Globalization;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Consulta y lee todo lo que necesita <see cref="CotizadorCompaniaCalculator"/> (contrato F4a §3.2 y §3.5). Solo lee:
/// no guarda en el trámite ni altera sus validaciones. Sin vehículo no hay cotización; lo demás que falle deja su rubro
/// no disponible.
/// </summary>
/// <example>
/// <code>
/// var (solicitud, error) = CotizacionSolicitudTramite.Crear(tramite);
/// var resultado = await resolver.ResolverAsync(solicitud, clock.GetUtcNow(), ct);
/// var cotizacion = CotizadorCompaniaCalculator.Calcular(resultado.Insumos);
/// </code>
/// </example>
public sealed class CotizacionInsumosResolver(
    IConsultationProviderChainResolver vehiculos,
    IConsultationTenantOverrideProvider configuracion,
    IConsultationRestrictionPolicy restricciones,
    ITransitOfficeResolver organismos,
    ICotizacionTarifas tarifas,
    IAvaluoSugeridor avaluos,
    CotizacionComparendos comparendos,
    CotizacionOpciones opciones,
    ILogger<CotizacionInsumosResolver> logger)
{
    /// <summary>Empresa de los trámites de Persona Natural, que tienen su propio cotizador.</summary>
    public static readonly Guid EmpresaPersonaNatural = new("00000000-0000-0000-0000-0000000f1171");

    private const string Plantilla = "cotizacion";

    private const string SoatVencido = "vencido";

    private const string FuenteAvaluo = "fasecolda";

    /// <summary>
    /// Código de <see cref="CotizacionErrores"/> si la solicitud no se puede cotizar, sin consultar a nadie; null si se
    /// puede. Permite rechazarla antes de tomar cupo.
    /// </summary>
    /// <exception cref="CotizacionFueraDeRangoException">La venta supera el máximo.</exception>
    public static string? MotivoParaNoConsultar(CotizacionSolicitud solicitud)
    {
        ArgumentNullException.ThrowIfNull(solicitud);

        if (solicitud.TenantId == EmpresaPersonaNatural)
            return CotizacionErrores.CotizacionNoAplica;
        CotizadorCompaniaCalculator.NormalizarVenta(solicitud.VentaCop);
        return PedidoDeVehiculo(solicitud) is null ? CotizacionErrores.VehiculoNoConsultable : null;
    }

    /// <param name="quotedAt">Instante único: fecha de la cotización y año de todas las tarifas.</param>
    /// <exception cref="CotizacionFueraDeRangoException">La venta supera el máximo; se lanza antes de consultar.</exception>
    /// <exception cref="OperationCanceledException">Quien llama canceló <paramref name="ct"/>; un tope propio no la lanza.</exception>
    public async Task<CotizacionInsumosResultado> ResolverAsync(CotizacionSolicitud solicitud, DateTimeOffset quotedAt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);

        if (MotivoParaNoConsultar(solicitud) is { } motivo)
            return CotizacionInsumosResultado.Sin(motivo);
        var venta = CotizadorCompaniaCalculator.NormalizarVenta(solicitud.VentaCop);
        var pedido = PedidoDeVehiculo(solicitud)!.Value;

        using var total = CancellationTokenSource.CreateLinkedTokenSource(ct);
        total.CancelAfter(opciones.Tiempos.Total);

        var empresa = await configuracion.GetAsync(solicitud.TenantId, ct).ConfigureAwait(false);
        var vehiculo = await ConsultarAsync(
            solicitud, "vehiculo", opciones.Tiempos.Runt,
            plazo => vehiculos.ConsultAsync(
                pedido.Tipo,
                new ConsultationContext(solicitud.TramiteId ?? Guid.Empty, solicitud.TenantId, Plantilla, pedido.Datos),
                empresa,
                plazo),
            v => ErrorDelVehiculo(v) ?? "ok",
            total.Token, ct).ConfigureAwait(false);
        if (ErrorDelVehiculo(vehiculo) is { } error)
            return CotizacionInsumosResultado.Sin(error);

        // La base de datos no admite uso concurrente: todas sus lecturas terminan antes de consultar en paralelo.
        var datos = new DatosDelVehiculo(vehiculo!);
        var placa = datos[CotizacionCampos.Placa] ?? Limpio(solicitud.Placa);
        var cilindraje = CilindrajeSoat.Leer(datos[CotizacionCampos.Cilindraje]);
        var organismo = await ResolverOrganismoAsync(solicitud, datos[CotizacionCampos.NombreOrganismo], ct).ConfigureAwait(false);
        // Se distinguen solo al simular: en un trámite el motivo sigue siendo el mismo para los dos.
        var noHabilitado = organismo is null && solicitud.Modo == CotizacionModo.Simulacion
            && datos[CotizacionCampos.NombreOrganismo] is { } delRunt
            && await organismos.ExistsInCatalogByNameAsync(delRunt, ct).ConfigureAwait(false);
        // Sin organismo se consultan: no se aplica la restricción de otro (enmienda 12).
        var restriccion = organismo is null
            ? ConsultationRestrictions.None
            : await restricciones.GetAsync(solicitud.TenantId, organismo, ct).ConfigureAwait(false);
        var anio = CotizadorCompaniaCalculator.AnioTarifario(quotedAt);
        var leidas = await tarifas.LeerAsync(
            new CotizacionTarifasConsulta(
                solicitud.TenantId, solicitud.TipoTramiteId, anio, organismo, datos[CotizacionCampos.Clase], cilindraje), ct).ConfigureAwait(false);

        var vendedorNatural = solicitud.VendedorNatural
            ?? CotizadorCompaniaCalculator.HayVendedorNatural(solicitud.Vendedores.Select(v => v.Tipo));
        var usaAvaluo = venta > 0 || (solicitud.Familia == ProcedureFamily.Traspaso && vendedorNatural == true);

        var consultaAvaluo = usaAvaluo
            ? ConsultarAsync(
                solicitud, "avaluo", opciones.Tiempos.Avaluo,
                plazo => avaluos.SugerirAsync(
                    solicitud.TramiteId ?? Guid.Empty, solicitud.TenantId, DatosParaAvaluo(datos, placa, Limpio(solicitud.Vin), cilindraje), plazo),
                a => a.Sources.FirstOrDefault(f => f.Source == FuenteAvaluo)?.Status ?? "sin_datos",
                total.Token, ct)
            : Task.FromResult<SuggestedCommercialValue?>(null);
        var consultaComparendos = restriccion.IsDisabled(ConsultationRestrictionKinds.Fines)
            ? Task.FromResult(CotizacionComparendos.SinConsultar(solicitud, placa))
            : ConsultarComparendosAsync(solicitud, placa, empresa?.FinesQuerySource, total.Token, ct);
        await Task.WhenAll(consultaAvaluo, consultaComparendos).ConfigureAwait(false);

        return CotizacionInsumosResultado.Con(new CotizacionInsumos
        {
            QuotedAt = quotedAt,
            AnioTarifas = anio,
            Familia = solicitud.Familia,
            ClaseRunt = datos[CotizacionCampos.Clase],
            ClaseCanonicaId = leidas.ClaseCanonicaId,
            Organismo = leidas.Organismo with { NoHabilitado = noHabilitado },
            VendedorNatural = vendedorNatural,
            ValorVenta = solicitud.VentaCop,
            Avaluos = (await consultaAvaluo.ConfigureAwait(false))?.Sources ?? [],
            TipoTramiteId = solicitud.TipoTramiteId,
            ServicioFlit = leidas.ServicioFlit,
            Soat = new CotizacionSoat
            {
                EstadoCheck = datos.EstadoSoat,
                TieneRegistro = datos.TieneSoat,
                EstadoTarifa = leidas.EstadoSoat,
                Tarifa = leidas.Soat,
            },
            Comparendos = await consultaComparendos.ConfigureAwait(false),
            VehiculoSimulado = vehiculo!.Simulado,
            PermitirSimulado = opciones.PermitirSimulado,
            EsSimulacion = solicitud.Modo == CotizacionModo.Simulacion,
        });
    }

    /// <summary>
    /// Placa o VIN, nunca los dos: con ambos, cada proveedor elige uno distinto. La matrícula busca primero por VIN; el
    /// resto, por placa y con el documento del propietario si se conoce (algunos proveedores no lo piden).
    /// </summary>
    private static (ConsultationKind Tipo, Dictionary<string, string?> Datos)? PedidoDeVehiculo(CotizacionSolicitud solicitud)
    {
        var placa = Limpio(solicitud.Placa);
        var vin = Limpio(solicitud.Vin);
        if (vin is not null && (placa is null || solicitud.Familia == ProcedureFamily.Matriculas))
            return (ConsultationKind.VehicleVin, new Dictionary<string, string?> { [CotizacionCampos.Vin] = vin });
        if (placa is null)
            return null;

        var datos = new Dictionary<string, string?> { [CotizacionCampos.Placa] = placa };
        if (solicitud.DocumentoPropietario is { Completo: true } propietario)
        {
            datos[CotizacionCampos.TipoDocumentoPropietario] = propietario.Tipo!.Trim();
            datos[CotizacionCampos.NumeroDocumentoPropietario] = propietario.Numero!.Trim();
        }

        return (ConsultationKind.VehiclePlate, datos);
    }

    private string? ErrorDelVehiculo(ConsultationResult? vehiculo)
    {
        if (vehiculo is null)
            return CotizacionErrores.RuntNoDisponible;
        if (vehiculo.Checks.Any(c => c.Key == "input"))
            return CotizacionErrores.VehiculoNoConsultable;
        if (Tiene(vehiculo, "vehiculo", "fail"))
            return CotizacionErrores.VehiculoNoEncontrado;

        return Tiene(vehiculo, "provider", "error") || (vehiculo.Simulado && !opciones.PermitirSimulado)
            ? CotizacionErrores.RuntNoDisponible
            : null;
    }

    private static bool Tiene(ConsultationResult vehiculo, string clave, string estado) =>
        vehiculo.Checks.Any(c => c.Key == clave && string.Equals(c.Status, estado, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// En matrícula, y en los tipos que lo piden al gestor, manda el del trámite. En el resto, el del vehículo: si el RUNT
    /// lo trae pero no está habilitado, queda sin identificar en vez de cotizar con otro.
    /// </summary>
    private async Task<Guid?> ResolverOrganismoAsync(CotizacionSolicitud solicitud, string? delRunt, CancellationToken ct)
    {
        var criterio = solicitud.CriterioOrganismo;
        if (!criterio.LoEligeElGestor && delRunt is not null)
            return (await organismos.ResolveEnabledByNameAsync(solicitud.TenantId, delRunt, ct).ConfigureAwait(false))?.Id;

        return criterio.OrganismoId is { } id
            ? (await organismos.ResolveEnabledByIdAsync(solicitud.TenantId, id, ct).ConfigureAwait(false))?.Id
            : null;
    }

    private static Dictionary<string, string?> DatosParaAvaluo(DatosDelVehiculo datos, string? placa, string? vin, int? cilindraje)
    {
        var valores = new Dictionary<string, string?>
        {
            [CotizacionCampos.Vin] = datos[CotizacionCampos.Vin] ?? vin,
            [CotizacionCampos.Placa] = placa,
            [CotizacionCampos.Anio] = datos[CotizacionCampos.Anio],
            [CotizacionCampos.Cilindraje] = cilindraje?.ToString(CultureInfo.InvariantCulture),
            [CotizacionCampos.Combustible] = datos[CotizacionCampos.Combustible],
            [CotizacionCampos.Pasajeros] = datos[CotizacionCampos.Pasajeros],
        };
        return valores.Where(v => v.Value is not null).ToDictionary();
    }

    private async Task<CotizacionComparendosInsumo> ConsultarComparendosAsync(
        CotizacionSolicitud solicitud, string? placa, string? fuenteMultas, CancellationToken total, CancellationToken cliente)
    {
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(total);
        plazo.CancelAfter(opciones.Tiempos.Comparendos);
        return await comparendos.ConsultarAsync(solicitud, placa, fuenteMultas, plazo.Token, cliente).ConfigureAwait(false);
    }

    /// <summary>Null si falló o venció su tope. Si quien llama canceló, propaga la cancelación.</summary>
    /// <param name="estado">Código para el registro. Sin datos de la respuesta.</param>
    private async Task<T?> ConsultarAsync<T>(
        CotizacionSolicitud solicitud, string nombre, TimeSpan tope, Func<CancellationToken, Task<T>> consultar,
        Func<T, string> estado, CancellationToken total, CancellationToken cliente)
        where T : class
    {
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(total);
        plazo.CancelAfter(tope);
        var reloj = Stopwatch.StartNew();
        try
        {
            var resultado = await consultar(plazo.Token).ConfigureAwait(false);
            cliente.ThrowIfCancellationRequested();
            var respondio = estado(resultado);
            CotizacionLog.Consulta(logger, solicitud.TramiteId, solicitud.TenantId, nombre, respondio, reloj.ElapsedMilliseconds);
            return resultado;
        }
#pragma warning disable CA1031 // El fallo de un proveedor se informa como código o rubro no disponible.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // El corte de un proveedor remoto llega como excepción propia: solo el token dice quién canceló.
            cliente.ThrowIfCancellationRequested();
            CotizacionLog.ConsultaFallida(logger, solicitud.TramiteId, solicitud.TenantId, nombre, ex.GetType().Name, reloj.ElapsedMilliseconds);
            return null;
        }
    }

    private static string? Limpio(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    /// <summary>Lo que trajo el RUNT en esta consulta. No completa con lo guardado en el trámite.</summary>
    private sealed class DatosDelVehiculo(ConsultationResult vehiculo)
    {
        public string? this[string clave] => Limpio(vehiculo.HydratedFields.FirstOrDefault(f => f.FieldKey == clave)?.ValueText);

        /// <summary>Null si el proveedor responde «fail» sin decir que está vencido: solo eso se cobra (enmienda 12).</summary>
        public string? EstadoSoat
        {
            get
            {
                var estado = vehiculo.Checks.FirstOrDefault(c => c.Key == "soat")?.Status;
                return string.Equals(estado, "fail", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(this[CotizacionCampos.EstadoSoat], SoatVencido, StringComparison.OrdinalIgnoreCase)
                        ? null
                        : estado;
            }
        }

        /// <summary>Un proveedor responde «fail» también cuando no hay ningún SOAT: lo distingue que no trae datos de póliza.</summary>
        public bool TieneSoat =>
            vehiculo.HydratedFields.Any(f =>
                f.FieldKey.StartsWith(CotizacionCampos.PrefijoSoat, StringComparison.Ordinal) && Limpio(f.ValueText) is not null)
            || vehiculo.Certifications?.SoatHistory.Any(s => s.HasAnyValue) == true;
    }
}
