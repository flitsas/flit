using Flit.Comparendos.Api.Modulos.Comun;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

public sealed class TipoDeArchivoTests
{
    [Theory]
    [InlineData("respuesta.PDF", "text/html", "application/pdf")]
    [InlineData("foto.jfif", "", "image/jpeg")]
    [InlineData("pagina.html", "application/pdf", "application/octet-stream")]
    [InlineData("sin-extension", "image/png", "application/octet-stream")]
    public void ElTipoSaleDeLaExtension_NoDeLoQueDeclaraQuienSube(string nombre, string declarado, string esperado) =>
        RegistroArchivos.TipoDe(new FormFile(Stream.Null, 0, 1, "archivo", nombre) { Headers = new HeaderDictionary(), ContentType = declarado }).Should().Be(esperado);
}
