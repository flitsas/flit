using System.Text.Json;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <summary>
/// Genera el expediente consolidado maestro desde la tabla maestra de adjuntos de la instancia
/// (Feature #10701 / HU #10706). A diferencia de <see cref="GenerarConsolidadoHandler"/>:
/// <list type="bullet">
///   <item>Sin gate FUR obligatorio.</item>
///   <item>Sin gate de completitud documental.</item>
///   <item>Excluye consolidados previos (tipo <c>consolidado</c> y <c>consolidado_maestro</c>).</item>
///   <item>Orden por <see cref="ConsolidadoOrderingResolver"/> (modalidad) con fallback genérico.</item>
///   <item>Tipo del adjunto resultante: <c>consolidado_maestro</c>.</item>
/// </list>
/// Idempotente: re-generar reemplaza el adjunto previo de tipo <c>consolidado_maestro</c>.
/// <para>Bug #15315 — un maestro cargado a mano por el admin (<c>Source="user"</c>) no se regenera, ni con <c>force</c>:
/// solo lo descarta una acción explícita del admin (<see cref="RegenerarSinCascadaRespetandoRadicacionAsync"/>).</para>
/// </summary>
public sealed class GenerarConsolidadoMaestroHandler(
    IProcedureInstanceRepository repo,
    IExpedienteConsolidadoMerger merger,
    IAttachmentStorage storage,
    IOtConfiguredDocumentOrderProvider? otOrderProvider = null,
    Domain.Integration.ICompaniaRadicadoraDirectory? companiaRadicadoraDirectory = null,
    IImprontaManualStamper? improntaManualStamper = null,
    Domain.Integration.ISignatureVaultPolicy? signatureVaultPolicy = null,
    IVehicleSignatureImprintRepository? vehicleSignatureImprintRepository = null,
    Microsoft.Extensions.Logging.ILogger<GenerarConsolidadoMaestroHandler>? logger = null,
    IMaestroRadicadoLookup? maestroRadicado = null,
    IExpedienteHotDocumentsRegenerator? hotDocsRegenerator = null,
    Identity.IIdentitySignatureExtractor? identitySignatureExtractor = null)
{
    // HU #12787 (AC2) — sin Quipux cableado nada está radicado: comportamiento previo.
    private readonly IMaestroRadicadoLookup _maestroRadicado = maestroRadicado ?? NullMaestroRadicadoLookup.Instance;

    // Bug #11612 — nombre de la compañía radicadora para la portada, resuelto desde el tenant dueño
    // del trámite. Default inerte (NUNCA resuelve) en tests/composiciones que no lo cablean ⇒ la
    // portada queda como estaba.
    private readonly Domain.Integration.ICompaniaRadicadoraDirectory _companiaRadicadoraDirectory =
        companiaRadicadoraDirectory ?? Domain.Integration.NullCompaniaRadicadoraDirectory.Instance;

    private readonly Domain.Integration.ISignatureVaultPolicy _signatureVaultPolicy =
        signatureVaultPolicy ?? Domain.Integration.NullSignatureVaultPolicy.Instance;

    private static readonly HashSet<string> ConsolidadoTipos = new(StringComparer.OrdinalIgnoreCase)
    {
        "consolidado",
        "consolidado_maestro",
    };

    /// <summary>
    /// HU #12787 (AC2) — variante para las rutas que ATIENDEN a un usuario (POST OT
    /// <c>consolidado-maestro</c>): si el trámite ya se radicó ante Quipux, devuelve el maestro radicado
    /// tal cual (<c>modo=radicado_fijo</c>) y no regenera nunca, ni con <paramref name="force"/>. Si el
    /// adjunto radicado ya no existe (datos rotos), solo lectura: el maestro existente o
    /// <c>consolidado_no_generado</c>.
    /// <para>El canal de radicación (<c>QuipuxConsolidadoMaestroAdapter</c>) usa <see cref="HandleAsync"/> a
    /// propósito: tras un rechazo de Quipux la nueva radicación necesita un maestro nuevo (el anterior se
    /// conserva igualmente: <see cref="ConsolidadoReemplazoSeguro.RetirarFilas"/> lo protege).</para>
    /// </summary>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleRespetandoRadicacionAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia = null,
        bool force = false,
        CancellationToken ct = default) =>
        HandleRespetandoRadicacionAsync(id, tenantId, matrizPrecedencia, force, soloSiNoExiste: false, ct);

    /// <param name="soloSiNoExiste">
    /// HU #13371 — se propaga a <see cref="HandleAsync(Guid, Guid, IReadOnlyList{string}?, bool, bool, CancellationToken)"/>
    /// después de la precedencia del maestro radicado, que no cambia. Solo lo pasa el lote.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleRespetandoRadicacionAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia,
        bool force,
        bool soloSiNoExiste,
        CancellationToken ct = default) =>
        HandleRespetandoRadicacionAsync(
            id, tenantId, matrizPrecedencia, force, soloSiNoExiste, sinCascadaFur: false, bypassSourceUserProtection: false, ct);

    /// <summary>
    /// HU #14547 (R3) — rearma el maestro tras regenerar SOLO el mandato: respeta el radicado ante Quipux y la matriz
    /// del OT, fuerza la reconstrucción y NO regenera el FUR aunque esté desactualizado.
    /// <para>Bug #15315 — es la vía de las acciones explícitas del admin («Regenerar mandato» y «Limpiar consolidado»): la
    /// única que descarta un maestro cargado a mano (<c>Source="user"</c>).</para>
    /// </summary>
    /// <param name="id">Trámite.</param>
    /// <param name="tenantId">Compañía dueña del trámite.</param>
    /// <param name="matrizPrecedencia">Orden de la matriz documental del OT; vacío = orden por modalidad.</param>
    /// <param name="ct">Cancelación.</param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> RegenerarSinCascadaRespetandoRadicacionAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia,
        CancellationToken ct = default) =>
        HandleRespetandoRadicacionAsync(
            id, tenantId, matrizPrecedencia, true, false, sinCascadaFur: true, bypassSourceUserProtection: true, ct);

    /// <summary>
    /// Núcleo de las sobrecargas de arriba: maestro radicado ante Quipux ⇒ se sirve fijo; si no, se genera.
    /// </summary>
    /// <param name="id">Trámite.</param>
    /// <param name="tenantId">Compañía dueña del trámite.</param>
    /// <param name="matrizPrecedencia">Orden de la matriz documental del OT (ver <see cref="HandleAsync(Guid, Guid, IReadOnlyList{string}?, bool, CancellationToken)"/>).</param>
    /// <param name="force">Reconstruir aunque el maestro esté vigente.</param>
    /// <param name="soloSiNoExiste">HU #13371 — exclusivo del lote de descarga masiva.</param>
    /// <param name="sinCascadaFur">
    /// HU #14547 (R3) — la regeneración del mandato del SuperAdmin rearma el maestro SIN regenerar el FUR aunque esté
    /// desactualizado (Bug #13055): solo cambió el mandato. Con <c>false</c>, el comportamiento de siempre.
    /// </param>
    /// <param name="bypassSourceUserProtection">
    /// Bug #15315 — <c>true</c> solo desde una acción explícita del admin: descarta el maestro cargado a mano. Espejo del
    /// parámetro del mismo nombre de <see cref="GenerarConsolidadoHandler"/> (HU #12158 AC2).
    /// </param>
    /// <param name="ct">Cancelación.</param>
    public async Task<(GenerarConsolidadoResult? Result, string? Error)> HandleRespetandoRadicacionAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia,
        bool force,
        bool soloSiNoExiste,
        bool sinCascadaFur,
        bool bypassSourceUserProtection,
        CancellationToken ct = default)
    {
        var radicadoId = await _maestroRadicado.AttachmentRadicadoAsync(tenantId, id, ct).ConfigureAwait(false);
        if (radicadoId is not null)
        {
            var instance = await repo.GetByIdWithAttachmentsAsync(id, tenantId, ct).ConfigureAwait(false);
            if (instance is null)
                return (null, "not_found");

            var fijo = MaestroRadicadoFijo.Resolver(instance, radicadoId);
            return fijo.Error is null ? (fijo.Result, null) : (null, fijo.Error);
        }

        return await HandleCoreAsync(
                id, tenantId, matrizPrecedencia, force, soloSiNoExiste, sinCascadaFur, bypassSourceUserProtection, ct)
            .ConfigureAwait(false);
    }

    /// <param name="matrizPrecedencia">
    /// Orden resuelto de la matriz documental del tenant/OT (<c>ResolvedDocumentMatrixResolver</c> /
    /// <c>ot_document_precedence</c>, HU #10706 AC1). Lo resuelve y compone <c>AdminOtEndpoints</c>
    /// (la capa Application no referencia Admin). Si es null/vacío, se cae al orden por modalidad
    /// (<see cref="ConsolidadoOrderingResolver"/>) como respaldo.
    /// </param>
    /// <param name="force">
    /// El organismo pide explícitamente reconstruir el PDF, saltándose el atajo de caché. Es el
    /// equivalente para el OT del <c>force</c> que <c>ExpedienteVisor</c> ya usaba en el wizard: si
    /// una vía de invalidación falla o el operador simplemente duda de lo que está viendo, tiene una
    /// salida en la interfaz en vez de depender de que el servidor haya adivinado bien.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia = null,
        bool force = false,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, matrizPrecedencia, force, soloSiNoExiste: false, ct);

    /// <param name="soloSiNoExiste">
    /// HU #13371 (Épica #13216) — guarda del lote de descarga masiva: si ya hay un adjunto
    /// <c>consolidado_maestro</c>, se devuelve ese tal cual (el más reciente) con <c>Regenerado=false</c>,
    /// antes del atajo de caché y de la regeneración del FUR. Con <c>false</c> (la otra sobrecarga) el
    /// comportamiento es el de siempre.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia,
        bool force,
        bool soloSiNoExiste,
        CancellationToken ct = default) =>
        HandleCoreAsync(
            id, tenantId, matrizPrecedencia, force, soloSiNoExiste, sinCascadaFur: false, bypassSourceUserProtection: false, ct);

    private async Task<(GenerarConsolidadoResult? Result, string? Error)> HandleCoreAsync(
        Guid id,
        Guid tenantId,
        IReadOnlyList<string>? matrizPrecedencia,
        bool force,
        bool soloSiNoExiste,
        bool sinCascadaFur,
        bool bypassSourceUserProtection,
        CancellationToken ct)
    {
        // Graph con FieldValues (HU #10857): necesarios para los datos de la portada (placa, secretaría).
        var instance = await repo.GetByIdWithChecklistGraphAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        // Botón único (Feature #10701): si la marca de la BD dice que el consolidado maestro está
        // vigente y el adjunto sigue existiendo, se REUTILIZA sin regenerar (el PDF ya refleja el
        // estado actual del expediente). La marca la baja a false cualquier cambio importante
        // (transición de estado o adjuntar la LT), forzando la regeneración en la próxima petición.
        // El más reciente: un maestro radicado ante Quipux se conserva al regenerar (HU #12787), así que
        // puede haber más de una fila de este tipo.
        var vigente = ConsolidadoEntregaModos.Existente(instance, "consolidado_maestro");

        // HU #13371 — el lote nunca regenera: con un maestro ya guardado se entrega ese, sin mirar la
        // bandera ni el FUR. Mismo read que decidiría generar (cubre la carrera con otra generación).
        if (soloSiNoExiste && vigente is not null)
        {
            var existenteDto = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaDocumento(vigente, instance);
            return (new GenerarConsolidadoResult(existenteDto, Regenerado: false), null);
        }

        // Bug #15315 — el PDF que el admin cargó a mano es el que ve el OT: ni un cambio del expediente ni
        // `force` lo reemplazan (misma regla que GenerarConsolidadoHandler). Va ANTES de leer `force` y la bandera.
        if (!bypassSourceUserProtection
            && vigente is not null
            && string.Equals(vigente.Source, "user", StringComparison.OrdinalIgnoreCase))
        {
            var protegidoDto = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaDocumento(vigente, instance);
            return (new GenerarConsolidadoResult(protegidoDto, Regenerado: false), null);
        }

        // Bug #11612 — el atajo de caché queda EXACTAMENTE como estaba: la compañía radicadora ya no
        // deja marcador persistido (ver CompaniaRadicadoraResolver) y condicionar el atajo a "falta la
        // compañía" regeneraría el maestro en CADA acceso, no una sola vez. Limitación asumida (AC4 del
        // Bug #11612): un trámite antiguo con el maestro vigente conserva el guión hasta que se
        // invalide por las vías normales.
        // Bug #13055 — salvo que el FUR sea anterior al último cambio del expediente (datos o placa).
        var furDesactualizado = FurVigenciaExpediente.FurDesactualizado(instance);
        if (!force && instance.ConsolidadoMaestroVigente && vigente is not null && !furDesactualizado)
        {
            var vigenteDto = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaDocumento(vigente, instance);
            return (new GenerarConsolidadoResult(vigenteDto, Regenerado: false), null);
        }

        // Bug #13055 — el maestro solo fusiona lo persistido: si el FUR no refleja el último cambio del
        // expediente (datos o placa), se regenera antes de fusionar. Best-effort: si falla, se fusiona el FUR
        // que hay, igual que antes de esta corrección.
        if (furDesactualizado && !sinCascadaFur && hotDocsRegenerator is not null)
        {
            try
            {
                await hotDocsRegenerator.RegenerateHotDocumentsAsync(id, tenantId, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Se sigue con el FUR anterior.
            }

            // Mismo motivo que ReloadAsync del wizard: row_version nuevo y adjuntos sin fantasmas.
            repo.ResetTracking();
            instance = await repo.GetByIdWithChecklistGraphAsync(id, tenantId, ct).ConfigureAwait(false) ?? instance;

            // Bug #15315 — mientras se regeneraba el FUR pudieron cargar un PDF a mano: se vuelve a mirar. De aquí al
            // guardado ya lo cubre row_version.
            if (!bypassSourceUserProtection
                && ConsolidadoEntregaModos.CargadoAMano(instance, "consolidado_maestro")
                && ConsolidadoEntregaModos.Existente(instance, "consolidado_maestro") is { } recienCargado)
            {
                var recienCargadoDto = Flit.Tramites.Application.UseCases.ConsolidadoLotes.NombreDocumentoEntrega.ParaDocumento(recienCargado, instance);
                return (new GenerarConsolidadoResult(recienCargadoDto, Regenerado: false), null);
            }
        }

        // Fuente = tabla maestra de adjuntos de la instancia (AC2), excluyendo solo los consolidados
        // previos (wizard y maestro) para no fusionarlos consigo mismos. Los resolvers de orden
        // descartan además la evidencia biométrica (tipos "biometric_*", que no forma parte del
        // expediente legal) y los MIME no fusionables (solo pdf/jpeg/png/webp llegan al merge); los
        // adjuntos subidos ya están acotados a esos MIME por AttachmentRules.
        var fuentes = instance.AdjuntosEfectivos()
            .Where(a => !ConsolidadoTipos.Contains(a.Tipo))
            .ToList();

        // HU #11184 — si el OT configuró la prelación de este tipo de trámite, manda ella, y sin
        // cabecera fija: el FUR y los demás generados ocupan la posición que el organismo eligió.
        // Resolverla aquí dentro hace que el envío por el canal de radicación (Quipux) use el mismo
        // orden que la consola, sin tener que componerlo en cada llamador (AC5).
        var configurado = await ResolverOrdenOtAsync(instance, ct).ConfigureAwait(false);

        // AC1 (HU #10706): sin configuración del OT, orden por la matriz resuelta (documentos no
        // clasificados al final como "Anexos"); si tampoco hay matriz, respaldo por modalidad.
        var ordered = configurado.Count > 0
            ? GenericConsolidadoOrdering.SelectByPrecedence(
                fuentes, ConsolidadoDocumentCodeMap.ToPrecedence(configurado))
            : matrizPrecedencia is { Count: > 0 }
                ? GenericConsolidadoOrdering.SelectByResolvedMatrix(fuentes, matrizPrecedencia)
                : ConsolidadoOrderingResolver.Select(fuentes, instance.FamilyCode);
        ordered = GenerarConsolidadoHandler.SanitizeConsolidadoParts(ordered);
        if (ordered.Count == 0)
            return (null, "sin_adjuntos");

        // Bug #14631 — las descargas van en paralelo (antes, una por una dentro de la misma petición).
        var descargados = await ConsolidadoDescargaAdjuntos.DescargarAsync(storage, ordered, ct).ConfigureAwait(false);
        var pdfParts = new List<byte[]>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var attachment = ordered[i];
            if (descargados[i] is not { } bytes)
                return (null, "adjunto_no_disponible");

            try
            {
                var pdf = merger.NormalizeToPdf(bytes, attachment.Mimetype);
                pdf = await ImprontaManualStampApplier
                    .MaybeStampAsync(
                        pdf, attachment, instance, storage, improntaManualStamper, ct,
                        _signatureVaultPolicy, repo, vehicleSignatureImprintRepository, logger,
                        identitySignatureExtractor)
                    .ConfigureAwait(false);
                pdfParts.Add(pdf);
            }
            catch (NotSupportedException)
            {
                // Defensa en profundidad: el ordering ya filtró los MIME no fusionables, pero si un
                // documento generado trajera otro MIME, se responde 409 en vez de propagar un 500.
                return (null, "mimetype_no_soportado");
            }
        }

        // Bug #11612 — se resuelve solo cuando se va a componer el PDF y viaja a la portada por
        // parámetro: NO se escribe en field_values (trigger de inmutabilidad en trámites radicados).
        var companiaRadicadora = await CompaniaRadicadoraResolver
            .ResolverAsync(instance, tenantId, _companiaRadicadoraDirectory, ct)
            .ConfigureAwait(false);

        // HU #10857 — expediente maestro con portada institucional (primera página).
        var mergeRequest = new MergeRequest(
            Parts: ordered.Zip(pdfParts, (a, pdf) => new MergePart(pdf, DocumentLabels.Display(a.Tipo), DocumentLabels.ProfileFor(a.Tipo))).ToList(),
            Cover: ExpedienteCoverInfoBuilder.FromInstance(instance, companiaRadicadora),
            EstadoTramite: instance.Status);
        var merged = merger.Compose(mergeRequest);
        var now = DateTimeOffset.UtcNow;
        var filename = NombreDocumentoTramite.Generar("consolidado_maestro", instance);
        const string tipoMaestro = "consolidado_maestro";
        var doc = new GeneratedDocument(tipoMaestro, filename, "application/pdf", merged);

        // Idempotencia: el maestro previo se sustituye (HU #12797): subir el nuevo → guardar → solo
        // entonces borrar el binario anterior. Si la subida falla, nada se tocó.
        var previos = ConsolidadoReemplazoSeguro.Previos(instance, tipoMaestro);
        var maestroVigenteAntes = instance.ConsolidadoMaestroVigente;
        // HU #12787 (AC2) — el maestro radicado ante Quipux nunca se retira ni se borra.
        var protegidos = await _maestroRadicado.AttachmentsProtegidosAsync(tenantId, id, ct).ConfigureAwait(false);

        var stored = await storage.SaveAsync(id, doc.Tipo, doc.Filename, new MemoryStream(doc.Content), ct);
        previos = ConsolidadoReemplazoSeguro.RetirarFilas(instance, repo, previos, protegidos);
        var newAttachment = new ProcedureInstanceAttachment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = doc.Tipo,
            Filename = doc.Filename,
            Mimetype = doc.Mimetype,
            SizeBytes = stored.SizeBytes,
            Sha256 = stored.Sha256,
            StoragePath = stored.StoragePath,
            Source = "system",
            UploadedAt = now,
        };
        instance.Attachments.Add(newAttachment);
        repo.Add(newAttachment);

        // Marca de vigencia (Feature #10701): el consolidado recién generado refleja el estado
        // actual del expediente. La bajarán a false las transiciones de estado y el adjuntar LT.
        instance.ConsolidadoMaestroVigente = true;
        instance.ConsolidadoMaestroGeneradoEn = now; // HU #12790 — sello UTC de generacion (misma marca que UploadedAt).

        var evento = new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = "consolidado_maestro_generado",
            Payload = JsonSerializer.Serialize(new
            {
                filename = doc.Filename,
                sha256 = stored.Sha256,
                paginas_incluidas = ordered.Select(a => a.Tipo).ToList(),
                generado_at = now,
            }),
            CreatedAt = now,
        };
        instance.Events.Add(evento);
        repo.Add(evento);

        await ConsolidadoReemplazoSeguro.ConfirmarAsync(
            instance, repo, storage, stored, newAttachment, previos,
            () => instance.ConsolidadoMaestroVigente = maestroVigenteAntes, logger, ct).ConfigureAwait(false);

        var dto = new ConsolidadoDocumentDto(newAttachment.Id, doc.Tipo, doc.Filename, stored.Sha256);
        return (new GenerarConsolidadoResult(dto), null);
    }

    /// <summary>
    /// Orden configurado por el OT para el tipo de trámite, o vacío si no configuró nada. Un fallo
    /// leyéndolo no puede dejar al organismo sin expediente: se cae al comportamiento anterior.
    /// </summary>
    private async Task<IReadOnlyList<string>> ResolverOrdenOtAsync(ProcedureInstance instance, CancellationToken ct)
    {
        if (otOrderProvider is null)
            return [];

        try
        {
            return await otOrderProvider
                .GetConfiguredOrderAsync(instance.ProcedureTypeId, instance.TransitOfficeId, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return [];
        }
    }
}
