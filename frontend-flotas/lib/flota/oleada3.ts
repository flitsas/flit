import { apiFetch } from "@/lib/api";

export interface NitEmpresaItem {
  nitBase: string;
  digitoVerificacion: string | null;
  razonSocial: string | null;
  activo: boolean;
  esPrincipal: boolean;
}

export interface ConfiguracionNits {
  modalidad: "mismo_nit" | "multi_nit";
  planCodigo: string;
  topeNits: number;
  nits: NitEmpresaItem[];
  actualizadoEn: string | null;
}

export const cargarConfigNits = (signal?: AbortSignal) => apiFetch<ConfiguracionNits>("/configuracion/nits", { signal });
export const guardarConfigNits = (body: Omit<ConfiguracionNits, "actualizadoEn">) =>
  apiFetch<ConfiguracionNits>("/configuracion/nits", { method: "PUT", body });

export interface SecretariaAgregado {
  secretaria: string;
  comparendos: number;
  placas: number;
  valor: number;
  coactivo: number;
}

export interface DepartamentoImpuestoAgregado {
  departamento: string;
  placas: number;
  conDeuda: number;
  coactivo: number;
  total: number;
}

export const cargarAgregadosPilares = (signal?: AbortSignal) =>
  apiFetch<{ topSecretarias: SecretariaAgregado[]; porDepartamento: DepartamentoImpuestoAgregado[] }>("/flota/monitores/agregados-pilares", { signal });

export interface MultaDetallada {
  numero: string;
  placa: string;
  fecha: string;
  valor: number;
  situacion: string;
  codigoInfraccion: string | null;
  descripcion: string | null;
  pendiente: boolean;
  coactivo: boolean;
  organismoTransito: string | null;
  modalidadCobro: string;
  saldoCero: boolean;
  consultadoEn: string | null;
  fotodeteccion: boolean;
}

export const cargarMultasPlaca = (placa: string, signal?: AbortSignal) =>
  apiFetch<{ placa: string; total: number; pendientes: number; valorPendiente: number; filas: MultaDetallada[] }>(
    `/flota/vehiculos/${encodeURIComponent(placa)}/multas`,
    { signal },
  );

export interface ImpuestoDetalladoPlaca {
  placa: string;
  disponible: boolean;
  situacion: string | null;
  conDeuda: boolean;
  totalAPagar: number | null;
  departamentoCodigo: string | null;
  departamentoNombre: string | null;
  consultadoEn: string | null;
}

export const cargarImpuestosPlaca = (placa: string, signal?: AbortSignal) =>
  apiFetch<ImpuestoDetalladoPlaca>(`/flota/vehiculos/${encodeURIComponent(placa)}/impuestos`, { signal });

export interface DetalleComparendoVivoResponse {
  encontrado: boolean;
  comparendo?: MultaDetallada;
  persona?: { tipoDocumento: string | null; numeroDocumento: string | null; nombre: string | null };
  direccionInfraccion?: string | null;
}

export const cargarDetalleComparendoVivo = (numero: string, placa: string) =>
  apiFetch<DetalleComparendoVivoResponse>(`/flota/comparendos/${encodeURIComponent(numero)}/detalle-vivo?placa=${encodeURIComponent(placa)}`);

export interface ResumenSeguimiento {
  ventanaDias: number;
  totalConsultasExternas: number;
  costoTotalEstimadoCop: number;
  porIntegracion: { integracion: string; consultas: number; costoEstimadoCop: number }[];
  serieDiaria: { dia: string; consultas: number }[];
}

export const cargarSeguimientoResumen = (dias = 30, signal?: AbortSignal) =>
  apiFetch<ResumenSeguimiento>(`/admin/seguimiento/resumen?dias=${dias}`, { signal });
