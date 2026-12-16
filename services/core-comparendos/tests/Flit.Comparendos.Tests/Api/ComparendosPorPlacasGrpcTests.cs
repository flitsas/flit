using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>ADR-0102 (F5) — comparendos por placa por gRPC para Flotas: solo los de la empresa de la metadata, con scope propio.</summary>
public sealed class ComparendosPorPlacasGrpcTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Metadata Cab(string token, Guid empresa) => new() { { "authorization", $"Bearer {token}" }, { "x-flit-tenant-id", empresa.ToString() } };

    private static Comparendo Comp(Guid empresa, string placa, string numero, decimal valor, DateOnly? fecha, Action<Comparendo>? ajustar = null)
    {
        var c = new Comparendo
        {
            Id = Guid.NewGuid(), TenantId = empresa, Numero = numero, NumeroNormalizado = numero, TipoIngreso = TipoIngreso.SimitNit, Placa = placa,
            ValorCapital = valor, ValorAdicional = 0, ValorTotal = valor, FechaImposicion = fecha,
            CreadoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero), UltimoEventoEn = new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero),
        };
        ajustar?.Invoke(c);
        return c;
    }

    private async Task GuardarAsync(params Comparendo[] filas) =>
        await api.EnDbAsync(async db =>
        {
            db.AddRange(filas);
            await db.SaveChangesAsync(Ct);
        });

    private static ListarComparendosPorPlacasRequest Pedido(params string[] placas)
    {
        var r = new ListarComparendosPorPlacasRequest();
        r.Placas.AddRange(placas);
        return r;
    }

    [Fact]
    public async Task Devuelve_solo_los_comparendos_de_la_empresa_y_de_las_placas_pedidas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var otra = await EmpresaAsync(api);
        await GuardarAsync(
            Comp(empresa, "ABC123", "A-1", 100000m, new DateOnly(2026, 1, 10), c => (c.CodigoInfraccion, c.EstadoFuente) = ("C14", "Cobro coactivo")),
            Comp(empresa, "ABC123", "A-2", 200000m, new DateOnly(2026, 3, 5), c => c.Pagado = true),
            Comp(empresa, "ABC123", "A-3", 9000000m, new DateOnly(2026, 2, 1), c => (c.Activo, c.MotivoInactivacion) = (false, MotivoInactivacion.DesaparecidoFuente)),
            Comp(empresa, "DEF456", "D-1", 50000m, null),
            Comp(empresa, "ZZZ999", "Z-1", 1m, new DateOnly(2026, 1, 1)),
            Comp(otra, "ABC123", "O-1", 777m, new DateOnly(2026, 1, 1)));

        var r = await api.ClienteGrpcPlacas().ListarComparendosPorPlacasAsync(Pedido("abc123", "DEF456"), Cab(api.TokenServicio("platform.comparendos.placas", sub: "svc-flotas"), empresa), cancellationToken: Ct);

        r.Comparendos.Select(c => c.Numero).Should().Equal(["A-2", "A-1", "D-1"], "por placa y fecha descendente; sin el desaparecido, sin otra placa y sin la otra empresa");
        var a1 = r.Comparendos.Single(c => c.Numero == "A-1");
        (a1.Pendiente, a1.CodigoInfraccion, a1.EstadoJuridico, a1.Valor, a1.FechaImposicion).Should().Be((true, "C14", "Cobro coactivo", "100000.00", "2026-01-10"));
        r.Comparendos.Single(c => c.Numero == "A-2").Pendiente.Should().BeFalse("ya está pagado");
        r.Comparendos.Single(c => c.Numero == "D-1").FechaImposicion.Should().BeEmpty();
    }

    [Fact]
    public async Task Rechaza_pedidos_invalidos_y_el_token_sin_el_scope_de_placas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api);
        var cliente = api.ClienteGrpcPlacas();
        var bueno = Cab(api.TokenServicio("platform.comparendos.placas", sub: "svc-flotas"), empresa);

        (await Assert.ThrowsAsync<RpcException>(() => cliente.ListarComparendosPorPlacasAsync(Pedido(), bueno, cancellationToken: Ct).ResponseAsync)).StatusCode.Should().Be(StatusCode.InvalidArgument);
        (await Assert.ThrowsAsync<RpcException>(() => cliente.ListarComparendosPorPlacasAsync(Pedido(Enumerable.Range(0, 501).Select(i => $"P{i:0000}").ToArray()), bueno, cancellationToken: Ct).ResponseAsync)).StatusCode.Should().Be(StatusCode.InvalidArgument);
        var sinScope = Cab(api.TokenServicio("platform.comparendos.metricas", sub: "svc-tramites"), empresa);
        (await Assert.ThrowsAsync<RpcException>(() => cliente.ListarComparendosPorPlacasAsync(Pedido("ABC123"), sinScope, cancellationToken: Ct).ResponseAsync)).StatusCode.Should().BeOneOf(StatusCode.PermissionDenied, StatusCode.Unauthenticated);
    }
}
