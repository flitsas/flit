using System.Globalization;
using Flit.Flotas.Api.Modulos.Comun;
using Flit.Flotas.Api.Modulos.Flota;
using Flit.Flotas.Api.Persistence;
using Flit.Flotas.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Flotas.Api.Modulos.Alertas;

/// <summary>Los frentes que una empresa puede vigilar. SOAT y revisión salen de la base de Flotas; comparendos e impuesto, de los pilares (si están encendidos).</summary>
public static class FrentesAlerta
{
    public const string Soat = "soat";
    public const string Rtm = "rtm";
    public const string Comparendos = "comparendos";
    public const string Impuesto = "impuesto";

    public static readonly string[] Todos = [Soat, Rtm, Comparendos, Impuesto];
    public static readonly string[] PorDefecto = [Soat, Rtm];
}

/// <summary>Un aviso de la bandeja web de la empresa. <see cref="Huella"/> evita repetir el mismo aviso (frente, placa y estado) cada día.</summary>
public sealed class Aviso : IEntidadDeEmpresa
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TenantId { get; set; }

    public string Frente { get; set; } = string.Empty;

    public string Placa { get; set; } = string.Empty;

    /// <summary><c>alta</c> (vencido, coactivo) o <c>media</c> (por vencer, pendiente).</summary>
    public string Severidad { get; set; } = "media";

    public string Titulo { get; set; } = string.Empty;

    public string Huella { get; set; } = string.Empty;

    public DateTimeOffset CreadoEn { get; set; }

    public DateTimeOffset? LeidoEn { get; set; }
}

internal sealed class AvisoConfiguracion : IEntityTypeConfiguration<Aviso>
{
    public void Configure(EntityTypeBuilder<Aviso> b)
    {
        b.ToTable("avisos");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Frente).HasColumnName("frente").HasMaxLength(20);
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(12);
        b.Property(x => x.Severidad).HasColumnName("severidad").HasMaxLength(10);
        b.Property(x => x.Titulo).HasColumnName("titulo").HasMaxLength(200);
        b.Property(x => x.Huella).HasColumnName("huella").HasMaxLength(120);
        b.Property(x => x.CreadoEn).HasColumnName("creado_en");
        b.Property(x => x.LeidoEn).HasColumnName("leido_en");
        b.HasIndex(x => new { x.TenantId, x.Huella }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.LeidoEn, x.CreadoEn });
    }
}

/// <summary>Avisos que se calculan de lo que Flotas ya sabe. Sin llamadas a otros productos aquí: los pilares llegan ya resueltos.</summary>
internal static class GeneradorDeAvisos
{
    public const int MaximoPorCiclo = 500;

    public sealed record Nuevo(string Frente, string Placa, string Severidad, string Titulo, string Huella);

    public static IReadOnlyList<Nuevo> Documentos(IEnumerable<(string Placa, DateOnly? Soat, DateOnly? Rtm)> vehiculos, DateOnly hoy, ICollection<string> frentes)
    {
        var lista = new List<Nuevo>();
        foreach (var (placa, soat, rtm) in vehiculos)
        {
            if (frentes.Contains(FrentesAlerta.Soat) && Documento(FrentesAlerta.Soat, "SOAT", placa, soat, hoy) is { } a)
                lista.Add(a);
            if (frentes.Contains(FrentesAlerta.Rtm) && Documento(FrentesAlerta.Rtm, "La revisión técnico-mecánica", placa, rtm, hoy) is { } b)
                lista.Add(b);
        }

        return lista;
    }

    private static Nuevo? Documento(string frente, string nombre, string placa, DateOnly? vence, DateOnly hoy)
    {
        var e = Vencimientos.Estado(vence, hoy);
        if (e.Clave is not (ClaveVencimiento.Vencido or ClaveVencimiento.PorVencer) || vence is not { } fecha)
            return null;
        var f = fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var titulo = e.Clave == ClaveVencimiento.Vencido ? $"{nombre} de {placa} venció el {f}" : $"{nombre} de {placa} vence el {f}";
        return new Nuevo(frente, placa, e.Clave == ClaveVencimiento.Vencido ? "alta" : "media", titulo, $"{frente}|{placa}|{e.Codigo}|{f}");
    }

    public static IReadOnlyList<Nuevo> DePilares(IEnumerable<KeyValuePair<string, Flit.Flotas.Api.Modulos.Pilares.PilaresDePlaca>> datos, ICollection<string> frentes, DateOnly hoy)
    {
        var dia = hoy.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var lista = new List<Nuevo>();
        foreach (var (placa, p) in datos)
        {
            if (frentes.Contains(FrentesAlerta.Comparendos) && p.Comparendos is { Estado: Flit.Flotas.Api.Modulos.Pilares.EstadoPilar.Ok, Pendientes: > 0 } c)
                lista.Add(new Nuevo(FrentesAlerta.Comparendos, placa, c.Coactivo > 0 ? "alta" : "media",
                    $"{placa} tiene {c.Pendientes} comparendo(s) pendiente(s){(c.Coactivo > 0 ? $", {c.Coactivo} en cobro coactivo" : string.Empty)}", $"comparendos|{placa}|{c.Pendientes}|{c.Coactivo}"));
            if (frentes.Contains(FrentesAlerta.Impuesto) && p.Impuesto is { Estado: Flit.Flotas.Api.Modulos.Pilares.EstadoPilar.Ok } i && (i.ConDeuda || i.Situacion == "COACTIVO"))
                lista.Add(new Nuevo(FrentesAlerta.Impuesto, placa, i.Situacion == "COACTIVO" ? "alta" : "media",
                    i.Situacion == "COACTIVO" ? $"{placa} tiene impuesto vehicular en cobro coactivo" : $"{placa} tiene impuesto vehicular con deuda", $"impuesto|{placa}|{i.Situacion}|{dia}"));
        }

        return lista;
    }
}

/// <summary><c>GET /flotas/avisos</c> y <c>POST /flotas/avisos/leer</c>: la bandeja de la empresa del token.</summary>
internal static class AvisosEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/avisos", ListarAsync).RequirePermiso(Permisos.FlotaVer).WithName("ListarAvisos");
        api.MapPost("/avisos/leer", LeerAsync).RequirePermiso(Permisos.FlotaVer).WithName("MarcarAvisosLeidos");
    }

    public sealed record LeerRequest(List<Guid>? Ids);

    private static async Task<IResult> ListarAsync(FlotasDb db, UsuarioActual usuario, string? frente, bool? soloNoLeidos, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var consulta = db.Avisos.AsNoTracking();
        var noLeidos = await consulta.CountAsync(a => a.LeidoEn == null, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(frente))
            consulta = consulta.Where(a => a.Frente == frente);
        if (soloNoLeidos == true)
            consulta = consulta.Where(a => a.LeidoEn == null);
        var filas = await consulta.OrderByDescending(a => a.CreadoEn).ThenBy(a => a.Placa).Take(100)
            .Select(a => new { a.Id, a.Frente, a.Placa, a.Severidad, a.Titulo, a.CreadoEn, leido = a.LeidoEn != null }).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { noLeidos, filas });
    }

    private static async Task<IResult> LeerAsync(LeerRequest? cuerpo, FlotasDb db, UsuarioActual usuario, TimeProvider reloj, CancellationToken ct)
    {
        _ = usuario.EmpresaPropia();
        var ahora = reloj.GetUtcNow();
        var ids = cuerpo?.Ids;
        var pendientes = db.Avisos.Where(a => a.LeidoEn == null);
        if (ids is { Count: > 0 })
            pendientes = pendientes.Where(a => ids.Contains(a.Id));
        var marcados = await pendientes.ExecuteUpdateAsync(s => s.SetProperty(a => a.LeidoEn, ahora), ct).ConfigureAwait(false);
        return Results.Ok(new { marcados });
    }
}
