using Flit.Impuestos.Api.Grpc;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Grpc.V1;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Resultados;
using Flit.Platform.Sdk.Grpc;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using L = Flit.Impuestos.Tests.Flota.ListadoPlacasTests;
using R = Flit.Impuestos.Tests.Resultados.EntornoResultados;
using Status = Grpc.Core.Status;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// ADR-0102 (F5) — <c>ListarSituacionPorPlacas</c>: la situación del impuesto de las placas pedidas, con la misma clasificación del listado de la
/// flota (conDeuda incluye las coactivo con deuda); solo las placas de la empresa de la metadata, nunca las de otra.
/// </summary>
public sealed class SituacionPorPlacasGrpcTests
{
    private static readonly DateTimeOffset Hoy = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    private static ImpuestosPlacasGrpcService Servicio(ApiDePrueba api) =>
        ActivatorUtilities.CreateInstance<ImpuestosPlacasGrpcService>(api.App.Services.CreateScope().ServiceProvider);

    private static ListarSituacionPorPlacasRequest Pedido(params string[] placas)
    {
        var r = new ListarSituacionPorPlacasRequest();
        r.Placas.AddRange(placas);
        return r;
    }

    [Fact]
    public async Task Devuelve_la_situacion_de_cada_placa_pedida_con_la_clasificacion_del_listado()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioSituacionesAsync(api, ct);

        var r = await Servicio(api).ListarSituacionPorPlacas(Pedido("deu001", "DEU002", "PAZ001", "COA001", "NOEXISTE"), new Contexto(flota.Empresa, ct));

        var porPlaca = r.Placas.ToDictionary(p => p.Placa);
        porPlaca.Keys.Should().BeEquivalentTo(["DEU001", "DEU002", "PAZ001", "COA001"], "una placa que la empresa no tiene en Impuestos no viene");
        (porPlaca["DEU001"].Situacion, porPlaca["DEU001"].ConDeuda, porPlaca["DEU001"].TotalAPagar).Should().Be(("CON_DEUDA", true, "500.00"));
        (porPlaca["DEU002"].ConDeuda, porPlaca["DEU002"].TotalAPagar).Should().Be((true, string.Empty), "con deuda sin valor del portal");
        (porPlaca["PAZ001"].Situacion, porPlaca["PAZ001"].ConDeuda).Should().Be(("AL_DIA", false));
        (porPlaca["COA001"].Situacion, porPlaca["COA001"].ConDeuda).Should().Be(("COACTIVO", true), "el coactivo con deuda también cuenta como deuda");
    }

    [Fact]
    public async Task No_devuelve_placas_de_otra_compania_y_rechaza_pedidos_invalidos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await R.ConApiAsync(reloj: new RelojDePrueba(Hoy));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var flota = await L.EscenarioSituacionesAsync(api, ct);
        var ajena = await L.AjenaConCoactivoAsync(api, ct);

        var deLaAjena = await Servicio(api).ListarSituacionPorPlacas(Pedido("DEU001", "COA001", "AJE001", "PAZ001"), new Contexto(ajena.Empresa, ct));
        var deLaPropia = await Servicio(api).ListarSituacionPorPlacas(Pedido("AJE001", "COA001"), new Contexto(flota.Empresa, ct));
        var sinPlacas = await FluentActions.Awaiting(() => Servicio(api).ListarSituacionPorPlacas(Pedido(), new Contexto(flota.Empresa, ct))).Should().ThrowAsync<RpcException>();
        var demasiadas = await FluentActions.Awaiting(() => Servicio(api).ListarSituacionPorPlacas(Pedido([.. Enumerable.Range(0, 501).Select(i => $"P{i:0000}")]), new Contexto(flota.Empresa, ct))).Should().ThrowAsync<RpcException>();

        var ajenas = deLaAjena.Placas.ToDictionary(p => p.Placa);
        ajenas.Keys.Should().BeEquivalentTo(["DEU001", "COA001", "AJE001"], "la ajena solo ve las suyas: PAZ001 es de la otra empresa");
        ajenas["AJE001"].TotalAPagar.Should().Be("9000.00", "el total es el de la ajena, no el de la propia");
        ajenas["COA001"].TotalAPagar.Should().Be("7000.00");
        deLaPropia.Placas.Select(p => p.Placa).Should().Equal("COA001").And.NotContain("AJE001", "AJE001 es de la otra empresa");
        deLaPropia.Placas[0].TotalAPagar.Should().Be("100.00", "COA001 de la propia, no los 7000 de la ajena");
        sinPlacas.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
        demasiadas.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }

    private sealed class Contexto : ServerCallContext
    {
        private readonly CancellationToken _ct;

        public Contexto(Guid empresa, CancellationToken ct)
        {
            _ct = ct;
            UserState["flit.serviceCaller"] = new PlatformServiceCaller("svc-flotas", empresa);
        }

        protected override string MethodCore => "/flit.impuestos.v1.ImpuestosPlacasService/ListarSituacionPorPlacas";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "ipv4:127.0.0.1:0";
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => _ct;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
