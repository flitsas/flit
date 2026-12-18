using System.Globalization;
using System.Text.Encodings.Web;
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

/// <summary><c>GET|PUT /flotas/alertas</c>: leer y reemplazar la configuración de la empresa del token.</summary>
internal static partial class AlertasEndpoints
{
    public const int MaximoCorreos = 5;

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FormaCorreo();

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/alertas", LeerAsync).RequirePermiso(Permisos.FlotaVer).WithName("LeerAlertas");
        api.MapPut("/alertas", GuardarAsync).RequirePermiso(Permisos.FlotaGestionar).WithName("GuardarAlertas");
    }

    private static async Task<IResult> LeerAsync(FlotasDb db, UsuarioActual usuario, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var fila = await db.Alertas.AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return Results.Ok(Forma(fila));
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
        return Results.Ok(Forma(fila));
    }

    private static object Forma(AlertaVencimientos? f) =>
        new { habilitada = f?.Habilitada ?? false, correos = f?.Correos ?? [], frentes = f?.Frentes ?? FrentesAlerta.PorDefecto, frentesDisponibles = FrentesAlerta.Todos, ultimoEnvio = f?.UltimoEnvio, avisoDias = Vencimientos.AvisoDias };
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

    /// <summary>Null si no hay nada que avisar.</summary>
    public static string? Html(IReadOnlyList<Fila> vehiculos, DateOnly hoy, string? urlFrontend)
    {
        ArgumentNullException.ThrowIfNull(vehiculos);
        var filas = vehiculos.Where(v => Pendiente(v.Soat, hoy) || Pendiente(v.Rtm, hoy))
            .OrderBy(v => Math.Min(v.Soat?.DayNumber ?? int.MaxValue, v.Rtm?.DayNumber ?? int.MaxValue)).ThenBy(v => v.Placa, StringComparer.Ordinal).ToList();
        if (filas.Count == 0)
            return null;
        static string E(string v) => Codificador.Encode(v);
        var vencidos = filas.Count(v => Estado(v.Soat, hoy) == ClaveVencimiento.Vencido || Estado(v.Rtm, hoy) == ClaveVencimiento.Vencido);
        var html = $"<p>Resumen de documentos de tu flota al {hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}: {vencidos.ToString(CultureInfo.InvariantCulture)} vehículo(s) con algún documento vencido y " +
            $"{(filas.Count - vencidos).ToString(CultureInfo.InvariantCulture)} por vencer en {Vencimientos.AvisoDias.ToString(CultureInfo.InvariantCulture)} días o menos.</p><ul>";
        foreach (var v in filas.Take(MaximoFilas))
            html += $"<li>{E(v.Placa)}: SOAT {E(Texto(v.Soat, hoy))}; revisión técnico-mecánica {E(Texto(v.Rtm, hoy))}</li>";
        html += "</ul>";
        if (filas.Count > MaximoFilas)
            html += $"<p>Y {(filas.Count - MaximoFilas).ToString(CultureInfo.InvariantCulture)} vehículo(s) más.</p>";
        if (!string.IsNullOrWhiteSpace(urlFrontend))
            html += $"<p>Consulta el detalle en Flotas: {E(urlFrontend.Trim().TrimEnd('/') + "/flota")}.</p>";
        return html;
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
