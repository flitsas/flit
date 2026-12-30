/**
 * HU #12186 — la validación de identidad, contada para quien gestiona el trámite.
 *
 * <p>El dato ya existe y ya se consulta: la bitácora de auditoría. Lo que no existía era una
 * lectura. Esa bitácora está redactada para soporte —etapas de integración, columna de cifrado,
 * códigos HTTP— y su columna «Detalle» dice «Sin novedad» justo en las filas que salieron bien, que
 * son casi todas. Un gestor que solo quiere saber <b>si la persona se validó y cuándo</b> tiene que
 * traducir.</p>
 *
 * <p><b>Decisión de producto (Feature #12180): nada de servicios externos en lo que ve el
 * gestor.</b> Ni el nombre del proveedor de biometría, ni etapas de integración, ni cifrado, ni
 * códigos HTTP. Para quien gestiona el trámite, la validación la hace Flit. Todo eso sigue
 * existiendo en la bitácora técnica, un clic más adentro y para soporte — pero deja de ser lo
 * primero que se lee. Este módulo es la frontera: lo que no sale de aquí no llega a pantalla.</p>
 *
 * <p>Es PURO —recibe la validación y sus eventos, devuelve texto— para que la regla se pueda
 * probar sin montar el componente, y para que un evento nuevo del proveedor no pueda colarse a la
 * lectura humana por descuido: lo que no está mapeado, no se muestra.</p>
 */

import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

export type TonoIdentidad = 'ok' | 'pendiente' | 'alerta' | 'neutro';

export interface EstadoIdentidad {
  /** Lo que se lee en la píldora de la cabecera. */
  label: string;
  tono: TonoIdentidad;
  /** Qué pasó y, si hay algo que hacer, qué. `null` cuando no hace falta explicar nada. */
  explicacion: string | null;
  /** Acción sugerida, en la voz del gestor. `null` si no hay ninguna disponible. */
  accion: string | null;
}

export interface HitoIdentidad {
  id: string;
  /** Qué pasó, nombrando a la PERSONA y no a una etapa del sistema. */
  titulo: string;
  /** Segunda línea opcional: el matiz que ayuda a entenderlo. */
  detalle: string | null;
  cuando: string;
  tono: TonoIdentidad;
  /** «Revisado por …»: texto aparte del detalle. Solo en aprobación/rechazo manual y solo para el Super Admin. */
  revisadoPor?: string | null;
  /** «Activado por …»: quién activó el flujo manual. Solo en `manual_activado` y solo para el Super Admin. */
  activadoPor?: string | null;
  /** Primer envío del enlace de una captura (`send` / `manual_activado`): abre un intento nuevo en la línea de tiempo. */
  inicioCiclo?: boolean;
  /** Épica #14913 — «20 minutos después del envío anterior»: se mide contra el envío inmediatamente anterior. */
  despuesDe?: string | null;
  /** Nota de acción bajo el motivo («Acción: …» / «Se puede enviar un enlace nuevo.»). */
  accion?: string | null;
  /** «Reenviado por {autor}»: solo si el backend manda el autor (Super Admin FLIT); nunca se inventa. */
  reenviadoPor?: string | null;
  /** El detalle es el motivo de un rechazo: se destaca. */
  destacado?: boolean;
}

export type ResultadoIdentidad = NonNullable<IdentityAuditEvent['resultado']>;

/** Envíos del enlace: el tiempo de cada respuesta se mide contra el inmediatamente anterior. */
/** Etapas que solo existen para narrar un resultado: con `resultado: null` explícito no hay nada que contar. */
const ETAPAS_RESULTADO = new Set(['webhook_applied', 'reconcile', 'manual_aprobado', 'manual_rechazado']);

const ETAPAS_ENVIO = new Set(['send', 'resend', 'manual_activado', 'manual_enlace_regenerado', 'ronda_reemitida']);

/**
 * Qué significa un evento. Usa `resultado` del backend; solo si el campo NO viene (respuesta de una API
 * anterior a la HU #14937) lo deriva de stage/outcome/providerStatus. Un `null` explícito es una decisión
 * del backend (repetido de la ronda, pendiente que no es intento rechazado, outcome sin resultado) y no se
 * vuelve a derivar. `null` = no cuenta nada para el gestor.
 */
export function resultadoDeEvento(e: IdentityAuditEvent): ResultadoIdentidad | null {
  if (e.resultado !== undefined) return e.resultado;
  if (e.stage === 'manual_aprobado') return 'aprobado';
  if (e.stage === 'manual_rechazado') return 'rechazado';
  if (e.providerStatus === 'validation.reopened') return 'nueva_validacion';
  if (e.providerStatus === 'validation.review_requested') return 'solicitud_revision';
  if (e.providerStatus === 'validation.expired' || (e.stage === 'reconcile' && e.outcome === 'expirado'))
    return 'expirado';
  if (e.stage === 'webhook_received') return e.outcome === 'pendiente' ? 'intento_rechazado' : null;
  if (e.stage === 'webhook_applied' || e.stage === 'reconcile') {
    return OUTCOMES_CORRECTOS.has(e.outcome) ? 'aprobado' : 'rechazado';
  }
  return null;
}

/**
 * Etapas de la bitácora que significan algo para quien gestiona.
 *
 * <p>Las que NO están aquí —respuesta del proveedor, notificación no verificable, firma de
 * notificación inválida, reconciliación, fallos al descifrar— son de integración: no cuentan nada
 * que el gestor pueda hacer ni entender, y nombrarlas obliga a explicar el proveedor. Se quedan en
 * la bitácora técnica.</p>
 */
const ETAPAS_VISIBLES = new Set([
  'send',
  'send_error',
  'resend',
  'contact_edited',
  'expired',
  'webhook_received',
  'webhook_applied',
  // Rondas de identidad: cierre de una ronda por rechazo, reemisión y agotamiento.
  'ronda_rechazada',
  'ronda_reemitida',
  'ronda_agotada',
  // Flujo manual (Épica #13202). Se omiten consentimiento, enlace copiado e imágenes consultadas:
  // son actos internos de soporte que no le dicen nada al gestor.
  'manual_activado',
  'manual_enlace_regenerado',
  'manual_correo_fallido',
  'manual_captura_recibida',
  'manual_aprobado',
  'manual_rechazado',
  // Bug #15224 — acciones que cambian qué sirve y qué no: sin ellas el historial quedaba cortado.
  'vencida_admin',
  // Bug #15279 — vencimiento por tiempo (hitos derivados por el backend); la aprobación se conserva.
  'identidad_aprobada',
  'identidad_vencida',
  'kyverum_cancelado_por_manual',
  'kyverum_recuperado',
]);

const OUTCOMES_CORRECTOS = new Set(['ok', 'received', 'aprobado']);

/**
 * «Nombre (correo, rol)» del revisor de una validación manual. Omite lo que falte (nunca «null» ni
 * un identificador); `null` si no hay ningún dato. Solo llega para el Super Admin FLIT.
 */
export function descripcionRevisor(
  r: { name?: string | null; email?: string | null; role?: string | null } | null | undefined,
): string | null {
  if (!r) return null;
  const nombre = r.name?.trim();
  const detalle = [r.email?.trim(), r.role?.trim()].filter(Boolean).join(', ');
  if (nombre) return detalle ? `${nombre} (${detalle})` : nombre;
  return detalle || null;
}

/** Primer nombre, para que la línea se lea como una frase y no como un registro. */
export function primerNombre(nombre: string | null | undefined): string {
  const limpio = nombre?.trim();
  if (!limpio) return 'La persona';
  return limpio.split(/\s+/)[0];
}

/**
 * En qué quedó la validación, y qué se puede hacer.
 *
 * <p><b>Un rechazo tiene que decir por qué y qué hacer.</b> «Rechazado» a secas obliga a llamar a
 * soporte; con el motivo y la salida, el gestor resuelve solo. El motivo lo trae el backend ya
 * saneado (`rejectionReason`), así que no hay que inventarlo ni exponer el resultado crudo.</p>
 */
export function estadoDeIdentidad(
  v: BiometricValidation,
  ahora: Date = new Date(),
  eventos: readonly IdentityAuditEvent[] = [],
): EstadoIdentidad {
  // Bug #15279 — aprobada que ya venció: la cabecera no puede seguir diciendo «aprobada».
  const vencidaEnBitacora = eventos.some(
    (e) => e.stage === 'identidad_vencida' && !e.validacionAnteriorId && e.conservaFirma !== true,
  );
  if (v.status === 'aprobado' && (v.identidadVencida === true || vencidaEnBitacora)) {
    return {
      label: 'Identidad vencida',
      tono: 'alerta',
      explicacion: 'La aprobación anterior venció.',
      accion: 'Se puede enviar una validación nueva.',
    };
  }

  if (v.status === 'aprobado') {
    return {
      label: 'Identidad aprobada',
      tono: 'ok',
      explicacion: 'Se verificó que la persona es quien dice ser.',
      accion: null,
    };
  }

  if (v.status === 'rechazado') {
    const motivo = v.rejectionReason?.trim();
    return {
      label: 'Identidad rechazada',
      tono: 'alerta',
      explicacion: motivo || 'La validación no se pudo completar.',
      accion: accionDeRechazo(eventos) ?? 'Se puede enviar un enlace nuevo para que lo intente otra vez.',
    };
  }

  // Bug #15279 — el estado de la fila manda sobre la bitácora: aquí el enlace NO salió.
  if (v.status === 'error_envio') {
    return {
      label: 'No se pudo enviar el enlace',
      tono: 'alerta',
      explicacion: 'El enlace no le llegó a la persona.',
      accion: 'Revisa su correo y vuelve a enviarlo.',
    };
  }

  if (v.status === 'pendiente_envio') {
    return {
      label: 'Envío pendiente',
      tono: 'pendiente',
      explicacion: 'El enlace todavía no ha salido. El sistema lo está reintentando.',
      accion: null,
    };
  }

  if (v.expired) {
    return {
      label: 'Enlace vencido',
      tono: 'alerta',
      explicacion: 'El enlace caducó antes de que la persona lo usara.',
      accion: 'Se puede enviar un enlace nuevo.',
    };
  }

  // Flujo manual: la persona no usa un enlace de terceros, sube sus fotos y su firma.
  if (v.status === 'manual_activo') {
    return {
      label: 'A la espera de la persona',
      tono: 'pendiente',
      explicacion: 'Se le envió un enlace para que suba sus fotos y su firma, y todavía no lo ha hecho.',
      accion: 'Se puede enviar un enlace nuevo si no le llegó.',
    };
  }

  if (v.status === 'pendiente_revision_manual') {
    return {
      label: 'Pendiente de revisión',
      tono: 'pendiente',
      explicacion: 'La persona ya envió sus fotos y su firma. Falta la decisión de FLIT.',
      accion: null,
    };
  }

  // En proceso: lo que importa es cuánto lleva esperando y si ya falló algún intento.
  const desde = v.createdAt ?? null;
  const espera = desde ? transcurrido(desde, ahora.toISOString()) : null;
  const ultimoFallo = v.ultimoIntentoMotivo?.trim();

  return {
    label: 'A la espera de la persona',
    tono: 'pendiente',
    explicacion: [
      espera ? `El enlace se envió ${espera}, y todavía no ha respondido.` : 'El enlace está enviado y todavía no hay respuesta.',
      ultimoFallo ? `Su último intento no salió: ${minuscula(ultimoFallo)}.` : null,
    ]
      .filter(Boolean)
      .join(' '),
    accion: 'Se puede reenviar el enlace o corregir sus datos de contacto.',
  };
}

/** `accionSugerida` del último rechazo final que la traiga, ya en la voz del gestor. */
function accionDeRechazo(eventos: readonly IdentityAuditEvent[]): string | null {
  const ultimo = [...eventos]
    .filter((e) => resultadoDeEvento(e) === 'rechazado' && e.accionSugerida?.trim())
    .sort((a, b) => new Date(b.occurredAt).getTime() - new Date(a.occurredAt).getTime())[0];
  return ultimo?.accionSugerida?.trim() ?? null;
}

/**
 * El proveedor puede notificar VARIAS veces el mismo hecho —reintentos de entrega, una notificación
 * por paso— y cada aviso deja su fila en la bitácora. Para quien gestiona eso es un solo hito: la
 * persona completó la validación una vez. Sin colapsarlos, el panel repetía «X completó la
 * validación» tres veces con el mismo minuto, que es ruido de integración disfrazado de historia.
 *
 * <p>Se colapsan solo los avisos CONSECUTIVOS de la misma etapa: si entre dos hay un reenvío o un
 * resultado, son intentos distintos de verdad y los dos cuentan.</p>
 */
function colapsarRepetidos(eventos: readonly IdentityAuditEvent[]): IdentityAuditEvent[] {
  const orden = [...eventos].sort(
    (a, b) => new Date(a.occurredAt).getTime() - new Date(b.occurredAt).getTime(),
  );
  const salida: IdentityAuditEvent[] = [];
  for (const e of orden) {
    const anterior = salida[salida.length - 1];
    // Mismo aviso repetido (reintento de entrega): menos de un minuto entre uno y otro. Dos intentos
    // rechazados separados en el tiempo SÍ son dos intentos.
    if (
      anterior &&
      anterior.stage === e.stage &&
      e.stage === 'webhook_received' &&
      resultadoDeEvento(anterior) === resultadoDeEvento(e) &&
      new Date(e.occurredAt).getTime() - new Date(anterior.occurredAt).getTime() < 60_000
    )
      continue;
    salida.push(e);
  }
  return salida;
}

/**
 * Los hitos, del más reciente al más antiguo.
 *
 * <p>Cada uno nombra a una persona, no a una etapa. Los tiempos van en relativo donde ayudan
 * —«9 minutos después de recibir el enlace» dice más que dos marcas de tiempo que hay que
 * restar—, y el momento en que la persona respondió se mide contra el envío, no contra hoy.</p>
 */
export function hitosDeIdentidad(
  v: BiometricValidation,
  eventos: readonly IdentityAuditEvent[],
): HitoIdentidad[] {
  // Una consulta de respaldo a Kyverum solo se muestra cuando cierra la validación (aprobada o rechazada);
  // los sondeos que siguen pendientes no le dicen nada a la persona ni al gestor.
  const visibles = colapsarRepetidos(
    eventos.filter(
      (e) =>
        (ETAPAS_VISIBLES.has(e.stage) ||
          (e.stage === 'reconcile' && ['aprobado', 'rechazado', 'expirado'].includes(e.outcome))) &&
        // «Llegó una respuesta» no es un hito: solo cuenta si es un intento rechazado.
        (e.stage !== 'webhook_received' || resultadoDeEvento(e) !== null) &&
        // Un resultado que el backend anuló a propósito (repetido de la ronda) no se narra otra vez.
        !(ETAPAS_RESULTADO.has(e.stage) && e.resultado === null),
    ),
  );

  const nombre = primerNombre(v.name);

  // Bug #15279 — con la fila en cola o en error, la última solicitud de envío NO salió: no se afirma que sí.
  const sinSalir =
    v.status === 'error_envio' || v.status === 'pendiente_envio'
      ? [...visibles].reverse().find((e) => e.stage === 'send' || e.stage === 'resend')
      : undefined;

  // Recorrido cronológico: cada respuesta se mide contra el envío INMEDIATAMENTE anterior a ella.
  let ultimoEnvio: string | null = null;
  const hitos = visibles.map((e, i): HitoIdentidad => {
    const envio = ultimoEnvio;
    if (ETAPAS_ENVIO.has(e.stage)) ultimoEnvio = e.occurredAt;
    const despues = (): string | null => (envio ? despuesDelEnvio(envio, e.occurredAt) : null);
    const base = { id: `${e.stage}-${e.occurredAt}-${i}`, cuando: e.occurredAt };

    switch (e.stage) {
      case 'send':
      case 'resend':
      case 'manual_activado':
      case 'manual_enlace_regenerado': {
        // Quién activó el flujo manual: el backend solo lo manda al Super Admin; sin él no se muestra nada.
        const activador = e.stage === 'manual_activado' ? descripcionRevisor(e.revisor) : null;
        const reenvio = e.stage === 'resend' || e.stage === 'manual_enlace_regenerado';
        const autor = reenvio ? e.autor?.trim() : null;
        return {
          ...base,
          titulo:
            e === sinSalir
              ? reenvio
                ? 'Se pidió reenviar el enlace'
                : 'Se pidió enviar el enlace'
              : reenvio
                ? 'Se reenvió el enlace'
                : 'Se envió el enlace',
          // El correo es de la persona, no del sistema: decirlo permite detectar el típico
          // «no le llega» que en realidad es una dirección mal escrita.
          detalle: v.email?.trim() ? `A ${v.email.trim()}` : null,
          tono: 'neutro',
          ...(activador ? { activadoPor: `Flujo manual activado por ${activador}` } : {}),
          ...(autor ? { reenviadoPor: `Reenviado por ${autor}` } : {}),
          ...(e.stage === 'send' || e.stage === 'manual_activado' ? { inicioCiclo: true } : {}),
        };
      }

      case 'vencida_admin': {
        const autor = e.autor?.trim();
        return {
          ...base,
          titulo: 'Un administrador venció la identidad',
          detalle: 'Ya no sirve para trámites nuevos.',
          tono: 'alerta',
          ...(autor ? { revisadoPor: `Vencida por ${autor}` } : {}),
        };
      }

      case 'identidad_vencida':
        return {
          ...base,
          titulo: 'Identidad vencida',
          detalle: e.conservaFirma === true ? 'El trámite conserva la firma.' : null,
          tono: 'alerta',
        };

      case 'kyverum_cancelado_por_manual':
        return e.outcome === 'error'
          ? {
              ...base,
              titulo: 'No se pudo cancelar la validación anterior',
              detalle: 'La validación manual no se activó.',
              tono: 'alerta',
            }
          : {
              ...base,
              titulo: 'Se canceló la validación anterior',
              detalle: 'Se activó la validación manual y el enlace anterior dejó de servir.',
              tono: 'neutro',
            };

      case 'send_error':
      case 'manual_correo_fallido':
        return {
          ...base,
          titulo: 'No se pudo enviar el enlace',
          detalle: 'Conviene revisar el correo de la persona y volver a intentarlo.',
          tono: 'alerta',
        };

      case 'contact_edited':
        return {
          ...base,
          titulo: 'Se corrigieron sus datos de contacto',
          detalle: null,
          tono: 'neutro',
        };

      case 'ronda_rechazada':
        // HU #14937 — si la API la marca como el rechazo terminal de su ronda, se narra como «Identidad rechazada»
        // (motivo + acción + tiempo); si ya la narró otro evento de la ronda, queda como fila informativa.
        if (resultadoDeEvento(e) === 'rechazado') {
          return { ...resultadoHito(e, 'rechazado', nombre, v, despues()), id: base.id };
        }
        return {
          ...base,
          titulo: 'Ronda cerrada en rechazo',
          detalle: e.message?.trim() || null,
          tono: 'alerta',
        };

      case 'ronda_reemitida':
        return {
          ...base,
          titulo: 'Se abrió una ronda nueva con enlace nuevo',
          detalle: e.message?.trim() || null,
          tono: 'neutro',
        };

      case 'ronda_agotada':
        return {
          ...base,
          titulo: 'Se agotaron las rondas de la persona',
          detalle: e.message?.trim() || null,
          tono: 'alerta',
        };

      case 'expired':
        return {
          ...base,
          titulo: 'El enlace venció sin respuesta',
          detalle: null,
          tono: 'alerta',
        };

      case 'webhook_received':
        // Solo llega aquí un intento rechazado (el resto se filtró arriba).
        return {
          ...resultadoHito(e, resultadoDeEvento(e) ?? 'intento_rechazado', nombre, v, despues()),
          id: base.id,
        };

      case 'manual_captura_recibida':
        return {
          ...base,
          titulo: `${nombre} envió sus fotos y su firma`,
          detalle: null,
          despuesDe: despues(),
          tono: 'neutro',
        };

      case 'manual_aprobado':
      case 'manual_rechazado':
      case 'webhook_applied':
      default: {
        const resultado = resultadoDeEvento(e) ?? 'rechazado';
        const manual = e.stage === 'manual_aprobado' || e.stage === 'manual_rechazado';
        return { ...resultadoHito(e, resultado, nombre, v, manual ? null : despues(), manual), id: base.id };
      }
    }
  });

  const ordenados = hitos.sort((a, b) => new Date(b.cuando).getTime() - new Date(a.cuando).getTime());
  // El cupo de la persona ya se usó: el rechazo no puede pedir otro enlace.
  if (!eventos.some((e) => e.stage === 'ronda_agotada')) return ordenados;
  return ordenados.map((h) =>
    h.titulo === 'Identidad rechazada'
      ? { ...h, accion: 'Acción: No quedan rondas. El rechazo queda como final.' }
      : h,
  );
}

/** «20 minutos después del envío anterior». */
function despuesDelEnvio(envio: string, cuando: string): string | null {
  const texto = transcurridoEntre(envio, cuando);
  if (!texto) return null;
  return texto === 'en el mismo momento'
    ? 'menos de un minuto después del envío anterior'
    : `${texto} del envío anterior`;
}

const ACCION_POR_DEFECTO = 'Se puede enviar un enlace nuevo.';

/** Hito de un resultado: título y tono por significado, motivo destacado y nota de acción. */
function resultadoHito(
  e: IdentityAuditEvent,
  resultado: ResultadoIdentidad,
  nombre: string,
  v: BiometricValidation,
  despuesDe: string | null,
  manual = false,
): HitoIdentidad {
  const id = `${e.stage}-${e.occurredAt}`;
  const quien = manual ? descripcionRevisor(e.revisor) : null;
  const sugerida = e.accionSugerida?.trim();
  // Bug #14634 — el motivo de ESTE rechazo vive en el evento (fijo en la bitácora); v.rejectionReason es el de
  // la validación VIGENTE y una captura nueva lo borra. Solo el rechazo final cae a él.
  const motivo = e.rejectionReasonLabel?.trim() || (resultado === 'rechazado' ? v.rejectionReason?.trim() : '') || null;
  const comun = { id, cuando: e.occurredAt, despuesDe, ...(quien ? { revisadoPor: `Revisado por ${quien}` } : {}) };

  switch (resultado) {
    case 'aprobado':
      return { ...comun, titulo: 'Identidad aprobada', detalle: null, tono: 'ok' };
    case 'nueva_validacion':
      return {
        ...comun,
        titulo: 'Pidió una nueva validación',
        detalle: v.name?.trim() ? `Lo pidió ${nombre}` : 'Lo pidió la persona',
        tono: 'pendiente',
      };
    case 'expirado':
      return {
        ...comun,
        titulo: 'El enlace venció o se canceló',
        detalle: null,
        accion: 'Acción: envía un enlace nuevo o activa la validación manual',
        tono: 'alerta',
      };
    case 'solicitud_revision':
      return {
        ...comun,
        titulo: 'Pidió que revisen su caso',
        detalle: 'Agotó sus intentos y solicitó una nueva validación',
        destacado: true,
        accion: 'Acción: revisar el caso y reenviar el enlace o activar la validación manual',
        tono: 'pendiente',
      };
    case 'intento_rechazado':
      return {
        ...comun,
        titulo: 'Intento rechazado',
        detalle: motivo,
        destacado: Boolean(motivo),
        accion: sugerida ? `Acción: ${sugerida}` : null,
        tono: 'pendiente',
      };
    case 'rechazado':
    default:
      return {
        ...comun,
        titulo: 'Identidad rechazada',
        detalle: motivo,
        destacado: Boolean(motivo),
        accion: sugerida ? `Acción: ${sugerida}` : ACCION_POR_DEFECTO,
        tono: 'alerta',
      };
  }
}

/** «hace 9 minutos» / «hace 2 días». Para contar cuánto lleva algo esperando. */
export function transcurrido(desdeIso: string, hastaIso: string): string {
  const texto = transcurridoEntre(desdeIso, hastaIso);
  return texto === 'en el mismo momento' ? 'hace un momento' : `hace ${sinDespues(texto)}`;
}

/** «9 minutos después» / «2 días después». Para relacionar dos hitos entre sí. */
export function transcurridoEntre(desdeIso: string, hastaIso: string): string {
  const desde = new Date(desdeIso).getTime();
  const hasta = new Date(hastaIso).getTime();
  if (Number.isNaN(desde) || Number.isNaN(hasta)) return '';

  const minutos = Math.round(Math.abs(hasta - desde) / 60000);
  if (minutos < 1) return 'en el mismo momento';
  if (minutos < 60) return `${minutos} ${plural(minutos, 'minuto')} después`;

  const horas = Math.round(minutos / 60);
  if (horas < 24) return `${horas} ${plural(horas, 'hora')} después`;

  const dias = Math.round(horas / 24);
  return `${dias} ${plural(dias, 'día')} después`;
}

function sinDespues(texto: string): string {
  return texto.replace(/ después$/, '');
}

function plural(n: number, palabra: string): string {
  return n === 1 ? palabra : `${palabra}s`;
}

function minuscula(texto: string): string {
  return texto ? texto.charAt(0).toLocaleLowerCase('es') + texto.slice(1) : texto;
}
