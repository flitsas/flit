using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HU #14758 (Feature #14755, ADR-0094) — listados de comparendos y de resoluciones de un NIT por gRPC para Trámites, con el
/// mismo criterio que las tarjetas de <c>ListarMetricasPorNit</c>. La funcionalidad ya no se expone por REST en Comparendos.
/// </summary>
public sealed class ListadosPorNitGrpcTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Metadata Cabeceras(string token, Guid empresa) =>
        new() { { "authorization", $"Bearer {token}" }, { "x-flit-tenant-id", empresa.ToString() } };

    private Metadata Cab(Guid empresa) => Cabeceras(api.TokenServicio(), empresa);

    private static IdentificacionMonitoreada Nit(Guid empresa, string numero, string? titular, short? dv = null, DateTimeOffset? eliminadoEn = null) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, NumeroBase = numero, DigitoVerificacion = dv, NombreTitular = titular, Activo = eliminadoEn is null, EliminadoEn = eliminadoEn, TipoDocumento = TipoDocumento.NIT };

    private static Comparendo Comp(Guid empresa, Guid? nit, string numero, decimal valor, DateOnly? fecha = null, Action<Comparendo>? ajustar = null)
    {
        var c = new Comparendo
        {
            Id = Guid.NewGuid(),
            TenantId = empresa,
            Numero = numero,
            NumeroNormalizado = numero,
            TipoIngreso = TipoIngreso.SimitNit,
            IdentificacionMonitoreadaId = nit,
            Placa = "ABC124",
            ValorCapital = valor,
            ValorAdicional = 0,
            ValorTotal = valor,
            FechaImposicion = fecha,
            CreadoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
            UltimoEventoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
        };
        ajustar?.Invoke(c);
        return c;
    }

    private static Resolucion Res(Guid empresa, string numero, string? nitBase, decimal? valor, DateOnly? fecha = null, Guid? nit = null) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, Numero = numero, NitConsultado = nitBase, IdentificacionMonitoreadaId = nit, ValorTotal = valor, FechaResolucion = fecha, UltimaVezVistaEn = DateTimeOffset.UtcNow };

    private async Task GuardarAsync(params object[] entidades) =>
        await api.EnDbAsync(async db =>
        {
            db.AddRange(entidades);
            await db.SaveChangesAsync(Ct);
        });

    private async Task<ListarComparendosPorNitResponse> ComparendosAsync(Guid empresa, Guid nit, int pagina = 1, int tamano = 10) =>
        await api.ClienteGrpc().ListarComparendosPorNitAsync(new ListarComparendosPorNitRequest { NitId = nit.ToString(), Pagina = pagina, Tamano = tamano }, Cab(empresa), cancellationToken: Ct);

    private async Task<ListarResolucionesPorNitResponse> ResolucionesAsync(Guid empresa, Guid nit, int pagina = 1, int tamano = 10) =>
        await api.ClienteGrpc().ListarResolucionesPorNitAsync(new ListarResolucionesPorNitRequest { NitId = nit.ToString(), Pagina = pagina, Tamano = tamano }, Cab(empresa), cancellationToken: Ct);

    private static async Task<StatusCode> CodigoAsync(Func<Task> llamada)
    {
        var ex = await FluentActions.Awaiting(llamada).Should().ThrowAsync<RpcException>();
        return ex.Which.StatusCode;
    }

    [Fact]
    public async Task HU14758_AC1_ComparendosDelNit_MismoCriterioDeLaTarjeta_ConSusDatos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "900111222", "ALFA RENTING S.A.S.", 7);
        var otro = Nit(empresa, "900333444", "BETA");
        await GuardarAsync(nit, otro,
            Comp(empresa, nit.Id, "A-0001", 100000m, new DateOnly(2026, 1, 10), c => (c.CodigoInfraccion, c.DescripcionInfraccion, c.SecretariaTexto, c.EstadoFuente) = ("C02", "Estacionar en sitio prohibido", "SDM BOGOTA", "Cobro coactivo")),
            Comp(empresa, nit.Id, "A-0002", 200000m, new DateOnly(2026, 3, 5), c => c.Pagado = true),
            Comp(empresa, nit.Id, "A-0003", 300000m, null, c => (c.Activo, c.MotivoInactivacion) = (false, MotivoInactivacion.InactivadoOperador)),
            Comp(empresa, nit.Id, "A-0004", 9000000m, new DateOnly(2026, 2, 1), c => (c.Activo, c.MotivoInactivacion) = (false, MotivoInactivacion.DesaparecidoFuente)),
            Comp(empresa, otro.Id, "B-0001", 5m, new DateOnly(2026, 2, 1)),
            Comp(empresa, null, "S-0001", 7m));

        var r = await ComparendosAsync(empresa, nit.Id);

        (r.Nit.NitId, r.Nit.TipoDocumento, r.Nit.Nit, r.Nit.RazonSocial).Should().Be((nit.Id.ToString(), "NIT", "900111222-7", "ALFA RENTING S.A.S."));
        r.Comparendos.Select(c => c.Numero).Should().Equal(["A-0002", "A-0001", "A-0003"], "fecha de imposición descendente; el desaparecido de la fuente no cuenta");
        (r.Total, r.Pagina, r.Tamano).Should().Be((3, 1, 10));
        var primero = r.Comparendos.Single(c => c.Numero == "A-0001");
        (primero.FechaImposicion, primero.Placa, primero.CodigoInfraccion, primero.DescripcionInfraccion, primero.OrganismoTransito, primero.EstadoJuridico, primero.Valor)
            .Should().Be(("2026-01-10", "ABC124", "C02", "Estacionar en sitio prohibido", "SDM BOGOTA", "Cobro coactivo", "100000.00"));
        r.Comparendos.Single(c => c.Numero == "A-0003").FechaImposicion.Should().BeEmpty("sin fecha de imposición");

        var tarjeta = (await api.ClienteGrpc().ListarMetricasPorNitAsync(new ListarMetricasPorNitRequest(), Cab(empresa), cancellationToken: Ct)).Nits.Single(n => n.NitId == nit.Id.ToString());
        r.Total.Should().Be(tarjeta.CantidadComparendos, "el total del listado es el de la tarjeta");
        r.ValorTotal.Should().Be("600000.00").And.Be(tarjeta.ValorComparendos, "el valor total del listado sin filtros es el de la tarjeta");
    }

    [Fact]
    public async Task HU14758_AC2_ResolucionesDelNit_PorNumeroBase_IncluidaUnaSinIdentificacionMonitoreada()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "900555666", "GAMMA S.A.", 3);
        var otro = Nit(empresa, "900777888", "DELTA");
        await GuardarAsync(nit, otro,
            Res(empresa, "R-1", "900555666", 100m, new DateOnly(2026, 1, 1), nit.Id),
            Res(empresa, "R-2", "900555666", 250.5m, new DateOnly(2026, 2, 1)),
            Res(empresa, "R-3", "900555666", null, null),
            Res(empresa, "R-4", "900777888", 9m, new DateOnly(2026, 2, 1), otro.Id),
            Res(empresa, "R-5", null, 1m));

        var r = await ResolucionesAsync(empresa, nit.Id);

        (r.Nit.Nit, r.Nit.RazonSocial).Should().Be(("900555666-3", "GAMMA S.A."));
        r.Resoluciones.Select(x => x.Numero).Should().Equal(["R-2", "R-1", "R-3"], "fecha descendente; la R-2 no tiene identificación monitoreada y cuenta igual");
        r.Total.Should().Be(3);
        r.Resoluciones.Single(x => x.Numero == "R-2").Valor.Should().Be("250.50");
        r.Resoluciones.Single(x => x.Numero == "R-3").Valor.Should().BeEmpty("sin valor en la fuente");
        var tarjeta = (await api.ClienteGrpc().ListarMetricasPorNitAsync(new ListarMetricasPorNitRequest(), Cab(empresa), cancellationToken: Ct)).Nits.Single(n => n.NitId == nit.Id.ToString());
        r.Total.Should().Be(tarjeta.CantidadResoluciones, "el total del listado es el de la tarjeta");
        r.ValorTotal.Should().Be(tarjeta.ValorResoluciones, "el valor total del listado sin filtros es el de la tarjeta");
    }

    [Fact]
    public async Task HU14758_AC3_Paginacion_TamanosPermitidos_YPaginaFueraDeRango()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "901000111", "PAGINADO");
        var comparendos = Enumerable.Range(1, 23).Select(i => (object)Comp(empresa, nit.Id, $"P-{i:000}", i, new DateOnly(2026, 1, 1).AddDays(i)));
        var resoluciones = Enumerable.Range(1, 23).Select(i => (object)Res(empresa, $"Q-{i:000}", "901000111", i, new DateOnly(2026, 1, 1).AddDays(i)));
        await GuardarAsync([nit, .. comparendos, .. resoluciones]);

        var p1 = await ComparendosAsync(empresa, nit.Id, 1, 10);
        var p3 = await ComparendosAsync(empresa, nit.Id, 3, 10);
        var p2de20 = await ComparendosAsync(empresa, nit.Id, 2, 20);
        var invalido = await ComparendosAsync(empresa, nit.Id, 0, 7);
        var fuera = await ComparendosAsync(empresa, nit.Id, 9, 10);

        (p1.Comparendos.Count, p1.Total).Should().Be((10, 23));
        p1.Comparendos[0].Numero.Should().Be("P-023", "el más reciente primero");
        p3.Comparendos.Should().HaveCount(3);
        (p2de20.Comparendos.Count, p2de20.Tamano).Should().Be((3, 20));
        (invalido.Pagina, invalido.Tamano, invalido.Comparendos.Count).Should().Be((1, 10, 10), "página menor que 1 es 1; tamaño fuera de 10/20/30/50 es 10");
        (fuera.Comparendos, fuera.Total).Should().BeEquivalentTo((new List<ComparendoNit>(), 23));

        var r2 = await ResolucionesAsync(empresa, nit.Id, 2, 10);
        (r2.Resoluciones.Count, r2.Total, r2.Pagina).Should().Be((10, 23, 2));
        (await ResolucionesAsync(empresa, nit.Id, 1, 50)).Resoluciones.Should().HaveCount(23);
        (p1.ValorTotal, p3.ValorTotal, r2.ValorTotal).Should().Be(("276.00", "276.00", "276.00"), "el valor total es el de todos los registros, no el de la página");
    }

    [Fact]
    public async Task HU14758_AC4_NitEliminadoAjenoOInexistente_DaNotFound()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var otra = await EmpresaAsync(api);
        var eliminado = Nit(empresa, "902000111", "ELIMINADO", eliminadoEn: DateTimeOffset.UtcNow);
        var ajeno = Nit(otra, "902000222", "AJENO");
        await GuardarAsync(eliminado, ajeno, Comp(empresa, eliminado.Id, "E-1", 1m), Res(empresa, "RE-1", "902000111", 1m));

        foreach (var id in new[] { eliminado.Id, ajeno.Id, Guid.NewGuid() })
        {
            (await CodigoAsync(() => ComparendosAsync(empresa, id))).Should().Be(StatusCode.NotFound);
            (await CodigoAsync(() => ResolucionesAsync(empresa, id))).Should().Be(StatusCode.NotFound);
        }
    }

    [Fact]
    public async Task HU14758_AC5_Seguridad_SinTokenScopeOAudiencia_SeRechaza_YElIdDebeSerUuid()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "903000111", "SEGURO");
        await GuardarAsync(nit);
        var pedido = new ListarComparendosPorNitRequest { NitId = nit.Id.ToString() };

        async Task<StatusCode> Codigo(Metadata cabeceras) => await CodigoAsync(() => api.ClienteGrpc().ListarComparendosPorNitAsync(pedido, cabeceras, cancellationToken: Ct).ResponseAsync);

        (await Codigo(new Metadata { { "x-flit-tenant-id", empresa.ToString() } })).Should().Be(StatusCode.Unauthenticated, "sin token");
        (await Codigo(Cabeceras(api.TokenServicio(scope: "platform.comparendos.admin"), empresa))).Should().Be(StatusCode.PermissionDenied, "el scope de administración no lee métricas");
        (await Codigo(Cabeceras(api.Token(new UsuarioDePrueba(empresa, [])), empresa))).Should().Be(StatusCode.Unauthenticated, "un token de usuario nunca sirve");
        (await CodigoAsync(() => api.ClienteGrpc().ListarResolucionesPorNitAsync(new ListarResolucionesPorNitRequest { NitId = nit.Id.ToString() }, Cabeceras(api.TokenServicio(scope: "platform.consultas"), empresa), cancellationToken: Ct).ResponseAsync))
            .Should().Be(StatusCode.PermissionDenied);
        (await CodigoAsync(() => api.ClienteGrpc().ListarComparendosPorNitAsync(new ListarComparendosPorNitRequest { NitId = "no-uuid" }, Cab(empresa), cancellationToken: Ct).ResponseAsync))
            .Should().Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task HU14758_AC6_YaNoHayRestDeResolucionesNiDeAdministracionDeNits()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.MonitoreoVer, Permisos.MonitoreoGestionar]));
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

        (await cliente.GetAsync("/api/v1/comparendos/comparendos/resoluciones", Ct)).StatusCode.Should().BeOneOf(System.Net.HttpStatusCode.NotFound, System.Net.HttpStatusCode.MethodNotAllowed);
        (await super.GetAsync($"/api/v1/comparendos/admin/empresas/{empresa}/monitoreo/nits", Ct)).StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
        (await cliente.DeleteAsync($"/api/v1/comparendos/monitoreo/nits/{Guid.NewGuid()}", Ct)).StatusCode.Should().BeOneOf(System.Net.HttpStatusCode.NotFound, System.Net.HttpStatusCode.MethodNotAllowed);
    }
}
