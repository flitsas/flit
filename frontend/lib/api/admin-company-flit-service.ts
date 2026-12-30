// HU #15299 (Feature #15282, Épica #15203) — SuperAdmin: lo que FLIT cobra a una compañía por tipo de trámite y año.
import { solicitar } from "./admin-ot-tarifario";

export interface FlitServiceTariff {
  procedureTypeId: string;
  code: string;
  name: string;
  family: string;
  /** Un tipo inactivo solo llega si conserva un valor, y solo se puede retirar. */
  isActive: boolean;
  /** Pesos enteros; 0 = sin costo; `null` = sin valor. */
  amountCop: number | null;
  /** `null` si no hay valor guardado. */
  rowVersion: number | null;
  updatedAt: string | null;
}

export interface FlitServiceTariffYear {
  tenantId: string;
  companyName: string;
  year: number;
  items: FlitServiceTariff[];
}

export interface FlitServiceTariffChange {
  procedureTypeId: string;
  /** `null` retira el valor. */
  amountCop: number | null;
  rowVersion: number | null;
}

const ruta = (tenantId: string, year: number) =>
  `/api/v1/admin/companies/${encodeURIComponent(tenantId)}/flit-service-tariffs/${year}`;

export function leerServicioFlit(tenantId: string, year: number, signal?: AbortSignal): Promise<FlitServiceTariffYear> {
  return solicitar<FlitServiceTariffYear>("GET", ruta(tenantId, year), { signal });
}

/** Máximo de elementos que acepta un guardado. */
export const MAX_CAMBIOS_SERVICIO_FLIT = 200;

/** Guarda solo lo que cambia. Es todo o nada: un elemento inválido rechaza el resto. */
export function guardarServicioFlit(
  tenantId: string,
  year: number,
  items: FlitServiceTariffChange[],
): Promise<FlitServiceTariffYear> {
  return solicitar<FlitServiceTariffYear>("PUT", ruta(tenantId, year), { json: { items } });
}
