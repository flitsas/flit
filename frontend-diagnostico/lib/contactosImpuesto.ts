// D7/D8 (D8=a): contactos de liquidación del impuesto por departamento, administrados desde Diagnóstico. Viven en
// core-impuestos; el BFF de Diagnóstico los lee y escribe por gRPC con los permisos de configuración de Diagnóstico.
// Módulo único del contrato del BFF para estas rutas: diagnostico.v1.yaml 1.12.0, /configuracion/contactos-impuesto
// (1.12.0 agrega `departamentoDireccion` (código DANE) y `celular`, y el teléfono pasa a 7 dígitos) (listar 200 arreglo, crear 201, reemplazar 200, borrar 204, cobertura 200; errores 409 ErrorContactosImpuesto, 422
// ErrorRegla con `campo`, 404 CONTACTO_NO_ENCONTRADO y 503 IMPUESTOS_NO_DISPONIBLE).
import { ApiError, apiFetch } from "@/lib/api";

export interface ContactoImpuesto {
  id: string;
  nombre: string;
  aplicaTodos: boolean;
  departamentos: string[];
  direccion: string | null;
  /** Código DANE de dos dígitos del departamento de la dirección (^[0-9]{2}$) o null. */
  departamentoDireccion: string | null;
  correo: string | null;
  /** Teléfono fijo de 7 dígitos (^[0-9]{7}$) o null. */
  telefono: string | null;
  /** Celular de 1 a 10 dígitos (^[0-9]{1,10}$) o null. */
  celular: string | null;
}

export type ContactoImpuestoEntrada = Omit<ContactoImpuesto, "id">;

export interface CoberturaContactosImpuesto {
  totalDepartamentos: number;
  conContacto: number;
  usanGeneral: number;
  departamentos: Array<{ codigo: string; nombre: string; contactoId: string | null; contactoNombre: string | null }>;
}

const RUTA = "/configuracion/contactos-impuesto";

/** Textos fijos por `code` (los literales del BFF de Diagnóstico 1.12.0; el 503 no trae literal en el contrato). */
export const ERRORES_CONTACTOS: Readonly<Record<string, string>> = {
  DEPARTAMENTO_YA_CONFIGURADO: "Un departamento elegido ya tiene un contacto configurado.",
  CONTACTO_GENERAL_EXISTE: "Ya hay un contacto para todos los departamentos.",
  CONTACTO_SIN_DATOS: "Escribe al menos una dirección, un correo, un teléfono o un celular.",
  CONTACTO_SIN_DEPARTAMENTOS: "Elige al menos un departamento o marca «Todos los departamentos».",
  DEPARTAMENTO_NO_DISPONIBLE: "Un departamento elegido no tiene impuesto disponible.",
  CORREO_INVALIDO: "El correo no es válido.",
  TELEFONO_INVALIDO: "El teléfono debe tener 7 dígitos.",
  CELULAR_INVALIDO: "El celular debe tener máximo 10 dígitos.",
  VALOR_INVALIDO: "Un dato del contacto no es válido.",
  CONTACTO_NO_ENCONTRADO: "El contacto no existe.",
  IMPUESTOS_NO_DISPONIBLE: "La configuración de contactos no está disponible en este momento. Intenta más tarde.",
};

/** Campos del formulario que un 422 puede marcar (`ErrorRegla.campo` de core-impuestos). */
export type CampoContacto = "nombre" | "direccion" | "departamentoDireccion" | "correo" | "telefono" | "celular" | "departamentos";
const CAMPOS: ReadonlySet<string> = new Set<CampoContacto>(["nombre", "direccion", "departamentoDireccion", "correo", "telefono", "celular", "departamentos"]);

/** Campo del formulario que incumple la regla (422 con `campo`); null si no es uno del formulario. */
export function campoConError(e: unknown): CampoContacto | null {
  return e instanceof ApiError && e.status === 422 && e.campo && CAMPOS.has(e.campo) ? (e.campo as CampoContacto) : null;
}

/** Códigos DANE en conflicto de un 409 DEPARTAMENTO_YA_CONFIGURADO (ErrorContactosImpuesto.departamentos); vacío si no vienen. */
export function departamentosEnConflicto(e: unknown): string[] {
  if (!(e instanceof ApiError) || e.code !== "DEPARTAMENTO_YA_CONFIGURADO") return [];
  const lista = e.detalle?.departamentos;
  return Array.isArray(lista) ? lista.filter((d): d is string => typeof d === "string" && d.trim() !== "") : [];
}

export const listarContactosImpuesto = (signal?: AbortSignal) => apiFetch<ContactoImpuesto[]>(RUTA, { signal, cache: "no-store" });
export const coberturaContactosImpuesto = (signal?: AbortSignal) => apiFetch<CoberturaContactosImpuesto>(`${RUTA}/cobertura`, { signal, cache: "no-store" });
export const crearContactoImpuesto = (e: ContactoImpuestoEntrada) => apiFetch<ContactoImpuesto>(RUTA, { method: "POST", body: e });
export const actualizarContactoImpuesto = (id: string, e: ContactoImpuestoEntrada) => apiFetch<ContactoImpuesto>(`${RUTA}/${encodeURIComponent(id)}`, { method: "PUT", body: e });
export const eliminarContactoImpuesto = (id: string) => apiFetch<void>(`${RUTA}/${encodeURIComponent(id)}`, { method: "DELETE" });
