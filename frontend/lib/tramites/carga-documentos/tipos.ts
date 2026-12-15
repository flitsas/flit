/**
 * Épica #14676 · HU 5.1 — contrato de la carga masiva de documentos entre trámites, tal como lo
 * propone `docs/design/epica-14676-diseno-tecnico.md` §5. Es un espejo tipado: cuando el endpoint
 * real exista (HU 1.2) solo cambia la fuente (`fuente.ts`), no estos tipos ni la UI.
 */

/** `origen` de un faltante (§5.1). */
export type OrigenFaltante =
  | 'checklist'
  | 'prenda'
  | 'gravamen'
  | 'transformacion'
  | 'camara_comercio'
  | 'escritura';

export interface FaltanteDocumental {
  docTipo: string;
  label: string;
  obligatorio: boolean;
  origen: OrigenFaltante;
  /** `false` con `motivoNoCargable`: se muestra el aviso y el documento no se ofrece. */
  cargableEnLote: boolean;
  motivoNoCargable: string | null;
  sugerenciaNombreArchivo: string;
  tieneOcr: boolean;
}

export interface DocumentoYaCargado {
  docTipo: string;
  adjuntoId: string;
  filename: string;
  source: string;
  esFlito: boolean;
}

export interface ItemFaltantes {
  instanceId: string;
  procedureId: string;
  /** ID visible del trámite (p. ej. «FT1-0000101»). */
  id: string;
  placa: string | null;
  vin: string | null;
  estado: string;
  faltantes: FaltanteDocumental[];
  yaCargados: DocumentoYaCargado[];
}

export type CodigoNoDisponible = 'no_encontrado' | 'no_editable' | 'placa_ambigua';

export interface NoDisponible {
  instanceId: string | null;
  referencia: string | null;
  codigo: CodigoNoDisponible;
  motivo: string;
}

export interface RespuestaFaltantes {
  items: ItemFaltantes[];
  noDisponibles: NoDisponible[];
}

/** `GET /config` (§5, fila 1). */
export interface ConfigCargaDocumentos {
  ocrHabilitado: boolean;
  maxTramites: number;
  maxAdjuntoMb: number;
  maxZipMb: number;
  maxArchivos: number;
}

/** Valores por defecto del contrato, hasta que `GET /config` esté disponible. */
export const CONFIG_CARGA_DOCUMENTOS_POR_DEFECTO: ConfigCargaDocumentos = {
  ocrHabilitado: true,
  maxTramites: 100,
  maxAdjuntoMb: 20,
  maxZipMb: 200,
  maxArchivos: 500,
};

/** Un trámite marcado en el listado, con lo mínimo que esta HU necesita de la fila. */
export interface TramiteMarcado {
  id: string;
  referenceNumber: string;
  placa: string | null;
  estado: string;
  tenantId: string | null;
  companiaNombre: string | null;
  tipoNombre: string | null;
}
