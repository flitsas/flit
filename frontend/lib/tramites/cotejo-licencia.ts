/**
 * Cotejo de la Licencia de Tránsito contra el vehículo del trámite (HU #12043), extraído de la bandeja del OT para que lo
 * usen igual la modal individual de aprobar y la revisión de la carga en bloque de licencias (Épica #14676, HU #15067).
 * Sin React: lógica pura y textos.
 */

/** Lee un campo de texto del JSON del OCR sin romperse si no viene o no es string. */
export function campoOcr(data: Record<string, unknown>, clave: string): string {
  const v = data[clave];
  return typeof v === "string" ? v.trim() : typeof v === "number" ? String(v) : "";
}

/**
 * Pares de caracteres que el OCR confunde de forma sistemática al leer placas y VIN sobre un
 * escaneo. Existen para no gritar «otro vehículo» por un solo carácter mal leído: un VIN que
 * difiere en un `0` donde debía ir una `O` casi siempre es el mismo vehículo y una lectura
 * imperfecta, mientras que uno que difiere en seis caracteres es, sin ambigüedad, otro carro.
 */
const CARACTERES_CONFUNDIBLES: ReadonlyArray<string> = ["0O", "1I", "1L", "5S", "8B", "2Z", "6G", "4A"];

/** Deja el identificador comparable: sin espacios, guiones ni minúsculas. */
export function normalizarIdentificador(valor: string): string {
  return valor.toUpperCase().replace(/[^A-Z0-9]/g, "");
}

export type CotejoResultado = "coincide" | "posible_lectura" | "difiere";

/**
 * Compara lo que el OCR leyó contra lo que el trámite dice. Devuelve `null` cuando falta cualquiera
 * de los dos lados: sin las dos mitades no hay nada que afirmar, y callar es mejor que inventar.
 */
export function compararIdentificador(leido: string, esperado: string): CotejoResultado | null {
  const a = normalizarIdentificador(leido);
  const b = normalizarIdentificador(esperado);
  if (!a || !b) return null;
  if (a === b) return "coincide";
  if (a.length !== b.length) return "difiere";
  let distintos = 0;
  for (let i = 0; i < a.length; i += 1) {
    if (a[i] === b[i]) continue;
    distintos += 1;
    const par = `${a[i]}${b[i]}`;
    const confundible = CARACTERES_CONFUNDIBLES.some(
      (c) => c === par || c === `${par[1]}${par[0]}`,
    );
    if (!confundible) return "difiere";
  }
  return distintos <= 1 ? "posible_lectura" : "difiere";
}

export interface CotejoCampo {
  label: string;
  leido: string;
  esperado: string;
  resultado: CotejoResultado;
}

export interface CotejoVehiculo {
  campos: CotejoCampo[];
  /** Al menos un identificador es de otro vehículo: el aviso fuerte. */
  difiere: boolean;
  /** Todo cuadra salvo un carácter confundible: aviso suave, probablemente sea el mismo vehículo. */
  dudas: boolean;
}

/** Arma el cotejo a partir de pares ya leídos (etiqueta, leído, esperado). */
export function cotejarPares(
  pares: ReadonlyArray<{ label: string; leido: string; esperado: string }>,
): CotejoVehiculo {
  const campos: CotejoCampo[] = [];
  for (const p of pares) {
    const resultado = compararIdentificador(p.leido, p.esperado);
    if (resultado) campos.push({ label: p.label, leido: p.leido.trim(), esperado: p.esperado.trim(), resultado });
  }
  return {
    campos,
    difiere: campos.some((c) => c.resultado === "difiere"),
    dudas: campos.some((c) => c.resultado === "posible_lectura"),
  };
}

/**
 * HU #12043 — coteja la licencia contra el vehículo del trámite.
 *
 * El defecto que corrige: el panel enseñaba la placa y el VIN leídos y esperaba que el OT los
 * comparara de memoria contra un trámite que ni siquiera tenía delante. En la prueba se adjuntó una
 * licencia legítima de un vehículo distinto —VIN 9F8HJD49RM640413 sobre un trámite de
 * LRWYGCEK7TC769623— y el sistema, teniendo los dos números, la dio por buena.
 *
 * Sigue sin bloquear: el OT puede adjuntarla igual. La diferencia es que ahora se le dice.
 */
export function cotejarVehiculo(
  data: Record<string, unknown>,
  tramite: { vin?: string | null; placa?: string | null } | null | undefined,
): CotejoVehiculo {
  return cotejarPares([
    { label: "VIN", leido: campoOcr(data, "vehiculo_vin"), esperado: (tramite?.vin ?? "").trim() },
    { label: "Placa", leido: campoOcr(data, "vehiculo_placa"), esperado: (tramite?.placa ?? "").trim() },
  ]);
}

// Textos del veredicto (los mismos en la modal individual y en la revisión en bloque).
export const TEXTO_LT_PARECE = "Parece una Licencia de Tránsito";
export const TEXTO_LT_NO_PARECE = "El documento NO parece una Licencia de Tránsito";
export const TEXTO_LT_OTRO_VEHICULO = "Esta licencia es de OTRO vehículo";
export const TEXTO_LT_REVISA_TRAMITE = "Revisa que sea la licencia de este trámite antes de continuar.";
export const TEXTO_LT_SALVO_UN_CARACTER =
  "La placa o el VIN coinciden salvo un carácter: puede ser un error de lectura, pero compruébalo.";
export const TEXTO_LT_LECTURA_DIFICIL =
  "El documento se leyó con dificultad: comprueba los datos antes de darlos por buenos.";
