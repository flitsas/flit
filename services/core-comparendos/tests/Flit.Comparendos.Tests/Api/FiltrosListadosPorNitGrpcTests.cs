using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>HU #14758 (mejora) — filtros q, desde/hasta, estado y oficina en los listados por NIT, y opciones de los selectores.</summary>
public sealed class FiltrosListadosPorNitGrpcTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Metadata Cab(Guid empresa) => new() { { "authorization", $"Bearer {api.TokenServicio()}" }, { "x-flit-tenant-id", empresa.ToString() } };

    private static IdentificacionMonitoreada Nit(Guid empresa, string numero) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, NumeroBase = numero, NombreTitular = "ALFA", Activo = true, TipoDocumento = TipoDocumento.NIT };

    private static Comparendo Comp(Guid empresa, Guid nit, string numero, string placa, DateOnly? fecha, string? estado, string? oficina) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = empresa,
            Numero = numero,
            NumeroNormalizado = numero,
            TipoIngreso = TipoIngreso.SimitNit,
            IdentificacionMonitoreadaId = nit,
            Placa = placa,
            ValorCapital = 10m,
            ValorAdicional = 0,
            ValorTotal = 10m,
            FechaImposicion = fecha,
            EstadoFuente = estado,
            SecretariaTexto = oficina,
            CreadoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
            UltimoEventoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
        };

    private static Resolucion Res(Guid empresa, string numero, string nitBase, string? numComp, DateOnly? fecha, string? estado, string? secretaria) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, Numero = numero, NitConsultado = nitBase, NumeroComparendo = numComp, FechaResolucion = fecha, EstadoFuente = estado, Secretaria = secretaria, UltimaVezVistaEn = DateTimeOffset.UtcNow };

    private async Task<(Guid Empresa, Guid Nit)> SembrarAsync()
    {
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "900" + Random.Shared.Next(100000, 999999));
        await api.EnDbAsync(async db =>
        {
            db.AddRange(
                nit,
                Comp(empresa, nit.Id, "BOG-001", "ABC123", new DateOnly(2026, 1, 10), "Cobro coactivo", "SDM BOGOTA"),
                Comp(empresa, nit.Id, "BOG-002", "XYZ789", new DateOnly(2026, 2, 10), "Pagado", "SDM BOGOTA"),
                Comp(empresa, nit.Id, "MED_003", "abc555", new DateOnly(2026, 3, 10), "Cobro coactivo", "SDM MEDELLIN"),
                Comp(empresa, nit.Id, "MED-004", "QQQ111", null, null, null),
                Res(empresa, "R-100", nit.NumeroBase, "BOG-001", new DateOnly(2026, 1, 20), "Firme", "SDM BOGOTA"),
                Res(empresa, "R-200", nit.NumeroBase, "MED_003", new DateOnly(2026, 3, 20), "En proceso", "SDM MEDELLIN"),
                Res(empresa, "R-300", nit.NumeroBase, null, new DateOnly(2026, 4, 20), "Firme", "SDM MEDELLIN"));
            await db.SaveChangesAsync(Ct);
        });
        return (empresa, nit.Id);
    }

    private async Task<ListarComparendosPorNitResponse> CompAsync(Guid empresa, Guid nit, Action<ListarComparendosPorNitRequest>? ajustar = null)
    {
        var r = new ListarComparendosPorNitRequest { NitId = nit.ToString(), Pagina = 1, Tamano = 10 };
        ajustar?.Invoke(r);
        return await api.ClienteGrpc().ListarComparendosPorNitAsync(r, Cab(empresa), cancellationToken: Ct);
    }

    private async Task<ListarResolucionesPorNitResponse> ResAsync(Guid empresa, Guid nit, Action<ListarResolucionesPorNitRequest>? ajustar = null)
    {
        var r = new ListarResolucionesPorNitRequest { NitId = nit.ToString(), Pagina = 1, Tamano = 10 };
        ajustar?.Invoke(r);
        return await api.ClienteGrpc().ListarResolucionesPorNitAsync(r, Cab(empresa), cancellationToken: Ct);
    }

    [Fact]
    public async Task HU14758_Filtros_Comparendos_TextoPorNumeroOPlaca_SinMayusculasYConComodinesEscapados()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        (await CompAsync(e, n, r => r.Q = "bog-")).Comparendos.Select(c => c.Numero).Should().BeEquivalentTo("BOG-001", "BOG-002");
        (await CompAsync(e, n, r => r.Q = "ABC")).Comparendos.Select(c => c.Numero).Should().BeEquivalentTo("BOG-001", "MED_003");
        (await CompAsync(e, n, r => r.Q = "_")).Comparendos.Select(c => c.Numero).Should().Equal("MED_003");
        (await CompAsync(e, n, r => r.Q = "%")).Total.Should().Be(0);
    }

    [Fact]
    public async Task HU14758_Filtros_Comparendos_FechasInclusivas_Estado_Oficina_Y_Combinados()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        (await CompAsync(e, n, r => (r.Desde, r.Hasta) = ("2026-01-10", "2026-02-10"))).Comparendos.Select(c => c.Numero).Should().BeEquivalentTo("BOG-001", "BOG-002");
        (await CompAsync(e, n, r => r.Desde = "2026-03-10")).Comparendos.Select(c => c.Numero).Should().Equal("MED_003");
        (await CompAsync(e, n, r => r.Estados.Add("Cobro coactivo"))).Total.Should().Be(2);
        (await CompAsync(e, n, r => r.Oficinas.Add("SDM MEDELLIN"))).Total.Should().Be(1);
        var combinado = await CompAsync(e, n, r => { r.Estados.Add("Cobro coactivo"); r.Oficinas.Add("SDM BOGOTA"); r.Q = "abc"; });
        combinado.Comparendos.Select(c => c.Numero).Should().Equal("BOG-001");
    }

    [Fact]
    public async Task HU14758_Filtros_Comparendos_TotalCuentaDespuesDeFiltrar_YOpcionesSonDelNitSinFiltros()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        var r = await CompAsync(e, n, f => f.Estados.Add("Pagado"));
        (r.Total, r.Comparendos.Count).Should().Be((1, 1));
        r.OpcionesFiltro.Estados.Should().Equal("Cobro coactivo", "Pagado");
        r.OpcionesFiltro.Oficinas.Should().Equal("SDM BOGOTA", "SDM MEDELLIN");
        var sin = await CompAsync(e, n);
        sin.Total.Should().Be(4, "sin filtros todo sigue igual");
        (r.ValorTotal, sin.ValorTotal).Should().Be(("10.00", "40.00"), "el valor total suma solo lo filtrado");
        (await CompAsync(e, n, f => f.Estados.Add("Cobro coactivo"))).ValorTotal.Should().Be("20.00");
        (await ResAsync(e, n, f => f.Estados.Add("Firme"))).ValorTotal.Should().Be("0.00", "resoluciones sin valor suman 0");
    }

    [Fact]
    public async Task HU14758_Filtros_Resoluciones_TextoPorNumeroOComparendoDeOrigen_Fechas_Estado_Oficina()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        (await ResAsync(e, n, r => r.Q = "r-2")).Resoluciones.Select(x => x.Numero).Should().Equal("R-200");
        (await ResAsync(e, n, r => r.Q = "bog")).Resoluciones.Select(x => x.Numero).Should().Equal("R-100");
        (await ResAsync(e, n, r => (r.Desde, r.Hasta) = ("2026-03-20", "2026-04-20"))).Total.Should().Be(2);
        (await ResAsync(e, n, r => r.Estados.Add("Firme"))).Total.Should().Be(2);
        var comb = await ResAsync(e, n, r => { r.Estados.Add("Firme"); r.Oficinas.Add("SDM MEDELLIN"); });
        (comb.Total, comb.Resoluciones.Single().Numero).Should().Be((1, "R-300"));
        comb.OpcionesFiltro.Estados.Should().Equal("En proceso", "Firme");
        comb.OpcionesFiltro.Oficinas.Should().Equal("SDM BOGOTA", "SDM MEDELLIN");
    }

    [Fact]
    public async Task HU14758_Filtros_VariosEstadosYOrganismos_FiltraConIN()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        var c1 = await CompAsync(e, n, r => r.Estados.AddRange(["Pagado", "Cobro coactivo"]));
        c1.Total.Should().Be(3);
        var c2 = await CompAsync(e, n, r =>
        {
            r.Estados.AddRange(["Pagado", "Inexistente"]);
            r.Oficinas.AddRange(["SDM BOGOTA", "SDM MEDELLIN"]);
        });
        c2.Comparendos.Select(x => x.Numero).Should().Equal("BOG-002");
        (await CompAsync(e, n, r => r.Oficinas.AddRange(["SDM BOGOTA", "SDM MEDELLIN"]))).Total.Should().Be(3);

        (await ResAsync(e, n, r => r.Estados.AddRange(["Firme", "En proceso"]))).Total.Should().Be(3);
        var r2 = await ResAsync(e, n, r =>
        {
            r.Estados.AddRange(["En proceso", "Firme"]);
            r.Oficinas.Add("SDM MEDELLIN");
        });
        r2.Resoluciones.Select(x => x.Numero).Should().BeEquivalentTo("R-200", "R-300");
    }

    [Theory]
    [InlineData("2026-13-01", "")]
    [InlineData("01/02/2026", "")]
    [InlineData("2026-03-01", "2026-02-01")]
    public async Task HU14758_Filtros_FechaInvalidaODesdeMayorQueHasta_EsInvalidArgument(string desde, string hasta)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (e, n) = await SembrarAsync();
        var ex = await FluentActions.Awaiting(() => CompAsync(e, n, r => (r.Desde, r.Hasta) = (desde, hasta))).Should().ThrowAsync<RpcException>();
        ex.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        var ex2 = await FluentActions.Awaiting(() => ResAsync(e, n, r => (r.Desde, r.Hasta) = (desde, hasta))).Should().ThrowAsync<RpcException>();
        ex2.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }
}
