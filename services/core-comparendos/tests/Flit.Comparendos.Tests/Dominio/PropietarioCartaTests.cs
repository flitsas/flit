using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dominio;

/// <summary>DP 2.0: una carta es de un solo propietario, así que el mismo dueño debe dar siempre el mismo documento.</summary>
public sealed class PropietarioCartaTests
{
    [Theory]
    [InlineData(TipoDocumento.NIT, "900123456", null, "900123456")]
    [InlineData(TipoDocumento.NIT, "900.123.456-8", null, "900123456")]
    [InlineData(TipoDocumento.NIT, "9001234568", null, "900123456")]
    [InlineData(TipoDocumento.NIT, "0900123456", null, "900123456")]
    [InlineData(null, "9001234568", "900123456", "900123456")]
    [InlineData(null, null, "900.123.456", "900123456")]
    // El décimo dígito no es el de verificación: es el NIT de una persona natural y no se recorta.
    [InlineData(TipoDocumento.NIT, "1020304051", null, "1020304051")]
    // Una cédula nunca se recorta, aunque el último dígito coincida con el de verificación.
    [InlineData(TipoDocumento.CC, "9001234568", null, "9001234568")]
    [InlineData(null, "1020304050", "900123456", "1020304050")]
    [InlineData(null, null, null, null)]
    [InlineData(null, "  ", "", null)]
    public void DaUnaSolaFormaDelDocumento(TipoDocumento? tipo, string? documento, string? nit, string? esperado) =>
        PropietarioCarta.Documento(tipo, documento, nit).Should().Be(esperado);
}
