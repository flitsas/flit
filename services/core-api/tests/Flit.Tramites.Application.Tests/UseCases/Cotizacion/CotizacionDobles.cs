using System.Collections.Concurrent;
using Flit.Tramites.Application.UseCases.Avaluos;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Integration;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// Dobles de los proveedores y de las tarifas: un traspaso completo que cada prueba altera. Nada sale a la red.
/// </summary>
internal sealed class CotizacionDobles :
    IConsultationProviderChainResolver, IConsultationProviderRegistry, IConsultationTenantOverrideProvider,
    IConsultationRestrictionPolicy, ITransitOfficeResolver, ICotizacionTarifas, IAvaluoSugeridor
{
    public static readonly Guid Empresa = Guid.Parse("0c000000-0000-7000-8000-000000000001");
    public static readonly Guid Tramite = Guid.Parse("0c000000-0000-7000-8000-000000000002");
    public static readonly Guid Tipo = Guid.Parse("0c000000-0000-7000-8000-000000000003");
    public static readonly Guid Sabaneta = Guid.Parse("0c000000-0000-7000-8000-000000000004");
    public static readonly Guid Envigado = Guid.Parse("0c000000-0000-7000-8000-000000000005");
    public static readonly Guid Clase = Guid.Parse("0c000000-0000-7000-8000-000000000006");
    public static readonly DateTimeOffset Ahora = new(2026, 6, 15, 15, 0, 0, TimeSpan.Zero);

    public ConcurrentQueue<(ConsultationKind Kind, ConsultationContext Contexto)> Vehiculos { get; } = new();
    public ConcurrentQueue<(string Proveedor, ConsultationContext Contexto)> Multas { get; } = new();
    public ConcurrentQueue<IReadOnlyDictionary<string, string?>> Avaluos { get; } = new();
    public List<Guid?> Politicas { get; } = [];
    public List<CotizacionTarifasConsulta> Tarifas { get; } = [];
    public LogCapturado Log { get; } = new();

    public CotizacionOpciones Opciones { get; } = new();
    public string FuenteMultas { get; set; } = "external";
    public bool MultasInhabilitadas { get; set; }
    public Dictionary<string, Guid> Habilitados { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SABANETA"] = Sabaneta,
        ["ENVIGADO"] = Envigado,
    };

    public HashSet<string> EnCatalogoSinHabilitar { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Func<CancellationToken, Task<ConsultationResult>> AlConsultarVehiculo { get; set; } =
        _ => Task.FromResult(Vehiculo());

    public Func<string, ConsultationContext, CancellationToken, Task<ConsultationResult>> AlConsultarMultas { get; set; } =
        (proveedor, _, _) => Task.FromResult(SinMultas(proveedor));

    public Func<CancellationToken, Task<SuggestedCommercialValue>> AlConsultarAvaluo { get; set; } =
        _ => Task.FromResult(new SuggestedCommercialValue(90_000_000, "mercado_libre",
            [AvaluoResult.Ok("mercado_libre", 90_000_000), AvaluoResult.Ok("fasecolda", 50_000_000)]));

    public static CotizacionSolicitud Traspaso() => new()
    {
        TenantId = Empresa,
        TramiteId = Tramite,
        TipoTramiteId = Tipo,
        Familia = ProcedureFamily.Traspaso,
        Placa = "ABC123",
        Vin = "VINGUARDADO0000001",
        DocumentoPropietario = new CotizacionDocumento("CC", "100"),
        CriterioOrganismo = new CotizacionCriterioOrganismo(LoEligeElGestor: false, Envigado),
        VentaCop = 40_000_000m,
        Compradores = [new CotizacionDocumento("CC", "200")],
        Vendedores = [new CotizacionDocumento("CC", "100")],
    };

    public static ConsultationResult Vehiculo(params (string Clave, string? Valor)[] cambios)
    {
        var campos = new Dictionary<string, string?>
        {
            ["plate"] = "ABC123",
            ["vin"] = "VINDELRUNT00000001",
            ["vehicle_class"] = "AUTOMOVIL",
            ["vehicle_engine_displacement"] = "1.600",
            ["vehicle_year"] = "2020",
            ["vehicle_fuel"] = "GASOLINA",
            ["vehicle_passengers"] = "5",
            ["transit_office_name"] = "SABANETA",
            ["soat_estado"] = "vencido",
            ["soat_vencimiento"] = "2026-01-01",
        };
        foreach (var (clave, valor) in cambios)
            campos[clave] = valor;
        return new ConsultationResult(
            "kyverum_runt", "yellow", [Check("soat", "fail")],
            [.. campos.Where(c => c.Value is not null).Select(c => new HydratedField(c.Key, c.Value, null))]);
    }

    public static ConsultationResult SoloCheck(string clave, string estado, string proveedor = "kyverum_runt") =>
        new(proveedor, "red", [Check(clave, estado)], []);

    public static ConsultationResult SinMultas(string proveedor) => SoloCheck("multas", "ok", proveedor);

    public static ConsultationResult ConMultas(string proveedor, params (string? Numero, decimal? Valor)[] multas) =>
        new(proveedor, "yellow",
            [
                new ConsultationCheck("multas", "Multas SIMIT", "warn", proveedor, "Tiene multas",
                    [.. multas.Select(m => new FineDetail(m.Numero, null, m.Valor, null, null, null))]),
                Check("acuerdos_pago", "warn"),
            ],
            []);

    private static ConsultationCheck Check(string clave, string estado) => new(clave, clave, estado, "prueba", "CENTINELA-MENSAJE");

    public CotizacionInsumosResolver Resolver() => new(
        this, this, this, this, this, this, new CotizacionComparendos(this, Log.Para<CotizacionComparendos>()),
        Opciones, Log.Para<CotizacionInsumosResolver>());

    public Task<CotizacionInsumosResultado> ResolverAsync(CotizacionSolicitud solicitud, CancellationToken? ct = null) =>
        Resolver().ResolverAsync(solicitud, Ahora, ct ?? Xunit.TestContext.Current.CancellationToken);

    public async Task<CotizacionInsumos> InsumosAsync(CotizacionSolicitud solicitud)
    {
        var resultado = await ResolverAsync(solicitud);
        return resultado.Insumos ?? throw new InvalidOperationException($"Sin insumos: {resultado.Error}");
    }

    IReadOnlyList<string> IConsultationProviderChainResolver.ResolveChain(ConsultationKind kind, ConsultationTenantOverride? tenantOverride) => [];

    Task<ConsultationResult> IConsultationProviderChainResolver.ConsultAsync(
        ConsultationKind kind, ConsultationContext ctx, ConsultationTenantOverride? tenantOverride, CancellationToken ct)
    {
        Vehiculos.Enqueue((kind, ctx));
        return AlConsultarVehiculo(ct);
    }

    IConsultationProvider? IConsultationProviderRegistry.Resolve(string providerKey) => new Proveedor(providerKey, this);

    Task<ConsultationTenantOverride?> IConsultationTenantOverrideProvider.GetAsync(Guid tenantId, CancellationToken ct) =>
        Task.FromResult<ConsultationTenantOverride?>(new ConsultationTenantOverride(null, null, FinesQuerySource: FuenteMultas));

    // Las lecturas de la base terminan después de devolver el control, como las reales.
    async Task<ConsultationRestrictions> IConsultationRestrictionPolicy.GetAsync(Guid tenantId, Guid? transitOfficeId, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Politicas.Add(transitOfficeId);
        return MultasInhabilitadas ? ConsultationRestrictions.From(["fines"]) : ConsultationRestrictions.None;
    }

    Task<ResolvedTransitOffice?> ITransitOfficeResolver.ResolveEnabledByNameAsync(Guid tenantId, string transitOfficeName, CancellationToken cancellationToken) =>
        Task.FromResult(Habilitados.TryGetValue(transitOfficeName, out var id) ? new ResolvedTransitOffice(id, "1", transitOfficeName, null) : null);

    Task<ResolvedTransitOffice?> ITransitOfficeResolver.ResolveEnabledByIdAsync(Guid tenantId, Guid transitOfficeId, CancellationToken cancellationToken) =>
        Task.FromResult(Habilitados.ContainsValue(transitOfficeId) ? new ResolvedTransitOffice(transitOfficeId, "1", "x", null) : null);

    Task<bool> ITransitOfficeResolver.ExistsInCatalogByNameAsync(string transitOfficeName, CancellationToken cancellationToken) =>
        Task.FromResult(EnCatalogoSinHabilitar.Contains(transitOfficeName));

    async Task<CotizacionTarifasLeidas> ICotizacionTarifas.LeerAsync(CotizacionTarifasConsulta consulta, CancellationToken ct)
    {
        await Task.Yield();
        Tarifas.Add(consulta);
        return new CotizacionTarifasLeidas
        {
            ClaseCanonicaId = consulta.ClaseRunt is null ? null : Clase,
            Organismo = new CotizacionOrganismo
            {
                Id = consulta.OrganismoId,
                AnioExiste = true,
                Fila = new CotizacionFilaOrganismo(Guid.NewGuid(), 350_000, false, []),
            },
            ServicioFlit = new CotizacionTarifa(80_000),
            EstadoSoat = CotizacionSoatTarifaEstado.Disponible,
            Soat = new CotizacionTarifa(300_000),
        };
    }

    Task<SuggestedCommercialValue> IAvaluoSugeridor.SugerirAsync(
        Guid instanceId, Guid tenantId, IReadOnlyDictionary<string, string?> fieldValues, CancellationToken ct)
    {
        Avaluos.Enqueue(fieldValues);
        return AlConsultarAvaluo(ct);
    }

    private sealed class Proveedor(string clave, CotizacionDobles dobles) : IConsultationProvider
    {
        public string Key => clave;

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
        {
            dobles.Multas.Enqueue((clave, ctx));
            return dobles.AlConsultarMultas(clave, ctx, ct);
        }
    }
}

/// <summary>Todo lo que se escribe en el log, incluida la excepción si alguien la pasara.</summary>
internal sealed class LogCapturado
{
    private readonly ConcurrentQueue<string> _lineas = new();

    public string Texto => string.Join('\n', _lineas);

    public ILogger<T> Para<T>() => new Escritor<T>(_lineas);

    private sealed class Escritor<T>(ConcurrentQueue<string> lineas) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lineas.Enqueue($"{logLevel} {formatter(state, exception)} {exception}");
    }
}
