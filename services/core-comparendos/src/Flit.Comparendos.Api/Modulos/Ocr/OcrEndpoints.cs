using Flit.Comparendos.Api.Infraestructura.Pdf.Documento;
using Flit.Comparendos.Api.Modulos.Avisos;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Ocr;

/// <summary>Pantallas de OCR (§7.6): paquetes, documentos, revisión y estadísticas. Solo con <c>has_ocr_access</c>.</summary>
public static class OcrEndpoints
{
    public sealed record PedidoCorreccion(Dictionary<string, string?> Campos, string? Motivo);

    public sealed record PedidoDescarte(string? Motivo);

    public sealed record PedidoAsociar(bool Reemplazar, Guid? EvidenciaActualId);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/ocr");
        g.MapGet("/paquetes", Paquetes).RequirePermiso(Permisos.OcrVer);
        g.MapPost("/paquetes", Crear).RequirePermiso(Permisos.OcrGestionar).DisableAntiforgery();
        g.MapGet("/paquetes/{id:guid}", Paquete).RequirePermiso(Permisos.OcrVer);
        g.MapPost("/paquetes/{id:guid}/iniciar", Iniciar).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/paquetes/{id:guid}/registrar-completos", RegistrarCompletos).RequirePermiso(Permisos.OcrGestionar);
        g.MapGet("/paquetes/{id:guid}/asociacion-lote", AsociacionLote).RequirePermiso(Permisos.OcrVer);
        g.MapPost("/paquetes/{id:guid}/asociar-lote", AsociarLote).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/paquetes/{id:guid}/descartar-fallidos", DescartarFallidos).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/paquetes/{id:guid}/reprocesar-incompletos", ReprocesarIncompletos).RequirePermiso(Permisos.OcrGestionar);
        g.MapGet("/documentos/{id:guid}", Documento).RequirePermiso(Permisos.OcrVer);
        // Feature B (Oleada 3) — PDF del documento: MISMO permiso, MISMO alcance y MISMA capacidad OCR (DocumentoAsync, operar:false).
        g.MapGet("/documentos/{id:guid}/pdf", DocumentoPdfAsync).RequirePermiso(Permisos.OcrVer).DescargaSegura();
        g.MapPut("/documentos/{id:guid}/campos", Corregir).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/documentos/{id:guid}/registrar", Registrar).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/documentos/{id:guid}/asociar", Asociar).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/documentos/{id:guid}/descartar", Descartar).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/documentos/{id:guid}/reintentar", Reintentar).RequirePermiso(Permisos.OcrGestionar);
        g.MapPost("/documentos/{id:guid}/reprocesar", Reprocesar).RequirePermiso(Permisos.OcrGestionar);
        g.MapGet("/estadisticas", Estadisticas).RequirePermiso(Permisos.OcrVer);
    }

    private static async Task<Guid?> LecturaAsync(UsuarioActual usuario, Guid? empresa, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = usuario.EmpresaLectura(empresa, obligatoria: false);
        if (tenant is { } t && !usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(t, Capacidad.Ocr, ct).ConfigureAwait(false);
        return tenant;
    }

    private static async Task<PaqueteOcr> PaqueteAsync(ComparendosDb db, Guid id, UsuarioActual usuario, bool operar, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = operar ? usuario.EmpresaOperacion() : (Guid?)null;
        var p = await db.PaquetesOcr.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (p is null || (operar ? p.TenantId != tenant : !usuario.EsSuperAdmin && p.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("El paquete");
        if (!usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(p.TenantId, Capacidad.Ocr, ct).ConfigureAwait(false);
        return p;
    }

    private static async Task<DocumentoOcr> DocumentoAsync(ComparendosDb db, Guid id, UsuarioActual usuario, bool operar, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = operar ? usuario.EmpresaOperacion() : (Guid?)null;
        var d = await db.DocumentosOcr.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (d is null || (operar ? d.TenantId != tenant : !usuario.EsSuperAdmin && d.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("El documento");
        if (!usuario.EsSuperAdmin)
            await capacidades.ExigirAsync(d.TenantId, Capacidad.Ocr, ct).ConfigureAwait(false);
        return d;
    }

    private static async Task<IResult> Paquetes(Guid? empresa, string? estado, DateOnly? desde, DateOnly? hasta, Guid? creador, UsuarioActual usuario, ComparendosDb db, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = await LecturaAsync(usuario, empresa, capacidades, ct).ConfigureAwait(false);
        var q = db.PaquetesOcr.AsNoTracking().Where(p => tenant == null || p.TenantId == tenant);
        var globales = await q.GroupBy(_ => 1).Select(g => new
        {
            paquetes = g.Count(), documentos = g.Sum(p => p.CantidadDocumentos), pendientes = g.Sum(p => p.CantidadPendientes), completos = g.Sum(p => p.CantidadCompletos),
            incompletos = g.Sum(p => p.CantidadIncompletos), fallidos = g.Sum(p => p.CantidadFallidos), duplicados = g.Sum(p => p.CantidadDuplicados + p.CantidadPorAsociar),
            registrados = g.Sum(p => p.CantidadRegistrados), descartados = g.Sum(p => p.CantidadDescartados), asociados = g.Sum(p => p.CantidadAsociados),
        }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (Enum.TryParse<EstadoPaqueteOcr>(estado, true, out var e))
            q = q.Where(p => p.Estado == e);
        if (desde is { } d)
            q = q.Where(p => p.CreadoEn >= Inicio(d));
        if (hasta is { } h)
            q = q.Where(p => p.CreadoEn < Inicio(h.AddDays(1)));
        if (creador is { } c)
            q = q.Where(p => p.CreadoPor == c);
        var items = await q.OrderByDescending(p => p.CreadoEn).Take(200).ToListAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { contadores = globales, items = items.Select(Resumen) });
    }

    private static DateTimeOffset Inicio(DateOnly d) => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), Domain.Tiempo.ColombiaTime.Offset).ToUniversalTime();

    private static object Resumen(PaqueteOcr p) => new
    {
        p.Id, p.TenantId, p.Nombre, estado = p.Estado.ToString(), p.CantidadDocumentos, p.CantidadPendientes, p.CantidadCompletos, p.CantidadIncompletos, p.CantidadFallidos,
        p.CantidadDuplicados, p.CantidadRegistrados, p.CantidadDescartados, p.CantidadAsociados, p.CantidadPorAsociar, procesados = p.CantidadDocumentos - p.CantidadPendientes, p.CreadoPor, p.CreadoPorNombre, p.CreadoEn,
        p.ProcesamientoIniciadoEn, p.CerradoEn, p.PromptVersionId,
    };

    private static async Task<IResult> Crear(HttpRequest request, UsuarioActual usuario, ServicioOcr servicio, CancellationToken ct)
    {
        var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        var paquete = await servicio.CrearPaqueteAsync(usuario.EmpresaOperacion(), form["nombre"].ToString(), form.Files.ToList(), usuario.Id, ct, usuario.Nombre).ConfigureAwait(false);
        if (string.Equals(form["iniciar"].ToString(), "true", StringComparison.OrdinalIgnoreCase))
            await servicio.IniciarAsync(paquete, ct).ConfigureAwait(false);
        return Results.Created($"{Program.Prefijo}/ocr/paquetes/{paquete.Id}", Resumen(paquete));
    }

    private static async Task<IResult> Paquete(Guid id, string? estado, UsuarioActual usuario, ComparendosDb db, Capacidades capacidades, ServicioOcr servicio, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: false, capacidades, ct).ConfigureAwait(false);
        // GDC-EVID §9: la misma preselección del lote marca la cola de revisión (reemplazos y números distintos).
        var revisiones = (await servicio.ClasificarLoteAsync(p, ct).ConfigureAwait(false)).Where(x => x.Revision is not null).ToDictionary(x => x.DocumentoId, x => x.Revision);
        var q = db.DocumentosOcr.AsNoTracking().Where(d => d.PaqueteId == id);
        if (Enum.TryParse<EstadoDocumentoOcr>(estado, true, out var e))
            q = q.Where(d => d.Estado == e);
        // GDC punto 14: el número con aviso que el operador ya corrigió o confirmó deja de bloquear el registro.
        var numerosRevisados = (await db.DocumentoOcrCampos.AsNoTracking()
            .Where(c => c.NombreCampo == CamposOcr.Numero && c.ValorCorregido != null && db.DocumentosOcr.Any(d => d.Id == c.DocumentoOcrId && d.PaqueteId == id))
            .Select(c => c.DocumentoOcrId).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var filas = await q.OrderBy(d => d.Id).Select(d => new
        {
            d.Id, d.NombreArchivo, d.TipoArchivo, d.ArchivoId, estado = d.Estado.ToString(), d.Intentos, d.NumeroComparendoExtraido, d.CamposFaltantes,
            // El mensaje técnico del fallo es para el SuperAdmin; la gestora ve la etiqueta del tipo de fallo.
            tipoFallo = d.TipoFallo.HasValue ? d.TipoFallo.Value.ToString() : null, mensajeError = usuario.EsSuperAdmin ? d.MensajeError : null, d.FuenteDuplicado, d.ComparendoId, d.ProcesadoEn,
            d.MotivoDescarte, d.Reprocesos, avisoNumero = NumeroComparendo.AvisoDeLectura(d.NumeroComparendoExtraido),
            reprocesable = d.Reprocesos < ServicioOcr.MaximoReprocesos
                && (d.Estado == EstadoDocumentoOcr.Incompleto || (d.Estado == EstadoDocumentoOcr.Fallido && d.TipoFallo == TipoFalloOcr.Ilegible)),
        }).ToListAsync(ct).ConfigureAwait(false);
        var documentos = filas.Select(d => new
        {
            d.Id, d.NombreArchivo, d.TipoArchivo, d.ArchivoId, d.estado, d.Intentos, d.NumeroComparendoExtraido, d.CamposFaltantes, d.tipoFallo, d.mensajeError,
            d.FuenteDuplicado, d.ComparendoId, d.ProcesadoEn, d.MotivoDescarte, d.Reprocesos, d.avisoNumero, d.reprocesable,
            numeroPorConfirmar = d.avisoNumero is not null && !numerosRevisados.Contains(d.Id),
            revision = revisiones.GetValueOrDefault(d.Id),
        }).ToList();
        // Los completos que «Registrar los completos» sí registraría: sin número por confirmar (el filtro de estado no los cuenta todos).
        var completosPorConfirmar = await db.DocumentosOcr.AsNoTracking().Where(d => d.PaqueteId == id && d.Estado == EstadoDocumentoOcr.Completo)
            .Select(d => new { d.Id, d.NumeroComparendoExtraido }).ToListAsync(ct).ConfigureAwait(false);
        var porConfirmar = completosPorConfirmar.Count(d => NumeroComparendo.AvisoDeLectura(d.NumeroComparendoExtraido) is not null && !numerosRevisados.Contains(d.Id));
        return Results.Ok(new { paquete = Resumen(p), documentos, completosPorConfirmar = porConfirmar });
    }

    private static async Task<IResult> Iniciar(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        await servicio.IniciarAsync(p, ct).ConfigureAwait(false);
        return Results.Accepted($"{Program.Prefijo}/ocr/paquetes/{id}", Resumen(p));
    }

    private static async Task<IResult> RegistrarCompletos(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        var ids = await db.DocumentosOcr.Where(d => d.PaqueteId == p.Id && d.Estado == EstadoDocumentoOcr.Completo).OrderBy(d => d.Id).Select(d => d.Id).ToListAsync(ct).ConfigureAwait(false);
        var registrados = new List<Registro>();
        var omitidos = new List<object>();
        var actor = Actor.De(usuario);
        foreach (var docId in ids)
        {
            db.ChangeTracker.Clear();
            var doc = await db.DocumentosOcr.FirstAsync(d => d.Id == docId, ct).ConfigureAwait(false);
            try
            {
                registrados.Add(await servicio.RegistrarAsync(doc, actor, ct).ConfigureAwait(false));
            }
            catch (ReglaException ex)
            {
                omitidos.Add(new { documentoId = docId, doc.NombreArchivo, ex.Codigo, motivo = ex.Message });
            }
        }

        return Results.Ok(new { registrados, omitidos, placasPorMonitorear = registrados.Where(r => r.Placa is not null && !r.PlacaYaMonitoreada).Select(r => r.Placa).Distinct() });
    }

    /// <summary>
    /// GDC-EVID §9: vista previa de «Asociar los N»: cuántos entran, cuántos correos saldrían (a cuántos conductores) y, de
    /// los que no saldrían, el motivo; y cuántos quedan para revisar uno por uno. Misma regla que el envío.
    /// </summary>
    private static async Task<IResult> AsociacionLote(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, ServicioEvidencia evidencia, AsociacionEnSegundoPlano lotes,
        Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: false, capacidades, ct).ConfigureAwait(false);
        var lote = await servicio.ClasificarLoteAsync(p, ct).ConfigureAwait(false);
        var asociables = lote.Where(x => x.Revision is null).ToList();
        var previstas = await evidencia.PrevistasAsync(p.TenantId, asociables.Select(x => (x.ComparendoId, x.ArchivoId)).ToList(), ct).ConfigureAwait(false);
        var saldran = previstas.Where(x => x.Decision.SeEnviara).ToList();
        var enCurso = await lotes.EnCursoAsync(p, ct).ConfigureAwait(false);
        return Results.Ok(new
        {
            asociables = asociables.Count,
            correos = new
            {
                saldran = saldran.Count,
                conductores = saldran.Select(x => x.Conductor).Where(x => x is not null).Distinct(StringComparer.Ordinal).Count(),
                omitidos = previstas.Where(x => !x.Decision.SeEnviara).GroupBy(x => x.Decision.Motivo ?? string.Empty)
                    .Select(g => new { motivo = g.Key, cantidad = g.Count() }).OrderByDescending(x => x.cantidad).ThenBy(x => x.motivo, StringComparer.Ordinal).ToList(),
            },
            porRevisar = new
            {
                reemplazos = lote.Count(x => x.Revision == DocumentoEnLote.Reemplazo),
                numeroDistinto = lote.Count(x => x.Revision == DocumentoEnLote.NumeroDistinto),
            },
            enCurso = enCurso is null ? null : new
            {
                loteId = enCurso.LoteId, porAsociar = enCurso.PorAsociar, total = enCurso.Total, asociados = enCurso.Asociados,
                noAsociados = enCurso.NoAsociados.Select(n => new { documentoId = n.DocumentoId, nombreArchivo = n.NombreArchivo, motivo = n.Motivo }),
                correosEnCamino = enCurso.CorreosEnCamino, sinCorreo = enCurso.SinCorreo.Select(x => new { motivo = x.Motivo, cantidad = x.Cantidad }),
                solicitadoPor = enCurso.SolicitadoPor, solicitadoEn = enCurso.SolicitadoEn, terminadoEn = enCurso.TerminadoEn, ultimoAvanceEn = enCurso.UltimoAvanceEn,
            },
        });
    }

    /// <summary>
    /// GDC-EVID §10: «Asociar los N» encola en el servidor (marca PorAsociar los elegibles en una operación atómica) y un
    /// trabajador de fondo asocia y deja los correos en cola. Un doble clic encola 0 (loteId null); el avance sale en enCurso.
    /// </summary>
    private static async Task<IResult> AsociarLote(Guid id, UsuarioActual usuario, ComparendosDb db, AsociacionEnSegundoPlano lote, Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        var (encolados, loteId) = await lote.EncolarAsync(p, Actor.De(usuario), ct).ConfigureAwait(false);
        return Results.Ok(new { encolados, loteId });
    }

    private static async Task<IResult> DescartarFallidos(Guid id, PedidoDescarte pedido, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        var docs = await db.DocumentosOcr.Where(d => d.PaqueteId == p.Id && d.Estado == EstadoDocumentoOcr.Fallido).ToListAsync(ct).ConfigureAwait(false);
        foreach (var d in docs)
            await servicio.DescartarAsync(d, string.IsNullOrWhiteSpace(pedido.Motivo) ? "Descarte masivo de fallidos" : pedido.Motivo, usuario.Id, ct).ConfigureAwait(false);
        return Results.Ok(new { descartados = docs.Count });
    }

    /// <summary>HU #13828: encola de nuevo los INCOMPLETOS del paquete que no agotaron sus reprocesos.</summary>
    private static async Task<IResult> ReprocesarIncompletos(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var p = await PaqueteAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        var docs = await db.DocumentosOcr.Where(d => d.PaqueteId == p.Id && d.Estado == EstadoDocumentoOcr.Incompleto).OrderBy(d => d.Id).ToListAsync(ct).ConfigureAwait(false);
        var encolados = 0;
        foreach (var d in docs.Where(d => ServicioOcr.MotivoNoReprocesable(d) is null))
        {
            await servicio.ReprocesarAsync(d, usuario.Id, ct, usuario.Nombre).ConfigureAwait(false);
            encolados++;
        }

        return Results.Ok(new { encolados, omitidos = docs.Count - encolados });
    }

    /// <summary>
    /// Feature B (Oleada 3) — PDF del documento OCR: el mismo <see cref="DocumentoAsync"/> de la pantalla (404 si no es de tu empresa,
    /// 403 si la empresa no tiene OCR: el mismo cuerpo), la lectura del Super Admin anotada, y las mismas listas y orden de la pantalla
    /// (campos, ediciones por fecha, lecturas por fecha y número) con tope. El mapper NUNCA modifica la entidad (va con tracking).
    /// </summary>
    private static Task<IResult> DocumentoPdfAsync(Guid id, UsuarioActual usuario, ComparendosDb db, Capacidades capacidades,
        IDocumentoPdfGenerador generador, IMarcaEmpresa marca, ILoggerFactory loggers, CancellationToken ct) =>
        DocumentoPdfRespuestas.EjecutarAsync(async () =>
        {
            var d = await DocumentoAsync(db, id, usuario, operar: false, capacidades, ct).ConfigureAwait(false);
            usuario.AnotarLectura(d.TenantId);
            const int Tope = DocumentoPdfRespuestas.TopeFilas;
            var campos = await db.DocumentoOcrCampos.AsNoTracking().Where(c => c.DocumentoOcrId == id).ToListAsync(ct).ConfigureAwait(false);
            var ediciones = await db.DocumentoOcrEdiciones.AsNoTracking().Where(e => e.DocumentoOcrId == id).OrderBy(e => e.EditadoEn).ThenBy(e => e.Id)
                .Take(Tope + 1).ToListAsync(ct).ConfigureAwait(false);
            var intentos = await db.DocumentoOcrIntentos.AsNoTracking().Where(i => i.DocumentoOcrId == id).OrderBy(i => i.IntentadoEn).ThenBy(i => i.Numero)
                .Take(Tope + 1).ToListAsync(ct).ConfigureAwait(false);
            if (ediciones.Count > Tope || intentos.Count > Tope)
                throw new DocumentoPdfDemasiadoGrandeException();
            var paquete = await db.PaquetesOcr.AsNoTracking().Where(p => p.Id == d.PaqueteId && p.TenantId == d.TenantId).Select(p => p.Nombre)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            var numero = d.ComparendoId is { } cid
                ? await db.Comparendos.AsNoTracking().Where(x => x.Id == cid && x.TenantId == d.TenantId).Select(x => x.Numero).FirstOrDefaultAsync(ct).ConfigureAwait(false)
                : null;
            var membrete = (await marca.VigenteAsync(d.TenantId, ct).ConfigureAwait(false)).Documento;
            return (DocumentoOcrPdfMapper.Mapear(d, paquete, numero, campos, ediciones, intentos, ServicioOcr.MaximoReprocesos) with { Membrete = membrete }, DocumentoOcrPdfMapper.NombreArchivo(id));
        }, generador, DocumentoPdfMensajes.OcrFallo, DocumentoPdfMensajes.OcrFuera, loggers.CreateLogger("DocumentoOcrPdf"), ct);

    private static async Task<IResult> Documento(Guid id, UsuarioActual usuario, ComparendosDb db, Capacidades capacidades, ServicioEvidencia evidencia, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: false, capacidades, ct).ConfigureAwait(false);
        var campos = await db.DocumentoOcrCampos.AsNoTracking().Where(c => c.DocumentoOcrId == id).ToListAsync(ct).ConfigureAwait(false);
        var orden = CamposOcr.Todos.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);
        var ediciones = await db.DocumentoOcrEdiciones.AsNoTracking().Where(e => e.DocumentoOcrId == id).OrderBy(e => e.EditadoEn)
            .Select(e => new { e.Campo, e.ValorAnterior, e.ValorNuevo, e.UsuarioId, e.UsuarioNombre, e.EditadoEn, e.Motivo }).ToListAsync(ct).ConfigureAwait(false);
        var intentos = await db.DocumentoOcrIntentos.AsNoTracking().Where(i => i.DocumentoOcrId == id).OrderBy(i => i.IntentadoEn).ThenBy(i => i.Numero)
            .Select(i => new
            {
                i.Numero, i.Resultado, tipoError = i.TipoError.HasValue ? i.TipoError.Value.ToString() : null,
                mensajeError = usuario.EsSuperAdmin || i.Resultado == "REPROCESO" ? i.MensajeError : null, i.IntentadoEn, i.ProximoReintentoEn,
            })
            .ToListAsync(ct).ConfigureAwait(false);

        // HU #13828: con qué versión del prompt se leyó (la del documento; los leídos antes de la HU, la del paquete). Solo
        // para el SuperAdmin, como el proveedor y el modelo: la gestora no ve cómo funciona la lectura por dentro.
        var promptId = d.PromptVersionId ?? await db.PaquetesOcr.AsNoTracking().Where(p => p.Id == d.PaqueteId).Select(p => (Guid?)p.PromptVersionId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var versionPrompt = d.ProcesadoEn is null || !usuario.EsSuperAdmin ? null
            : await db.PromptsOcr.AsNoTracking().Where(p => p.Id == promptId).Select(p => (int?)p.NumeroVersion).FirstOrDefaultAsync(ct).ConfigureAwait(false);

        object? duplicado = null;
        if (d.DuplicadoDeComparendoId is { } cid)
        {
            var existente = await db.Comparendos.AsNoTracking().Where(c => c.Id == cid && c.TenantId == d.TenantId).Select(c => new
            {
                tipo = "comparendo", c.Id, c.Numero, fuente = d.FuenteDuplicado, registradoEn = c.CreadoEn, estadoGestion = c.EstadoGestion.ToString(), c.Activo, c.Pagado, c.ArchivoEvidenciaId,
            }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            // GDC-ASOC: el documento que el comparendo ya tiene (para compararlo) y si este se puede asociar.
            var actual = existente?.ArchivoEvidenciaId is { } eid
                ? await db.Archivos.AsNoTracking().Where(a => a.Id == eid && a.TenantId == d.TenantId)
                    .Select(a => new { archivoId = a.Id, nombre = a.NombreOriginal, contentType = a.ContentType, tamanoBytes = a.TamanoBytes, cargadaEn = a.CreadoEn }).FirstOrDefaultAsync(ct).ConfigureAwait(false)
                : null;
            var noAsociable = ServicioOcr.MotivoNoAsociable(d);
            // GDC-EVID: lo que pasará con el correo al conductor, con el documento que se va a asociar (el de este escaneado).
            var correoAlAsociar = existente is null ? null : await evidencia.PrevistaAsync(existente.Id, d.TenantId, d.ArchivoId, ct).ConfigureAwait(false);
            duplicado = existente is null ? null : new
            {
                existente.tipo, existente.Id, existente.Numero, existente.fuente, existente.registradoEn, existente.estadoGestion, existente.Activo, existente.Pagado,
                evidenciaActual = actual, asociable = noAsociable is null, motivoNoAsociable = noAsociable,
                correoAlAsociar = new { seEnviara = correoAlAsociar!.SeEnviara, motivoNo = correoAlAsociar.Motivo },
            };
        }
        else if (d.DuplicadoDeDocumentoId is { } did)
        {
            var motivoDocumento = ServicioOcr.MotivoNoAsociable(d);
            duplicado = await (from o in db.DocumentosOcr.AsNoTracking()
                               join p in db.PaquetesOcr.AsNoTracking() on o.PaqueteId equals p.Id
                               where o.Id == did
                               select new { tipo = "documento", o.Id, numero = o.NumeroComparendoExtraido, fuente = d.FuenteDuplicado, paqueteId = p.Id, paquete = p.Nombre, registradoEn = p.CreadoEn, estado = o.Estado.ToString(), o.ComparendoId, asociable = false, motivoNoAsociable = motivoDocumento })
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        }

        return Results.Ok(new
        {
            d.Id, d.PaqueteId, d.NombreArchivo, d.TipoArchivo, d.ArchivoId, d.ArchivoOriginalId, estado = d.Estado.ToString(), d.Intentos,
            // El proveedor y el modelo son información interna de FLIT: la gestora nunca los ve.
            proveedorModelo = usuario.EsSuperAdmin ? d.ProveedorModelo : null, d.NumeroComparendoExtraido,
            d.CamposFaltantes, tipoFallo = d.TipoFallo?.ToString(), mensajeError = usuario.EsSuperAdmin ? d.MensajeError : null, reintentable = d.Estado == EstadoDocumentoOcr.Fallido && ResultadoOcr.EsTecnico(d.TipoFallo),
            avisoNumero = NumeroComparendo.AvisoDeLectura(d.NumeroComparendoExtraido),
            numeroPorConfirmar = ServicioOcr.NumeroPorConfirmar(campos),
            numeroAGuardar = NumeroComparendo.ParaGuardar(campos.FirstOrDefault(c => c.NombreCampo == CamposOcr.Numero)?.ValorFinal),
            d.Reprocesos, maximoReprocesos = ServicioOcr.MaximoReprocesos, motivoNoReprocesable = ServicioOcr.MotivoNoReprocesable(d), versionPrompt,
            d.ComparendoId, d.ProcesadoEn, d.RevisadoPor, d.RevisadoEn, d.MotivoDescarte, d.FuenteDuplicado, duplicado,
            campos = campos.OrderBy(c => orden.GetValueOrDefault(c.NombreCampo, 99)).Select(c => new
            {
                c.NombreCampo, obligatorio = CamposOcr.Obligatorios.Contains(c.NombreCampo), c.ValorExtraido, c.Confianza, c.EsNull, c.ValorCorregido, c.ValorFinal,
            }),
            ediciones, historialIntentos = intentos,
        });
    }

    private static async Task<IResult> Corregir(Guid id, PedidoCorreccion pedido, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        await servicio.CorregirAsync(d, pedido.Campos ?? [], pedido.Motivo, usuario.Id, ct, usuario.Nombre).ConfigureAwait(false);
        return Results.Ok(new { d.Id, estado = d.Estado.ToString(), d.CamposFaltantes, d.FuenteDuplicado });
    }

    private static async Task<IResult> Registrar(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        return Results.Ok(await servicio.RegistrarAsync(d, Actor.De(usuario), ct).ConfigureAwait(false));
    }

    private static async Task<IResult> Asociar(Guid id, PedidoAsociar pedido, UsuarioActual usuario, ComparendosDb db, AsociacionDocumentos asociacion, Capacidades capacidades,
        CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        // GDC-EVID: asociar y, ya confirmado, el correo con el documento, con plazo propio (cerrar la pestaña no los separa).
        // Un fallo del correo NUNCA deshace la asociación; un documento ya asociado no reenvía.
        var (r, correo) = await asociacion.UnoAsync(d, pedido.Reemplazar, pedido.EvidenciaActualId, Actor.De(usuario), despachar: true, ct).ConfigureAwait(false);
        return Results.Ok(new { r.ComparendoId, r.Numero, estado = EstadoDocumentoOcr.Asociado.ToString(), reemplazo = r.Reemplazo, correo = new { estado = correo.Estado, motivo = correo.Motivo } });
    }

    private static async Task<IResult> Descartar(Guid id, PedidoDescarte pedido, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        await servicio.DescartarAsync(d, pedido.Motivo, usuario.Id, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> Reintentar(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        await servicio.ReintentarAsync(d, ct).ConfigureAwait(false);
        return Results.Accepted();
    }

    private static async Task<IResult> Reprocesar(Guid id, UsuarioActual usuario, ComparendosDb db, ServicioOcr servicio, Capacidades capacidades, CancellationToken ct)
    {
        var d = await DocumentoAsync(db, id, usuario, operar: true, capacidades, ct).ConfigureAwait(false);
        await servicio.ReprocesarAsync(d, usuario.Id, ct, usuario.Nombre).ConfigureAwait(false);
        return Results.Accepted();
    }

    /// <summary>Estadísticas de éxito por mes (§7.6): documentos procesados por estado de salida.</summary>
    private static async Task<IResult> Estadisticas(Guid? empresa, DateOnly? desde, DateOnly? hasta, UsuarioActual usuario, ComparendosDb db, Capacidades capacidades, CancellationToken ct)
    {
        var tenant = await LecturaAsync(usuario, empresa, capacidades, ct).ConfigureAwait(false);
        var q = db.DocumentosOcr.AsNoTracking().Where(d => (tenant == null || d.TenantId == tenant) && d.ProcesadoEn != null);
        if (desde is { } de)
            q = q.Where(d => d.ProcesadoEn >= Inicio(de));
        if (hasta is { } h)
            q = q.Where(d => d.ProcesadoEn < Inicio(h.AddDays(1)));
        var filas = await q.Select(d => new { d.ProcesadoEn, d.Estado, d.ComparendoId, d.Id }).ToListAsync(ct).ConfigureAwait(false);
        var complementados = await db.Comparendos.AsNoTracking().Where(c => (tenant == null || c.TenantId == tenant) && c.TipoIngreso == TipoIngreso.OcrComplemento)
            .Select(c => c.Id).ToListAsync(ct).ConfigureAwait(false);
        var comp = complementados.ToHashSet();
        var periodos = filas.GroupBy(f => Domain.Tiempo.ColombiaTime.From(f.ProcesadoEn!.Value).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture))
            .OrderBy(g => g.Key)
            .Select(g => new
            {
                periodo = g.Key,
                procesados = g.Count(),
                // Lo que salió completo del LLM incluye lo que luego se registró como tipo 2; lo complementado (tipo 3) salió incompleto.
                completos = g.Count(f => f.Estado == EstadoDocumentoOcr.Completo || (f.Estado == EstadoDocumentoOcr.Registrado && !comp.Contains(f.ComparendoId ?? Guid.Empty))),
                incompletos = g.Count(f => f.Estado == EstadoDocumentoOcr.Incompleto || (f.Estado == EstadoDocumentoOcr.Registrado && comp.Contains(f.ComparendoId ?? Guid.Empty))),
                fallidos = g.Count(f => f.Estado == EstadoDocumentoOcr.Fallido),
                // Un PorAsociar sigue siendo un duplicado hasta que el trabajador lo asocie (§10).
                duplicados = g.Count(f => f.Estado == EstadoDocumentoOcr.Duplicado || f.Estado == EstadoDocumentoOcr.PorAsociar),
                descartados = g.Count(f => f.Estado == EstadoDocumentoOcr.Descartado),
                asociados = g.Count(f => f.Estado == EstadoDocumentoOcr.Asociado),
            });
        return Results.Ok(periodos);
    }
}
