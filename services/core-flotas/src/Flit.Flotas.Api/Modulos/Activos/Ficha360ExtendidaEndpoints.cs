using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Activos;

public sealed record InspeccionRequest(string EstadoGeneral, string Frenos, string? FrenosNota, string Neumaticos, string? NeumaticosNota, string? Observaciones);

public sealed record ResenaRequest(string? Concesionario, string Titulo, string Observacion);

public sealed record FotoRequest(string Url, string Etiqueta, string? Descripcion, string? FileId = null);

public sealed record PresignedFotoRequest(string Filename, string Etiqueta);

public sealed record DatoManualRequest(string Campo, string Valor, string Justificacion);

internal sealed record ExtensionesLectura(
    InspeccionRequest? Inspeccion,
    DateTimeOffset? InspeccionFecha,
    IReadOnlyList<(DateTimeOffset Fecha, ResenaRequest Datos)> Resenas,
    IReadOnlyList<(Guid Id, DateTimeOffset Fecha, FotoRequest Datos)> Fotos,
    IReadOnlyList<(Guid Id, DateTimeOffset Fecha, DatoManualRequest Datos)> DatosManuales);

/// <summary>
/// Extensiones de Ficha 360° (§2.9, §3.2, §3.7): inspección técnica (frenos y neumáticos), fotografías (con subida
/// directa por URL prefirmada a flit-file-manager-minio + respaldo inline en desarrollo), concesionarios/reseñas y datos
/// manuales con justificación obligatoria (diferenciando Automático vs. Manual).
/// </summary>
internal static class Ficha360ExtendidaEndpoints
{
    private const string AccionInspeccion = "flota.vehiculo.inspeccion";
    private const string AccionResena = "flota.vehiculo.resena";
    private const string AccionFoto = "flota.vehiculo.foto";
    private const string AccionDatoManual = "flota.vehiculo.dato_manual";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static void Map(RouteGroupBuilder api)
    {
        var activos = api.MapGroup("/activos");
        activos.MapGet("/vehiculos/{placa}/extensiones", ObtenerAsync).RequirePermiso(Permisos.ActivosVer).WithName("ExtensionesFicha360");
        activos.MapPut("/vehiculos/{placa}/inspeccion", GuardarInspeccionAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("GuardarInspeccionVehiculo");
        activos.MapPost("/vehiculos/{placa}/resenas", AgregarResenaAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("AgregarResenaVehiculo");
        activos.MapPost("/vehiculos/{placa}/fotos/presigned-upload", CrearPresignedFotoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("PresignedUploadFotoVehiculo");
        activos.MapPost("/vehiculos/{placa}/fotos", AgregarFotoAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("AgregarFotoVehiculo");
        activos.MapPut("/vehiculos/{placa}/datos-manuales", GuardarDatoManualAsync).RequirePermiso(Permisos.ActivosGestionar).WithName("GuardarDatoManualVehiculo");
    }

    internal static (string? BaseUrl, string FilesPath, string? Token) LeerOpcionesFileManager(IConfiguration cfg)
    {
        var baseUrl = (cfg["FileManager:BaseUrl"] ?? Environment.GetEnvironmentVariable("FILE_MANAGER_BASE_URL"))?.Trim();
        var filesPath = (cfg["FileManager:FilesPath"] ?? Environment.GetEnvironmentVariable("FILE_MANAGER_FILES_PATH") ?? "api/v1/files").Trim('/');
        var token = (cfg["FileManager:AuthToken"] ?? Environment.GetEnvironmentVariable("FILE_MANAGER_AUTH_TOKEN"))?.Trim();
        return (string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.TrimEnd('/') + "/", filesPath, token);
    }

    internal static async Task<ExtensionesLectura> LeerExtensionesAsync(FlotasDb db, string placa, CancellationToken ct)
    {
        string[] acciones = [AccionInspeccion, AccionResena, AccionFoto, AccionDatoManual];
        var eventos = await db.Auditoria.AsNoTracking()
            .Where(a => acciones.Contains(a.Accion) && a.Detalle.Contains(placa))
            .OrderByDescending(a => a.Fecha)
            .Take(100)
            .ToListAsync(ct).ConfigureAwait(false);

        InspeccionRequest? inspeccion = null;
        DateTimeOffset? inspFecha = null;
        var resenas = new List<(DateTimeOffset, ResenaRequest)>();
        var fotos = new List<(Guid, DateTimeOffset, FotoRequest)>();
        var manuales = new Dictionary<string, (Guid, DateTimeOffset, DatoManualRequest)>(StringComparer.OrdinalIgnoreCase);

        foreach (var ev in eventos)
        {
            try
            {
                using var doc = JsonDocument.Parse(ev.Detalle);
                if (!doc.RootElement.TryGetProperty("placa", out var pEl) || !string.Equals(pEl.GetString(), placa, StringComparison.Ordinal))
                    continue;
                var datosRaw = doc.RootElement.GetProperty("datos").GetRawText();
                switch (ev.Accion)
                {
                    case AccionInspeccion when inspeccion is null:
                        inspeccion = JsonSerializer.Deserialize<InspeccionRequest>(datosRaw, JsonOpts);
                        inspFecha = ev.Fecha;
                        break;
                    case AccionResena:
                        if (JsonSerializer.Deserialize<ResenaRequest>(datosRaw, JsonOpts) is { } r)
                            resenas.Add((ev.Fecha, r));
                        break;
                    case AccionFoto:
                        if (JsonSerializer.Deserialize<FotoRequest>(datosRaw, JsonOpts) is { } f)
                            fotos.Add((ev.Id, ev.Fecha, f));
                        break;
                    case AccionDatoManual:
                        if (JsonSerializer.Deserialize<DatoManualRequest>(datosRaw, JsonOpts) is { } dm && !manuales.ContainsKey(dm.Campo))
                            manuales[dm.Campo] = (ev.Id, ev.Fecha, dm);
                        break;
                }
            }
            catch
            {
                // Ignorar registros históricos inválidos
            }
        }

        return new ExtensionesLectura(inspeccion, inspFecha, resenas, fotos, manuales.Values.ToList());
    }

    internal static async Task<string?> ResolverUrlLecturaFotoAsync(FotoRequest f, IHttpClientFactory httpFactory, IConfiguration cfg, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(f.FileId))
        {
            var (baseUrl, filesPath, token) = LeerOpcionesFileManager(cfg);
            if (baseUrl is not null)
            {
                try
                {
                    var http = httpFactory.CreateClient("FileManager");
                    using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}{filesPath}/{Uri.EscapeDataString(f.FileId)}/presigned-url?disposition=inline");
                    if (!string.IsNullOrWhiteSpace(token))
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        var dto = await resp.Content.ReadFromJsonAsync<FilePresignedDto>(JsonOpts, ct).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(dto?.PresignedUrl?.Url))
                            return dto.PresignedUrl.Url;
                    }
                }
                catch
                {
                    // Fallback a la URL guardada
                }
            }
        }

        return f.Url;
    }

    private static async Task<IResult> ObtenerAsync(string placa, FlotasDb db, IHttpClientFactory httpFactory, IConfiguration cfg, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        var existe = await db.Vehiculos.AsNoTracking().AnyAsync(x => x.Placa == p, ct).ConfigureAwait(false);
        if (!existe)
            throw new ReglaException("NO_EN_FLOTA", $"{p} no está en la flota de la empresa.", StatusCodes.Status404NotFound);

        var lec = await LeerExtensionesAsync(db, p, ct).ConfigureAwait(false);
        var fotosResueltas = new List<object>(lec.Fotos.Count);
        foreach (var (id, fecha, f) in lec.Fotos)
        {
            var urlEfectiva = await ResolverUrlLecturaFotoAsync(f, httpFactory, cfg, ct).ConfigureAwait(false) ?? f.Url;
            fotosResueltas.Add(new { id, fecha, datos = f with { Url = urlEfectiva } });
        }

        return Results.Ok(new
        {
            placa = p,
            inspeccion = lec.Inspeccion is null ? null : new { id = Guid.Empty, fecha = lec.InspeccionFecha, datos = lec.Inspeccion },
            resenas = lec.Resenas.Select((r, idx) => new { id = $"r-{idx}", fecha = r.Fecha, datos = r.Datos }).ToList(),
            fotos = fotosResueltas,
            datosManuales = lec.DatosManuales.Select(m => new { id = m.Id, fecha = m.Fecha, origen = "manual", m.Datos.Campo, m.Datos.Valor, m.Datos.Justificacion }).ToList(),
        });
    }

    private static async Task<IResult> CrearPresignedFotoAsync(
        string placa,
        PresignedFotoRequest req,
        FlotasDb db,
        IHttpClientFactory httpFactory,
        IConfiguration cfg,
        CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        _ = await ActivosEndpoints.VehiculoAsync(db, p, ct).ConfigureAwait(false);
        var (baseUrl, filesPath, token) = LeerOpcionesFileManager(cfg);
        if (baseUrl is null)
            return Results.Ok(new { modo = "inline" });

        var http = httpFactory.CreateClient("FileManager");
        using var msg = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}{filesPath}")
        {
            Content = JsonContent.Create(new
            {
                category = "flotas/vehiculos",
                filename = string.IsNullOrWhiteSpace(req.Filename) ? $"{p}.jpg" : req.Filename.Trim(),
                tags = new[] { "flotas", "ficha360", p },
                metadata = new Dictionary<string, string> { ["placa"] = p, ["etiqueta"] = req.Etiqueta ?? "frontal" },
            }),
        };
        if (!string.IsNullOrWhiteSpace(token))
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await http.SendAsync(msg, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            return Results.Ok(new { modo = "inline" });

        var creado = await resp.Content.ReadFromJsonAsync<FilePresignedDto>(JsonOpts, ct).ConfigureAwait(false);
        if (creado?.Id is null || creado.PresignedUrl?.Url is null)
            return Results.Ok(new { modo = "inline" });

        return Results.Ok(new
        {
            modo = "minio",
            fileId = creado.Id,
            presignedUrl = creado.PresignedUrl,
        });
    }

    private static async Task<IResult> GuardarInspeccionAsync(string placa, InspeccionRequest req, FlotasDb db, UsuarioActual u, TimeProvider reloj, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        _ = await ActivosEndpoints.VehiculoAsync(db, p, ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = u.EmpresaPropia(),
            UsuarioId = u.UsuarioPropio(),
            Accion = AccionInspeccion,
            Detalle = JsonSerializer.Serialize(new { placa = p, datos = req }, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, fecha = ahora });
    }

    private static async Task<IResult> AgregarResenaAsync(string placa, ResenaRequest req, FlotasDb db, UsuarioActual u, TimeProvider reloj, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        _ = await ActivosEndpoints.VehiculoAsync(db, p, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(req.Titulo) || string.IsNullOrWhiteSpace(req.Observacion))
            throw new ReglaException("RESENA_INCOMPLETA", "Título y observación son obligatorios.", StatusCodes.Status400BadRequest);
        var ahora = reloj.GetUtcNow();
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = u.EmpresaPropia(),
            UsuarioId = u.UsuarioPropio(),
            Accion = AccionResena,
            Detalle = JsonSerializer.Serialize(new { placa = p, datos = req }, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, fecha = ahora });
    }

    private static async Task<IResult> AgregarFotoAsync(string placa, FotoRequest req, FlotasDb db, UsuarioActual u, TimeProvider reloj, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        _ = await ActivosEndpoints.VehiculoAsync(db, p, ct).ConfigureAwait(false);
        var raw = (req.Url ?? string.Empty).Trim();
        var esDataImg = raw.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && raw.Length <= 2_000_000;
        var esHttp = Uri.TryCreate(raw, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        if (!esDataImg && !esHttp && string.IsNullOrWhiteSpace(req.FileId))
            throw new ReglaException("URL_FOTO_INVALIDA", "Sube un archivo de imagen válido o indica una URL http/https.", StatusCodes.Status400BadRequest);
        var ahora = reloj.GetUtcNow();
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = u.EmpresaPropia(),
            UsuarioId = u.UsuarioPropio(),
            Accion = AccionFoto,
            Detalle = JsonSerializer.Serialize(new { placa = p, datos = req with { Url = raw } }, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, fecha = ahora });
    }

    private static async Task<IResult> GuardarDatoManualAsync(string placa, DatoManualRequest req, FlotasDb db, UsuarioActual u, TimeProvider reloj, CancellationToken ct)
    {
        var p = Validacion.Placa(placa);
        _ = await ActivosEndpoints.VehiculoAsync(db, p, ct).ConfigureAwait(false);
        var just = (req.Justificacion ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(req.Campo) || string.IsNullOrWhiteSpace(req.Valor))
            throw new ReglaException("DATO_MANUAL_INCOMPLETO", "Campo y valor son obligatorios.", StatusCodes.Status400BadRequest);
        if (just.Length is < 10 or > 300)
            throw new ReglaException("JUSTIFICACION_REQUERIDA", "La justificación es obligatoria y debe tener entre 10 y 300 caracteres.", StatusCodes.Status400BadRequest);
        var ahora = reloj.GetUtcNow();
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = u.EmpresaPropia(),
            UsuarioId = u.UsuarioPropio(),
            Accion = AccionDatoManual,
            Detalle = JsonSerializer.Serialize(new { placa = p, datos = new DatoManualRequest(req.Campo.Trim(), req.Valor.Trim(), just) }, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { ok = true, origen = "manual", fecha = ahora });
    }

    private sealed record FilePresignedDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("presignedUrl")] PresignedUrlDto? PresignedUrl);

    private sealed record PresignedUrlDto(
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("method")] string? Method,
        [property: JsonPropertyName("fields")] Dictionary<string, string>? Fields);
}
