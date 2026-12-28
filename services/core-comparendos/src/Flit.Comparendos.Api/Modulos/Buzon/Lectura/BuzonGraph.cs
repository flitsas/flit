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
public sealed partial class BuzonGraph(HttpClient http, TokenGraph token, OpcionesBuzon opciones, TimeProvider time, IFiltroPrevioBuzon? filtro = null) : IBuzonCorreo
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
    /// <param name="Fallas">REX (ronda 8): lecturas seguidas en que falló cada carpeta (id → veces); se borra al leerla bien.</param>
    internal sealed record CursorFechas(DateTimeOffset Desde, Dictionary<string, int>? Fallas = null);

    /// <summary>A partir de cuántas lecturas seguidas fallando, una carpeta deja de frenar la marca (con aviso).</summary>
    public const int FallasParaSaltar = 3;

    private static readonly JsonSerializerOptions JsonCursor = new(JsonSerializerDefaults.Web);

    internal static string Serializar(CursorFechas c)
    {
        var json = JsonSerializer.Serialize(c, JsonCursor);
        return json.Length <= 4000 ? json : JsonSerializer.Serialize(c with { Fallas = null }, JsonCursor);
    }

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
        var fallas = new List<string>();
        var conteoFallas = new Dictionary<string, int>(StringComparer.Ordinal);
        var saltadas = 0;
        foreach (var carpeta in carpetas.Where(c => !c.Excluida))
        {
            var (leidos, maxCarpeta, completa, falla) = await LeerCarpetaAsync(carpeta, desde, marca, ct).ConfigureAwait(false);
            if (falla is not null)
            {
                var veces = (previo?.Fallas?.GetValueOrDefault(carpeta.Id) ?? 0) + 1;
                conteoFallas[carpeta.Id] = veces;
                if (veces >= FallasParaSaltar)
                {
                    // REX: una carpeta que falla siempre no traba a las demás: deja de frenar la marca, con aviso.
                    saltadas++;
                    fallas.Add($"una carpeta falla desde hace {veces.ToString(CultureInfo.InvariantCulture)} lecturas seguidas y ya no frena el avance; correos de esa carpeta pueden quedar sin leer ({falla})");
                    mensajes.AddRange(leidos);
                    continue;
                }

                fallas.Add(falla);
            }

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
        return new LecturaBuzon(mensajes, Serializar(new CursorFechas(nueva, conteoFallas.Count > 0 ? conteoFallas : null)))
        {
            Excluidos = excluidos, Pendiente = minimoIncompleto is not null, Fallas = fallas, CarpetasSaltadas = saltadas,
        };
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
    private async Task<(List<MensajeBuzon> Mensajes, DateTimeOffset? Maximo, bool Completa, string? Falla)> LeerCarpetaAsync(Carpeta carpeta, DateTimeOffset desde, DateTimeOffset marca, CancellationToken ct)
    {
        var mensajes = new List<MensajeBuzon>();
        DateTimeOffset? maximo = null;
        var url = Consulta(carpeta.Id, desde, Campos, 50);
        var paginas = 0;
        try
        {
            for (var total = 0; total < MaxPaginasSolape && paginas < Math.Max(1, opciones.PaginasPorLectura); total++)
            {
                using var json = await GetJsonAsync(url, ct).ConfigureAwait(false);
                var valores = Valores(json.RootElement);
                // Ronda 8 (rendimiento): de lo que ya es ruido por remitente/asunto o ya está guardado no se piden cabeceras ni adjuntos.
                var omitir = filtro is null ? [] : await filtro.OmitirDetalleAsync(
                    valores.Select(v => (IdMensaje(v), Remitente(v), Texto(v, "subject") ?? string.Empty)).ToList(), ct).ConfigureAwait(false);
                foreach (var m in valores)
                {
                    if (Fecha(m, "receivedDateTime") is { } f && (maximo is null || f > maximo))
                        maximo = f;
                    mensajes.Add(await MensajeAsync(m, carpeta.Nombre, !omitir.Contains(IdMensaje(m)), ct).ConfigureAwait(false));
                }

                if (maximo is { } mx && mx > marca)
                    paginas++;
                if (Siguiente(json.RootElement, url, TipoEnlace.Mensajes) is not { } n)
                    return (mensajes, maximo, true, null);
                url = n;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Ronda 5: una carpeta que falla a mitad no tumba la lectura: queda incompleta (la marca no pasa de lo leído en ella).
            return (mensajes, maximo, false, Diagnostico(ex, url));
        }

        return (mensajes, maximo, false, null);
    }

    internal enum TipoEnlace
    {
        Mensajes,
        Carpetas,
    }

    /// <summary>
    /// La página siguiente solo se sigue si es https al servidor de la API (puerto por defecto, sin usuario) y tiene la FORMA de
    /// lo que se pidió: mensajes de una carpeta, o el listado de carpetas (o subcarpetas), de un buzón. Ronda 5: no se exige la
    /// misma ruta literal porque la API la reescribe con el id del usuario y de la carpeta (p. ej. <c>junkemail</c> → su id).
    /// Si el segmento del usuario es una dirección, debe ser la misma de la consulta. Los enlaces no se guardan en la base:
    /// solo viven dentro de una lectura.
    /// </summary>
    internal static bool SiguienteValido(string siguiente, string consulta, TipoEnlace tipo = TipoEnlace.Mensajes)
    {
        if (!Uri.TryCreate(siguiente, UriKind.Absolute, out var s) || !Uri.TryCreate(consulta, UriKind.Absolute, out var c))
            return false;
        if (s.Scheme != Uri.UriSchemeHttps || !s.IsDefaultPort || !string.IsNullOrEmpty(s.UserInfo) || !s.Host.Equals("graph.microsoft.com", StringComparison.OrdinalIgnoreCase))
            return false;
        var forma = (tipo == TipoEnlace.Mensajes ? RutaMensajesCarpeta() : RutaCarpetas()).Match(RutaNormalizada(s));
        if (!forma.Success)
            return false;
        var usuario = Uri.UnescapeDataString(forma.Groups[1].Value);
        var usuarioConsulta = RutaNormalizada(c).Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2) ?? string.Empty;
        return !usuario.Contains('@', StringComparison.Ordinal) || usuario.Equals(usuarioConsulta, StringComparison.OrdinalIgnoreCase);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^/v1\.0/users/([^/]+)/mailFolders/[^/]+/messages$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex RutaMensajesCarpeta();

    [System.Text.RegularExpressions.GeneratedRegex(@"^/v1\.0/users/([^/]+)/mailFolders(?:/[^/]+/childFolders)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex RutaCarpetas();

    /// <summary>
    /// GIA (ronda 5): la API devuelve los enlaces también en forma canónica, <c>users('id')/mailFolders('id')/…</c> (a veces
    /// con <c>%27</c>). Se lleva a <c>users/id/mailFolders/id/…</c> antes de validar; algo que no encaje sigue sin seguirse.
    /// </summary>
    internal static string RutaNormalizada(Uri u) =>
        ParentesisConComillas().Replace(Uri.UnescapeDataString(u.AbsolutePath), m => "/" + m.Groups[1].Value);

    [System.Text.RegularExpressions.GeneratedRegex(@"\('([^/']*)'\)", System.Text.RegularExpressions.RegexOptions.None, 100)]
    private static partial System.Text.RegularExpressions.Regex ParentesisConComillas();

    // JULES (ronda 5): el usuario de la API (su id) se fija con el primer enlace de la lectura, y un enlace de mensajes no
    // puede apuntar a una carpeta excluida (salvo el perfil del no deseado, que la recorre a propósito).
    private string? _usuarioApi;
    private readonly HashSet<string> _idsExcluidos = new(StringComparer.Ordinal);

    /// <summary>El enlace a la página siguiente, validado; null si no hay. Uno inválido es una falla de lectura (con diagnóstico).</summary>
    private string? Siguiente(JsonElement raiz, string consulta, TipoEnlace tipo, bool permitirExcluida = false)
    {
        if (Texto(raiz, "@odata.nextLink") is not { Length: > 0 } n)
            return null;
        if (!SiguienteValido(n, consulta, tipo))
            throw new ErrorLecturaBuzon($"enlace de página con forma inesperada ({RutaSegura(n)})");
        var segmentos = RutaNormalizada(new Uri(n)).Split('/', StringSplitOptions.RemoveEmptyEntries);
        var usuario = segmentos.ElementAtOrDefault(2) ?? string.Empty;
        if (!usuario.Contains('@', StringComparison.Ordinal))
        {
            _usuarioApi ??= usuario;
            if (!string.Equals(_usuarioApi, usuario, StringComparison.OrdinalIgnoreCase))
                throw new ErrorLecturaBuzon($"enlace de página a otro usuario ({RutaSegura(n)})");
        }

        if (tipo == TipoEnlace.Mensajes && !permitirExcluida)
        {
            var carpeta = segmentos.ElementAtOrDefault(4) ?? string.Empty;
            if (_idsExcluidos.Contains(carpeta) || CarpetasExcluidas.Contains(carpeta, StringComparer.OrdinalIgnoreCase))
                throw new ErrorLecturaBuzon($"enlace de página a una carpeta excluida ({RutaSegura(n)})");
        }

        return n;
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
            hijas.AddRange(Valores(json.RootElement).Select(v => v.Clone()));
            siguiente = Siguiente(json.RootElement, siguiente, TipoEnlace.Carpetas);
        }

        foreach (var h in hijas)
        {
            if (Texto(h, "id") is not { Length: > 0 } id || lista.Count >= MaxCarpetas)
                continue;
            var excluida = raizExcluida ?? (raices.TryGetValue(id, out var r) ? r : null);
            var total = (int)Math.Min(int.MaxValue, Entero(h, "totalItemCount") ?? 0);
            lista.Add(new Carpeta(id, excluida ?? Texto(h, "displayName") ?? "(sin nombre)", total, excluida is not null));
            if (excluida is not null)
                _idsExcluidos.Add(id);
            if (Entero(h, "childFolderCount") is > 0)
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
    /// <remarks>Ronda 5: no es todo o nada: si falla a mitad devuelve lo que alcanzó con el diagnóstico en <c>Falla</c>.</remarks>
    public async Task<(int Total, IReadOnlyList<string> Remitentes, bool Truncado, string? Falla)> RemitentesDeCarpetaAsync(string nombreConocido, DateTimeOffset desde, int maxPaginas, CancellationToken ct)
    {
        var remitentes = new List<string>();
        var url = Consulta(nombreConocido, desde, "from,receivedDateTime", 500);
        try
        {
            for (var pagina = 0; pagina < maxPaginas; pagina++)
            {
                using var json = await GetJsonAsync(url, ct, tamanoPagina: 500).ConfigureAwait(false);
                foreach (var m in Valores(json.RootElement))
                    remitentes.Add(Remitente(m));
                if (Siguiente(json.RootElement, url, TipoEnlace.Mensajes, permitirExcluida: true) is not { } n)
                    return (remitentes.Count, remitentes, false, null);
                url = n;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (remitentes.Count, remitentes, true, Diagnostico(ex, url));
        }

        return (remitentes.Count, remitentes, true, null);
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

    /// <summary>El Message-ID con el que se deduplica (el de internet o, si no hay, uno con el id del buzón).</summary>
    private static string IdMensaje(JsonElement m) =>
        Texto(m, "internetMessageId") is { Length: > 0 } mid ? mid : $"<graph-{Texto(m, "id") ?? string.Empty}>";

    /// <param name="conDetalle">Ronda 8: false = sin pedir cabeceras ni adjuntos (ruido por encabezado o ya guardado).</param>
    private async Task<MensajeBuzon> MensajeAsync(JsonElement m, string? carpeta, bool conDetalle, CancellationToken ct)
    {
        var id = Texto(m, "id") ?? string.Empty;
        var messageId = Texto(m, "internetMessageId") is { Length: > 0 } mid ? mid : $"<graph-{id}>";
        var remitente = Remitente(m);
        var recibido = Fecha(m, "receivedDateTime") ?? time.GetUtcNow();
        var cuerpo = Objeto(m, "body") is { } b ? Texto(b, "content") : null;
        var adjuntos = conDetalle && Propiedad(m, "hasAttachments") is { ValueKind: JsonValueKind.True } && id.Length > 0
            ? await AdjuntosAsync(id, ct).ConfigureAwait(false)
            : [];
        var autenticacion = conDetalle && id.Length > 0 ? await AutenticacionAsync(id, ct).ConfigureAwait(false) : AutenticacionCorreo.NoLeida;
        return new MensajeBuzon(messageId, remitente, Texto(m, "subject") ?? string.Empty, recibido, cuerpo, adjuntos)
        {
            AutenticacionRemitente = autenticacion,
            Carpeta = carpeta,
        };
    }

    /// <summary>
    /// La cabecera Authentication-Results que puso el servidor receptor: la primera de la lista (las de más abajo las pudo
    /// escribir cualquiera que envió el correo). Y si dijo por dónde entró: esa la borra el servidor cuando la trae un correo de
    /// afuera. Se pide aparte porque el delta no garantiza devolver las cabeceras.
    /// </summary>
    private async Task<string?> AutenticacionAsync(string idMensaje, CancellationToken ct)
    {
        var url = $"{Raiz}users/{Usuario}/messages/{Uri.EscapeDataString(idMensaje)}?$select=internetMessageHeaders";
        // JULES: por mensaje no se reintenta (la lectura no debe quedar minutos con la transacción abierta): si falla, la
        // carpeta queda incompleta y la próxima lectura lo repite.
        using var json = await GetJsonSiExisteAsync(url, ct).ConfigureAwait(false);
        // Todo correo recibido trae alguna cabecera: una lista vacía tampoco es una lectura.
        if (json is null || Propiedad(json.RootElement, "internetMessageHeaders") is not { ValueKind: JsonValueKind.Array } cabeceras
            || !cabeceras.EnumerateArray().Any(c => Texto(c, "name") is { Length: > 0 }))
            return AutenticacionCorreo.NoLeida;
        string? Primera(string nombre) => cabeceras.EnumerateArray()
            .Where(c => string.Equals(Texto(c, "name"), nombre, StringComparison.OrdinalIgnoreCase)).Select(c => Texto(c, "value")).FirstOrDefault();
        return AutenticacionCorreo.Unir(Primera("X-MS-Exchange-Organization-AuthAs"), Primera("Authentication-Results"));
    }

    /// <summary>Solo archivos (no elementos anidados como otro correo) y no incrustados en el cuerpo; sin descargar el contenido.</summary>
    private async Task<IReadOnlyList<AdjuntoBuzon>> AdjuntosAsync(string idMensaje, CancellationToken ct)
    {
        var url = $"{Raiz}users/{Usuario}/messages/{Uri.EscapeDataString(idMensaje)}/attachments?$select=id,name,contentType,size,isInline";
        using var json = await GetJsonSiExisteAsync(url, ct).ConfigureAwait(false);
        var lista = new List<AdjuntoBuzon>();
        if (json is null)
            return lista;
        foreach (var a in Valores(json.RootElement))
        {
            if (Texto(a, "@odata.type") != "#microsoft.graph.fileAttachment")
                continue;
            if (Propiedad(a, "isInline") is { ValueKind: JsonValueKind.True })
                continue;
            var tamano = Entero(a, "size") ?? 0;
            lista.Add(new AdjuntoBuzon($"{idMensaje}|{Texto(a, "id")}", Texto(a, "name") ?? "adjunto", Texto(a, "contentType") ?? string.Empty, tamano));
        }

        return lista;
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct, int tamanoPagina = 50, bool reintentar = true)
    {
        using var respuesta = await GetAsync(url, ct, tamanoPagina, reintentar).ConfigureAwait(false);
        await using var stream = await respuesta.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        try
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new ErrorLecturaBuzon($"respuesta que no es JSON en {RutaSegura(url)} (línea {ex.LineNumber?.ToString(CultureInfo.InvariantCulture) ?? "?"})", ex);
        }
    }

    /// <summary>
    /// Por mensaje (cabeceras, adjuntos): sin reintentos y un 404 (lo movieron o borraron entre el listado y el pedido) es
    /// «no hay» en vez de cortar la carpeta (GIA). Otro error sí la deja incompleta.
    /// </summary>
    private async Task<JsonDocument?> GetJsonSiExisteAsync(string url, CancellationToken ct)
    {
        try
        {
            return await GetJsonAsync(url, ct, reintentar: false).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public const int MaxReintentos = 3;

    /// <summary>
    /// Única salida a la API: GET. Ronda 5: ante 429 o 5xx reintenta hasta <see cref="MaxReintentos"/> veces (Retry-After de
    /// la API, hasta 20 s; si no, espera exponencial). Si sigue fallando, lanza con el código y la ruta saneada en el mensaje.
    /// </summary>
    private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct, int tamanoPagina = 50, bool reintentar = true)
    {
        for (var intento = 0; ; intento++)
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, url);
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token.ObtenerAsync(http, opciones, ct).ConfigureAwait(false));
            pedido.Headers.TryAddWithoutValidation("Prefer", "outlook.body-content-type=\"text\"");
            pedido.Headers.TryAddWithoutValidation("Prefer", $"odata.maxpagesize={tamanoPagina.ToString(CultureInfo.InvariantCulture)}");
            var respuesta = await http.SendAsync(pedido, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (respuesta.IsSuccessStatusCode)
                return respuesta;
            var estado = (int)respuesta.StatusCode;
            var espera = respuesta.Headers.RetryAfter?.Delta;
            respuesta.Dispose();
            if (reintentar && (estado == 429 || estado >= 500) && intento < MaxReintentos)
            {
                var ms = espera is { } d ? Math.Min(20_000, d.TotalMilliseconds) : Math.Max(0, opciones.EsperaReintentoMs) * Math.Pow(2, intento);
                await Task.Delay(TimeSpan.FromMilliseconds(ms), time, ct).ConfigureAwait(false);
                continue;
            }

            throw new HttpRequestException($"El buzón respondió {estado.ToString(CultureInfo.InvariantCulture)} en {RutaSegura(url)}.", null, (System.Net.HttpStatusCode)estado);
        }
    }

    /// <summary>
    /// Ruta para diagnóstico, sin datos: lo que sigue a <c>/v1.0/</c>, con el buzón como «{buzón}», los segmentos largos (ids)
    /// como «{id}» y sin la consulta (solo si había token de página).
    /// </summary>
    public static string RutaSegura(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u))
            return "(url inválida)";
        // «mailFolders('AAMk…')» → «mailFolders/{id}»; el usuario (dirección o id) siempre es «{buzón}».
        var ruta = System.Text.RegularExpressions.Regex.Replace(Uri.UnescapeDataString(u.AbsolutePath), @"\('[^']*'\)", "/{id}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100));
        var partes = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select((texto, i) =>
            i == 1 ? "{buzón}"
            : texto.Length > 24 || texto.Contains('@', StringComparison.Ordinal) || texto.Contains('\'', StringComparison.Ordinal) ? "{id}" : texto);
        return string.Join('/', partes) + (u.Query.Contains("skiptoken", StringComparison.OrdinalIgnoreCase) ? " (página siguiente)" : string.Empty);
    }

    /// <summary>Diagnóstico de una falla sin datos del correo: tipo, código HTTP y ruta saneada o el detalle del JSON.</summary>
    public static string Diagnostico(Exception ex, string url)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex switch
        {
            HttpRequestException h => h.Message.StartsWith("El buzón respondió", StringComparison.Ordinal)
                ? h.Message
                : $"sin conexión con el buzón en {RutaSegura(url)} ({(h.StatusCode is { } s ? ((int)s).ToString(CultureInfo.InvariantCulture) : "sin código")})",
            ErrorLecturaBuzon e => e.Message,
            InvalidOperationException or FormatException or KeyNotFoundException => $"{ex.GetType().Name} leyendo {RutaSegura(url)}: {ex.Message}",
            _ => $"{ex.GetType().Name} en {RutaSegura(url)}",
        };
    }

    // ---------- Lectura tolerante del JSON (ronda 5): un nulo o un tipo distinto es «sin dato», nunca una excepción ----------

    private static JsonElement? Propiedad(JsonElement e, string propiedad) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(propiedad, out var v) ? v : null;

    private static JsonElement? Objeto(JsonElement e, string propiedad) => Propiedad(e, propiedad) is { ValueKind: JsonValueKind.Object } o ? o : null;

    private static List<JsonElement> Valores(JsonElement raiz) =>
        Propiedad(raiz, "value") is { ValueKind: JsonValueKind.Array } a ? [.. a.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object)] : [];

    private static DateTimeOffset? Fecha(JsonElement e, string propiedad) =>
        Propiedad(e, propiedad) is { ValueKind: JsonValueKind.String } v && v.TryGetDateTimeOffset(out var f) ? f : null;

    private static long? Entero(JsonElement e, string propiedad) =>
        Propiedad(e, propiedad) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : null;

    /// <summary>La dirección del remitente; vacía si no hay <c>from</c> o <c>emailAddress</c> (borradores, avisos de no entrega, spam).</summary>
    private static string Remitente(JsonElement m) =>
        Objeto(m, "from") is { } from && Objeto(from, "emailAddress") is { } ea ? Texto(ea, "address") ?? string.Empty : string.Empty;

    private static string? Texto(JsonElement e, string propiedad) =>
        Propiedad(e, propiedad) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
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

/// <summary>Ronda 5: una respuesta del buzón que no se pudo leer. El mensaje es un diagnóstico SIN datos del correo.</summary>
public sealed class ErrorLecturaBuzon : InvalidOperationException
{
    public ErrorLecturaBuzon()
    {
    }

    public ErrorLecturaBuzon(string message)
        : base(message)
    {
    }

    public ErrorLecturaBuzon(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
