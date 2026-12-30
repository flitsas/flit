// HU #15300 — textos y lectura de los tramos de cilindraje.
// Uso de ejemplo: describirRango({ minCc: 0, maxCc: null }) → "0 cc en adelante"
import { describirError, type AvisoError } from "@/components/admin/montos-anuales/textos";
import type { SoatBand } from "@/lib/api/admin-plataforma-tarifas-soat";
import { groupThousands } from "@/lib/format/currency";

export const SIN_PERMISO_SOAT = "No tienes permiso para administrar las tarifas SOAT.";

export const TRAMO_CON_TARIFAS: AvisoError = {
  texto: "Este tramo tiene tarifas y sus límites no se pueden cambiar. Inactívalo y crea otro.",
};
export const TRAMO_NO_EXISTE: AvisoError = { texto: "Este tramo ya no existe.", recargar: true };

const ERRORES = new Map<string, AvisoError>([
  [
    "conflicto_concurrencia",
    { texto: "Otra persona cambió este tramo. Recarga para ver los datos actuales.", recargar: true },
  ],
  ["tramo_no_encontrado", TRAMO_NO_EXISTE],
  ["tramo_con_tarifas", TRAMO_CON_TARIFAS],
  [
    "tramo_traslapado",
    { texto: "El rango se cruza con otro tramo activo. Cambia los límites o inactiva el otro tramo." },
  ],
]);

export function describirErrorTramo(err: unknown): AvisoError {
  return describirError(err, {
    propios: ERRORES,
    sinPermiso: SIN_PERMISO_SOAT,
    generico: "No se pudo guardar el tramo. Inténtalo de nuevo.",
  });
}

type Limites = Pick<SoatBand, "minCc" | "maxCc">;

/** Los dos límites están incluidos. */
export function describirRango({ minCc, maxCc }: Limites): string {
  const desde = groupThousands(String(minCc));
  if (maxCc === null) return `${desde} cc en adelante`;
  return minCc === maxCc ? `${desde} cc` : `${desde} a ${groupThousands(String(maxCc))} cc`;
}

/** Entero de hasta 5 dígitos. Vacío es `null`; cualquier otro símbolo es error y nunca se filtra. */
export function leerCilindraje(texto: string): number | null | "invalido" {
  const limpio = texto.trim();
  if (!limpio) return null;
  return /^\d{1,5}$/.test(limpio) ? Number(limpio) : "invalido";
}

/** Otro tramo activo que comparte algún cilindraje. */
export function buscarCruce(tramos: readonly SoatBand[], tramo: Limites & { id?: string }): SoatBand | undefined {
  const tope = (t: Limites) => t.maxCc ?? Infinity;
  return tramos.find(
    (t) => t.isActive && t.id !== tramo.id && tramo.minCc <= tope(t) && t.minCc <= tope(tramo),
  );
}

/** Nombra el tramo con el que se cruza, si está en la lista cargada. */
export function describirCruce(tramos: readonly SoatBand[], tramo: Limites & { id?: string }): string | undefined {
  const cruce = buscarCruce(tramos, tramo);
  return cruce && `Se cruza con ${cruce.name}, ${describirRango(cruce)}.`;
}
