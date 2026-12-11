using Flit.Impuestos.Api.Grpc;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Grpc.V1;
using Flit.Impuestos.Tests.Ejecucion;
using Flit.Platform.Sdk.Grpc;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (D4) — <c>ResolverContactoLiquidacion</c>: el contacto del departamento o el general de la compañía de la metadata,
/// también para una compañía que solo tiene Diagnóstico (sin configuración de Impuestos); sin contacto, <c>encontrado=false</c> sin
/// error; nunca el contacto de otra compañía.
/// </summary>
/// <example>
/// <code>
/// var r = await servicio.ResolverContactoLiquidacion(new() { DepartamentoCodigo = "25" }, new ContextoFalso(empresa, ct));
/// </code>
/// </example>
public sealed class ContactosGrpcTests
{
    [Fact]
    public async Task D4_compania_solo_con_diagnostico_recibe_su_contacto_general()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var soloDiagnostico = Guid.NewGuid();
        await ContactosDepartamentoTests.SembrarContactoAsync(api, soloDiagnostico, "General", [], aplicaTodos: true, correo: "g@empresa.test", telefono: "6011234567", ct: ct);

        var r = await Servicio(api).ResolverContactoLiquidacion(new ResolverContactoLiquidacionRequest { DepartamentoCodigo = "25" }, new ContextoFalso(soloDiagnostico, ct));

        r.Encontrado.Should().BeTrue();
        r.Nombre.Should().Be("General");
        r.Correo.Should().Be("g@empresa.test");
        r.Telefono.Should().Be("6011234567");
        r.Direccion.Should().BeEmpty();
        Guid.Parse(r.ContactoId).Should().NotBeEmpty();
    }

    [Fact]
    public async Task D4_sin_contactos_responde_encontrado_false_y_nunca_el_de_otra_compania()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var companiaB = Guid.NewGuid();
        await ContactosDepartamentoTests.SembrarContactoAsync(api, companiaB, "General B", [], aplicaTodos: true, correo: "b@empresa.test", ct: ct);

        var r = await Servicio(api).ResolverContactoLiquidacion(new ResolverContactoLiquidacionRequest { DepartamentoCodigo = "25" }, new ContextoFalso(Guid.NewGuid(), ct));

        r.Encontrado.Should().BeFalse();
        r.Nombre.Should().BeEmpty();
        r.Correo.Should().BeEmpty();
    }

    private static ImpuestosGrpcService Servicio(Flit.Impuestos.Tests.Api.ApiDePrueba api)
    {
        var scope = api.App.Services.CreateScope();
        return new(scope.ServiceProvider.GetRequiredService<AlmacenCredenciales>(), scope.ServiceProvider.GetRequiredService<IProteccionImpuestos>());
    }

    private sealed class ContextoFalso : ServerCallContext
    {
        private readonly CancellationToken _ct;

        public ContextoFalso(Guid empresa, CancellationToken ct)
        {
            _ct = ct;
            UserState["flit.serviceCaller"] = new PlatformServiceCaller("svc-diagnostico", empresa);
        }

        protected override string MethodCore => "/flit.impuestos.v1.ImpuestosService/ResolverContactoLiquidacion";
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
