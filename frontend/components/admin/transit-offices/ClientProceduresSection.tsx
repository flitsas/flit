"use client";

import { resolverVisorUrl } from "@/lib/documents/visor-url";
import { buttonClass } from "@flit/ui/Button";
import { DIALOGO_PANEL_CLS, DIALOGO_TITULO_CLS, DIALOGO_VELO_CLS, FranjaDialogo } from "@/components/admin/dialogo-propio";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { tramitesClient } from "@/lib/api/tramites-client";
import {
  adjuntarOtLicenciaTransito,
  approveOtClientProcedure,
  approveOtRevocationRequest,
  fetchActiveOtRevocationRequestDetail,
  fetchOtAttachmentPreviewUrl,
  fetchOtBandejaFilterFields,
  fetchOtBandejaHealth,
  fetchOtClientProcedure,
  fetchOtProfile,
  generarOtConsolidadoMaestro,
  entregarOtConsolidado,
  rejectOtClientProcedure,
  rejectOtRevocationRequest,
  searchOtBandejaCounters,
  searchOtBandejaFamiliaCounts,
  searchOtClientProcedures,
} from "@/lib/api/admin-ot";
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";
import { familiaUsaEstado } from "@/lib/tramites/panelesEstado";
import {
  campoOcr,
  compararIdentificador,
  cotejarVehiculo,
  normalizarIdentificador,
  TEXTO_LT_LECTURA_DIFICIL,
  TEXTO_LT_NO_PARECE,
  TEXTO_LT_OTRO_VEHICULO,
  TEXTO_LT_PARECE,
  type CotejoCampo,
  type CotejoResultado,
  type CotejoVehiculo,
} from "@/lib/tramites/cotejo-licencia";
import { CotejoDifiere, CotejoSalvoUnCaracter } from "@/components/shared/CotejoLicencia";
import { FamiliaTabs, type TotalesFamilia } from "@/components/operacion/FamiliaTabs";
import type {
  OtActiveRevocationRequestDetail,
  OtBandejaCounters,
  OtBandejaHealth,
  OtClientProcedure,
  OtClientProceduresParams,
  OtProfile,
  RejectionReason,
} from "@/lib/api/types-ot";
import { fetchRejectionReasons } from "@/lib/api/ot-metrics";
import {
  candidatosDeRespuesta,
  formaFirmaLabel,
  type MandatarioCandidato,
} from "@/lib/plataforma/mandatario-candidatos";
import { ApiError } from "@/lib/api/types";
import { OT_SIN_ALCANCE_TEXTO, esFueraDeAlcanceOt } from "./ot-fuera-de-alcance";
import { getToken } from "@/lib/api/client";
import { COPY } from "@/lib/copy/copy-catalog";
import { downloadFile } from "@/lib/api/download";
import { canDescargarConsolidadosMasivo, decodeJwtPayload, isSuperAdmin } from "@/lib/auth/jwt";
import { claveEstable, useSeleccionLote } from "@/hooks/useSeleccionLote";
import { BarraSeleccionLote } from "@/components/operacion/BarraSeleccionLote";
import { BotonDescargaMaestrosOt } from "./BotonDescargaMaestrosOt";
import { BotonCargarLicencias } from "@/components/operacion/BotonCargarLicencias";
import type { TramiteLicencia } from "@/lib/tramites/carga-documentos/licencias";
import { DocumentPreviewModal } from "@/components/shared/DocumentPreviewModal";
import { AvisoDocumentoFinal } from "@/components/shared/AvisoDocumentoFinal";
import { AvisoFalloRegeneracion } from "@/components/shared/AvisoFalloRegeneracion";
import {
  detectarFalloRegeneracion,
  type FalloRegeneracionConsolidado,
} from "@/lib/tramites/fallo-regeneracion-consolidado";
import { AvisoMaestroRadicado } from "@/components/shared/AvisoMaestroRadicado";
import { esDocumentoDefinitivo } from "@/lib/tramites/consolidado-entrega";
import {
  nombreConsolidadoRespaldo,
  conservarCamposConsolidadoOt,
  esEntregaRadicadaFija,
  mensajeEntregaOtFallida,
  resolverFuenteMaestroOt,
} from "@/lib/tramites/consolidado-entrega-ot";
import { Icono } from "@flit/ui/Icono";
import { Tooltip } from "@flit/ui/Tooltip";
import { LtPdfDropzone } from "./LtPdfDropzone";
import { ClientProceduresTable } from "./ClientProceduresTable";
import { useColumnWidths } from "@/components/atom/ColumnResizeHandle";
import {
  ClientProcedureDetailModal,
  type OtDetalleSeccionId,
} from "./ClientProcedureDetailModal";
import {
  assignPlateToProcedure,
  releaseProcedurePlate,
  updateProcedurePlate,
} from "@/lib/api/admin-plate-ranges";
import { OT_INPUT_CLS } from "./ot-form-styles";
import { plateUpdateRemainingLabel } from "./ot-utils";
import {
  OtBandejaCountersStrip,
  contadorDeEstado,
  estadoDeContador,
  revocatoriaActivaDeContador,
  tarjetasDeFamilia,
  ATAJOS_OT,
  contadorDeAtajoOt,
  type AtajoOt,
  type OtCounterKey,
} from "./OtBandejaCounters";
import { BusquedaRapidaAcordeon } from "@/components/operacion/BusquedaRapidaAcordeon";
import { AvisoHayCambios } from "@/components/operacion/AvisoHayCambios";
import { useSondeoDeConteos } from "@/hooks/useSondeoDeConteos";
import { ColumnSelector } from "@/components/atom/ColumnSelector";
import { useUiPreferences } from "@/hooks/useUiPreferences";
import {
  TramitesFiltrosBar,
  TramitesFiltrosChips,
  rangoDePeriodo,
  type RangoSobre,
} from "@/components/operacion/TramitesFiltrosBar";
import { controlClaroCls } from "@/components/operacion/tramites-control-styles";
import type { QueryCondition, QueryField } from "@/lib/api/queries";
import {
  OT_PROCEDURES_COLUMNS,
  DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS,
  OT_TODOS_Y_MATRICULAS_KEYS,
  applyOtTodosYMatriculasColumns,
  otSelectableColumns,
} from "@/lib/admin/ot-procedures-columns";
import {
  otProceduresExportFields,
  nombreArchivoBandejaOt,
} from "@/lib/admin/ot-procedures-export";
import { buildWorkbook, type DataColumn } from "@/components/consultas/columns";
import { download, EXPORT_BATCH_SIZE, exportarPorLotes } from "@/components/consultas/export";
import { selloDeArchivo } from "@/components/operacion/tramites-export";
import { XLSX_MIME } from "@/lib/xlsx";
import { estadoPlacaOt, grupoPlacaPideDigito, resolverGrupoPlaca } from "@/lib/tramites/plate-format";
import { PlacaOtField } from "./PlacaOtField";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { PedirDevolverEstadoModal } from "./PedirDevolverEstadoModal";
import { DecidirDevolucionEstadoModal } from "./DecidirDevolucionEstadoModal";

// Bug #13055 — tamaño inicial; el usuario lo cambia con «Filas por página».

/**
 * Tamaño de página del recorrido del export: el tope DURO del endpoint
 * (`ListOtClientProceduresHandler.MaxPageSize`). Pedir más no trae más, así que subirlo solo haría
 * que el servidor devolviera menos de lo pedido y el recorrido diera vueltas de más.
 */
const EXPORT_PAGE_SIZE = 100;

/**
 * Estados que el organismo puede filtrar en su bandeja (HU #11946).
 *
 * Es el espejo en frontend de `TramiteEstado.RecibidosPorOrganismo` (backend, HU #11945): el
 * organismo solo ve trámites que ya le fueron entregados, así que `borrador`, `preparado` y
 * `anulado` no tienen sitio aquí. El backend es quien manda —la lista sale vacía aunque se pida
 * un estado de fuera—; esta constante existe para que el desplegable y la precarga desde la URL
 * no puedan discrepar entre sí.
 */
// ADR-0059 — los estados se nombran como son (decisión del PO: sin sufijo «OT»), y la cola de
// placa entra como dos estados reales.
const FILTROS_ESTADO_OT = [
  { value: "preasignacion", label: "Preasignación" },
  { value: "asignado", label: "Asignado" },
  { value: "entregado", label: "Entregado" },
  { value: "aprobado", label: "Aprobado" },
  { value: "rechazado", label: "Rechazado" },
  // HU #12166/#12168 (Feature #12156) — a diferencia de Anulado, Revocado SÍ entra en
  // TramiteEstado.RecibidosPorOrganismo (el OT revocó su propia aprobación; ver el comentario en
  // esa constante en el backend), así que también puede filtrarse aquí.
  { value: "revocado", label: "Revocado" },
] as const;

/** La bandeja abre por la cola de decisión: es el trabajo que el organismo tiene pendiente. */
const ESTADO_POR_DEFECTO = "entregado";

function esEstadoDeBandeja(valor: string): boolean {
  return FILTROS_ESTADO_OT.some((f) => f.value === valor);
}

/** Extrae el motivo de fallo al asignar placa (ProblemDetails.detail o fallback legible). */
export function readAssignPlateError(
  err: unknown,
  fallback = "No se pudo asignar la placa.",
): string {
  if (err instanceof ApiError) {
    const body = err.body as { detail?: unknown; title?: unknown } | null | undefined;
    if (typeof body?.detail === "string" && body.detail.trim()) return body.detail.trim();
    if (typeof body?.title === "string" && body.title.trim() && body.title !== "Conflict") {
      return body.title.trim();
    }
    // apiFetch (422 ProblemDetails, o cualquier no-ok) ya prioriza detail/title/error en message
    // y nunca filtra la ruta interna (Bug #11626) — se puede usar tal cual.
    if (err.message) return err.message;
  }
  if (err instanceof Error && err.message && err.message !== "Validación fallida") {
    // Errores técnicos de red/fetch no ayudan al operador OT.
    if (!/^(network|failed to fetch|load failed|aborted?)$/i.test(err.message.trim())) {
      return err.message;
    }
  }
  return fallback;
}

/**
 * HU #12577 (Feature #12565) — motivo legible de un error al decidir (aprobar/rechazar) una
 * solicitud de revocatoria. Los 404 ("Trámite no encontrado" / "No hay una solicitud de
 * revocatoria activa para este trámite") ya llegan en español y accionables vía `err.message`
 * (mismo `friendlyErrorMessage` de `apiFetch`); solo los códigos crípticos del 409/403 necesitan
 * traducción aquí.
 */
export function readDecideRevocationError(err: unknown): string {
  if (err instanceof ApiError) {
    const code = (err.body as { error?: string } | null | undefined)?.error;
    if (code === "INVALID_STATE") {
      return "El trámite ya no está en estado Aprobado: puede que ya se haya decidido o que otra acción lo haya cambiado. Actualiza la bandeja.";
    }
    if (code === "QUIPUX_READONLY") {
      return "Este organismo opera en modo de solo lectura (Quipux): no se pueden decidir revocatorias desde FLIT.";
    }
    if (err.message) return err.message;
  }
  return "No se pudo procesar la decisión de revocatoria.";
}

/**
 * Vista tenant admin — trámites de clientes OT (HU #10220).
 *
 * `transitOfficeId` (ruta /admin/transit-offices/[id]) scope-a la consulta para el
 * SuperAdmin: sin él, el backend resuelve el OT desde el tenant del token, que para
 * SuperAdmin no tiene perfil OT y la lista queda vacía (los trámites `entregado`
 * "desaparecen"). Para ot_admin el backend ignora el override (seguridad) y sigue
 * resolviendo por su propio tenant.
 */

/**
 * HU #11996 — mensaje del OCR de la Licencia de Tránsito para el toast del OT.
 *
 * El análisis NUNCA bloquea el adjunto: aquí solo se traduce el resultado a algo accionable. Tres
 * desenlaces posibles y ninguno impide que la LT quede guardada:
 *  - `ocr` en null  → no se pudo analizar (proveedor caído, sin key, archivo >10 MB) ⇒ silencio: el
 *                     OT no puede hacer nada al respecto y un aviso ahí solo sería ruido.
 *  - `es_valido` false → el archivo no parece una licencia (típicamente un recibo de derechos).
 *  - placa/VIN leídos  → se devuelven para que el OT coteje de un vistazo contra el trámite.
 */
type LtOcrEstado =
  | { fase: "analizando" }
  | { fase: "listo"; data: Record<string, unknown>; valido: boolean; motivo: string }
  | { fase: "sin_analisis"; nota: string };

/**
 * HU #12042 — traduce la respuesta del OCR a lo que el OT necesita ver ANTES de decidir.
 *
 * El defecto que corrige: antes esto se calculaba DESPUÉS de aprobar y se mostraba en un toast
 * efímero, así que el OT decidía a ciegas y se enteraba cuando ya no podía hacer nada. Ahora el
 * análisis ocurre al seleccionar el archivo y el resultado vive dentro de la modal hasta que el
 * usuario decide.
 *
 * Sigue sin bloquear nada: `sin_analisis` (proveedor caído, archivo >10 MB) informa y deja seguir.
 */
function evaluarLtOcr(data: Record<string, unknown> | null | undefined): LtOcrEstado {
  if (!data) {
    return {
      fase: "sin_analisis",
      nota: "No se pudo verificar el documento automáticamente. Puedes continuar igual.",
    };
  }
  const valido = data.es_valido !== false;
  const motivo = campoOcr(data, "observaciones");
  return { fase: "listo", data, valido, motivo };
}

// HU #15067 — la lógica del cotejo vive en `lib/tramites/cotejo-licencia` (la usa también la revisión en bloque).
export { normalizarIdentificador, compararIdentificador, cotejarVehiculo };
export type { CotejoResultado, CotejoCampo, CotejoVehiculo };

/** Los campos con los que el OT coteja la licencia contra el trámite de un vistazo. */
const LT_OCR_CAMPOS: ReadonlyArray<{ label: string; clave: string }> = [
  { label: "Placa", clave: "vehiculo_placa" },
  { label: "VIN", clave: "vehiculo_vin" },
  { label: "Vehículo", clave: "vehiculo_marca" },
  { label: "Propietario", clave: "propietario_nombre" },
  { label: "Organismo", clave: "organismo_transito" },
  { label: "Expedición", clave: "fecha_expedicion" },
];

/** Panel del veredicto dentro de la modal. Informa; nunca deshabilita el botón de confirmar. */
function LtOcrPanel({
  estado,
  tramite,
}: {
  estado: LtOcrEstado | null;
  tramite: { vin?: string | null; placa?: string | null } | null;
}) {
  if (!estado) return null;

  if (estado.fase === "analizando") {
    return (
      <p className="mt-3 rounded-xl border px-3 py-2 text-xs opacity-70">
        Verificando la Licencia de Tránsito…
      </p>
    );
  }

  if (estado.fase === "sin_analisis") {
    return (
      <p className="mt-3 rounded-xl border px-3 py-2 text-xs opacity-70">{estado.nota}</p>
    );
  }

  const campos = LT_OCR_CAMPOS.map((c) => ({ ...c, valor: campoOcr(estado.data, c.clave) })).filter(
    (c) => c.valor !== "",
  );
  const cotejo = cotejarVehiculo(estado.data, tramite);
  // Una licencia de otro vehículo es tan grave como un documento equivocado: manda el rojo.
  const tono = !estado.valido
    ? { borde: "var(--destructive)", texto: "var(--destructive)", titulo: TEXTO_LT_NO_PARECE }
    : cotejo.difiere
      ? { borde: "var(--destructive)", texto: "var(--destructive)", titulo: TEXTO_LT_OTRO_VEHICULO }
      : { borde: "var(--badge-success-border)", texto: "var(--flit-success-ink)", titulo: TEXTO_LT_PARECE };

  return (
    <div className="mt-3 rounded-xl border px-3 py-2" style={{ borderColor: tono.borde }}>
      <p className="text-xs font-semibold" style={{ color: tono.texto }}>
        {tono.titulo}
      </p>
      {!estado.valido && estado.motivo && (
        <p className="mt-1 text-[11px] opacity-80">{estado.motivo.slice(0, 220)}</p>
      )}
      <CotejoDifiere cotejo={cotejo} />
      <CotejoSalvoUnCaracter cotejo={cotejo} />
      {campoOcr(estado.data, "legibilidad") !== "" &&
        campoOcr(estado.data, "legibilidad") !== "buena" && (
          <p className="mt-1 text-[11px] font-medium" style={{ color: "var(--badge-warning-fg)" }}>
            {TEXTO_LT_LECTURA_DIFICIL}
          </p>
        )}
      {campos.length > 0 && (
        <dl className="mt-2 grid grid-cols-2 gap-x-3 gap-y-1">
          {campos.map((c) => (
            <div key={c.clave} className="flex min-w-0 items-baseline gap-1 text-[11px]">
              <dt className="shrink-0 opacity-60">{c.label}:</dt>
              <dd className="min-w-0 break-words font-medium">{c.valor}</dd>
            </div>
          ))}
        </dl>
      )}
      <p className="mt-2 text-[11px] opacity-60">
        Esta verificación es informativa: puedes continuar en cualquier caso.
      </p>
    </div>
  );
}

/** HU #14948 — el backend rechaza lo que no es PDF con 400 `invalid_mime`; se muestra su mensaje. */
function mensajeInvalidMime(err: unknown): string | null {
  if (!(err instanceof ApiError) || err.status !== 400) return null;
  const body = err.body as { error?: string; message?: string } | undefined;
  if (body?.error !== "invalid_mime") return null;
  return body.message?.trim() || "La Licencia de Tránsito debe ser un archivo PDF.";
}

const OT_COLUMN_KEYS: readonly string[] = OT_PROCEDURES_COLUMNS.map((c) => c.key);

export function ClientProceduresSection({ transitOfficeId }: { transitOfficeId?: string }) {
  const { show } = useToast();
  const [status, setStatus] = useState<UiStatus>("loading");
  const [rows, setRows] = useState<OtClientProcedure[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const { page, setPage, pageSize, setPageSize } = usePaginacion("transit-offices.ClientProceduresSection");
  // N 03 — `entregado` reemplaza a pending_ot como estado en cola de decisión OT.
  const [statusFilter, setStatusFilter] = useState(ESTADO_POR_DEFECTO);
  /** Sub-estado de placa; lo fijan las tarjetas de la cabecera, no el panel de búsqueda. */
  /**
   * Pedido del usuario (2026-09-16) — filtro de la tarjeta "Solicitudes de revocatoria", igual
   */
  const [hasActiveRevocationRequestFilter, setHasActiveRevocationRequestFilter] = useState(false);
  const [counters, setCounters] = useState<OtBandejaCounters | null>(null);
  const [familiaTotales, setFamiliaTotales] = useState<TotalesFamilia | null>(null);
  const [contadorActivo, setContadorActivo] = useState<OtCounterKey | "">("");
  /** Epic #12686 (HU #12804) — pestaña de familia; vacío = Todos. */
  const [familia, setFamilia] = useState<"" | ProcedureFamily>("");
  /** Epic #12686 (HU #12807) — atajo de la búsqueda rápida; vacío = ninguno. */
  const [atajoOt, setAtajoOt] = useState<"" | AtajoOt>("");
  /** Epic #12686 (HU #12808) — el sondeo vio un conteo distinto al de la tabla. */
  const [hayCambios, setHayCambios] = useState(false);
  const [sortBy, setSortBy] = useState("createdAt");
  const [sortDir, setSortDir] = useState<"asc" | "desc">("desc");

  // ── Filtros con la gramática de Consultas (HU #12218) ───────────────────────────────────────
  //
  // Sustituyen a los siete campos sueltos del antiguo formulario «Búsqueda avanzada». Se conserva
  // la separación borrador/aplicado: el panel se edita sin que la bandeja se mueva, y solo
  // «Aplicar» la recarga. En tiempo real, cada tecla serían dos llamadas (bandeja y contadores).
  const [queryFields, setQueryFields] = useState<QueryField[]>([]);
  const [fieldsError, setFieldsError] = useState(false);
  const [fieldsKey, setFieldsKey] = useState(0);
  const [draftCondiciones, setDraftCondiciones] = useState<QueryCondition[]>([]);
  const [appliedCondiciones, setAppliedCondiciones] = useState<QueryCondition[]>([]);
  /** HU #14969 — aviso de que se quitó un filtro de Empresa fuera del alcance (role="status"). */
  const [avisoEmpresaQuitada, setAvisoEmpresaQuitada] = useState(false);
  const [fieldsCargados, setFieldsCargados] = useState(false);
  const appliedRef = useRef<QueryCondition[]>([]);
  useEffect(() => {
    appliedRef.current = appliedCondiciones;
  }, [appliedCondiciones]);

  const [search, setSearch] = useState("");
  const [busquedaAplicada, setBusquedaAplicada] = useState("");

  const [rangoSobre, setRangoSobre] = useState<RangoSobre>("created");
  const [periodo, setPeriodo] = useState<string>("Sin periodo");
  const [rangoPropioDesde, setRangoPropioDesde] = useState("");
  const [rangoPropioHasta, setRangoPropioHasta] = useState("");
  const [appliedCreatedFrom, setAppliedCreatedFrom] = useState("");
  const [appliedCreatedTo, setAppliedCreatedTo] = useState("");
  const [appliedUpdatedFrom, setAppliedUpdatedFrom] = useState("");
  const [appliedUpdatedTo, setAppliedUpdatedTo] = useState("");

  // Selector de columnas (HU #12218 AC7). El scope `ot.procedures.columns` ya existía sin usarse.
  // Degrada con elegancia: si la preferencia no carga o falla al guardar, la tabla sigue con todas
  // las columnas y el usuario no se queda sin bandeja.
  const {
    visible: visibleColumns,
    saving: savingColumns,
    setVisible: setVisibleColumns,
    order: columnOrder,
    setOrder: setColumnOrder,
    reset: resetColumns,
    widths: savedWidths,
    setWidth: setSavedWidth,
    resetWidth: resetSavedWidth,
  } = useUiPreferences("ot.procedures.columns", DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS, {
    catalog: OT_PROCEDURES_COLUMNS.map((c) => c.key),
  });
  // HU #14741 — anchos que el usuario fijó arrastrando el borde de la cabecera.
  const columnWidths = useColumnWidths(savedWidths, OT_COLUMN_KEYS, setSavedWidth, resetSavedWidth);

  // HU #14744 — «Dígito de placa» solo en «Todos» y «Matrículas»; derivado, la preferencia
  // guardada no se toca (al volver a la pestaña reaparece).
  const esMatriculaTab = familia === "" || familia === "MATRICULAS";
  const columnasEfectivas = useMemo(
    () => applyOtTodosYMatriculasColumns(visibleColumns, esMatriculaTab),
    [visibleColumns, esMatriculaTab],
  );

  /** ¿La selección de columnas se apartó del default? Es lo que marca el control en azul. */
  const columnasPersonalizadas = useMemo(() => {
    const actual = [...visibleColumns].sort();
    const base = [...DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS].sort();
    return actual.length !== base.length || actual.some((k, i) => k !== base[i]);
  }, [visibleColumns]);

  // Export (HU #12220).
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);
  const [exportNotice, setExportNotice] = useState<string | null>(null);
  const [approveTarget, setApproveTarget] = useState<OtClientProcedure | null>(null);
  const [rejectTarget, setRejectTarget] = useState<OtClientProcedure | null>(null);
  // ADR-0036 §D9 (HU #10916) — cuando la aprobación devuelve 409 mandatario_requerido, se elige el
  // mandatario que firma el mandato y se reintenta la aprobación con él.
  const [mandatarioTarget, setMandatarioTarget] = useState<OtClientProcedure | null>(null);
  const [mandatarioOptions, setMandatarioOptions] = useState<MandatarioCandidato[]>([]);
  const [mandatarioChoice, setMandatarioChoice] = useState("");
  // Feature #10587 — asignar placa (preasignado) / revocar preasignación.
  // HU #12852 (Feature #12846) — el modal ya no ofrece modo en-rango/fuera-de-rango: un único
  // campo de placa libre; el payload siempre equivale a outOfRange=true (lo fija admin-plate-ranges.ts).
  const [assignTarget, setAssignTarget] = useState<OtClientProcedure | null>(null);
  const [plateInput, setPlateInput] = useState("");
  const [revokeTarget, setRevokeTarget] = useState<OtClientProcedure | null>(null);
  const [revokePlateReason, setRevokePlateReason] = useState("");
  // HU #12577 (Feature #12565) — decidir (aprobar/rechazar) la solicitud de revocatoria ACTIVA del
  // trámite. Desde la HU #12581 (Feature #12566) es la única vía del OT a Revocado: la revocación
  // unilateral de HU #12166 ya no se ofrece. `revokeTarget` de arriba es otra cosa: la
  // preasignación de placa (HU #10655).
  const [decideRevocationTarget, setDecideRevocationTarget] = useState<OtClientProcedure | null>(null);
  const [decideRevocationMode, setDecideRevocationMode] = useState<"approve" | "reject">("approve");
  const [decideRevocationReason, setDecideRevocationReason] = useState("");
  // AC2 — motivo obligatorio al rechazar: se bloquea en cliente sin llamar al backend.
  const [decideRevocationFieldError, setDecideRevocationFieldError] = useState<string | null>(null);
  // Feature #12565 — motivo + documento de soporte que cargó el gestor al solicitar, para que el OT
  // los vea ANTES de decidir (hasta ahora el modal no mostraba ninguno de los dos).
  const [decideRevocationDetail, setDecideRevocationDetail] =
    useState<OtActiveRevocationRequestDetail | null>(null);
  const [decideRevocationDetailLoading, setDecideRevocationDetailLoading] = useState(false);
  // HU #15124 — pedir devolver estado (organismo).
  const [pedirDevolucionTarget, setPedirDevolucionTarget] = useState<OtClientProcedure | null>(null);
  // HU #15125 — decidir devolución de estado (super admin).
  const [decidirDevolucionTarget, setDecidirDevolucionTarget] = useState<OtClientProcedure | null>(null);

  // HU #12167 — corregir la placa dentro de la ventana de 1 hora.
  const [updatePlateTarget, setUpdatePlateTarget] = useState<OtClientProcedure | null>(null);
  const [updatePlateInput, setUpdatePlateInput] = useState("");
  // HU #12168 — contador EN VIVO del tiempo restante dentro del modal (a pedido explícito): un
  // tick por segundo mientras el modal está abierto, nada más (no corre en segundo plano sin
  // necesidad ni sigue vivo tras cerrar el modal).
  const [, setPlateCountdownTick] = useState(0);
  useEffect(() => {
    if (!updatePlateTarget) return;
    const id = setInterval(() => setPlateCountdownTick((t) => t + 1), 1000);
    return () => clearInterval(id);
  }, [updatePlateTarget]);
  const plateWindowJustExpired =
    !!updatePlateTarget?.plateAssignedAt &&
    plateUpdateRemainingLabel(updatePlateTarget.plateAssignedAt) === "00:00";
  const [rejectReason, setRejectReason] = useState("");
  // Causales del catálogo para el modal de rechazo. Se cargan según la familia del trámite: las
  // causales no son intercambiables entre matrícula y traspaso.
  const [rejectReasonCatalog, setRejectReasonCatalog] = useState<RejectionReason[]>([]);
  const [rejectReasonIds, setRejectReasonIds] = useState<string[]>([]);
  const [rejectCatalogError, setRejectCatalogError] = useState<string | null>(null);
  /** Trámite cuya carga de causales es la vigente; descarta respuestas de aperturas anteriores. */
  const rejectCatalogRequestRef = useRef<string | null>(null);
  // Licencia de Tránsito opcional al aprobar; también adjuntable después (fila aprobada).
  const [ltFile, setLtFile] = useState<File | null>(null);
  // HU #12042 — veredicto del OCR de la LT, calculado al SELECCIONAR el archivo para que el OT lo
  // vea antes de decidir. Vive mientras la modal esté abierta; nunca deshabilita el confirmar.
  const [ltOcr, setLtOcr] = useState<LtOcrEstado | null>(null);

  /**
   * Selección del archivo de la LT: se guarda y se manda a analizar de inmediato, igual que hace el
   * wizard del gestor. El `await` no bloquea al usuario —puede confirmar mientras tanto— y el
   * resultado se guarda para enviarlo con la aprobación, de modo que lo registrado sea lo mostrado.
   */
  const seleccionarLt = useCallback(async (file: File | null) => {
    setLtFile(file);
    setLtOcr(file ? { fase: "analizando" } : null);
    if (!file) return;
    try {
      const res = await tramitesClient.analyzeDocument("tarjeta_propiedad", file);
      setLtOcr(evaluarLtOcr(res?.data));
    } catch {
      // Proveedor caído, archivo > 10 MB o tipo no soportado: se informa y se sigue.
      setLtOcr(evaluarLtOcr(null));
    }
  }, []);
  const [ltTarget, setLtTarget] = useState<OtClientProcedure | null>(null);
  useBloqueoScroll(
    Boolean(
      approveTarget ||
        mandatarioTarget ||
        assignTarget ||
        revokeTarget ||
        decideRevocationTarget ||
        updatePlateTarget ||
        rejectTarget ||
        ltTarget,
    ),
  );
  const [consolidadoActingId, setConsolidadoActingId] = useState<string | null>(null);
  const [acting, setActing] = useState(false);
  const [profile, setProfile] = useState<OtProfile | null>(null);
  // HU #10705 — panel de documentos del expediente
  // Sección con la que abre el modal de detalle: la bandeja tiene dos entradas al mismo trámite
  // («ver detalle» y «ver documentos») y las dos llevan al mismo modal.
  const [detailSection, setDetailSection] = useState<OtDetalleSeccionId>("vehiculo");
  /** HU #14157 — panel de tracking al abrir el detalle (p. ej. clic en Estado → timeline). */
  const [detailInitialPanel, setDetailInitialPanel] = useState<"timeline" | null>(null);
  /** Ola muro-gestor (A-23) — `&hilo=` del correo: pestaña de mensajes con la que abre el detalle. */
  const [detailInitialHilo, setDetailInitialHilo] = useState<string | null>(null);
  // Panel lateral derecho — detalle del trámite
  const [detailProcedure, setDetailProcedure] = useState<OtClientProcedure | null>(null);
  /**
   * HU #14968 — un 403 OT_PROCEDURE_OUT_OF_SCOPE en una acción se avisa con toast y el mismo texto
   * de la pantalla «Sin alcance». Se cierran el modal de la acción y el detalle: la acción ya no es
   * posible, y el toast (z-100) quedaría tapado por el fondo del modal (z-1200) y no se leería.
   * La bandeja queda como estaba (contexto conservado). Devuelve true si lo atendió.
   */
  const avisarSinAlcance = (err: unknown): boolean => {
    if (!esFueraDeAlcanceOt(err)) return false;
    setApproveTarget(null);
    setMandatarioTarget(null);
    setAssignTarget(null);
    setRevokeTarget(null);
    setDecideRevocationTarget(null);
    setUpdatePlateTarget(null);
    setRejectTarget(null);
    setLtTarget(null);
    setDetailProcedure(null);
    show(OT_SIN_ALCANCE_TEXTO, "error");
    return true;
  };
  // Previsualización inline del consolidado (sin forzar descarga).
  const [preview, setPreview] = useState<{
    open: boolean;
    title: string;
    mimetype: string | null;
    url: string | null;
    loading: boolean;
    error: string | null;
    download: { procId: string; attId: string; filename: string } | null;
    /** Bug #14912 — URL propia del API para el PDF del consolidado (preview-url `visorUrl`). */
    visorUrl?: string | null;
    /** HU #12787 (AC3) — el consolidado abierto es el definitivo del trámite (estado final). */
    definitivo?: boolean;
    /** HU #12787 (AC2) — el consolidado abierto es el maestro radicado en Quipux (fecha ISO). */
    radicadoEn?: string | null;
    /**
     * HU #12799 (AC3) — la regeneración del maestro falló y se sirvió el anterior; `generadoEn` es
     * la fecha de ese PDF conservado (vigencia de la fila).
     */
    fallo?: { detalle: FalloRegeneracionConsolidado; generadoEn: string | null } | null;
  }>({ open: false, title: "Consolidado", mimetype: null, url: null, loading: false, error: null, download: null });
  // Diagnóstico de bandeja (R09): entregados hacia el OT que no aparecen por falta de grant.
  const [health, setHealth] = useState<OtBandejaHealth | null>(null);

  /**
   * Objeto estable, y NO un literal en el cuerpo del render.
   *
   * `scope` viaja como prop al modal de detalle y de ahí a los efectos que traen el trámite y su
   * expediente. Creado en cada render, cambiaba de identidad con CADA pulsación de tecla en los
   * diálogos de rechazo o de placa —que viven en este mismo componente—, así que el detalle de
   * detrás recargaba y replegaba sus acordeones a cada letra: eso era el salto que se veía.
   */
  const scope = useMemo(
    () => (transitOfficeId ? { transitOfficeId } : undefined),
    [transitOfficeId],
  );

  // El SuperAdmin supervisa la cola pero la decisión aprobar/rechazar es del OT admin
  // (los endpoints approve/reject YA soportan el override de organismo del SuperAdmin vía
  // ?transitOfficeId=; en esta bandeja OT nativa el SuperAdmin no decide, solo supervisa).
  const [superAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  // HU #13393 — sin el permiso en el token no hay casillas, barra ni contador (AC5). Un token
  // emitido antes del grant no lo trae y NO se «arregla» aquí (FB-i): hay que renovar la sesión.
  const [puedeLote] = useState(() => canDescargarConsolidadosMasivo(decodeJwtPayload(getToken())));

  const isReadOnly = Boolean(
    profile?.operationMode === "quipux" && profile?.quipuxReadOnly,
  );

  useEffect(() => {
    const controller = new AbortController();
    fetchOtProfile(controller.signal, transitOfficeId ? { transitOfficeId } : undefined)
      .then(setProfile)
      .catch(() => setProfile(null));
    return () => controller.abort();
  }, [transitOfficeId]);

  // El respiro tras la última tecla. La búsqueda se aplica SOLA, igual que en el listado del
  // gestor: la caja se ve idéntica en las dos pantallas y tiene que responder igual — obligar aquí
  // a abrir «Filtros» y pulsar «Aplicar» para que surtiera efecto era la clase de diferencia que
  // solo se descubre probando. 350 ms es el rango en que una pausa se lee como «terminé de
  // escribir» sin que la tabla se sienta perezosa.
  useEffect(() => {
    // El setState va dentro del temporizador, no en el cuerpo del efecto: es diferido.
    const id = setTimeout(() => {
      setBusquedaAplicada(search);
      setPage(1);
    }, 350);
    return () => clearTimeout(id);
  }, [search]);

  // HU #12218 — catálogo de campos filtrables. Degrada con elegancia (AC8): si no carga, la
  // bandeja se pinta igual con su listado y el panel ofrece reintentar. Nunca bloquea el render.
  useEffect(() => {
    const c = new AbortController();
    fetchOtBandejaFilterFields(c.signal, transitOfficeId ? { transitOfficeId } : undefined)
      .then((fields) => {
        if (c.signal.aborted) return;
        setQueryFields(fields);
        setFieldsError(false);
        setFieldsCargados(true);
      })
      .catch(() => {
        if (!c.signal.aborted) setFieldsError(true);
      });
    return () => c.abort();
  }, [transitOfficeId, fieldsKey]);

  // HU #14969 — el catálogo de campos llega ya acotado al alcance del usuario (A3). Si un filtro de
  // Empresa aplicado (hoy solo llega por el enlace `?empresa=`) no está entre las opciones, se quita
  // del aplicado y del borrador, la tabla se recarga y se avisa SIN nombrar al cliente. Fail-closed:
  // si el catálogo no cargó (`fieldsCargados` false) no se valida nada y queda el «Reintentar» del
  // panel; el servidor sigue acotando la bandeja al alcance de todos modos.
  useEffect(() => {
    if (!fieldsCargados) return;
    const fuera = (c: QueryCondition) => {
      if (c.fieldId !== "empresa") return false;
      const permitidas = new Set(
        queryFields.find((f) => f.id === "empresa")?.options.map((o) => o.value) ?? [],
      );
      return c.values.some((v) => !permitidas.has(v));
    };
    if (!appliedRef.current.some(fuera)) return;
    setAppliedCondiciones((prev) => prev.filter((c) => !fuera(c)));
    setDraftCondiciones((prev) => prev.filter((c) => !fuera(c)));
    setPage(1);
    setAvisoEmpresaQuitada(true);
  }, [queryFields, fieldsCargados]);

  useEffect(() => {
    if (!avisoEmpresaQuitada) return;
    const id = setTimeout(() => setAvisoEmpresaQuitada(false), 6000);
    return () => clearTimeout(id);
  }, [avisoEmpresaQuitada]);

  // Deep-link desde el drill-down de reportes OT (?placa=/?vin=/?status=): abrir la lista de un
  // bloque del panel debe aterrizar ya filtrado en el trámite, no en la bandeja completa. Se lee
  // window.location directo (en vez de useSearchParams) para no requerir un boundary de router en
  // este componente ni afectar los tests que lo montan fuera de una app real.
  useEffect(() => {
    if (typeof window === "undefined") return;
    const params = new URLSearchParams(window.location.search);
    const placaParam = params.get("placa")?.trim();
    const vinParam = params.get("vin")?.trim();
    const statusParam = params.get("status")?.trim();
    const empresaParam = params.get("empresa")?.trim();
    if (!placaParam && !vinParam && !statusParam && !empresaParam) return;
    /* eslint-disable react-hooks/set-state-in-effect -- siembra desde la URL al montar: no hay otro momento para leerla */
    // La placa y el VIN entran como CONDICIONES aplicadas, no como campos sueltos: desde la
    // HU #12218 ese es el único camino de filtrado, y así el enlace profundo deja además su chip
    // a la vista — quien aterriza aquí ve por qué la lista viene acotada y puede quitarlo.
    const sembradas: QueryCondition[] = [];
    if (placaParam)
      sembradas.push({ fieldId: "placa", operator: "es_alguno", values: [placaParam] });
    if (vinParam) sembradas.push({ fieldId: "vin", operator: "es_alguno", values: [vinParam] });
    // HU #14969 — se valida contra el alcance cuando llega el catálogo de campos.
    if (empresaParam)
      sembradas.push({ fieldId: "empresa", operator: "es_alguno", values: [empresaParam] });
    if (sembradas.length > 0) {
      setDraftCondiciones(sembradas);
      setAppliedCondiciones(sembradas);
    }
    // Un estado fuera de la bandeja (p. ej. `?status=borrador`) se ignora en vez de sembrarse:
    // el backend ya lo devuelve vacío, pero el <select> se quedaría en un valor sin <option> que
    // lo represente — se vería en blanco junto a una lista vacía, y eso se lee como un fallo de
    // carga en vez de como un filtro que no existe.
    if (statusParam && esEstadoDeBandeja(statusParam)) {
      setStatusFilter(statusParam);
      // ADR-0059 — cada tarjeta es un estado: si la URL trae uno, la tarjeta correspondiente se
      // marca activa para que contar y filtrar sigan diciendo lo mismo.
      setContadorActivo(contadorDeEstado(statusParam));
    }
    setPage(1);
    /* eslint-enable react-hooks/set-state-in-effect */
    // Solo al montar: es una precarga desde la URL de entrada, no una sincronización continua.
  }, []);

  // Épica #14775 (HU 2.3) — Deep-link desde el correo de notificación (?procedureId=):
  // abre automáticamente el modal de detalle del trámite anclado al radicado.
  // Ola muro-gestor (A-23): `&hilo=` abre esa pestaña de mensajes; la tarjeta lo valida (A-25).
  useEffect(() => {
    if (typeof window === "undefined") return;
    const query = new URLSearchParams(window.location.search);
    const procedureIdParam = query.get("procedureId")?.trim();
    const hiloParam = query.get("hilo");
    if (!procedureIdParam) return;
    let cancelled = false;
    void fetchOtClientProcedure(procedureIdParam, undefined, scope)
      .then((found) => {
        if (!cancelled && found) {
          setDetailInitialHilo(hiloParam);
          setDetailProcedure(found);
        }
      })
      .catch(() => {
        // Si el trámite no pertenece al organismo o no existe, la bandeja permanece utilizable.
      });
    return () => {
      cancelled = true;
    };
  }, [scope]);

  /**
   * Los criterios que resuelve el SERVIDOR, tal y como están aplicados ahora mismo.
   *
   * Vive aparte de `load` porque tiene DOS consumidores: la bandeja y el recorrido del export
   * (HU #12220). Con una copia en cada sitio, el día que se añada un filtro habría que acordarse
   * de ponerlo también en el export — y hasta que alguien lo notara, el Excel traería filas que
   * la pantalla no está mostrando. NO incluye la paginación: eso es cosa de cada consumidor.
   */
  const buildListQuery = useCallback(
    (): OtClientProceduresParams => ({
      familia: familia || undefined,
      status: statusFilter || undefined,
      hasActiveRevocationRequest: hasActiveRevocationRequestFilter || undefined,
      condiciones: appliedCondiciones.length > 0 ? appliedCondiciones : undefined,
      busqueda: busquedaAplicada.trim() || undefined,
      createdFrom: appliedCreatedFrom || undefined,
      createdTo: appliedCreatedTo || undefined,
      updatedFrom: appliedUpdatedFrom || undefined,
      updatedTo: appliedUpdatedTo || undefined,
      sortBy: sortBy || undefined,
      sortDir,
    }),
    [
      familia,
      statusFilter,
      hasActiveRevocationRequestFilter,
      appliedCondiciones,
      busquedaAplicada,
      appliedCreatedFrom,
      appliedCreatedTo,
      appliedUpdatedFrom,
      appliedUpdatedTo,
      sortBy,
      sortDir,
    ],
  );

  /**
   * HU #13393 — selección para la descarga masiva. El filtro es el de `buildListQuery` sin el orden
   * (reordenar no cambia el universo); la página no entra, así que paginar conserva la selección
   * (AC3). La clave suma el organismo: cambiar filtro, lista pegada, familia u organismo la reinicia
   * (AC4). Contador = `totalCount` del servidor − excluidos (AC2), lo calcula el hook.
   */
  const filtroLote = useMemo(() => {
    const criterios = buildListQuery();
    delete criterios.sortBy;
    delete criterios.sortDir;
    return criterios;
  }, [buildListQuery]);
  const claveLote = useCallback(
    (f: OtClientProceduresParams) => claveEstable({ f, transitOfficeId: transitOfficeId ?? null }),
    [transitOfficeId],
  );
  const lote = useSeleccionLote({ filtro: filtroLote, total: totalCount, claveFiltro: claveLote });

  // HU #15067 — «Cargar licencias»: necesita el estado, la placa y el VIN de lo marcado. Con selección manual salen de las filas
  // que el OT ya vio (se guardan por si marcó en otra página); con «todos los del filtro» se piden al abrir la ventana.
  const filasVistas = useRef(new Map<string, OtClientProcedure>());
  useEffect(() => {
    rows.forEach((r) => filasVistas.current.set(r.id, r));
  }, [rows]);
  const aTramiteLicencia = useCallback(
    (r: OtClientProcedure): TramiteLicencia => ({
      id: r.id,
      referenceNumber: r.referenceNumber,
      placa: r.placa ?? null,
      vin: r.vin ?? null,
      estado: r.status,
    }),
    [],
  );
  const marcadosLicencias = useMemo<TramiteLicencia[] | null>(() => {
    if (lote.modelo.modo !== "ids") return null;
    const porId = new Map(rows.map((r) => [r.id, r] as const));
    const filas = lote.modelo.ids.map((id) => porId.get(id));
    // Si alguno se marcó en otra página no se conoce aquí: se resuelve al pulsar.
    return filas.every((r): r is OtClientProcedure => !!r) ? filas.map(aTramiteLicencia) : null;
  }, [lote.modelo, rows, aTramiteLicencia]);

  /**
   * ADR-0059 — cada tarjeta de la cabecera es un estado real, así que toda decisión del OT (asignar,
   * liberar, aprobar, rechazar, revocar) mueve el trámite de una tarjeta a otra. La fila se parchea
   * en sitio para no perder la página ni el filtro; los contadores se vuelven a pedir porque son un
   * agregado sobre TODO lo accesible y no se pueden derivar de la página cargada.
   */
  const refreshCounters = useCallback(() => {
    // Mismo blindaje que en `load`: la tira es orientativa y ni un fallo de red ni uno SÍNCRONO
    // (el módulo sin esa función en una prueba) pueden interrumpir la decisión que acaba de cuajar.
    try {
      // Epic #12686 — bajo los mismos filtros que la tabla, o la tarjeta prometería otras filas.
      searchOtBandejaCounters(
        buildListQuery(),
        undefined,
        transitOfficeId ? { transitOfficeId } : undefined,
      )
        .then(setCounters)
        .catch(() => {
          /* conserva el último valor conocido */
        });
    } catch {
      /* idem */
    }
  }, [buildListQuery, transitOfficeId]);

  /**
   * Fila tras una decisión del OT. Si la bandeja está filtrada por estado y el trámite acaba de
   * salir de ese estado, la fila se retira en vez de quedarse pintada con un chip que ya no cuadra
   * con la tarjeta activa: un «Aprobado» dentro de «Por decidir» confunde más que una fila menos.
   * Sin filtro (o si sigue cabiendo) se parchea en sitio, para no perder página ni orden.
   */
  const reconciliarFila = useCallback(
    (id: string, cambio: (r: OtClientProcedure) => OtClientProcedure) => {
      const permitidos = statusFilter ? statusFilter.split(",").map((s) => s.trim()) : [];
      setRows((prev) => {
        const siguiente = prev.map((r) => (r.id === id ? cambio(r) : r));
        if (permitidos.length === 0) return siguiente;
        const fila = siguiente.find((r) => r.id === id);
        if (!fila || permitidos.includes(fila.status)) return siguiente;
        setTotalCount((t) => Math.max(0, t - 1));
        return siguiente.filter((r) => r.id !== id);
      });
    },
    [statusFilter],
  );

  const load = useCallback(
    async (signal?: AbortSignal, targetPage = page) => {
      setStatus("loading");
      try {
        // Por POST: las condiciones no caben en una query string cuando alguien pega una lista de
        // placas desde Excel.
        const result = await searchOtClientProcedures(
          {
            ...buildListQuery(),
            page: targetPage,
            pageSize,
          },
          signal,
          transitOfficeId ? { transitOfficeId } : undefined,
        );
        if (signal?.aborted) return;
        setRows(result.data);
        setTotalCount(result.totalCount);
        setPage(result.page);
        setHayCambios(false);
        setStatus(result.data.length === 0 ? "empty" : "ready");
        // Diagnóstico (R09) y contadores de la cabecera: acompañan a la lista y NUNCA la bloquean.
        // Van en su propio `try` y no solo con `.catch`, porque un fallo SÍNCRONO —el módulo sin
        // esa función— caería en el catch de abajo y dejaría la bandeja en estado de error por no
        // haber podido pintar una decoración.
        try {
          fetchOtBandejaHealth(signal, transitOfficeId ? { transitOfficeId } : undefined)
            .then((h) => {
              if (!signal?.aborted) setHealth(h);
            })
            .catch(() => {
              /* el diagnóstico es informativo: su fallo no afecta la bandeja */
            });
          // Epic #12686 — mismos filtros que la tabla: la tarjeta elegida dice cuántas filas trae.
          searchOtBandejaCounters(
            buildListQuery(),
            signal,
            transitOfficeId ? { transitOfficeId } : undefined,
          )
            .then((c) => {
              if (!signal?.aborted) setCounters(c);
            })
            .catch(() => {
              /* la tira es orientativa: su fallo la deja con guiones, no tumba la bandeja */
            });
          // Totales de las pestañas: mismo cuerpo SIN la familia. Sin respuesta (404/error) → sin números.
          searchOtBandejaFamiliaCounts(
            buildListQuery(),
            signal,
            transitOfficeId ? { transitOfficeId } : undefined,
          )
            .then((t) => {
              if (!signal?.aborted) setFamiliaTotales(t);
            })
            .catch(() => {
              if (!signal?.aborted) setFamiliaTotales(null);
            });
        } catch {
          /* idem: ni el diagnóstico ni los contadores pueden romper el listado */
        }
      } catch {
        if (!signal?.aborted) setStatus("error");
      }
    },
    [buildListQuery, page, pageSize, transitOfficeId],
  );

  // HU #15067 — resuelve los marcados con su estado cuando no se conocen todos a la vista. Con «todos los del filtro» recorre el
  // filtro (de a 100) hasta reunir los 100 que caben en una carga; las exclusiones del OT se respetan.
  const resolverMarcadosLicencias = useCallback(async (): Promise<TramiteLicencia[]> => {
    const m = lote.modelo;
    if (m.modo === "ids") {
      return m.ids
        .map((id) => filasVistas.current.get(id))
        .filter((r): r is OtClientProcedure => !!r)
        .map(aTramiteLicencia);
    }
    const excluidos = new Set(m.excluidos);
    const base = m.filtro ?? buildListQuery();
    const salida: TramiteLicencia[] = [];
    for (let pagina = 1; pagina <= 30; pagina += 1) {
      const res = await searchOtClientProcedures({ ...base, page: pagina, pageSize: 100 }, undefined, scope);
      salida.push(...res.data.filter((r) => !excluidos.has(r.id)).map(aTramiteLicencia));
      const elegibles = salida.filter((t) => ["entregado", "aprobado"].includes(t.estado.toLowerCase())).length;
      if (elegibles >= 100 || res.data.length === 0 || pagina * 100 >= res.totalCount) break;
    }
    return salida;
  }, [lote.modelo, buildListQuery, scope, aTramiteLicencia]);

  // Epic #12686 (HU #12808) — la tira se mantiene al día sola; la tabla, no. La tarjeta que manda
  // es la elegida o, sin elegir, la de la bandeja por defecto (Entregado).
  useSondeoDeConteos({
    pedir: (signal) =>
      searchOtBandejaCounters(buildListQuery(), signal, transitOfficeId ? { transitOfficeId } : undefined),
    alRecibir: (conteos) => {
      setCounters(conteos);
      const tarjeta = contadorActivo || contadorDeEstado(statusFilter);
      if (tarjeta && conteos[tarjeta] !== totalCount) setHayCambios(true);
    },
  });

  useEffect(() => {
    const c = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial vía API con AbortController
    void load(c.signal, page);
    return () => c.abort();
  }, [load, page]);

  /**
   * Pasa el borrador a aplicado: condiciones, búsqueda y periodo a la vez. El periodo se traduce
   * aquí a un rango concreto sobre la fecha elegida, que es lo que el servidor entiende.
   */
  const applyFilters = useCallback(() => {
    setAppliedCondiciones(draftCondiciones);
    setBusquedaAplicada(search);

    // Filtrar el estado a mano MANDA sobre la tarjeta y sobre el estado por defecto de la bandeja.
    // Son dos formas de acotar por lo mismo, y sin esta regla se combinarían con AND: pedir
    // «Aprobado» con la bandeja abierta en «Pendiente de decisión» devolvería siempre cero, sin
    // nada en pantalla que explicara por qué. Es la misma precedencia que ya tenía el desplegable
    // de estado del formulario retirado.
    if (draftCondiciones.some((c) => c.fieldId === "estado")) {
      setStatusFilter("");
      setHasActiveRevocationRequestFilter(false);
      setContadorActivo("");
    }

    const rango =
      periodo === "Rango propio"
        ? { desde: rangoPropioDesde, hasta: rangoPropioHasta }
        : rangoDePeriodo(periodo, new Date());

    const desde = rango?.desde ?? "";
    const hasta = rango?.hasta ?? "";
    // El rango aplica a UNA de las dos fechas: la otra se limpia, o quedarían dos periodos
    // activos a la vez tras cambiar de «Rango sobre».
    setAppliedCreatedFrom(rangoSobre === "created" ? desde : "");
    setAppliedCreatedTo(rangoSobre === "created" ? hasta : "");
    setAppliedUpdatedFrom(rangoSobre === "updated" ? desde : "");
    setAppliedUpdatedTo(rangoSobre === "updated" ? hasta : "");
    setPage(1);
  }, [draftCondiciones, search, periodo, rangoPropioDesde, rangoPropioHasta, rangoSobre]);

  const hasActiveFilters =
    familia !== "" ||
    appliedCondiciones.length > 0 ||
    busquedaAplicada.trim() !== "" ||
    periodo !== "Sin periodo" ||
    statusFilter !== ESTADO_POR_DEFECTO;

  /**
   * HU #14969 AC4 — «No hay trámites en tu alcance.» solo cuando el alcance de verdad está vacío.
   * La bandeja abre en «Entregado» (estado por defecto, que no cuenta como filtro): sin entregados
   * pero con trámites en otros estados, decir «en tu alcance» sería falso. Se mira la tira de
   * contadores (mismos filtros que la tabla, por estado); mientras no llegue no se afirma nada.
   * `solicitudesRevocatoria` es un subconjunto de `aprobados` y no se suma.
   */
  /**
   * HU #14969 — mientras el catálogo de campos carga, un filtro de Empresa llegado por `?empresa=`
   * todavía no se puede nombrar ni validar contra el alcance: su chip mostraría el identificador
   * crudo del cliente. Se oculta hasta que el catálogo llegue (entonces se nombra o se quita con
   * aviso). Si el catálogo falla se muestra igual: el filtro sigue aplicado y no se esconde.
   * Con el catálogo ya cargado, un filtro de Empresa fuera de las opciones también se oculta: el
   * efecto que lo quita corre un render después y, sin esto, el identificador se ve un instante.
   */
  const empresasPermitidas = new Set(
    queryFields.find((f) => f.id === "empresa")?.options.map((o) => o.value) ?? [],
  );
  const chipsCondiciones = fieldsError
    ? appliedCondiciones
    : appliedCondiciones.filter(
        (c) =>
          c.fieldId !== "empresa" ||
          (fieldsCargados && c.values.every((v) => empresasPermitidas.has(v))),
      );

  const alcanceSinTramites =
    counters !== null &&
    (counters.preasignacion ?? 0) +
      (counters.asignados ?? 0) +
      (counters.porDecidir ?? 0) +
      (counters.aprobados ?? 0) +
      (counters.rechazados ?? 0) +
      (counters.revocados ?? 0) ===
      0;

  /** Quitar un chip aplica el cambio de inmediato: el chip describe lo que ya está filtrando. */
  const quitarCondicion = useCallback((fieldId: string) => {
    setDraftCondiciones((prev) => prev.filter((c) => c.fieldId !== fieldId));
    setAppliedCondiciones((prev) => prev.filter((c) => c.fieldId !== fieldId));
    setPage(1);
  }, []);

  const quitarPeriodo = useCallback(() => {
    setPeriodo("Sin periodo");
    setRangoPropioDesde("");
    setRangoPropioHasta("");
    setAppliedCreatedFrom("");
    setAppliedCreatedTo("");
    setAppliedUpdatedFrom("");
    setAppliedUpdatedTo("");
    setPage(1);
  }, []);

  /**
   * Pulsar una tarjeta fija el estado del listado y suelta el de la anterior. El panel de búsqueda
   * no se toca: son dos formas de acotar que conviven, y la tarjeta manda sobre el estado porque es
   * la que el operador acaba de pulsar. ADR-0059: tarjeta = estado real.
   */
  const aplicarContador = (key: OtCounterKey | "") => {
    setContadorActivo(key);
    setStatusFilter(key === "" ? ESTADO_POR_DEFECTO : estadoDeContador(key));
    setHasActiveRevocationRequestFilter(revocatoriaActivaDeContador(key) ?? false);
    setPage(1);
  };

  const handleContadorSelect = (key: OtCounterKey | "") => {
    // Epic #12686 — tarjeta y atajo no se acumulan: elegir una tarjeta suelta el atajo.
    setAtajoOt("");
    aplicarContador(key);
  };

  /** Epic #12686 (HU #12807) — el atajo aplica su tarjeta; quitarlo vuelve a la bandeja por defecto. */
  const handleAtajoOtSelect = (key: "" | AtajoOt) => {
    setAtajoOt(key);
    aplicarContador(contadorDeAtajoOt(key));
  };

  /**
   * Epic #12686 — cambiar de familia. Si la tarjeta elegida (o el estado de la URL) no existe en la
   * nueva pestaña —Preasignación o Asignado en Traspaso/Otros—, se vuelve a la bandeja por defecto:
   * dejar ese filtro aplicado mostraría una tabla vacía sin tarjeta que lo explique.
   */
  const handleFamiliaChange = (v: "" | ProcedureFamily) => {
    setFamilia(v);
    const tarjetaSigue =
      contadorActivo === "" || tarjetasDeFamilia(v).some((t) => t.key === contadorActivo);
    const estadoSigue = statusFilter
      .split(",")
      .every((e) => e.trim() === "" || familiaUsaEstado(v, e.trim()));
    if (!tarjetaSigue || !estadoSigue) {
      setAtajoOt("");
      setContadorActivo("");
      setHasActiveRevocationRequestFilter(false);
      setStatusFilter(ESTADO_POR_DEFECTO);
    }
    setPage(1);
  };

  const clearFilters = useCallback(() => {
    setFamilia("");
    setAtajoOt("");
    setContadorActivo("");
    setHasActiveRevocationRequestFilter(false);
    setStatusFilter(ESTADO_POR_DEFECTO);
    setDraftCondiciones([]);
    setAppliedCondiciones([]);
    setSearch("");
    setBusquedaAplicada("");
    setPeriodo("Sin periodo");
    setRangoPropioDesde("");
    setRangoPropioHasta("");
    setAppliedCreatedFrom("");
    setAppliedCreatedTo("");
    setAppliedUpdatedFrom("");
    setAppliedUpdatedTo("");
    setSortBy("createdAt");
    setSortDir("desc");
    setPage(1);
  }, []);

  /**
   * HU #12220 — descarga a Excel de TODO lo que cumple los filtros, no de la página a la vista.
   *
   * <p>Exportar solo las filas de pantalla sería una trampa: el archivo parecería completo y nadie
   * lo comprobaría. Por eso recorre el servidor página a página hasta agotar el total —el mismo
   * `total` que ya alimenta el pie— y reparte en archivos de {@link EXPORT_BATCH_SIZE} filas en vez
   * de truncar. Cada archivo se dispara apenas se arma, dentro de la misma interacción del clic.</p>
   *
   * <p>El recorrido usa {@link buildListQuery}, el MISMO que pinta la tabla: así un filtro nuevo
   * llega al archivo sin tocar el export, y el Excel no puede traer filas que la pantalla no está
   * mostrando.</p>
   */
  const handleExportExcel = useCallback(async () => {
    setExporting(true);
    setExportNotice(null);
    setExportError(null);
    try {
      const base = buildListQuery();
      const campos = otProceduresExportFields(columnasEfectivas);
      const columnasExcel: DataColumn<OtClientProcedure>[] = campos.map((campo) => ({
        id: campo.id,
        label: campo.label,
        group: "Bandeja",
        value: campo.value,
        raw: campo.raw,
        width: campo.width,
      }));
      const idsVisibles = campos.map((c) => c.id);
      const sello = selloDeArchivo(new Date());

      // La primera página se pide aparte porque de ella sale el `total` con el que se sabe cuántas
      // quedan. Se guarda para reusarla como página 1 en vez de volver a pedirla.
      const primeraPagina = await searchOtClientProcedures(
        { ...base, page: 1, pageSize: EXPORT_PAGE_SIZE },
        undefined,
        transitOfficeId ? { transitOfficeId } : undefined,
      );

      const { exportadas, archivos } = await exportarPorLotes<OtClientProcedure>({
        total: primeraPagina.totalCount,
        pageSize: EXPORT_PAGE_SIZE,
        traerPagina: async (pagina, pageSize) =>
          pagina === 1
            ? primeraPagina.data
            : (
                await searchOtClientProcedures(
                  { ...base, page: pagina, pageSize },
                  undefined,
                  transitOfficeId ? { transitOfficeId } : undefined,
                )
              ).data,
        volcar: (lote, parte) => {
          download(
            buildWorkbook("Bandeja OT", columnasExcel, lote, idsVisibles),
            nombreArchivoBandejaOt(sello, parte),
            XLSX_MIME,
          );
        },
      });

      if (exportadas === 0) {
        setExportNotice("Ningún trámite cumple los filtros activos: no se descargó ningún archivo.");
        return;
      }
      setExportNotice(
        archivos > 1
          ? `Se exportaron ${exportadas} trámites en ${archivos} archivos de hasta ${EXPORT_BATCH_SIZE} filas cada uno, con ${idsVisibles.length} columnas.`
          : `Se exportaron ${exportadas} trámites con ${idsVisibles.length} columnas.`,
      );
    } catch (err) {
      setExportError(
        err instanceof Error ? `No se pudo exportar: ${err.message}` : "No se pudo exportar.",
      );
    } finally {
      setExporting(false);
    }
  }, [buildListQuery, columnasEfectivas, transitOfficeId]);

  const handleSortChange = (nextSortBy: string, nextSortDir: "asc" | "desc") => {
    setSortBy(nextSortBy);
    setSortDir(nextSortDir);
    setPage(1);
  };

  /**
   * Aprueba el trámite (opcionalmente con el mandatario elegido) y, si se adjuntó, sube la LT.
   * ADR-0036 §D9 (HU #10916): un 409 `mandatario_requerido` abre el diálogo de selección de mandatario
   * (varios candidatos sin cotejo automático) para reintentar con el firmante elegido.
   */
  const runApprove = async (target: OtClientProcedure, mandateSignerId?: string) => {
    setActing(true);
    try {
      // Se aprueba PRIMERO y luego se adjunta la LT: el gate de la LT exige el trámite en
      // entregado/aprobado. En la ruta de placa (Feature #10587) el trámite llega a la aprobación
      // en 'asignado', así que adjuntar antes fallaba con estado_invalido; tras aprobar queda
      // 'aprobado' (válido para la LT). El consolidado se genera on-demand y toma la LT vigente.
      const updated = await approveOtClientProcedure(target.id, mandateSignerId);
      // HU #12787 — la respuesta trae en null la vigencia y la radicación: no pisan las locales.
      reconciliarFila(updated.id, (r) => conservarCamposConsolidadoOt(r, updated));
      refreshCounters();

      if (ltFile) {
        try {
          // Se manda el análisis que el OT ya vio: el backend no lo repite y lo registrado coincide
          // con lo mostrado. Dos análisis del mismo archivo pueden diferir, y esa incoherencia sería
          // peor que no mostrar nada.
          const analizado = ltOcr?.fase === "listo" ? ltOcr.data : null;
          await adjuntarOtLicenciaTransito(target.id, ltFile, scope, analizado);
        } catch (errAdjunto) {
          // La aprobación YA quedó firme; solo falló el adjunto. Se puede reintentar con la
          // acción dedicada de Licencia de Tránsito.
          setApproveTarget(null);
          setMandatarioTarget(null);
          setLtFile(null);
          setLtOcr(null);
          show(
            mensajeInvalidMime(errAdjunto)
              ? `Trámite aprobado, pero no se adjuntó la Licencia de Tránsito. ${mensajeInvalidMime(errAdjunto)}`
              : "Trámite aprobado, pero no se pudo adjuntar la Licencia de Tránsito. Reintenta la carga.",
            "error",
          );
          return;
        }
      }

      const traiaLt = ltFile !== null;
      setApproveTarget(null);
      // Si la decisión se tomó desde el detalle, ese modal quedaría enseñando el estado anterior:
      // se cierra con la acción resuelta (HU #12062).
      setDetailProcedure(null);
      setMandatarioTarget(null);
      setLtFile(null);
      setLtOcr(null);
      // El veredicto del OCR ya se mostró DENTRO de la modal, antes de que el OT decidiera; aquí
      // solo se acusa recibo de la aprobación. Antes se anunciaba en este toast, y llegaba tarde:
      // el usuario ya había aprobado sin saber qué decía el análisis.
      show(traiaLt ? "Trámite aprobado con Licencia de Tránsito adjunta." : "Trámite aprobado.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      const errorCode =
        err instanceof ApiError && err.status === 409
          ? (err.body as { error?: string } | undefined)?.error
          : undefined;

      // ADR-0036 §D9 / HU #13147 (ADR-0066) — el OT debe elegir al firmante: el diálogo lista
      // EXACTAMENTE los candidatos válidos que devuelve el backend en el 409 (sin consultar la lista
      // del organismo ni filtrar en el cliente, que ignoraba la vigencia y el scope del Super Admin).
      // Un 409 sin `candidatos` no abre un diálogo vacío: cae al mensaje de error de aprobación.
      if (errorCode === "mandatario_requerido") {
        const candidatos = candidatosDeRespuesta((err as ApiError).body);
        if (candidatos) {
          setMandatarioOptions(candidatos);
          setMandatarioChoice(candidatos[0]?.id ?? "");
          setApproveTarget(null);
          setMandatarioTarget(target);
          return;
        }
      }
      show("No se pudo aprobar el trámite.", "error");
    } finally {
      setActing(false);
    }
  };

  const confirmApprove = () => {
    if (approveTarget) void runApprove(approveTarget);
  };

  const confirmMandatario = () => {
    if (mandatarioTarget && mandatarioChoice) void runApprove(mandatarioTarget, mandatarioChoice);
  };

  // HU #12852 (Feature #12846) — abre el modal de asignar placa. Ya no consulta el rango de la
  // compañía: un único campo de placa libre (el backend siempre reserva fuera de rango).
  const openAssignPlate = (row: OtClientProcedure) => {
    setPlateInput("");
    setAssignTarget(row);
  };

  // Registro diferido 2026-11-09 (HU 2) — para carros (clase normalizada exactamente igual a una de
  // las clases de carro) la placa solo admite 3 letras + 3 números: el input normaliza mientras se
  // escribe y «Asignar» espera al formato. El backend aplica la misma regla (422). Otras clases, o la
  // clase vacía, conservan la ayuda con todos los formatos. Campo compartido: `PlacaOtField`.
  // HU6 (2026-11-09) — el formato va por grupo (CARRO / MOTO / REMOLQUE / MAQUINARIA): `grupoPlaca`
  // del backend (catálogo de clases) y, si no viene, listas exactas por `clase`. Sin grupo, libre.
  const assignGrupo = resolverGrupoPlaca(assignTarget?.grupoPlaca, assignTarget?.clase);
  const assignPlacaLista = estadoPlacaOt(plateInput, assignGrupo).lista;

  const confirmAssignPlate = async () => {
    if (!assignTarget || !assignPlacaLista) return;
    setActing(true);
    try {
      // HU #12852 — sin selector de modo: assignPlateToProcedure fija outOfRange=true implícito.
      const placaAsignada = plateInput.trim().toUpperCase();
      await assignPlateToProcedure(assignTarget.id, placaAsignada);
      // ADR-0059 — preasignacion → asignado es una transición real. La placa se refleja YA: es el
      // dato que el operador acaba de escribir y el que viene a ver.
      const conPlaca = (r: OtClientProcedure): OtClientProcedure => ({
        ...r,
        placa: placaAsignada,
        status: "asignado",
      });
      reconciliarFila(assignTarget.id, conPlaca);
      refreshCounters();
      // El detalle abierto es un objeto de estado APARTE del de la fila: sin esto seguía enseñando
      // «Sin preasignar» hasta cerrar el modal y recargar la bandeja, y el operador no sabía si la
      // asignación había cuajado.
      setDetailProcedure((prev) => (prev && prev.id === assignTarget.id ? conPlaca(prev) : prev));
      setAssignTarget(null);
      setPlateInput("");
      show("Placa asignada al trámite.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      // El backend explica la causa en el `detail` del ProblemDetails (placa ya asignada, fuera de
      // los rangos, trámite en otro estado…). Antes se descartaba y el operador solo veía un toast
      // genérico sin saber por qué no avanzaba el formulario.
      show(readAssignPlateError(err), "error");
      // El modal queda abierto a propósito: la corrección es escribir otra placa.
    } finally {
      setActing(false);
    }
  };

  const confirmRevokePlate = async () => {
    if (!revokeTarget || !revokePlateReason.trim()) return;
    setActing(true);
    try {
      await releaseProcedurePlate(revokeTarget.id, revokePlateReason.trim());
      // ADR-0059 — «Liberar placa»: asignado → preasignacion (transición real, con historial).
      //
      // Aquí NO se limpia `placa`: liberar suelta la reserva del inventario y devuelve el trámite a
      // la cola de placa, pero deja el field_value 'plate' escrito (HU #12077), así que el trámite
      // sigue trayendo la placa en la siguiente lectura. La UI no finge un borrado que el servidor
      // no hace.
      const liberado = (r: OtClientProcedure): OtClientProcedure => ({
        ...r,
        status: "preasignacion",
      });
      reconciliarFila(revokeTarget.id, liberado);
      refreshCounters();
      setDetailProcedure((prev) => (prev && prev.id === revokeTarget.id ? liberado(prev) : prev));
      setRevokeTarget(null);
      setRevokePlateReason("");
      show("Placa liberada: el trámite vuelve a Preasignación.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show("No se pudo liberar la placa.", "error");
    } finally {
      setActing(false);
    }
  };


  // HU #12577 (Feature #12565) AC1 — abre el modal de decisión limpio, siempre en "Aprobar" por
  // defecto (es la decisión más común: honrar lo que el gestor pidió).
  const openDecideRevocation = (row: OtClientProcedure) => {
    setDecideRevocationMode("approve");
    setDecideRevocationReason("");
    setDecideRevocationFieldError(null);
    setDecideRevocationTarget(row);
    setDecideRevocationDetail(null);
    setDecideRevocationDetailLoading(true);
    fetchActiveOtRevocationRequestDetail(row.id, scope)
      .then(setDecideRevocationDetail)
      .catch(() => {
        // No bloquea la decisión: si el motivo/soporte no cargan, el OT puede decidir igual (mismo
        // criterio que el resto del modal, que ya funcionaba sin ellos).
        setDecideRevocationDetail(null);
      })
      .finally(() => setDecideRevocationDetailLoading(false));
  };

  /** Abre el PDF de soporte de la solicitud en el MISMO visor inline que "Ver documentos". */
  const handleVerSoporteRevocatoria = async () => {
    if (!decideRevocationTarget || !decideRevocationDetail?.supportDocumentId) return;
    const procId = decideRevocationTarget.id;
    const attId = decideRevocationDetail.supportDocumentId;
    setPreview((p) => {
      if (p.url) URL.revokeObjectURL(p.url);
      return {
        open: true,
        title: `Soporte de revocatoria — ${decideRevocationTarget.referenceNumber}`,
        mimetype: "application/pdf",
        url: null,
        loading: true,
        error: null,
        download: null,
      };
    });
    try {
      const { url } = await fetchOtAttachmentPreviewUrl(procId, attId, scope);
      const blob = await fetch(url).then((r) => {
        if (!r.ok) throw new Error(String(r.status));
        return r.blob();
      });
      const objectUrl = URL.createObjectURL(new Blob([blob], { type: "application/pdf" }));
      setPreview((p) => ({
        ...p,
        loading: false,
        url: objectUrl,
        download: { procId, attId, filename: "soporte-revocatoria.pdf" },
      }));
    } catch {
      setPreview((p) => ({
        ...p,
        loading: false,
        error: "No se pudo abrir el documento de soporte. Intenta de nuevo.",
      }));
    }
  };

  /**
   * AC1/AC2 — aprueba o rechaza la solicitud de revocatoria activa del trámite.
   *
   * AC2: rechazar sin motivo NUNCA llama al backend — se valida aquí primero, igual que
   * `RevocationRequestModal` (HU #12574) del lado del gestor. Aprobar sí acepta motivo vacío (es
   * opcional, mismo criterio que la revocación de HU #12166 que este flujo reutiliza por dentro).
   */
  const confirmDecideRevocation = async () => {
    if (!decideRevocationTarget) return;
    if (decideRevocationMode === "reject" && !decideRevocationReason.trim()) {
      setDecideRevocationFieldError("Indica el motivo del rechazo.");
      return;
    }
    setDecideRevocationFieldError(null);
    setActing(true);
    const targetId = decideRevocationTarget.id;
    try {
      if (decideRevocationMode === "approve") {
        await approveOtRevocationRequest(targetId, decideRevocationReason, scope);
        show("Revocatoria aprobada: el trámite quedó Revocado.", "success");
      } else {
        await rejectOtRevocationRequest(targetId, decideRevocationReason, scope);
        show("Revocatoria rechazada. El trámite permanece Aprobado.", "success");
      }
      // Se relee la fila del servidor en vez de confiar en `decision.procedure`: en rechazar, el
      // backend no devuelve ningún trámite actualizado (no cambia), y en aprobar el snapshot que
      // devuelve el handler de revocatoria se toma ANTES de que la fila procedure_revocation_requests
      // quede en 'aprobada' — las dos veces la fila de la bandeja se quedaba con el dato viejo hasta
      // un refresco manual de pantalla.
      try {
        const fresh = await fetchOtClientProcedure(targetId, undefined, scope);
        if (fresh) {
          setRows((prev) => prev.map((r) => (r.id === fresh.id ? fresh : r)));
          setDetailProcedure((prev) => (prev && prev.id === fresh.id ? fresh : prev));
        }
      } catch {
        // La decisión ya se persistió (el show() de arriba ya avisó éxito); si el refresco falla,
        // la próxima carga de la bandeja trae el dato correcto de todos modos.
      }
      setDecideRevocationTarget(null);
      setDecideRevocationReason("");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show(readDecideRevocationError(err), "error");
    } finally {
      setActing(false);
    }
  };

  // HU #12167 (Feature #12156) — corregir la placa dentro de la ventana de 1 hora (una única vez).
  // El backend rechaza fuera de la ventana o si ya se usó la corrección; el modal solo evita el
  // roundtrip cuando el ítem del menú ya llegó deshabilitado (ver plateUpdateWindow).
  // Decisión del usuario 2026-11-09 — «Corregir placa» aplica la misma máscara de carro que
  // «Asignar placa» (mismo `PlacaOtField` y misma regla `estadoPlacaOt`).
  const updateGrupo = resolverGrupoPlaca(updatePlateTarget?.grupoPlaca, updatePlateTarget?.clase);
  const updatePlacaLista = estadoPlacaOt(updatePlateInput, updateGrupo).lista;

  const confirmUpdatePlate = async () => {
    if (!updatePlateTarget || !updatePlacaLista) return;
    setActing(true);
    try {
      await updateProcedurePlate(updatePlateTarget.id, updatePlateInput.trim());
      const nuevaPlaca = updatePlateInput.trim().toUpperCase();
      const corregido = (r: OtClientProcedure): OtClientProcedure => ({
        ...r,
        placa: nuevaPlaca,
        plateUpdatedAt: new Date().toISOString(),
      });
      setRows((prev) => prev.map((r) => (r.id === updatePlateTarget.id ? corregido(r) : r)));
      setDetailProcedure((prev) => (prev && prev.id === updatePlateTarget.id ? corregido(prev) : prev));
      setUpdatePlateTarget(null);
      setUpdatePlateInput("");
      show("Placa corregida.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show(readAssignPlateError(err, "No se pudo corregir la placa."), "error");
    } finally {
      setActing(false);
    }
  };

  const confirmAdjuntarLt = async () => {
    if (!ltTarget || !ltFile) return;
    setActing(true);
    try {
      const analizado = ltOcr?.fase === "listo" ? ltOcr.data : null;
      await adjuntarOtLicenciaTransito(ltTarget.id, ltFile, scope, analizado);
      setLtTarget(null);
      setLtFile(null);
      setLtOcr(null);
      // El veredicto ya se mostró en la modal antes de confirmar; aquí solo se acusa recibo.
      show("Licencia de Tránsito adjuntada.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show(mensajeInvalidMime(err) ?? "No se pudo adjuntar la Licencia de Tránsito.", "error");
    } finally {
      setActing(false);
    }
  };

  const closePreview = () => {
    setPreview((p) => {
      if (p.url) URL.revokeObjectURL(p.url);
      return {
        ...p,
        open: false,
        url: null,
        error: null,
        download: null,
        visorUrl: null,
        definitivo: false,
        radicadoEn: null,
        fallo: null,
      };
    });
  };

  const handleConsolidado = async (row: OtClientProcedure, force = false) => {
    // HU #14207 / Feature #10701 — CTA único «Ver consolidado» en bandeja. Sin force el backend
    // regenera solo si la marca lo pide (cambios de docs/datos invalidan vía tracker). force=true
    // queda para recuperación (Reintentar). En QX read-only: solo entrega/ver.
    setConsolidadoActingId(row.id);
    setPreview((p) => {
      if (p.url) URL.revokeObjectURL(p.url);
      return {
        open: true,
        title: `Consolidado — ${row.referenceNumber}`,
        mimetype: "application/pdf",
        url: null,
        loading: true,
        error: null,
        download: null,
        visorUrl: null,
        definitivo: false,
        radicadoEn: null,
        fallo: null,
      };
    });
    try {
      let attId: string;
      let filename: string;
      const mimetype = "application/pdf";
      let definitivo = false;
      let radicadoEn: string | null = null;
      let fallo: FalloRegeneracionConsolidado | null = null;
      if (!isReadOnly) {
        const res = await generarOtConsolidadoMaestro(row.id, scope, force);
        attId = res.document.attachmentId;
        filename =
          res.document.filename ||
          nombreConsolidadoRespaldo("consolidado_maestro", row.referenceNumber, row.placa);
        if (res.regenerado) show("Consolidado generado.", "success");
        fallo = detectarFalloRegeneracion(res);
      } else {
        // HU #12787 (AC2, «maestro radicado, fijo») — si el trámite ya se radicó en Quipux y se
        // conoce el adjunto, se sirve ESE maestro por la ruta de documentos, sin pasar por la
        // entrega (que podría regenerarlo). Radicado sin adjunto ⇒ entrega con `soloLectura`.
        const fuente = resolverFuenteMaestroOt(row);
        radicadoEn = fuente.radicadoEn;
        if (fuente.via === "adjunto_radicado") {
          attId = fuente.attachmentId;
          filename = nombreConsolidadoRespaldo("consolidado_maestro", row.referenceNumber, row.placa);
        } else {
          // HU #12787 (AC1/AC3) — en modo QX read-only el maestro se pide a la ruta de entrega OT (no
          // al adjunto de `GET …/documents`, que puede estar desactualizado). La entrega reconstruye
          // solo si la bandera está abajo y en estado final sirve el definitivo sin regenerar.
          let res;
          try {
            res = await entregarOtConsolidado(row.id, scope, fuente.params);
          } catch (e: unknown) {
            setPreview((p) => ({ ...p, loading: false, error: mensajeEntregaOtFallida(e) }));
            return;
          }
          attId = res.document.attachmentId;
          filename =
            res.document.filename ||
            nombreConsolidadoRespaldo("consolidado_maestro", row.referenceNumber, row.placa);
          definitivo = esDocumentoDefinitivo(res);
          // `modo: "radicado_fijo"`: el backend sirvió el maestro radicado tal cual ⇒ versión radicada.
          if (esEntregaRadicadaFija(res)) radicadoEn = radicadoEn ?? (row.quipuxRadicadoEn?.trim() || null);
          // Maestro radicado (fijo): no se regenera, así que nunca hay aviso de fallo.
          fallo = radicadoEn || esEntregaRadicadaFija(res) ? null : detectarFalloRegeneracion(res);
        }
      }
      const { url, filename: nombreServidor, visorUrl: visorCruda } = await fetchOtAttachmentPreviewUrl(row.id, attId, scope);
      // Bug #14912 — el nombre del servidor (preview-url) completa el caso sin nombre de la entrega.
      if (nombreServidor) filename = nombreServidor;
      const visorUrl = resolverVisorUrl(visorCruda);
      if (visorUrl) {
        // El API entrega el PDF con su nombre en una URL propia: el visor la abre directo, sin blob.
        setPreview((p) => ({
          ...p,
          loading: false,
          url: visorUrl,
          visorUrl,
          mimetype,
          download: { procId: row.id, attId, filename },
          definitivo,
          radicadoEn,
          fallo: fallo
            ? { detalle: fallo, generadoEn: row.consolidadoMaestro?.generadoEn ?? null }
            : null,
        }));
        return;
      }
      // El file-manager sirve el objeto como binary/octet-stream: re-empaquetamos como Blob con el
      // mimetype real para forzar el render inline (S3 permite CORS GET).
      const blob = await fetch(url).then((r) => {
        if (!r.ok) throw new Error(String(r.status));
        return r.blob();
      });
      const objectUrl = URL.createObjectURL(new Blob([blob], { type: mimetype }));
      setPreview((p) => ({
        ...p,
        loading: false,
        url: objectUrl,
        visorUrl: null,
        mimetype,
        download: { procId: row.id, attId, filename },
        definitivo,
        radicadoEn,
        fallo: fallo
          ? { detalle: fallo, generadoEn: row.consolidadoMaestro?.generadoEn ?? null }
          : null,
      }));
    } catch {
      setPreview((p) => ({
        ...p,
        loading: false,
        error: "No se pudo abrir el consolidado. Intenta de nuevo.",
      }));
    } finally {
      setConsolidadoActingId(null);
    }
  };

  const handlePreviewDownload = async () => {
    const dl = preview.download;
    if (!dl) return;
    try {
      await downloadFile(
        `/api/v1/admin/ot/client-procedures/${dl.procId}/documents/${dl.attId}/download`,
        {
          query: scope?.transitOfficeId ? { transitOfficeId: scope.transitOfficeId } : undefined,
          fallbackFilename: dl.filename,
        },
      );
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show("No se pudo descargar el consolidado.", "error");
    }
  };

  // Abre el modal y trae las causales activas de la familia del trámite. Si el catálogo falla, el
  // rechazo NO se bloquea: la observación en texto libre basta para radicar la decisión, y dejar al
  // revisor sin poder rechazar por un catálogo caído sería peor que perder el dato del reporte.
  const openReject = async (procedure: OtClientProcedure) => {
    setRejectTarget(procedure);
    setRejectReason("");
    setRejectReasonIds([]);
    setRejectCatalogError(null);
    setRejectReasonCatalog([]);
    // El modal pudo cerrarse o reabrirse con otro trámite mientras esperábamos el catálogo: se
    // marca cuál es la carga vigente para descartar la respuesta de una anterior, que pintaría
    // las causales del trámite equivocado.
    rejectCatalogRequestRef.current = procedure.id;
    try {
      const catalog = await fetchRejectionReasons({ family: procedure.familia });
      if (rejectCatalogRequestRef.current !== procedure.id) return;
      setRejectReasonCatalog(catalog);
    } catch {
      if (rejectCatalogRequestRef.current !== procedure.id) return;
      setRejectCatalogError(
        "No se pudieron cargar las causales. Puedes rechazar describiendo el motivo.",
      );
    }
  };

  const toggleRejectReason = (id: string) => {
    setRejectReasonIds((prev) =>
      prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id],
    );
  };

  const confirmReject = async () => {
    if (!rejectTarget || !rejectReason.trim()) return;
    setActing(true);
    try {
      const updated = await rejectOtClientProcedure(rejectTarget.id, {
        reason: rejectReason.trim(),
        rejectionReasonIds: rejectReasonIds.length > 0 ? rejectReasonIds : undefined,
      });
      // HU #12787 — la respuesta trae en null la vigencia y la radicación: no pisan las locales.
      reconciliarFila(updated.id, (r) => conservarCamposConsolidadoOt(r, updated));
      refreshCounters();
      setRejectTarget(null);
      setDetailProcedure(null);
      setRejectReason("");
      setRejectReasonIds([]);
      show("Trámite rechazado.", "success");
    } catch (err) {
      if (avisarSinAlcance(err)) return;
      show("No se pudo rechazar el trámite.", "error");
    } finally {
      setActing(false);
    }
  };

  // HU #10805 — dígito de preferencia del trámite en asignación (solo guía).
  // HU #12852 (Feature #12846) — ya no hay lista de placas del rango que ordenar ni marcar: el
  // dígito sigue teniendo sentido como guía de qué placa libre conviene escribir, así que se
  // conserva como texto de ayuda junto al único campo de placa.
  const preferredDigit = assignTarget?.platePreferredLastDigit?.trim() ?? "";

  return (
    <div className="space-y-4">
      {avisoEmpresaQuitada ? (
        <div
          role="status"
          data-testid="ot-aviso-empresa-quitada"
          className="flex items-start justify-between gap-3 rounded-xl px-4 py-3 text-xs"
          style={{ background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)", border: "1px solid var(--badge-warning-border)" }}
        >
          <span className="min-w-0 break-words">
            Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.
          </span>
          <button
            type="button"
            onClick={() => setAvisoEmpresaQuitada(false)}
            aria-label="Cerrar aviso"
            className="shrink-0 rounded font-semibold underline focus-visible:outline-2"
          >
            Cerrar
          </button>
        </div>
      ) : null}
      {isReadOnly && (
        <div className="flex items-center gap-2">
          <span {...etiquetaKit("danger")}>
            <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
            Solo lectura
          </span>
          <span className="text-[11px] opacity-60">
            Este OT opera en Quipux — no se pueden aprobar ni rechazar trámites desde FLIT.
          </span>
        </div>
      )}
      {health?.hasDeliveredWithoutGrant && (
        <div
          role="alert"
          className="rounded-xl px-4 py-3 text-xs"
          style={{ background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)", border: "1px solid var(--badge-warning-border)" }}
        >
          <span className="font-semibold">
            {health.deliveredWithoutGrant}{" "}
            {health.deliveredWithoutGrant === 1
              ? "trámite entregado sin grant vigente"
              : "trámites entregados sin grant vigente"}
          </span>{" "}
          no {health.deliveredWithoutGrant === 1 ? "aparece" : "aparecen"} en esta bandeja.
          Habilita el grant OT↔empresa correspondiente para que el organismo pueda recibirlos y
          aprobarlos.
        </div>
      )}
      {/*
        Cabecera de trabajo (HU #12218): PRIMERO la fila de controles y después la tira de
        contadores, el mismo orden que el listado del gestor («tabs + filtros ANTES de KPIs», la
        convención de flit-tramites-chrome). Los controles son con lo que se empieza a trabajar; los
        contadores describen lo que hay. Con la fila debajo, buscar quedaba escondido tras un bloque
        de seis tarjetas.

        Antes había aquí un botón «Búsqueda avanzada» que desplegaba una tarjeta con ocho campos
        sueltos: ocupaba media pantalla en reposo y no se parecía en nada a la barra que el mismo
        producto ya usa al otro lado del trámite.
      */}
      <div className="flex min-w-0 flex-col">
        {/* Epic #12686 — pestañas de familia a la izquierda, como en el listado del gestor. */}
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border pb-2">
          <FamiliaTabs value={familia} onChange={handleFamiliaChange} totales={familiaTotales} lineaContinua />
          <div className="flex flex-wrap items-center justify-end gap-2">
            <TramitesFiltrosBar
              rangoSobre={rangoSobre}
              onRangoSobreChange={setRangoSobre}
              periodo={periodo}
              onPeriodoChange={setPeriodo}
              rangoPropioDesde={rangoPropioDesde}
              rangoPropioHasta={rangoPropioHasta}
              onRangoPropioDesdeChange={setRangoPropioDesde}
              onRangoPropioHastaChange={setRangoPropioHasta}
              queryFields={queryFields}
              draftCondiciones={draftCondiciones}
              onDraftCondicionesChange={setDraftCondiciones}
              condicionesCount={appliedCondiciones.length}
              claro
              filtrosTestIdPrefix="ot-bandeja-filtros"
              fieldsError={
                fieldsError ? (
                  <div className="p-1 text-xs">
                    <p className="mb-2 text-destructive">
                      No se pudieron cargar los filtros disponibles.
                    </p>
                    <button
                      type="button"
                      onClick={() => setFieldsKey((k) => k + 1)}
                      className="rounded-lg border border-border px-2.5 py-1.5 font-semibold text-flit-brand transition hover:bg-flit-brand/10"
                    >
                      Reintentar
                    </button>
                  </div>
                ) : undefined
              }
              search={search}
              onSearchChange={setSearch}
              searchPlaceholder="Radicado, placa o VIN · varios con coma"
              searchAriaLabel="Buscar en la bandeja de trámites"
              onAplicar={applyFilters}
              onEmpezarDeCero={clearFilters}
              empezarDeCeroDisabled={!hasActiveFilters && draftCondiciones.length === 0}
              columnSelector={
                <ColumnSelector
                  columns={otSelectableColumns(esMatriculaTab).map((c) => ({ key: c.key, label: c.label }))}
                  visible={columnasEfectivas}
                  onChange={(next) => {
                    // Fuera de «Todos» y «Matrículas» la columna no se ofrece, pero la preferencia la conserva.
                    const guardadas = esMatriculaTab
                      ? []
                      : visibleColumns.filter((k) => OT_TODOS_Y_MATRICULAS_KEYS.includes(k));
                    setVisibleColumns(
                      OT_PROCEDURES_COLUMNS.map((c) => c.key).filter(
                        (k) => next.includes(k) || guardadas.includes(k),
                      ),
                    );
                  }}
                  order={columnOrder}
                  onReorder={setColumnOrder}
                  onReset={resetColumns}
                  label="Columnas"
                  disabled={savingColumns}
                  buttonClassName={controlClaroCls(columnasPersonalizadas)}
                />
              }
              exportAction={
                <button
                  type="button"
                  onClick={() => void handleExportExcel()}
                  disabled={exporting || status === "loading" || totalCount === 0}
                  aria-label="Exportar la bandeja de trámites a Excel"
                  title={COPY.A13}
                  className={controlClaroCls(false)}
                  data-testid="ot-bandeja-export-xlsx"
                >
                  <Icono nombre="nube-bajar" className={`h-3.5 w-3.5 ${exporting ? "animate-pulse" : ""}`} />
                  {exporting ? "Exportando…" : COPY.A13}
                </button>
              }
            />
            {/* Actualizar cierra la fila, como en el listado del gestor: la bandeja cambia por lo que
                hacen los gestores al otro lado, y recargar la página entera para enterarse costaba
                perder los filtros puestos. */}
            <Tooltip contenido="Actualizar">
              <button
                type="button"
                onClick={() => void load()}
                disabled={status === "loading"}
                aria-label="Actualizar la bandeja de trámites"
                className={`${controlClaroCls(false)} w-9 px-0`}
              >
                <Icono nombre="reintento" className={`h-4 w-4 ${status === "loading" ? "animate-spin" : ""}`} />
              </button>
            </Tooltip>
          </div>
        </div>

        <TramitesFiltrosChips
          periodo={periodo}
          onQuitarPeriodo={quitarPeriodo}
          condiciones={chipsCondiciones}
          fields={queryFields}
          onQuitarCondicion={quitarCondicion}
        />
      </div>

      {/* HU #12220 — resultado de la exportación. El reparto en varios archivos necesita decirse:
          tres descargas seguidas sin explicación se leen como un fallo, no como un archivo por
          lote. */}
      {exportError ? (
        <div
          role="alert"
          className="rounded-xl px-4 py-3 text-xs"
          style={{ background: "var(--badge-warning-bg)", color: "var(--badge-warning-fg)", border: "1px solid var(--badge-warning-border)" }}
        >
          {exportError}
        </div>
      ) : null}
      {exportNotice ? (
        <p role="status" className="text-xs opacity-70">
          {exportNotice}
        </p>
      ) : null}

      {/* La tira de contadores ocupa ya todo el ancho: su acompañante de la derecha era el botón
          Actualizar, que se mudó a la fila de controles. */}
      <OtBandejaCountersStrip
        counters={counters}
        // Sin tarjeta elegida a mano, se resalta la del estado vigente: la bandeja abre filtrada en
        // Entregado y la tira tiene que decirlo (pedido en la revisión de la Epic #12686).
        selected={contadorActivo || contadorDeEstado(statusFilter)}
        onSelect={handleContadorSelect}
        loading={status === "loading"}
        familia={familia}
      />

      {hayCambios && status !== "loading" ? <AvisoHayCambios onActualizar={() => void load()} /> : null}

      {/* Epic #12686 (HU #12807) — atajos del organismo, sin conteo. */}
      <BusquedaRapidaAcordeon
        items={ATAJOS_OT}
        selected={atajoOt}
        onSelect={(key) => handleAtajoOtSelect(key as "" | AtajoOt)}
        storageKey="ot-bandeja.busqueda-rapida"
        darkBgClassName="dark:bg-card"
      />

      {/* HU #13393 — fuera del UiStateBoundary: en cargando/vacío/error sigue visible y deshabilitada
          (AC7). «Descargar ZIP» y su confirmación (HU #13394) entran por `children`. */}
      {puedeLote ? (
        <BarraSeleccionLote
          estadoTabla={status === "ready" ? "lleno" : status === "empty" ? "vacio" : status === "error" ? "error" : "cargando"}
          estadoCabecera={lote.estadoCabecera}
          contador={lote.contador}
          todosDelFiltro={lote.modo === "filtro"}
          onAlternarTodos={lote.alternarTodos}
          onLimpiar={lote.limpiar}
          mensajeTope={lote.mensajeTope}
        >
          <BotonDescargaMaestrosOt seleccion={lote.modelo} contador={lote.contador} scope={scope} onCreado={lote.limpiar} />
          <BotonCargarLicencias
            marcadosConocidos={marcadosLicencias}
            contador={lote.contador}
            resolver={resolverMarcadosLicencias}
            quipux={isReadOnly}
            organismoId={transitOfficeId}
            onTerminado={() => {
              lote.limpiar();
              void load();
            }}
          />
        </BarraSeleccionLote>
      ) : null}

      <UiStateBoundary
        status={status}
        emptyMessage={
          // Epic #12686 — «Por preasignar» en una familia sin ruta de placa: vacío explicado, no un error.
          atajoOt === "por_preasignar" && !familiaUsaEstado(familia, "preasignacion")
            ? "Esta familia de trámites no pasa por preasignación de placa."
            : hasActiveFilters || !alcanceSinTramites
              ? "No hay trámites pendientes de tus clientes."
              : "No hay trámites en tu alcance."
        }
        emptyCta={
          // HU #14969 AC5 — vacío con filtros: salida directa sin abrir el panel de filtros.
          hasActiveFilters ? (
            <button
              type="button"
              onClick={clearFilters}
              className={buttonClass({ variant: "secondary", className: "min-h-11" })}
            >
              Limpiar filtros
            </button>
          ) : undefined
        }
        errorMessage="Error al cargar trámites de clientes."
        onRetry={() => void load()}
        skeletonRows={5}
      >
        <ClientProceduresTable
          rows={rows}
          totalCount={totalCount}
          page={page}
          pageSize={pageSize}
          onPageChange={setPage}
          onPageSizeChange={setPageSize}
          visibleColumns={columnasEfectivas}
          columnWidths={columnWidths}
          sortBy={sortBy}
          sortDir={sortDir}
          onSortChange={handleSortChange}
          onApprove={(row) => {
            setLtFile(null);
            setApproveTarget(row);
          }}
          onReject={(p) => void openReject(p)}
          onAssignPlate={!isReadOnly && !superAdmin ? openAssignPlate : undefined}
          onRevoke={!isReadOnly && !superAdmin ? (row) => { setRevokePlateReason(""); setRevokeTarget(row); } : undefined}
          onDecideRevocation={
            !isReadOnly && !superAdmin ? (row) => openDecideRevocation(row) : undefined
          }
          onPedirDevolucionEstado={
            !isReadOnly && !superAdmin ? (row) => setPedirDevolucionTarget(row) : undefined
          }
          onDecidirDevolucionEstado={
            superAdmin ? (row) => setDecidirDevolucionTarget(row) : undefined
          }
          onUpdatePlate={
            !isReadOnly && !superAdmin
              ? (row) => { setUpdatePlateInput(""); setUpdatePlateTarget(row); }
              : undefined
          }
          showApprovalActions={!isReadOnly && !superAdmin}
          onConsolidado={handleConsolidado}
          onAdjuntarLt={
            !isReadOnly && !superAdmin
              ? (row) => {
                  setLtFile(null);
                  setLtTarget(row);
                }
              : undefined
          }
          consolidadoActingId={consolidadoActingId}
          onVerDocumentos={(row) => {
            setDetailSection("documentos");
            setDetailInitialPanel(null);
            setDetailInitialHilo(null);
            setDetailProcedure(row);
          }}
          onVerDetalle={(row, options) => {
            setDetailSection("vehiculo");
            setDetailInitialPanel(options?.panel === "timeline" ? "timeline" : null);
            setDetailInitialHilo(null);
            setDetailProcedure(row);
          }}
          seleccionable={puedeLote}
          seleccion={lote}
          onToggle={lote.alternar}
        />
      </UiStateBoundary>

      {approveTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Confirmar aprobación"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="check" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>¿Aprobar este trámite?</h2>
            </FranjaDialogo>
            <p className="mt-2 text-sm opacity-80">{approveTarget.referenceNumber}</p>
            <div className="mt-4 text-xs font-semibold text-foreground">
              <p className="mb-1">Licencia de Tránsito (LT) — opcional</p>
              <LtPdfDropzone
                file={ltFile}
                onFile={(f) => void seleccionarLt(f)}
                disabled={acting}
                ariaLabel="Licencia de Tránsito (LT)"
              />
              <span className="mt-1 block text-[11px] font-normal opacity-60">
                Se adjunta al expediente del trámite y entra al consolidado al generarlo o regenerarlo.
              </span>
            </div>
            <LtOcrPanel estado={ltOcr} tramite={approveTarget} />
            <div className="mt-5 flex gap-3">
              <button
                type="button"
                className={buttonClass({ variant: "secondary", className: "flex-1" })}
                onClick={() => {
                  setApproveTarget(null);
                  setLtFile(null);
                  setLtOcr(null);
                }}
                disabled={acting}
              >
                Cancelar
              </button>
              {/* HU #12042 — el veredicto del OCR existe para que el OT decida CON él, no a pesar
                  de él: mientras se analiza, confirmar queda cerrado. En cuanto termina —diga lo
                  que diga, incluso si no se pudo analizar— se abre: el análisis informa, no veta. */}
              <button
                type="button"
                className={buttonClass({ className: "flex-1" })}
                disabled={acting || ltOcr?.fase === "analizando"}
                onClick={() => void confirmApprove()}
              >
                {acting
                  ? "Procesando…"
                  : ltOcr?.fase === "analizando"
                    ? "Analizando la LT…"
                    : "Confirmar"}
              </button>
            </div>
          </div>
        </div>
      )}

      {mandatarioTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Elegir mandatario del mandato"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="firma" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Elige el mandatario que firma</h2>
            </FranjaDialogo>
            {mandatarioOptions.length > 0 && (
              <p className="mt-2 text-sm opacity-80">
                Este trámite requiere contrato de mandato y hay varios mandatarios válidos. Elige quién firma
                para aprobar.
              </p>
            )}
            <p className="mt-1 text-xs opacity-60">{mandatarioTarget.referenceNumber}</p>

            {mandatarioOptions.length === 0 ? (
              <p
                role="alert"
                data-testid="mandatario-sin-candidatos"
                className="mt-4 rounded-xl border p-3 text-center text-xs opacity-70"
              >
                No hay mandatarios válidos para aprobar este trámite. Registra uno en «Mandatos y
                mandatarios» del organismo (lo hace el Admin OT) y vuelve a aprobar.
              </p>
            ) : (
              <fieldset className="mt-4 space-y-2" data-testid="mandatario-options">
                <legend className="sr-only">Mandatarios disponibles</legend>
                {mandatarioOptions.map((s) => (
                  <label
                    key={s.id}
                    className="flex cursor-pointer items-center gap-3 rounded-xl border px-3 py-2 text-sm"
                  >
                    <input
                      type="radio"
                      name="mandatario"
                      value={s.id}
                      checked={mandatarioChoice === s.id}
                      onChange={() => setMandatarioChoice(s.id)}
                      className="h-4 w-4 accent-flit-brand"
                    />
                    <span className="flex-1">
                      <span className="font-semibold">{s.nombre}</span>
                      <span className="ml-2 text-xs opacity-60">
                        {formaFirmaLabel(s.formaFirma)}
                      </span>
                    </span>
                  </label>
                ))}
              </fieldset>
            )}

            <div className="mt-5 flex gap-3">
              <button
                type="button"
                className={buttonClass({ variant: "secondary", className: "flex-1" })}
                onClick={() => setMandatarioTarget(null)}
                disabled={acting}
              >
                Cancelar
              </button>
              <button
                type="button"
                className={buttonClass({ className: "flex-1" })}
                disabled={acting || !mandatarioChoice}
                onClick={() => void confirmMandatario()}
              >
                {acting ? "Procesando…" : "Aprobar con este mandatario"}
              </button>
            </div>
          </div>
        </div>
      )}

      {assignTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Asignar placa"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="placa" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Asignar placa al trámite</h2>
            </FranjaDialogo>
            <p className="mt-2 text-sm opacity-80">{assignTarget.referenceNumber}</p>
            {/* HU #10805 — dígito de preferencia del gestor: SOLO guía. El OT puede escribir una placa
                que termine en ese dígito o cualquier otra.
                HU #12852 (Feature #12846) — ya no hay lista de placas del rango que marcar con ★: la
                guía queda como sugerencia sobre la placa libre que se va a escribir abajo. */}
            {/* HU6 (2026-11-09) — remolque y maquinaria no llevan dígito (D2); en motos el dígito es el
                primer número de la placa (corrección del usuario). */}
            {preferredDigit && grupoPlacaPideDigito(assignGrupo) && (
              <div
                data-testid="ot-guia-digito"
                className="mt-3 rounded-lg px-3 py-2 text-xs"
                style={{ background: "var(--badge-info-bg)", color: "var(--badge-info-fg)", border: "1px solid var(--badge-info-border)" }}
              >
                {assignGrupo === "MOTOCARRO" ? (
                  <>
                    Dígito de preferencia: <b>Inicia en {preferredDigit}</b> (ej. {preferredDigit}23ABC) — solo
                    guía para elegir la placa; puedes asignar esa u otra cualquiera.
                  </>
                ) : assignGrupo === "MOTO" ? (
                  <>
                    Dígito de preferencia: <b>Inicia en {preferredDigit}</b> (ej. ABC{preferredDigit}2D o
                    ABC{preferredDigit}2) — solo guía para elegir la placa; puedes asignar esa u otra cualquiera.
                  </>
                ) : (
                  <>
                    Dígito de preferencia: <b>termina en {preferredDigit}</b> — solo guía para elegir la
                    placa; puedes asignar esa u otra cualquiera.
                  </>
                )}
              </div>
            )}
            {/* HU #12852 (Feature #12846) — único campo de placa: el backend siempre reserva fuera de
                rango (HU-A1), así que ya no hay selector de modo en-rango/fuera-de-rango. */}
            <PlacaOtField
              idPrefix="asignar-placa"
              label="Placa"
              value={plateInput}
              onChange={setPlateInput}
              grupo={assignGrupo}
              ayudaSinGrupo="Formatos: ABC123 (carro), ABC12D (moto), 123ABC (motocarro), R12345 (remolque), S12345 (semirremolque) o MC029554 (maquinaria). Se validará que no esté registrada y quedará en el inventario de la compañía."
              className="mt-4"
            />
            <div className="mt-5 flex gap-3">
              <button type="button" className={buttonClass({ variant: "secondary", className: "flex-1" })} onClick={() => setAssignTarget(null)} disabled={acting}>Cancelar</button>
              <button type="button" className={buttonClass({ className: "flex-1" })} disabled={acting || !assignPlacaLista} onClick={() => void confirmAssignPlate()}>{acting ? "Procesando…" : "Asignar"}</button>
            </div>
          </div>
        </div>
      )}

      {revokeTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Liberar placa"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="devolucion" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Liberar placa</h2>
            </FranjaDialogo>
            <p className="mt-1 text-xs opacity-70">
              El trámite vuelve a Preasignación para asignarle otra placa. La placa actual queda liberada en el inventario.
            </p>
            <p className="mt-2 text-sm opacity-80">{revokeTarget.referenceNumber}{revokeTarget.placa ? ` · ${revokeTarget.placa}` : ""}</p>
            <textarea
              className={`mt-3 ${OT_INPUT_CLS}`}
              rows={3}
              value={revokePlateReason}
              onChange={(e) => setRevokePlateReason(e.target.value)}
              placeholder="Motivo para liberar la placa…"
              aria-label="Motivo para liberar la placa"
            />
            <div className="mt-5 flex gap-3">
              <button type="button" className={buttonClass({ variant: "secondary", className: "flex-1" })} onClick={() => setRevokeTarget(null)} disabled={acting}>Cancelar</button>
              <button type="button" className={buttonClass({ variant: "navy", className: "flex-1 bg-destructive text-destructive-foreground hover:bg-destructive/90" })} disabled={acting || !revokePlateReason.trim()} onClick={() => void confirmRevokePlate()}>{acting ? "Liberando…" : "Liberar placa"}</button>
            </div>
          </div>
        </div>
      )}

      {/* HU #12577 (Feature #12565) AC1/AC2 — decidir (aprobar/rechazar) la solicitud de
          revocatoria activa radicada por el gestor (HU #12572) sobre este trámite Aprobado. */}
      {decideRevocationTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Decidir revocatoria"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="mazo" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Decidir revocatoria</h2>
            </FranjaDialogo>
            <p className="mt-2 text-sm opacity-80">Trámite {decideRevocationTarget.referenceNumber}</p>
            <p className="mt-2 text-xs opacity-70">
              El gestor solicitó revocar este trámite. Aprobar lo revoca; rechazar lo deja Aprobado
              para que el gestor pueda reintentar.
            </p>

            {/* Feature #12565 — motivo + soporte que cargó el gestor al solicitar: antes de esto el
                OT decidía sin poder verlos. */}
            <div
              className="mt-3 rounded-xl border p-3 text-xs"
              style={{ borderColor: "var(--border)", background: "color-mix(in srgb, var(--color-flit-brand) 5%, transparent)" }}
            >
              <p className="font-semibold" style={{ color: "var(--color-flit-primary)" }}>
                Motivo de la solicitud
              </p>
              {decideRevocationDetailLoading ? (
                <p className="mt-1 opacity-60">Cargando…</p>
              ) : (
                <p className="mt-1 whitespace-pre-wrap opacity-80">
                  {decideRevocationDetail?.reason?.trim() || "El gestor no registró un motivo."}
                </p>
              )}
              <button
                type="button"
                onClick={() => void handleVerSoporteRevocatoria()}
                disabled={decideRevocationDetailLoading || !decideRevocationDetail?.supportDocumentId}
                className="mt-2 font-semibold underline disabled:cursor-not-allowed disabled:opacity-50"
                style={{ color: "var(--color-flit-brand)" }}
              >
                Ver documento de soporte (PDF)
              </button>
            </div>

            <fieldset className="mt-4">
              <legend className="text-xs font-semibold" style={{ color: "var(--color-flit-primary)" }}>Decisión</legend>
              {/* Selector de modo, NO un botón de acción: fondo tenue en vez del mismo azul/rojo
                  sólido del botón de confirmar de abajo, para que no se lean como "dos aprobar". */}
              <div
                className="mt-2 flex gap-1 rounded-xl border p-1 text-xs font-semibold"
                style={{ borderColor: "var(--border)" }}
                role="group"
                aria-label="Decisión sobre la solicitud de revocatoria"
              >
                <button
                  type="button"
                  aria-pressed={decideRevocationMode === "approve"}
                  onClick={() => {
                    setDecideRevocationMode("approve");
                    setDecideRevocationFieldError(null);
                  }}
                  className="flex-1 rounded-lg px-3 py-1.5"
                  style={
                    decideRevocationMode === "approve"
                      ? { background: "color-mix(in srgb, var(--color-flit-brand) 12%, transparent)", color: "var(--flit-brand-ink)" }
                      : { color: "var(--muted-foreground)" }
                  }
                >
                  Aprobar
                </button>
                <button
                  type="button"
                  aria-pressed={decideRevocationMode === "reject"}
                  onClick={() => setDecideRevocationMode("reject")}
                  className="flex-1 rounded-lg px-3 py-1.5"
                  style={
                    decideRevocationMode === "reject"
                      ? { background: "var(--badge-danger-bg)", color: "var(--destructive)" }
                      : { color: "var(--muted-foreground)" }
                  }
                >
                  Rechazar
                </button>
              </div>
            </fieldset>

            <label className="mt-4 block text-xs font-semibold" style={{ color: "var(--color-flit-primary)" }}>
              Motivo {decideRevocationMode === "reject" ? "(obligatorio)" : "(opcional)"}
              <textarea
                className={`mt-1 ${OT_INPUT_CLS}`}
                rows={3}
                value={decideRevocationReason}
                onChange={(e) => {
                  setDecideRevocationReason(e.target.value);
                  if (decideRevocationFieldError) setDecideRevocationFieldError(null);
                }}
                placeholder={
                  decideRevocationMode === "reject"
                    ? "Indica por qué se rechaza la solicitud de revocatoria…"
                    : "Motivo de la aprobación (opcional)…"
                }
                aria-label={
                  decideRevocationMode === "reject"
                    ? "Motivo del rechazo de la revocatoria"
                    : "Motivo de la aprobación de la revocatoria"
                }
                aria-invalid={decideRevocationFieldError ? true : undefined}
                aria-describedby={decideRevocationFieldError ? "decide-revocation-reason-error" : undefined}
              />
            </label>
            {decideRevocationFieldError && (
              <p
                id="decide-revocation-reason-error"
                role="alert"
                className="mt-1 text-[11px] font-medium"
                style={{ color: "var(--destructive)" }}
              >
                {decideRevocationFieldError}
              </p>
            )}

            <div className="mt-5 flex gap-3">
              <button
                type="button"
                className={buttonClass({ variant: "secondary", className: "flex-1" })}
                onClick={() => {
                  setDecideRevocationTarget(null);
                  setDecideRevocationReason("");
                  setDecideRevocationFieldError(null);
                }}
                disabled={acting}
              >
                Cancelar
              </button>
              <button
                type="button"
                className={decideRevocationMode === "reject" ? buttonClass({ variant: "navy", className: "flex-1 bg-destructive text-destructive-foreground hover:bg-destructive/90" }) : buttonClass({ className: "flex-1" })}
                disabled={acting}
                onClick={() => void confirmDecideRevocation()}
              >
                {acting
                  ? "Procesando…"
                  : decideRevocationMode === "reject"
                    ? "Confirmar rechazo"
                    : "Aprobar revocatoria"}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* HU #12167 (Feature #12156) — corregir la placa dentro de la ventana de 1 hora. El ítem del
          menú ya llega deshabilitado con el motivo cuando no aplica (ver plateUpdateWindow); este
          modal solo se abre cuando SÍ aplica. */}
      {updatePlateTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Actualizar placa"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="lapiz" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Corregir placa</h2>
            </FranjaDialogo>
            <p className="mt-2 text-sm opacity-80">
              Trámite {updatePlateTarget.referenceNumber} · placa actual {updatePlateTarget.placa?.trim() || "—"}
            </p>
            <p className="mt-2 text-xs opacity-70">
              Solo se puede usar una vez, dentro de la hora siguiente a la asignación original.
            </p>
            {/* HU #12168 — tiempo restante EN VIVO (tick de 1s mientras el modal está abierto). */}
            {updatePlateTarget.plateAssignedAt && (
              <p
                className="mt-2 text-sm font-semibold"
                style={{ color: plateWindowJustExpired ? "var(--destructive)" : "var(--color-flit-brand)" }}
              >
                {plateWindowJustExpired
                  ? "La ventana de 1 hora venció mientras tenías este cuadro abierto."
                  : `Tiempo restante: ${plateUpdateRemainingLabel(updatePlateTarget.plateAssignedAt)}`}
              </p>
            )}
            <PlacaOtField
              idPrefix="corregir-placa"
              label="Placa correcta"
              value={updatePlateInput}
              onChange={setUpdatePlateInput}
              grupo={updateGrupo}
              className="mt-3"
            />
            <div className="mt-5 flex gap-3">
              <button type="button" className={buttonClass({ variant: "secondary", className: "flex-1" })} onClick={() => setUpdatePlateTarget(null)} disabled={acting}>Cancelar</button>
              <button type="button" className={buttonClass({ className: "flex-1" })} disabled={acting || !updatePlacaLista || plateWindowJustExpired} onClick={() => void confirmUpdatePlate()}>{acting ? "Procesando…" : "Corregir"}</button>
            </div>
          </div>
        </div>
      )}

      {rejectTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Rechazar trámite"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="alerta" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Motivo del rechazo</h2>
            </FranjaDialogo>

            {/* Causales del catálogo: varias son válidas y esperadas. Un expediente puede llegar
                con improntas borrosas, sin impronta y sin pago de impuestos a la vez, y el gestor
                necesita saberlo todo para subsanar. */}
            {rejectReasonCatalog.length > 0 && (
              <fieldset className="mt-4" data-testid="reject-reason-catalog">
                <legend className="text-xs font-semibold text-foreground">
                  ¿Qué falló? Marca todo lo que aplique
                </legend>
                <div className="mt-2 flex flex-col gap-1.5">
                  {rejectReasonCatalog.map((reason) => (
                    <label
                      key={reason.id}
                      className="flex items-start gap-2 text-xs text-foreground"
                    >
                      <input
                        type="checkbox"
                        className="mt-0.5"
                        checked={rejectReasonIds.includes(reason.id)}
                        onChange={() => toggleRejectReason(reason.id)}
                      />
                      <span>{reason.description}</span>
                    </label>
                  ))}
                </div>
              </fieldset>
            )}
            {rejectCatalogError && (
              <p className="mt-3 text-[11px] text-[var(--badge-warning-fg)]">
                {rejectCatalogError}
              </p>
            )}

            <label className="mt-4 block text-xs font-semibold text-foreground">
              Observación para quien va a subsanar
            </label>
            {/* El texto libre NO lo sustituyen las causales: la causal dice QUÉ falló y esto dice
                CÓMO corregirlo — qué documento exactamente, qué dato no cuadra. */}
            <textarea
              className={`mt-2 ${OT_INPUT_CLS}`}
              rows={3}
              placeholder="Indica qué debe corregirse y con qué detalle"
              value={rejectReason}
              onChange={(e) => setRejectReason(e.target.value)}
            />
            <div className="mt-5 flex gap-3">
              <button
                type="button"
                className={buttonClass({ variant: "secondary", className: "flex-1" })}
                onClick={() => setRejectTarget(null)}
                disabled={acting}
              >
                Cancelar
              </button>
              <button
                type="button"
                className={buttonClass({ variant: "navy", className: "flex-1 bg-destructive text-destructive-foreground hover:bg-destructive/90" })}
                disabled={acting || !rejectReason.trim()}
                onClick={() => void confirmReject()}
              >
                Confirmar rechazo
              </button>
            </div>
          </div>
        </div>
      )}

      {ltTarget && (
        <div
          className={`fixed inset-0 z-[1200] flex items-center justify-center px-4 ${DIALOGO_VELO_CLS}`}
          role="dialog"
          aria-modal="true"
          aria-label="Adjuntar Licencia de Tránsito"
        >
          <div className={`w-full max-w-md max-h-[90dvh] overflow-y-auto overscroll-contain p-6 ${DIALOGO_PANEL_CLS}`}>
            <FranjaDialogo icono="archivo-subir" className="-mx-6 -mt-6 mb-4">
              <h2 className={`text-lg font-semibold ${DIALOGO_TITULO_CLS}`}>Adjuntar Licencia de Tránsito (LT)</h2>
            </FranjaDialogo>
            <p className="mt-2 text-sm opacity-80">{ltTarget.referenceNumber}</p>
            <div className="mt-4">
              <LtPdfDropzone
                file={ltFile}
                onFile={(f) => void seleccionarLt(f)}
                disabled={acting}
                ariaLabel="Archivo de la Licencia de Tránsito"
              />
            </div>
            <p className="mt-1 text-[11px] opacity-60">
              Reemplaza la LT previa si existe; regenera el consolidado para incluirla.
            </p>
            <LtOcrPanel estado={ltOcr} tramite={ltTarget} />
            <div className="mt-5 flex gap-3">
              <button
                type="button"
                className={buttonClass({ variant: "secondary", className: "flex-1" })}
                onClick={() => {
                  setLtTarget(null);
                  setLtFile(null);
                  setLtOcr(null);
                }}
                disabled={acting}
              >
                Cancelar
              </button>
              <button
                type="button"
                className={buttonClass({ className: "flex-1" })}
                disabled={acting || !ltFile || ltOcr?.fase === "analizando"}
                onClick={() => void confirmAdjuntarLt()}
              >
                {acting
                  ? "Adjuntando…"
                  : ltOcr?.fase === "analizando"
                    ? "Analizando la LT…"
                    : COPY.E02}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* HU #11930 — modal de detalle del trámite; la sección Documentos absorbió el antiguo
          modal del expediente (HU #10705), que se abría encima de este. */}
      <ClientProcedureDetailModal
        open={!!detailProcedure}
        procedure={detailProcedure}
        onClose={() => {
          setDetailProcedure(null);
          setDetailInitialPanel(null);
          setDetailInitialHilo(null);
        }}
        scope={scope}
        readOnly={isReadOnly}
        initialSection={detailSection}
        initialPanel={detailInitialPanel}
        initialHilo={detailInitialHilo}
        // HU #12062 — LOS MISMOS manejadores que recibe la tabla: decidir desde el detalle abre el
        // mismo diálogo que decidir desde la fila, sin una segunda vía de aprobación.
        onApprove={(row) => {
          setLtFile(null);
          setLtOcr(null);
          setApproveTarget(row);
        }}
        onReject={(row) => void openReject(row)}
        onAssignPlate={!isReadOnly && !superAdmin ? openAssignPlate : undefined}
        showApprovalActions={!isReadOnly && !superAdmin}
        onPedirDevolucionEstado={
          !isReadOnly && !superAdmin ? (row) => setPedirDevolucionTarget(row) : undefined
        }
      />

      {/* HU #15124 — pedir devolver estado (organismo de tránsito). */}
      {pedirDevolucionTarget ? (
        <PedirDevolverEstadoModal
          open
          procedure={pedirDevolucionTarget}
          scope={scope}
          onClose={() => setPedirDevolucionTarget(null)}
          onSuccess={(gestorNombre) => {
            const targetId = pedirDevolucionTarget.id;
            show(
              `La solicitud fue registrada y se notificará al buzón de operaciones. La asignación no cambió: sigue ${gestorNombre ?? "el gestor asignado"}.`,
              "success",
            );
            setPedirDevolucionTarget(null);
            fetchOtClientProcedure(targetId, undefined, scope)
              .then((fresh) => {
                if (fresh) {
                  setRows((prev) => prev.map((r) => (r.id === fresh.id ? fresh : r)));
                  setDetailProcedure((prev) => (prev?.id === fresh.id ? fresh : prev));
                }
              })
              .catch(() => { /* La acción ya se persistió; la bandeja se sincroniza en el próximo ciclo */ });
          }}
        />
      ) : null}

      {/* HU #15125 — decidir devolución de estado (super admin). */}
      {decidirDevolucionTarget ? (
        <DecidirDevolucionEstadoModal
          open
          procedure={decidirDevolucionTarget}
          scope={scope}
          onClose={() => setDecidirDevolucionTarget(null)}
          onSuccess={(decision) => {
            const targetId = decidirDevolucionTarget.id;
            const estadoActual = decidirDevolucionTarget.status;
            if (decision === "aprobar") {
              const fraseFur =
                estadoActual === "aprobado"
                  ? " El Formulario Único de esta aprobación ya no es el documento vigente."
                  : "";
              show(`Devolución aprobada.${fraseFur}`, "success");
            } else {
              show("Solicitud de devolución rechazada.", "success");
            }
            setDecidirDevolucionTarget(null);
            fetchOtClientProcedure(targetId, undefined, scope)
              .then((fresh) => {
                if (fresh) {
                  setRows((prev) => prev.map((r) => (r.id === fresh.id ? fresh : r)));
                  setDetailProcedure((prev) => (prev?.id === fresh.id ? fresh : prev));
                }
              })
              .catch(() => { /* La acción ya se persistió; la bandeja se sincroniza en el próximo ciclo */ });
          }}
        />
      ) : null}

      {/* Previsualización inline del consolidado (botón "Ver consolidado" de la tabla) */}
      <DocumentPreviewModal
        open={preview.open}
        onClose={closePreview}
        title={preview.title}
        mimetype={preview.mimetype}
        url={preview.url}
        loading={preview.loading}
        error={preview.error}
        onDownload={preview.download ? () => void handlePreviewDownload() : undefined}
        // Bug #14912 — el visor abre otra pestaña (el navegador guardaría el PDF con un GUID): el
        // aviso de esta pantalla ofrece «Descargar» con el nombre del servidor.
        descargaEnAviso
        visorUrl={preview.visorUrl ?? null}
        notice={
          preview.radicadoEn || preview.definitivo || preview.fallo ? (
            <div className="space-y-2">
              {preview.radicadoEn ? <AvisoMaestroRadicado radicadoEn={preview.radicadoEn} /> : null}
              {preview.definitivo ? <AvisoDocumentoFinal /> : null}
              {/* HU #12799 (AC3) — el maestro servido es el anterior: fallo + fecha disponible. */}
              {preview.fallo ? (
                <AvisoFalloRegeneracion
                  fallo={preview.fallo.detalle}
                  generadoEn={preview.fallo.generadoEn}
                />
              ) : null}
            </div>
          ) : undefined
        }
      />
    </div>
  );
}
