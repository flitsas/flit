using Flit.Impuestos.Domain.Liquidaciones;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Dominio;

/// <summary>
/// Épica 15107 — la frase clara sale del código y del status, y la racha solo se mueve con un 400, un 5xx o
/// <c>parse_error</c>. Una consulta buena la reinicia. El resto no suma y no reinicia.
/// </summary>
/// <example>
/// <code>
/// FraseErrorPlaca.De("http_status", 500, null, null, null); // «El portal del departamento falló al responder…»
/// ReglaRacha.De("failed", "http_status", 403);              // EfectoRacha.Nada
/// </code>
/// </example>
public sealed class FraseYRachaTests
{
    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    public void Un_5xx_dice_que_el_portal_fallo(int status)
    {
        FraseErrorPlaca.De("http_status", status, "status 500 en https://portal", null, "Antioquia")
            .Should().Be(FraseErrorPlaca.PortalFallo);
    }

    [Fact]
    public void Http_status_sin_numero_usa_la_misma_frase_de_falla_y_no_suma()
    {
        FraseErrorPlaca.De("http_status", null, null, null, null).Should().Be(FraseErrorPlaca.PortalFallo);
        ReglaRacha.De("failed", "http_status", null).Should().Be(EfectoRacha.Nada);
    }

    [Theory]
    [InlineData("http_status")]
    [InlineData("portal_rejected")]
    public void Un_400_dice_que_el_portal_cambio_y_suma(string codigo)
    {
        FraseErrorPlaca.De(codigo, 400, "La placa no existe.", null, null).Should().Be(FraseErrorPlaca.PortalCambio);
        ReglaRacha.De("failed", codigo, 400).Should().Be(EfectoRacha.Sumar);
    }

    [Fact]
    public void Parse_error_usa_la_frase_de_cambio_aunque_no_traiga_status()
    {
        FraseErrorPlaca.De("parse_error", null, null, null, null).Should().Be(FraseErrorPlaca.PortalCambio);
        ReglaRacha.De("failed", "parse_error", null).Should().Be(EfectoRacha.Sumar);
    }

    [Fact]
    public void La_placa_no_inscrita_conserva_el_texto_del_producto_aunque_el_portal_haya_contestado_400()
    {
        const string crudo = "La placa ingresada no se encuentra inscrita en nuestra base de datos.";
        FraseErrorPlaca.De("portal_rejected", 400, crudo, "El portal rechazó la consulta.", null)
            .Should().Be(FraseErrorPlaca.PlacaNoInscrita);
        FraseErrorPlaca.De("portal_rejected", null, null, crudo, null).Should().Be(FraseErrorPlaca.PlacaNoInscrita);
    }

    [Fact]
    public void Timeout_acceso_y_rechazo_tienen_su_frase_y_no_mueven_la_racha()
    {
        FraseErrorPlaca.De("timeout", null, null, null, null).Should().Be(FraseErrorPlaca.Timeout);
        FraseErrorPlaca.De("auth_failed", 401, null, null, null).Should().Be(FraseErrorPlaca.Acceso);
        FraseErrorPlaca.De("http_status", 403, null, null, null).Should().Be(FraseErrorPlaca.Acceso);
        FraseErrorPlaca.De("portal_rejected", null, "Mantenimiento.", null, null).Should().Be(FraseErrorPlaca.Rechazo);

        ReglaRacha.De("failed", "timeout", null).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "auth_failed", 401).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "http_status", 403).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "http_status", 404).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "rate_limited", 429).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "captcha_blocked", null).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "proxy_failed", null).Should().Be(EfectoRacha.Nada);
        ReglaRacha.De("failed", "portal_rejected", null).Should().Be(EfectoRacha.Nada);
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("partial")]
    public void Una_consulta_buena_reinicia(string status)
    {
        ReglaRacha.De(status, null, null).Should().Be(EfectoRacha.Reiniciar);
    }

    [Fact]
    public void Un_5xx_suma_aunque_el_codigo_sea_http_status()
    {
        ReglaRacha.De("failed", "http_status", 500).Should().Be(EfectoRacha.Sumar);
        ReglaRacha.De("failed", "http_status", 599).Should().Be(EfectoRacha.Sumar);
    }
}
