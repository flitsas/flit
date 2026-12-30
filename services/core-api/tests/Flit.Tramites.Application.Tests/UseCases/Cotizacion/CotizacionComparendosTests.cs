using Flit.Tramites.Domain.Certifications;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using FluentAssertions;
using Xunit;
using static Flit.Tramites.Application.Tests.UseCases.Cotizacion.CotizacionDobles;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15301 — a quién se consultan los comparendos y con qué datos (contrato F4a §3.4, CF-8, SF-11 y SF-17).
/// Uso de ejemplo: <c>resolver.ResolverAsync(solicitud, quotedAt, ct)</c> y mirar <c>Insumos.Comparendos</c>.
/// </summary>
public sealed class CotizacionComparendosTests
{
    private readonly CotizacionDobles _d = new();

    private static CotizacionDocumento Doc(string numero, string tipo = "CC") => new(tipo, numero);

    private async Task<CotizacionCalculada> CalcularAsync(CotizacionSolicitud solicitud) =>
        CotizadorCompaniaCalculator.Calcular(await _d.InsumosAsync(solicitud));

    private static CotizacionRubro Rubro(CotizacionCalculada c) => c.Rubros.Single(r => r.Concepto == "fines");

    [Fact]
    public async Task AC1_ConsultaVehiculoCompradorYVendedor_ConLosDatosMinimos()
    {
        await _d.InsumosAsync(Traspaso() with { Compradores = [Doc("900", "NIT")] });

        _d.Multas.Select(m => (m.Proveedor, string.Join(';', m.Contexto.FieldValues.Select(f => $"{f.Key}={f.Value}"))))
            .Should().BeEquivalentTo(
            [
                ("verifik_simit", "plate=ABC123"),
                ("kyverum_fines", "owner_document_type=NIT;owner_document_number=900"),
                ("verifik_simit", "owner_document_type=CC;owner_document_number=100"),
            ]);
        _d.Multas.Should().OnlyContain(m => m.Contexto.TenantId == Empresa && m.Contexto.InstanceId == Tramite);
    }

    [Fact]
    public async Task FuenteInternaDeLaEmpresa_ValeParaPersonas_LaPlacaSigueEnVerifik()
    {
        _d.FuenteMultas = "internal";

        await _d.InsumosAsync(Traspaso());

        _d.Multas.Select(m => (m.Proveedor, PorPlaca: m.Contexto.FieldValues.ContainsKey("plate")))
            .Should().BeEquivalentTo([("verifik_simit", true), ("flit_fines", false), ("flit_fines", false)]);
    }

    [Fact]
    public async Task ConsultaATodosLosCopropietarios()
    {
        _d.AlConsultarMultas = (p, c, _) => Task.FromResult(
            c.FieldValues.TryGetValue("owner_document_number", out var n) ? ConMultas(p, ($"N{n}", 1_000m)) : SinMultas(p));

        var resultado = await CalcularAsync(Traspaso() with
        {
            Compradores = [Doc("1"), Doc("2"), Doc("3"), Doc("4")],
            Vendedores = [Doc("5"), Doc("6")],
        });

        _d.Multas.Should().HaveCount(7);
        Rubro(resultado).ValorCop.Should().Be(6_000);
    }

    [Fact]
    public async Task PersonaEnDosRolesORepetida_SeConsultaUnaVez()
    {
        var insumos = await _d.InsumosAsync(Traspaso() with
        {
            Compradores = [Doc("100"), Doc(" 100 ", "cc")],
            Vendedores = [Doc("100")],
        });

        _d.Multas.Should().HaveCount(2, "la placa y la persona");
        insumos.Comparendos.Consultas.Should().Contain(c =>
            c.Roles.Contains(ComparendosRol.Comprador) && c.Roles.Contains(ComparendosRol.Vendedor));
        insumos.Comparendos.Compradores.Should().Be(1);
        CotizadorCompaniaCalculator.Calcular(insumos).FuentesComparendos.Should().OnlyContain(f => f.Estado == "answered");
    }

    [Fact]
    public async Task MismoNumeroConOtroTipoDeDocumento_SonDosPersonas()
    {
        var insumos = await _d.InsumosAsync(Traspaso() with { Compradores = [Doc("7"), Doc("7", "CE")] });

        insumos.Comparendos.Compradores.Should().Be(2);
        _d.Multas.Should().HaveCount(4);
    }

    [Theory]
    [InlineData("comprador")]
    [InlineData("vendedor")]
    public async Task UnaPersonaSinDocumento_NoSeConsultaYDejaElRubroNoDisponible(string quien)
    {
        CotizacionDocumento[] conUnoIncompleto = [Doc("1"), new(null, "2")];
        var solicitud = Traspaso();

        var resultado = await CalcularAsync(quien == "comprador"
            ? solicitud with { Compradores = conUnoIncompleto }
            : solicitud with { Vendedores = conUnoIncompleto });

        _d.Multas.Should().HaveCount(3);
        Rubro(resultado).Motivo.Should().Be("comparendos_consulta_fallida");
    }

    [Fact]
    public async Task SinCompradores_EsConsultaFallida() =>
        Rubro(await CalcularAsync(Traspaso() with { Compradores = [] })).Motivo.Should().Be("comparendos_consulta_fallida");

    [Theory]
    [InlineData("2", "excepcion")]
    [InlineData("2", "cancelada")]
    [InlineData("2", "tarda")]
    [InlineData("4", "excepcion")]
    [InlineData("4", "provider")]
    public async Task DosCompradoresYDosVendedores_UnaFalla_LasDemasSiguen(string fallida, string caso)
    {
        _d.Opciones.Tiempos.Comparendos = TimeSpan.FromMilliseconds(500);
        _d.AlConsultarMultas = async (p, c, ct) =>
        {
            if (!c.FieldValues.TryGetValue("owner_document_number", out var numero) || numero != fallida)
                return ConMultas(p, ($"N{numero}", 1_000m));
            if (caso == "tarda")
                await Task.Delay(TimeSpan.FromMinutes(5), ct);
            return caso switch
            {
                "provider" => SoloCheck("provider", "warn", p),
                "cancelada" => throw new OperationCanceledException("CENTINELA-EXCEPCION"),
                _ => throw new InvalidOperationException("CENTINELA-EXCEPCION"),
            };
        };

        var insumos = await _d.InsumosAsync(Traspaso() with { Compradores = [Doc("1"), Doc("2")], Vendedores = [Doc("3"), Doc("4")] });
        var resultado = CotizadorCompaniaCalculator.Calcular(insumos);

        insumos.Comparendos.Consultas.Should().HaveCount(5).And.ContainSingle(c => c.EstadoMultas == null);
        Rubro(resultado).Motivo.Should().Be("comparendos_consulta_fallida");
        resultado.Comparendos.Should().HaveCount(4, "lo encontrado se muestra sin sumar");
        resultado.FuentesComparendos.Should().ContainSingle(f => f.Estado == "failed")
            .Which.Tipo.Should().Be(fallida == "2" ? "buyer" : "seller");
        _d.Log.Texto.Should().NotContain("CENTINELA");
    }

    [Fact]
    public async Task ComoMaximoCincoALaVez()
    {
        var (enCurso, maximo) = (0, 0);
        var candado = new Lock();
        _d.AlConsultarMultas = async (p, _, ct) =>
        {
            lock (candado)
                maximo = Math.Max(maximo, ++enCurso);
            await Task.Delay(40, ct);
            lock (candado)
                enCurso--;
            return SinMultas(p);
        };

        await _d.InsumosAsync(Traspaso() with
        {
            Compradores = [Doc("1"), Doc("2"), Doc("3"), Doc("4")],
            Vendedores = [Doc("5"), Doc("6"), Doc("7"), Doc("8")],
        });

        _d.Multas.Should().HaveCount(9);
        maximo.Should().Be(5);
    }

    [Fact]
    public async Task Inhabilitados_CeroConsultas_NiLaDePlaca()
    {
        _d.MultasInhabilitadas = true;

        var resultado = await CalcularAsync(Traspaso());

        _d.Multas.Should().BeEmpty();
        _d.Politicas.Should().Equal(Sabaneta);
        Rubro(resultado).Motivo.Should().Be("comparendos_inhabilitados");
    }

    [Fact]
    public async Task OtrosTramites_ConsultaVehiculoYPropietario_SinVendedor()
    {
        var resultado = await CalcularAsync(Traspaso() with { Familia = ProcedureFamily.Otros, Vendedores = [] });

        _d.Multas.Should().HaveCount(2);
        resultado.FuentesComparendos[2].Motivo.Should().Be("sin_vendedor");
        Rubro(resultado).Motivo.Should().Be("sin_comparendos");
    }

    [Theory]
    [InlineData("""{"data":{"cursos":[]}}""", false)]
    [InlineData("""{"data":{"multas":null}}""", false)]
    [InlineData("""{"value":{"value":{"data":{"acuerdosPago":[]}}}}""", false)]
    [InlineData("""{"data":{"multas":[]}}""", true)]
    [InlineData("""{"data":{"Multas":[]}}""", true)]
    [InlineData("""{"value":{"value":{"data":{"multas":[]}}}}""", true)]
    [InlineData("""{"error":"not found"}""", true)]
    [InlineData("no es json", true)]
    [InlineData("[]", true)]
    [InlineData(null, true)]
    public async Task RespuestaSinLaSeccionDeMultas_NoEsSinComparendos(string? cruda, bool sirve)
    {
        // El mapper compartido con los gates convierte «multas» ausente en lista vacía.
        _d.AlConsultarMultas = (p, c, _) => Task.FromResult(SinMultas(p) with
        {
            RawPayload = cruda is null || !c.FieldValues.ContainsKey("plate")
                ? null
                : new RawProviderPayload(p, RawProviderPayload.VehicleSubject, null, cruda, Ahora),
        });

        Rubro(await CalcularAsync(Traspaso())).Motivo.Should().Be(sirve ? "sin_comparendos" : "comparendos_consulta_fallida");
    }

    [Fact]
    public async Task Simulada_SeMarcaEnLaConsulta()
    {
        _d.AlConsultarMultas = (p, _, _) => Task.FromResult(SinMultas(p) with { Simulado = true });

        Rubro(await CalcularAsync(Traspaso())).Motivo.Should().Be("consulta_simulada");
    }
}
