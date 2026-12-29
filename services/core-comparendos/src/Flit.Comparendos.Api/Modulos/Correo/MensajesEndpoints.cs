using System.Text;
using Flit.Comparendos.Api.Infraestructura.Pdf.Documento;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Correo;

/// <summary>
/// Centro de Mensajes (HU #13484, §7.7): todo correo que salió o intentó salir (RN-121), con su estado, intentos,
/// adjuntos y la apertura como dato informativo [Excel C12]. El SuperAdmin ve todas las empresas y las alertas internas.
/// </summary>
public static class MensajesEndpoints
{
    public sealed record MensajeFila(Guid Id, Guid? EmpresaId, Guid? ComparendoId, string? Comparendo, string Tipo, string Canal, string? CanalCorreo, string? Remitente, string Destinatarios,
        string Asunto, string Estado, int Reintentos, DateTimeOffset? AbiertoEn, int Aperturas, bool Desviado, DateTimeOffset CreadoEn, DateTimeOffset? EnviadoEn, string? MotivoFallo);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/mensajes", Listar).RequirePermiso(Permisos.MensajesVer);
        api.MapGet("/mensajes/{id:guid}", Detalle).RequirePermiso(Permisos.MensajesVer);
        // Feature B (Oleada 3) — PDF del mensaje: MISMO permiso y MISMA guarda que el detalle (VisibleAsync).
        api.MapGet("/mensajes/{id:guid}/pdf", Pdf).RequirePermiso(Permisos.MensajesVer).DescargaSegura();
        api.MapPost("/mensajes/{id:guid}/reintentar", Reintentar).RequirePermiso(Permisos.AvisosEnviar);
    }

    private static async Task<IResult> Listar(Guid? empresa, bool? internas, string? tipo, string? estado, string? canal, DateOnly? desde, DateOnly? hasta, string? comparendo,
        string? placa, int? pagina, int? tamano, UsuarioActual usuario, ComparendosDb db, CancellationToken ct)
    {
        var (p, t) = Paginacion.Normalizar(pagina, tamano, 50);
        var q = db.Comunicaciones.AsNoTracking();
        if (usuario.EsSuperAdmin)
        {
            if (internas == true)
                q = q.Where(c => c.TenantId == null);
            else if (empresa is { } e)
                q = q.Where(c => c.TenantId == e);
        }
        else
        {
            var propia = usuario.EmpresaLectura(empresa);
            q = q.Where(c => c.TenantId == propia);
        }

        var tipos = (tipo ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Enum.TryParse<TipoComunicacion>(x, true, out var v) ? (TipoComunicacion?)v : null).OfType<TipoComunicacion>().ToList();
        if (tipos.Count > 0)
            q = q.Where(c => tipos.Contains(c.Tipo));
        var estados = (estado ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Enum.TryParse<EstadoComunicacion>(x, true, out var v) ? (EstadoComunicacion?)v : null).OfType<EstadoComunicacion>().ToList();
        if (estados.Count > 0)
            q = q.Where(c => estados.Contains(c.Estado));
        // Canal (matriz D-36): el único canal de esta entrega es el correo [Excel C11], así que se filtra por la cuenta de
        // salida (FLIT o la de la empresa). También acepta Email/Whatsapp/Sms para cuando lleguen.
        foreach (var x in (canal ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<CanalCorreo>(x, true, out var cc))
                q = q.Where(c => c.CanalCorreo == cc);
            else if (Enum.TryParse<CanalComunicacion>(x, true, out var cm))
                q = q.Where(c => c.Canal == cm);
        }

        if (desde is { } d)
        {
            var inicio = new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), ColombiaTime.Offset).ToUniversalTime();
            q = q.Where(c => c.CreadoEn >= inicio);
        }

        if (hasta is { } h)
        {
            var fin = new DateTimeOffset(h.AddDays(1).ToDateTime(TimeOnly.MinValue), ColombiaTime.Offset).ToUniversalTime();
            q = q.Where(c => c.CreadoEn < fin);
        }

        if (!string.IsNullOrWhiteSpace(comparendo) || !string.IsNullOrWhiteSpace(placa))
        {
            var numero = Domain.Identificadores.NumeroComparendo.Normalizar(comparendo);
            var laPlaca = Domain.Identificadores.Placa.Normalizar(placa);
            var buscados = db.Comparendos.Where(x => (numero == null || x.NumeroNormalizado.Contains(numero)) && (laPlaca == null || x.Placa == laPlaca));
            // El correo de una carta con varios comparendos no es de uno solo: se encuentra por cualquiera de los que lleva.
            var cartas = db.DerechosPeticion.Where(d => d.CartaId != null && buscados.Any(x => x.Id == d.ComparendoId)).Select(d => d.CartaId);
            q = q.Where(c => buscados.Any(x => x.Id == c.ComparendoId) || (c.CartaId != null && cartas.Contains(c.CartaId)));
        }

        var total = await q.CountAsync(ct).ConfigureAwait(false);
        var filas = await q.OrderByDescending(c => c.CreadoEn).Skip((p - 1) * t).Take(t)
            .Select(c => new MensajeFila(c.Id, c.TenantId, c.ComparendoId, db.Comparendos.Where(x => x.Id == c.ComparendoId).Select(x => x.Numero).FirstOrDefault(), c.Tipo.ToString(),
                c.Canal.ToString(), c.CanalCorreo.ToString(), c.RemitenteNombre, c.Destinatarios, c.Asunto, c.Estado.ToString(), c.CantidadReintentos, c.AbiertoEn, c.Aperturas, c.Desviado, c.CreadoEn,
                c.EnviadoEn, c.MotivoFallo))
            .ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new Pagina<MensajeFila>(filas, total, p, t));
    }

    private static async Task<IResult> Detalle(Guid id, UsuarioActual usuario, ComparendosDb db, RegistroArchivos archivos, CancellationToken ct)
    {
        var c = await VisibleAsync(db, usuario, id, ct).ConfigureAwait(false);
        var html = await archivos.LeerAsync(c.CuerpoHtmlArchivoId, ct).ConfigureAwait(false);
        var adjuntos = await (from a in db.ComunicacionAdjuntos.AsNoTracking()
                              join f in db.Archivos.AsNoTracking() on a.ArchivoId equals f.Id
                              where a.ComunicacionId == id
                              select new { a.ArchivoId, a.Nombre, f.ContentType, f.TamanoBytes }).ToListAsync(ct).ConfigureAwait(false);
        // Al reenviarlo a mano la cuenta guardada vuelve a empezar en 1: se muestran en el orden en que pasaron, numerados de corrido.
        var intentos = (await db.ComunicacionIntentos.AsNoTracking().Where(i => i.ComunicacionId == id).OrderBy(i => i.IntentadoEn).ThenBy(i => i.Numero)
            .Select(i => new { i.ResultadoPlataforma, i.Mensaje, i.DuracionMs, i.IntentadoEn }).ToListAsync(ct).ConfigureAwait(false))
            .Select((i, n) => new { Numero = n + 1, i.ResultadoPlataforma, i.Mensaje, i.DuracionMs, i.IntentadoEn }).ToList();
        var plantilla = c.PlantillaVersionId is { } vid
            ? await db.PlantillaVersiones.AsNoTracking().Where(v => v.Id == vid).Select(v => new { v.PlantillaId, v.NumeroVersion }).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        return Results.Ok(new
        {
            c.Id,
            empresaId = c.TenantId,
            c.ComparendoId,
            tipo = c.Tipo.ToString(),
            canal = c.Canal.ToString(),
            canalCorreo = c.CanalCorreo.ToString(),
            c.RemitenteNombre,
            c.Destinatarios,
            c.Asunto,
            html = html is { } h ? ServicioCorreo.SinPixel(Encoding.UTF8.GetString(h.Contenido), c.Id) : null,
            estado = c.Estado.ToString(),
            c.CantidadReintentos,
            c.ProximoIntentoEn,
            c.ResultadoPlataforma,
            c.EntregaIdPlataforma,
            c.MotivoFallo,
            c.Desviado,
            c.AbiertoEn,
            c.Aperturas,
            avisoApertura = "Dato informativo: no constituye prueba de notificación.",
            c.CreadoEn,
            c.EnviadoEn,
            puedeReintentar = c.Estado == EstadoComunicacion.Fallido && !usuario.EsSuperAdmin && usuario.Tiene(Permisos.AvisosEnviar)
                && await SinPermisoAsync(db, usuario, c.TenantId, c.Tipo, c.CartaId, c.CartaInsistenciaId, ct).ConfigureAwait(false) is null,
            plantilla,
            c.PlantillaClave,
            adjuntos,
            intentos,
        });
    }

    /// <summary>
    /// El mensaje si quien pregunta puede verlo: el Super Admin cualquiera (también las alertas internas, sin empresa); el resto
    /// solo los de SU empresa. Un usuario SIN empresa no ve ninguno (JULES, Feature B Oleada 3: con la comparación anterior,
    /// <c>null != null</c> dejaba ver las alertas internas de FLIT; el listado ya lo bloqueaba con SIN_EMPRESA). 404 uniforme.
    /// </summary>
    internal static async Task<Persistence.Modelo.ComunicacionSaliente> VisibleAsync(ComparendosDb db, UsuarioActual usuario, Guid id, CancellationToken ct)
    {
        var c = await db.Comunicaciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        // Guarda EXACTA acordada con S0: es la misma condición del arreglo aparte en develop (PR #1147, en línea en el detalle). Al
        // integrar develop habrá un conflicto trivial en este archivo, que se resuelve quedándose con VisibleAsync.
        if (c is null || (!usuario.EsSuperAdmin && (usuario.EmpresaId is null || c.TenantId != usuario.EmpresaId)))
            throw ReglaException.NoEncontrado("El mensaje");
        return c;
    }

    /// <summary>
    /// Feature B (Oleada 3) — PDF del mensaje: la misma guarda que el detalle, la lectura del Super Admin queda anotada (es una copia
    /// que sale del sistema), los intentos en el orden de la pantalla (por fecha) y el número del comparendo buscado con el filtro de
    /// la empresa del mensaje. Sin el cuerpo ni datos técnicos (<see cref="MensajePdfMapper"/>).
    /// </summary>
    private static Task<IResult> Pdf(Guid id, UsuarioActual usuario, ComparendosDb db, IDocumentoPdfGenerador generador, IMarcaEmpresa marca, ILoggerFactory loggers, CancellationToken ct) =>
        DocumentoPdfRespuestas.EjecutarAsync(async () =>
        {
            var c = await VisibleAsync(db, usuario, id, ct).ConfigureAwait(false);
            if (c.TenantId is { } empresa)
                usuario.AnotarLectura(empresa);
            var intentos = await db.ComunicacionIntentos.AsNoTracking().Where(i => i.ComunicacionId == id).OrderBy(i => i.IntentadoEn).ThenBy(i => i.Numero)
                .Take(DocumentoPdfRespuestas.TopeFilas + 1).ToListAsync(ct).ConfigureAwait(false);
            if (intentos.Count > DocumentoPdfRespuestas.TopeFilas)
                throw new DocumentoPdfDemasiadoGrandeException();
            var adjuntos = await db.ComunicacionAdjuntos.AsNoTracking().CountAsync(a => a.ComunicacionId == id, ct).ConfigureAwait(false);
            var numero = c.ComparendoId is { } cid && c.TenantId is { } tid
                ? await db.Comparendos.AsNoTracking().Where(x => x.Id == cid && x.TenantId == tid).Select(x => x.Numero).FirstOrDefaultAsync(ct).ConfigureAwait(false)
                : null;
            var membrete = c.TenantId is { } dueno ? (await marca.VigenteAsync(dueno, ct).ConfigureAwait(false)).Documento : null;
            return (MensajePdfMapper.Mapear(c, intentos, adjuntos, numero) with { Membrete = membrete }, MensajePdfMapper.NombreArchivo(id));
        }, generador, DocumentoPdfMensajes.MensajeFallo, DocumentoPdfMensajes.MensajeFuera, loggers.CreateLogger("MensajePdf"), ct);

    /// <summary>Vuelve a poner en cola un correo FALLIDO (no un rebote: el destinatario no existe y hay que corregirlo).</summary>
    private static async Task<IResult> Reintentar(Guid id, UsuarioActual usuario, ComparendosDb db, DespachadorCorreos despachador, EstadosInsistencia insistencias, EnvioCartas envios, CancellationToken ct)
    {
        var tenant = usuario.EmpresaOperacion();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            // El candado de la carta va antes de leer el correo: así se ve lo que otra persona acaba de hacer con ella.
            var de = await db.Comunicaciones.AsNoTracking().Where(x => x.Id == id && x.TenantId == tenant).Select(x => new { x.Tipo, x.CartaId, x.CartaInsistenciaId }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (de is not null && await SinPermisoAsync(db, usuario, tenant, de.Tipo, de.CartaId, de.CartaInsistenciaId, ct).ConfigureAwait(false) is { } sinPermiso)
                throw sinPermiso;
            if (de?.CartaInsistenciaId is { } insistencia)
            {
                if (await insistencias.ImpedimentoAsync(tenant, insistencia, id, ct).ConfigureAwait(false) is { } impedimento)
                    throw impedimento;
                // Desde aquí la decidió una persona, que ya leyó lo que hubiera.
                await db.CartaDpInsistencias.Where(i => i.Id == insistencia && i.TenantId == tenant && i.EnvioAutomatico).ExecuteUpdateAsync(u => u.SetProperty(i => i.EnvioAutomatico, false), ct).ConfigureAwait(false);
            }
            else if (de?.CartaId is { } carta)
            {
                await ExigirDelUltimoEnvioAsync(db, envios, tenant, carta, id, ct).ConfigureAwait(false);
            }

            var c = await db.Comunicaciones.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("El mensaje");
            if (c.Estado != EstadoComunicacion.Fallido)
                throw ReglaException.Conflicto("NO_REINTENTABLE", c.Estado == EstadoComunicacion.Rebotado ? "El correo rebotó: corrige el destinatario y vuelve a enviarlo desde el comparendo." : "Solo se reintenta un correo fallido.");
            (c.Estado, c.CantidadReintentos, c.ProximoIntentoEn, c.MotivoFallo) = (EstadoComunicacion.Pendiente, 0, null, null);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        var estado = await despachador.DespacharAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(new { estado = estado.ToString() });
    }

    /// <summary>Reenviar una carta o una insistencia es enviarla: pide los mismos permisos que desde su ficha. Nulo = los tiene, o es otro correo.</summary>
    private static async Task<ReglaException?> SinPermisoAsync(ComparendosDb db, UsuarioActual usuario, Guid? tenant, TipoComunicacion tipo, Guid? cartaId, Guid? insistenciaId, CancellationToken ct)
    {
        if (!RemitenteDp.EsDelDp(tipo))
            return null;
        if (!usuario.Tiene(Permisos.DpEnviar))
            return ReglaException.Prohibido("SIN_PERMISO_DP", "Para volver a enviar un derecho de petición necesitas el permiso de enviarlos.");
        if (usuario.Tiene(Permisos.DpEnviarMasivo))
            return null;
        var comparendos = insistenciaId is not null
            ? await db.CartaDpInsistencias.Where(i => i.Id == insistenciaId && i.TenantId == tenant).Select(i => i.Total).FirstOrDefaultAsync(ct).ConfigureAwait(false)
            : await db.CartasDp.Where(c => c.Id == cartaId && c.TenantId == tenant).Select(c => c.Total).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return comparendos > 1 ? ReglaException.Prohibido("SIN_PERMISO_MASIVO", "Para volver a enviar varios comparendos necesitas el permiso de envío masivo.") : null;
    }

    /// <summary>
    /// DP 2.0: una carta se reintenta con correos nuevos y el mismo radicado. Los de un intento anterior ya no salen: el organismo la
    /// recibiría dos veces, quizá con la dirección o el PDF de antes. Si ningún buzón la recibió, además tiene que seguir siendo cierta. Deja la
    /// carta bloqueada hasta que termine la transacción.
    /// </summary>
    private static async Task ExigirDelUltimoEnvioAsync(ComparendosDb db, EnvioCartas envios, Guid tenant, Guid cartaId, Guid correo, CancellationToken ct)
    {
        if (await db.CartasDp.FromSqlInterpolated($"SELECT * FROM comparendos.carta_dp WHERE id = {cartaId} AND tenant_id = {tenant} FOR UPDATE").AsNoTracking().ToListAsync(ct).ConfigureAwait(false) is not [var carta])
            return;
        if (carta.Estado == EstadoCartaDp.Descartada)
            throw ReglaException.Conflicto("CARTA_DESCARTADA", "La carta de este correo se descartó: ya no se puede enviar al organismo.");
        // Todos sus comparendos guardan los correos del último intento.
        var ultimo = await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == tenant && d.CartaId == cartaId).Select(d => new { d.ComunicacionIds, d.ComunicacionId }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var esDelUltimo = ultimo is null or { ComunicacionIds.Count: 0, ComunicacionId: null } || ultimo.ComunicacionIds.Contains(correo) || ultimo.ComunicacionId == correo;
        if (!esDelUltimo || carta.Estado == EstadoCartaDp.EnPreparacion || carta.Canal != CanalRadicacionDp.Correo)
            throw ReglaException.Conflicto("CORREO_REEMPLAZADO", $"La carta {carta.Radicado} se volvió a enviar después de este correo. Mira en qué va desde su ficha.");
        // Las anteriores a DP 2.0 no guardaron lo que afirman.
        if (carta is { Estado: EstadoCartaDp.EnvioFallido, DatosDocumento: not null })
            await envios.ExigirQueApliquenAsync(carta, ct).ConfigureAwait(false);
    }
}
