using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>DP 2.0 (S2.5): qué se puede guardar en un borrador del texto legal y qué se exige para aprobarlo.</summary>
public sealed class ValidadorTextoDpTests
{
    private static readonly ContenidoTextoDp Texto = TextosDpSemilla.Contenido();

    private static ContenidoTextoDp Con(string clave, string texto) => Texto with { Bloques = new Dictionary<string, string>(Texto.Bloques) { [clave] = texto } };

    private static ContenidoTextoDp Con(LetraArgumento letra, Func<TextoArgumento, TextoArgumento> cambio) => Texto with { Argumentos = [.. Texto.Argumentos.Select(a => a.Letra == letra ? cambio(a) : a)] };

    [Fact(DisplayName = "El texto de la semilla se guarda igual, se puede aprobar y no deja nada en blanco en ninguna carta")]
    public void Semilla_Completa()
    {
        var (contenido, problema) = ValidadorTextoDp.Ordenar(Texto);

        problema.Should().BeNull();
        contenido.Should().BeEquivalentTo(Texto);
        ValidadorTextoDp.Faltantes(contenido!).Should().BeEmpty();
        var completa = EjemploCarta.De(Texto, new DateOnly(2026, 12, 23), null);
        RedactorDp.EnBlanco(Texto, completa).Should().BeEmpty();
        RedactorDp.EnBlanco(Texto, EjemploCarta.Minima(completa)).Should().BeEmpty();
        completa.Original.Renglones.SelectMany(r => r.Letras).Distinct().Should().BeEquivalentTo(Enum.GetValues<LetraArgumento>(), "el ejemplo muestra los diez argumentos");
        DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, EjemploCarta.Minima(completa).Original, null), MembretePdf.Flit).Should().NotBeEmpty();
    }

    [Fact(DisplayName = "Un borrador trae las diez letras una vez y exactamente las partes del catálogo")]
    public void Ordenar_LaForma()
    {
        ValidadorTextoDp.Ordenar(null).Problema.Should().NotBeNull();
        ValidadorTextoDp.Ordenar(new ContenidoTextoDp(null!, null!)).Problema.Should().NotBeNull();
        ValidadorTextoDp.Ordenar(Texto with { Argumentos = [.. Texto.Argumentos.Skip(1)] }).Problema.Should().Contain("de la A a la J");
        ValidadorTextoDp.Ordenar(Texto with { Argumentos = [.. Texto.Argumentos.Skip(1), Texto.Argumentos[1]] }).Problema.Should().Contain("una sola vez");
        ValidadorTextoDp.Ordenar(Con("carta.inventada", "x")).Problema.Should().Contain("Actualiza la página");
        ValidadorTextoDp.Ordenar(Texto with { Bloques = Texto.Bloques.Skip(1).ToDictionary(b => b.Key, b => b.Value) }).Problema.Should().Contain("Actualiza la página");

        var (c, _) = ValidadorTextoDp.Ordenar(Con(LetraArgumento.A, a => a with { Titulo = null!, Fundamento = ["  Uno\r\n\r\nDos\u0000 ", null!], Pruebas = null! }) with { Argumentos = [.. Con(LetraArgumento.A, a => a with { Titulo = null!, Fundamento = ["  Uno\r\n\r\nDos\u0000 ", null!], Pruebas = null! }).Argumentos.Reverse()] });
        c!.Argumentos.Select(a => a.Letra).Should().BeInAscendingOrder();
        (c.Argumentos[0].Titulo, string.Join('|', c.Argumentos[0].Fundamento), c.Argumentos[0].Pruebas.Count).Should().Be(("", "Uno|Dos", 0));
        ValidadorTextoDp.Ordenar(Con("carta.hechos", " Uno\u2028\n\n  Dos  ")).Contenido!.Bloques["carta.hechos"].Should().Be("Uno\nDos", "cada renglón es un hecho");
    }

    [Fact(DisplayName = "Un texto larguísimo no se guarda")]
    public void Ordenar_ElLargo()
    {
        ValidadorTextoDp.Ordenar(Con("carta.notificaciones", new string('x', ValidadorTextoDp.LargoParrafo + 1))).Problema.Should().Be("«Dónde se recibe la respuesta» (Carta) es demasiado largo.");
        ValidadorTextoDp.Ordenar(Con("carta.hechos", new string('x', ValidadorTextoDp.LargoBloque + 1))).Problema.Should().Contain("demasiado largo");
        ValidadorTextoDp.Ordenar(Con(LetraArgumento.B, a => a with { Titulo = new string('x', ValidadorTextoDp.LargoLinea + 1) })).Problema.Should().Contain("argumento B");
        ValidadorTextoDp.Ordenar(Con(LetraArgumento.B, a => a with { Fundamento = [.. Enumerable.Repeat("x", ValidadorTextoDp.MaximoParrafos + 1)] })).Problema.Should().Contain("argumento B");
    }

    [Theory(DisplayName = "Para aprobar, cada parte está escrita y usa solo los datos que se pueden insertar ahí")]
    [InlineData("carta.apertura", "", "está vacío")]
    [InlineData("carta.apertura", "Hola {{insistencia.radicado}}", "usa «insistencia.radicado»")]
    [InlineData("carta.apertura", "Hola {{ Empresa Nombre }}", "que no se puede insertar ahí")]
    [InlineData("carta.apertura", "{{#si carta.varios}}Hola", "condición mal escrita o sin cerrar")]
    [InlineData("carta.apertura", "{{#si carta.varios}}a{{#sino}}b{{#sino}}c{{/si}}", "tiene dos «{{#sino}}» en la misma condición")]
    [InlineData("carta.apertura", "Hola {{empresa.nombre}", "tiene llaves sin cerrar")]
    [InlineData("carta.apertura", "Hola empresa.nombre}}", "tiene llaves sin cerrar")]
    public void Faltantes_DeUnBloque(string clave, string texto, string dice) => ValidadorTextoDp.Faltantes(Con(clave, texto)).Should().ContainSingle().Which.Should().StartWith("«").And.Contain(dice);

    [Fact(DisplayName = "Un argumento encendido va completo; uno apagado no se revisa, y al menos uno queda encendido")]
    public void Faltantes_DeUnArgumento()
    {
        ValidadorTextoDp.Faltantes(Con(LetraArgumento.C, a => a with { Peticion = "", Fundamento = [] })).Should().BeEquivalentTo("al argumento C le falta la petición", "al argumento C le falta el fundamento");
        ValidadorTextoDp.Faltantes(Con(LetraArgumento.C, a => a with { Titulo = "{{empresa.nombre}}" })).Should().ContainSingle().Which.Should().Contain("encabezado del argumento C");
        ValidadorTextoDp.Faltantes(Con(LetraArgumento.C, a => a with { Pruebas = [] })).Should().BeEmpty("no todo argumento pide documentos");
        ValidadorTextoDp.Faltantes(Con(LetraArgumento.C, a => a with { Activo = false, Peticion = "", Titulo = "{{x}}" })).Should().BeEmpty();
        ValidadorTextoDp.Faltantes(Texto with { Argumentos = [.. Texto.Argumentos.Select(a => a with { Activo = false })] }).Should().ContainSingle().Which.Should().Contain("al menos un argumento");
    }

    [Fact(DisplayName = "La advertencia de la insistencia es lo único que puede quedar vacío, y ese párrafo no sale")]
    public void Advertencia_Opcional()
    {
        CatalogoTextoDp.Bloques.Where(b => b.Opcional).Select(b => b.Clave).Should().Equal("insistencia.advertencia");
        var sin = Con("insistencia.advertencia", "");
        ValidadorTextoDp.Faltantes(sin).Should().BeEmpty();
        var i = EjemploCarta.De(sin, new DateOnly(2026, 12, 23), null);
        RedactorDp.EnBlanco(sin, i).Should().BeEmpty();
        RedactorDp.Insistencia(sin, i).Secciones[2].Partes.Should().ContainSingle();
        RedactorDp.Insistencia(Texto, i).Secciones[2].Partes.Should().HaveCount(2);
    }

    [Theory(DisplayName = "Una parte que solo dice algo cuando hay un dato se detecta antes de aprobar: dejaría cartas sin salir")]
    [InlineData("carta.apertura", "{{#si representante.nombre}}{{representante.nombre}} presenta{{/si}}")]
    [InlineData("carta.anexos", "{{#si carta.varios}}Relación de {{carta.total}}{{/si}}")]
    [InlineData("insistencia.peticiones", "{{#si insistencia.con_anexo}}Resolver{{/si}}")]
    [InlineData("carta.alcance", "{{#si argumento.acuerdo_pago}}Con acuerdo{{/si}}")]
    public void EnBlanco_LoQueDependeDeUnDato(string clave, string texto)
    {
        var completa = EjemploCarta.De(Texto, new DateOnly(2026, 12, 23), null);
        RedactorDp.EnBlanco(Con(clave, texto), completa).Concat(RedactorDp.EnBlanco(Con(clave, texto), EjemploCarta.Minima(completa))).Select(b => b.Clave).Distinct().Should().Equal(clave);
    }

    [Fact(DisplayName = "Cada argumento explica cuándo aplica")]
    public void Condicion_DeCadaLetra() => Enum.GetValues<LetraArgumento>().Select(CatalogoTextoDp.Condicion).Should().OnlyHaveUniqueItems().And.OnlyContain(c => c.EndsWith('.'));
}
