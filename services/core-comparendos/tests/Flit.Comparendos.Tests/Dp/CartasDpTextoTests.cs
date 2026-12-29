using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plantillas;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>DP 2.0 (piezas S2.2 a S2.4): qué dice la carta. Los datos son ficticios.</summary>
public sealed class CartasDpTextoTests
{
    private static readonly ContenidoTextoDp Texto = TextosDpSemilla.Contenido();

    internal static readonly PeticionarioCarta Peticionario = new(
        "TITULAR DE PRUEBA S.A.S.", "900123456-8", "Persona de Prueba", "52123456", "Representante legal", "respuestas@empresa.test", "Calle 1 # 2-3", "Bogotá", null);

    internal static RenglonCarta Renglon(int orden, string letras, string codigo, string fecha, bool notificado = false, bool acuerdo = false, decimal? valor = 604_100m) => new(
        Guid.NewGuid(), orden, $"1100100000004567890{orden}", $"ABC12{orden}", DateOnly.ParseExact(fecha, "yyyy-MM-dd"), codigo, valor, notificado, acuerdo, [.. letras.Select(c => Enum.Parse<LetraArgumento>(c.ToString()))]);

    internal static SolicitudCarta Solicitud(params RenglonCarta[] renglones) => new(
        Guid.NewGuid(), "DP-2026-000001", new DateOnly(2026, 12, 23), Peticionario,
        new DestinatarioCarta("Secretaría de Movilidad de Prueba", "Municipio de Prueba", "Carrera 4 # 5-6", "pqr@organismo.test"),
        renglones, TipoFlota.Arrendada, ["Certificado de existencia y representación legal de la sociedad"]);

    private static readonly RenglonCarta[] Uno = [Renglon(1, "EFGH", "C29", "2026-10-09")];

    private static readonly RenglonCarta[] Todos =
        [Renglon(1, "A", "C02", "2023-03-14"), Renglon(2, "B", "C02", "2022-01-10"), Renglon(3, "ACDFGIJ", "C35", "2021-05-02"), Renglon(4, "EFGHI", "C29", "2026-10-09")];

    [Theory(DisplayName = "Con flota arrendada y sin notificar, la carta dice palabra por palabra lo de la referencia")]
    [InlineData("carta-uno")]
    [InlineData("carta-todos")]
    public void Carta_DiceLoDeLaReferencia(string caso)
    {
        var d = RedactorDp.Carta(Texto, Solicitud(caso == "carta-uno" ? Uno : Todos), null);

        Aplanar(d).Should().Equal(Referencia(caso));
    }

    [Theory(DisplayName = "Sin tipo de flota, o con flota propia, no se afirma que los vehículos los tiene un tercero")]
    [InlineData(null)]
    [InlineData(TipoFlota.Propia)]
    public void Flota_SoloArrendadaHablaDeTerceros(TipoFlota? flota)
    {
        var carta = Plano(RedactorDp.Carta(Texto, Solicitud(Todos) with { Flota = flota }, null));

        carta.Should().NotContain("tenencia").And.Contain("La sociedad es una persona jurídica que no conduce los vehículos. En la actuación no obra prueba")
            .And.Contain("La sociedad es una persona jurídica que no conduce los vehículos.");
        Plano(RedactorDp.Carta(Texto, Solicitud(Todos), null)).Should().Contain("entregó la tenencia de los vehículos a terceros").And.Contain("su tenencia la tienen terceros");
    }

    [Fact(DisplayName = "Lo que la fuente trae notificado no se niega: si es todo se omite, si es parte se nombra el resto")]
    public void Notificacion_NoSeNiegaLaQueConsta()
    {
        RenglonCarta[] Con(params int[] notificados) => [.. Enumerable.Range(1, 7).Select(i => Renglon(i, "FG", "C35", "2026-10-09", notificado: notificados.Contains(i)))];

        var todos = Plano(RedactorDp.Carta(Texto, Solicitud(Con(1, 2, 3, 4, 5, 6, 7)), null));
        todos.Should().NotContain("no le consta").And.Contain("La sociedad no conoce el contenido de los expedientes.").And.Contain("Si la autoridad no acredita la validación");

        var parte = Plano(RedactorDp.Carta(Texto, Solicitud(Con(1, 6)), null));
        parte.Should().Contain("con ocasión de los comparendos 2 a 5 y 7 del anexo, ni conoce").And.Contain("la orden de los comparendos 2 a 5 y 7 del anexo ni sus soportes");

        Plano(RedactorDp.Carta(Texto, Solicitud(Con(1, 2, 3, 4, 5, 6)), null)).Should().Contain("con ocasión del comparendo 7 del anexo");
    }

    [Fact(DisplayName = "Con acuerdo de pago no se dice que no hay facilidad de pago vigente")]
    public void AcuerdoDePago_NoSeNiega()
    {
        Plano(RedactorDp.Carta(Texto, Solicitud(Renglon(1, "B", "C02", "2022-01-10"), Renglon(2, "B", "C02", "2022-01-10", acuerdo: true)), null))
            .Should().NotContain("facilidad de pago vigente").And.Contain("sin pago y sin que la obligación");
        Plano(RedactorDp.Carta(Texto, Solicitud(Renglon(1, "B", "C02", "2022-01-10"), Renglon(2, "A", "C02", "2022-01-10", acuerdo: true)), null))
            .Should().Contain("sin pago, sin facilidad de pago vigente y sin que", "el del acuerdo no usa ese argumento");
    }

    [Fact(DisplayName = "El argumento I cita el corte de la copia del registro")]
    public void Camaras_CitaElCorte() =>
        Plano(RedactorDp.Carta(Texto, Solicitud(Todos), new DateOnly(2026, 12, 20))).Should().Contain("Consultado ese registro con corte al 20 de diciembre de 2026, respecto de").And.NotContain("a la fecha de este escrito");

    [Fact(DisplayName = "Lo que falta no deja rayas ni frases a medias")]
    public void DatosQueFaltan_NoDejanHuecos()
    {
        var s = Solicitud(Renglon(1, "A", "C02", "2023-03-14", valor: null)) with
        {
            Peticionario = Peticionario with { Direccion = null, Ciudad = " ", RepresentanteDocumento = null, RepresentanteCargo = null },
            Destinatario = new DestinatarioCarta("Tránsito de Prueba", null, null, null), Anexos = [],
        };
        var d = RedactorDp.Carta(Texto, s, null);
        var carta = Plano(d);

        carta.Should().NotContain("__").And.NotContain(" ,").And.NotContain("  ").And.NotContain("{{").And.NotContain("$");
        d.LugarYFecha.Should().Be("23 de diciembre de 2026");
        d.DatosDestinatario.Should().BeEmpty();
        d.Apertura.Should().StartWith("Persona de Prueba, en calidad de representante legal de TITULAR DE PRUEBA S.A.S., sociedad");
        carta.Should().Contain("Recibiré la respuesta en el correo electrónico respuestas@empresa.test.").And.Contain("figura un comparendo de esa autoridad, identificado en el anexo");
        d.Anexo!.Total.Should().BeNull();

        RedactorDp.Carta(Texto, s with { Peticionario = Peticionario with { RepresentanteNombre = null } }, null).Apertura
            .Should().StartWith("TITULAR DE PRUEBA S.A.S., sociedad identificada con NIT 900123456-8, en ejercicio").And.Contain("presenta respetuosamente");
    }

    [Fact(DisplayName = "Si a un comparendo le falta el valor, no se dice ningún total: la suma de los demás no lo es")]
    public void ValorQueFalta_NoSeSumaElResto()
    {
        var d = RedactorDp.Carta(Texto, Solicitud([.. Todos, Renglon(5, "A", "C02", "2023-03-14", valor: null)]), null);

        Plano(d).Should().NotContain("valor total").And.Contain("figuran 5 comparendos");
        d.Datos.Should().Contain(("Valor total", string.Empty));
        d.Anexo!.Total.Should().BeNull();
        d.Anexo.Notas[0].Should().EndWith("5 comparendos.");
        d.Anexo.Filas.Select(f => f[5]).Should().Equal("$ 604.100", "$ 604.100", "$ 604.100", "$ 604.100", "");
        Plano(d).Should().Contain("en el anexo con su número, placa, fecha e infracción.", "no promete un dato que a uno le falta");
        Plano(RedactorDp.Carta(Texto, Solicitud([Renglon(1, "A", "C02", "2023-03-14", valor: null) with { Placa = null, Codigo = null }]), null)).Should().Contain("identificado en el anexo con su número y fecha.");
    }

    [Fact(DisplayName = "No cita un registro de cámaras más nuevo que la carta, y sin comparendos no hay carta")]
    public void Camaras_NoCitaUnCorteFuturo()
    {
        Plano(RedactorDp.Carta(Texto, Solicitud(Todos), new DateOnly(2027, 1, 3))).Should().NotContain("con corte al").And.NotContain("enero de 2027");
        FluentActions.Invoking(() => RedactorDp.Carta(Texto, Solicitud(), null)).Should().Throw<ReglaException>().Which.Codigo.Should().Be("SIN_COMPARENDOS");
    }

    [Fact(DisplayName = "Un salto de línea en un dato no parte un hecho en dos, y lo que parezca una variable sale tal cual")]
    public void DatosRaros_NoCambianLaEstructura()
    {
        var d = RedactorDp.Carta(Texto, Solicitud(Uno) with { Peticionario = Peticionario with { Nombre = "TITULAR\nDE {{carta.valor}}" } }, null);

        d.Secciones[0].Partes.OfType<PuntosLegal>().Single().Puntos.Should().HaveCount(5).And.Subject.First().Should().StartWith("TITULAR DE {{carta.valor}} figura");
    }

    private static SolicitudInsistencia Insistencia(RenglonCarta[] pendientes, int habiles = 2, params int[] sinFondo) => new(
        Solicitud(pendientes) with { Anexos = ["Constancia de su presentación"] }, "IDP-270120-1", 1, new DateOnly(2027, 1, 20), "Correo electrónico", new DateOnly(2026, 12, 23), "OT-998877", new DateOnly(2027, 1, 18), habiles,
        [.. pendientes.Where(r => sinFondo.Contains(r.Orden)).Select(r => r.ComparendoId)], pendientes.Length);

    [Theory(DisplayName = "La insistencia dice palabra por palabra lo de la referencia; solo cambia la lista de anexos")]
    [InlineData("insistencia-uno")]
    [InlineData("insistencia-todos")]
    public void Insistencia_DiceLoDeLaReferencia(string caso)
    {
        static List<string> SinAnexos(IEnumerable<string> lineas) => [.. lineas.Where(x => !x.Contains("Copia del derecho de petición", StringComparison.Ordinal) && !x.Contains("Constancia de su presentación", StringComparison.Ordinal) && !x.Contains("Relación de", StringComparison.Ordinal))];
        var uno = caso == "insistencia-uno";
        var d = RedactorDp.Insistencia(Texto, Insistencia(uno ? Uno : Todos));

        SinAnexos(Aplanar(d)).Should().Equal(SinAnexos(Referencia(caso)));
        d.Secciones[^1].Partes.OfType<PuntosLegal>().Single().Puntos.Should().Equal(
            uno ? "Relación del comparendo pendiente de respuesta de fondo." : "Relación de los 4 comparendos pendientes de respuesta de fondo.",
            "Copia del derecho de petición DP-2026-000001 con su relación de comparendos.", "Constancia de su presentación.");
    }

    [Fact(DisplayName = "Si el organismo ya resolvió una parte, la insistencia lo reconoce y se limita a los pendientes")]
    public void Insistencia_Parcial()
    {
        var i = Insistencia([Renglon(3, "FG", "C35", "2026-10-09"), Renglon(7, "FG", "C35", "2026-10-09"), Renglon(12, "FG", "C35", "2026-10-09")], sinFondo: 7) with { TotalCarta = 12 };
        var d = RedactorDp.Insistencia(Texto, i);
        const string ellos = "los 3 comparendos relacionados en el anexo de este escrito";

        d.Referencia.Should().Contain("sobre 12 comparendos a nombre de").And.EndWith($"Se insiste respecto de {ellos}.");
        d.Apertura.Should().EndWith($"no ha sido resuelta respecto de {ellos}.");
        Plano(d).Should().Contain($"haya recibido respuesta de fondo respecto de {ellos}.").And.Contain($"el derecho de petición DP-2026-000001, cuyo texto y anexo se adjuntan de nuevo, respecto de {ellos}.")
            .And.Contain($"Entregar las copias de los documentos solicitados en esa petición para {ellos}.").And.NotContain("operó la aceptación").And.Contain("De persistir la falta de respuesta de fondo,");
        d.Anexo!.Filas.Select(f => (f[0], f[^1])).Should().Equal(("3", "Sin respuesta"), ("7", "Sin resolver de fondo"), ("12", "Sin respuesta"));
        d.Pie.Should().Be("Insistencia IDP-270120-1 del derecho de petición DP-2026-000001");

        var uno = Plano(RedactorDp.Insistencia(Texto, Insistencia(Uno) with { TotalCarta = 12 }));
        uno.Should().Contain("sobre 12 comparendos").And.Contain("no ha sido resuelta respecto del comparendo relacionado en el anexo de este escrito.")
            .And.Contain("ni los motivos de la demora respecto del comparendo relacionado en el anexo de este escrito.").And.NotContain("operó la aceptación").And.NotContain("de el ");
    }

    [Fact(DisplayName = "Sobre una carta sin anexo no se dice que lo llevaba ni que pedía documentos")]
    public void Insistencia_CartaSinAnexo()
    {
        var d = RedactorDp.Insistencia(Texto, Insistencia(Uno) with { CartaConAnexo = false });

        Plano(d).Should().Contain("cuyo texto se adjunta de nuevo.").And.Contain("1. Relación del comparendo pendiente").And.Contain("2. Copia del derecho de petición DP-2026-000001.")
            .And.NotContain("documentos solicitados").And.NotContain("Entregar").And.NotContain("con su relación");
        d.Anexo!.Notas.Should().ContainSingle();
        d.Secciones[2].Partes.OfType<PuntosLegal>().Single().Puntos.Should().HaveCount(2);
    }

    [Fact(DisplayName = "Si el organismo contestó sin resolver, la insistencia no dice que guardó silencio")]
    public void Insistencia_SinFondo()
    {
        var parte = Plano(RedactorDp.Insistencia(Texto, Insistencia(Todos, sinFondo: 2)));
        parte.Should().Contain("Lo que esa autoridad comunicó respecto del comparendo 2 del anexo no resuelve de fondo lo pedido.")
            .And.NotContain("Tampoco se ha informado").And.NotContain("operó la aceptación").And.Contain("Entregar las copias de los documentos solicitados en esa petición.");
        Plano(RedactorDp.Insistencia(Texto, Insistencia(Todos, sinFondo: [1, 2, 3, 4]))).Should().Contain("respecto de los comparendos del anexo no resuelve").And.Contain("De persistir la falta de respuesta de fondo,");
        Plano(RedactorDp.Insistencia(Texto, Insistencia(Todos))).Should().Contain("De persistir la falta de respuesta,", "sin ninguna respuesta queda como la referencia");
    }

    [Fact(DisplayName = "Si el organismo avisó que está en estudio, la insistencia no dice que no informó una prórroga; lo demás queda igual")]
    public void Insistencia_EnEstudio()
    {
        const string niega = "Tampoco se ha informado a la sociedad una prórroga";
        var sin = Aplanar(RedactorDp.Insistencia(Texto, Insistencia(Todos))).ToList();
        var con = Aplanar(RedactorDp.Insistencia(Texto, Insistencia(Todos) with { EnEstudio = new DateOnly(2027, 1, 15) })).ToList();

        sin.Should().ContainSingle(x => x.Contains(niega));
        con.Should().Equal(sin.Where(x => !x.Contains(niega, StringComparison.Ordinal)));
        Plano(RedactorDp.Insistencia(Texto, Insistencia(Todos, sinFondo: 2) with { EnEstudio = new DateOnly(2027, 1, 15) })).Should().Contain("respecto del comparendo 2 del anexo no resuelve de fondo").And.NotContain("Tampoco se ha informado");

        // Un abogado puede usar la fecha en su versión.
        var propia = Texto with { Bloques = Texto.Bloques.ToDictionary(b => b.Key, b => b.Key == "insistencia.advertencia" ? "{{#si insistencia.en_estudio}}El {{insistencia.en_estudio}} avisó.{{/si}}" : b.Value) };
        Plano(RedactorDp.Insistencia(propia, Insistencia(Todos) with { EnEstudio = new DateOnly(2027, 1, 15) })).Should().Contain("El 15 de enero de 2027 avisó.");
    }

    [Theory(DisplayName = "Los días hábiles vencidos concuerdan, y con cero no se cuentan")]
    [InlineData(0, "A la fecha la sociedad no ha recibido respuesta de fondo.")]
    [InlineData(1, "A la fecha ha transcurrido 1 día hábil desde ese vencimiento sin que la sociedad haya recibido respuesta de fondo.")]
    [InlineData(12, "A la fecha han transcurrido 12 días hábiles desde ese vencimiento sin que")]
    public void Insistencia_DiasVencidos(int habiles, string dice) => Plano(RedactorDp.Insistencia(Texto, Insistencia(Todos, habiles))).Should().Contain(dice);

    [Fact(DisplayName = "Sin radicado del organismo ni canal, la insistencia no deja frases a medias")]
    public void Insistencia_DatosQueFaltan()
    {
        var d = RedactorDp.Insistencia(Texto, Insistencia(Uno) with { RadicadoOrganismo = null, CanalOriginal = "" });

        Plano(d).Should().Contain("presentó ante esa autoridad el derecho de petición DP-2026-000001.").And.NotContain(" ,").And.NotContain("{{").And.Contain("Derecho de petición DP-2026-000001, presentado el");
        string.Concat(Hojas(DocumentoLegalPdf.Generar(d, MembretePdf.Flit))).Should().Contain("IDP-270120-1").And.NotContain("RADICADO DEL ORGANISMO");
    }

    [Fact(DisplayName = "El correo nombra el comparendo si es uno, los cuenta si son varios y escapa lo que venga de fuera")]
    public void Correo_AsuntoYCuerpo()
    {
        var uno = RedactorDp.CorreoCarta(Texto, Solicitud(Uno) with { Peticionario = Peticionario with { Nombre = "A & <b>B</b>" } });
        uno.Asunto.Should().Be("Derecho de petición DP-2026-000001 — comparendo 11001000000045678901 de A & <b>B</b>");
        uno.Cuerpo.Should().Contain("A &amp; &lt;b&gt;B&lt;/b&gt;").And.NotContain("<b>").And.EndWith("<p>Atentamente,<br>Persona de Prueba<br>Representante legal — A &amp; &lt;b&gt;B&lt;/b&gt;</p>");

        RedactorDp.CorreoCarta(Texto, Solicitud(Todos)).Cuerpo.Should().Contain("respecto de los 4 comparendos relacionados en su anexo.").And.Contain("respuestas@empresa.test, citando el radicado DP-2026-000001.");
        var insistencia = RedactorDp.CorreoInsistencia(Texto, Insistencia(Uno));
        insistencia.Asunto.Should().Be("Insistencia IDP-270120-1 — derecho de petición DP-2026-000001 de TITULAR DE PRUEBA S.A.S.");
        WebUtility.HtmlDecode(insistencia.Cuerpo).Should().Contain("venció el 18 de enero de 2027 sin respuesta de fondo respecto del comparendo 11001000000045678901.").And.Contain("citando el radicado IDP-270120-1.");
        WebUtility.HtmlDecode(RedactorDp.CorreoInsistencia(Texto, Insistencia(Todos) with { TotalCarta = 12 }).Cuerpo).Should().Contain("respecto de los 4 comparendos relacionados en el anexo de la insistencia.", "el anexo de la petición tiene los 12");
    }

    [Fact(DisplayName = "Si al texto aprobado le falta un bloque o un argumento usado, no sale la carta")]
    public void TextoIncompleto_NoSale()
    {
        var sinBloque = Texto with { Bloques = Texto.Bloques.Where(b => b.Key != "carta.peticiones").ToDictionary() };
        var sinLetra = Texto with { Argumentos = [.. Texto.Argumentos.Where(a => a.Letra != LetraArgumento.H)] };

        foreach (var texto in new[] { sinBloque, sinLetra })
            FluentActions.Invoking(() => RedactorDp.Carta(texto, Solicitud(Uno), null)).Should().Throw<ReglaException>().Which.Codigo.Should().Be("TEXTO_INCOMPLETO");
    }

    [Fact(DisplayName = "La semilla trae los bloques del catálogo y solo usa los datos que cada bloque admite")]
    public void Semilla_CalzaConElCatalogo()
    {
        Texto.Bloques.Keys.Should().BeEquivalentTo(CatalogoTextoDp.Bloques.Select(b => b.Clave));
        foreach (var b in CatalogoTextoDp.Bloques)
            MotorPlantillas.Validar(b.Variables.Contains, Texto.Bloques[b.Clave]).Desconocidas.Should().BeEmpty(b.Clave);
        foreach (var a in Texto.Argumentos)
            MotorPlantillas.Validar(CatalogoTextoDp.VariablesArgumento.Contains, [.. a.Fundamento, a.Peticion, .. a.Pruebas]).Desconocidas.Should().BeEmpty(a.Letra.ToString());
    }

    [Fact(DisplayName = "PDF de 250 comparendos: están todos, el encabezado se repite y la firma y el total no quedan solos")]
    public void Pdf_De250()
    {
        var renglones = Enumerable.Range(1, 250).Select(i => Renglon(i, "FG", "C35", "2026-10-09") with { Numero = $"9{i:0000000000000000000}" }).ToArray();
        var reloj = Stopwatch.StartNew();
        var pdf = DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, Solicitud(renglones), null), MembretePdf.Flit);
        reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        pdf.Length.Should().BeLessThan(2_000_000);

        var hojas = Hojas(pdf);
        var texto = string.Concat(hojas);
        Regex.Matches(texto, @"\b9\d{19}\b").Select(m => m.Value).Distinct().Should().HaveCount(250);
        var conTabla = hojas.Where(h => Regex.IsMatch(h, @"\b9\d{19}\b")).ToList();
        conTabla.Should().HaveCountGreaterThan(5).And.OnlyContain(h => h.Contains("COMPARENDO", StringComparison.Ordinal) && h.Contains("ARGUMENTOS", StringComparison.Ordinal));
        hojas.Single(h => h.Contains("Total: $ 151.025.000", StringComparison.Ordinal)).Should().MatchRegex(@"\b9\d{19}\b");
        hojas.Single(h => h.Contains("Atentamente,", StringComparison.Ordinal)).Should().Contain("VI. NOTIFICACIONES").And.Contain("Persona de Prueba").And.Contain("NIT 900123456-8");
        hojas[0].Should().Contain($"Página 1 de {hojas.Count}");
    }

    [Fact(DisplayName = "El total nunca queda solo, sea cual sea el largo de la tabla")]
    public void Pdf_ElTotalVaConLaUltimaFila()
    {
        // Entre 20 y 45 filas la tabla pasa de una hoja a dos: ahí es donde el total se quedaría solo.
        foreach (var n in Enumerable.Range(20, 26))
        {
            var hojas = Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, Solicitud([.. Enumerable.Range(1, n).Select(i => Renglon(i, "A", "C35", "2022-10-09") with { Numero = $"9{i:0000000000000000000}" })]), null), null));
            var final = hojas.Single(h => h.Contains("Total: $", StringComparison.Ordinal));
            final.Should().Contain($"9{n:0000000000000000000}").And.Contain("ARGUMENTOS", $"con {n} filas");
        }
    }

    [Fact(DisplayName = "La vista previa lleva la marca y el documento que sale no; una firma ilegible no tumba la carta")]
    public void Pdf_VistaPreviaYFirma()
    {
        var s = Solicitud(Uno);
        string.Concat(Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, s with { VistaPrevia = true }, null), null))).Should().Contain("VISTAPREVIA");
        var sinMarca = string.Concat(Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, s with { Peticionario = Peticionario with { Firma = [1, 2, 3] } }, null), null)));
        sinMarca.Should().NotContain("PREVIA").And.Contain("Persona de Prueba").And.Contain("TITULAR DE PRUEBA S.A.S.");
    }

    [Fact(DisplayName = "Los radicados salen enteros en el recuadro, con el largo que tienen de verdad")]
    public void Pdf_LosRadicadosNoSeParten()
    {
        const string carta = "DP-261223101530-123", insistencia = "IDP-270120101530-456";
        var s = Solicitud(Todos) with { Radicado = carta };
        foreach (var membrete in new[] { MembretePdf.Flit, null })
        {
            Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, s, null), membrete))[0].Split('\n').Should().Contain(l => l.StartsWith(carta, StringComparison.Ordinal));
            var hoja = Hojas(DocumentoLegalPdf.Generar(RedactorDp.Insistencia(Texto, Insistencia(Todos) with { Original = s, Radicado = insistencia }), membrete))[0];
            Regex.Matches(hoja[..hoja.IndexOf("Señores", StringComparison.Ordinal)], @"I?DP-\d{12}-\d{3}").Select(m => m.Value).Should().BeEquivalentTo([insistencia, carta]);
        }
    }

    [Fact(DisplayName = "El signo de pesos no se separa de su valor, caiga donde caiga el cambio de línea")]
    public void Pdf_ElValorNoSeParte()
    {
        // El nombre crece hasta empujar el valor al borde de la nota del anexo y más allá.
        foreach (var n in Enumerable.Range(1, 35))
        {
            var s = Solicitud(Todos) with { Destinatario = new DestinatarioCarta($"Tránsito {new string('m', n)}", null, null, null) };
            var hojas = Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, s, null), null));
            hojas.SelectMany(h => h.Split('\n')).Should().NotContain(l => l.TrimEnd().EndsWith('$'), $"con {n} letras");
        }
    }

    [Fact(DisplayName = "Un membrete que deja poco espacio, un nombre largo o un cierre largo no impiden generar la carta")]
    public void Pdf_PocoEspacio()
    {
        var s = Solicitud(Uno) with { Peticionario = Peticionario with { Nombre = new string('N', 95) + " " + new string('M', 95), Direccion = string.Join(' ', Enumerable.Repeat("Calle 100", 12)) } };
        foreach (var enCarta in new[] { true, false })
        {
            var membrete = MembretePdf.DeFondo(MembreteEmpresaTests.Imagen(850, 1100)) with { FondoEnCarta = enCarta, MargenSuperiorCm = 9f, MargenInferiorCm = 9f };
            Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, s, null), membrete)).Single(h => h.Contains("Atentamente,", StringComparison.Ordinal)).Should().Contain("Persona de Prueba").And.Contain("NIT 900123456-8");
        }

        var largo = new Dictionary<string, string>(Texto.Bloques) { ["carta.notificaciones"] = string.Join(' ', Enumerable.Repeat("Recibiré la respuesta en este correo.", 200)) };
        Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto with { Bloques = largo }, s, null), MembretePdf.Flit))
            .Single(h => h.Contains("Atentamente,", StringComparison.Ordinal)).Should().Contain("Persona de Prueba").And.Contain("NIT 900123456-8");
    }

    [Fact(DisplayName = "La firma nunca queda sola: la acompaña la sección de notificaciones, caiga donde caiga")]
    public void Pdf_LaFirmaVaConSuSeccion()
    {
        var bloques = new Dictionary<string, string>(Texto.Bloques) { ["carta.notificaciones"] = string.Join(' ', Enumerable.Repeat("Recibiré la respuesta en este correo.", 24)) };
        foreach (var anexos in Enumerable.Range(1, 26))
            Hojas(DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto with { Bloques = bloques }, Solicitud(Uno) with { Anexos = [.. Enumerable.Repeat("Soporte", anexos)] }, null), MembretePdf.Flit))
                .Single(h => h.Contains("Atentamente,", StringComparison.Ordinal)).Should().Contain("NOTIFICACIONES", $"con {anexos} anexos");
    }

    // Uso manual: COMPARENDOS_PDF_OUT=/ruta/dir dotnet test --filter CartasDpTextoTests.Muestra
    [Fact(Explicit = true)]
    public void Muestra_EscribeLosPdfDeEjemplo()
    {
        var dir = Environment.GetEnvironmentVariable("COMPARENDOS_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con COMPARENDOS_PDF_OUT");
        var fondo = MembretePdf.DeFondo(Dibujo(850, 1100, 110, 70)) with { FondoEnCarta = true, MargenSuperiorCm = 3.5f, MargenInferiorCm = 2.8f };
        var bandas = new MembretePdf(null, null, null) { BandaSuperior = Dibujo(1700, 200, 200, 0), BandaInferior = Dibujo(1700, 200, 0, 60) };
        var logo = new MembretePdf(null, null, null) { BandaSuperior = Dibujo(400, 160, 160, 0), TextoPie = "Carrera 1 # 2-3, Bogotá · (601) 000 0000 · empresa.test" };
        foreach (var (nombre, membrete) in new[] { ("flit", MembretePdf.Flit), ("sin-membrete", null), ("fondo", fondo), ("bandas", bandas), ("logo", logo) })
        {
            File.WriteAllBytes(Path.Combine(dir!, $"insistencia-{nombre}.pdf"), DocumentoLegalPdf.Generar(RedactorDp.Insistencia(Texto, Insistencia(Todos, 2, 3) with { Original = Solicitud(Todos) with { Radicado = "DP-261223101530-123" }, Radicado = "IDP-270120101530-456" }), membrete));
            File.WriteAllBytes(Path.Combine(dir!, $"carta-{nombre}.pdf"), DocumentoLegalPdf.Generar(RedactorDp.Carta(Texto, Solicitud([.. Todos, .. Enumerable.Range(5, 40).Select(i => Renglon(i, "EFGH", "C29", "2026-10-09"))]) with { Radicado = "DP-261223101530-123", VistaPrevia = membrete is null }, new DateOnly(2026, 12, 20)), membrete));
        }
    }

    /// <summary>Un membrete de empresa inventado: una franja arriba con el nombre y otra abajo, sobre blanco.</summary>
    private static byte[] Dibujo(int ancho, int alto, int arriba, int abajo)
    {
        HtmlAPdf.Inicializar();
        return Document.Create(d => d.Page(p =>
        {
            p.Size(ancho, alto);
            p.PageColor("#FFFFFF");
            if (arriba > 0)
                p.Header().Height(arriba).Background("#1A5FB4").PaddingHorizontal(20).AlignMiddle().Text("EMPRESA DE PRUEBA").FontSize(arriba / 5f).Bold().FontColor("#FFFFFF");
            if (abajo > 0)
                p.Footer().Height(abajo).Background("#E66100");
        })).GenerateImages(new ImageGenerationSettings { RasterDpi = 72, ImageFormat = ImageFormat.Png }).Single();
    }

    /// <summary>El texto de cada hoja, en el orden en que se dibuja (así la marca de agua, que va girada, sale seguida).</summary>
    internal static List<string> Hojas(byte[] pdf)
    {
        var exe = new[] { "/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext" }.FirstOrDefault(File.Exists);
        Assert.SkipWhen(exe is null, "pdftotext no está instalado en esta máquina");
        var archivo = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(archivo, pdf);
            using var p = Process.Start(new ProcessStartInfo(exe!, ["-raw", archivo, "-"]) { RedirectStandardOutput = true })!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return [.. texto.Split('\f', StringSplitOptions.RemoveEmptyEntries)];
        }
        finally
        {
            File.Delete(archivo);
        }
    }

    internal static string Plano(DocumentoLegal d) => string.Join('\n', Aplanar(d));

    /// <summary>El cuerpo en el orden y con la numeración con que sale, como lo graba la referencia.</summary>
    internal static List<string> Aplanar(DocumentoLegal d)
    {
        var lineas = new List<string> { d.Referencia, d.Apertura };
        foreach (var s in d.Secciones.Append(d.Cierre))
        {
            lineas.Add(s.Titulo);
            foreach (var p in s.Partes)
                lineas.AddRange(p switch
                {
                    ParrafoLegal x => [x.Texto],
                    PuntosLegal x => x.Puntos.Select((t, i) => $"{i + 1}. {t}"),
                    ArgumentoLegal x => [x.Titulo, x.Norma, .. x.Parrafos],
                    _ => throw new NotSupportedException(),
                });
        }

        return [.. lineas, d.Firma.Despedida];
    }

    /// <summary>La referencia escribe «de el comparendo» y «a el comparendo» cuando hay uno solo; es lo único que se corrige.</summary>
    internal static IEnumerable<string> Referencia(string caso, [CallerFilePath] string fuente = "")
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(fuente)!, "Dorados", "cartas.json")));
        return [.. json.RootElement.GetProperty("casos").GetProperty(caso).EnumerateArray().Select(x => x.GetString()!
            .Replace(" de el comparendo", " del comparendo", StringComparison.Ordinal).Replace(" a el comparendo", " al comparendo", StringComparison.Ordinal))];
    }
}
