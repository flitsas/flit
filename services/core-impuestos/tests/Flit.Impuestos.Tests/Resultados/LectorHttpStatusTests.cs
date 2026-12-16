using Flit.Impuestos.Api.Modulos.Resultados;
using FluentAssertions;
using Xunit;

namespace Flit.Impuestos.Tests.Resultados;

/// <summary>
/// Épica 15107 — <see cref="LectorResultado"/> lee <c>result.error.httpStatus</c> y <c>result.error.detail</c>.
/// Un aviso anterior, sin esos campos, los deja en null. El mensaje sigue siendo <c>result.error.message</c>.
/// </summary>
/// <example>
/// <code>
/// var r = LectorResultado.DesdeConsulta(EntornoResultados.Consulta("c-1", status: "failed", errorCode: "http_status", httpStatus: 500))!;
/// r.ErrorHttpStatus; // 500
/// </code>
/// </example>
public sealed class LectorHttpStatusTests
{
    [Fact]
    public void Lee_el_status_y_el_detalle_y_deja_el_mensaje_de_catalogo()
    {
        var r = LectorResultado.DesdeConsulta(EntornoResultados.Consulta(
            "c-1", status: "failed", errorCode: "http_status", errorMessage: "El portal respondió con un error HTTP.",
            httpStatus: 500, errorDetail: "status 500 en https://portal.ejemplo/consulta"))!;

        r.ErrorCodigo.Should().Be("http_status");
        r.ErrorMensaje.Should().Be("El portal respondió con un error HTTP.");
        r.ErrorHttpStatus.Should().Be(500);
        r.ErrorDetalle.Should().Be("status 500 en https://portal.ejemplo/consulta");
    }

    [Fact]
    public void Sin_status_ni_detalle_quedan_en_null()
    {
        var r = LectorResultado.DesdeConsulta(EntornoResultados.Consulta(
            "c-1", status: "failed", errorCode: "timeout", errorMessage: "Se agotó el tiempo."))!;

        r.ErrorHttpStatus.Should().BeNull();
        r.ErrorDetalle.Should().BeNull();
        r.ErrorMensaje.Should().Be("Se agotó el tiempo.");
    }

    [Fact]
    public void Un_httpStatus_null_explicito_no_se_lee_como_cero()
    {
        var json = EntornoResultados.Consulta("c-1", status: "failed", errorCode: "parse_error", errorMessage: "No se pudo leer.");
        json = json.Replace("\"error\":{\"code\":\"parse_error\",\"message\":\"No se pudo leer.\"}",
            "\"error\":{\"code\":\"parse_error\",\"message\":\"No se pudo leer.\",\"httpStatus\":null,\"detail\":\"texto del portal\"}",
            StringComparison.Ordinal);

        var r = LectorResultado.DesdeConsulta(json)!;

        r.ErrorHttpStatus.Should().BeNull();
        r.ErrorDetalle.Should().Be("texto del portal");
    }
}
