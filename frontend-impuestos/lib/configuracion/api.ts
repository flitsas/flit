// Configuración de Impuestos en dos niveles (D-CONFIG; contracts/openapi/impuestos.v1.yaml 1.0.0, tag Configuracion):
// contractual (solo Super Admin, por PUT /backoffice/empresas/{id}/configuracion-contractual) y operativa (Administrador
// Impuestos, PUT /configuracion), con el máximo operativo ≤ contractual. Literales: x-flit-literales / x-flit-etiquetas.
import { apiFetch } from "@/lib/api";
import { RUTAS_BACKOFFICE } from "@/lib/backoffice/api";
import { ERRORES_EMPRESA } from "@/lib/errores";

export interface Departamento {
  codigo: string;
  nombre: string;
  activa?: boolean;
}

export interface ConfiguracionImpuestos {
  contractual: { maxRegistrosLote: number | null; departamentosHabilitados: string[] | null };
  operativa: { maxRegistrosLote: number | null; correosAviso: string[] };
  departamentosDisponibles: Departamento[];
}

export interface ConfiguracionOperativaEntrada {
  maxRegistrosLote: number | null;
  correosAviso: string[];
}

export interface ConfiguracionContractualEntrada {
  maxRegistrosLote: number | null;
  departamentosHabilitados: string[] | null;
}

/** Máximo absoluto del contrato (schema: maximum 5000). */
export const MAXIMO_ABSOLUTO_LOTE = 5000;

/** x-flit-literales.errores de las rutas de configuración (`{tope}` lo sustituye mensajeErrorFijo). */
export const ERRORES_CONFIGURACION: Readonly<Record<string, string>> = {
  TOPE_SUPERA_CONTRACTUAL: "El máximo por lote no puede superar el tope contractual de {tope}.",
  TOPE_INVALIDO: "El máximo por lote debe ser un entero mayor o igual que 1.",
  CORREO_INVALIDO: "Un correo no es válido.",
  DEPARTAMENTO_NO_DISPONIBLE: "Un departamento no está en la lista del proveedor.",
  APROVISIONAMIENTO_NO_LISTO: "La compañía todavía no puede liquidar porque su configuración con el proveedor no está lista.",
  ...ERRORES_EMPRESA,
  PRODUCTO_SUSPENDIDO: "Impuestos está suspendido para la compañía: solo lectura.",
};

const RUTA = "/configuracion";

export const obtenerConfiguracion = (empresa: string | null, signal?: AbortSignal) => apiFetch<ConfiguracionImpuestos>(RUTA, { signal, empresa });

/** PUT /configuracion. Desde el contrato 1.1.0 (delta 3) el PUT declara `?empresa`, obligatoria para el Super Admin. */
export const guardarConfiguracionOperativa = (entrada: ConfiguracionOperativaEntrada, empresa: string | null) =>
  apiFetch<ConfiguracionImpuestos>(RUTA, { method: "PUT", body: entrada, empresa });

export const guardarConfiguracionContractual = (tenantId: string, entrada: ConfiguracionContractualEntrada) =>
  apiFetch<ConfiguracionImpuestos>(RUTAS_BACKOFFICE.configuracionContractual(tenantId), { method: "PUT", body: entrada });

export interface ContactoRespaldo {
  direccion: string | null;
  correo: string | null;
  telefono: string | null;
}

export const obtenerContacto = (empresa: string | null, signal?: AbortSignal) =>
  apiFetch<ContactoRespaldo>(`${RUTA}/contacto`, { signal, empresa });

export const guardarContacto = (entrada: ContactoRespaldo, empresa: string | null) =>
  apiFetch<ContactoRespaldo>(`${RUTA}/contacto`, { method: "PUT", body: entrada, empresa });
