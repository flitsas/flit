using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Flit.Iruc.Api.Adjuntos;

public sealed class FileManagerOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string FilesPath { get; set; } = "api/v1/files";
    public string Category { get; set; } = "iruc";
    public int TimeoutSeconds { get; set; } = 60;
    public string AuthToken { get; set; } = string.Empty;
}

/// <summary>
/// Cliente del file-manager de FLIT (mismo contrato que core-comparendos): POST /files crea el registro y da la URL firmada
/// de subida; GET /files/{id}/presigned-url, la de descarga. La URL firmada solo la usa el servicio: nunca sale al cliente.
/// Lo que sube va cifrado; la referencia guardada es <c>{clave}@{id del file-manager}</c>.
/// </summary>
internal sealed class AlmacenFileManager(HttpClient http, IOptions<FileManagerOptions> options, CifradorAdjuntos cifrador) : IAlmacenAdjuntos
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly FileManagerOptions _o = options.Value;

    public async Task<AdjuntoGuardado> GuardarEcontratoAsync(Guid tenantId, Guid id, byte[] contenido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contenido);
        if (tenantId == Guid.Empty)
            throw new ArgumentException("La compañía es obligatoria.", nameof(tenantId));
        ReglasAdjunto.ValidarPdf(contenido);
        var clave = ReglasAdjunto.ClaveEcontrato(tenantId, id);
        var huella = ReglasAdjunto.Huella(contenido);
        var pedido = new CrearArchivo(_o.Category, $"{id:D}.enc", ["econtrato"], new Dictionary<string, string>
        {
            ["tenantId"] = tenantId.ToString("D"),
            ["clave"] = clave,
            ["sha256"] = huella,
        });

        using var msg = new HttpRequestMessage(HttpMethod.Post, _o.FilesPath)
        {
            Content = JsonContent.Create(pedido, options: Json),
        };
        Autenticar(msg);
        using var resp = await http.SendAsync(msg, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var creado = await resp.Content.ReadFromJsonAsync<ArchivoCreado>(Json, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(creado?.Id) || creado.PresignedUrl?.Url is not { Length: > 0 } url)
            throw new InvalidOperationException("file-manager: respuesta de creación sin id o sin URL firmada.");

        await SubirAsync(creado.PresignedUrl, url, cifrador.Cifrar(contenido, clave), $"{id:D}.enc", ct).ConfigureAwait(false);
        return new AdjuntoGuardado($"{clave}@{creado.Id}", huella, contenido.LongLength);
    }

    public async Task<byte[]?> LeerAsync(Guid tenantId, string referencia, CancellationToken ct)
    {
        if (ReglasAdjunto.Interpretar(tenantId, referencia) is not { ExternoId: { } externo } r)
            return null;

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_o.FilesPath}/{Uri.EscapeDataString(externo)}/presigned-url");
        Autenticar(req);
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadFromJsonAsync<UrlFirmadaRespuesta>(Json, ct).ConfigureAwait(false);
        if (body?.PresignedUrl?.Url is not { Length: > 0 } url)
            return null;
        var cifrado = await http.GetByteArrayAsync(new Uri(url), ct).ConfigureAwait(false);
        try
        {
            return cifrador.Descifrar(cifrado, r.Clave);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private async Task SubirAsync(UrlFirmada firmada, string url, byte[] bytes, string nombre, CancellationToken ct)
    {
        var put = string.Equals(firmada.Method, "PUT", StringComparison.OrdinalIgnoreCase);
        Exception? ultimo = null;
        for (var intento = 0; intento < 2; intento++)
        {
            try
            {
                using HttpContent contenido = put ? Crudo(bytes) : Formulario(firmada, bytes, nombre);
                using var resp = put
                    ? await http.PutAsync(new Uri(url), contenido, ct).ConfigureAwait(false)
                    : await http.PostAsync(new Uri(url), contenido, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                ultimo = ex;
            }
        }

        throw new InvalidOperationException("file-manager: no se pudo subir el archivo tras reintentar.", ultimo);
    }

    private static ByteArrayContent Crudo(byte[] bytes)
    {
        var c = new ByteArrayContent(bytes);
        c.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return c;
    }

    private static MultipartFormDataContent Formulario(UrlFirmada firmada, byte[] bytes, string nombre)
    {
        var form = new MultipartFormDataContent();
        foreach (var (k, v) in firmada.Fields ?? [])
            form.Add(new StringContent(v), k);
        form.Add(Crudo(bytes), "file", nombre);
        return form;
    }

    private void Autenticar(HttpRequestMessage req)
    {
        if (!string.IsNullOrWhiteSpace(_o.AuthToken))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.AuthToken);
    }

    private sealed record CrearArchivo(
        [property: JsonPropertyName("category")] string Category,
        [property: JsonPropertyName("filename")] string Filename,
        [property: JsonPropertyName("tags")] IReadOnlyList<string> Tags,
        [property: JsonPropertyName("metadata")] IReadOnlyDictionary<string, string> Metadata);

    private sealed record ArchivoCreado(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("presignedUrl")] UrlFirmada? PresignedUrl);

    private sealed record UrlFirmadaRespuesta([property: JsonPropertyName("presignedUrl")] UrlFirmada? PresignedUrl);

    private sealed record UrlFirmada(
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("method")] string? Method,
        [property: JsonPropertyName("fields")] Dictionary<string, string>? Fields);
}
