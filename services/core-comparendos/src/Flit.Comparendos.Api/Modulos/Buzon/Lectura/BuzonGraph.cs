using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Flit.Comparendos.Api.Modulos.Buzon.Lectura;

/// <summary>
/// Épica #14915: el buzón real (cuenta de correo corporativa) por la API de Graph con credenciales de aplicación. SOLO
/// LECTURA: únicamente hace GET (mensajes por delta y adjuntos); nunca mueve, marca ni borra, porque V1 usa el mismo buzón.
/// Leer por la API no marca los correos como leídos. El cursor es el enlace delta/next que devuelve la API; antes de
/// seguirlo se comprueba que apunte al mismo servidor y al mismo buzón.
/// Permiso que hay que conceder a la aplicación: Mail.Read (de aplicación), idealmente limitado a este buzón.
/// </summary>
public sealed partial class BuzonGraph(HttpClient http, TokenGraph token, OpcionesBuzon opciones, TimeProvider time) : IBuzonCorreo
{
    public const string HttpClientName = "comparendos-buzon";
    internal const string Raiz = "https://graph.microsoft.com/v1.0/";
    private const string Campos = "internetMessageId,from,subject,receivedDateTime,body,hasAttachments";

    public bool Conectado => true;

    private string Usuario => Uri.EscapeDataString(opciones.Buzon);

    public async Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct)
    {
        if (!CursorValido(cursor, opciones.Buzon))
            return await LeerDesdeAsync(PrimeraLectura(), ct).ConfigureAwait(false);
        try
        {
            return await LeerDesdeAsync(cursor!, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone)
        {
            // El cursor caducó: se vuelve a leer la ventana inicial; los ya guardados los descarta el Message-ID.
            return await LeerDesdeAsync(PrimeraLectura(), ct).ConfigureAwait(false);
        }
    }

    private async Task<LecturaBuzon> LeerDesdeAsync(string url, CancellationToken ct)
    {
        var mensajes = new List<MensajeBuzon>();
        var siguiente = url;
        for (var pagina = 0; pagina < Math.Max(1, opciones.PaginasPorLectura); pagina++)
        {
            using var json = await GetJsonAsync(siguiente, ct).ConfigureAwait(false);
            var raiz = json.RootElement;
            if (raiz.TryGetProperty("value", out var valores))
            {
                foreach (var m in valores.EnumerateArray())
                {
                    if (m.TryGetProperty("@removed", out _))
                        continue;
                    mensajes.Add(await MensajeAsync(m, ct).ConfigureAwait(false));
                }
            }

            if (raiz.TryGetProperty("@odata.nextLink", out var next) && next.GetString() is { Length: > 0 } n && CursorValido(n, opciones.Buzon))
            {
                siguiente = n;
                continue;
            }

            if (raiz.TryGetProperty("@odata.deltaLink", out var delta) && delta.GetString() is { Length: > 0 } d && CursorValido(d, opciones.Buzon))
                return new LecturaBuzon(mensajes, d);
            throw new InvalidOperationException("La lectura del buzón no devolvió un punto de avance válido.");
        }

        // Quedan páginas: se sigue en la próxima lectura desde aquí (los repetidos los descarta el Message-ID).
        return new LecturaBuzon(mensajes, siguiente);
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

    private string PrimeraLectura()
    {
        var desde = time.GetUtcNow().AddDays(-Math.Max(1, opciones.DiasIniciales)).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        return $"{Raiz}users/{Usuario}/mailFolders/inbox/messages/delta?$select={Campos}&$filter=receivedDateTime+ge+{desde}";
    }

    /// <summary>
    /// El cursor viene de la base: solo se sigue si es https al servidor de la API (puerto por defecto, sin usuario) y a la
    /// lista de mensajes (o su delta) de un buzón. Si el segmento del usuario es una dirección, debe ser el buzón
    /// configurado; la API suele devolverlo con el id del usuario, que no se puede comparar aquí: ahí lo limita el permiso
    /// de la aplicación, que en el directorio debe quedar restringido a este buzón (requisito de despliegue).
    /// </summary>
    internal static bool CursorValido(string? cursor, string buzon)
    {
        if (string.IsNullOrWhiteSpace(cursor) || !Uri.TryCreate(cursor, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) ||
            !uri.Host.Equals("graph.microsoft.com", StringComparison.OrdinalIgnoreCase))
            return false;
        var ruta = RutaMensajes().Match(uri.AbsolutePath);
        if (!ruta.Success)
            return false;
        var usuario = Uri.UnescapeDataString(ruta.Groups[1].Value);
        return !usuario.Contains('@', StringComparison.Ordinal) || usuario.Equals(buzon, StringComparison.OrdinalIgnoreCase);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^/v1\.0/users/([^/]+)/(?:mailFolders(?:/[^/]+|\('[^/']+'\))/)?messages(?:/delta)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex RutaMensajes();

    private async Task<MensajeBuzon> MensajeAsync(JsonElement m, CancellationToken ct)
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
