export const LABEL_CLS = "text-xs font-semibold text-flit-primary";
export const INPUT_CLS =
  "mt-1 w-full rounded-xl border border-border bg-card px-3 py-2 text-sm text-foreground " +
  "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2";
export const INPUT_ERROR_CLS = "border-[color:var(--badge-danger-fg)]";
export const HINT_CLS = "mt-1 text-xs text-muted-foreground";
export const FIELD_ERROR_CLS = "mt-1 text-xs text-[color:var(--badge-danger-fg)]";

export const CODIGOS_PROHIBIDOS = new Set(["CAR", "MOTORCYCLE", "TRAILER"]);

export const AYUDA_NORMALIZACION = "Se guarda normalizada: mayúsculas, sin tildes, sin espacios de más.";

export const COPY_BAJA =
  "Si desactivas esta clase o este mapa, la cotización no inventa otra clase: el rubro organismo queda No disponible cuando falte la cadena.";

export function etiquetaEstado(activo: boolean): "Activa" | "Inactiva" {
  return activo ? "Activa" : "Inactiva";
}

export function etiquetaCanonico(code: string, name?: string | null): string {
  return name ? `${code} · ${name}` : code;
}

export function normalizarCodigo(valor: string): string {
  return valor.trim().toUpperCase().replace(/\s+/g, "");
}

export function esAborto(err: unknown): boolean {
  return err instanceof DOMException && err.name === "AbortError";
}
