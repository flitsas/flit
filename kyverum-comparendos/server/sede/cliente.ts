/**
 * Cliente del trámite «Cambio de infractor de foto multa» de la sede electrónica del registro de tránsito.
 * Trabaja con la sesión que la propia empresa abre con su usuario: sin esa sesión todo responde «no autorizado».
 * El recorrido es el mismo que hace la persona en pantalla: aceptar la declaración, consultar el comparendo,
 * validar al conductor, validar la solicitud y radicarla. Una solicitud radicada no se puede retirar.
 */
const BASE = process.env.SEDE_API ?? "https://runtproapi.runt.gov.co/CIASCambioInfractorMS";
const CABECERAS = { Accept: "application/json, text/plain, */*", Origin: "https://ciudadano.runt.gov.co", Referer: "https://ciudadano.runt.gov.co/" };

export class SedeError extends Error {
  constructor(message: string, readonly status: number) { super(message); this.name = "SedeError"; }
}
/**
 * El motivo de un rechazo llega a la empresa solo si es una frase de negocio («El comparendo no está pendiente.»).
 * Si nombra sistemas, servicios, códigos o trazas, se cambia por un mensaje neutro y el original queda en el registro.
 */
const INTERNO = /runt|simit|sede|servicio|servidor|sistema|base de datos|excepci|exception|error|null|undefined|http|token|sesi[oó]n|c[oó]digo|\bms\b|java|sql|stack|timeout|[{}<>\[\]_=]/i;
export function motivoParaLaEmpresa(propio: unknown): string | null {
  if (typeof propio !== "string") return null;
  const motivo = propio.replace(/\s+/g, " ").trim();
  if (motivo.length < 8 || motivo.length > 240 || !/^[A-ZÁÉÍÓÚÑ¿¡]/.test(motivo) || INTERNO.test(motivo)) return null;
  return motivo;
}
/** El comparendo tal como lo devuelve la sede; se reenvía igual al radicar. */
export type Infraccion = Record<string, unknown> & { numeroComparendo?: string; estadoComparendo?: string; fechaComparendo?: string; fechaNotificacion?: string; fechaRevocatoria?: string | null; direccionComparendo?: string; placaVehiculo?: string; autoridad?: string; codigoInfraccion?: string; total?: number };
export type Persona = { primerNombre?: string | null; segundoNombre?: string | null; primerApellido?: string | null; segundoApellido?: string | null };
export type Solicitud = { idSolicitud?: number | string; nroSolicitud?: number | string; estadoSolicitud?: string; estSolicitud?: string; numeroComparendo?: string; nroComparenndo?: string; fechaRegistroSolicitud?: string; fechaRegistro?: string };
export type NuevoInfractor = { tipoDocumento: string; numeroDocumento: string };

async function llamar<T>(token: string, method: "GET" | "POST", path: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch(`${BASE}/${path}`, { method, headers: { ...CABECERAS, Authorization: `Bearer ${token}`, ...(body === undefined ? {} : { "Content-Type": "application/json" }) }, body: body === undefined ? undefined : JSON.stringify(body), signal: AbortSignal.timeout(45_000) });
  } catch { throw new SedeError("El trámite no respondió. Inténtalo de nuevo en unos minutos.", 0); }
  const text = await response.text();
  let data: unknown = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (response.status === 401 || response.status === 403) throw new SedeError("La radicación venció. Vuelve a activarla.", response.status);
  if (!response.ok) {
    const propio = data && typeof data === "object" ? (data as { descripcionRespuesta?: unknown }).descripcionRespuesta : null;
    const motivo = motivoParaLaEmpresa(propio);
    if (!motivo) console.warn(`[sede] ${method} ${path.split("/")[0]} ${response.status}: ${String(propio ?? (typeof data === "string" ? data : "")).slice(0, 300)}`);
    throw new SedeError(motivo ?? "El trámite no se pudo completar con este comparendo. Revisa los datos e inténtalo de nuevo.", response.status);
  }
  return data as T;
}
/** Fechas en AAAA-MM-DD, como las envía la pantalla al radicar. */
const fecha = (value: unknown): unknown => {
  if (typeof value !== "string" || !value) return value ?? null;
  const iso = /^(\d{4})-(\d{2})-(\d{2})/.exec(value), latina = /^(\d{2})\/(\d{2})\/(\d{4})/.exec(value);
  return iso ? `${iso[1]}-${iso[2]}-${iso[3]}` : latina ? `${latina[3]}-${latina[2]}-${latina[1]}` : value;
};
const pedido = (infraccion: Infraccion, nuevo: NuevoInfractor) => ({ infractorNuevo: nuevo, infraccion: { ...infraccion, fechaComparendo: fecha(infraccion.fechaComparendo), fechaNotificacion: fecha(infraccion.fechaNotificacion), fechaRevocatoria: fecha(infraccion.fechaRevocatoria) } });

export const sede = {
  parametro: (token: string, nombre: "PARAMETRO_GRAVEDAD_JURAMENTADA" | "TIEMPO_MAXIMO_ASUMIR_COMPARENDO_DIAS" | "LIMITE_NUMERO_COMPARENDO_SEMESTRAL") => llamar<{ valor?: string }>(token, "GET", `parametros/${nombre}`).then(data => String(data?.valor ?? "")),
  tiposDocumento: (token: string) => llamar<unknown[]>(token, "GET", "tipo-documento"),
  /** El comparendo según la sede. Falla con el motivo si no es de la empresa, no está pendiente o no es de cámara. */
  infraccion: (token: string, numero: string) => llamar<Infraccion[] | Infraccion>(token, "GET", `infraccion/simit/${encodeURIComponent(numero)}`).then(data => (Array.isArray(data) ? data[0] : data) ?? null),
  /** La solicitud que ya exista para ese comparendo, o null. */
  solicitudDe: (token: string, numero: string) => llamar<unknown>(token, "GET", `solicitud/${encodeURIComponent(numero)}`).catch(error => { if (error instanceof SedeError && error.status !== 401 && error.status !== 403 && error.status !== 0) return null; throw error; }),
  solicitudes: (token: string) => llamar<Solicitud[] | null>(token, "GET", "solicitud/solicitudes").then(data => data ?? []),
  /** Comprueba que el conductor exista, esté activo y pueda recibir el comparendo; devuelve su nombre para confirmarlo. */
  persona: (token: string, nuevo: NuevoInfractor) => llamar<Persona>(token, "POST", "persona/validacion/cu00416", nuevo),
  /** Deja constancia de la declaración bajo juramento del infractor original, como lo hace la pantalla. */
  declarar: (token: string) => llamar<unknown>(token, "POST", "cambio-infractor/aceptacion", { perfil: "Infractor original", tipo: "Solicitud de cambio infractor" }),
  validar: (token: string, infraccion: Infraccion, nuevo: NuevoInfractor) => llamar<unknown>(token, "POST", "cambio-infractor/validaciones", pedido(infraccion, nuevo)),
  /** Radica la solicitud. No tiene reversa. Devuelve el número de solicitud. */
  radicar: (token: string, infraccion: Infraccion, nuevo: NuevoInfractor) => llamar<unknown>(token, "POST", "cambio-infractor", pedido(infraccion, nuevo)).then(data => String(typeof data === "object" && data !== null ? (data as { idSolicitud?: unknown; numeroSolicitud?: unknown }).idSolicitud ?? (data as { numeroSolicitud?: unknown }).numeroSolicitud ?? "" : data ?? "")),
};

/** Estado de una solicitud de la sede llevado a los estados de la plataforma. */
export function estadoDeSolicitud(texto: string | undefined): "solicitado" | "aceptado" | "aprobado" | "rechazado" | null {
  const t = (texto ?? "").normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase();
  if (!t) return null;
  if (/RECHAZ|DESIST|NEGAD|VENCID|ANULAD|CANCELAD/.test(t)) return "rechazado";
  if (/APROB/.test(t)) return "aprobado";
  if (/ASUMID|ACEPTAD/.test(t)) return "aceptado";
  if (/SOLICITAD|PENDIENTE/.test(t)) return "solicitado";
  return null;
}
