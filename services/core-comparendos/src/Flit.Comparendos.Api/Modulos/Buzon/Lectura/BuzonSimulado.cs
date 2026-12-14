using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: buzón de simulación con las muestras anonimizadas (.eml incrustados en Modulos/Buzon/Muestras o los de
/// una carpeta). Los mensajes salen en orden de llegada; el cursor es cuántos ya se entregaron.
/// </summary>
public sealed class BuzonSimulado : IBuzonCorreo
{
    private readonly List<(MensajeBuzon Mensaje, IReadOnlyList<byte[]> Adjuntos)> _mensajes;

    public BuzonSimulado(IEnumerable<byte[]> emls)
    {
        ArgumentNullException.ThrowIfNull(emls);
        _mensajes = emls.Select((e, i) => LectorEml.Leer(e, i)).OrderBy(m => m.Mensaje.RecibidoEn).ThenBy(m => m.Mensaje.MessageId, StringComparer.Ordinal).ToList();
    }

    public static BuzonSimulado DesdeMuestrasIncrustadas()
    {
        var ensamblado = typeof(BuzonSimulado).Assembly;
        var emls = ensamblado.GetManifestResourceNames()
            .Where(n => n.Contains(".Modulos.Buzon.Muestras.", StringComparison.Ordinal) && n.EndsWith(".eml", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .Select(n =>
            {
                using var s = ensamblado.GetManifestResourceStream(n)!;
                using var m = new MemoryStream();
                s.CopyTo(m);
                return m.ToArray();
            }).ToList();
        return new BuzonSimulado(emls);
    }

    public static BuzonSimulado DesdeCarpeta(string carpeta) =>
        new(Directory.EnumerateFiles(carpeta, "*.eml").Order(StringComparer.Ordinal).Select(File.ReadAllBytes).ToList());

    public bool Conectado => true;

    public int Total => _mensajes.Count;

    public Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct)
    {
        var desde = int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 0 ? Math.Min(n, _mensajes.Count) : 0;
        var nuevos = _mensajes.Skip(desde).Select(m => m.Mensaje).ToList();
        return Task.FromResult(new LecturaBuzon(nuevos, _mensajes.Count.ToString(CultureInfo.InvariantCulture)));
    }

    public Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct)
    {
        var mensaje = _mensajes.FirstOrDefault(m => m.Mensaje.MessageId == messageId);
        var indice = mensaje.Mensaje?.Adjuntos.ToList().FindIndex(a => a.IdEnBuzon == idAdjunto) ?? -1;
        return indice < 0
            ? throw new InvalidOperationException("El adjunto no existe en el buzón simulado.")
            : Task.FromResult(mensaje.Adjuntos[indice]);
    }
}

/// <summary>
/// Lector mínimo de .eml (RFC 5322 + MIME) solo para el buzón simulado: cabeceras plegadas, palabras codificadas (RFC 2047),
/// multipart anidado, base64 y quoted-printable. El buzón real no lo usa.
/// </summary>
internal static partial class LectorEml
{
    public static (MensajeBuzon Mensaje, IReadOnlyList<byte[]> Adjuntos) Leer(byte[] eml, int indice)
    {
        var (cabeceras, cuerpo) = Partir(Encoding.Latin1.GetString(eml));
        var textos = new List<string>();
        var adjuntos = new List<(string Nombre, string Tipo, byte[] Bytes)>();
        Recorrer(cabeceras, cuerpo, textos, adjuntos);

        var messageId = Cabecera(cabeceras, "message-id")?.Trim() is { Length: > 0 } id ? id : $"<simulado-{indice}@flit.test>";
        var de = Decodificar(Cabecera(cabeceras, "from") ?? string.Empty);
        var direccion = Direccion().Match(de) is { Success: true } m ? m.Groups[1].Value : de.Trim();
        var fecha = Fecha(Cabecera(cabeceras, "date"));
        var lista = adjuntos.Select((a, k) => new AdjuntoBuzon($"{indice}|{k}", a.Nombre, a.Tipo, a.Bytes.LongLength)).ToList();
        var mensaje = new MensajeBuzon(messageId, direccion, Decodificar(Cabecera(cabeceras, "subject") ?? string.Empty).Trim(), fecha,
            textos.Count == 0 ? null : string.Join("\n", textos), lista)
        {
            // Solo la primera (la de más arriba): Partir conserva la primera aparición de cada cabecera.
            AutenticacionRemitente = Cabecera(cabeceras, "authentication-results") is { Length: > 0 } a ? (a.Length > 1000 ? a[..1000] : a) : null,
        };
        return (mensaje, adjuntos.Select(a => a.Bytes).ToList());
    }

    private static void Recorrer(Dictionary<string, string> cabeceras, string cuerpo, List<string> textos, List<(string, string, byte[])> adjuntos)
    {
        var tipoCompleto = Cabecera(cabeceras, "content-type") ?? "text/plain";
        var tipo = tipoCompleto.Split(';')[0].Trim().ToLowerInvariant();
        if (tipo.StartsWith("multipart/", StringComparison.Ordinal) && Parametro(tipoCompleto, "boundary") is { } limite)
        {
            foreach (var parte in cuerpo.Split("--" + limite).Skip(1))
            {
                if (parte.StartsWith("--", StringComparison.Ordinal))
                    break;
                var (c, b) = Partir(parte.TrimStart('\r', '\n'));
                Recorrer(c, b, textos, adjuntos);
            }

            return;
        }

        var bytes = DecodificarCuerpo(cuerpo, Cabecera(cabeceras, "content-transfer-encoding"));
        var disposicion = Cabecera(cabeceras, "content-disposition") ?? string.Empty;
        var nombre = Parametro(disposicion, "filename") ?? Parametro(tipoCompleto, "name");
        if (nombre is null && tipo == "text/plain")
        {
            var charset = Parametro(tipoCompleto, "charset") ?? "utf-8";
            textos.Add(Codificacion(charset).GetString(bytes));
        }
        else if (nombre is not null || disposicion.StartsWith("attachment", StringComparison.OrdinalIgnoreCase))
        {
            adjuntos.Add((Decodificar(nombre ?? "adjunto"), tipo, bytes));
        }
    }

    private static (Dictionary<string, string> Cabeceras, string Cuerpo) Partir(string texto)
    {
        var normal = texto.Replace("\r\n", "\n", StringComparison.Ordinal);
        var corte = normal.IndexOf("\n\n", StringComparison.Ordinal);
        var bloque = corte < 0 ? normal : normal[..corte];
        var cuerpo = corte < 0 ? string.Empty : normal[(corte + 2)..];
        var cabeceras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? ultima = null;
        foreach (var linea in bloque.Split('\n'))
        {
            if (linea.Length > 0 && (linea[0] == ' ' || linea[0] == '\t') && ultima is not null)
            {
                cabeceras[ultima] += " " + linea.Trim();
                continue;
            }

            var dos = linea.IndexOf(':', StringComparison.Ordinal);
            if (dos <= 0)
                continue;
            ultima = linea[..dos].Trim();
            if (!cabeceras.ContainsKey(ultima))
                cabeceras[ultima] = linea[(dos + 1)..].Trim();
        }

        return (cabeceras, cuerpo);
    }

    private static string? Cabecera(Dictionary<string, string> cabeceras, string nombre) => cabeceras.TryGetValue(nombre, out var v) ? v : null;

    private static string? Parametro(string valor, string nombre)
    {
        var m = Regex.Match(valor, $@"(?:^|;)\s*{Regex.Escape(nombre)}\s*=\s*(?:""([^""]*)""|([^;\s]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
    }

    private static byte[] DecodificarCuerpo(string cuerpo, string? codificacion)
    {
        switch ((codificacion ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "base64":
                return Convert.FromBase64String(string.Concat(cuerpo.Where(c => !char.IsWhiteSpace(c))));
            case "quoted-printable":
                return QuotedPrintable(cuerpo, enCabecera: false);
            default:
                return Encoding.Latin1.GetBytes(cuerpo);
        }
    }

    private static byte[] QuotedPrintable(string texto, bool enCabecera)
    {
        var salida = new List<byte>(texto.Length);
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (c == '=' && i + 1 < texto.Length && texto[i + 1] == '\n')
            {
                i++;
                continue;
            }

            if (c == '=' && i + 2 < texto.Length && Uri.IsHexDigit(texto[i + 1]) && Uri.IsHexDigit(texto[i + 2]))
            {
                salida.Add(Convert.ToByte(texto.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }

            salida.Add(enCabecera && c == '_' ? (byte)' ' : (byte)c);
        }

        return [.. salida];
    }

    /// <summary>Palabras codificadas RFC 2047 (=?utf-8?Q?...?= y =?utf-8?B?...?=).</summary>
    /// <summary>
    /// Palabras codificadas RFC 2047 (=?utf-8?Q?...?= y =?utf-8?B?...?=). Las seguidas (solo separadas por espacios) se unen
    /// sin ese espacio y se decodifican juntas, para no partir una letra de varios bytes entre dos palabras.
    /// </summary>
    internal static string Decodificar(string valor)
    {
        var salida = new StringBuilder();
        var bytes = new List<byte>();
        Encoding? codificacion = null;
        var posicion = 0;
        foreach (Match m in PalabraCodificada().Matches(valor))
        {
            var entre = valor[posicion..m.Index];
            var esta = Codificacion(m.Groups[1].Value);
            if (codificacion is null || !string.IsNullOrWhiteSpace(entre) || !ReferenceEquals(esta, codificacion))
            {
                Volcar();
                salida.Append(entre);
            }

            codificacion = esta;
            bytes.AddRange(m.Groups[2].Value.Equals("B", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(m.Groups[3].Value)
                : QuotedPrintable(m.Groups[3].Value, enCabecera: true));
            posicion = m.Index + m.Length;
        }

        Volcar();
        salida.Append(valor[posicion..]);
        return salida.ToString();

        void Volcar()
        {
            if (codificacion is not null && bytes.Count > 0)
                salida.Append(codificacion.GetString([.. bytes]));
            bytes.Clear();
            codificacion = null;
        }
    }

    private static Encoding Codificacion(string charset) =>
        charset.Trim().ToLowerInvariant() switch
        {
            "iso-8859-1" or "latin1" or "windows-1252" => Encoding.Latin1,
            "us-ascii" or "ascii" => Encoding.ASCII,
            _ => Encoding.UTF8,
        };

    private static DateTimeOffset Fecha(string? valor)
    {
        // RFC 5322: "Thu, 18 Sep 2025 11:52:00 -0500" (el día de la semana es opcional).
        var m = FechaRfc().Match(valor ?? string.Empty);
        if (!m.Success)
            return DateTimeOffset.UnixEpoch;
        var local = DateTime.ParseExact($"{m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value} {m.Groups[4].Value}", "d MMM yyyy H:mm:ss", CultureInfo.InvariantCulture);
        var signo = m.Groups[5].Value == "-" ? -1 : 1;
        var horas = int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
        var minutos = int.Parse(m.Groups[7].Value, CultureInfo.InvariantCulture);
        return new DateTimeOffset(local, signo * new TimeSpan(horas, minutos, 0));
    }

    [GeneratedRegex(@"<([^<>@\s]+@[^<>\s]+)>")]
    private static partial Regex Direccion();

    [GeneratedRegex(@"=\?([^?]+)\?([BbQq])\?([^?]*)\?=")]
    private static partial Regex PalabraCodificada();

    [GeneratedRegex(@"(\d{1,2})\s+([A-Za-z]{3})\s+(\d{4})\s+(\d{1,2}:\d{2}:\d{2})\s+([+-])(\d{2})(\d{2})")]
    private static partial Regex FechaRfc();
}
