using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using NSubstitute;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>Cotizar un trámite sin base de datos ni red: <see cref="CotizacionDobles"/> más el trámite y lo guardado.</summary>
internal sealed class EscenarioCotizacion
{
    public static readonly Guid Usuario = Guid.Parse("0c000000-0000-7000-8000-0000000000aa");

    public EscenarioCotizacion()
    {
        Dobles.Opciones.Habilitada = true;
        Tramites.GetByIdWithWizardGraphAsync(CotizacionDobles.Tramite, CotizacionDobles.Empresa, Arg.Any<CancellationToken>())
            .Returns(_ => Tramite);
        Limitador = new CotizacionLimitador(Dobles.Opciones.Limites, Reloj);
    }

    public CotizacionDobles Dobles { get; } = new();
    public RelojDeCotizacion Reloj { get; } = new(CotizacionDobles.Ahora);
    public IProcedureInstanceRepository Tramites { get; } = Substitute.For<IProcedureInstanceRepository>();
    public CotizacionesEnMemoria Guardadas { get; } = new();
    public ICotizacionLimitador Limitador { get; set; }
    public ProcedureInstance? Tramite { get; set; } = Traspaso();

    public static ProcedureInstance Traspaso() => new()
    {
        Id = CotizacionDobles.Tramite,
        TenantId = CotizacionDobles.Empresa,
        ProcedureTypeId = ProcedureTypeFixture.Traspaso.Id,
        ProcedureType = ProcedureTypeFixture.Traspaso,
        Status = "borrador",
        FieldValues = [Campo("plate", "ABC123"), Campo("vin", "VINGUARDADO0000001"), Campo("owner_document_type", "CC"), Campo("owner_document_number", "100")],
        Actors = [Actor("comprador", "200", 1), Actor("vendedor", "100", 1), Actor("vendedor", "101", 2)],
        Commercial = new ProcedureInstanceCommercial { ValorVenta = 40_000_000m },
    };

    public static ProcedureInstanceFieldValue Campo(string clave, string valor) => new() { FieldKey = clave, ValueText = valor };

    private static ProcedureInstanceActor Actor(string rol, string numero, int ordinal) =>
        new() { ActorType = rol, DocumentType = "CC", DocumentNumber = numero, FullName = "CENTINELANOMBRE", Ordinal = ordinal };

    public Task<CotizarTramiteResultado> CotizarAsync(Guid? vigenteEsperada = null, CancellationToken? ct = null) =>
        new CotizarTramiteHandler(
            Tramites, Guardadas, Dobles.Resolver(), Limitador, Dobles.Opciones, Reloj, Dobles.Log.Para<CotizarTramiteHandler>())
            .HandleAsync(CotizacionDobles.Tramite, CotizacionDobles.Empresa, Usuario, vigenteEsperada, ct ?? Xunit.TestContext.Current.CancellationToken);
}

internal sealed class CotizacionesEnMemoria : IProcedureInstanceQuoteRepository
{
    public List<ProcedureInstanceQuote> Todas { get; } = [];
    public string? EstadoDelTramite { get; set; } = "borrador";
    public CotizacionGuardado Respuesta { get; set; } = CotizacionGuardado.Guardada;

    public Exception? AlGuardar { get; set; }

    /// <summary>Lo que vería la base al releer el trámite bloqueado; null = nada cambió.</summary>
    public ProcedureInstance? Releido { get; set; }

    public ProcedureInstanceQuote? Vigente => Todas.SingleOrDefault(c => c.IsCurrent);

    public Task<Guid?> FindCurrentIdAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) => Task.FromResult(Vigente?.Id);

    public Task<CotizacionDelTramite?> GetCurrentAsync(Guid procedureInstanceId, Guid tenantId, CancellationToken ct) =>
        Task.FromResult(EstadoDelTramite is null ? null : new CotizacionDelTramite(
            EstadoDelTramite, Vigente, "Sabaneta", new CotizacionMatrizClase(CotizacionDobles.Clase, "CARRO", "Carro")));

    public Task<CotizacionGuardado> SaveAsync(
        ProcedureInstanceQuote nueva, Guid? vigenteEsperada, Func<ProcedureInstance, bool> conservaLosDatos, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (AlGuardar is { } fallo)
            throw fallo;
        if (Respuesta != CotizacionGuardado.Guardada)
            return Task.FromResult(Respuesta);
        if (Vigente?.Id != vigenteEsperada || !conservaLosDatos(Releido ?? EscenarioCotizacion.Traspaso()))
            return Task.FromResult(CotizacionGuardado.Conflicto);
        if (Vigente is { } anterior)
            anterior.IsCurrent = false;
        Todas.Add(nueva);
        return Task.FromResult(CotizacionGuardado.Guardada);
    }
}
