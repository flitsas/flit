using System.Text.Json;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances.Estados;

/// <summary>Fila del historial de transiciones expuesta por la API (RF05).</summary>
public sealed record StatusHistoryItemDto(
    Guid Id,
    string? FromStatus,
    string ToStatus,
    DateTimeOffset ChangedAt,
    Guid? ChangedByUserId,
    string? ChangedByName,
    string? Reason,
    // HU #12184 — compañía a la que pertenecía quien ejecutó el movimiento. No es el tenant del
    // trámite (ese es el mismo en todas las filas): es quién hizo cada paso. `null` cuando lo movió
    // un proceso automático, cuando el usuario ya no existe, o en movimientos anteriores a esta HU.
    string? ChangedByCompania = null);

/// <summary>
/// HU #14173 — modificación de un campo del trámite (evento <c>dato_modificado</c>),
/// expuesta dentro del historial de la instancia. El tiempo se guarda y se devuelve en UTC;
/// no se convierte a hora Colombia.
/// </summary>
public sealed record StatusHistoryModificationDto(
    Guid Id,
    string Etiqueta,
    string Campo,
    string Anterior,
    string Nuevo,
    DateTimeOffset ChangedAt,
    Guid? ChangedByUserId,
    string? ChangedByName,
    string? ChangedByCompania,
    // Bug #14604 — aditivo: solo en «documento actualizado por el administrador».
    DocumentoActualizadoLectura? Documento = null,
    // Bug #14820 — aditivo: motivo del paso de estado (procedure_instance_status_history.reason).
    // Solo lo llenan las filas «Estado»; los dato_modificado y actos administrativos lo dejan en null.
    string? Motivo = null,
    // Bug #14820 — aditivo: correo de quien hizo el paso de estado (solo filas «Estado»).
    string? ChangedByEmail = null,
    // HU #15253 — aditivo: «Super Admin» en los cambios de documento hechos con ese rol; null en el resto.
    string? ChangedByRol = null);

/// <summary>
/// Página del historial: más reciente primero.
/// <para>HU #14173 — <see cref="Modificaciones"/> es una colección ADITIVA; <c>null</c> solo si no
/// pudo cargarse (defensive). No se mezcla con <see cref="Items"/> para no pintarlos como cambios
/// de estado vacíos. <see cref="Items"/> sigue siendo el panel de estados.</para>
/// <para>HU #14176 — <see cref="Modificaciones"/> incluye además cada fila de
/// <c>procedure_instance_status_history</c> proyectada con <c>Etiqueta="Estado"</c> y
/// <c>Campo="estado"</c>; mezclada con <c>dato_modificado</c>, ordenada por ChangedAt DESC y sin
/// duplicar filas de estado que ya existan como <c>dato_modificado</c> con mismo anterior/nuevo.</para>
/// <para>HU #14180 — la misma colección proyecta, una sola vez, los actos que ya se guardan como
/// <c>ProcedureInstanceEvent</c> (reasignación de gestor, reenvío de validación y revocatoria).
/// No se escribe un segundo evento ni se abre otro historial. El tiempo sigue en UTC.</para>
/// </summary>
public sealed record StatusHistoryPageDto(
    IReadOnlyList<StatusHistoryItemDto> Items,
    int Total,
    int Page,
    int PageSize,
    // HU #14173 — colección aditiva, nunca dentro de Items.
    IReadOnlyList<StatusHistoryModificationDto>? Modificaciones = null,
    int ModificacionesTotal = 0);

/// <summary>
/// GET /instances/{id}/status-history (HU-2, RF05): historial de transiciones de estado de la
/// instancia, paginado y ordenado por <c>changed_at</c> DESC, con el nombre del usuario que
/// ejecutó cada transición resuelto contra <c>identity.users</c> (null si fue un proceso
/// automático o el usuario ya no existe).
/// <para>
/// HU #14173 — La respuesta incluye también <c>Modificaciones</c> (colección aditiva de eventos
/// <c>dato_modificado</c>). El endpoint no está documentado en
/// <c>contracts/openapi/core-api.v1.yaml</c>; cuando se documente, añadir la propiedad
/// <c>modificaciones</c> al schema de <c>StatusHistoryPageDto</c>.
/// </para>
/// </summary>
public sealed class GetStatusHistoryHandler(IProcedureInstanceRepository repo)
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public async Task<(StatusHistoryPageDto? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var skip = (page - 1) * pageSize;

        var pageData = await repo.GetStatusHistoryPageAsync(id, tenantId, skip, pageSize, ct);
        if (pageData is null)
            return (null, TramiteEstadoErrores.NoEncontrado);

        var (entries, total) = pageData.Value;
        var items = ToItems(entries);

        // HU #14173 — colección ADITIVA de modificaciones de datos (dato_modificado), la misma página
        // que los estados. NO se meten en Items: el front los pinta por separado.
        var modsResult = await repo.GetModificacionesPageAsync(id, tenantId, skip, pageSize, ct);
        var allMods = MergeModificaciones(entries, modsResult?.Items);
        var modTotal = modsResult?.Total ?? 0;

        // Bug #15279 — vencimientos derivados: van en la primera página (lo más reciente) y suman al total.
        var vencidas = await VencimientosAsync(id, ct);
        modTotal += vencidas.Count;
        if (page == 1 && vencidas.Count > 0)
            allMods = [.. allMods.Concat(vencidas).OrderByDescending(m => m.ChangedAt)];

        // Total combinado: suma de ambas fuentes (la deduplicación exacta aplica solo a la página).
        var combinedModTotal = total + modTotal;

        return (new StatusHistoryPageDto(items, total, page, pageSize, allMods, combinedModTotal), null);
    }

    /// <summary>
    /// Tracking en PDF — TODOS los movimientos visibles del trámite, más antiguo primero (igual que la
    /// pantalla). Lee cada página de las dos fuentes (tope <see cref="MaxPageSize"/> por página y por fuente)
    /// hasta agotarlas y aplica la MISMA proyección y deduplicación que <see cref="HandleAsync"/>, pero una
    /// sola vez sobre el conjunto completo: así un movimiento nunca se corta ni se duplica entre páginas.
    /// </summary>
    public async Task<(IReadOnlyList<StatusHistoryModificationDto>? Rows, string? Error)> HandleAllAsync(
        Guid id,
        Guid tenantId,
        CancellationToken ct = default)
    {
        var statusEntries = new List<ProcedureInstanceStatusHistoryEntry>();
        var skip = 0;
        while (true)
        {
            var pageData = await repo.GetStatusHistoryPageAsync(id, tenantId, skip, MaxPageSize, ct);
            if (pageData is null)
                return (null, TramiteEstadoErrores.NoEncontrado);
            statusEntries.AddRange(pageData.Value.Items);
            skip += MaxPageSize;
            if (pageData.Value.Items.Count < MaxPageSize || statusEntries.Count >= pageData.Value.Total)
                break;
        }

        // Las modificaciones se paginan en MEMORIA dentro del repositorio (leen y deduplican todo el
        // conjunto en cada llamada): una sola lectura completa evita repetir ese trabajo por página.
        var modsData = await repo.GetModificacionesPageAsync(id, tenantId, 0, int.MaxValue, ct);
        IReadOnlyList<ProcedureInstanceModificacionEntry> dataEntries = modsData?.Items ?? [];

        // Una fila nueva entre dos páginas desplazaría el corte: el Id único evita duplicarla.
        var estadosUnicos = statusEntries.DistinctBy(e => e.Id).ToList();
        var rows = MergeModificaciones(estadosUnicos, dataEntries)
            .Concat(await VencimientosAsync(id, ct))
            .OrderBy(m => m.ChangedAt)
            .ThenBy(m => m.Id)
            .ToList();
        return (rows, null);
    }

    private async Task<List<StatusHistoryModificationDto>> VencimientosAsync(Guid id, CancellationToken ct) =>
        (await IdentidadVencidaHitos.DelTramiteAsync(repo, id, DateTimeOffset.UtcNow, ct))
            .Select(h => new StatusHistoryModificationDto(
                h.Validacion.Id, "Identidad vencida", "identidad", "", IdentidadVencidaHitos.Texto(h),
                h.VencidaAt, null, StatusHistoryModificacionLectura.ActorIdentidad, null))
            .ToList();

    private static List<StatusHistoryItemDto> ToItems(IReadOnlyList<ProcedureInstanceStatusHistoryEntry> entries) =>
        entries
            .Select(e => new StatusHistoryItemDto(
                e.Id, e.FromStatus, e.ToStatus, e.ChangedAt, e.ChangedByUserId, ResolveActorName(e), e.Reason,
                e.ChangedByCompania))
            .ToList();

    private static List<StatusHistoryModificationDto> MergeModificaciones(
        IReadOnlyList<ProcedureInstanceStatusHistoryEntry> entries,
        IReadOnlyList<ProcedureInstanceModificacionEntry>? mods)
    {
        var dataMods = mods is not null
            ? mods
                .Select(m => new StatusHistoryModificationDto(
                    m.Id, m.Etiqueta, m.Campo, m.Anterior, m.Nuevo,
                    m.ChangedAt, m.ChangedByUserId,
                    // HU #14180 — consulta RUNT e identidad sin usuario: nombre de sistema, compañía vacía.
                    StatusHistoryModificacionLectura.NombreActor(m.Campo, m.ChangedByUserId, m.ChangedByName),
                    StatusHistoryModificacionLectura.CompaniaActor(m.Campo, m.ChangedByUserId, m.ChangedByCompania),
                    m.Documento,
                    Motivo: m.Motivo,
                    ChangedByEmail: m.ChangedByEmail,
                    ChangedByRol: m.ActorRol))
                .ToList()
            : new List<StatusHistoryModificationDto>();

        // HU #14176 — cada fila de status history se proyecta también en Modificaciones como
        // Etiqueta="Estado" / Campo="estado". Se mezcla con dato_modificado y se ordena por
        // ChangedAt DESC. Un dato_modificado con campo "estado" y mismo anterior/nuevo que una
        // fila de status history se descarta para no duplicar.
        var statusMods = entries
            .Select(e => new StatusHistoryModificationDto(
                e.Id,
                "Estado",
                "estado",
                e.FromStatus ?? "",
                e.ToStatus,
                e.ChangedAt,
                e.ChangedByUserId,
                ResolveActorName(e),
                e.ChangedByCompania,
                Motivo: e.Reason,
                ChangedByEmail: e.ChangedByEmail))
            .ToList();

        var transiciones = statusMods.Select(s => (s.Anterior, s.Nuevo)).ToHashSet();
        var dedupedDataMods = StatusHistoryModificacionLectura.CollapseIdentical(dataMods
            .Where(d => !(d.Campo == "estado" && transiciones.Contains((d.Anterior, d.Nuevo))))
            .ToList());

        return statusMods
            .Concat(dedupedDataMods)
            .OrderByDescending(m => m.ChangedAt)
            .ThenByDescending(m => m.Id)
            .ToList();
    }

    private const string MigrationOrigin = "migration_v1";

    /// <summary>
    /// Migración V1→V2 — para eventos importados desde V1 (marcados con <c>origen=migration_v1</c> en
    /// el metadata) muestra el usuario REAL de V1 (<c>metadata.usuario</c>) en vez del usuario de sistema
    /// "Migración V1" resuelto por <c>changed_by</c>. Así el historial se lee transparente/idéntico a uno
    /// nativo. Para eventos nativos (o migración sin usuario) cae al nombre ya resuelto. No se altera
    /// <c>ChangedByUserId</c>: la trazabilidad técnica del changed_by real se conserva.
    /// </summary>
    private static string? ResolveActorName(ProcedureInstanceStatusHistoryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Metadata))
            return entry.ChangedByName;

        try
        {
            using var doc = JsonDocument.Parse(entry.Metadata);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("origen", out var origen)
                && origen.ValueKind == JsonValueKind.String
                && string.Equals(origen.GetString(), MigrationOrigin, StringComparison.Ordinal)
                && root.TryGetProperty("usuario", out var usuario)
                && usuario.ValueKind == JsonValueKind.String)
            {
                var real = usuario.GetString();
                if (!string.IsNullOrWhiteSpace(real))
                    return real;
            }
        }
        catch (JsonException)
        {
            // Metadata no parseable: se preserva el nombre resuelto por changed_by.
        }

        return entry.ChangedByName;
    }
}

/// <summary>
/// HU #14180 — lectura de la línea de Modificaciones. Proyecta los actos que ya existen como
/// <c>ProcedureInstanceEvent</c> y resuelve el actor de sistema de un <c>dato_modificado</c>
/// sin usuario. No escribe eventos. El tiempo no se convierte: entra y sale en UTC.
/// </summary>
public static class StatusHistoryModificacionLectura
{
    public const string ActorConsultaRunt = "Sistema · RUNT";
    public const string ActorIdentidad = "Sistema · Validación de identidad";

    private const string TipoDatoModificado = "dato_modificado";
    private const string CampoDocumento = "documento";
    private const int MaxFrase = 2000;

    private static readonly string[] FraseKeys =
        ["motivo", "accion", "acción", "reason", "decision_reason", "observacion", "observation"];

    private static readonly Dictionary<string, (string Etiqueta, string Campo)> Actos = new(StringComparer.Ordinal)
    {
        ["reasignar_gestor_admin"] = ("Reasignación de gestor", "reasignacion_gestor"),
        ["reenvio_validacion_admin"] = ("Reenvío de validación", "reenvio_validacion"),
        ["revocatoria_solicitada"] = ("Solicitud de revocatoria", "revocatoria"),
        ["revocatoria_aprobada"] = ("Revocatoria aprobada", "revocatoria"),
        ["revocatoria_rechazada"] = ("Revocatoria rechazada", "revocatoria"),
        ["documento_cargado_admin"] = ("Documento actualizado por el administrador", "documento_admin"), // Bug #14604
        ["tramite_pausado"] = ("Trámite pausado", "pausa"), // HU #14691
        ["tramite_reanudado"] = ("Trámite reanudado", "reanudacion"), // HU #14691
        ["observacion_fur_actualizada"] = ("Observación del FUR actualizada", "observacion_fur"), // HU #14949
        // HU #15124 / #15125 — la solicitud y la decisión van aparte del paso de estado.
        ["solicitud_operaciones_creada"] = ("Solicitud para devolver el estado", "devolucion_estado"),
        ["solicitud_superadmin_aprobada"] = ("Devolución aprobada", "devolucion_estado"),
        ["solicitud_superadmin_rechazada"] = ("Devolución rechazada", "devolucion_estado"),
    };

    public static void CompletarObservacionesSolicitud(List<Fila> filas, string? notas)
    {
        if (!EsFraseCortaSegura(notas, out var texto))
            return;
        for (var i = 0; i < filas.Count; i++)
        {
            if (filas[i].Tipo == "solicitud_operaciones_creada" && string.IsNullOrWhiteSpace(filas[i].Nuevo))
                filas[i] = filas[i] with { Nuevo = texto };
        }
    }

    /// <summary>Tipos que entran en la línea de Modificaciones. Lista local para que EF la traduzca a IN.</summary>
    public static List<string> Tipos() =>
    [
        TipoDatoModificado,
        "reasignar_gestor_admin",
        "reenvio_validacion_admin",
        "revocatoria_solicitada",
        "revocatoria_aprobada",
        "revocatoria_rechazada",
        "documento_cargado_admin", // Bug #14604
        "tramite_pausado", // HU #14691
        "tramite_reanudado", // HU #14691
        "observacion_fur_actualizada", // HU #14949
        "solicitud_operaciones_creada",
        "solicitud_superadmin_aprobada",
        "solicitud_superadmin_rechazada",
    ];

    public readonly record struct Fila(
        Guid Id,
        string Tipo,
        string Etiqueta,
        string Campo,
        string Anterior,
        string Nuevo,
        DateTimeOffset ChangedAt,
        Guid? CreatedBy,
        bool EsActoAdministrativo,
        DocumentoActualizadoLectura? Documento = null,
        string? Motivo = null,
        string? ActorRol = null);

    /// <summary>
    /// Arma una fila de Modificaciones. Un <c>dato_modificado</c> con payload roto se omite.
    /// Un acto conocido se muestra igual: si no hay frase segura, <c>Nuevo</c> es la etiqueta y
    /// <c>Anterior</c> queda vacío. No vuelca el JSON ni correos.
    /// </summary>
    public static bool TryProject(
        string tipo,
        Guid id,
        DateTimeOffset createdAt,
        Guid? createdBy,
        string? payload,
        out Fila fila,
        OcultacionDocumentos? ocultacion = null)
    {
        fila = default;
        if (tipo == TipoDatoModificado)
        {
            if (!TryReadDatoModificado(payload, out var etiqueta, out var campo, out var anterior, out var nuevo))
                return false;
            string? motivo = null;
            string? rol = null;
            if (campo == CampoDocumento)
            {
                if (ocultacion is not null)
                    (anterior, nuevo) = (ocultacion.Texto(anterior), ocultacion.Texto(nuevo));
                using var documentoPayload = OpenObject(payload);
                if (documentoPayload is not null)
                {
                    if (EsFraseCortaSegura(ReadString(documentoPayload.RootElement, "motivo"), out var frase))
                        motivo = frase;
                    rol = LeerRol(documentoPayload.RootElement);
                }
            }

            fila = new Fila(
                id, tipo, etiqueta, campo, anterior, nuevo, createdAt, createdBy, false, Motivo: motivo, ActorRol: rol);
            return true;
        }

        if (!Actos.TryGetValue(tipo, out var map))
            return false;

        if (map.Campo == "devolucion_estado")
        {
            var docDev = OpenObject(payload);
            var observaciones = "";
            var origen = "";
            if (docDev is not null)
            {
                using (docDev)
                {
                    var root = docDev.RootElement;
                    var texto = ReadString(root, "observaciones");
                    if (string.IsNullOrWhiteSpace(texto))
                        texto = ReadString(root, "observations");
                    observaciones = EsFraseCortaSegura(texto, out var segura) ? segura : "";
                    origen = ReadString(root, "origin_state");
                }
            }

            fila = new Fila(
                id, tipo, map.Etiqueta, map.Campo, origen, observaciones, createdAt, createdBy, true);
            return true;
        }

        var nuevoActo = map.Etiqueta;
        var anteriorActo = "";
        DocumentoActualizadoLectura? documento = null;
        string? actorRol = null;
        var adminDoc = OpenObject(payload);
        if (adminDoc is not null)
        {
            using (adminDoc)
            {
                var root = adminDoc.RootElement;
                if (FraseSegura(root) is { } frase)
                    nuevoActo = frase;
                if (AnteriorLegible(root) is { } previo)
                    anteriorActo = previo;
                if (tipo == TipoDocumentoCargadoAdmin)
                {
                    nuevoActo = DetalleDocumentoCargadoAdmin(root, nuevoActo, ocultacion);
                    documento = Filtrar(DocumentoActualizado(root), ocultacion);
                    actorRol = LeerRol(root);
                }
            }
        }

        fila = new Fila(
            id, tipo, map.Etiqueta, map.Campo, anteriorActo, nuevoActo, createdAt, createdBy, true, documento,
            ActorRol: actorRol);
        return true;
    }

    /// <summary>
    /// El mismo acto queda una vez: mismo id, o mismo tipo + anterior + nuevo + ChangedAt.
    /// Un <c>dato_modificado</c> con el mismo campo y el mismo nuevo que un acto ya proyectado se descarta.
    /// Dos actos del mismo tipo en momentos distintos se conservan.
    /// </summary>
    public static IReadOnlyList<Fila> Dedup(IReadOnlyList<Fila> rows)
    {
        var kept = new List<Fila>(rows.Count);
        var ids = new HashSet<Guid>();
        var signatures = new HashSet<(string Tipo, string Anterior, string Nuevo, DateTimeOffset ChangedAt)>();
        foreach (var row in rows)
        {
            if (!ids.Add(row.Id))
                continue;
            if (!signatures.Add((row.Tipo, row.Anterior, row.Nuevo, row.ChangedAt)))
                continue;
            kept.Add(row);
        }

        var actos = new HashSet<(string Campo, string Nuevo)>();
        foreach (var row in kept)
        {
            if (row.EsActoAdministrativo)
                actos.Add((row.Campo, row.Nuevo));
        }

        if (actos.Count == 0)
            return kept;

        return kept.Where(r => r.EsActoAdministrativo || !actos.Contains((r.Campo, r.Nuevo))).ToList();
    }

    /// <summary>
    /// Red de seguridad de la página ya proyectada: mismo id, o misma etiqueta + campo + anterior +
    /// nuevo + ChangedAt, una sola vez. No funde dos actos con distinto ChangedAt.
    /// </summary>
    public static List<StatusHistoryModificationDto> CollapseIdentical(
        IReadOnlyList<StatusHistoryModificationDto> rows)
    {
        var kept = new List<StatusHistoryModificationDto>(rows.Count);
        var ids = new HashSet<Guid>();
        var signatures = new HashSet<(string Etiqueta, string Campo, string Anterior, string Nuevo, DateTimeOffset ChangedAt)>();
        foreach (var row in rows)
        {
            if (!ids.Add(row.Id))
                continue;
            if (!signatures.Add((row.Etiqueta, row.Campo, row.Anterior, row.Nuevo, row.ChangedAt)))
                continue;
            kept.Add(row);
        }

        return kept;
    }

    /// <summary>
    /// CreatedBy null y campo <c>consulta_runt</c> o <c>identidad</c>: nombre de sistema.
    /// Cualquier otro campo sin usuario se deja como llegó (la UI dice Sistema; aquí no se inventa).
    /// </summary>
    public static string? NombreActor(string campo, Guid? createdBy, string? nombreResuelto)
    {
        if (createdBy is not null)
            return nombreResuelto;
        if (campo == "consulta_runt")
            return ActorConsultaRunt;
        if (campo == "identidad")
            return ActorIdentidad;
        return nombreResuelto;
    }

    /// <summary>Los actores de sistema no tienen compañía. El resto conserva la que ya se resolvió.</summary>
    public static string? CompaniaActor(string campo, Guid? createdBy, string? companiaResuelta)
    {
        if (createdBy is null && (campo == "consulta_runt" || campo == "identidad"))
            return null;
        return companiaResuelta;
    }

    /// <summary>HU #15253 — el rol con el que se hizo el cambio, si el evento lo guardó.</summary>
    private static string? LeerRol(JsonElement root) =>
        EsFraseCortaSegura(ReadString(root, "actorRol"), out var rol) ? rol : null;

    private static bool TryReadDatoModificado(
        string? payload,
        out string etiqueta,
        out string campo,
        out string anterior,
        out string nuevo)
    {
        etiqueta = "";
        campo = "";
        anterior = "";
        nuevo = "";
        var document = OpenObject(payload);
        if (document is null)
            return false;

        using (document)
        {
            var root = document.RootElement;
            etiqueta = ReadString(root, "etiqueta");
            campo = ReadString(root, "campo");
            anterior = ReadString(root, "anterior");
            nuevo = ReadString(root, "nuevo");
        }

        return true;
    }

    private static JsonDocument? OpenObject(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return null;

        try
        {
            var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return null;
            }

            return doc;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const string TipoDocumentoCargadoAdmin = "documento_cargado_admin";

    /// <summary>
    /// Bug #14604 — adjunto nuevo y el que estaba antes, para abrirlos desde la línea de tiempo. El anterior
    /// sale de <c>replacedAttachmentIds</c> (lo que se veía en la casilla); en eventos viejos, de
    /// <c>previousAttachmentIds</c>. Sin <c>attachmentId</c> válido no hay bloque.
    /// </summary>
    private static DocumentoActualizadoLectura? DocumentoActualizado(JsonElement root)
    {
        if (!root.TryGetProperty("attachmentId", out var idEl)
            || idEl.ValueKind != JsonValueKind.String
            || !idEl.TryGetGuid(out var attachmentId))
            return null;

        var tipoDoc = ReadString(root, "tipo") ?? "";
        var archivo = EsFraseCortaSegura(ReadString(root, "filename"), out var seguro) ? seguro : "";

        Guid? anteriorId = PrimerGuid(root, "replacedAttachmentIds") ?? PrimerGuid(root, "previousAttachmentIds");
        string? anteriorNombre = null;
        if (anteriorId is not null
            && root.TryGetProperty("previousFilenames", out var nombres)
            && nombres.ValueKind == JsonValueKind.Array)
        {
            var primero = nombres.EnumerateArray().FirstOrDefault();
            if (primero.ValueKind == JsonValueKind.String && EsFraseCortaSegura(primero.GetString(), out var n))
                anteriorNombre = n;
        }

        return new DocumentoActualizadoLectura(tipoDoc, attachmentId, archivo, anteriorId, anteriorNombre);
    }

    /// <summary>
    /// HU #15252 — sin rol Super Admin no sale el id ni el nombre del anterior; si el propio documento cargado ya es una
    /// versión anterior, el bloque conserva el tipo (la línea sigue diciendo qué documento cambió) sin archivo. Con rol, cada id dice si se abre por los endpoints de versiones.
    /// </summary>
    private static DocumentoActualizadoLectura? Filtrar(
        DocumentoActualizadoLectura? documento, OcultacionDocumentos? ocultacion)
    {
        if (documento is null || ocultacion is null)
            return documento;
        if (!ocultacion.PuedeVer)
        {
            var visible = documento with { AnteriorAttachmentId = null, AnteriorFilename = null };
            return documento.AttachmentId is { } nuevo && ocultacion.Oculta(nuevo)
                ? visible with { AttachmentId = null, Filename = "" }
                : visible;
        }

        return documento with
        {
            EsVersion = documento.AttachmentId is { } actual && ocultacion.EsVersion(actual),
            AnteriorEsVersion = documento.AnteriorAttachmentId is { } anterior && ocultacion.EsVersion(anterior),
        };
    }

    private static Guid? PrimerGuid(JsonElement root, string propiedad)
    {
        if (!root.TryGetProperty(propiedad, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.String && el.TryGetGuid(out var g))
                return g;
        }
        return null;
    }

    /// <summary>
    /// Bug #14604 — la línea de Modificaciones debe decir QUÉ se cargó y EN QUÉ ESTADO estaba el trámite, no solo
    /// la observación: «archivo.pdf · Reemplaza a: anterior.pdf · Estado del trámite: Entregado · Observación: …».
    /// </summary>
    private static string DetalleDocumentoCargadoAdmin(
        JsonElement root, string observacion, OcultacionDocumentos? ocultacion)
    {
        var partes = new List<string>(4);
        var archivo = ReadString(root, "filename");
        // HU #15252 — el que hoy es versión anterior (cambios sucesivos) tampoco se nombra.
        if (EsFraseCortaSegura(archivo, out var archivoSeguro)
            && (ocultacion is null || ocultacion.Nombre(archivoSeguro) is not null))
            partes.Add(archivoSeguro);
        if (ocultacion?.PuedeVer != false
            && root.TryGetProperty("previousFilenames", out var previos) && previos.ValueKind == JsonValueKind.Array)
        {
            var anteriores = previos.EnumerateArray()
                .Where(p => p.ValueKind == JsonValueKind.String)
                .Select(p => EsFraseCortaSegura(p.GetString(), out var seguro) ? seguro : null)
                .Where(s => s is not null)
                .ToList();
            if (anteriores.Count > 0)
                partes.Add($"Reemplaza a: {string.Join(", ", anteriores)}");
        }
        var estado = ReadString(root, "estado");
        if (!string.IsNullOrWhiteSpace(estado))
            partes.Add($"Estado del trámite: {char.ToUpperInvariant(estado[0])}{estado[1..].Replace('_', ' ')}");
        partes.Add($"Observación: {observacion}");
        return string.Join(" · ", partes);
    }

    private static string? FraseSegura(JsonElement root)
    {
        foreach (var key in FraseKeys)
        {
            if (!root.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.String)
                continue;
            if (EsFraseCortaSegura(el.GetString(), out var frase))
                return frase;
        }

        return null;
    }

    private static string? AnteriorLegible(JsonElement root)
    {
        // HU #14949 — la observación del FUR guarda su valor previo en «observacion_anterior».
        if ((!root.TryGetProperty("anterior", out var el) || el.ValueKind != JsonValueKind.String)
            && (!root.TryGetProperty("observacion_anterior", out el) || el.ValueKind != JsonValueKind.String))
            return null;
        return EsFraseCortaSegura(el.GetString(), out var previo) ? previo : null;
    }

    private static bool EsFraseCortaSegura(string? text, out string frase)
    {
        frase = "";
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim();
        if (trimmed.Length > MaxFrase)
            return false;
        if (trimmed.Contains('@'))
            return false;
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            return false;
        if (Guid.TryParse(trimmed, out _))
            return false;
        if (trimmed.Contains("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;

        frase = trimmed;
        return true;
    }

    private static string ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? ""
            : "";
}
