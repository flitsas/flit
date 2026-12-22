using System.Text.Json;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Flotas.Api.Modulos.Configuracion;

public sealed record NitEmpresaItem(string NitBase, string? DigitoVerificacion, string? RazonSocial, bool Activo, bool EsPrincipal);

public sealed record ConfiguracionNitsRequest(string Modalidad, string? PlanCodigo, int? TopeNits, IReadOnlyList<NitEmpresaItem> Nits);

/// <summary>
/// Configuración de NITs propios y modalidad de flota (mismo_nit | multi_nit) gestionada directamente en core-flotas
/// (Oleada 2 — sin tocar core-identity). Persiste trazablemente en flotas.auditoria (jsonb) para mantener cero deriva EF.
/// </summary>
internal static class ConfiguracionNitsEndpoints
{
    private const string AccionConfig = "flota.config.nits";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static void Map(RouteGroupBuilder api)
    {
        var cfg = api.MapGroup("/configuracion");
        cfg.MapGet("/nits", ObtenerAsync).RequirePermiso(Permisos.FlotaVer).WithName("ObtenerConfigNitsFlotas");
        cfg.MapPut("/nits", GuardarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarConfigNitsFlotas");
    }

    /// <summary>Devuelve los números base de NIT activos configurados para la compañía actual (para validar Activo propio en RUNT).</summary>
    internal static async Task<HashSet<string>> ObtenerNitsActivosAsync(FlotasDb db, CancellationToken ct)
    {
        var ultimo = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == AccionConfig)
            .OrderByDescending(a => a.Fecha)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (ultimo is null) return [];
        var guardado = JsonSerializer.Deserialize<ConfiguracionNitsRequest>(ultimo.Detalle, JsonOpts);
        return (guardado?.Nits ?? [])
            .Where(n => n.Activo && !string.IsNullOrWhiteSpace(n.NitBase))
            .Select(n => n.NitBase.Trim())
            .ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<IResult> ObtenerAsync(FlotasDb db, CancellationToken ct)
    {
        var ultimo = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == AccionConfig)
            .OrderByDescending(a => a.Fecha)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        if (ultimo is null)
        {
            return Results.Ok(new
            {
                modalidad = "mismo_nit",
                planCodigo = "ESTANDAR",
                topeNits = 5,
                nits = Array.Empty<NitEmpresaItem>(),
                actualizadoEn = (DateTimeOffset?)null,
            });
        }

        var guardado = JsonSerializer.Deserialize<ConfiguracionNitsRequest>(ultimo.Detalle, JsonOpts);
        return Results.Ok(new
        {
            modalidad = guardado?.Modalidad ?? "mismo_nit",
            planCodigo = guardado?.PlanCodigo ?? "ESTANDAR",
            topeNits = guardado?.TopeNits ?? 5,
            nits = guardado?.Nits ?? [],
            actualizadoEn = ultimo.Fecha,
        });
    }

    private static async Task<IResult> GuardarAsync(
        ConfiguracionNitsRequest req,
        FlotasDb db,
        UsuarioActual usuario,
        TimeProvider reloj,
        CancellationToken ct)
    {
        var modalidad = req.Modalidad is "multi_nit" ? "multi_nit" : "mismo_nit";
        var tope = Math.Clamp(req.TopeNits ?? (modalidad == "multi_nit" ? 10 : 1), 1, 50);
        var limpios = (req.Nits ?? [])
            .Select(n => new NitEmpresaItem(
                new string((n.NitBase ?? string.Empty).Where(char.IsAsciiDigit).ToArray()),
                string.IsNullOrWhiteSpace(n.DigitoVerificacion) ? null : n.DigitoVerificacion.Trim()[..Math.Min(1, n.DigitoVerificacion.Trim().Length)],
                string.IsNullOrWhiteSpace(n.RazonSocial) ? null : n.RazonSocial.Trim()[..Math.Min(120, n.RazonSocial.Trim().Length)],
                n.Activo,
                n.EsPrincipal))
            .Where(n => n.NitBase.Length is >= 6 and <= 15)
            .DistinctBy(n => n.NitBase, StringComparer.Ordinal)
            .ToList();

        if (modalidad == "mismo_nit" && limpios.Count > 1)
            throw new ReglaException("MODALIDAD_UN_NIT", "La modalidad de un solo NIT admite máximo 1 NIT activo; cambia a Multi-NIT para agregar más.", StatusCodes.Status400BadRequest);
        if (limpios.Count > tope)
            throw new ReglaException("TOPE_NITS_SUPERADO", $"El plan actual permite máximo {tope} NITs.", StatusCodes.Status400BadRequest);

        var ahora = reloj.GetUtcNow();
        var normalizado = new ConfiguracionNitsRequest(modalidad, string.IsNullOrWhiteSpace(req.PlanCodigo) ? "ESTANDAR" : req.PlanCodigo.Trim().ToUpperInvariant(), tope, limpios);
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = usuario.EmpresaPropia(),
            UsuarioId = usuario.Id,
            Accion = AccionConfig,
            Detalle = JsonSerializer.Serialize(normalizado, JsonOpts),
            Fecha = ahora,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            modalidad = normalizado.Modalidad,
            planCodigo = normalizado.PlanCodigo,
            topeNits = normalizado.TopeNits,
            nits = normalizado.Nits,
            actualizadoEn = ahora,
        });
    }
}
