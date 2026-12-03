/**
 * Registro de portales de impuesto vehicular por departamento. Cada entrada dice cómo se consulta ese departamento,
 * según la investigación del 13/11/2026 (datos/impuestos/RESUMEN.md). El campo `consultar` queda listo para enchufar
 * el conector real de cada portal cuando esté validado con placas reales; hoy todos entran por archivo.
 *
 * Estados:
 *  - automatico: portal público por placa, sin captcha, que responde desde nuestros servidores. Conector pendiente.
 *  - colombia: igual, pero el portal bloquea el tráfico de fuera de Colombia; necesita salida con IP colombiana.
 *  - captcha: hay que resolver un captcha (una persona, o CapSolver como en kyverum-verify).
 *  - cuenta: solo con la cuenta de la empresa en el portal (ingreso asistido, como la sede del RUNT).
 *  - manual: no hay consulta en línea; se pide por correo o ventanilla y se carga por archivo.
 */
export type EstadoPortal = "automatico" | "colombia" | "captcha" | "cuenta" | "manual";

export interface AdaptadorImpuesto {
  departamento: string;
  estado: EstadoPortal;
  /** Qué pide la consulta, para explicarlo en pantalla. */
  pide: "placa" | "placa_documento" | "cuenta";
  nota?: string;
}

/** Nombre del departamento tal como lo trae el catálogo del RUNT, normalizado a una clave comparable. */
const clave = (texto: string | null | undefined) =>
  (texto ?? "").normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase().replace(/[^A-Z]/g, "");

const PORTALES: AdaptadorImpuesto[] = [
  { departamento: "BOLIVAR", estado: "automatico", pide: "placa" },
  { departamento: "NORTE DE SANTANDER", estado: "automatico", pide: "placa" },
  { departamento: "CASANARE", estado: "automatico", pide: "placa_documento", nota: "Portal en actualización por la Gobernación (verificado 01/12/2026)" },
  { departamento: "CAQUETA", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "PUTUMAYO", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "ARAUCA", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "LA GUAJIRA", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "CUNDINAMARCA", estado: "colombia", pide: "placa_documento" },
  { departamento: "BOYACA", estado: "colombia", pide: "placa_documento" },
  { departamento: "TOLIMA", estado: "colombia", pide: "placa_documento" },
  { departamento: "CESAR", estado: "colombia", pide: "placa_documento" },
  { departamento: "CAUCA", estado: "automatico", pide: "placa_documento", nota: "SIVER directo (softwareenlanube.net)" },
  { departamento: "NARINO", estado: "captcha", pide: "placa", nota: "Turnstile y prueba de trabajo (verificado el 19/11/2026)" },
  { departamento: "CORDOBA", estado: "colombia", pide: "placa_documento" },
  { departamento: "GUAVIARE", estado: "automatico", pide: "placa_documento", nota: "SIVER directo" },
  { departamento: "BOGOTA", estado: "captcha", pide: "placa_documento", nota: "reCAPTCHA v2" },
  { departamento: "ANTIOQUIA", estado: "captcha", pide: "placa_documento", nota: "Turnstile y cuestionario; NIT con dígito de verificación" },
  { departamento: "VALLE DEL CAUCA", estado: "captcha", pide: "placa_documento", nota: "Turnstile y cuestionario" },
  { departamento: "RISARALDA", estado: "captcha", pide: "placa_documento", nota: "Turnstile y cuestionario" },
  { departamento: "CALDAS", estado: "captcha", pide: "placa_documento", nota: "Turnstile y prueba de trabajo" },
  { departamento: "QUINDIO", estado: "captcha", pide: "placa_documento", nota: "Turnstile y prueba de trabajo" },
  { departamento: "GUAINIA", estado: "captcha", pide: "placa", nota: "Turnstile y prueba de trabajo" },
  { departamento: "SUCRE", estado: "captcha", pide: "placa", nota: "Captcha de imagen" },
  { departamento: "ATLANTICO", estado: "cuenta", pide: "cuenta" },
  { departamento: "SANTANDER", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "HUILA", estado: "automatico", pide: "placa", nota: "EDESK PRISMA: consulta pública con navegador sin pantalla" },
  { departamento: "META", estado: "cuenta", pide: "cuenta" },
  { departamento: "MAGDALENA", estado: "cuenta", pide: "placa", nota: "Solo vehículo y embargo sin cuenta" },
  { departamento: "CHOCO", estado: "manual", pide: "cuenta" },
  { departamento: "AMAZONAS", estado: "manual", pide: "cuenta" },
  { departamento: "VAUPES", estado: "manual", pide: "cuenta" },
  { departamento: "VICHADA", estado: "manual", pide: "cuenta" },
  { departamento: "SAN ANDRES Y PROVIDENCIA", estado: "manual", pide: "cuenta" },
];

const PORTAL_POR_CLAVE = new Map(PORTALES.map(item => [clave(item.departamento), item]));
const ALIAS: Record<string, string> = { SANANDRES: "SANANDRESYPROVIDENCIA", VALLE: "VALLEDELCAUCA", GUAJIRA: "LAGUAJIRA", BOGOTADC: "BOGOTA" };

/** El adaptador del departamento donde está matriculado el vehículo, o `null` si no se reconoce el departamento. */
export function adaptadorDe(departamento: string | null | undefined): AdaptadorImpuesto | null {
  const k = clave(departamento);
  return PORTAL_POR_CLAVE.get(k) ?? PORTAL_POR_CLAVE.get(ALIAS[k] ?? "") ?? null;
}

/** Departamentos cuyo conector de consulta ya está implementado y validado en vivo. */
export const CON_CONECTOR = new Set<string>([
  "ANTIOQUIA", "ARAUCA", "BOGOTA", "BOLIVAR", "BOYACA", "CAQUETA", "CAUCA", "CESAR", "CORDOBA",
  "CUNDINAMARCA", "GUAVIARE", "HUILA", "LA GUAJIRA", "NORTE DE SANTANDER", "PUTUMAYO", "SANTANDER",
  "TOLIMA", "VALLE DEL CAUCA",
]);

/** Si el departamento del vehículo tiene conector de consulta automática. */
export function tieneConector(departamento: string | null | undefined): boolean {
  const a = adaptadorDe(departamento);
  return a !== null && CON_CONECTOR.has(a.departamento);
}
