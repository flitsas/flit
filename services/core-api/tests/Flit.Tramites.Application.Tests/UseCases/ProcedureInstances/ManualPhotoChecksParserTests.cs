using Flit.Tramites.Application.UseCases.ProcedureInstances.ManualCapture;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #14310 — <see cref="ManualPhotoChecksParser"/>: el campo público <c>validacionFotos</c> solo deja pasar la lista cerrada;
/// cualquier otra cosa degrada esa foto a «no_verificada / sin_resultado» y jamás lanza.
/// </summary>
public sealed class ManualPhotoChecksParserTests
{
    [Fact]
    public void Contrato_completo_se_mapea_foto_por_foto()
    {
        var r = ManualPhotoChecksParser.Parse(
            """{"rostro":{"estado":"verificada","motivo":null},"anverso":{"estado":"no_verificada","motivo":"lado_incorrecto"},"reverso":{"estado":"no_verificada","motivo":"sin_soporte"}}""");

        r.Face.Should().Be(ManualPhotoCheck.Verified);
        r.IdFront.Should().Be(ManualPhotoCheck.NotVerified("lado_incorrecto"));
        r.IdBack.Should().Be(ManualPhotoCheck.NotVerified("sin_soporte"));
    }

    [Theory]
    [InlineData("sin_rostro")]
    [InlineData("varios_rostros")]
    [InlineData("sin_documento")]
    [InlineData("lado_incorrecto")]
    [InlineData("sin_soporte")]
    [InlineData("sin_resultado")]
    public void Acepta_cada_motivo_de_la_lista_cerrada(string motivo)
    {
        var r = ManualPhotoChecksParser.Parse($$$"""{"rostro":{"estado":"no_verificada","motivo":"{{{motivo}}}"}}""");

        r.Face.Reason.Should().Be(motivo);
        r.IdFront.Should().Be(ManualPhotoCheck.Unknown, "la foto ausente queda sin resultado");
    }

    [Theory]
    [InlineData("""{"rostro":{"estado":"aprobada"}}""")]
    [InlineData("""{"rostro":{"estado":"no_verificada","motivo":"<script>alert(1)</script>"}}""")]
    [InlineData("""{"rostro":{"estado":"no_verificada"}}""")]
    [InlineData("""{"rostro":{"estado":"no_verificada","motivo":5}}""")]
    [InlineData("""{"rostro":{"estado":true}}""")]
    [InlineData("""{"rostro":"verificada"}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("null")]
    [InlineData("{ no es json")]
    public void Estado_o_motivo_desconocido_o_forma_invalida_deja_la_foto_sin_resultado(string raw)
    {
        var r = ManualPhotoChecksParser.Parse(raw);

        r.Face.Should().Be(ManualPhotoCheck.Unknown);
    }

    [Theory]
    [InlineData("giro_no_detectado")]
    [InlineData("sin_soporte")]
    [InlineData("sin_resultado")]
    public void Epica14777_Vida_acepta_cada_motivo_de_su_lista_cerrada(string motivo)
    {
        var r = ManualPhotoChecksParser.Parse($$$"""{"vida":{"estado":"no_verificada","motivo":"{{{motivo}}}"}}""");

        r.Life.State.Should().Be("no_verificada");
        r.Life.Reason.Should().Be(motivo);
        r.Face.Should().Be(ManualPhotoCheck.Unknown);
    }

    [Fact]
    public void Epica14777_Vida_verificada_se_mapea_y_ignora_el_motivo()
    {
        var r = ManualPhotoChecksParser.Parse(
            """{"rostro":{"estado":"verificada"},"vida":{"estado":"verificada","motivo":"texto libre"}}""");

        r.Life.Should().Be(ManualPhotoCheck.Verified);
        r.Face.Should().Be(ManualPhotoCheck.Verified);
    }

    [Theory]
    [InlineData("""{"vida":{"estado":"no_verificada","motivo":"sin_rostro"}}""")]
    [InlineData("""{"vida":{"estado":"no_verificada","motivo":"<script>"}}""")]
    [InlineData("""{"vida":{"estado":"aprobada"}}""")]
    [InlineData("""{"vida":"verificada"}""")]
    [InlineData("""{"vida":{"estado":"no_verificada"}}""")]
    public void Epica14777_Vida_desconocida_o_con_motivo_ajeno_queda_sin_resultado(string raw)
    {
        ManualPhotoChecksParser.Parse(raw).Life.Should().Be(ManualPhotoCheck.Unknown);
    }

    [Theory]
    [InlineData("""{"rostro":{"estado":"verificada"}}""")]
    [InlineData(null)]
    [InlineData("{ no es json")]
    public void Epica14777_Vida_ausente_queda_no_verificada_sin_resultado(string? raw)
    {
        var life = ManualPhotoChecksParser.Parse(raw).Life;

        life.State.Should().Be("no_verificada");
        life.Reason.Should().Be("sin_resultado");
    }

    [Fact]
    public void Epica14777_El_motivo_giro_no_detectado_no_es_valido_en_las_otras_fotos()
    {
        var r = ManualPhotoChecksParser.Parse("""{"rostro":{"estado":"no_verificada","motivo":"giro_no_detectado"}}""");

        r.Face.Should().Be(ManualPhotoCheck.Unknown, "el CHECK de face_check_reason no admite ese motivo");
    }

    [Fact]
    public void Verificada_ignora_un_motivo_enviado_por_el_cliente()
    {
        var r = ManualPhotoChecksParser.Parse("""{"rostro":{"estado":"verificada","motivo":"texto libre"}}""");

        r.Face.Should().Be(ManualPhotoCheck.Verified);
        r.Face.Reason.Should().BeNull();
    }

    [Fact]
    public void Campo_mas_grande_que_el_tope_se_descarta_sin_parsear()
    {
        var grande = """{"rostro":{"estado":"verificada"}}""" + new string(' ', ManualPhotoChecksParser.MaxLength);

        ManualPhotoChecksParser.Parse(grande).Should().Be(ManualPhotoChecks.AllUnknown);
    }

    [Fact]
    public void Json_con_anidacion_excesiva_no_lanza()
    {
        var raw = new string('[', 500) + new string(']', 500);

        ManualPhotoChecksParser.Parse(raw).Should().Be(ManualPhotoChecks.AllUnknown);
    }
}
