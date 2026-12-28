using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Catalogos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>DP 2.0: por dónde recibe peticiones cada organismo. Es un dato de todas las empresas: solo lo ve y lo cambia el SuperAdmin.</summary>
public static class CanalesDpEndpoints
{
    /// <summary>Lo que guarda una persona. La semilla no lo vuelve a tocar.</summary>
    public const string OrigenManual = "MANUAL";

    private const int MaximoCorreos = 20;

    public static void Map(RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/canales-dp").RequireAuthorization(AutorizacionExtensions.PoliticaSuperAdmin);
        admin.MapGet("", Listar);
        admin.MapPut("/{organismo:guid}", Guardar);
    }

    private static async Task<IResult> Listar(string? buscar, bool? sinComprobar, int? pagina, int? tamano, ComparendosDb db, CancellationToken ct)
    {
        var (p, t) = Paginacion.Normalizar(pagina, tamano);
        var q = from o in db.OrganismosTransito.AsNoTracking()
                join d in db.OrganismosCanalDp.AsNoTracking() on o.Id equals d.OrganismoTransitoId into ds
                from d in ds.DefaultIfEmpty()
                select new { O = o, D = d };
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = $"%{buscar.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.O.Nombre, texto) || EF.Functions.ILike(x.O.Codigo, texto) || (x.O.Municipio != null && EF.Functions.ILike(x.O.Municipio, texto)));
        }

        if (sinComprobar == true)
            q = q.Where(x => x.D == null || !x.D.Comprobado);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderBy(x => x.O.Nombre).ThenBy(x => x.O.Id).Skip((p - 1) * t).Take(t).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Pagina<CanalOrganismoDto>([.. filas.Select(x => Dto(x.O, x.D))], total, p, t));
    }

    /// <summary>Reemplaza los datos del organismo. No cambia las cartas que ya salieron: cada una guardó a dónde fue.</summary>
    private static async Task<IResult> Guardar(Guid organismo, DatosCanalOrganismo d, ComparendosDb db, Auditoria auditoria, UsuarioActual usuario, Reloj reloj, CancellationToken ct)
    {
        var ot = await db.OrganismosTransito.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organismo, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El organismo de tránsito");
        var fila = await db.OrganismosCanalDp.FirstOrDefaultAsync(x => x.OrganismoTransitoId == organismo, ct).ConfigureAwait(false);
        var nuevo = Leer(organismo, d);
        if (nuevo.Canal == CanalRadicacionDp.Portal && nuevo.EnlacePortal is null)
            throw new ReglaException("PORTAL_SIN_ENLACE", "Escribe el enlace del portal donde se radica.");
        if (nuevo.Canal == CanalRadicacionDp.Correo && CanalesDp.Resolver(ot, nuevo) is { Destino.Count: 0 } or { SoloJudicial: true })
            throw new ReglaException("CANAL_SIN_CORREO", "Escribe un correo donde el organismo reciba peticiones. El de notificaciones judiciales no sirve para eso.");

        var cambios = Auditoria.Diferencias(
            ("canal", fila?.Canal.ToString(), nuevo.Canal.ToString()), ("correos", Texto(fila), Texto(nuevo)), ("enlace_portal", fila?.EnlacePortal, nuevo.EnlacePortal),
            ("instrucciones", fila?.Instrucciones, nuevo.Instrucciones), ("sitio_oficial", fila?.SitioOficial, nuevo.SitioOficial), ("nombre_oficial", fila?.NombreOficial, nuevo.NombreOficial),
            ("direccion", fila?.Direccion, nuevo.Direccion), ("comprobado", fila?.Comprobado ?? false, nuevo.Comprobado));
        if (cambios.Length == 0)
            return Results.Ok(Dto(ot, fila));

        // La fecha dice cuándo se comprobó a dónde se escribe: corregir otra cosa no la mueve.
        var comprobadoEn = !nuevo.Comprobado ? null
            : fila is { Comprobado: true, ComprobadoEn: { } antes } && VanAlMismoSitio(fila, nuevo) ? antes : (DateOnly?)reloj.Hoy;
        if (fila is null)
            db.OrganismosCanalDp.Add(fila = new OrganismoCanalDp { OrganismoTransitoId = organismo, CreadoEn = reloj.Ahora, CreadoPor = usuario.Id });
        (fila.Canal, fila.Correos, fila.EnlacePortal, fila.Instrucciones) = (nuevo.Canal, nuevo.Correos, nuevo.EnlacePortal, nuevo.Instrucciones);
        (fila.SitioOficial, fila.NombreOficial, fila.Direccion) = (nuevo.SitioOficial, nuevo.NombreOficial, nuevo.Direccion);
        (fila.Comprobado, fila.ComprobadoEn, fila.Origen) = (nuevo.Comprobado, comprobadoEn, OrigenManual);
        (fila.ActualizadoEn, fila.ActualizadoPor) = (reloj.Ahora, usuario.Id);
        auditoria.Registrar(null, "organismo_canal_dp", organismo, "ACTUALIZAR", cambios);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            throw ReglaException.Conflicto("CANAL_CAMBIO", "Otra persona acaba de guardar este organismo. Actualiza la página para ver lo último.");
        }

        return Results.Ok(Dto(ot, fila));
    }

    private static OrganismoCanalDp Leer(Guid organismo, DatosCanalOrganismo d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (!Enum.GetNames<CanalRadicacionDp>().Contains(d.Canal))
            throw new ReglaException("CANAL_INVALIDO", "Indica por dónde recibe las peticiones: correo, portal, ventanilla o correo certificado.");
        var correos = new List<CorreoOrganismoDto>();
        foreach (var x in d.Correos ?? [])
        {
            if (CatalogosEndpoints.NormalizarCorreos([x.Correo]) is not [var correo])
                continue;
            if (!Enum.GetNames<UsoCorreoOrganismo>().Contains(x.Uso))
                throw new ReglaException("USO_INVALIDO", $"Indica para qué usa el organismo el correo «{correo}».");
            if (correos.Any(c => c.Correo == correo))
                throw new ReglaException("CORREO_REPETIDO", $"El correo «{correo}» está dos veces.");
            correos.Add(new CorreoOrganismoDto(correo, x.Uso));
        }

        if (correos.Count > MaximoCorreos)
            throw new ReglaException("DEMASIADOS_CORREOS", $"Son máximo {MaximoCorreos} correos por organismo.");
        return new OrganismoCanalDp
        {
            OrganismoTransitoId = organismo, Canal = Enum.Parse<CanalRadicacionDp>(d.Canal), Correos = CanalesDp.AJson(correos),
            EnlacePortal = Enlace(d.EnlacePortal, "El enlace del portal"), Instrucciones = Limitado(d.Instrucciones, 1000, "Las instrucciones"),
            SitioOficial = Enlace(d.SitioOficial, "El sitio oficial"), NombreOficial = Limitado(d.NombreOficial, 200, "El nombre oficial"),
            Direccion = Limitado(d.Direccion, 250, "La dirección"), Comprobado = d.Comprobado,
        };
    }

    private static string? Limitado(string? texto, int maximo, string campo)
    {
        texto = texto?.Trim();
        if (texto?.Length > maximo)
            throw new ReglaException("TEXTO_MUY_LARGO", $"{campo}: máximo {maximo} caracteres.");
        return string.IsNullOrEmpty(texto) ? null : texto;
    }

    /// <remarks>La pantalla lo pone como enlace para todas las empresas: solo direcciones web completas.</remarks>
    private static string? Enlace(string? texto, string campo)
    {
        texto = Limitado(texto, 500, campo);
        if (texto is not null && (!Uri.TryCreate(texto, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
            throw new ReglaException("ENLACE_INVALIDO", $"{campo} debe ser una dirección completa, que empiece por https://.");
        return texto;
    }

    /// <summary>El enlace cuenta solo si se radica por portal; en los demás canales es un dato de consulta.</summary>
    private static bool VanAlMismoSitio(OrganismoCanalDp a, OrganismoCanalDp b) =>
        a.Canal == b.Canal && Texto(a) == Texto(b) && (b.Canal != CanalRadicacionDp.Portal || a.EnlacePortal == b.EnlacePortal);

    private static string? Texto(OrganismoCanalDp? c) => c is null ? null : string.Join(", ", CanalesDp.Correos(c.Correos).Select(x => $"{x.Correo} ({x.Uso})"));

    private static CanalOrganismoDto Dto(OrganismoTransito o, OrganismoCanalDp? d) => new(
        o.Id, o.Codigo, o.Nombre, o.Municipio, o.Departamento, (d?.Canal ?? CanalRadicacionDp.Correo).ToString(),
        d is null ? [.. o.CorreosRadicacion.Select(c => new CorreoOrganismoDto(c, CanalesDp.EsJudicial(c) ? nameof(UsoCorreoOrganismo.NotificacionesJudiciales) : nameof(UsoCorreoOrganismo.Peticiones)))] : CanalesDp.Correos(d.Correos),
        d?.EnlacePortal, d?.Instrucciones, d?.SitioOficial, d?.NombreOficial, d?.Direccion, d?.Comprobado ?? false, d?.ComprobadoEn, d is not null);
}
