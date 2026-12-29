/**
 * Bug #13194 (P4) — gate de firma: toda transición hacia el organismo de tránsito (radicar,
 * re-radicar, «Enviar al OT», cambio de estado por `/transition`) responde 409 con el código
 * `firma_pendiente` cuando alguna parte que firma no tiene identidad aprobada y vigente.
 *
 * Mapeo ÚNICO de ese error a texto de UI. Es tolerante a la forma del cuerpo porque el contrato no
 * está cerrado:
 *  - el código puede venir en `title` (ProblemDetails, lo que hace hoy el backend), `code`,
 *    `errorCode` o `error`;
 *  - las partes vienen, por prioridad, en la extensión `partesSinFirma: [{ parte, notificacion }]`
 *    (alias aceptados: `partes`, `partesFaltantes`, `parties`, también como lista de textos) o, si no
 *    hay extensión, en el `detail` de `FirmaGate.Detalle`:
 *    «… de: comprador (notificación: enviada), vendedor (notificación: fallida).» (o sin paréntesis);
 *  - la notificación del correo de validación de identidad por parte puede faltar (paso posterior).
 *
 * Sin partes ni notificación el mensaje es genérico. Solo se nombran ROLES conocidos: nada que venga
 * del servidor se pinta tal cual (no hay PII en el mensaje).
 */

export const FIRMA_PENDIENTE_CODE = 'firma_pendiente';

/** Bug #15279 — la parte sí validó, pero su identidad venció: mismo gate, otra salida. */
export const IDENTIDAD_VENCIDA_CODE = 'identidad_vencida';

/** Estado del correo de validación de identidad (VID) que el backend reporta por parte. */
export type NotificacionVid =
  | 'no_requerida'
  | 'enviada'
  | 'ya_en_curso'
  | 'fallida'
  | 'no_configurada'
  | 'identidad_vencida';

export interface ParteFirmaPendiente {
  /** Rol normalizado (`comprador`, `vendedor`, …). */
  parte: string;
  notificacion: NotificacionVid | null;
}

/**
 * Dónde se muestra el mensaje: en el asistente (borrador/preparado/subsanación) el gestor puede ir al
 * paso 4; en `asignado` el asistente ya no es editable y la salida es otra.
 */
export type FirmaPendienteContexto = 'wizard' | 'asignado';

const PARTE_LABEL: Record<string, string> = {
  comprador: 'comprador',
  vendedor: 'vendedor',
  locatario: 'locatario',
  propietario: 'propietario',
  titular: 'titular',
  acreedor: 'acreedor',
};

const NOTIFICACIONES: readonly NotificacionVid[] = [
  'no_requerida',
  'enviada',
  'ya_en_curso',
  'fallida',
  'no_configurada',
  'identidad_vencida',
];

const CODE_KEYS = ['title', 'code', 'errorCode', 'error'] as const;
// `partesSinFirma` primero: es la extensión que emite el backend (review PR #510).
const LIST_KEYS = ['partesSinFirma', 'partes', 'partesFaltantes', 'parties', 'missingParties'] as const;
const PARTE_KEYS = ['parte', 'rol', 'role', 'party'] as const;
const NOTIF_KEYS = ['notificacion', 'notificacionVid', 'estadoNotificacion', 'notification'] as const;

type Problem = Record<string, unknown> | null | undefined;

function asRecord(v: unknown): Record<string, unknown> | null {
  return v && typeof v === 'object' && !Array.isArray(v) ? (v as Record<string, unknown>) : null;
}

function tieneCodigo(problem: Problem, code: string): boolean {
  const p = asRecord(problem);
  if (!p) return false;
  return CODE_KEYS.some((k) => typeof p[k] === 'string' && (p[k] as string).trim().toLowerCase() === code);
}

/** ¿El ProblemDetails es el del gate de firma? Incluye la identidad vencida. */
export function esFirmaPendiente(problem: Problem): boolean {
  return tieneCodigo(problem, FIRMA_PENDIENTE_CODE) || tieneCodigo(problem, IDENTIDAD_VENCIDA_CODE);
}

/** Igual que {@link esFirmaPendiente} pero sobre el error lanzado por el cliente (`TramitesApiError`). */
export function esErrorFirmaPendiente(err: unknown): boolean {
  const e = asRecord(err);
  return !!e && esFirmaPendiente(asRecord(e.problem));
}

function normalizarParte(raw: unknown): string | null {
  if (typeof raw !== 'string') return null;
  const key = raw.trim().toLowerCase();
  return PARTE_LABEL[key] ? key : null;
}

function normalizarNotificacion(raw: unknown): NotificacionVid | null {
  if (typeof raw !== 'string') return null;
  const key = raw.trim().toLowerCase() as NotificacionVid;
  return NOTIFICACIONES.includes(key) ? key : null;
}

function primerValor(o: Record<string, unknown>, keys: readonly string[]): unknown {
  for (const k of keys) if (o[k] !== undefined && o[k] !== null) return o[k];
  return undefined;
}

/** Token del detail: «comprador» o «comprador (notificación: enviada)». */
const TOKEN_DETAIL = /^\s*([a-záéíóúñ_]+)\s*(?:\(\s*notificaci[oó]n\s*:\s*([a-z_]+)\s*\))?\s*$/i;

/** Partes que faltan por firmar, en el orden en que las reporta el backend y sin repetir. */
export function partesFirmaPendiente(problem: Problem): ParteFirmaPendiente[] {
  const p = asRecord(problem);
  if (!p) return [];
  const out: ParteFirmaPendiente[] = [];
  const add = (parte: string | null, notificacion: NotificacionVid | null) => {
    if (!parte) return;
    const prev = out.find((x) => x.parte === parte);
    if (prev) {
      prev.notificacion ??= notificacion;
      return;
    }
    out.push({ parte, notificacion });
  };

  // Mapa aparte de notificaciones por parte ({ comprador: 'enviada' }), si el backend lo manda así.
  const mapaNotif = asRecord(p.notificaciones);

  const lista = primerValor(p, LIST_KEYS);
  if (Array.isArray(lista)) {
    for (const item of lista) {
      const obj = asRecord(item);
      if (obj) {
        add(normalizarParte(primerValor(obj, PARTE_KEYS)), normalizarNotificacion(primerValor(obj, NOTIF_KEYS)));
      } else {
        const parte = normalizarParte(item);
        add(parte, parte && mapaNotif ? normalizarNotificacion(mapaNotif[parte]) : null);
      }
    }
  }

  // Sin extensión: `FirmaGate.Detalle` («… de: comprador (notificación: enviada), vendedor.»).
  if (out.length === 0 && typeof p.detail === 'string') {
    // Sin ancla al final: con identidad vencida el backend añade otra frase después (Bug #15279).
    const m = /de:\s*([^.]+)/i.exec(p.detail);
    if (m) {
      for (const token of m[1].split(/,|\s+y\s+/)) {
        const t = TOKEN_DETAIL.exec(token);
        if (!t) continue;
        const parte = normalizarParte(t[1]);
        const notif = normalizarNotificacion(t[2]) ?? (parte && mapaNotif ? normalizarNotificacion(mapaNotif[parte]) : null);
        add(parte, notif);
      }
    }
  }

  if (out.length === 0 && mapaNotif) {
    for (const [k, v] of Object.entries(mapaNotif)) add(normalizarParte(k), normalizarNotificacion(v));
  }
  return out;
}

function listaDel(partes: string[]): string {
  const labels = partes.map((p) => `del ${PARTE_LABEL[p]}`);
  if (labels.length <= 1) return labels.join('');
  return `${labels.slice(0, -1).join(', ')} y ${labels[labels.length - 1]}`;
}

/**
 * «Enviar al OT» desde Asignado: dice quién falta por firmar y qué sigue, sin explicar el mecanismo.
 * Si el enlace no salió, remite a «Reenviar validación», del mismo menú de la fila.
 */
function mensajeFirmaPendienteAsignado(partes: ParteFirmaPendiente[]): string {
  if (partes.length === 0) {
    return 'Falta una firma. Cuando la persona firme, podrás enviar el trámite.';
  }

  const nombres = partes.map((x) => `el ${PARTE_LABEL[x.parte]}`);
  const quienes =
    nombres.length === 1 ? nombres[0] : `${nombres.slice(0, -1).join(', ')} y ${nombres[nombres.length - 1]}`;
  const inicio = quienes.charAt(0).toUpperCase() + quienes.slice(1);
  const unaSola = partes.length === 1;
  const frases = [`${inicio} aún no ${unaSola ? 'ha' : 'han'} firmado.`];

  const sinEnlace = partes.filter((x) => x.notificacion === 'fallida' || x.notificacion === 'no_configurada');
  if (sinEnlace.length > 0) {
    const a = sinEnlace.map((x) => `al ${PARTE_LABEL[x.parte]}`).join(' y ');
    frases.push(`No pudimos enviar el enlace ${a}: usa «Reenviar validación».`);
  } else if (unaSola && partes[0].notificacion === 'enviada') {
    frases.push('Le enviamos el enlace a su correo.');
  } else if (unaSola && partes[0].notificacion === 'ya_en_curso') {
    frases.push('Ya tiene el enlace para firmar.');
  }

  frases.push(`Cuando ${unaSola ? 'firme' : 'firmen'}, podrás enviar el trámite.`);
  return frases.join(' ');
}

/**
 * Bug #15279 — la identidad venció: no hay enlace vigente (nunca «ya tiene el enlace») y nada se envía
 * solo, así que se remite a «Reenviar validación». Las demás partes sin firma se nombran aparte.
 */
function mensajeIdentidadVencida(partes: ParteFirmaPendiente[]): string {
  const marcadas = partes.filter((x) => x.notificacion === 'identidad_vencida');
  // Con el código `identidad_vencida` y sin detalle por parte, valen las partes que vengan.
  const vencidas = (marcadas.length > 0 ? marcadas : partes).map((x) => x.parte);
  const otras = partes.map((x) => x.parte).filter((p) => !vencidas.includes(p));
  const frases = [
    vencidas.length === 0
      ? 'La identidad de una de las partes venció.'
      : vencidas.length === 1
        ? `La identidad ${listaDel(vencidas)} venció.`
        : `Las identidades ${listaDel(vencidas)} vencieron.`,
  ];
  if (otras.length > 0) frases.push(`También falta la firma ${listaDel(otras)}.`);
  frases.push('Usa «Reenviar validación», en el menú «Acciones» del trámite. Cuando la persona firme, podrás enviar el trámite.');
  return frases.join(' ');
}

/**
 * Texto de UI del 409 `firma_pendiente`. Nunca devuelve vacío: sin partes ni notificación cae al
 * genérico.
 */
export function mensajeFirmaPendiente(
  problem: Problem,
  contexto: FirmaPendienteContexto = 'wizard',
): string {
  const partes = partesFirmaPendiente(problem);
  // Al radicar o preparar el código sigue siendo `firma_pendiente` y el vencimiento llega por parte.
  if (tieneCodigo(problem, IDENTIDAD_VENCIDA_CODE) || partes.some((x) => x.notificacion === 'identidad_vencida')) {
    return mensajeIdentidadVencida(partes);
  }
  if (contexto === 'asignado') return mensajeFirmaPendienteAsignado(partes);

  const frases: string[] = [];

  if (partes.length === 0) {
    frases.push(
      'Falta la validación de identidad o firma de una de las partes: no se puede enviar al organismo de tránsito un trámite sin firmar.',
    );
  } else {
    frases.push(`Falta la firma ${listaDel(partes.map((x) => x.parte))}.`);
  }

  let hayNotificacion = false;
  for (const { parte, notificacion } of partes) {
    const al = `al ${PARTE_LABEL[parte]}`;
    switch (notificacion) {
      case 'enviada':
        hayNotificacion = true;
        frases.push(`Enviamos el enlace de validación de identidad al correo del ${PARTE_LABEL[parte]}.`);
        break;
      case 'ya_en_curso':
        hayNotificacion = true;
        frases.push(`Ya hay una validación en curso para el ${PARTE_LABEL[parte]}.`);
        break;
      case 'fallida':
      case 'no_configurada':
        hayNotificacion = true;
        frases.push(
          `No pudimos enviar el enlace de validación ${al}; usa «Validar identidad» en el paso 4 o la prevalidación del módulo Identidad.`,
        );
        break;
      default:
        break;
    }
  }

  if (!hayNotificacion) {
    frases.push('Complétala en el paso 4 «Validación de Identidad» y vuelve a intentarlo.');
  }

  return frases.join(' ');
}
