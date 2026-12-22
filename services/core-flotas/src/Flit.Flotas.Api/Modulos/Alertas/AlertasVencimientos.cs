using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Flit.Flotas.Api.Modulos.Activos;
using Flit.Flotas.Api.Modulos.Comun;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Modulos.Alertas;

/// <summary>
/// Alertas de vencimientos de una empresa (F5, ADR-0102): los correos que reciben el resumen diario de SOAT y revisiones técnico-mecánicas vencidos o por
/// vencer. Son correos de contacto de la empresa (no de conductores); apagada por defecto. <see cref="UltimoEnvio"/> es el día (Bogotá) del último resumen
/// reclamado: es el claim que impide mandarlo dos veces el mismo día.
/// </summary>
public sealed class AlertaVencimientos : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public bool Habilitada { get; set; }

    public string[] Correos { get; set; } = [];

    /// <summary>Qué vigila la empresa: <c>soat</c>, <c>rtm</c>, <c>comparendos</c>, <c>impuesto</c>. Por defecto los dos documentos de siempre.</summary>
    public string[] Frentes { get; set; } = [.. FrentesAlerta.PorDefecto];

    public DateOnly? UltimoEnvio { get; set; }

    public DateTimeOffset ActualizadoEn { get; set; }
}

internal sealed class AlertaVencimientosConfiguracion : IEntityTypeConfiguration<AlertaVencimientos>
{
    public void Configure(EntityTypeBuilder<AlertaVencimientos> b)
    {
        b.ToTable("alertas_vencimientos", t => t.HasCheckConstraint("ck_alertas_correos", "cardinality(correos) <= 5 AND (NOT habilitada OR cardinality(correos) > 0)"));
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id").ValueGeneratedNever();
        b.Property(x => x.Habilitada).HasColumnName("habilitada");
        b.Property(x => x.Correos).HasColumnName("correos");
        b.Property(x => x.Frentes).HasColumnName("frentes").HasDefaultValueSql("ARRAY['soat','rtm']::text[]");
        b.Property(x => x.UltimoEnvio).HasColumnName("ultimo_envio");
        b.Property(x => x.ActualizadoEn).HasColumnName("actualizado_en");
    }
}

public sealed record GuardarAlertasRequest(bool? Habilitada, List<string>? Correos, List<string>? Frentes = null);
public sealed record GuardarInformeMensualRequest(bool Habilitada, List<string>? Correos);
internal sealed record ConfigInformeDia7(bool Habilitada, string[] Correos);

/// <summary><c>GET|PUT /flotas/alertas</c> y <c>PUT /flotas/alertas/informe-mensual</c>: alertas diarias y programación del informe mensual día 7.</summary>
internal static partial class AlertasEndpoints
{
    public const int MaximoCorreos = 5;
    public const string AccionConfigDia7 = "alertas.informe_dia7.config";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaCorreo();

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/alertas", LeerAsync).RequirePermiso(Permisos.FlotaVer).WithName("LeerAlertas");
        api.MapPut("/alertas", GuardarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarAlertas");
        api.MapPut("/alertas/informe-mensual", GuardarInformeMensualAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarInformeMensualDia7");
    }

    internal static async Task<(ConfigInformeDia7? Config, string? UltimoMes)> LeerInformeDia7Async(FlotasDb db, CancellationToken ct)
    {
        var cfgEv = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == AccionConfigDia7)
            .OrderByDescending(a => a.Fecha)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        ConfigInformeDia7? cfg = null;
        if (cfgEv is not null)
        {
            try { cfg = JsonSerializer.Deserialize<ConfigInformeDia7>(cfgEv.Detalle, JsonOpts); } catch { /* ignore */ }
        }

        var claimEv = await db.Auditoria.AsNoTracking()
            .Where(a => a.Accion == TrabajadorInformeMensualDia7.AccionClaim)
            .OrderByDescending(a => a.Fecha)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        string? ultimoMes = null;
        if (claimEv is not null)
        {
            try
            {
                using var doc = JsonDocument.Parse(claimEv.Detalle);
                if (doc.RootElement.TryGetProperty("mes", out var m)) ultimoMes = m.GetString();
            }
            catch { /* ignore */ }
        }

        return (cfg, ultimoMes);
    }

    private static async Task<IResult> LeerAsync(FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var fila = await db.Alertas.AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        var (dia7, ultimoMes) = await LeerInformeDia7Async(db, ct).ConfigureAwait(false);
        return Results.Ok(Forma(fila, dia7, ultimoMes));
    }

    private static async Task<IResult> GuardarAsync(GuardarAlertasRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var correos = (cuerpo?.Correos ?? []).Select(c => (c ?? string.Empty).Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (correos.Count > MaximoCorreos)
            throw Validacion.Invalido($"Puedes registrar máximo {MaximoCorreos} correos.", "correos");
        if (correos.Any(c => c.Length > 254 || !FormaCorreo().IsMatch(c)))
            throw Validacion.Invalido("Algún correo no es válido.", "correos");
        var frentes = cuerpo?.Frentes is null ? null : cuerpo.Frentes.Select(f => (f ?? string.Empty).Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (frentes is not null && (frentes.Count == 0 || frentes.Any(f => !FrentesAlerta.Todos.Contains(f, StringComparer.Ordinal))))
            throw Validacion.Invalido("Elige al menos un frente válido: SOAT, revisión, comparendos o impuesto.", "frentes");
        var habilitada = cuerpo?.Habilitada ?? false;
        if (habilitada && correos.Count == 0)
            throw Validacion.Invalido("Para encender las alertas registra al menos un correo.", "correos");

        var ahora = reloj.GetUtcNow();
        var fila = await db.Alertas.SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (fila is null)
            db.Alertas.Add(fila = new AlertaVencimientos { TenantId = empresa });
        fila.Habilitada = habilitada;
        fila.Correos = [.. correos];
        if (frentes is not null)
            fila.Frentes = [.. frentes];
        fila.ActualizadoEn = ahora;
        Auditoria.Registrar(db, empresa, actor, "alertas.guardadas", new { habilitada, correos = correos.Count }, ahora);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var (dia7, ultimoMes) = await LeerInformeDia7Async(db, ct).ConfigureAwait(false);
        return Results.Ok(Forma(fila, dia7, ultimoMes));
    }

    private static async Task<IResult> GuardarInformeMensualAsync(GuardarInformeMensualRequest cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        var empresa = usuario.EmpresaPropia();
        var actor = usuario.UsuarioPropio();
        var correos = (cuerpo?.Correos ?? []).Select(c => (c ?? string.Empty).Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (correos.Count > MaximoCorreos)
            throw Validacion.Invalido($"Puedes registrar máximo {MaximoCorreos} correos.", "correos");
        if (correos.Any(c => c.Length > 254 || !FormaCorreo().IsMatch(c)))
            throw Validacion.Invalido("Algún correo del informe mensual no es válido.", "correos");
        var habilitada = cuerpo?.Habilitada ?? false;
        if (habilitada && correos.Count == 0)
            throw Validacion.Invalido("Para encender el informe mensual del día 7 registra al menos un correo.", "correos");

        var cfg = new ConfigInformeDia7(habilitada, [.. correos]);
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = empresa,
            UsuarioId = actor,
            Accion = AccionConfigDia7,
            Detalle = JsonSerializer.Serialize(cfg, JsonOpts),
            Fecha = reloj.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var (_, ultimoMes) = await LeerInformeDia7Async(db, ct).ConfigureAwait(false);
        return Results.Ok(new { habilitada = cfg.Habilitada, correos = cfg.Correos, ultimoMesEnviado = ultimoMes });
    }

    private static object Forma(AlertaVencimientos? f, ConfigInformeDia7? dia7 = null, string? ultimoMesDia7 = null) =>
        new
        {
            habilitada = f?.Habilitada ?? false,
            correos = f?.Correos ?? [],
            frentes = f?.Frentes ?? FrentesAlerta.PorDefecto,
            frentesDisponibles = FrentesAlerta.Todos,
            ultimoEnvio = f?.UltimoEnvio,
            avisoDias = Vencimientos.AvisoDias,
            informeDia7 = new
            {
                habilitada = dia7?.Habilitada ?? (f?.Habilitada ?? false),
                correos = dia7?.Correos ?? (f?.Correos ?? []),
                ultimoMesEnviado = ultimoMesDia7,
            },
        };
}

/// <summary>
/// Texto del resumen diario. Solo placas y fechas de la propia empresa, para sus propios contactos; los valores se escapan como HTML. Lista hasta
/// <see cref="MaximoFilas"/> placas (las más urgentes) y cuenta el resto.
/// </summary>
internal static class ResumenVencimientos
{
    public const string TipoTrabajo = "notificaciones.email.send";
    public const string Plantilla = "flotas.vencimientos.resumen";
    public const string Canal = "flit_smtp";
    public const int MaximoFilas = 30;
    public const string Asunto = "Flotas: documentos vencidos o por vencer";

    private static readonly HtmlEncoder Codificador = HtmlEncoder.Create(UnicodeRanges.All);

    public sealed record Fila(string Placa, DateOnly? Soat, DateOnly? Rtm);

    /// <summary>Null si no hay nada que avisar. Usa el layout oficial «Correos 2.0» de FLIT.</summary>
    public static string? Html(IReadOnlyList<Fila> vehiculos, DateOnly hoy, string? urlFrontend)
    {
        ArgumentNullException.ThrowIfNull(vehiculos);
        var filas = vehiculos.Where(v => Pendiente(v.Soat, hoy) || Pendiente(v.Rtm, hoy))
            .OrderBy(v => Math.Min(v.Soat?.DayNumber ?? int.MaxValue, v.Rtm?.DayNumber ?? int.MaxValue)).ThenBy(v => v.Placa, StringComparer.Ordinal).ToList();
        if (filas.Count == 0)
            return null;

        static string E(string v) => Codificador.Encode(v);
        var vencidos = filas.Count(v => Estado(v.Soat, hoy) == ClaveVencimiento.Vencido || Estado(v.Rtm, hoy) == ClaveVencimiento.Vencido);
        var porVencer = filas.Count - vencidos;
        var baseFe = string.IsNullOrWhiteSpace(urlFrontend) ? "https://flotas.flitsas.com" : urlFrontend.Trim().TrimEnd('/');

        var sb = new System.Text.StringBuilder(2048);
        sb.Append($"<p style=\"margin:0 0 16px;text-align:center;\">Resumen de documentos de tu flota al <strong>{hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}</strong>: ");
        sb.Append($"<strong style=\"color:{PlantillaCorreoInstitucional.Danger};\">{vencidos.ToString(CultureInfo.InvariantCulture)}</strong> vehículo(s) con algún documento vencido y ");
        sb.Append($"<strong style=\"color:{PlantillaCorreoInstitucional.Warning};\">{porVencer.ToString(CultureInfo.InvariantCulture)}</strong> por vencer en {Vencimientos.AvisoDias.ToString(CultureInfo.InvariantCulture)} días o menos.</p>");

        sb.Append($"<table width=\"100%\" cellspacing=\"0\" cellpadding=\"7\" style=\"border-collapse:collapse;font-size:12px;border:1px solid {PlantillaCorreoInstitucional.CardBorder};border-radius:9px;margin-bottom:16px;\">");
        sb.Append($"<thead><tr style=\"background:{PlantillaCorreoInstitucional.Accent};color:#ffffff;text-align:left;\"><th>Placa</th><th>SOAT</th><th>Técnico-Mecánica</th></tr></thead><tbody>");
        foreach (var v in filas.Take(MaximoFilas))
        {
            sb.Append($"<tr style=\"border-bottom:1px solid {PlantillaCorreoInstitucional.CardRowBorder};\">");
            sb.Append($"<td style=\"font-family:monospace;font-weight:700;color:{PlantillaCorreoInstitucional.Ink};\">{E(v.Placa)}</td>");
            sb.Append($"<td>{E(Texto(v.Soat, hoy))}</td>");
            sb.Append($"<td>{E(Texto(v.Rtm, hoy))}</td>");
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        if (filas.Count > MaximoFilas)
            sb.Append($"<p style=\"margin:0 0 14px;font-size:12px;color:{PlantillaCorreoInstitucional.Muted};text-align:center;\">Y {(filas.Count - MaximoFilas).ToString(CultureInfo.InvariantCulture)} vehículo(s) más en la consola.</p>");

        sb.Append(PlantillaCorreoInstitucional.BotonBulletproof("CONSULTAR DETALLE EN FLIT FLOTAS", $"{baseFe}/monitores"));

        return PlantillaCorreoInstitucional.EnvolverCorreos20(
            null,
            baseFe,
            "FLIT FLOTAS · ALERTA DIARIA",
            "DOCUMENTOS VENCIDOS O POR VENCER",
            sb.ToString(),
            Asunto);
    }

    private static ClaveVencimiento Estado(DateOnly? vence, DateOnly hoy) => Vencimientos.Estado(vence, hoy).Clave;

    private static bool Pendiente(DateOnly? vence, DateOnly hoy) => Estado(vence, hoy) is ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer;

    private static string Texto(DateOnly? vence, DateOnly hoy)
    {
        var e = Vencimientos.Estado(vence, hoy);
        return e.Clave switch
        {
            ClaveVencimiento.Vencido => $"vencido hace {Math.Abs(e.Dias ?? 0).ToString(CultureInfo.InvariantCulture)} día(s)",
            ClaveVencimiento.PorVencer => $"vence en {(e.Dias ?? 0).ToString(CultureInfo.InvariantCulture)} día(s)",
            ClaveVencimiento.Vigente => "vigente",
            _ => "sin dato",
        };
    }
}
