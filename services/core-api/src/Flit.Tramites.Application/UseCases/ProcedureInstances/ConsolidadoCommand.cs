using System.Text.Json;
using Flit.Tramites.Application.Documents;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using Flit.Tramites.Domain.Documents;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Catalog;
using Flit.Tramites.Domain.Tramites.Estados;
using Flit.Tramites.Domain.Tramites.Services;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

public sealed record ConsolidadoDocumentDto(Guid AttachmentId, string Tipo, string Filename, string Sha256);

/// <param name="Regenerado">
/// <c>true</c> si el PDF se (re)construyó en esta petición; <c>false</c> si se reutilizó el
/// consolidado maestro vigente sin regenerarlo (Feature #10701, botón único). El consolidado del
/// wizard siempre regenera, así que su default es <c>true</c>.
/// </param>
/// <param name="AvisosCascada">
/// HU #11050 (AC3) — documentos de la cascada que NO se pudieron generar, con el motivo
/// (<c>"mandato: organismo_requerido"</c>). Antes el fallo de la cascada se descartaba en silencio: el
/// consolidado salía sin ese documento y el gestor no tenía forma de saber por qué. No bloquea: el
/// consolidado se entrega igual (misma decisión que la HU #11017 con los documentos obligatorios).
/// </param>
/// <param name="DefinitivoPorEstadoFinal">
/// HU #12785 (AC3/AC5) — <c>true</c> cuando el trámite está en estado final (aprobado, anulado,
/// revocado): el PDF devuelto es la documentación definitiva que el organismo tuvo a la vista y NO se
/// regenera aunque la bandera de vigencia esté abajo. Campo nuevo y opcional: las rutas de generación
/// existentes lo dejan en <c>false</c>.
/// </param>
/// <param name="Modo">
/// HU #12785 — cómo resolvió la ruta de entrega el documento (<see cref="ConsolidadoEntregaModos"/>).
/// <c>null</c> en las rutas de generación existentes (POST), que no pasan por la entrega.
/// </param>
public sealed record GenerarConsolidadoResult(
    ConsolidadoDocumentDto Document,
    bool Regenerado = true,
    // HU #11017 - el consolidado ya NO se bloquea por documentos obligatorios faltantes: se genera y se
    // marca. `Incompleto` + `DocumentosFaltantes` permiten avisar al gestor de que falta, en vez de
    // negarle el documento sin explicacion.
    bool Incompleto = false,
    IReadOnlyList<string>? DocumentosFaltantes = null,
    IReadOnlyList<string>? AvisosCascada = null,
    bool DefinitivoPorEstadoFinal = false,
    string? Modo = null);

/// <summary>
/// Regenera los documentos "en caliente" del expediente del wizard (FUR + certificados generados)
/// para que salgan con fecha vigente antes de consolidar (HU #10860, cascada β de ADR-0032). Lo
/// implementa <c>GenerarFurHandler</c>; devuelve un código de error o null si la regeneración fue ok.
/// </summary>
public interface IExpedienteHotDocumentsRegenerator
{
    Task<string?> RegenerateHotDocumentsAsync(Guid id, Guid tenantId, CancellationToken ct = default);
}

/// <summary>
/// Genera la impronta del trámite cuando falta y el checklist la marca obligatoria (HU #11017).
/// Si es opcional no se llama: el gestor la pide con «Generar impronta». Devuelve el código de
/// error del proveedor o <c>null</c> si se generó. Best-effort: el consolidado sigue.
/// </summary>
public interface IImprontaAutoGenerator
{
    Task<string?> TryGenerateAsync(Guid id, Guid tenantId, Guid userId, CancellationToken ct = default);
}

/// <summary>
/// Genera el expediente consolidado: fusiona el FUR, el certificado de identidad y los demás adjuntos
/// del trámite en un único PDF (tipo <c>consolidado</c>). Idempotente: re-generar reemplaza el previo.
/// <para>Feature #11066 — no regenera el paquete documental en caliente (certificados, mandato, etc.):
/// esos se generan al Preparar. Solo produce el FUR aquí si aún no existe (o, HU #12784, si falta el
/// mandato que retiró un cambio de firmante — ver <c>MandatoPendienteDeRegenerar</c>). Los documentos obligatorios
/// faltantes no impiden el consolidado: se genera marcado como incompleto.</para>
/// </summary>
public sealed class GenerarConsolidadoHandler(
    IProcedureInstanceRepository repo,
    IExpedienteConsolidadoMerger merger,
    IAttachmentStorage storage,
    ChecklistMatrixCompleteness? matrixCompleteness = null,
    IExpedienteHotDocumentsRegenerator? hotDocsRegenerator = null,
    IImprontaAutoGenerator? improntaGenerator = null,
    IOtConfiguredDocumentOrderProvider? otOrderProvider = null,
    Flit.Tramites.Domain.Integration.ICompaniaRadicadoraDirectory? companiaRadicadoraDirectory = null,
    IImprontaManualStamper? improntaManualStamper = null,
    Flit.Tramites.Domain.Integration.ISignatureVaultPolicy? signatureVaultPolicy = null,
    IVehicleSignatureImprintRepository? vehicleSignatureImprintRepository = null,
    Microsoft.Extensions.Logging.ILogger<GenerarConsolidadoHandler>? logger = null,
    Identity.IIdentitySignatureExtractor? identitySignatureExtractor = null)
{
    // Bug #11612 — nombre de la compañía radicadora para la portada, resuelto desde el tenant dueño
    // del trámite. Default inerte (NUNCA resuelve) en tests/composiciones que no lo cablean ⇒ la
    // portada queda como estaba.
    private readonly Flit.Tramites.Domain.Integration.ICompaniaRadicadoraDirectory _companiaRadicadoraDirectory =
        companiaRadicadoraDirectory ?? Flit.Tramites.Domain.Integration.NullCompaniaRadicadoraDirectory.Instance;

    private readonly Flit.Tramites.Domain.Integration.ISignatureVaultPolicy _signatureVaultPolicy =
        signatureVaultPolicy ?? Flit.Tramites.Domain.Integration.NullSignatureVaultPolicy.Instance;

    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, userId: null, force: false, ct);

    /// <param name="userId">
    /// Operador que pide el consolidado. Necesario solo para generar la impronta en cascada (el
    /// proveedor la exige); sin él, la impronta faltante simplemente no se autogenera.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, userId, force: false, ct);

    /// <param name="force">
    /// Feature #11066 — cuando es <c>true</c>, invalida el consolidado vigente y lo regenera desde cero
    /// (FUR en cascada, adjuntos, fusión), en lugar de servir el PDF cacheado.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        bool force,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, userId, force, bypassSourceUserProtection: false, ct);

    /// <param name="bypassSourceUserProtection">
    /// HU #12158 (AC1/AC2) — por defecto (<c>false</c>), un consolidado vigente cargado a mano por el
    /// admin (<c>Source="user"</c>) NO se descarta aunque <paramref name="force"/> sea <c>true</c>: eso
    /// cubre toda regeneración AUTOMÁTICA del sistema y también el botón "regenerar" del gestor
    /// (<c>ConsolidadoEndpoints</c>), que llegan aquí con este flag en su default. Solo la acción
    /// explícita "Limpiar consolidado" del admin (<c>LimpiarConsolidadoHandler</c>) lo pone en
    /// <c>true</c> para forzar SIEMPRE la regeneración, sin importar el <c>Source</c> del vigente.
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        bool force,
        bool bypassSourceUserProtection,
        CancellationToken ct = default) =>
        HandleAsync(id, tenantId, userId, force, bypassSourceUserProtection, soloSiNoExiste: false, ct);

    /// <param name="soloSiNoExiste">
    /// HU #13371 (Épica #13216) — guarda del lote de descarga masiva: si ya hay un adjunto
    /// <c>consolidado</c>, se devuelve ese tal cual con <c>Regenerado=false</c>, ANTES de la protección
    /// <c>Source="user"</c>, del atajo de caché y de cualquier cascada (FUR, impronta). Sin mirar la
    /// bandera de vigencia ni el estado. Cubre la carrera «otro flujo lo creó entre la lectura del lote y
    /// la generación». Con <c>false</c> (las demás sobrecargas) el comportamiento es el de siempre; solo
    /// <c>ConsolidadoLoteEntregador</c> lo pasa en <c>true</c> (lo vigila <c>ConsolidadoLoteArchitectureTests</c>).
    /// </param>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        bool force,
        bool bypassSourceUserProtection,
        bool soloSiNoExiste,
        CancellationToken ct = default) =>
        HandleCoreAsync(id, tenantId, userId, force, bypassSourceUserProtection, soloSiNoExiste, sinCascadaFur: false, ct);

    /// <summary>
    /// HU #14547 (R3) — rearma el consolidado del wizard tras regenerar SOLO el mandato: fuerza la reconstrucción y
    /// salta la protección de <c>Source="user"</c> (como «Limpiar»), pero SIN la cascada del FUR: no regenera el FUR
    /// aunque esté desactualizado ni la impronta (va sin operador). Sin FUR responde <c>fur_requerido</c>.
    /// </summary>
    public Task<(GenerarConsolidadoResult? Result, string? Error)> RegenerarSinCascadaAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default) =>
        HandleCoreAsync(id, tenantId, userId: null, force: true, bypassSourceUserProtection: true,
            soloSiNoExiste: false, sinCascadaFur: true, ct);

    private async Task<(GenerarConsolidadoResult? Result, string? Error)> HandleCoreAsync(
        Guid id,
        Guid tenantId,
        Guid? userId,
        bool force,
        bool bypassSourceUserProtection,
        bool soloSiNoExiste,
        bool sinCascadaFur,
        CancellationToken ct)
    {
        // Grafo de checklist (incluye Attachments): permite que el gate "gestor manda" (matriz +
        // reglas condicionales) resuelva la completitud con el mismo contexto que radicación.
        var instance = await repo.GetByIdWithChecklistGraphAsync(id, tenantId, ct);
        if (instance is null)
            return (null, "not_found");

        // Migración V1→V2 — el "modo foto" solo aplica a los trámites migrados en estado FINAL. En
        // aprobado o anulado V1 ya trae su propio expediente (tipo 'consolidado', source=migration) y
        // regenerarlo lo reemplazaría por uno nuevo del sistema, perdiendo el histórico con el que el
        // organismo de tránsito aprobó.
        //
        // Un BORRADOR migrado es lo contrario: se trajo precisamente para seguir trabajándolo en V2, y
        // su consolidado debe generarse aquí. Antes este guard no miraba el estado y dejaba al gestor
        // sin poder generar el expediente de un borrador que sí es suyo.
        //
        // Por la ruta del gestor los finales ya los frena GeneracionDocumentalGestorGuard (HU #11051)
        // con un mensaje mejor ("su documentación es definitiva"). Este guard NO sobra: AdminOtEndpoints
        // llama a este handler SIN pasar por aquel gate, y es el camino por el que el OT regenera al
        // aprobar. Sin esta condición, ese camino borraría los PDF migrados de V1.
        //
        // Va ANTES del caché y de la regeneración en cascada de HU #10860 a propósito: un trámite
        // migrado llega con ConsolidadoWizardVigente en false (el default de la columna), así que si
        // este guard fuera después, la cascada regeneraría el FUR y los documentos en caliente —
        // exactamente lo que el modo foto existe para impedir.
        if (instance.IsMigrated && TramiteEstado.EsFinal(instance.Status))
            return (null, "migrado_solo_lectura");

        // HU #10860 (ADR-0032) — caché explícita del expediente del wizard: si está vigente y el
        // consolidado persistido existe, se sirve sin regenerar (espejo del maestro, Feature #10701).
        // Feature #11066 — `force=true` invalida y salta el atajo de caché para reconstruir desde cero.
        var consolidadoVigente = instance.Attachments
            .FirstOrDefault(a => string.Equals(a.Tipo, "consolidado", StringComparison.OrdinalIgnoreCase));

        // HU #13371 — el lote nunca regenera: si el trámite ya tiene consolidado (aunque esté
        // desactualizado, sea del usuario o el trámite esté en estado final), se entrega ese. Va en el
        // mismo read que decidiría generar, así que una generación simultánea no produce un segundo PDF.
        if (soloSiNoExiste && ConsolidadoEntregaModos.Existente(instance, "consolidado") is { } yaExiste)
        {
            var existenteDto = NombreDocumentoEntrega.ParaDocumento(yaExiste, instance);
            return (new GenerarConsolidadoResult(existenteDto, Regenerado: false), null);
        }

        // HU #12158 (AC2) — un consolidado cargado a mano por el admin (Source="user") prevalece sobre
        // cualquier regeneración AUTOMÁTICA, incluida la que dispara `force=true` desde el botón
        // "regenerar" del gestor: sin este corte, el bloque de invalidación de abajo lo descartaría
        // igual que a uno del sistema. Va ANTES de leer `force` a propósito: ninguna combinación de
        // `force`/caché puede rodear esta protección salvo `bypassSourceUserProtection` (AC1, la
        // acción explícita "Limpiar consolidado" del admin).
        if (!bypassSourceUserProtection
            && consolidadoVigente is not null
            && string.Equals(consolidadoVigente.Source, "user", StringComparison.OrdinalIgnoreCase))
        {
            var protegidoDto = NombreDocumentoEntrega.ParaDocumento(consolidadoVigente, instance);
            return (new GenerarConsolidadoResult(protegidoDto, Regenerado: false), null);
        }

        if (force && (instance.ConsolidadoWizardVigente || consolidadoVigente is not null))
        {
            instance.InvalidarConsolidados();
            await repo.SaveChangesAsync(ct).ConfigureAwait(false);
            instance = await ReloadAsync(id, tenantId, instance, ct).ConfigureAwait(false);
            consolidadoVigente = instance.Attachments
                .FirstOrDefault(a => string.Equals(a.Tipo, "consolidado", StringComparison.OrdinalIgnoreCase));
        }

        // Bug #11612 — el atajo de caché queda EXACTAMENTE como estaba. La compañía radicadora ya
        // no deja marcador persistido (ver CompaniaRadicadoraResolver), así que condicionar el atajo a
        // "falta la compañía" no sería "regenerar una vez por trámite" sino regenerar en CADA acceso.
        // Limitación asumida (AC4 del Bug #11612): un trámite antiguo con el consolidado vigente
        // conserva el guión en la portada hasta que se invalide por las vías normales (regenerar el
        // FUR, cambiar de estado, adjuntar documentos o forzar la regeneración).
        // Bug #13055 — salvo que el FUR sea anterior al último cambio del expediente (datos o placa).
        var furDesactualizado = FurVigenciaExpediente.FurDesactualizado(instance);
        if (!force && instance.ConsolidadoWizardVigente && consolidadoVigente is not null && !furDesactualizado)
        {
            var vigenteDto = NombreDocumentoEntrega.ParaDocumento(consolidadoVigente, instance);
            return (new GenerarConsolidadoResult(vigenteDto, Regenerado: false), null);
        }

        var avisosCascada = new List<string>();

        // Feature #11066 — el consolidado SOLO fusiona el expediente ya persistido.
        // NO regenera certificados / mandato / compraventa / etc.: esos se generan en Preparar
        // (generarFur). Solo si falta el FUR se produce aquí (sin eso no hay qué consolidar).

        // HU #10522 (RF27/41) — el consolidado ya no rechaza otras modalidades: matrícula y traspaso
        // conservan su orden; cualquier otra modalidad usa el orden genérico (ver ConsolidadoOrderingResolver).

        // HU #11017 — cascada: si falta el FUR se genera aquí, en vez de devolver `fur_requerido` y
        // dejar al gestor adivinando el orden correcto. Si aun así no aparece, se responde con el
        // motivo REAL del generador (p. ej. organismo_requerido) y no con "falta el FUR".
        // HU #11642 — `force` REGENERA el FUR, no solo lo produce cuando falta.
        //
        // El atajo anterior era `if (!TieneFur(instance))`: como el consolidado solo fusiona lo ya
        // persistido, un trámite que ya tenía FUR se reconstruía SIEMPRE con la página vieja. El
        // gestor corregía un dato en el wizard, pulsaba regenerar y recibía el mismo documento; el
        // caso reportado fue un cambio de color de negro a azul sobre un borrador, donde el dato sí
        // se había guardado. `InvalidarConsolidados()` baja las banderas pero no borra el adjunto
        // `fur`, así que invalidar la caché no bastaba.
        //
        // La corrección va aquí y no en el botón del frontend a propósito: la ruta del wizard ya
        // llamaba a `generarFur` antes de consolidar y por eso funcionaba, mientras que las dos
        // entradas de `ExpedienteVisor` no. Arreglarlo en el llamador habría dejado el mismo defecto
        // latente para cualquier consumidor futuro; arreglarlo aquí cierra la clase, no la instancia.
        var faltaFur = !TieneFur(instance);
        // HU #14547 — la regeneración del mandato del SuperAdmin no toca el FUR: sin él no hay qué consolidar.
        if (sinCascadaFur && faltaFur)
            return (null, SubmitGate.FurRequerido);
        if (!sinCascadaFur && (force || faltaFur || furDesactualizado || MandatoPendienteDeRegenerar(instance)))
        {
            // Sin regenerador inyectado solo se puede fallar si además NO hay FUR: con el FUR en pie
            // se sigue adelante y se fusiona lo que hay, que es el comportamiento de siempre. (Cortar
            // aquí devolvería "ni resultado ni error", que el llamador lee como éxito con documento
            // nulo.)
            if (hotDocsRegenerator is null && faltaFur)
                return (null, SubmitGate.FurRequerido);

            string? errorFur = null;
            try
            {
                if (hotDocsRegenerator is not null)
                {
                    errorFur = await hotDocsRegenerator.RegenerateHotDocumentsAsync(id, tenantId, ct);
                    instance = await ReloadAsync(id, tenantId, instance, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return (null, "storage_unavailable");
            }

            if (!TieneFur(instance))
                return (null, errorFur ?? SubmitGate.FurRequerido);

            // Regeneración forzada que falló pero dejó en pie el FUR anterior: el consolidado se
            // entrega igual —misma decisión que el resto de la cascada (HU #11050)— pero el gestor
            // tiene que enterarse de que lo que está viendo NO recoge su último cambio. Devolverlo en
            // silencio es justamente el defecto que esta HU corrige.
            if (errorFur is not null)
                avisosCascada.Add($"fur: {errorFur}");
        }

        // HU #11017 — impronta en cascada, solo si el ítem es obligatorio. La opcional no se genera
        // por debajo: el gestor la pide con «Generar impronta». Best-effort y solo con usuario
        // conocido: depende del RUNT (Kyverum) y de que el trámite esté en borrador, así que su
        // fallo NO impide el consolidado.
        // HU #13402 — con la generación deshabilitada al crear el trámite no hay nada que generar.
        var checklist = matrixCompleteness is null
            ? null
            : await matrixCompleteness.TryComputeAsync(instance, tenantId, ct).ConfigureAwait(false);
        if (improntaGenerator is not null && userId is { } operador
            && instance.ImprontaGeneracionHabilitada && !TieneImpronta(instance)
            && SubmitGate.ExigeImpronta(instance, checklist))
        {
            await improntaGenerator.TryGenerateAsync(id, tenantId, operador, ct).ConfigureAwait(false);
            instance = await ReloadAsync(id, tenantId, instance, ct).ConfigureAwait(false);
            checklist = matrixCompleteness is null
                ? null
                : await matrixCompleteness.TryComputeAsync(instance, tenantId, ct).ConfigureAwait(false);
        }

        // Bug #15315 — las recargas de arriba (force, FUR, impronta) tardan y en ese rato pudieron cargar un PDF a
        // mano: se vuelve a mirar antes de armar. De aquí al guardado ya lo cubre row_version.
        if (!bypassSourceUserProtection
            && ConsolidadoEntregaModos.CargadoAMano(instance, "consolidado")
            && ConsolidadoEntregaModos.Existente(instance, "consolidado") is { } recienCargado)
        {
            return (new GenerarConsolidadoResult(NombreDocumentoEntrega.ParaDocumento(recienCargado, instance), Regenerado: false), null);
        }

        // HU #11017 — los documentos obligatorios faltantes YA NO bloquean (antes: documentos_incompletos).
        // El consolidado se genera igual y se devuelve MARCADO, con la lista de lo que falta, para que el
        // gestor lo sepa antes de que el organismo se lo rechace.
        var faltantes = checklist?.FaltanObligatorios ?? FaltantesObligatorios(instance);

        // HU #11184 — el expediente se arma en el orden que el OT configuró para este tipo de
        // trámite. Hasta ahora el wizard ignoraba la matriz y usaba siempre la lista hardcodeada por
        // modalidad, así que reordenar en la consola del OT no tenía ningún efecto sobre el PDF.
        // Sin configuración del organismo la lista viene vacía y se conserva el orden de siempre.
        var ordered = await OrdenarAsync(instance, ct).ConfigureAwait(false);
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
                return (null, "mimetype_no_soportado");
            }
        }

        // Bug #11612 — se resuelve aquí, después de los posibles ReloadAsync de la cascada (FUR /
        // impronta) y solo cuando de verdad se va a componer el PDF. Viaja a la portada por parámetro:
        // NO se escribe en field_values (el trigger de inmutabilidad lo prohíbe en trámites radicados).
        var companiaRadicadora = await CompaniaRadicadoraResolver
            .ResolverAsync(instance, tenantId, _companiaRadicadoraDirectory, ct)
            .ConfigureAwait(false);

        // HU #10857 — expediente con portada institucional (primera página) para todos los tipos.
        var mergeRequest = new MergeRequest(
            Parts: ordered.Zip(pdfParts, (a, pdf) => new MergePart(pdf, DocumentLabels.Display(a.Tipo), DocumentLabels.ProfileFor(a.Tipo))).ToList(),
            Cover: ExpedienteCoverInfoBuilder.FromInstance(instance, companiaRadicadora),
            EstadoTramite: instance.Status);
        var merged = merger.Compose(mergeRequest);
        var now = DateTimeOffset.UtcNow;
        var filename = NombreDocumentoTramite.Generar("consolidado", instance);
        var doc = new GeneratedDocument("consolidado", filename, "application/pdf", merged);

        // HU #12797 — el anterior NO se borra aquí: se sube el nuevo, se guarda, y solo entonces se
        // retira el binario previo (ConsolidadoReemplazoSeguro). Un fallo deja el anterior intacto.
        var previos = ConsolidadoReemplazoSeguro.Previos(instance, doc.Tipo);
        var wizardVigenteAntes = instance.ConsolidadoWizardVigente;

        StoredFile stored;
        try
        {
            stored = await storage.SaveAsync(id, doc.Tipo, doc.Filename, new MemoryStream(doc.Content), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return (null, "storage_unavailable");
        }

        ConsolidadoReemplazoSeguro.RetirarFilas(instance, repo, previos);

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

        var evento = new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = "consolidado_generado",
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

        // HU #10860 — el consolidado recién generado refleja el expediente actual: marca vigente.
        instance.ConsolidadoWizardVigente = true;
        instance.ConsolidadoWizardGeneradoEn = now; // HU #12790 — sello UTC de generacion (misma marca que UploadedAt).

        await ConsolidadoReemplazoSeguro.ConfirmarAsync(
            instance, repo, storage, stored, newAttachment, previos,
            () => instance.ConsolidadoWizardVigente = wizardVigenteAntes, logger, ct).ConfigureAwait(false);

        var dto = new ConsolidadoDocumentDto(newAttachment.Id, doc.Tipo, doc.Filename, stored.Sha256);
        return (new GenerarConsolidadoResult(
            dto, Regenerado: true, Incompleto: faltantes.Count > 0, DocumentosFaltantes: faltantes,
            AvisosCascada: avisosCascada.Count > 0 ? avisosCascada : null), null);
    }

    /// <summary>
    /// Relee la instancia con el rastreo LIMPIO tras un paso de la cascada (HU #11029/#11034). Es
    /// obligatorio después de cualquier handler que guarde sobre la misma instancia: deja atrás los
    /// adjuntos borrados que siguen colgando de las colecciones ya cargadas y, sobre todo, recoge el
    /// <c>row_version</c> nuevo —token de concurrencia que un trigger sube en cada UPDATE—, sin el cual
    /// el guardado final afecta 0 filas y revienta con DbUpdateConcurrencyException.
    /// </summary>
    private async Task<ProcedureInstance> ReloadAsync(
        Guid id, Guid tenantId, ProcedureInstance fallback, CancellationToken ct)
    {
        repo.ResetTracking();
        return await repo.GetByIdWithChecklistGraphAsync(id, tenantId, ct).ConfigureAwait(false) ?? fallback;
    }

    /// <summary>
    /// Orden del expediente (HU #11184): manda la prelación que el OT configuró para el tipo de
    /// trámite; sin ella, el orden por modalidad de siempre.
    /// <para>
    /// El camino configurado NO antepone la cabecera fija de documentos generados: si el organismo
    /// bajó el FUR de la primera página, el FUR baja. Esa cabecera era justamente lo que impedía
    /// mover los documentos que genera el sistema.
    /// </para>
    /// <para>
    /// Best-effort a propósito: un fallo leyendo la configuración del OT no puede dejar al gestor
    /// sin expediente, así que se cae al orden por modalidad.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<ProcedureInstanceAttachment>> OrdenarAsync(
        ProcedureInstance instance, CancellationToken ct)
    {
        IReadOnlyList<string> configurado = [];
        if (otOrderProvider is not null)
        {
            try
            {
                configurado = await otOrderProvider
                    .GetConfiguredOrderAsync(instance.ProcedureTypeId, instance.TransitOfficeId, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                configurado = [];
            }
        }

        if (configurado.Count == 0)
            return SanitizeConsolidadoParts(
                ConsolidadoOrderingResolver.Select(instance.AdjuntosEfectivos().ToList(), instance.FamilyCode));

        return SanitizeConsolidadoParts(
            GenericConsolidadoOrdering.SelectByPrecedence(
                instance.AdjuntosEfectivos().ToList(),
                ConsolidadoDocumentCodeMap.ToPrecedence(configurado)));
    }

    /// <summary>
    /// Tipos documentales PERSONALIZABLES por compañía (Feature #11309, ADR-0042): son los únicos a
    /// los que se les aplica <see cref="AttachmentSourcePrecedence"/> (DT-4) en vez del criterio de
    /// "fecha de carga más reciente". Decisión del PO (2026-08-10): la <c>compraventa</c> queda
    /// EXCLUIDA a propósito y conserva su comportamiento actual — aplicarle la precedencia declarada
    /// invertiría quién gana (pasaría a ganar siempre la del usuario) y contradiría
    /// <c>ADR-0035-compraventa-autogenerada-siempre-y-sin-membrete</c> (Aceptado), que exige que la
    /// compraventa del sistema, con su sello de formato oficial e identidad, esté siempre en el
    /// expediente. Todos los demás tipos —incluida la compraventa— NO se tocan por este Feature.
    /// </summary>
    private static readonly HashSet<string> TiposConPrecedenciaDeclarada =
        new(StringComparer.OrdinalIgnoreCase) { "mandato", "tramite_virtual" };

    /// <summary>
    /// Evita el bug de expediente duplicado: ningún PDF cuyo tipo contenga "consolidado" puede
    /// ser PARTE del merge (anidaría el paquete completo otra vez). Además, si hay varias filas
    /// del mismo tipo (reemplazos / doble carga), se conserva una sola: para <c>mandato</c> y
    /// <c>tramite_virtual</c> por la precedencia declarada de <see cref="AttachmentSourcePrecedence"/>
    /// (DT-4); para CUALQUIER OTRO tipo —incluida la <c>compraventa</c>— por el criterio de siempre,
    /// la más reciente por <c>UploadedAt</c>, SIN cambios de comportamiento.
    /// <para>
    /// Excepción (Bug #14570): los tipos «bolsa» de <see cref="AttachmentRules.TiposMultiples"/>
    /// (<c>otro</c>, <c>anexos_generales</c>) acumulan archivos al subir (HU #12046) y «Ver documentos»
    /// los lista todos; el consolidado también los incluye TODOS, en orden de carga
    /// (<c>UploadedAt</c> ascendente), en la posición que ocupa el tipo.
    /// </para>
    /// </summary>
    internal static IReadOnlyList<ProcedureInstanceAttachment> SanitizeConsolidadoParts(
        IReadOnlyList<ProcedureInstanceAttachment> ordered)
    {
        var latestByTipo = ordered
            .Where(a => a.Tipo.Contains("consolidado", StringComparison.OrdinalIgnoreCase) is false)
            .Where(a => !AttachmentRules.TiposMultiples.Contains(a.Tipo.Trim()))
            .GroupBy(a => a.Tipo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                // HU #15251 — ante un duplicado anterior a la protección, manda el del Super Admin.
                g => g.Where(x => x.IsSuperAdminUpload).MaxBy(x => x.UploadedAt) is { } delSuperAdmin
                    ? delSuperAdmin
                    : TiposConPrecedenciaDeclarada.Contains(g.Key)
                    ? AttachmentSourcePrecedence.SelectWinner(g, a => a.Source, a => a.UploadedAt)
                    : g.OrderByDescending(x => x.UploadedAt).First(),
                StringComparer.OrdinalIgnoreCase);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ProcedureInstanceAttachment>(latestByTipo.Count);
        foreach (var a in ordered)
        {
            if (a.Tipo.Contains("consolidado", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!seen.Add(a.Tipo))
                continue;
            if (AttachmentRules.TiposMultiples.Contains(a.Tipo.Trim()))
            {
                // Bolsa: todos los de este tipo, en orden de carga (estable ante empates).
                result.AddRange(ordered
                    .Where(x => string.Equals(x.Tipo, a.Tipo, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.UploadedAt));
                continue;
            }

            result.Add(latestByTipo[a.Tipo]);
        }

        return result;
    }

    /// <summary>¿El trámite tiene adjunto <c>fur</c>? Lo comparte el lote (HU #13371) para omitir el final sin FUR.</summary>
    internal static bool TieneFur(ProcedureInstance instance) =>
        instance.Attachments.Any(a => string.Equals(a.Tipo, "fur", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// HU #12784 — hay un mandatario elegido pero ningún adjunto <c>mandato</c>: pasa cuando el mandato
    /// generado con el firmante anterior se retira al cambiar el firmante (hoy lo decide la prelación y, cuando
    /// hace falta, el OT al aprobar; el PUT del gestor se retiró en la HU #13156).
    /// Sin esta condición, con el FUR ya persistido el consolidado solo re-fusionaría y
    /// saldría SIN mandato. Solo en estados editables: sobre un trámite radicado o final nunca se
    /// dispara la cascada por esta vía (la documentación definitiva no se altera).
    /// </summary>
    internal static bool MandatoPendienteDeRegenerar(ProcedureInstance instance) =>
        instance.MandateSignerId is not null
        && TramiteEstado.PermiteEdicionDatos(instance.Status, instance.SubsanacionActiva)
        && !instance.Attachments.Any(a => string.Equals(a.Tipo, "mandato", StringComparison.OrdinalIgnoreCase));

    private static bool TieneImpronta(ProcedureInstance instance) =>
        instance.Attachments.Any(a => a.Tipo.StartsWith("impronta", StringComparison.OrdinalIgnoreCase));

    /// <summary>Tipos obligatorios que faltan según el checklist del catálogo (HU #11017).</summary>
    private static IReadOnlyList<string> FaltantesObligatorios(ProcedureInstance instance)
    {
        var manual = ChecklistEstadoJson.Parse(instance.ChecklistEstado);
        var docTipos = instance.Attachments.Select(a => a.Tipo).ToList();
        var codigo = instance.TypeCode;
        var computed = ChecklistEngine.Compute(codigo, manual, docTipos);
        return computed?.FaltanObligatorios ?? [];
    }
}
