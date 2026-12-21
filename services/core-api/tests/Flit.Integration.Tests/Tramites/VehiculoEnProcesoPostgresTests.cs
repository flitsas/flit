using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Integration.Tests.Tenancy;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// Un solo trámite en proceso por vehículo contra PostgreSQL real: el candado por vehículo decide las altas y las
/// ediciones simultáneas, y el rechazo no deja ninguna fila. Datos sintéticos.
/// </summary>
public sealed class VehiculoEnProcesoPostgresTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private const string Vin = "9BWZZZTEST0000001";
    private const string Placa = "ZZZ998";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresTheory]
    [InlineData("MATRICULAS")]
    [InlineData("TRASPASO")]
    public async Task VariasAltasSimultaneasDelMismoVehiculo_CreanUnaSola(string familia)
    {
        var tipo = await TipoAsync(familia);
        var antes = await ContarAsync();

        var resultados = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CrearAsync(tipo, HierarchyScenario.C1)));

        var creada = resultados.Should().ContainSingle(r => r.Error == null).Subject;
        resultados.Where(r => r.Error is not null).Should().AllSatisfy(r =>
        {
            TramiteActivoDuplicado.TryParse(r.Error, out var id).Should().BeTrue();
            id.Should().Be(creada.Id!.Value);
        });
        (await ContarAsync()).Should().Be(antes + 1, "el rechazo no deja un borrador sin identificar");
    }

    [PostgresFact]
    public async Task ElTramiteNaceConSuVehiculo()
    {
        var creada = await CrearAsync(await TipoAsync("MATRICULAS"), HierarchyScenario.C1);

        await using var ctx = NewContext();
        var fila = await ctx.ProcedureInstances.AsNoTracking().Include(p => p.FieldValues).SingleAsync(p => p.Id == creada.Id, Ct);
        fila.Vin.Should().Be(Vin);
        fila.FieldValues.Should().Contain(f => f.FieldKey == "vin" && f.ValueText == Vin);
    }

    [PostgresFact]
    public async Task OtraCompania_PuedeRadicarElMismoVehiculo()
    {
        var tipo = await TipoAsync("TRASPASO");

        (await CrearAsync(tipo, HierarchyScenario.C1)).Error.Should().BeNull();
        (await CrearAsync(tipo, HierarchyScenario.C2)).Error.Should().BeNull();
    }

    [PostgresFact]
    public async Task AnuladoElPrimero_ElVehiculoQuedaLibre()
    {
        var tipo = await TipoAsync("TRASPASO");
        var primera = await CrearAsync(tipo, HierarchyScenario.C1);
        await using (var ctx = NewContext())
            await ctx.ProcedureInstances.Where(p => p.Id == primera.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "anulado"), Ct);

        (await CrearAsync(tipo, HierarchyScenario.C1)).Error.Should().BeNull();
    }

    [PostgresFact]
    public async Task DosBorradoresSinPlaca_LaRecibenALaVez_SoloUnoLaGuarda()
    {
        var tipo = await TipoAsync("TRASPASO");
        var a = await CrearAsync(tipo, HierarchyScenario.C1, conVehiculo: false);
        var b = await CrearAsync(tipo, HierarchyScenario.C1, conVehiculo: false);

        var errores = await Task.WhenAll(EditarPlacaAsync(a.Id!.Value), EditarPlacaAsync(b.Id!.Value));

        errores.Should().ContainSingle(e => e == null);
        errores.Should().ContainSingle(e => e != null && e.StartsWith("DUPLICATE_ACTIVE_PROCEDURE:"));
        await using var ctx = NewContext();
        (await ctx.ProcedureInstances.CountAsync(p => p.Plate == Placa, Ct)).Should().Be(1);
    }

    [PostgresFact]
    public async Task ElPasoDelBorrador_QuedaGuardado()
    {
        var tipo = await TipoAsync("TRASPASO");
        var creada = await CrearAsync(tipo, HierarchyScenario.C1);
        await using var ctx = NewContext();
        var paso = await ctx.ProcedureTypes.Where(t => t.Id == tipo)
            .SelectMany(t => t.Steps).Where(s => s.IsActive && s.Sections.Any())
            .OrderBy(s => s.SortOrder).Select(s => s.Code).Skip(1).FirstAsync(Ct);

        await using var guardado = NewContext();
        var (_, error) = await new SetCurrentStepProcedureInstanceHandler(new ProcedureInstanceRepository(guardado))
            .HandleAsync(creada.Id!.Value, HierarchyScenario.C1, paso, Ct);

        error.Should().BeNull();
        (await ctx.ProcedureInstances.Where(p => p.Id == creada.Id).Select(p => p.CurrentStep).SingleAsync(Ct)).Should().Be(paso);
    }

    [PostgresFact]
    public async Task VariosRechazadosDelMismoVehiculo_SubsanadosALaVez_SoloUnoSeReabre()
    {
        var ids = await RechazadosAsync(await TipoAsync("TRASPASO"), 8);

        var errores = await Task.WhenAll(ids.Select(SubsanarAsync));

        errores.Should().ContainSingle(e => e == null);
        errores.Where(e => e is not null).Should().AllSatisfy(e => TramiteActivoDuplicado.TryParse(e, out _).Should().BeTrue());
        await using var ctx = NewContext();
        (await ctx.ProcedureInstances.CountAsync(p => ids.Contains(p.Id) && p.SubsanacionActiva, Ct)).Should().Be(1);
    }

    [PostgresFact]
    public async Task SubsanarConElVehiculoOcupado_SeRechazaYNoGuardaNada()
    {
        var tipo = await TipoAsync("TRASPASO");
        var id = (await RechazadosAsync(tipo, 1))[0];
        var ocupante = await CrearAsync(tipo, HierarchyScenario.C1);

        (await SubsanarAsync(id)).Should().Be(TramiteActivoDuplicado.Error(ocupante.Id!.Value));

        await using var ctx = NewContext();
        var fila = await ctx.ProcedureInstances.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        fila.Status.Should().Be("rechazado");
        fila.SubsanacionActiva.Should().BeFalse();
        fila.SubsanacionCount.Should().Be(0);
    }

    [PostgresFact]
    public async Task SubsanarYCrearALaVez_DejanUnSoloTramiteEnProceso()
    {
        var tipo = await TipoAsync("TRASPASO");
        var id = (await RechazadosAsync(tipo, 1))[0];

        var alta = CrearAsync(tipo, HierarchyScenario.C1);
        var errores = new[] { await SubsanarAsync(id), (await alta).Error };

        errores.Should().ContainSingle(e => e == null);
    }

    [PostgresFact]
    public async Task VariosBorradoresDelMismoVehiculo_PreparadosALaVez_SoloUnoAvanza()
    {
        var ids = await RechazadosAsync(await TipoAsync("TRASPASO"), 6);
        await using (var ctx = NewContext())
            await ctx.ProcedureInstances.Where(p => ids.Contains(p.Id)).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "borrador"), Ct);

        var resultados = await Task.WhenAll(ids.Select(PrepararAsync));

        resultados.Should().ContainSingle(r => r.Ocupado == null && !r.Conflicto);
        await using var lectura = NewContext();
        (await lectura.ProcedureInstances.CountAsync(p => ids.Contains(p.Id) && p.Status == "preparado", Ct)).Should().Be(1);
    }

    private async Task<(Guid? Ocupado, bool Conflicto)> PrepararAsync(Guid id)
    {
        await using var ctx = NewContext();
        var fila = await ctx.ProcedureInstances.SingleAsync(p => p.Id == id, Ct);
        fila.Status = "preparado";
        return await new ProcedureInstanceRepository(ctx).SaveChangesWithConcurrencyGuardIfVehicleFreeAsync(
            HierarchyScenario.C1, VehiculoLlave.Para(ProcedureFamily.Traspaso, null, Placa)!, id, cuentanBorradores: false, Ct);
    }

    private async Task<Guid> TipoAsync(string familia)
    {
        var tipo = await HierarchyScenario.SeedAsync(Fixture);
        await using var ctx = NewContext();
        // El tipo sembrado es de matrícula; para la otra familia se usa uno publicado de esa familia.
        var fila = await ctx.ProcedureTypes.Where(t => t.Family == familia).OrderByDescending(t => t.Id == tipo.Id).ThenBy(t => t.Code).FirstAsync(Ct);
        fila.PublicationStatus = PublicationStatus.Published;
        fila.WizardEnabled = true;
        await ctx.SaveChangesAsync(Ct);
        return fila.Id;
    }

    private async Task<(Guid? Id, string? Error)> CrearAsync(Guid tipo, Guid compania, bool conVehiculo = true)
    {
        await using var ctx = NewContext();
        var (resultado, error) = await new CreateProcedureInstanceHandler(new ProcedureInstanceRepository(ctx), new ProcedureTypeRepository(ctx))
            .HandleAsync(
                new CreateProcedureInstanceRequest(
                    compania, tipo, HierarchyScenario.UserOf(compania), TransitOfficeId: null,
                    Vin: conVehiculo ? Vin : null, Plate: conVehiculo ? Placa : null),
                Ct);
        return (resultado?.Id, error);
    }

    private async Task<Guid[]> RechazadosAsync(Guid tipo, int cuantos)
    {
        var ids = new Guid[cuantos];
        for (var i = 0; i < cuantos; i++)
        {
            var id = (await CrearAsync(tipo, HierarchyScenario.C1)).Id!.Value;
            await using var ctx = NewContext();
            await ctx.ProcedureInstances.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, "rechazado"), Ct);
            ids[i] = id;
        }

        return ids;
    }

    private async Task<string?> SubsanarAsync(Guid id)
    {
        await using var ctx = NewContext();
        var (_, error) = await new StartSubsanacionHandler(new ProcedureInstanceRepository(ctx))
            .HandleAsync(id, HierarchyScenario.C1, HierarchyScenario.UserOf(HierarchyScenario.C1), ct: Ct);
        return error;
    }

    private async Task<string?> EditarPlacaAsync(Guid id)
    {
        await using var ctx = NewContext();
        var (_, error) = await new PatchFieldValuesHandler(new ProcedureInstanceRepository(ctx)).HandleEdicionAsync(
            id, HierarchyScenario.C1, new PatchFieldValuesRequest([new FieldValueInput(null, "plate", Placa, null)]),
            HierarchyScenario.UserOf(HierarchyScenario.C1), Ct);
        return error;
    }

    private async Task<int> ContarAsync()
    {
        await using var ctx = NewContext();
        return await ctx.ProcedureInstances.CountAsync(Ct);
    }
}
