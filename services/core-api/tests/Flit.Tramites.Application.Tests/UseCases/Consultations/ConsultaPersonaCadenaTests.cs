using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Consultations;

/// <summary>
/// Persona sin datos en el RUNT: en la consulta de conductor «sin datos» también pregunta al siguiente
/// proveedor, y la mezcla «sin datos + falla» se informa como «sin datos».
/// </summary>
public sealed class ConsultaPersonaCadenaTests
{
    private const string Kyverum = "kyverum_runt_conductor";
    private const string Verifik = "verifik_conductor";

    public enum Caso { Nombre, SinDatos, Falla }

    [Theory]
    [InlineData(Caso.Nombre, Caso.Falla, Kyverum, RespuestaPersona.ConDatos, 0)]
    [InlineData(Caso.SinDatos, Caso.Nombre, Verifik, RespuestaPersona.ConDatos, 1)]
    [InlineData(Caso.Falla, Caso.Nombre, Verifik, RespuestaPersona.ConDatos, 1)]
    [InlineData(Caso.SinDatos, Caso.SinDatos, Kyverum, RespuestaPersona.SinDatos, 1)]
    [InlineData(Caso.SinDatos, Caso.Falla, Kyverum, RespuestaPersona.SinDatos, 1)]
    [InlineData(Caso.Falla, Caso.SinDatos, Verifik, RespuestaPersona.SinDatos, 1)]
    [InlineData(Caso.Falla, Caso.Falla, Verifik, RespuestaPersona.Falla, 1)]
    public async Task CadenaDePersona(
        Caso primero, Caso segundo, string proveedorEsperado, RespuestaPersona esperada, int llamadasAlSegundo)
    {
        var kyverum = new Stub(Kyverum, Resultado(Kyverum, primero));
        var verifik = new Stub(Verifik, Resultado(Verifik, segundo));
        var resolver = new ConsultationProviderChainResolver(new Registro(kyverum, verifik), new ConsultationChainOptions());

        var result = await resolver.ConsultAsync(ConsultationKind.Conductor, Ctx, null, TestContext.Current.CancellationToken);

        result.Provider.Should().Be(proveedorEsperado);
        ConsultaPersonaClasificacion.Clasificar(result).Should().Be(esperada);
        verifik.Calls.Should().Be(llamadasAlSegundo);
    }

    [Fact]
    public async Task OtrosTiposDeConsulta_UnaRespuestaSinErrorSigueSiendoDefinitiva()
    {
        var kyverum = new Stub("kyverum_runt", Resultado("kyverum_runt", Caso.SinDatos));
        var verifik = new Stub("verifik", Resultado("verifik", Caso.Nombre));
        var resolver = new ConsultationProviderChainResolver(new Registro(kyverum, verifik), new ConsultationChainOptions());

        var result = await resolver.ConsultAsync(ConsultationKind.VehiclePlate, Ctx, null, TestContext.Current.CancellationToken);

        result.Provider.Should().Be("kyverum_runt");
        verifik.Calls.Should().Be(0);
    }

    [Fact]
    public void ClaveRetirada_GuardadaEnLaEmpresa_SeIgnora()
    {
        var resolver = new ConsultationProviderChainResolver(new Registro(), new ConsultationChainOptions());
        var tenantOverride = new ConsultationTenantOverride(
            new Dictionary<string, ConsultationChainSelection>
            {
                ["conductor"] = new(ConsultationChainOptions.RetiredManualConductorProvider, [Verifik]),
            },
            FailoverTimeoutMs: null);

        resolver.ResolveChain(ConsultationKind.Conductor, tenantOverride).Should().Equal(Verifik);
    }

    [Fact]
    public async Task TrasSinDatos_UnProveedorSimuladoNoAportaPersona()
    {
        var kyverum = new Stub(Kyverum, Resultado(Kyverum, Caso.SinDatos));
        var simulado = new Stub(Verifik, Resultado(Verifik, Caso.Nombre) with { Simulado = true });
        var resolver = new ConsultationProviderChainResolver(new Registro(kyverum, simulado), new ConsultationChainOptions());

        var result = await resolver.ConsultAsync(ConsultationKind.Conductor, Ctx, null, TestContext.Current.CancellationToken);

        result.Provider.Should().Be(Kyverum);
        ConsultaPersonaClasificacion.Clasificar(result).Should().Be(RespuestaPersona.SinDatos);
        result.HydratedFields.Should().BeEmpty();
    }

    [Fact]
    public void ErrorDeEntrada_NoCuentaComoSinDatos()
    {
        var result = new ConsultationResult(Verifik, "yellow",
            [new ConsultationCheck("input", "Datos de consulta", "unknown", Verifik, "x")], []);

        ConsultaPersonaClasificacion.Clasificar(result).Should().Be(RespuestaPersona.Falla);
    }

    private static ConsultationContext Ctx =>
        new(Guid.NewGuid(), Guid.NewGuid(), "conductor", new Dictionary<string, string?>());

    private static ConsultationResult Resultado(string provider, Caso caso) => caso switch
    {
        Caso.Nombre => new(provider, "green",
            [new ConsultationCheck("conductor_identidad", "Persona en RUNT", "ok", provider, null)],
            [new HydratedField("person_full_name", "ANA PEREZ", null)]),
        Caso.SinDatos => new(provider, "yellow",
            [new ConsultationCheck("conductor", "Persona en RUNT", "unknown", provider, "no encontrada")], []),
        _ => new(provider, "red",
            [new ConsultationCheck("provider", "Consulta", "error", provider, "falla")], []),
    };

    private sealed class Stub(string key, ConsultationResult result) : IConsultationProvider
    {
        public int Calls { get; private set; }

        public string Key => key;

        public Task<ConsultationResult> ConsultAsync(ConsultationContext ctx, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private sealed class Registro(params IConsultationProvider[] providers) : IConsultationProviderRegistry
    {
        public IConsultationProvider? Resolve(string providerKey) =>
            providers.FirstOrDefault(p => p.Key == providerKey);
    }
}
