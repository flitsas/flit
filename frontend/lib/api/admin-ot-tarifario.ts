// HU #15295, #15296, #15318 y #15319 (Feature #15281, Épica #15203) — SuperAdmin: tarifario de compañía por organismo y año.
// Contrato: contracts/openapi/core-api.v1.yaml (CompanyTariffYear, OtTariffImport, OtTariffRow). Los campos opcionales
// (`?`) son los que el servidor aún no publica: si faltan, la pantalla no los pinta.
// No usa `apiFetch` porque convierte `{ "error": "..." }` de un 422 en una validación vacía y pierde el código.
import { isReauthenticating } from "@flit/auth/client";
import { clearToken, emitSessionExpired } from "@/lib/auth/session";
import { getToken, resolveApiUrl } from "./client";
import { ApiError } from "./types";

const ANIOS = "/api/v1/admin/plataforma/company-tariff-years";
export const RUTA_PLANTILLA_TARIFARIO = "/api/v1/admin/plataforma/ot-tariff-template";

export const TEXTO_SIN_ACCESO_TARIFARIO = "No tienes permiso para administrar el tarifario de este organismo.";
export const TEXTO_PREVIEW_DESACTUALIZADA =
  "El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.";
const TEXTO_SESION = "Tu sesión expiró. Vuelve a iniciar sesión.";
const GENERICO = "No se pudo completar la solicitud. Inténtalo de nuevo.";

export interface AnioTarifario {
  id: string;
  year: number;
  createdAt: string;
}

export interface AniosTarifario {
  timeZone: string;
  currentYear: number;
  items: AnioTarifario[];
}

export interface ConteoControl {
  ok: number;
  sinDesglose: number;
  totalEnCero: number;
  faltaTotal: number;
  revisar: number;
}

export type OrigenRegistro = "import" | "import_edited" | "manual";
export type AplicaCobro = "SI" | "NO_APLICA" | "POR_CONFIRMAR";
export type TipoValorCobro = "FIJO" | "POR_ANIO" | "PORCENTAJE_AVALUO" | "SEGUN_LIQUIDACION";

/** Cobro adicional que trae un Excel, todavía sin guardar. No entra en ningún TOTAL. */
export interface CobroDelArchivo {
  concept: string;
  applies: AplicaCobro;
  proceduresText: string | null;
  /** `TODAS` o el código de la clase. */
  vehicleClassCode: string;
  valueType: TipoValorCobro;
  /** Pesos enteros; `null` = valor por confirmar. */
  amountCop: number | null;
  /** Fracción del avalúo: `0.01` es 1 %. */
  rate: number | null;
  observation: string | null;
  isNotice: boolean;
}

export interface OtAdditionalCharge extends CobroDelArchivo {
  id: string;
  transitOfficeId: string;
  year: number;
  vehicleTariffClassId: string | null;
  origin: OrigenRegistro;
  updatedAt?: string;
  rowVersion: number;
}

export interface CobrosAdicionales {
  transitOfficeId: string;
  year: number;
  items: OtAdditionalCharge[];
}

/** Datos que se envían al crear o reemplazar un cobro. */
export type DatosCobro = Pick<
  OtAdditionalCharge,
  | "concept"
  | "applies"
  | "proceduresText"
  | "vehicleTariffClassId"
  | "valueType"
  | "amountCop"
  | "rate"
  | "observation"
>;

/** Registro creado o editado a mano que la carga cambia o retira. */
export interface CambioManual {
  kind: "row" | "charge";
  id: string;
  action: "update" | "retire";
  origin: OrigenRegistro;
  label: string;
  changedFields: string[];
  currentTotalCop: number | null;
  newTotalCop: number | null;
  /** Solo en cobros: fracción del avalúo, como `rate`. */
  currentRate?: number | null;
  newRate?: number | null;
}

export interface OtTariffImport {
  id: string;
  importId: string;
  transitOfficeId: string;
  year: number;
  sourceFilename: string;
  sourceTitle: string;
  sourceOfficeCode: string;
  status: "preview" | "confirmed" | "rejected";
  rowCount: number;
  insertedCount: number;
  updatedCount: number;
  retiredCount: number;
  sinTipoActivoCount: number;
  varianteCount: number;
  createdAt: string;
  confirmedAt: string | null;
  controlNoOkCount?: number;
  tipoNoReconocidoCount?: number;
  isStale?: boolean;
  controlCounts?: ConteoControl;
  unrecognizedTypes?: { value: string; rowCount: number }[];
  /** `true` si hay más valores no reconocidos que los que vienen en `unrecognizedTypes`. */
  unrecognizedTypesTruncated?: boolean;
  sourceFormat?: "single_sheet" | "workbook";
  /** `null` si el archivo no tiene hoja de cobros. */
  additionalChargeCount?: number | null;
  additionalCharges?: CobroDelArchivo[] | null;
  taxFlag?: { fileValue: "SI" | "NO" | "POR_CONFIRMAR" | null; currentValue: boolean; willChange: boolean };
  manualUpdatedCount?: number;
  manualRetiredCount?: number;
  manualChanges?: CambioManual[];
  manualChangesTruncated?: boolean;
  warnings?: { code: string; count: number }[];
}

export interface OtTariffRow {
  id: string;
  transitOfficeId: string;
  year: number;
  templateProcedureCode: string;
  procedureName: string | null;
  /** Vacía en la fila base. */
  variant: string;
  vehicleTariffClassId: string;
  vehicleClassCode: string;
  documentName: string | null;
  flitTypeRaw: string;
  procedureTypeId: string | null;
  /** Conceptos en pesos enteros; `null` = NO APLICA. */
  organismRightsCop: number | null;
  ministryRightsCop: number | null;
  runtRightsCop: number | null;
  cuplCop: number | null;
  licenseOrPlateCop: number | null;
  plateSpeciesCop: number | null;
  plateIssueCop: number | null;
  provisionalPermitCop: number | null;
  taxiStickersCop: number | null;
  operationCardCop: number | null;
  totalCop: number | null;
  conceptsSumCop: number | null;
  controlStatus: string;
  sourcePage: string | null;
  observation: string | null;
  rowVersion: number;
  flitTypeRecognized?: boolean;
  isQuotable?: boolean;
  origin?: OrigenRegistro;
  updatedAt?: string;
}

/**
 * Datos que se envían al crear o reemplazar una fila (HU #15319). El tipo, la suma, el CONTROL y el origen los pone el
 * servidor.
 */
export type DatosFila = Pick<
  OtTariffRow,
  | "templateProcedureCode"
  | "procedureName"
  | "vehicleTariffClassId"
  | "documentName"
  | "flitTypeRaw"
  | "organismRightsCop"
  | "ministryRightsCop"
  | "runtRightsCop"
  | "cuplCop"
  | "licenseOrPlateCop"
  | "plateSpeciesCop"
  | "plateIssueCop"
  | "provisionalPermitCop"
  | "taxiStickersCop"
  | "operationCardCop"
  | "totalCop"
  | "sourcePage"
  | "observation"
> & { variant: string | null };

/** Lo que se puede elegir al escribir una fila: solo valores activos. */
export interface OpcionesTarifario {
  procedureCodes: { code: string; name: string }[];
  vehicleClasses: { id: string; code: string; name: string }[];
  /** Tipos activos, más `SIN TIPO ACTIVO` y `VARIANTE`. */
  flitTypes: { code: string; name: string }[];
}

export interface FilasTarifario {
  transitOfficeId: string;
  year: number;
  chargesTaxOrSemaforizacion: boolean;
  items: OtTariffRow[];
}

/** Ajustes del organismo en un año. */
export interface AjustesTarifario {
  id: string;
  transitOfficeId: string;
  year: number;
  chargesTaxOrSemaforizacion: boolean;
}

/** Celda rechazada del Excel. El servidor manda como máximo {@link MAX_DETALLES}. */
export interface DetalleCelda {
  sheet?: string | null;
  row?: number | null;
  column?: string | null;
  reason?: string | null;
}

export const MAX_DETALLES = 50;

interface CuerpoError {
  error?: unknown;
  code?: unknown;
  reason?: unknown;
  details?: unknown;
}

const base = (transitOfficeId: string, year: number) =>
  `/api/v1/admin/transit-offices/${encodeURIComponent(transitOfficeId)}/tariffs/${year}`;

async function leerCuerpo(response: Response): Promise<CuerpoError | null> {
  try {
    const cuerpo: unknown = await response.json();
    return cuerpo && typeof cuerpo === "object" ? (cuerpo as CuerpoError) : null;
  } catch {
    return null;
  }
}

/** Petición con sesión que conserva el cuerpo del error (código y `details`) en `ApiError.body`. */
export async function solicitar<T>(
  method: "GET" | "POST" | "PUT" | "PATCH" | "DELETE",
  path: string,
  init: { json?: unknown; form?: FormData; signal?: AbortSignal } = {},
): Promise<T> {
  // La app va camino al hub por una sesión nueva: la página está por recargarse (mismo criterio que `apiFetch`).
  if (isReauthenticating()) return new Promise<T>(() => {});

  const headers: Record<string, string> = {};
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  if (init.json !== undefined) headers["Content-Type"] = "application/json";

  let response: Response;
  try {
    response = await fetch(resolveApiUrl(path), {
      method,
      headers,
      body: init.form ?? (init.json === undefined ? undefined : JSON.stringify(init.json)),
      signal: init.signal,
    });
  } catch (error) {
    if (error instanceof DOMException && error.name === "AbortError") throw error;
    throw new ApiError(0, GENERICO);
  }
  if (response.ok) return (response.status === 204 ? undefined : await response.json()) as T;

  const cuerpo = await leerCuerpo(response);
  if (response.status === 401 && (cuerpo?.code === "SESSION_EXPIRED" || cuerpo?.error === "SESSION_DOMAIN_MISMATCH")) {
    clearToken();
    emitSessionExpired(typeof cuerpo.reason === "string" ? cuerpo.reason : undefined);
    if (isReauthenticating()) return new Promise<T>(() => {});
  }
  throw new ApiError(response.status, response.status === 401 ? TEXTO_SESION : GENERICO, cuerpo);
}

export function listarAniosTarifario(signal?: AbortSignal): Promise<AniosTarifario> {
  return solicitar<AniosTarifario>("GET", ANIOS, { signal });
}

export function crearAnioTarifario(year: number): Promise<AnioTarifario> {
  return solicitar<AnioTarifario>("POST", ANIOS, { json: { year } });
}

export function listarFilasTarifario(transitOfficeId: string, year: number, signal?: AbortSignal): Promise<FilasTarifario> {
  return solicitar<FilasTarifario>("GET", base(transitOfficeId, year), { signal });
}

export function listarCargasTarifario(
  transitOfficeId: string,
  year: number,
  signal?: AbortSignal,
): Promise<{ items: OtTariffImport[] }> {
  return solicitar<{ items: OtTariffImport[] }>("GET", `${base(transitOfficeId, year)}/imports`, { signal });
}

/** Detalle completo de una carga: el historial solo trae el resumen (HU #15318). */
export function obtenerCargaTarifario(
  transitOfficeId: string,
  year: number,
  importId: string,
  signal?: AbortSignal,
): Promise<OtTariffImport> {
  return solicitar<OtTariffImport>("GET", `${base(transitOfficeId, year)}/imports/${encodeURIComponent(importId)}`, { signal });
}

/** Sube el Excel y devuelve el lote sin publicar. El servidor también guarda los rechazos en el historial. */
export function previsualizarTarifario(
  transitOfficeId: string,
  year: number,
  archivo: File,
  signal?: AbortSignal,
): Promise<OtTariffImport> {
  const form = new FormData();
  form.append("file", archivo);
  return solicitar<OtTariffImport>("POST", `${base(transitOfficeId, year)}/imports/preview`, { form, signal });
}

/** Publica el lote. Reconfirmar un lote ya confirmado no duplica nada. */
export function confirmarTarifario(transitOfficeId: string, year: number, importId: string): Promise<OtTariffImport> {
  return solicitar<OtTariffImport>(
    "POST",
    `${base(transitOfficeId, year)}/imports/${encodeURIComponent(importId)}/confirm`,
  );
}

/** Corrige el TOTAL de una fila (HU #15296). La respuesta trae el `rowVersion` para la siguiente corrección. */
export function corregirTotalTarifario(
  transitOfficeId: string,
  year: number,
  rowId: string,
  cambio: { totalCop: number; rowVersion: number },
): Promise<OtTariffRow> {
  return solicitar<OtTariffRow>("PATCH", `${base(transitOfficeId, year)}/rows/${encodeURIComponent(rowId)}`, { json: cambio });
}

/** Catálogos del formulario de filas (HU #15319). Un servidor sin las rutas de filas responde 404. */
export function listarOpcionesTarifario(signal?: AbortSignal): Promise<OpcionesTarifario> {
  return solicitar<OpcionesTarifario>("GET", "/api/v1/admin/plataforma/ot-tariff-options", { signal });
}

const filaUna = (transitOfficeId: string, year: number, rowId: string) =>
  `${base(transitOfficeId, year)}/rows/${encodeURIComponent(rowId)}`;

export function crearFilaTarifario(transitOfficeId: string, year: number, datos: DatosFila): Promise<OtTariffRow> {
  return solicitar<OtTariffRow>("POST", `${base(transitOfficeId, year)}/rows`, { json: datos });
}

/** Reemplaza la fila completa. La respuesta trae el `rowVersion` para el siguiente cambio. */
export function actualizarFilaTarifario(
  transitOfficeId: string,
  year: number,
  rowId: string,
  datos: DatosFila & { rowVersion: number },
): Promise<OtTariffRow> {
  return solicitar<OtTariffRow>("PUT", filaUna(transitOfficeId, year, rowId), { json: datos });
}

export function retirarFilaTarifario(
  transitOfficeId: string,
  year: number,
  rowId: string,
  rowVersion: number,
): Promise<void> {
  return solicitar<void>("DELETE", `${filaUna(transitOfficeId, year, rowId)}?rowVersion=${rowVersion}`);
}

/** Guarda si el organismo cobra impuesto o semaforización en el año (HU #15296). */
export function guardarMarcaImpuesto(transitOfficeId: string, year: number, cobra: boolean): Promise<AjustesTarifario> {
  return solicitar<AjustesTarifario>("PUT", `${base(transitOfficeId, year)}/settings`, {
    json: { chargesTaxOrSemaforizacion: cobra },
  });
}

const cobros = (transitOfficeId: string, year: number) => `${base(transitOfficeId, year)}/additional-charges`;
const cobroUno = (transitOfficeId: string, year: number, chargeId: string) =>
  `${cobros(transitOfficeId, year)}/${encodeURIComponent(chargeId)}`;

/** Cobros adicionales vigentes del año (HU #15318). No forman parte del TOTAL de ninguna fila. */
export function listarCobrosAdicionales(
  transitOfficeId: string,
  year: number,
  signal?: AbortSignal,
): Promise<CobrosAdicionales> {
  return solicitar<CobrosAdicionales>("GET", cobros(transitOfficeId, year), { signal });
}

export function crearCobroAdicional(transitOfficeId: string, year: number, datos: DatosCobro): Promise<OtAdditionalCharge> {
  return solicitar<OtAdditionalCharge>("POST", cobros(transitOfficeId, year), { json: datos });
}

/** Reemplaza el cobro completo. La respuesta trae el `rowVersion` para el siguiente cambio. */
export function actualizarCobroAdicional(
  transitOfficeId: string,
  year: number,
  chargeId: string,
  datos: DatosCobro & { rowVersion: number },
): Promise<OtAdditionalCharge> {
  return solicitar<OtAdditionalCharge>("PUT", cobroUno(transitOfficeId, year, chargeId), { json: datos });
}

export function retirarCobroAdicional(
  transitOfficeId: string,
  year: number,
  chargeId: string,
  rowVersion: number,
): Promise<void> {
  return solicitar<void>("DELETE", `${cobroUno(transitOfficeId, year, chargeId)}?rowVersion=${rowVersion}`);
}

const TEXTOS_ERROR = new Map<string, string>([
  ["archivo_requerido", "Elige un archivo Excel para previsualizar."],
  [
    "archivo_invalido",
    "No se pudo leer el archivo como tarifario. Revisa que tenga la hoja Tarifas con los 21 encabezados de la plantilla, y el código y el año del organismo.",
  ],
  ["codigo_ot_no_coincide", "El código del organismo que trae el archivo no es el de este organismo."],
  ["anio_no_coincide", "El año del archivo no coincide con el año seleccionado."],
  ["codigo_tramite_desconocido", "El archivo trae un código de trámite que FLIT no reconoce."],
  ["clase_desconocida", "El archivo trae una clase que no está en el catálogo. Revisa Plataforma, Clases de tarifario."],
  ["grano_duplicado", "El archivo repite la misma combinación de trámite, variante y clase."],
  ["conflicto_concurrencia", "Otra persona cambió este tarifario al mismo tiempo. Vuelve a previsualizar el archivo."],
  ["anio_invalido", "El año tarifario no es válido."],
  ["anio_no_encontrado", "Ese año tarifario ya no existe. Elige otro."],
  ["organismo_no_encontrado", "No se encontró el organismo."],
  ["archivo_sin_filas", "El archivo no trae filas de tarifas."],
  ["celda_invalida", "Hay celdas que no se pueden leer. Corrígelas y vuelve a subir el archivo."],
  ["tipo_flit_duplicado", "Dos filas base usan el mismo tipo de trámite y la misma clase."],
  ["limite_filas", "El archivo supera las 2.000 filas."],
  ["hoja_organismo_incompleta", "Completa el código del organismo y el año en la hoja Organismo."],
  ["limite_cobros", "El archivo supera los 200 cobros adicionales."],
  ["cobro_duplicado", "Un cobro adicional está repetido."],
  ["lote_obsoleto", TEXTO_PREVIEW_DESACTUALIZADA],
  ["importacion_no_pendiente", "Esta vista previa ya no se puede confirmar."],
  ["importacion_no_encontrada", "No se encontró esa carga."],
  ["actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
]);

/** Código del contrato (`{ "error": "<codigo>" }`), si el error lo trae. */
export function codigoError(err: unknown): string | null {
  if (!(err instanceof ApiError)) return null;
  const codigo = (err.body as CuerpoError | null | undefined)?.error;
  return typeof codigo === "string" ? codigo : null;
}

/** El servidor negó el permiso. */
export const esSinPermiso = (err: unknown): boolean => err instanceof ApiError && err.status === 403;

export const esNoEncontrado = (err: unknown): boolean => err instanceof ApiError && err.status === 404;

/** Texto para la pantalla: por código; si no se conoce, por permiso o sesión; si no, `generico`. */
export function mensajeErrorTarifario(err: unknown, generico: string): string {
  const texto = TEXTOS_ERROR.get(codigoError(err) ?? "");
  if (texto) return texto;
  if (esSinPermiso(err)) return TEXTO_SIN_ACCESO_TARIFARIO;
  if (err instanceof ApiError && err.status === 401) return TEXTO_SESION;
  return generico;
}

/** Celdas con error de un 422; lista vacía si el servidor no las manda. */
export function detallesError(err: unknown): DetalleCelda[] {
  if (!(err instanceof ApiError)) return [];
  const detalles = (err.body as CuerpoError | null | undefined)?.details;
  return Array.isArray(detalles)
    ? detalles.filter((d): d is DetalleCelda => Boolean(d) && typeof d === "object")
    : [];
}
