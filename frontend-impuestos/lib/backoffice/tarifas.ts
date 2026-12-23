// Catálogo global de tarifas y beneficios por vigencia (contracts/openapi/impuestos.v1.yaml 1.4.0, tag Backoffice, G1):
// solo Super Admin. GET y PUT /backoffice/tarifas/{anio} y POST …/validar. Sin tramos de descuento (D3=c). Guardar deja
// el catálogo sin validar; la proyección (G2) solo corre sobre un catálogo validado. Literales: x-flit-literales.errores.
import { apiFetch } from "@/lib/api";
import { ERRORES_EMPRESA } from "@/lib/errores";

/** TarifaVigencia: tramo por rango de avalúo. `avaluoHasta` null = sin tope. */
export interface TarifaVigencia {
  avaluoDesde: number;
  avaluoHasta: number | null;
  /** Tarifa por mil del avalúo. */
  tarifaMilaje: number;
  fuente: string;
}

/** BeneficioVigencia. */
export interface BeneficioVigencia {
  codigo: string;
  descripcion: string;
  porcentaje: number;
  fuente: string;
}

/** CatalogoTarifasEntrada (additionalProperties: false): el cuerpo del PUT. */
export interface CatalogoTarifasEntrada {
  tarifas: TarifaVigencia[];
  beneficios: BeneficioVigencia[];
  ipc: { optimista: number; base: number; conservador: number };
  /** Depreciación anual del avalúo (fracción, p. ej. 0.08). */
  depreciacion: number;
}

/** CatalogoTarifas: la entrada más el año y el estado de validación. */
export interface CatalogoTarifas extends CatalogoTarifasEntrada {
  anio: number;
  validado: boolean;
  validadoPor?: string | null;
  validadoEn?: string | null;
}

export const RUTAS_TARIFAS = {
  catalogo: (anio: number) => `/backoffice/tarifas/${encodeURIComponent(String(anio))}`,
  validar: (anio: number) => `/backoffice/tarifas/${encodeURIComponent(String(anio))}/validar`,
} as const;

/** x-flit-literales.errores de las rutas del catálogo (400 del PUT, 409 del validar) y los transversales. */
export const ERRORES_TARIFAS: Readonly<Record<string, string>> = {
  ...ERRORES_EMPRESA,
  FUENTE_REQUERIDA: "La fuente es obligatoria",
  TARIFA_INVALIDA: "Una tarifa no es válida.",
  CATALOGO_VACIO: "El catálogo no tiene tarifas.",
  VALOR_INVALIDO: "Un valor enviado no es válido. Revisa los datos e inténtalo de nuevo.",
  CONFLICTO_CONCURRENCIA: "Otro usuario cambió este registro al mismo tiempo. Recarga e inténtalo de nuevo.",
  SIN_USUARIO: "Tu sesión no identifica a un usuario. Vuelve a iniciar sesión.",
};

/** Límites de `anio` en la ruta (schema: minimum 2000, maximum 2100). */
const ANIO_MIN = 2000;
const ANIO_MAX = 2100;

/**
 * Años del selector: el anterior, el actual y los dos siguientes (el simulador proyecta el año siguiente), recortados al
 * rango del contrato.
 */
export function aniosCatalogo(actual: number): number[] {
  const anios: number[] = [];
  for (let a = actual - 1; a <= actual + 2; a++) if (a >= ANIO_MIN && a <= ANIO_MAX) anios.push(a);
  return anios;
}

/** Cuerpo del PUT a partir de un catálogo: solo las cuatro claves de CatalogoTarifasEntrada. */
export function entradaDeCatalogo(c: CatalogoTarifasEntrada): CatalogoTarifasEntrada {
  return {
    tarifas: c.tarifas.map(({ avaluoDesde, avaluoHasta, tarifaMilaje, fuente }) => ({ avaluoDesde, avaluoHasta: avaluoHasta ?? null, tarifaMilaje, fuente })),
    beneficios: c.beneficios.map(({ codigo, descripcion, porcentaje, fuente }) => ({ codigo, descripcion, porcentaje, fuente })),
    ipc: { optimista: c.ipc.optimista, base: c.ipc.base, conservador: c.ipc.conservador },
    depreciacion: c.depreciacion,
  };
}

export const obtenerCatalogoTarifas = (anio: number, signal?: AbortSignal) => apiFetch<CatalogoTarifas>(RUTAS_TARIFAS.catalogo(anio), { signal });

export const guardarCatalogoTarifas = (anio: number, entrada: CatalogoTarifasEntrada) =>
  apiFetch<CatalogoTarifas>(RUTAS_TARIFAS.catalogo(anio), { method: "PUT", body: entradaDeCatalogo(entrada) });

export const validarCatalogoTarifas = (anio: number) => apiFetch<CatalogoTarifas>(RUTAS_TARIFAS.validar(anio), { method: "POST" });
