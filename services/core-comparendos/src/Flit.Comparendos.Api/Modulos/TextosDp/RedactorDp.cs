using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plantillas;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>
/// DP 2.0: junta el texto aprobado con los datos de una carta o una insistencia. Función pura: no consulta nada. Lo que no se sabe no se afirma: sin tipo
/// de flota no se dice que los vehículos los tiene un tercero, y de un comparendo con fecha de notificación no se dice que no consta.
/// </summary>
internal static partial class RedactorDp
{
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Espacios();

    /// <param name="corteCamaras">Fecha de la copia del registro de la ANSV con que se cruzó. Vacía = no hay copia.</param>
    public static DocumentoLegal Carta(ContenidoTextoDp texto, SolicitudCarta s, DateOnly? corteCamaras)
    {
        var p = s.Peticionario;
        var valores = Comunes(s);
        string T(string clave, IReadOnlyDictionary<string, string?>? mas = null) => Bloque(texto, clave, mas ?? valores);

        var usados = texto.Argumentos.Where(a => s.Renglones.Any(r => r.Letras.Contains(a.Letra))).OrderBy(a => a.Letra).ToList();
        // Una letra sin texto dejaría la tabla citando un argumento que la carta no desarrolla.
        if (s.Renglones.SelectMany(r => r.Letras).Distinct().Any(l => usados.All(a => a.Letra != l)))
            throw Incompleto();

        var argumentos = usados.Select(a => (Texto: a, Valores: DelArgumento(valores, s, a, corteCamaras))).ToList();
        var letras = string.Join("; ", usados.Select(a => $"{a.Letra}, {Minuscula(a.Corto)}"));
        var total = Total(s);
        var cuantos = Cuantos(s.Renglones.Count);

        return new DocumentoLegal(
            "Derecho de petición", $"Ante {Limpio(s.Destinatario.Nombre)}",
            [("Radicado interno", s.Radicado), (s.Renglones.Count == 1 ? "Comparendo" : "Comparendos", s.Renglones.Count.ToString(CultureInfo.InvariantCulture)), ("Valor total", total ?? string.Empty), ("Fecha", Fecha(s.Fecha))],
            LugarYFecha(p, s.Fecha), Limpio(s.Destinatario.Nombre), Destinatario(s.Destinatario),
            T("carta.referencia"), T("carta.apertura"),
            [
                new("I. Hechos", [new PuntosLegal(Renglones(T("carta.hechos")))]),
                new("II. Fundamentos de derecho", [.. argumentos.Select(a => new ArgumentoLegal(
                    $"{a.Texto.Letra}. {a.Texto.Titulo}", $"{a.Texto.Norma}. {T("carta.alcance", a.Valores)}", [.. a.Texto.Fundamento.Select(f => Llenar(f, a.Valores)).Where(f => f.Length > 0)]))]),
                new("III. Peticiones", [new PuntosLegal([.. argumentos.Select(a => T("carta.peticion_argumento", a.Valores)), .. Renglones(T("carta.peticiones"))])]),
                new("IV. Documentos que se solicitan", [
                    new ParrafoLegal(T("carta.documentos_intro")),
                    new PuntosLegal([.. Renglones(T("carta.documentos")).Concat(argumentos.SelectMany(a => a.Texto.Pruebas.Select(x => Llenar(x, a.Valores)))).Where(x => x.Length > 0).Distinct()])]),
                new("V. Anexos", [new PuntosLegal([.. Renglones(T("carta.anexos")), .. s.Anexos.Select(Limpio).Where(x => x.Length > 0).Select(ConPunto)])]),
            ],
            new("VI. Notificaciones", [new ParrafoLegal(T("carta.notificaciones"))]),
            Firma(p, T("carta.despedida")),
            Anexo(s, s.Radicado, "Anexo. Relación de comparendos",
                [$"Derecho de petición {s.Radicado} ante {Limpio(s.Destinatario.Nombre)}. {cuantos}{(total is null ? string.Empty : $" por {total}")}.", $"Argumentos: {letras}."],
                "Argumentos", r => string.Join(", ", r.Letras.Order())),
            Limpio(p.Nombre), Limpio(p.Documento), $"Derecho de petición {s.Radicado}", s.VistaPrevia);
    }

    /// <summary>
    /// El escrito que reitera una petición vencida. Lleva su propia relación con los comparendos que siguen pendientes, con el número que
    /// tienen en el anexo de la carta. Si el organismo contestó algo sin resolver, no se dice que guardó silencio.
    /// </summary>
    public static DocumentoLegal Insistencia(ContenidoTextoDp texto, SolicitudInsistencia i)
    {
        var s = i.Original;
        var p = s.Peticionario;
        var valores = DeInsistencia(i);
        string T(string clave) => Bloque(texto, clave, valores);
        var organismo = Limpio(s.Destinatario.Nombre);

        return new DocumentoLegal(
            "Insistencia del derecho de petición", $"Ante {organismo}",
            [("Radicado interno", i.Radicado), ("Derecho de petición", s.Radicado), ("Radicado del organismo", Limpio(i.RadicadoOrganismo)), ("Presentado", Fecha(i.RadicadaEl)), ("Término vencido", Fecha(i.VencioEl))],
            LugarYFecha(p, i.Fecha), organismo, Destinatario(s.Destinatario),
            T("insistencia.referencia"), T("insistencia.apertura"),
            [
                new("I. Hechos", [new PuntosLegal(Renglones(T("insistencia.hechos")))]),
                new("II. Fundamentos de derecho", [.. Renglones(T("insistencia.fundamentos")).Select(x => new ParrafoLegal(x))]),
                new("III. Peticiones", [new PuntosLegal(Renglones(T("insistencia.peticiones"))), .. Opcional(texto, "insistencia.advertencia", valores)]),
                new("IV. Anexos", [new PuntosLegal([.. Renglones(T("insistencia.anexos")), .. s.Anexos.Select(Limpio).Where(x => x.Length > 0).Select(ConPunto)])]),
            ],
            new("V. Notificaciones", [new ParrafoLegal(T("insistencia.notificaciones"))]),
            Firma(p, T("insistencia.despedida")),
            Anexo(s, i.Radicado, "Anexo. Comparendos pendientes de respuesta",
                [$"Insistencia {i.Radicado} del derecho de petición {s.Radicado} ante {organismo}. {Cuantos(s.Renglones.Count)}.", .. i.CartaConAnexo ? ["El número de la primera columna es el del anexo del derecho de petición."] : Array.Empty<string>()],
                "Respuesta", r => i.SinFondo.Contains(r.ComparendoId) ? "Sin resolver de fondo" : "Sin respuesta"),
            Limpio(p.Nombre), Limpio(p.Documento), $"Insistencia {i.Radicado} del derecho de petición {s.Radicado}", s.VistaPrevia);
    }

    /// <summary>Las partes que con estos datos quedarían vacías: con un texto así, la carta o la insistencia no podrían salir.</summary>
    public static IEnumerable<BloqueCatalogo> EnBlanco(ContenidoTextoDp texto, SolicitudInsistencia i)
    {
        var carta = Comunes(i.Original);
        var insistencia = DeInsistencia(i);
        var argumentos = texto.Argumentos.Where(a => i.Original.Renglones.Any(r => r.Letras.Contains(a.Letra))).Select(a => DelArgumento(carta, i.Original, a, null)).ToList();
        return CatalogoTextoDp.Bloques.Where(b => !b.Opcional
            && (b.Variables.Contains("argumento.letra") ? argumentos : [b.Variables.Contains("insistencia.radicado") ? insistencia : carta])
                .Exists(valores => Llenar(texto.Bloques.GetValueOrDefault(b.Clave) ?? string.Empty, valores).Length == 0));
    }

    /// <summary>Asunto y cuerpo del correo, sin el marco. Todo va escapado: el texto del abogado no puede meter HTML.</summary>
    public static (string Asunto, string Cuerpo) CorreoCarta(ContenidoTextoDp texto, SolicitudCarta s) => Correo(texto, "correo", Comunes(s), s.Peticionario);

    public static (string Asunto, string Cuerpo) CorreoInsistencia(ContenidoTextoDp texto, SolicitudInsistencia i) => Correo(texto, "correo_insistencia", DeInsistencia(i), i.Original.Peticionario);

    private static (string Asunto, string Cuerpo) Correo(ContenidoTextoDp texto, string grupo, Dictionary<string, string?> valores, PeticionarioCarta p)
    {
        var firma = string.IsNullOrWhiteSpace(p.RepresentanteNombre) ? Html(p.Nombre) : $"{Html(p.RepresentanteNombre)}<br>{Html(Cargo(p))} — {Html(p.Nombre)}";
        return (Limpio(Bloque(texto, $"{grupo}.asunto", valores)),
            $"{string.Concat(Renglones(Bloque(texto, $"{grupo}.cuerpo", valores)).Select(x => $"<p>{Html(x)}</p>"))}<p>Atentamente,<br>{firma}</p>");
    }

    private static string Html(string? dato) => WebUtility.HtmlEncode(Limpio(dato));

    private static AnexoLegal Anexo(SolicitudCarta s, string radicado, string titulo, IReadOnlyList<string> notas, string ultimaColumna, Func<RenglonCarta, string> ultima) => new(
        $"Radicado interno {radicado}", titulo, notas,
        [new("N.º", 0.06f), new("Comparendo", 0.27f), new("Placa", 0.11f), new("Fecha", 0.14f), new("Código", 0.11f), new("Valor", 0.15f, Derecha: true), new(ultimaColumna, 0.17f)],
        [.. s.Renglones.OrderBy(r => r.Orden).Select(r => (IReadOnlyList<string>)
            [r.Orden.ToString(CultureInfo.InvariantCulture), Limpio(r.Numero), Limpio(r.Placa), r.Fecha?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty, Limpio(r.Codigo), Formato.Pesos(r.Valor) ?? string.Empty, ultima(r)])],
        Total(s) is { } total ? $"Total: {total}" : null);

    private static Dictionary<string, string?> DeInsistencia(SolicitudInsistencia i) => new(Comunes(i.Original), StringComparer.Ordinal)
    {
        ["carta.fecha"] = Fecha(i.RadicadaEl),
        ["insistencia.radicado"] = i.Radicado,
        ["insistencia.fecha"] = Fecha(i.Fecha),
        ["insistencia.presentada"] = Fecha(i.RadicadaEl),
        ["insistencia.canal"] = Minuscula(Limpio(i.CanalOriginal)),
        ["insistencia.radicado_organismo"] = Limpio(i.RadicadoOrganismo),
        ["insistencia.vencio"] = Fecha(i.VencioEl),
        ["insistencia.habiles"] = i.HabilesVencidos > 0 ? i.HabilesVencidos.ToString(CultureInfo.InvariantCulture) : null,
        ["insistencia.sin_fondo"] = Cuales(i.Original.Renglones, r => i.SinFondo.Contains(r.ComparendoId), i.Original.Renglones.Count == 1 ? "el comparendo del anexo" : "los comparendos del anexo"),
        ["insistencia.en_estudio"] = i.EnEstudio is { } dijo ? Fecha(dijo) : null,
        ["insistencia.total_carta"] = Math.Max(i.TotalCarta, i.Original.Renglones.Count).ToString(CultureInfo.InvariantCulture),
        ["insistencia.parcial"] = i.TotalCarta <= i.Original.Renglones.Count ? null
            : i.Original.Renglones.Count == 1 ? "el comparendo relacionado en el anexo de este escrito" : $"los {i.Original.Renglones.Count} comparendos relacionados en el anexo de este escrito",
        // Ningún comparendo tuvo respuesta. Solo entonces se afirma el silencio total y sus efectos.
        ["insistencia.silencio"] = i.TotalCarta <= i.Original.Renglones.Count && !i.Original.Renglones.Any(r => i.SinFondo.Contains(r.ComparendoId)) ? "sí" : null,
        ["insistencia.con_anexo"] = i.CartaConAnexo ? "sí" : null,
    };

    /// <summary>Lo que se puede insertar en cualquier bloque (<see cref="CatalogoTextoDp"/>).</summary>
    private static Dictionary<string, string?> Comunes(SolicitudCarta s)
    {
        if (s.Renglones.Count == 0)
            throw new ReglaException("SIN_COMPARENDOS", "La carta no tiene comparendos.");
        var p = s.Peticionario;
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["empresa.nombre"] = Limpio(p.Nombre),
            ["empresa.nit"] = Limpio(p.Documento),
            ["representante.nombre"] = Limpio(p.RepresentanteNombre),
            ["representante.documento"] = Limpio(p.RepresentanteDocumento),
            ["representante.cargo"] = Minuscula(Cargo(p)),
            ["organismo.nombre"] = Limpio(s.Destinatario.Nombre),
            ["respuesta.direccion"] = Limpio(p.Direccion),
            ["respuesta.ciudad"] = Limpio(p.Ciudad),
            ["respuesta.correo"] = Limpio(p.CorreoRespuesta),
            ["carta.radicado"] = s.Radicado,
            ["carta.fecha"] = Fecha(s.Fecha),
            ["carta.total"] = s.Renglones.Count.ToString(CultureInfo.InvariantCulture),
            ["carta.varios"] = s.Renglones.Count == 1 ? null : "sí",
            ["carta.comparendo"] = s.Renglones.Count == 1 ? Limpio(s.Renglones[0].Numero) : null,
            ["carta.valor"] = Total(s),
            ["carta.datos"] = DatosDelAnexo(s),
            ["carta.flota"] = s.Flota?.ToString(),
            ["carta.de_camara"] = DeCamara(s),
            ["carta.sin_notificar"] = Cuales(s.Renglones, r => !r.ConsteNotificacion, s.Renglones.Count == 1 ? "ese comparendo" : "esos comparendos"),
        };
    }

    /// <summary>«número, placa, fecha, infracción y valor»: las columnas del anexo que están llenas en todos. No se promete un dato que falta.</summary>
    private static string DatosDelAnexo(SolicitudCarta s) => Enumerar([.. new (string Nombre, Func<RenglonCarta, bool> Tiene)[]
    {
        ("número", _ => true), ("placa", r => Limpio(r.Placa).Length > 0), ("fecha", r => r.Fecha is not null), ("infracción", r => Limpio(r.Codigo).Length > 0), ("valor", r => r.Valor > 0m),
    }.Where(x => s.Renglones.All(x.Tiene)).Select(x => x.Nombre)]);

    private static Dictionary<string, string?> DelArgumento(Dictionary<string, string?> comunes, SolicitudCarta s, TextoArgumento a, DateOnly? corteCamaras)
    {
        var suyos = s.Renglones.Where(r => r.Letras.Contains(a.Letra)).ToList();
        var valores = new Dictionary<string, string?>(comunes, StringComparer.Ordinal)
        {
            ["argumento.letra"] = a.Letra.ToString(),
            ["argumento.cuantos"] = suyos.Count.ToString(CultureInfo.InvariantCulture),
            ["argumento.sin_notificar"] = Cuales(suyos, r => !r.ConsteNotificacion, "los comparendos marcados con este argumento"),
            ["argumento.acuerdo_pago"] = suyos.Any(r => r.AcuerdoPago) ? "sí" : null,
            // Al volver a armar una carta, el registro puede ser más nuevo que ella: no cita una fecha que no había llegado.
            ["camaras.corte"] = corteCamaras is { } c && c <= s.Fecha ? Fecha(c) : null,
        };
        valores["argumento.peticion"] = Llenar(a.Peticion, valores).TrimEnd('.');
        return valores;
    }

    /// <summary>«las letras D, F y G»: los argumentos que solo se usan con lo que detectó una cámara. Vacío si no hay ninguno.</summary>
    private static string? DeCamara(SolicitudCarta s)
    {
        var letras = s.Renglones.SelectMany(r => r.Letras).Where(l => l >= LetraArgumento.D).Distinct().Order().Select(l => l.ToString()).ToList();
        return letras.Count == 0 ? null : $"{(letras.Count == 1 ? "la letra" : "las letras")} {Enumerar(letras)}";
    }

    /// <summary>
    /// De cuáles se puede afirmar algo: de todos, de ninguno (vacío) o, si hay de los dos, de los que se nombran por su número en el anexo.
    /// </summary>
    private static string? Cuales(IReadOnlyList<RenglonCarta> renglones, Func<RenglonCarta, bool> cumple, string todos)
    {
        var son = renglones.Where(cumple).Select(r => r.Orden).Order().ToList();
        return son.Count == 0 ? null
            : son.Count == renglones.Count ? todos
            : son.Count == 1 ? $"el comparendo {son[0]} del anexo"
            : $"los comparendos {Enumerar(Tramos(son))} del anexo";
    }

    /// <summary>1, 2, 3, 5 → «1 a 3», «5».</summary>
    private static List<string> Tramos(List<int> ordenados)
    {
        var tramos = new List<string>();
        for (var i = 0; i < ordenados.Count; i++)
        {
            var desde = i;
            while (i + 1 < ordenados.Count && ordenados[i + 1] == ordenados[i] + 1)
                i++;
            if (i - desde >= 2)
                tramos.Add($"{ordenados[desde]} a {ordenados[i]}");
            else
                tramos.AddRange(Enumerable.Range(desde, i - desde + 1).Select(k => ordenados[k].ToString(CultureInfo.InvariantCulture)));
        }

        return tramos;
    }

    private static string Enumerar(List<string> items) => items.Count <= 1 ? string.Concat(items)
        : $"{string.Join(", ", items.Take(items.Count - 1))} {(items[^1].StartsWith('I') || items[^1].StartsWith('i') ? "e" : "y")} {items[^1]}";

    private static FirmaLegal Firma(PeticionarioCarta p, string despedida) => new(
        despedida,
        [.. (string.IsNullOrWhiteSpace(p.RepresentanteNombre) ? [] : new[] { Limpio(p.RepresentanteNombre), Cargo(p) }), Limpio(p.Nombre), $"NIT {Limpio(p.Documento)}"],
        p.Firma);

    private static string Cargo(PeticionarioCarta p) => Limpio(p.RepresentanteCargo) is { Length: > 0 } cargo ? cargo : "Representante legal";

    private static string LugarYFecha(PeticionarioCarta p, DateOnly fecha) => Limpio(p.Ciudad) is { Length: > 0 } ciudad ? $"{ciudad}, {Fecha(fecha)}" : Fecha(fecha);

    private static IReadOnlyList<string> Destinatario(DestinatarioCarta d) => [.. new[] { Limpio(d.Direccion), Limpio(d.Correo), Limpio(d.Ciudad) }.Where(x => x.Length > 0)];

    /// <summary>Vacío si a alguno le falta el valor: la suma de los demás no es el valor total.</summary>
    private static string? Total(SolicitudCarta s) => s.Renglones.All(r => r.Valor > 0m) ? Formato.Pesos(s.Renglones.Sum(r => r.Valor)) : null;

    private static string Cuantos(int n) => n == 1 ? "1 comparendo" : $"{n} comparendos";

    private static string Fecha(DateOnly f) => Formato.Fecha(f)!;

    private static string ConPunto(string texto) => texto.EndsWith('.') ? texto : $"{texto}.";

    /// <summary>«Representante legal» dentro de una frase es «representante legal»; «RL» y los nombres en mayúsculas quedan igual.</summary>
    private static string Minuscula(string texto) => texto.Length > 1 && char.IsUpper(texto[0]) && char.IsLower(texto[1]) ? char.ToLowerInvariant(texto[0]) + texto[1..] : texto;

    /// <summary>Un dato va en una sola línea: un salto dentro de un nombre partiría un punto numerado en dos.</summary>
    private static string Limpio(string? dato) => Espacios().Replace(dato ?? string.Empty, " ").Trim();

    private static string Bloque(ContenidoTextoDp texto, string clave, IReadOnlyDictionary<string, string?> valores) =>
        texto.Bloques.TryGetValue(clave, out var bloque) && Llenar(bloque, valores) is { Length: > 0 } lleno ? lleno : throw Incompleto();

    private static ParrafoLegal[] Opcional(ContenidoTextoDp texto, string clave, IReadOnlyDictionary<string, string?> valores) =>
        texto.Bloques.TryGetValue(clave, out var bloque) && Llenar(bloque, valores) is { Length: > 0 } lleno ? [new ParrafoLegal(lleno)] : [];

    /// <summary>«de» + «el comparendo 7» se escribe «del comparendo 7».</summary>
    private static string Llenar(string texto, IReadOnlyDictionary<string, string?> valores) =>
        MotorPlantillas.Renderizar(texto, valores, html: false).Replace(" de el comparendo", " del comparendo", StringComparison.Ordinal).Trim();

    private static List<string> Renglones(string bloque) => [.. bloque.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0)];

    private static ReglaException Incompleto() => new("TEXTO_INCOMPLETO", "Al texto aprobado de los derechos de petición le falta una parte. Revísalo y apruébalo de nuevo.");
}
