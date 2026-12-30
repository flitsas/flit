// HU #15300 (Feature #15282, Épica #15203) — SuperAdmin: prima de renovación del SOAT por clase, tramo de cilindraje y año.
import { solicitar } from "./admin-ot-tarifario";

/** Rango de cilindraje, común a todas las clases y años. Los dos límites están incluidos. */
export interface SoatBand {
  id: string;
  code: string;
  name: string;
  minCc: number;
  /** `null` = sin tope. */
  maxCc: number | null;
  isActive: boolean;
  rowVersion: number;
  updatedAt: string;
  /** Tiene tarifas en algún año: sus límites no se pueden cambiar. */
  hasTariffs: boolean;
}

export interface SoatTariffClass {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

export interface SoatTariff {
  vehicleTariffClassId: string;
  soatDisplacementBandId: string;
  /** Pesos enteros, mínimo 1. */
  amountCop: number;
  rowVersion: number;
  updatedAt: string;
}

export interface SoatTariffYear {
  year: number;
  classes: SoatTariffClass[];
  bands: SoatBand[];
  /** Solo las combinaciones con valor. */
  items: SoatTariff[];
}

export interface SoatTariffChange {
  vehicleTariffClassId: string;
  soatDisplacementBandId: string;
  /** `null` retira el valor. */
  amountCop: number | null;
  /** `null` si la combinación no tiene valor guardado. */
  rowVersion: number | null;
}

export type SoatBandCreate = Pick<SoatBand, "code" | "name" | "minCc" | "maxCc">;
export type SoatBandUpdate = Pick<SoatBand, "name" | "minCc" | "maxCc" | "isActive" | "rowVersion">;

const RUTA_TRAMOS = "/api/v1/admin/plataforma/soat-displacement-bands";
const rutaTarifas = (year: number) => `/api/v1/admin/plataforma/soat-renewal-tariffs/${year}`;

/** Activos e inactivos, por cilindraje. */
export async function listarTramosSoat(signal?: AbortSignal): Promise<SoatBand[]> {
  return (await solicitar<{ items: SoatBand[] }>("GET", RUTA_TRAMOS, { signal })).items;
}

export function crearTramoSoat(tramo: SoatBandCreate): Promise<SoatBand> {
  return solicitar<SoatBand>("POST", RUTA_TRAMOS, { json: tramo });
}

/** Envía siempre todos los campos. */
export function actualizarTramoSoat(id: string, tramo: SoatBandUpdate): Promise<SoatBand> {
  return solicitar<SoatBand>("PUT", `${RUTA_TRAMOS}/${encodeURIComponent(id)}`, { json: tramo });
}

export function leerTarifasSoat(year: number, signal?: AbortSignal): Promise<SoatTariffYear> {
  return solicitar<SoatTariffYear>("GET", rutaTarifas(year), { signal });
}

/** Máximo de elementos que acepta un guardado. */
export const MAX_CAMBIOS_TARIFAS_SOAT = 500;

/** Guarda solo lo que cambia. Es todo o nada: un elemento inválido rechaza el resto. */
export function guardarTarifasSoat(year: number, items: SoatTariffChange[]): Promise<SoatTariffYear> {
  return solicitar<SoatTariffYear>("PUT", rutaTarifas(year), { json: { items } });
}
