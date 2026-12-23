using System.Runtime.CompilerServices;
using System.Text.Json;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>
/// DP 2.0 (épica #15229): el examen de los argumentos. <c>Dorados/argumentos.json</c> trae 40.656 combinaciones de hechos con las letras
/// que dan las reglas de referencia, ejecutadas tal cual. NO se edita ni se regenera desde nuestro código: si algo no da igual, el
/// error está en <see cref="EvaluadorArgumentos"/>.
/// </summary>
public sealed class ExamenArgumentosTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Examen(
        string Huella, int Casos, string[] Hoy, string?[] Fecha, string?[] Codigo, bool?[] Electronico, string?[] CamaraConElectronico, string?[] CamaraSinElectronico, string?[][] Cobro, string[] Letras,
        string[] Respuestas);

    public static IEnumerable<(DatosArgumentos Datos, DateOnly Hoy, string Letras)> Casos()
    {
        var e = Leer();
        var porBloque = e.Casos / e.Respuestas.Length;
        var i = 0;
        foreach (var hoy in e.Hoy)
        foreach (var fecha in e.Fecha)
        foreach (var codigo in e.Codigo)
        foreach (var electronico in e.Electronico)
        foreach (var camara in electronico == true ? e.CamaraConElectronico : e.CamaraSinElectronico)
        foreach (var cobro in e.Cobro)
        {
            var letras = e.Letras[int.Parse(e.Respuestas[i / porBloque].AsSpan(i % porBloque * 2, 2), System.Globalization.CultureInfo.InvariantCulture)];
            yield return (new DatosArgumentos(Dia(fecha), codigo, electronico, cobro[0], Dia(cobro[1]), cobro[2], Dia(cobro[3]), camara is null ? null : Enum.Parse<VeredictoCamara>(camara)), Dia(hoy)!.Value, letras);
            i++;
        }
    }

    [Fact]
    public void ElExamen_EstaCompletoYSinTocar()
    {
        var huella = 5381u;
        var casos = 0;
        foreach (var (_, _, letras) in Casos())
        {
            casos++;
            foreach (var c in letras + "|")
                huella = unchecked((huella * 33) ^ c);
        }

        casos.Should().Be(40_656);
        Base36(huella).Should().Be(Leer().Huella).And.Be("i9p7tx");
    }

    /// <summary>Lo aprueba la pieza S2.1, que quita <c>Explicit</c>. Mientras tanto no corre con las demás.</summary>
    [Fact(Explicit = true)]
    public void ElEvaluador_DaLasMismasLetrasEnTodosLosCasos()
    {
        var distintos = Casos().Select(c => (c.Datos, c.Hoy, Esperado: c.Letras, Dio: string.Concat(EvaluadorArgumentos.Evaluar(c.Datos, c.Hoy).Select(a => a.Letra))))
            .Where(x => x.Esperado != x.Dio).ToList();
        distintos.Take(10).Should().BeEmpty($"{distintos.Count} de 40.656 casos no dan igual");
    }

    private static DateOnly? Dia(string? texto) => texto is null ? null : DateOnly.ParseExact(texto, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string Base36(uint n)
    {
        var s = string.Empty;
        for (; n > 0; n /= 36)
            s = "0123456789abcdefghijklmnopqrstuvwxyz"[(int)(n % 36)] + s;
        return s;
    }

    private static Examen Leer([CallerFilePath] string fuente = "") =>
        JsonSerializer.Deserialize<Examen>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(fuente)!, "Dorados", "argumentos.json")), Json)!;
}
