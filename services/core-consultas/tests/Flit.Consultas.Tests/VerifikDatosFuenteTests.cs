using System.Text.Json;
using Flit.Consultas.Api.Comparendos;
using Flit.Consultas.Grpc.V1;
using Flit.Tramites.Application.UseCases.Consultations;
using FluentAssertions;
using Google.Protobuf;
using Xunit;

namespace Flit.Consultas.Tests;

/// <summary>
/// Frente 2 (HU #15033): lo que Verifik SIMIT ya manda sobre coactivo, cartera, pago, curso y notificación llega al
/// contrato. Prueba el mapeo directo (sin red ni base de datos) con la forma de la respuesta viva.
/// </summary>
public sealed class VerifikDatosFuenteTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static VerifikSimitData Datos(string json) => JsonSerializer.Deserialize<VerifikSimitResponse>(json, Web)!.Data!;

    private static ComparendoDeFuente Unico(string json)
    {
        var d = Datos(json);
        return ProveedorVerifikSimit.Mapear(d.Multas!.Single(), d.Cursos);
    }

    [Fact]
    public void AC1_MultaEnCobroCoactivo_LlegaConNumeroFechaCarteraYCodigo()
    {
        // Forma de la respuesta viva (fixture proveedor-verifik-simit-persona.json, sin datos reales).
        var c = Unico("""
            {"data":{"cursos":[],"multas":[{"numeroComparendo":"513","estadoCartera":"Cobro coactivo","estadoComparendo":null,"estadoPago":null,
              "fechaCoactivo":"15/03/2017 00:00:00","fechaNotificacion":null,"idEstadoCartera":"12","impreso":false,"nroCoactivo":"070",
              "poseeCurso":null,"referenciaPago":null,"valor":"344728","valorIntereses":"577387.1454518614","valorPagar":"922115"}]}}
            """);

        (c.NumeroCoactivo, c.FechaCoactivo, c.EstadoCartera, c.EstadoCarteraCodigo).Should().Be(("070", "2017-03-15", "Cobro coactivo", "12"));
        (c.HasLiquidacionImpresa, c.LiquidacionImpresa).Should().Be((true, false), "«impreso»: false es un dato, no una ausencia");
        c.ValorIntereses.Should().Be("577387.15");
        (c.HasEstadoPago, c.HasReferenciaPago, c.HasPoseeCurso, c.HasFechaNotificacion).Should().Be((false, false, false, false), "null en la fuente = ausente");
        c.EstadoFuente.Should().Be("Cobro coactivo", "estado_fuente no cambia: sin estadoComparendo sigue tomando la cartera");
    }

    [Fact]
    public void AC2_ConEstadoDelComparendo_LaCarteraNoSePierde()
    {
        var c = Unico("""{"data":{"multas":[{"numeroComparendo":"1","estadoComparendo":"Vigente","estadoCartera":"Cobro coactivo","idEstadoCartera":12}]}}""");

        (c.EstadoFuente, c.EstadoCartera, c.EstadoCarteraCodigo).Should().Be(("Vigente", "Cobro coactivo", "12"));
    }

    [Fact]
    public void AC3_PagoImpresoInteresesCursoYNotificacion_SeMapean()
    {
        var c = Unico("""
            {"data":{"cursos":[{"numeroMulta":" 11001000000041234567 ","estado":"Realizado"}],
              "multas":[{"numeroComparendo":"11001000000041234567","estadoPago":"En proceso","referenciaPago":987654321,"impreso":"S",
                "valorIntereses":123.456,"fechaNotificacion":"02/10/2026 00:00:00"}]}}
            """);

        (c.EstadoPago, c.ReferenciaPago, c.LiquidacionImpresa, c.ValorIntereses, c.FechaNotificacion)
            .Should().Be(("En proceso", "987654321", true, "123.46", "2026-10-02"));
        (c.HasPoseeCurso, c.PoseeCurso).Should().Be((true, true), "hay un curso con el número de la multa");
    }

    [Fact]
    public void AC3_Curso_LoQueDiceLaMultaGana_YUnCursoDeOtraMultaNoCuenta()
    {
        Unico("""{"data":{"cursos":[{"numeroMulta":"OTRA"}],"multas":[{"numeroComparendo":"1"}]}}""").HasPoseeCurso.Should().BeFalse();
        Unico("""{"data":{"cursos":[{"numeroMulta":"OTRA"}],"multas":[{"numeroComparendo":"1","poseeCurso":false}]}}""").PoseeCurso.Should().BeFalse();
        Unico("""{"data":{"cursos":[{"numeroMulta":"1"}],"multas":[{"numeroComparendo":"1","poseeCurso":"N"}]}}""").PoseeCurso.Should().BeFalse();
        Unico("""{"data":{"multas":[{"numeroComparendo":"1","poseeCurso":true}]}}""").PoseeCurso.Should().BeTrue();
    }

    [Fact]
    public void AC4_TiposInesperados_NoRompenLaLectura_YQuedanAusentes()
    {
        var c = Unico("""
            {"data":{"multas":[{"numeroComparendo":"1","nroCoactivo":{"x":1},"fechaCoactivo":"sin fecha","idEstadoCartera":[1],"estadoPago":"  ",
              "impreso":"quizá","valorIntereses":"n/a","fechaNotificacion":"01/01/2000"}]}}
            """);

        (c.HasNumeroCoactivo, c.HasFechaCoactivo, c.HasEstadoCarteraCodigo, c.HasEstadoPago, c.HasLiquidacionImpresa, c.HasValorIntereses, c.HasFechaNotificacion)
            .Should().Be((false, false, false, false, false, false, false));
    }

    [Fact]
    public void AC5_ContratoCompatible_CamposNuevosOpcionales25a33()
    {
        var campos = ComparendoDeFuente.Descriptor.Fields.InFieldNumberOrder().ToDictionary(f => f.Name);
        var nuevos = new[]
        {
            ("numero_coactivo", 25), ("fecha_coactivo", 26), ("estado_cartera", 27), ("estado_cartera_codigo", 28), ("estado_pago", 29),
            ("referencia_pago", 30), ("liquidacion_impresa", 31), ("posee_curso", 32), ("valor_intereses", 33),
        };
        foreach (var (nombre, numero) in nuevos)
        {
            campos[nombre].FieldNumber.Should().Be(numero);
            campos[nombre].ContainingOneof?.IsSynthetic.Should().BeTrue($"{nombre} es optional: ausente no viaja");
        }

        campos.Values.Count(f => f.FieldNumber <= 24).Should().Be(24, "los campos anteriores no cambian de número");
        var leido = ComparendoDeFuente.Parser.ParseFrom(new ComparendoDeFuente { Numero = "X1", NumeroCoactivo = "070", LiquidacionImpresa = false }.ToByteArray());
        (leido.Numero, leido.NumeroCoactivo, leido.HasLiquidacionImpresa, leido.HasPoseeCurso).Should().Be(("X1", "070", true, false));
    }
}
