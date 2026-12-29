using System.Globalization;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>
/// Bordes que la rejilla de <see cref="ExamenArgumentosTests"/> no toca. Lo esperado salió de ejecutar las reglas de referencia con estos
/// mismos datos, no de leer nuestro código. La única diferencia acordada es <see cref="MandamientoDeRelleno"/>.
/// </summary>
public sealed class ExamenArgumentosBordesTests
{
    [Theory(DisplayName = "El plazo se vence el día siguiente a cumplirse, y un día que no existe corre al mes siguiente")]
    [InlineData("2024-02-29", "2025-03-01", "")]
    [InlineData("2024-02-29", "2025-03-02", "C")]
    [InlineData("2016-08-31", "2017-03-03", "")]
    [InlineData("2016-08-31", "2017-03-04", "C")]
    [InlineData("2015-08-31", "2016-03-02", "")]
    [InlineData("2015-08-31", "2016-03-03", "C")]
    [InlineData("2017-07-13", "2018-01-13", "")]
    [InlineData("2017-07-13", "2018-01-14", "C")]
    [InlineData("2017-07-14", "2018-07-14", "")]
    [InlineData("2017-07-14", "2018-07-15", "C")]
    public void Caducidad_EnElLimite(string fecha, string hoy, string letras) =>
        Letras(new DatosArgumentos(Dia(fecha), null, null, null, null, null, null), hoy).Should().Be(letras);

    [Theory(DisplayName = "La resolución cuenta como tardía desde el día siguiente al límite; sin su fecha no se alega caducidad")]
    [InlineData("2025-03-01", "")]
    [InlineData("2025-03-02", "C")]
    [InlineData(null, "")]
    public void Caducidad_ConResolucion(string? resuelta, string letras) =>
        Letras(new DatosArgumentos(Dia("2024-02-29"), null, null, "R-1", Dia(resuelta), null, null), "2026-01-01").Should().Be(letras);

    [Theory(DisplayName = "Un mandamiento a tiempo cambia la prescripción de la sanción por la del cobro")]
    [InlineData("2020-02-29", "2023-03-01", "2026-12-23", "B")]
    [InlineData("2020-02-29", "2023-03-02", "2026-12-23", "A")]
    [InlineData("2023-06-01", "2024-02-29", "2027-03-01", "")]
    [InlineData("2023-06-01", "2024-02-29", "2027-03-02", "B")]
    [InlineData(null, "2020-01-01", "2026-12-23", "B")]
    public void Mandamiento_EnElLimite(string? fecha, string mandamiento, string hoy, string letras) =>
        Letras(new DatosArgumentos(Dia(fecha), null, null, "R-1", null, "M-1", Dia(mandamiento)), hoy).Should().Be(letras);

    [Theory(DisplayName = "Una infracción de antes de 1990 o futura no cuenta plazos")]
    [InlineData("1989-12-31", "")]
    [InlineData("1990-01-01", "AC")]
    [InlineData("2026-12-24", "")]
    public void FechaImposible_NoCuentaPlazos(string fecha, string letras) =>
        Letras(new DatosArgumentos(Dia(fecha), null, null, null, null, null, null), "2026-12-23").Should().Be(letras);

    [Theory(DisplayName = "Un mandamiento de antes de 1990 es relleno: cuenta como si no tuviera fecha (aquí nos apartamos de la referencia)")]
    [InlineData("1989-12-31", "A")]
    [InlineData("1990-01-01", "B")]
    public void MandamientoDeRelleno(string mandamiento, string letras) =>
        Letras(new DatosArgumentos(Dia("2022-01-01"), null, null, "R-1", null, "M-1", Dia(mandamiento)), "2026-12-23").Should().Be(letras);

    [Fact(DisplayName = "Un número vacío es como no tenerlo")]
    public void NumerosVacios()
    {
        Letras(new DatosArgumentos(Dia("2022-01-01"), null, null, "R-1", null, string.Empty, Dia("2022-06-01")), "2026-12-23").Should().Be("A");
        Letras(new DatosArgumentos(Dia("2024-06-01"), null, null, string.Empty, Dia("2024-07-01"), null, null), "2026-12-23").Should().Be("C");
    }

    [Theory(DisplayName = "El código llega con espacios o en minúscula")]
    [InlineData(" d04\t", "EFG")]
    [InlineData("c29 ", "EFGH")]
    [InlineData(" c35", "FG")]
    [InlineData("  ", "DFG")]
    [InlineData("C029", "DFG")]
    public void CodigoSucio(string codigo, string letras) =>
        Letras(new DatosArgumentos(Dia("2026-10-01"), codigo, true, null, null, null, null), "2026-12-23").Should().Be(letras);

    [Theory(DisplayName = "I y J solo cuando el registro muestra la falta")]
    [InlineData(VeredictoCamara.SinRegistro, "FGIJ")]
    [InlineData(VeredictoCamara.FueraDeVigencia, "FGI")]
    [InlineData(VeredictoCamara.InfraccionNoAutorizada, "FGI")]
    [InlineData(VeredictoCamara.ConUbicaciones, "FG")]
    [InlineData(VeredictoCamara.AnteriorAlRegistro, "FG")]
    public void Camara_SegunElRegistro(VeredictoCamara camara, string letras) =>
        Letras(new DatosArgumentos(Dia("2026-10-01"), "C35", true, null, null, null, null, camara), "2026-12-23").Should().Be(letras);

    [Fact(DisplayName = "Cada razón nombra lo que pasó en ese comparendo")]
    public void Razones_DicenLosHechos()
    {
        var a = EvaluadorArgumentos.Evaluar(new DatosArgumentos(Dia("2023-03-14"), "C02", null, "R-1", Dia("2024-06-10"), null, null), Dia("2026-12-23")!.Value);

        a.Select(x => (x.Letra, x.Razon)).Should().Equal(
            (LetraArgumento.A, "Pasaron más de tres años desde la infracción (14/03/2023) sin un mandamiento de pago dentro de ese plazo."),
            (LetraArgumento.C, "La resolución (10/06/2024) salió más de un año después de la infracción (14/03/2023)."));
    }

    private static string Letras(DatosArgumentos datos, string hoy) => string.Concat(EvaluadorArgumentos.Evaluar(datos, Dia(hoy)!.Value).Select(a => a.Letra));

    private static DateOnly? Dia(string? texto) => texto is null ? null : DateOnly.ParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
