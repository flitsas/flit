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
  operativa: ConfiguracionOperativaEntrada;
  departamentosDisponibles: Departamento[];
}

/**
 * Operativa de la compañía. 1.4.0 (flota): ventana de «recibo por vencer» (B12, 1 a 90 días, 15 por defecto), umbral del
 * reproceso detenido (G4, minutos, 15 por defecto) y reliquidación después del vencimiento (G7, opt-in). Opcionales: un
 * backend 1.3.x no los manda; el PUT los reenvía tal como llegaron para no borrarlos.
 */
export interface ConfiguracionOperativaEntrada {
  maxRegistrosLote: number | null;
  correosAviso: string[];
  ventanaReciboPorVencerDias?: number;
  umbralReprocesoDetenidoMinutos?: number;
  /** G4: ventana de las alertas de fallas recientes, en horas (24 por defecto). */
  ventanaAlertasHoras?: number;
  /** G7 (D17): desactivada por defecto; quien la activa elige la frecuencia. */
  reliquidacionProgramada?: { activa: boolean; frecuenciaDias: number | null } | null;
}

export const VENTANA_POR_DEFECTO = 15;
export const UMBRAL_POR_DEFECTO = 15;
/** Opciones de «Frecuencia» de la reliquidación programada (G8). */
export const FRECUENCIAS_RELIQUIDACION = [1, 7, 15, 30] as const;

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
  // 1.4.0 (flota): B12, G4 y D2.
  VENTANA_INVALIDA: "La ventana debe estar entre 1 y 90 días",
  UMBRAL_INVALIDO: "El valor no es válido.",
  // D2 (x-flit-literales.errores 1.4.0). Con `departamentos` en el 409, la pestaña nombra los departamentos en conflicto.
  DEPARTAMENTO_YA_CONFIGURADO: "Uno o más departamentos ya tienen un contacto configurado.",
  CONTACTO_GENERAL_EXISTE: "Ya hay un contacto para todos los departamentos.",
  CONTACTO_SIN_DATOS: "Escribe al menos una dirección, un correo, un teléfono o un celular.",
  CONTACTO_SIN_DEPARTAMENTOS: "Elige al menos un departamento o marca «Todos los departamentos».",
  CONTACTO_NO_ENCONTRADO: "El contacto no existe.",
  TELEFONO_INVALIDO: "El teléfono debe tener 7 dígitos.",
  CELULAR_INVALIDO: "El celular debe tener máximo 10 dígitos.",
};

const RUTA = "/configuracion";

export const obtenerConfiguracion = (empresa: string | null, signal?: AbortSignal) => apiFetch<ConfiguracionImpuestos>(RUTA, { signal, empresa });

/** PUT /configuracion. Desde el contrato 1.1.0 (delta 3) el PUT declara `?empresa`, obligatoria para el Super Admin. */
export const guardarConfiguracionOperativa = (entrada: ConfiguracionOperativaEntrada, empresa: string | null) =>
  apiFetch<ConfiguracionImpuestos>(RUTA, { method: "PUT", body: entrada, empresa });

export const guardarConfiguracionContractual = (tenantId: string, entrada: ConfiguracionContractualEntrada) =>
  apiFetch<ConfiguracionImpuestos>(RUTAS_BACKOFFICE.configuracionContractual(tenantId), { method: "PUT", body: entrada });

// D6 (1.4.0): el contacto único de respaldo se retiró del contrato; los contactos por departamento viven en
// lib/flota/api.ts (/configuracion/contactos).
