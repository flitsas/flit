// D7/D8 (D8=a): contactos de liquidación del impuesto por departamento, administrados desde Diagnóstico. Viven en
// core-impuestos; el BFF de Diagnóstico los lee y escribe por gRPC con los permisos de configuración de Diagnóstico.
// Módulo único del contrato del BFF para estas rutas: mientras el OpenAPI de diagnostico no las publique, la forma sale
// del plan de corrección de flota (§4, D2 y D8); si difiere, se ajusta solo aquí.
import { apiFetch } from "@/lib/api";

export interface ContactoImpuesto {
  id: string;
  nombre: string;
  aplicaTodos: boolean;
  departamentos: string[];
  direccion: string | null;
  correo: string | null;
  telefono: string | null;
}

export type ContactoImpuestoEntrada = Omit<ContactoImpuesto, "id">;

export interface CoberturaContactosImpuesto {
  totalDepartamentos: number;
  conContacto: number;
  usanGeneral: number;
  departamentos: Array<{ codigo: string; nombre: string; contactoId: string | null; contactoNombre: string | null }>;
}

const RUTA = "/configuracion/contactos-impuesto";

export const ERRORES_CONTACTOS: Readonly<Record<string, string>> = {
  DEPARTAMENTO_YA_CONFIGURADO: "Un departamento elegido ya tiene un contacto configurado.",
};

export const listarContactosImpuesto = (signal?: AbortSignal) => apiFetch<ContactoImpuesto[]>(RUTA, { signal, cache: "no-store" });
export const coberturaContactosImpuesto = (signal?: AbortSignal) => apiFetch<CoberturaContactosImpuesto>(`${RUTA}/cobertura`, { signal, cache: "no-store" });
export const crearContactoImpuesto = (e: ContactoImpuestoEntrada) => apiFetch<ContactoImpuesto>(RUTA, { method: "POST", body: e });
export const actualizarContactoImpuesto = (id: string, e: ContactoImpuestoEntrada) => apiFetch<ContactoImpuesto>(`${RUTA}/${encodeURIComponent(id)}`, { method: "PUT", body: e });
export const eliminarContactoImpuesto = (id: string) => apiFetch<void>(`${RUTA}/${encodeURIComponent(id)}`, { method: "DELETE" });
