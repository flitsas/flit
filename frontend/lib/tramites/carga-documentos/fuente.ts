import {
  CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO,
  type ConfigCargaDocumentos,
  type ItemFaltantes,
  type RespuestaFaltantes,
} from './tipos';

/**
 * Épica #14676 · HU 5.1 — fuente de datos de la ventana de carga. La UI solo conoce esta interfaz:
 * cuando el endpoint `POST /api/v1/tramites/carga-documentos/faltantes` (HU 1.2) esté expuesto, se
 * escribe una fuente HTTP y se cambia `fuenteVigente` — sin tocar componentes.
 */
export interface FuenteCargaDocumentos {
  obtenerConfig(signal?: AbortSignal): Promise<ConfigCargaDocumentos>;
  obtenerFaltantes(instanceIds: readonly string[], signal?: AbortSignal): Promise<RespuestaFaltantes>;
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
};

/** Fuente vigente de la ventana. Se cambia aquí al conectar el backend (HU 1.2). */
let fuenteVigente: FuenteCargaDocumentos = fuenteSimulada;

export function obtenerFuenteCargaDocumentos(): FuenteCargaDocumentos {
  return fuenteVigente;
}

/** Solo para pruebas y para el cableado futuro: reemplaza la fuente vigente. */
export function usarFuenteCargaDocumentos(f: FuenteCargaDocumentos): void {
  fuenteVigente = f;
}
