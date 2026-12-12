import { fuenteHttpCargaDocumentos } from './fuente-http';
import type { LoteCreado, ResultadoSubidaZip } from './zip';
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
  ): Promise<ResultadoSubidaZip>;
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
};

/** Fuente vigente de la ventana: la HTTP real (HU 5.2). La simulada queda solo para pruebas. */
let fuenteVigente: FuenteCargaDocumentos = fuenteHttpCargaDocumentos;

export function obtenerFuenteCargaDocumentos(): FuenteCargaDocumentos {
  return fuenteVigente;
}

/** Solo para pruebas y para el cableado futuro: reemplaza la fuente vigente. */
export function usarFuenteCargaDocumentos(f: FuenteCargaDocumentos): void {
  fuenteVigente = f;
}
