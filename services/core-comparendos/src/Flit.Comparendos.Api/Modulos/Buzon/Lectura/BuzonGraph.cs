using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: el buzón real (cuenta de correo corporativa) por la API de Graph con credenciales de aplicación. SOLO
/// LECTURA: únicamente hace GET (mensajes, carpetas y adjuntos); nunca mueve, marca ni borra, porque V1 usa el mismo buzón.
/// Leer por la API no marca los correos como leídos.
/// <para>
/// Lee TODAS las carpetas (reglas o personas mueven correo fuera de la bandeja de entrada) menos Enviados, Borradores,
/// Elementos eliminados, Correo no deseado y Bandeja de salida y lo que cuelga de ellas, identificadas por su nombre conocido
/// en la API (no por el texto, que cambia con el idioma). Ronda 4: se listan las carpetas y se consulta
/// <c>/mailFolders/{id}/messages</c> por <c>receivedDateTime</c> ascendente SOLO en las que se leen (el correo no deseado,
/// miles al mes, no gasta el tope); cada carpeta tiene su propio tope de páginas por lectura, así todas avanzan. NO el delta
/// (habría que llevar un cursor por carpeta y atender la caducidad de cada uno). Un correo movido conserva su fecha de
/// recibido: se ve una vez, donde esté, si se mueve entre carpetas que se leen; lo repetido lo descarta el Message-ID. Cada
/// lectura repite <see cref="OpcionesBuzon.SolapeMinutos"/> antes de la marca. Límite conocido (GIA): un correo que se
/// RESTAURA desde una carpeta excluida (p. ej. «No es correo no deseado») con fecha de recibido anterior a la marca menos el
/// solape no se ve; el perfil del no deseado del ensayo sirve para decidir si esa carpeta se lee.
/// </para>
/// El cursor (JSON en <c>buzon_estado.cursor</c>, sin migración) es <c>{"desde"}</c>: la fecha hasta la que TODAS las carpetas
/// que se leen están al día. No guarda enlaces: los de página solo se siguen dentro de una lectura y a la misma ruta. Un
/// cursor viejo (enlace delta) o inválido vuelve a leer la ventana inicial.
/// Permiso que hay que conceder a la aplicación: Mail.Read (de aplicación), idealmente limitado a este buzón.
/// </summary>
public sealed partial class BuzonGraph(HttpClient http, TokenGraph token, OpcionesBuzon opciones, TimeProvider time) : IBuzonCorreo
{
    public const string HttpClientName = "comparendos-buzon";
    internal const string Raiz = "https://graph.microsoft.com/v1.0/";
    private const string Campos = "internetMessageId,from,subject,receivedDateTime,body,hasAttachments";

    /// <summary>Carpetas que no se leen, por su nombre conocido en la API.</summary>
    public static readonly string[] CarpetasExcluidas = ["sentitems", "drafts", "deleteditems", "junkemail", "outbox"];

    public bool Conectado => true;

    private string Usuario => Uri.EscapeDataString(opciones.Buzon);

    /// <summary>Una carpeta del buzón: id, nombre visible, total de correos y si se lee.</summary>
    public sealed record Carpeta(string Id, string Nombre, int Total, bool Excluida);

    /// <summary>Cursor: la marca de fecha del buzón (lo anterior ya se leyó en todas las carpetas que se leen).</summary>
    internal sealed record CursorFechas(DateTimeOffset Desde);

    private static readonly JsonSerializerOptions JsonCursor = new(JsonSerializerDefaults.Web);

    internal static string Serializar(CursorFechas c) => JsonSerializer.Serialize(c, JsonCursor);

    internal static CursorFechas? LeerCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor) || !cursor.TrimStart().StartsWith('{'))
            return null;
        try
        {
            // Un JSON sin «desde» no lee el buzón desde el año 1: cuenta como cursor inválido (ventana inicial).
            return JsonSerializer.Deserialize<CursorFechas>(cursor, JsonCursor) is { } c && c.Desde != default ? c : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct)
    {
        var previo = LeerCursor(cursor);
        var marca = previo?.Desde ?? time.GetUtcNow().AddDays(-Math.Max(1, opciones.DiasIniciales));
        var desde = previo is null ? marca : marca.AddMinutes(-Math.Max(0, opciones.SolapeMinutos));
        var carpetas = await CarpetasAsync(ct).ConfigureAwait(false);

        var mensajes = new List<MensajeBuzon>();
        DateTimeOffset? maximo = null;
        DateTimeOffset? minimoIncompleto = null;
        foreach (var carpeta in carpetas.Where(c => !c.Excluida))
        {
            var (leidos, maxCarpeta, completa) = await LeerCarpetaAsync(carpeta, desde, marca, ct).ConfigureAwait(false);
            mensajes.AddRange(leidos);
            if (maxCarpeta is { } mc && (maximo is null || mc > maximo))
                maximo = mc;
            if (!completa)
            {
                // Lo leído de esa carpeta llega hasta su fecha más reciente (orden ascendente): de ahí no se puede pasar.
                var hasta = maxCarpeta ?? desde;
                if (minimoIncompleto is null || hasta < minimoIncompleto)
                    minimoIncompleto = hasta;
            }
        }

        // La marca solo avanza hasta donde TODAS las carpetas que se leen quedaron al día; lo repetido lo descarta el Message-ID.
        var nueva = minimoIncompleto is { } m ? Mayor(m, marca) : Mayor(maximo, marca);
        var excluidos = carpetas.Where(c => c.Excluida).GroupBy(c => c.Nombre, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(c => c.Total), StringComparer.Ordinal);
        if (carpetas.Count >= MaxCarpetas)
            excluidos[CarpetasSinListar] = 0; // GIA: el corte por límite no es silencioso (el ensayo lo muestra)
        return new LecturaBuzon(mensajes, Serializar(new CursorFechas(nueva))) { Excluidos = excluidos, Pendiente = minimoIncompleto is not null };
    }

    private static DateTimeOffset Mayor(DateTimeOffset? a, DateTimeOffset b) => a is { } x && x > b ? x : b;

    private string Consulta(string idCarpeta, DateTimeOffset desde, string campos, int top)
    {
        var d = desde.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        return $"{Raiz}users/{Usuario}/mailFolders/{Uri.EscapeDataString(idCarpeta)}/messages?$select={campos}&$filter=receivedDateTime+ge+{d}&$orderby=receivedDateTime+asc&$top={top.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Una carpeta, desde la fecha, hasta <see cref="OpcionesBuzon.PaginasPorLectura"/> páginas (cada carpeta tiene su tope:
    /// todas avanzan). GIA: las páginas que todavía no pasan de la marca (el solape) no gastan el tope, así una ráfaga de más
    /// de un tope dentro del solape no deja la marca quieta para siempre (con un techo de <see cref="MaxPaginasSolape"/>).
    /// </summary>
    private async Task<(List<MensajeBuzon> Mensajes, DateTimeOffset? Maximo, bool Completa)> LeerCarpetaAsync(Carpeta carpeta, DateTimeOffset desde, DateTimeOffset marca, CancellationToken ct)
    {
        var mensajes = new List<MensajeBuzon>();
        DateTimeOffset? maximo = null;
        var url = Consulta(carpeta.Id, desde, Campos, 50);
        var paginas = 0;
        for (var total = 0; total < MaxPaginasSolape && paginas < Math.Max(1, opciones.PaginasPorLectura); total++)
        {
            using var json = await GetJsonAsync(url, ct).ConfigureAwait(false);
            if (json.RootElement.TryGetProperty("value", out var valores))
            {
                foreach (var m in valores.EnumerateArray())
                {
                    if (m.TryGetProperty("receivedDateTime", out var r) && r.TryGetDateTimeOffset(out var f) && (maximo is null || f > maximo))
                        maximo = f;
                    mensajes.Add(await MensajeAsync(m, carpeta.Nombre, ct).ConfigureAwait(false));
                }
            }

            if (maximo is { } mx && mx > marca)
                paginas++;
            if (!json.RootElement.TryGetProperty("@odata.nextLink", out var next) || next.GetString() is not { Length: > 0 } n)
                return (mensajes, maximo, true);
            url = SiguienteValido(n, url) ? n : throw new InvalidOperationException("La lectura del buzón no devolvió un punto de avance válido.");
        }

        return (mensajes, maximo, false);
    }

    /// <summary>
    /// La página siguiente solo se sigue si es https al servidor de la API, sin usuario ni puerto raro, y a la MISMA ruta que
    /// la consulta (misma carpeta del mismo buzón). Los enlaces no se guardan en la base: solo viven dentro de una lectura.
    /// </summary>
    internal static bool SiguienteValido(string siguiente, string consulta)
    {
        if (!Uri.TryCreate(siguiente, UriKind.Absolute, out var s) || !Uri.TryCreate(consulta, UriKind.Absolute, out var c))
            return false;
        return s.Scheme == Uri.UriSchemeHttps && s.IsDefaultPort && string.IsNullOrEmpty(s.UserInfo)
            && s.Host.Equals("graph.microsoft.com", StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.AbsolutePath, c.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Todas las carpetas del buzón (y subcarpetas, hasta <see cref="ProfundidadSubcarpetas"/> niveles y
    /// <see cref="MaxCarpetas"/> carpetas), marcando como excluidas las de nombre conocido <see cref="CarpetasExcluidas"/> y
    /// todo lo que cuelga de ellas (una carpeta borrada queda DENTRO de Elementos eliminados). Las excluidas llevan el nombre
    /// de su raíz. Se arma una vez por lectura.
    /// </summary>
    public async Task<IReadOnlyList<Carpeta>> CarpetasAsync(CancellationToken ct)
    {
        var raices = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var conocida in CarpetasExcluidas)
        {
            try
            {
                using var json = await GetJsonAsync($"{Raiz}users/{Usuario}/mailFolders/{conocida}?$select=id,displayName", ct).ConfigureAwait(false);
                if (Texto(json.RootElement, "id") is { Length: > 0 } id)
                    raices[id] = Texto(json.RootElement, "displayName") is { Length: > 0 } n ? n : conocida;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
            }
        }

        var lista = new List<Carpeta>();
        await HijasAsync($"{Raiz}users/{Usuario}/mailFolders?$select=id,displayName,childFolderCount,totalItemCount&$top=250", null, raices, lista, 1, ct).ConfigureAwait(false);
        return lista;
    }

    private async Task HijasAsync(string url, string? raizExcluida, Dictionary<string, string> raices, List<Carpeta> lista, int nivel, CancellationToken ct)
    {
        if (nivel > ProfundidadSubcarpetas || lista.Count >= MaxCarpetas)
            return;
        // GIA: el listado también viene por páginas; se siguen (a la misma ruta) hasta el límite de carpetas.
        var hijas = new List<JsonElement>();
        var siguiente = url;
        while (siguiente is not null && lista.Count + hijas.Count < MaxCarpetas)
        {
            using var json = await GetJsonAsync(siguiente, ct).ConfigureAwait(false);
            if (json.RootElement.TryGetProperty("value", out var valores))
                hijas.AddRange(valores.EnumerateArray().Select(v => v.Clone()));
            siguiente = json.RootElement.TryGetProperty("@odata.nextLink", out var n) && n.GetString() is { Length: > 0 } enlace
                ? (SiguienteValido(enlace, url) ? enlace : throw new InvalidOperationException("La lectura del buzón no devolvió un punto de avance válido."))
                : null;
        }

        foreach (var h in hijas)
        {
            if (Texto(h, "id") is not { Length: > 0 } id || lista.Count >= MaxCarpetas)
                continue;
            var excluida = raizExcluida ?? (raices.TryGetValue(id, out var r) ? r : null);
            var total = h.TryGetProperty("totalItemCount", out var t) && t.TryGetInt32(out var n) ? n : 0;
            lista.Add(new Carpeta(id, excluida ?? Texto(h, "displayName") ?? "(sin nombre)", total, excluida is not null));
            if (h.TryGetProperty("childFolderCount", out var c) && c.TryGetInt32(out var cuantas) && cuantas > 0)
                await HijasAsync($"{Raiz}users/{Usuario}/mailFolders/{Uri.EscapeDataString(id)}/childFolders?$select=id,displayName,childFolderCount,totalItemCount&$top=250",
                    excluida, raices, lista, nivel + 1, ct).ConfigureAwait(false);
        }
    }

    public const int ProfundidadSubcarpetas = 5;
    public const int MaxCarpetas = 500;
    public const int MaxPaginasSolape = 200;

    /// <summary>Entrada de <see cref="LecturaBuzon.Excluidos"/> cuando el buzón tiene más carpetas de las que se listan.</summary>
    public const string CarpetasSinListar = "(límite de carpetas alcanzado: hay carpetas que no se leen)";

    /// <summary>Perfil de una carpeta en la ventana (ensayo, ronda 4): solo remitente y fecha, sin cuerpos, adjuntos ni asuntos.</summary>
    public async Task<(int Total, IReadOnlyList<string> Remitentes, bool Truncado)> RemitentesDeCarpetaAsync(string nombreConocido, DateTimeOffset desde, int maxPaginas, CancellationToken ct)
    {
        var remitentes = new List<string>();
        var url = Consulta(nombreConocido, desde, "from,receivedDateTime", 500);
        for (var pagina = 0; pagina < maxPaginas; pagina++)
        {
            using var json = await GetJsonAsync(url, ct).ConfigureAwait(false);
            if (json.RootElement.TryGetProperty("value", out var valores))
            {
                foreach (var m in valores.EnumerateArray())
                {
                    remitentes.Add(m.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Object &&
                                   from.TryGetProperty("emailAddress", out var ea) ? Texto(ea, "address") ?? string.Empty : string.Empty);
                }
            }

            if (!json.RootElement.TryGetProperty("@odata.nextLink", out var next) || next.GetString() is not { Length: > 0 } n)
                return (remitentes.Count, remitentes, false);
            url = SiguienteValido(n, url) ? n : throw new InvalidOperationException("La lectura del buzón no devolvió un punto de avance válido.");
        }

        return (remitentes.Count, remitentes, true);
    }

    public async Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(idAdjunto);
        var partes = idAdjunto.Split('|');
        if (partes.Length != 2 || partes[0].Length == 0 || partes[1].Length == 0)
            throw new ArgumentException("Identificador de adjunto inválido.", nameof(idAdjunto));
        var url = $"{Raiz}users/{Usuario}/messages/{Uri.EscapeDataString(partes[0])}/attachments/{Uri.EscapeDataString(partes[1])}/$value";
        using var respuesta = await GetAsync(url, ct).ConfigureAwait(false);
        if (respuesta.Content.Headers.ContentLength > FiltroAdjuntos.MaximoBytes)
            throw new InvalidOperationException("El adjunto supera el tamaño permitido.");
        await using var stream = await respuesta.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memoria = new MemoryStream();
        var buffer = new byte[81920];
        int leidos;
        while ((leidos = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (memoria.Length + leidos > FiltroAdjuntos.MaximoBytes)
                throw new InvalidOperationException("El adjunto supera el tamaño permitido.");
            memoria.Write(buffer, 0, leidos);
        }

        return memoria.ToArray();
    }

    private async Task<MensajeBuzon> MensajeAsync(JsonElement m, string? carpeta, CancellationToken ct)
    {
        var id = Texto(m, "id") ?? string.Empty;
        var messageId = Texto(m, "internetMessageId") is { Length: > 0 } mid ? mid : $"<graph-{id}>";
        var remitente = m.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Object &&
                        from.TryGetProperty("emailAddress", out var ea) ? Texto(ea, "address") ?? string.Empty : string.Empty;
        var recibido = m.TryGetProperty("receivedDateTime", out var r) && r.TryGetDateTimeOffset(out var f) ? f : time.GetUtcNow();
        var cuerpo = m.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object ? Texto(b, "content") : null;
        var adjuntos = m.TryGetProperty("hasAttachments", out var ha) && ha.ValueKind == JsonValueKind.True && id.Length > 0
            ? await AdjuntosAsync(id, ct).ConfigureAwait(false)
            : [];
        var autenticacion = id.Length > 0 ? await AutenticacionAsync(id, ct).ConfigureAwait(false) : null;
        return new MensajeBuzon(messageId, remitente, Texto(m, "subject") ?? string.Empty, recibido, cuerpo, adjuntos)
        {
            AutenticacionRemitente = autenticacion,
            Carpeta = carpeta,
        };
    }

    /// <summary>
    /// La cabecera Authentication-Results que puso el servidor receptor: la primera de la lista (las de más abajo las pudo
    /// escribir cualquiera que envió el correo). Se pide aparte porque el delta no garantiza devolver las cabeceras.
    /// </summary>
    private async Task<string?> AutenticacionAsync(string idMensaje, CancellationToken ct)
    {
        var url = $"{Raiz}users/{Usuario}/messages/{Uri.EscapeDataString(idMensaje)}?$select=internetMessageHeaders";
        using var json = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("internetMessageHeaders", out var cabeceras) || cabeceras.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var c in cabeceras.EnumerateArray())
        {
            if (string.Equals(Texto(c, "name"), "Authentication-Results", StringComparison.OrdinalIgnoreCase))
                return Texto(c, "value") is { Length: > 0 } v ? (v.Length > 1000 ? v[..1000] : v) : null;
        }

        return null;
    }

    /// <summary>Solo archivos (no elementos anidados como otro correo) y no incrustados en el cuerpo; sin descargar el contenido.</summary>
    private async Task<IReadOnlyList<AdjuntoBuzon>> AdjuntosAsync(string idMensaje, CancellationToken ct)
    {
        var url = $"{Raiz}users/{Usuario}/messages/{Uri.EscapeDataString(idMensaje)}/attachments?$select=id,name,contentType,size,isInline";
        using var json = await GetJsonAsync(url, ct).ConfigureAwait(false);
        var lista = new List<AdjuntoBuzon>();
        if (!json.RootElement.TryGetProperty("value", out var valores))
            return lista;
        foreach (var a in valores.EnumerateArray())
        {
            if (Texto(a, "@odata.type") != "#microsoft.graph.fileAttachment")
                continue;
            if (a.TryGetProperty("isInline", out var inline) && inline.ValueKind == JsonValueKind.True)
                continue;
            var tamano = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var t) ? t : 0;
            lista.Add(new AdjuntoBuzon($"{idMensaje}|{Texto(a, "id")}", Texto(a, "name") ?? "adjunto", Texto(a, "contentType") ?? string.Empty, tamano));
        }

        return lista;
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var respuesta = await GetAsync(url, ct).ConfigureAwait(false);
        await using var stream = await respuesta.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>Única salida a la API: GET. Si responde error, la lectura falla entera y se reintenta desde el mismo cursor.</summary>
    private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get, url);
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token.ObtenerAsync(http, opciones, ct).ConfigureAwait(false));
        pedido.Headers.TryAddWithoutValidation("Prefer", "outlook.body-content-type=\"text\"");
        pedido.Headers.TryAddWithoutValidation("Prefer", "odata.maxpagesize=50");
        var respuesta = await http.SendAsync(pedido, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!respuesta.IsSuccessStatusCode)
        {
            var estado = (int)respuesta.StatusCode;
            respuesta.Dispose();
            throw new HttpRequestException($"El buzón respondió {estado.ToString(CultureInfo.InvariantCulture)}.", null, (System.Net.HttpStatusCode)estado);
        }

        return respuesta;
    }

    private static string? Texto(JsonElement e, string propiedad) =>
        e.TryGetProperty(propiedad, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// Token de aplicación (client credentials) con secreto o con certificado (aserción firmada RS256). Se guarda en memoria
/// hasta 5 minutos antes de vencer. El secreto y el token nunca se escriben en logs.
/// </summary>
public sealed class TokenGraph(TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _candado = new(1, 1);
    private string? _token;
    private DateTimeOffset _vence;

    public void Dispose() => _candado.Dispose();

    public async Task<string> ObtenerAsync(HttpClient http, OpcionesBuzon opciones, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(opciones);
        if (_token is not null && time.GetUtcNow() < _vence)
            return _token;
        await _candado.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_token is not null && time.GetUtcNow() < _vence)
                return _token;
            var endpoint = $"https://login.microsoftonline.com/{Uri.EscapeDataString(opciones.TenantId!)}/oauth2/v2.0/token";
            var campos = new Dictionary<string, string>
            {
                ["client_id"] = opciones.ClientId!,
                ["scope"] = "https://graph.microsoft.com/.default",
                ["grant_type"] = "client_credentials",
            };
            if (!string.IsNullOrWhiteSpace(opciones.CertificadoBase64))
            {
                campos["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                campos["client_assertion"] = Asercion(opciones, endpoint);
            }
            else
            {
                campos["client_secret"] = opciones.ClientSecret!;
            }

            using var contenido = new FormUrlEncodedContent(campos);
            using var respuesta = await http.PostAsync(new Uri(endpoint), contenido, ct).ConfigureAwait(false);
            if (!respuesta.IsSuccessStatusCode)
                throw new HttpRequestException($"No se obtuvo acceso al buzón ({((int)respuesta.StatusCode).ToString(CultureInfo.InvariantCulture)}).");
            using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var token = json.RootElement.GetProperty("access_token").GetString() ?? throw new InvalidOperationException("Acceso al buzón sin token.");
            var segundos = json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            _token = token;
            _vence = time.GetUtcNow().AddSeconds(Math.Max(60, segundos - 300));
            return token;
        }
        finally
        {
            _candado.Release();
        }
    }

    private string Asercion(OpcionesBuzon opciones, string audiencia)
    {
        using var certificado = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(opciones.CertificadoBase64!), opciones.CertificadoClave);
        using var rsa = certificado.GetRSAPrivateKey() ?? throw new InvalidOperationException("El certificado del buzón no tiene llave privada RSA.");
        var ahora = time.GetUtcNow().ToUnixTimeSeconds();
        var cabecera = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["x5t"] = Base64Url(certificado.GetCertHash()),
        });
        var cuerpo = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["aud"] = audiencia,
            ["iss"] = opciones.ClientId!,
            ["sub"] = opciones.ClientId!,
            ["jti"] = Guid.NewGuid().ToString(),
            ["nbf"] = ahora,
            ["exp"] = ahora + 600,
        });
        var firmar = Base64Url(Encoding.UTF8.GetBytes(cabecera)) + "." + Base64Url(Encoding.UTF8.GetBytes(cuerpo));
        var firma = rsa.SignData(Encoding.ASCII.GetBytes(firmar), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return firmar + "." + Base64Url(firma);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
