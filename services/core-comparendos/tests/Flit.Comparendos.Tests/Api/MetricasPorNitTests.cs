using Flit.Comparendos.Api.Modulos.Reportes;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>HU #14761 (Feature #14760, ADR-0094) — métricas por NIT por gRPC para el dashboard de Trámites.</summary>
public sealed class MetricasPorNitTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Metadata Cabeceras(string token, Guid? empresa) =>
        new() { { "authorization", $"Bearer {token}" }, { "x-flit-tenant-id", (empresa ?? Guid.NewGuid()).ToString() } };

    private static IdentificacionMonitoreada Nit(Guid empresa, string numero, string? titular, short? dv = null, bool activo = true, DateTimeOffset? eliminadoEn = null, TipoDocumento tipo = TipoDocumento.NIT) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, NumeroBase = numero, DigitoVerificacion = dv, NombreTitular = titular, Activo = activo, EliminadoEn = eliminadoEn, TipoDocumento = tipo };

    private static Comparendo Comp(Guid empresa, Guid? nit, string numero, decimal valor, Action<Comparendo>? ajustar = null)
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
            CreadoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
            UltimoEventoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
        };
        ajustar?.Invoke(c);
        return c;
    }

    private async Task GuardarAsync(params object[] entidades) =>
        await api.EnDbAsync(async db =>
        {
            db.AddRange(entidades);
            await db.SaveChangesAsync(Ct);
        });

    private async Task<ListarMetricasPorNitResponse> ListarAsync(Guid empresa) =>
        await api.ClienteGrpc().ListarMetricasPorNitAsync(new ListarMetricasPorNitRequest(), Cabeceras(api.TokenServicio(), empresa), cancellationToken: Ct);

    [Fact]
    public async Task AC1_MetricasPorNit_UnaFilaPorNit_ConRazonSocial_ValorYCantidad()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var (a, b) = (Nit(empresa, "900111222", "ALFA S.A.S.", 7), Nit(empresa, "900333444", "BETA LTDA"));
        await GuardarAsync(a, b, Comp(empresa, a.Id, "A-0001", 600000m), Comp(empresa, a.Id, "A-0002", 150500.50m), Comp(empresa, b.Id, "B-0001", 1000000m));

        var r = await ListarAsync(empresa);

        r.Nits.Should().HaveCount(2);
        var alfa = r.Nits.Single(n => n.Nit == "900111222-7");
        (alfa.NitId, alfa.TipoDocumento, alfa.RazonSocial).Should().Be((a.Id.ToString(), "NIT", "ALFA S.A.S."));
        (alfa.ValorComparendos, alfa.CantidadComparendos).Should().Be(("750500.50", 2));
        (alfa.ValorResoluciones, alfa.CantidadResoluciones).Should().Be(("0.00", 0), "sin resoluciones el contrato trae los campos en 0");
        var beta = r.Nits.Single(n => n.Nit == "900333444");
        (beta.RazonSocial, beta.ValorComparendos, beta.CantidadComparendos).Should().Be(("BETA LTDA", "1000000.00", 1));
        r.Nits.Select(n => n.Nit).Should().Equal(["900333444", "900111222-7"], "ordenados por valor, mayor primero");
    }

    [Fact]
    public async Task AC1_LasResoluciones_VienenDelPuntoDeExtension()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "900555666", "GAMMA S.A.");
        await GuardarAsync(nit, Comp(empresa, nit.Id, "G-0001", 100m));

        var filas = await api.EnDbAsync(async db =>
            await new ServicioMetricasPorNit(db, new ResolucionesFalsas(nit.Id, new ResumenResoluciones(2500m, 3))).ListarAsync(empresa, Ct));

        var fila = filas.Single();
        (fila.ValorComparendos, fila.CantidadComparendos, fila.ValorResoluciones, fila.CantidadResoluciones).Should().Be((100m, 1, 2500m, 3));
    }

    [Fact]
    public async Task AC2_ReglaFlit1_SumaTodosMenosElNoEncontradoEnLaFuente()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var nit = Nit(empresa, "900777888", "DELTA S.A.S.");
        await GuardarAsync(nit,
            Comp(empresa, nit.Id, "D-0001", 100000m),
            Comp(empresa, nit.Id, "D-0002", 200000m, c => c.Pagado = true),
            Comp(empresa, nit.Id, "D-0003", 300000m, c => (c.TieneDp, c.FechaPrescripcion) = (true, new DateOnly(2026, 1, 1))),
            Comp(empresa, nit.Id, "D-0004", 400000m, c => (c.Activo, c.MotivoInactivacion) = (false, MotivoInactivacion.InactivadoOperador)),
            Comp(empresa, nit.Id, "D-0005", 9000000m, c => (c.Activo, c.MotivoInactivacion) = (false, MotivoInactivacion.DesaparecidoFuente)));

        var fila = (await ListarAsync(empresa)).Nits.Single();

        (fila.ValorComparendos, fila.CantidadComparendos).Should().Be(("1000000.00", 4), "pagados, prescritos y con DP cuentan; solo el «No encontrado en fuente» queda fuera");
    }

    [Fact]
    public async Task AC3_NitSinDatos_AparecaConCero()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var vacio = Nit(empresa, "900999000", "SIN MOVIMIENTO S.A.S.");
        await GuardarAsync(vacio);

        var fila = (await ListarAsync(empresa)).Nits.Single();

        (fila.NitId, fila.ValorComparendos, fila.CantidadComparendos, fila.ValorResoluciones, fila.CantidadResoluciones)
            .Should().Be((vacio.Id.ToString(), "0.00", 0, "0.00", 0));
    }

    [Fact]
    public async Task AC4_SinNitYNitEliminado_NoGeneranFila_ElDesactivadoSiConserva_NiSeMezclanEmpresas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var otra = await EmpresaAsync(api);
        var vigente = Nit(empresa, "901000111", "VIGENTE S.A.S.");
        var eliminado = Nit(empresa, "901000222", "ELIMINADO S.A.S.", activo: false, eliminadoEn: DateTimeOffset.UtcNow);
        var desactivado = Nit(empresa, "901000444", "DESACTIVADO S.A.S.", activo: false);
        var persona = Nit(empresa, "1020304050", "PERSONA", tipo: TipoDocumento.CC);
        var ajeno = Nit(otra, "901000333", "AJENO S.A.S.");
        await GuardarAsync(vigente, eliminado, desactivado, persona, ajeno,
            Comp(empresa, vigente.Id, "E-0001", 10m),
            Comp(empresa, null, "E-0002", 20m),
            Comp(empresa, eliminado.Id, "E-0003", 30m),
            Comp(empresa, desactivado.Id, "E-0005", 50m),
            Comp(otra, ajeno.Id, "E-0004", 40m));

        var r = await ListarAsync(empresa);

        // Sin fila «Sin NIT», sin el NIT eliminado ni NITs de otra empresa (HU #14761: las personas sí tienen tarjeta);
        // el NIT solo desactivado (Activo=false, EliminadoEn=null) conserva su tarjeta.
        r.Nits.Select(n => n.Nit).Should().BeEquivalentTo(["901000111", "901000444", "1020304050"]);
        r.Nits.Single(n => n.Nit == "901000111").CantidadComparendos.Should().Be(1);
        r.Nits.Single(n => n.Nit == "901000444").CantidadComparendos.Should().Be(1);
    }

    [Fact]
    public async Task HU14761_Integracion_ResolucionesReales_SeAsignanPorNumeroBase_SinMezclarEmpresas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var otra = await EmpresaAsync(api);
        var conDv = Nit(empresa, "900123456", "CON RESOLUCIONES S.A.S.", 3);
        var sinRes = Nit(empresa, "900654321", "SIN RESOLUCIONES S.A.S.");
        var ajeno = Nit(otra, "900123456", "MISMO NUMERO OTRA EMPRESA");
        await GuardarAsync(conDv, sinRes, ajeno,
            Resol(empresa, "R-1", "900123456", 1000m), Resol(empresa, "R-2", "900123456", 2500.50m),
            Resol(empresa, "R-3", null, 777m), Resol(otra, "R-4", "900123456", 9999m));

        var r = await ListarAsync(empresa);

        var fila = r.Nits.Single(n => n.Nit == "900123456-3");
        (fila.CantidadResoluciones, fila.ValorResoluciones).Should().Be((2, "3500.50"));
        var vacia = r.Nits.Single(n => n.Nit == "900654321");
        (vacia.CantidadResoluciones, vacia.ValorResoluciones).Should().Be((0, "0.00"), "la resolución sin NIT no se asigna a ninguna tarjeta");
        var deOtra = await ListarAsync(otra);
        (deOtra.Nits.Single().CantidadResoluciones, deOtra.Nits.Single().ValorResoluciones).Should().Be((1, "9999.00"));
    }

    [Fact]
    public async Task HU14761_SinRazonSocial_UsaElNombreDelTitularDelComparendo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var sin = Nit(empresa, "900888111", null, 1);
        var vacio = Nit(empresa, "900888222", "  ");
        var con = Nit(empresa, "900888333", "REGISTRADA S.A.S.");
        var ninguno = Nit(empresa, "900888444", null);
        await GuardarAsync(sin, vacio, con, ninguno,
            Comp(empresa, sin.Id, "N-0001", 10m, c => { c.NombreInfractor = "TITULAR ANTIGUO"; c.CreadoEn = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero); }),
            Comp(empresa, sin.Id, "N-0002", 10m, c => c.NombreInfractor = "TITULAR RECIENTE"),
            Comp(empresa, vacio.Id, "N-0003", 10m, c => c.NombreInfractor = "OTRO TITULAR"),
            Comp(empresa, con.Id, "N-0004", 10m, c => c.NombreInfractor = "NOMBRE DEL COMPARENDO"));

        var r = await ListarAsync(empresa);

        r.Nits.Single(n => n.NitId == sin.Id.ToString()).RazonSocial.Should().Be("TITULAR RECIENTE");
        r.Nits.Single(n => n.NitId == vacio.Id.ToString()).RazonSocial.Should().Be("OTRO TITULAR");
        r.Nits.Single(n => n.NitId == con.Id.ToString()).RazonSocial.Should().Be("REGISTRADA S.A.S.", "la registrada se respeta");
        r.Nits.Single(n => n.NitId == ninguno.Id.ToString()).RazonSocial.Should().BeEmpty();
        var listado = await api.ClienteGrpc().ListarComparendosPorNitAsync(new ListarComparendosPorNitRequest { NitId = sin.Id.ToString() }, Cabeceras(api.TokenServicio(), empresa), cancellationToken: Ct);
        listado.Nit.RazonSocial.Should().Be("TITULAR RECIENTE");
    }

    [Fact]
    public async Task HU14758_TarjetaYListado_CuentanLoMismo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var otra = await EmpresaAsync(api);
        var vigente = Nit(empresa, "900777111", "VIGENTE S.A.S.", 4);
        var eliminado = Nit(empresa, "900777222", "ELIMINADO S.A.S.", activo: false, eliminadoEn: DateTimeOffset.UtcNow);
        var ajeno = Nit(otra, "900777333", "AJENO S.A.S.");
        // Sin IdentificacionMonitoreadaId: lo que cuenta la tarjeta es NitConsultado == NumeroBase.
        await GuardarAsync(vigente, eliminado, ajeno,
            Resol(empresa, "L-1", "900777111", 100m), Resol(empresa, "L-2", "900777111", 200m),
            Resol(empresa, "L-3", "900777222", 300m), Resol(otra, "L-4", "900777333", 400m));
        var tarjeta = (await ListarAsync(empresa)).Nits.Single(n => n.Nit == "900777111-4");
        async Task<ListarResolucionesPorNitResponse> ListadoAsync(Guid id) =>
            await api.ClienteGrpc().ListarResolucionesPorNitAsync(new ListarResolucionesPorNitRequest { NitId = id.ToString() }, Cabeceras(api.TokenServicio(), empresa), cancellationToken: Ct);

        (await ListadoAsync(vigente.Id)).Total.Should().Be(tarjeta.CantidadResoluciones).And.Be(2);
        foreach (var id in new[] { eliminado.Id, ajeno.Id })
        {
            var ex = await FluentActions.Awaiting(() => ListadoAsync(id)).Should().ThrowAsync<RpcException>();
            ex.Which.StatusCode.Should().Be(StatusCode.NotFound, "un NIT eliminado o de otra empresa no tiene tarjeta ni listado");
        }
    }

    [Fact]
    public async Task HU14761_TodosLosTiposDeDocumento_UnaCcConComparendosYResolucionesApareceConSuTipo_ElNitSigueConDv()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var cc = Nit(empresa, "1020304050", "PERSONA", dv: 3, tipo: TipoDocumento.CC);
        var nit = Nit(empresa, "900111222", "ALFA", 7);
        await GuardarAsync(cc, nit, Comp(empresa, cc.Id, "C-0001", 100m), Comp(empresa, nit.Id, "N-0001", 200m),
            Resol(empresa, "R-CC", "1020304050", 40m), Resol(empresa, "R-NIT", "900111222", 60m));

        var r = await ListarAsync(empresa);

        var tCc = r.Nits.Single(n => n.NitId == cc.Id.ToString());
        (tCc.TipoDocumento, tCc.Nit, tCc.CantidadComparendos, tCc.CantidadResoluciones).Should().Be(("CC", "1020304050", 1, 1));
        var tNit = r.Nits.Single(n => n.NitId == nit.Id.ToString());
        (tNit.TipoDocumento, tNit.Nit, tNit.CantidadResoluciones).Should().Be(("NIT", "900111222-7", 1));
    }

    private static Resolucion Resol(Guid empresa, string numero, string? nit, decimal valor) =>
        new() { Id = Guid.NewGuid(), TenantId = empresa, Numero = numero, NitConsultado = nit, ValorTotal = valor, UltimaVezVistaEn = DateTimeOffset.UtcNow };

    [Fact]
    public async Task AC5_SinTokenDeServicioOSinElScope_SeRechaza()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();

        async Task<StatusCode> Codigo(Metadata cabeceras)
        {
            var ex = await FluentActions.Awaiting(() => api.ClienteGrpc().ListarMetricasPorNitAsync(new ListarMetricasPorNitRequest(), cabeceras, cancellationToken: Ct).ResponseAsync)
                .Should().ThrowAsync<RpcException>();
            return ex.Which.StatusCode;
        }

        (await Codigo(new Metadata { { "x-flit-tenant-id", empresa.ToString() } })).Should().Be(StatusCode.Unauthenticated, "sin token");
        (await Codigo(Cabeceras(api.TokenServicio(scope: "platform.consultas"), empresa))).Should().Be(StatusCode.PermissionDenied, "scope de otro servicio");
        (await Codigo(Cabeceras(api.TokenServicio(audiencia: "tramites"), empresa))).Should().Be(StatusCode.Unauthenticated, "audiencia de otro servicio: la autenticación del servicio ni siquiera lo acepta");
        (await Codigo(Cabeceras(api.Token(new UsuarioDePrueba(empresa, [])), empresa))).Should().Be(StatusCode.Unauthenticated, "un token de usuario nunca sirve");
        (await Codigo(new Metadata { { "authorization", $"Bearer {api.TokenServicio()}" } })).Should().Be(StatusCode.InvalidArgument, "sin la empresa en la metadata");
    }

    private sealed class ResolucionesFalsas(Guid nit, ResumenResoluciones resumen) : IFuenteResolucionesPorNit
    {
        public Task<IReadOnlyDictionary<Guid, ResumenResoluciones>> ResumenPorNitAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ResumenResoluciones>>(new Dictionary<Guid, ResumenResoluciones> { [nit] = resumen });
    }
}
