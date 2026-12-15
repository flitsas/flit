import { fuenteHttpCargaDocumentos } from './fuente-http';
import { fuenteHttpLicenciasOt, type FuenteLicenciasOt } from './fuente-licencias';
import { TIPO_LOTE_LICENCIAS, type TipoLote } from './lote';
import type { LoteCreado, ResultadoSubidaZip } from './zip';
import type { LoteCarga } from './lote';
import type { ResultadoLote } from './resultado';
import type { DecisionRevision, ItemRevision, RevisionLote } from './revision';
import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ConfigCargaDocumentos,
  type ItemFaltantes,
  type RespuestaFaltantes,
} from './tipos';

/**
 * Épica #14676 · HU 5.1 — fuente de datos de la ventana de carga. La UI solo conoce esta interfaz:
 * la fuente real es `fuente-http.ts` (HU 5.2); la simulada sirve para pruebas — sin tocar componentes.
 */
export interface FuenteCargaDocumentos {
  obtenerConfig(signal?: AbortSignal): Promise<ConfigCargaDocumentos>;
  /** `tenantId`: compañía de la carga (Super Admin → `X-Tenant-Id`); sin él rige el tenant de la sesión. */
  obtenerFaltantes(
    instanceIds: readonly string[],
    signal?: AbortSignal,
    tenantId?: string,
  ): Promise<RespuestaFaltantes>;
  /** HU 5.3: `POST …/plantilla` → `plantilla-carga.zip`. */
  descargarPlantilla(
    instanceIds: readonly string[],
    signal?: AbortSignal,
    tenantId?: string,
  ): Promise<{ blob: Blob; filename: string }>;
  /** HU 5.3: crea el lote con `origen: zip` (idempotente por `claveIdempotencia`). */
  crearLoteZip(instanceIds: readonly string[], claveIdempotencia: string, tenantId?: string): Promise<LoteCreado>;
  /** HU 5.3: sube el zip al lote; `onProgreso` recibe 0..1. */
  subirZip(
    loteId: string,
    file: File,
    onProgreso: (fraccion: number) => void,
    signal?: AbortSignal,
    tenantId?: string,
  ): Promise<ResultadoSubidaZip>;
  /** HU 5.4: crea el lote «Por trámite» (`origen: porTramite`), idempotente por `claveIdempotencia`. */
  crearLotePorTramite(instanceIds: readonly string[], claveIdempotencia: string, tenantId?: string): Promise<LoteCreado>;
  /** HU 5.4: sube UN archivo del lote asignado a la fila `instanceId` (modo por trámite). */
  subirArchivoTramite(
    loteId: string,
    instanceId: string,
    file: File,
    signal?: AbortSignal,
    tenantId?: string,
  ): Promise<void>;
  /** HU 5.4: `POST …/iniciar` (202, idempotente): pasa el lote a la cola de análisis. */
  iniciarLote(loteId: string, tenantId?: string): Promise<void>;
  /** HU 5.4: `GET …/lotes/{id}`; un 404 sale como `ErrorCargaDocumentos` con `lote_no_encontrado`. */
  obtenerLote(loteId: string, signal?: AbortSignal, tenantId?: string): Promise<LoteCarga>;
  /** HU 5.4: `GET …/lotes/activo`; `null` si no hay (204). */
  obtenerLoteActivo(signal?: AbortSignal, tenantId?: string): Promise<LoteCarga | null>;
  /** HU 5.4: `POST …/cancelar` (204; también si ya estaba cancelado). 409 `lote_no_cancelable`. */
  cancelarLote(loteId: string, tenantId?: string): Promise<void>;
  /** HU 5.5: `GET …/lotes/{id}/revision`. 404 `lote_no_encontrado`, 409 `lote_no_listo` / `lote_expirado`. */
  obtenerRevision(loteId: string, signal?: AbortSignal, tenantId?: string): Promise<RevisionLote>;
  /** HU 5.5: `PATCH …/revision`; todo o nada (400 no guarda nada). Devuelve los ítems reevaluados. */
  guardarDecisiones(loteId: string, decisiones: readonly DecisionRevision[], tenantId?: string): Promise<ItemRevision[]>;
  /**
   * `GET …/lotes/{id}/archivos/{archivoId}/contenido`: el archivo temporal para el botón «Ver». 404 `lote_no_encontrado`,
   * 410 `archivo_no_disponible`, 415 `archivo_tipo_no_visible`.
   */
  obtenerContenidoArchivo(loteId: string, archivoId: string, signal?: AbortSignal, tenantId?: string): Promise<Blob>;
  /** HU 5.5 (ruta de la HU 3.4): `POST …/confirmar`. 404/405 mientras la ruta no exista. El resultado es de la HU 5.7. */
  confirmarLote(loteId: string, tenantId?: string): Promise<void>;
  /**
   * HU 5.7: `GET …/lotes/{id}/resultado` (HU #15006). 404 `lote_no_encontrado`; 409 `resultado_no_disponible`
   * (aún confirma, cancelado o fallido) y `lote_expirado`.
   */
  obtenerResultado(loteId: string, signal?: AbortSignal, tenantId?: string): Promise<ResultadoLote>;
  /**
   * HU 5.7: `POST …/lotes/{id}/reintentar` (202). Solo `completado_parcial` con motivos `error_almacenamiento` /
   * `error_tecnico`; 409 `lote_no_reintentable` / `lote_expirado`. 404/405 mientras la ruta no exista.
   */
  reintentarLote(loteId: string, tenantId?: string): Promise<void>;
}

/**
 * Fuente simulada: devuelve, para cada id, los faltantes básicos del contrato (§5.1). Determinista y
 * sin red, para desarrollar la UI y probarla. NO se usa con datos reales de negocio.
 */
export const fuenteSimulada: FuenteCargaDocumentos = {
  async obtenerConfig() {
    return CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO;
  },
  async obtenerFaltantes(instanceIds) {
    const items: ItemFaltantes[] = instanceIds.map((instanceId, i) => ({
      instanceId,
      procedureId: 'traspaso',
      id: instanceId,
      placa: null,
      vin: null,
      estado: 'borrador',
      faltantes: [
        {
          docTipo: i % 2 === 0 ? 'soat' : 'cedula_vendedor',
          label: i % 2 === 0 ? 'SOAT' : 'Cédula del vendedor',
          obligatorio: true,
          origen: 'checklist',
          cargableEnLote: true,
          motivoNoCargable: null,
          sugerenciaNombreArchivo: i % 2 === 0 ? 'soat.pdf' : 'cedula_vendedor.pdf',
          tieneOcr: true,
        },
      ],
      yaCargados: [],
    }));
    return { items, noDisponibles: [] };
  },
  async descargarPlantilla() {
    return { blob: new Blob(['zip'], { type: 'application/zip' }), filename: 'plantilla-carga.zip' };
  },
  async crearLoteZip() {
    return { id: 'lote-simulado', maxZipMb: CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO.maxZipMb };
  },
  async subirZip(_loteId, _file, onProgreso) {
    onProgreso(1);
    return { archivos: [{ instanceId: 'simulado' }], rechazados: [], totalArchivos: 1 };
  },
  async crearLotePorTramite() {
    return { id: 'lote-simulado', maxZipMb: CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO.maxZipMb };
  },
  async subirArchivoTramite() {},
  async iniciarLote() {},
  async obtenerLote(loteId) {
    return {
      id: loteId,
      estado: 'listo_revision',
      origen: 'porTramite',
      totalTramites: 1,
      avance: { archivosTotal: 1, archivosAnalizados: 1, archivosConError: 0, tramitesTotal: 1, archivosProcesados: 1 },
      venceSinActividadEn: null,
    };
  },
  async obtenerLoteActivo() {
    return null;
  },
  async cancelarLote() {},
  async obtenerRevision(loteId) {
    return { id: loteId, estado: 'listo_revision', ocrHabilitado: true, tramites: [], items: {}, orden: [] };
  },
  async guardarDecisiones() {
    return [];
  },
  async obtenerContenidoArchivo() {
    return new Blob(['%PDF'], { type: 'application/pdf' });
  },
  async confirmarLote() {},
  async obtenerResultado(loteId) {
    return {
      loteId,
      estado: 'completado',
      terminadoEn: null,
      expiraEn: null,
      resumen: { cargados: 0, noCargados: 0, reemplazados: 0, tramites: 0, tramitesCompletos: 0, tramitesConFaltantes: 0 },
      porTramite: [],
      porArchivo: [],
    };
  },
  async reintentarLote() {},
};

/** Fuente vigente de la ventana: la HTTP real (HU 5.2). La simulada queda solo para pruebas. */
let fuenteVigente: FuenteCargaDocumentos = fuenteHttpCargaDocumentos;
/** Fuente del lote de licencias del OT (HU #15067). */
let fuenteLicencias: FuenteLicenciasOt = fuenteHttpLicenciasOt;

/**
 * La fuente que corresponde al lote: sin tipo (o `documentos`) la de la compañía; `licencias_ot` la del OT. Con ella van la
 * revisión, el resultado y el seguimiento: cada tipo de lote tiene sus propias rutas y el servidor niega el cruce (404).
 */
export function obtenerFuenteCargaDocumentos(tipo?: TipoLote | null): FuenteCargaDocumentos {
  return tipo === TIPO_LOTE_LICENCIAS ? fuenteLicencias : fuenteVigente;
}

/** La fuente de licencias con sus métodos propios (crear lote y subir archivo sueltos). */
export function obtenerFuenteLicenciasOt(): FuenteLicenciasOt {
  return fuenteLicencias;
}

/** Solo para pruebas y para el cableado futuro: reemplaza la fuente vigente. */
export function usarFuenteCargaDocumentos(f: FuenteCargaDocumentos): void {
  fuenteVigente = f;
}

/** Solo para pruebas: reemplaza la fuente de licencias del OT. */
export function usarFuenteLicenciasOt(f: FuenteLicenciasOt): void {
  fuenteLicencias = f;
}
