import type {
  BiometricEstado,
  BiometricParte,
  BiometricValidation,
  ProcedureInstanceEvent,
  StatusHistory,
  StatusHistoryModification,
} from '@/lib/api/types/procedure-runtime';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { estadoChipStyle, estadoLabel } from '@/lib/tramites/estados';
import {
  documentLabel,
  esCambioDeDocumento,
  tipoDeCambioDocumento,
  tituloCambioDocumento,
} from '@/lib/tramites/document-labels';
import { formatFechaHora } from '@/lib/format/date';
import { suiteRoleLabel } from '@flit/shell/account';
import { MANUAL_ESTADO_META } from '@/lib/identity/manual-flow';
import { etiquetaMotivoRechazoManual } from '@/lib/identidad/motivos-rechazo-manual';
import type { TimelineTrackNode } from './TimelineTrackPanel';

const GREEN = 'var(--flit-success-ink)';
const WARN = 'var(--badge-warning-fg)';
const RED = 'var(--destructive)';
const GREY = 'var(--muted-foreground)';
const BLUE = 'var(--color-flit-brand)';

const PARTE_LABEL: Record<BiometricParte, string> = {
  vendedor: 'Vendedor',
  comprador: 'Comprador',
};

const ESTADO_COLOR: Record<BiometricEstado, string> = {
  aprobado: GREEN,
  en_proceso: WARN,
  enviado: BLUE,
  rechazado: RED,
  expirado: GREY,
  pendiente_envio: GREY,
  error_envio: RED,
  manual_activo: BLUE,
  pendiente_revision_manual: BLUE,
};

const ESTADO_LABEL: Record<BiometricEstado, string> = {
  enviado: 'Enviado',
  en_proceso: 'En proceso',
  aprobado: 'Aprobado',
  rechazado: 'Rechazado',
  expirado: 'Expirado',
  pendiente_envio: 'Pendiente de envío',
  error_envio: 'Error de envío',
  manual_activo: MANUAL_ESTADO_META.manual_activo.label,
  pendiente_revision_manual: MANUAL_ESTADO_META.pendiente_revision_manual.label,
};

function hitoLabel(e: StatusHistory): string {
  const to = estadoLabel(e.toStatus);
  const from = e.fromStatus ? estadoLabel(e.fromStatus) : null;
  const reason = e.reason?.trim();
  return `${to}${from ? ` desde ${from}` : ''}${reason ? ` (${reason})` : ''}`;
}

/** Banderas de transformación: en la ficha son sí/no; en la bitácora se guardan true/false. */
const CAMPOS_SI_NO = new Set([
  'cambio_color',
  'cambio_carroceria',
  'cambio_combustible',
  'blindaje',
]);

function textoValor(campo: string, valor: string, anterior: boolean): string {
  const limpio = valor.trim();
  if (anterior && limpio === '') return '—';
  if (campo === 'estado' && limpio !== '') return estadoLabel(limpio);
  if (CAMPOS_SI_NO.has(campo)) {
    if (limpio.toLowerCase() === 'true') return 'Sí';
    if (limpio.toLowerCase() === 'false') return 'No';
  }
  return limpio === '' ? '—' : valor;
}

/**
 * Cada modificación es una tarjeta del mismo carril: el título es el dato (en un estado, el
 * nombre del estado), y el detalle dice de qué valor a cuál. El orden sigue el del carril:
 * el más antiguo arriba y el vigente abajo.
 */
const SEP_OBS = ' · Observación: ';

/** Textos del historial de devolver estado, los de la demo: resultado y observaciones en líneas distintas del paso. */
export type FaseDevolucionEstado = 'pendiente de decisión' | 'aprobada' | 'rechazada';

export function faseDevolucionEstado(
  eventos: readonly { tipo: string }[],
): FaseDevolucionEstado {
  if (eventos.some((e) => e.tipo === 'solicitud_superadmin_aprobada' || e.tipo === 'devolucion_estado_aprobada'))
    return 'aprobada';
  if (eventos.some((e) => e.tipo === 'solicitud_superadmin_rechazada' || e.tipo === 'devolucion_estado_rechazada'))
    return 'rechazada';
  return 'pendiente de decisión';
}

export function esEventoDevolucionEstado(tipo: string): boolean {
  return (
    tipo === 'solicitud_operaciones_creada' ||
    tipo === 'devolucion_estado_solicitada' ||
    tipo === 'solicitud_superadmin_aprobada' ||
    tipo === 'devolucion_estado_aprobada' ||
    tipo === 'solicitud_superadmin_rechazada' ||
    tipo === 'devolucion_estado_rechazada'
  );
}

export function textoSolicitudDevolucion(fase: FaseDevolucionEstado, observaciones: string): string {
  return `Resultado: ${fase}. Observaciones: ${observaciones}`;
}

export function textoDecisionDevolucion(
  aprobada: boolean,
  observaciones: string,
  estadoQueSigue?: string | null,
): string {
  if (aprobada) return `Resultado: aprobada. Observaciones: ${observaciones}`;
  const estado = estadoQueSigue?.trim() || 'el mismo estado';
  return `Resultado: rechazada. El trámite sigue en ${estado}. Observaciones: ${observaciones}`;
}

function observacionesDevolucion(texto: string | null | undefined): string {
  const limpio = texto?.trim();
  return limpio ? limpio : 'Sin observaciones registradas';
}

/** El paso de estado de una devolución aprobada dice el resultado. Las observaciones van en la tarjeta de la decisión. */
function observacionPasoDevolucion(
  m: StatusHistoryModification,
  rows: StatusHistoryModification[],
): string | null {
  if (m.campo !== 'estado') return null;
  const decision = rows.find((x) => x.etiqueta === 'Devolución aprobada');
  if (!decision) return null;
  const dt = Math.abs(new Date(m.changedAt).getTime() - new Date(decision.changedAt).getTime());
  if (dt > 60_000) return null;
  const esRetorno =
    (m.anterior === 'aprobado' && m.nuevo === 'entregado') ||
    (m.anterior === 'asignado' && m.nuevo === 'preasignacion');
  if (!esRetorno) return null;
  return `Resultado: el trámite pasó a ${estadoLabel(m.nuevo)}.`;
}

/**
 * Separa el texto de «documento actualizado por el administrador» en Detalle y Observación.
 * Si el bloque de archivos ya muestra el archivo nuevo, se quita del Detalle para no repetirlo.
 */
export function separarTextoDocumento(
  texto: string,
  conBloqueArchivos: boolean,
): { detalle: string; observacion?: string } {
  const idx = texto.indexOf(SEP_OBS);
  const cuerpo = idx >= 0 ? texto.slice(0, idx) : texto;
  const observacion = idx >= 0 ? texto.slice(idx + SEP_OBS.length).trim() : '';
  let partes = cuerpo.split(' · ').map((p) => p.trim()).filter(Boolean);
  if (conBloqueArchivos && partes.length > 0 && !partes[0].includes(':')) partes = partes.slice(1);
  const detalle = partes.join(' · ') || '—';
  return observacion ? { detalle, observacion } : { detalle };
}

export function mapModificacionesToTimelineNodes(
  rows: StatusHistoryModification[],
): TimelineTrackNode[] {
  const sorted = [...rows].sort(
    (a, b) => new Date(a.changedAt).getTime() - new Date(b.changedAt).getTime(),
  );
  const idxEstadoVigente = sorted.reduce(
    (acc, row, idx) => (row.campo === 'estado' ? idx : acc),
    -1,
  );
  const activo = idxEstadoVigente >= 0 ? idxEstadoVigente : sorted.length - 1;
  return sorted.map((m, i) => {
    const esEstado = m.campo === 'estado';
    const anterior = textoValor(m.campo, m.anterior, true);
    const nuevo = textoValor(m.campo, m.nuevo, false);
    const nombre = m.changedByName?.trim() ?? '';
    const sistema = nombre === '' || nombre.startsWith('Sistema');
    const esDevolucion = m.campo === 'devolucion_estado';
    // HU #15256 — el cambio de documento tiene su propio título, ejecutor y motivo.
    const cambioDoc = esCambioDeDocumento(m);
    const titulo = esEstado
      ? estadoLabel(m.nuevo)
      : cambioDoc
        ? tituloCambioDocumento(tipoDeCambioDocumento(m))
        : m.etiqueta;
    const faseLista: FaseDevolucionEstado = sorted.some((x) => x.etiqueta === 'Devolución aprobada')
      ? 'aprobada'
      : sorted.some((x) => x.etiqueta === 'Devolución rechazada')
        ? 'rechazada'
        : 'pendiente de decisión';
    const extraDevolucion = !esDevolucion
      ? null
      : m.etiqueta === 'Devolución aprobada'
        ? textoDecisionDevolucion(true, observacionesDevolucion(m.nuevo))
        : m.etiqueta === 'Devolución rechazada'
          ? textoDecisionDevolucion(
              false,
              observacionesDevolucion(m.nuevo),
              m.anterior.trim() ? estadoLabel(m.anterior) : null,
            )
          : textoSolicitudDevolucion(faseLista, observacionesDevolucion(m.nuevo));
    const motivo = esEstado || cambioDoc ? (m.motivo?.trim() ?? '') : '';
    const frasePaso = observacionPasoDevolucion(m, sorted);
    const motivoPaso = frasePaso ?? motivo;
    // Documento actualizado por el administrador: el texto llega como una sola línea
    // («archivo · Reemplaza a: … · Estado del trámite: … · Observación: …»). Se separa en
    // Detalle (reemplazo y estado) y Observación; el archivo nuevo ya lo muestra el bloque de archivos.
    const doc = m.campo === 'documento_admin' ? separarTextoDocumento(nuevo, Boolean(m.documento)) : null;
    return {
      label: frasePaso && anterior !== '—' ? `${titulo} desde ${anterior}` : titulo,
      color: esEstado ? estadoChipStyle(m.nuevo).accent : BLUE,
      info: {
        gestor: nombre || 'Sistema',
        correo: m.changedByEmail?.trim() || '—',
        empresa: m.changedByCompania?.trim() || '—',
        rol:
          m.changedByRol?.trim() ||
          (esDevolucion
            ? m.etiqueta.startsWith('Solicitud')
              ? 'Organismo'
              : 'Super admin'
            : sistema
              ? 'Sistema'
              : 'Gestor'),
        ...(cambioDoc ? { gestorLabel: 'Ejecutado por', observacionLabel: 'Motivo' } : {}),
        fecha: formatFechaHora(m.changedAt),
        extra: frasePaso
          ? frasePaso
          : extraDevolucion
          ? extraDevolucion
          : doc
          ? doc.detalle
          : esEstado
            ? (anterior === '—' ? titulo : `${titulo} desde ${anterior}`)
            : anterior === '—'
              ? nuevo
              : `${anterior} → ${nuevo}`,
        ...(doc?.observacion
          ? { observacion: doc.observacion }
          : !frasePaso && motivoPaso
            ? { observacion: motivoPaso }
            : {}),
      },
    isActive: i === activo,
    esEstado,
      timestamp: new Date(m.changedAt).getTime(),
      ...(m.documento
        ? {
            documento: {
              tipoLabel: documentLabel(m.documento.tipo),
              ...(m.documento.attachmentId
                ? {
                    nuevo: {
                      id: m.documento.attachmentId,
                      filename: m.documento.filename,
                      tipo: m.documento.tipo,
                      ...(m.documento.esVersion ? { esVersion: true } : {}),
                    },
                  }
                : {}),
              ...(m.documento.anteriorAttachmentId
                ? {
                    anterior: {
                      id: m.documento.anteriorAttachmentId,
                      filename: m.documento.anteriorFilename || "Archivo anterior",
                      tipo: m.documento.tipo,
                      ...(m.documento.anteriorEsVersion ? { esVersion: true } : {}),
                    },
                  }
                : {}),
            },
          }
        : {}),
    };
  });
}

/** Mapea `statusHistory` al patrón visual TimelineTrack del mockup. */
export function mapStatusHistoryToTimelineNodes(history: StatusHistory[]): TimelineTrackNode[] {
  const sorted = [...history].sort(
    (a, b) => new Date(a.changedAt).getTime() - new Date(b.changedAt).getTime(),
  );
  return sorted.map((e, i) => ({
    label: estadoLabel(e.toStatus),
    color: estadoChipStyle(e.toStatus).accent,
    info: {
      // Bug #12526 — antes venían fijos en '—'/'Sistema' aunque el backend tuviera el dato: cada
      // transición manual sí tiene quién la ejecutó, y la tarjeta debe mostrarlo.
      gestor: e.changedByName || '—',
      correo: e.changedByEmail || '—',
      empresa: e.changedByCompania || '—',
      rol: e.changedByName ? 'Gestor' : 'Sistema',
      fecha: formatFechaHora(e.changedAt),
      extra: hitoLabel(e),
    },
    isActive: i === sorted.length - 1,
    esEstado: true,
    timestamp: new Date(e.changedAt).getTime(),
  }));
}

/**
 * Intercala nodos de varias fuentes (p. ej. `mapStatusHistoryToTimelineNodes` +
 * `mapEventsToTimelineNodes`) en un solo carril, ordenado por `timestamp` real — cada mapper ordena
 * SU propia lista, pero concatenar listas ya ordenadas no ordena la unión. El nodo vigente es el
 * último estado del trámite, no el último evento de la unión.
 */
export function mergeTimelineNodesByTimestamp(...groups: TimelineTrackNode[][]): TimelineTrackNode[] {
  const merged = groups
    .flat()
    .map((n, i) => ({ ...n, isActive: false, _i: i }))
    .sort((a, b) => {
      const dt = (a.timestamp ?? 0) - (b.timestamp ?? 0);
      // La solicitud, la decisión y el paso de estado se escriben en el mismo instante.
      // Hacia abajo se leen en ese orden: primero el pedido, luego la decisión, luego a dónde pasó.
      if (Math.abs(dt) > 2000) return dt || a._i - b._i;
      return rangoDevolucion(a) - rangoDevolucion(b) || a._i - b._i;
    })
    .map(({ _i, ...n }) => n);

  // El vigente es el último estado del trámite. Un evento de la misma decisión (la devolución
  // aprobada) puede quedar un instante después y no es el estado en el que quedó el trámite.
  const vigente = [...merged].reverse().find((n) => n.esEstado) ?? merged.at(-1);
  if (vigente) vigente.isActive = true;

  return merged;
}

function rangoDevolucion(n: TimelineTrackNode): number {
  if (n.label === 'Solicitud para devolver el estado') return 0;
  if (n.label === 'Devolución aprobada' || n.label === 'Devolución rechazada') return 1;
  if (n.esEstado) return 2;
  return 1;
}

/** Mapea validaciones biométricas + firma del baúl (misma semántica que `TramiteDetalleIdentidad`). */
export function mapIdentidadToTimelineNodes(
  modalidad: ProcedureFamily,
  validations: BiometricValidation[],
  firmaBaulPartes: string[],
): TimelineTrackNode[] {
  const partes: BiometricParte[] = modalidad === 'TRASPASO' ? ['vendedor', 'comprador'] : ['comprador'];

  const nodes: TimelineTrackNode[] = partes.map((parte) => {
    const matches = validations.filter((v) =>
      modalidad === 'TRASPASO'
        ? v.partyRole === parte
        : v.partyRole === null || v.partyRole === 'comprador',
    );
    const ultima = matches.length > 0 ? matches[matches.length - 1]! : null;
    const enBaul = firmaBaulPartes.includes(parte);
    const label = PARTE_LABEL[parte];

    if (ultima) {
      // Bug #14634 — el motivo de una revisión manual rechazada viaja en `rejectionReasonCode` (lista
      // cerrada, HU #13299), no en `rejectionReason` (ese es el de Kyverum/mock): sin esto, el tracking
      // caía al nombre genérico del estado y el motivo real que escribió quien rechazó no se veía.
      const detalle =
        etiquetaMotivoRechazoManual(ultima.rejectionReasonCode) ||
        ultima.rejectionReason?.trim() ||
        ultima.ultimoIntentoMotivo?.trim() ||
        ESTADO_LABEL[ultima.status] ||
        ultima.status;
      return {
        label: `${label} · ${ESTADO_LABEL[ultima.status] ?? ultima.status}`,
        color: ESTADO_COLOR[ultima.status] ?? GREY,
        info: {
          gestor: ultima.name || '—',
          // Bug #12376, defecto 3 — correo del REGISTRO (inmutable), no el operativo: un reenvío
          // administrativo a otro correo no debe hacer que el tracking "olvide" el correo original.
          correo: ultima.registeredEmail || ultima.email || '—',
          empresa: ultima.provider || 'Kyverum',
          rol: label,
          fecha: ultima.validatedAt
            ? formatFechaHora(ultima.validatedAt)
            : ultima.expiresAt
              ? formatFechaHora(ultima.expiresAt)
              : '—',
          extra: detalle,
        },
      };
    }

    if (enBaul) {
      return {
        label: `${label} · Firma del baúl`,
        color: GREEN,
        info: {
          gestor: '—',
          correo: '—',
          empresa: 'Baúl de firmas',
          rol: label,
          fecha: '—',
          extra: 'Acreditado por firma del baúl',
        },
      };
    }

    return {
      label: `${label} · Sin iniciar`,
      color: GREY,
      info: {
        gestor: '—',
        correo: '—',
        empresa: '—',
        rol: label,
        fecha: '—',
        extra: 'Validación de identidad no iniciada',
      },
    };
  });

  return nodes;
}

const PARTY_LABEL: Record<string, string> = {
  vendedor: 'Vendedor',
  comprador: 'Comprador',
  locatario: 'Locatario',
};

function nodoDevolucionEstado(e: ProcedureInstanceEvent, fase: FaseDevolucionEstado): TimelineTrackNode {
  const obs = observacionesDevolucion(e.observacion);
  const solicitud = e.tipo === 'solicitud_operaciones_creada' || e.tipo === 'devolucion_estado_solicitada';
  const aprobada = e.tipo === 'solicitud_superadmin_aprobada' || e.tipo === 'devolucion_estado_aprobada';
  const quien = e.createdByName?.trim() || (solicitud ? 'Organismo de tránsito' : 'Super admin');
  const empresa = e.createdByCompania?.trim() || '—';
  return {
    label: solicitud ? 'Solicitud para devolver el estado' : aprobada ? 'Devolución aprobada' : 'Devolución rechazada',
    color: BLUE,
    info: {
      gestor: quien,
      correo: '—',
      empresa: solicitud ? empresa : '—',
      rol: solicitud ? 'Organismo' : 'Super admin',
      fecha: formatFechaHora(e.createdAt),
      extra: solicitud
        ? textoSolicitudDevolucion(fase, obs)
        : textoDecisionDevolucion(aprobada, obs, e.estadoAlMomento ? estadoLabel(e.estadoAlMomento) : null),
    },
  };
}

/**
 * Bug #12376, defectos 3/4 — pinta los eventos administrativos (reenvío de validación, reasignación de
 * gestor) como nodos ADICIONALES del timeline: nunca reemplazan el nodo de identidad ni el de estado,
 * solo se agregan (mismo criterio que pide el bug: "queda como evento adicional, sin reemplazar el
 * histórico").
 */
export function mapEventsToTimelineNodes(events: ProcedureInstanceEvent[]): TimelineTrackNode[] {
  const sorted = [...events].sort(
    (a, b) => new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime(),
  );

  return sorted.map((e) => {
    if (esEventoDevolucionEstado(e.tipo)) {
      return {
        ...nodoDevolucionEstado(e, faseDevolucionEstado(sorted)),
        timestamp: new Date(e.createdAt).getTime(),
      };
    }
    return {
      ...mapSingleEventToTimelineNode(e),
      timestamp: new Date(e.createdAt).getTime(),
    };
  });
}

/**
 * Bug #14604 — detalle de «Documento actualizado por el administrador»: tipo y archivo, estado del trámite
 * en ese momento y la observación obligatoria. Compartido con el Historial de `TramiteTrackingModal`.
 */
export function textoDocumentoCargadoAdmin(e: ProcedureInstanceEvent): string {
  const tipo = e.documentoTipo ? documentLabel(e.documentoTipo) : 'Documento';
  const archivo = e.documentoFilename?.trim();
  const partes = [archivo ? `${tipo} · ${archivo}` : tipo];
  if (e.estadoAlMomento) partes.push(`Estado del trámite: ${estadoLabel(e.estadoAlMomento)}`);
  partes.push(`Motivo: ${e.observacion?.trim() || 'Sin motivo registrado'}`);
  return partes.join(' · ');
}

/** HU #14950 — detalle del evento: estado en ese momento y el texto guardado (o que se limpió). */
export function textoObservacionFurActualizada(e: ProcedureInstanceEvent): string {
  const partes: string[] = [];
  if (e.estadoAlMomento) partes.push(`Estado del trámite: ${estadoLabel(e.estadoAlMomento)}`);
  partes.push(`Observación: ${e.observacion?.trim() || 'Se dejó vacía'}`);
  return partes.join(' · ');
}

function mapSingleEventToTimelineNode(e: ProcedureInstanceEvent): TimelineTrackNode {
  if (e.tipo === 'reasignar_gestor_admin') {
    return {
      label: 'Reasignación de gestor',
      color: BLUE,
      info: {
        gestor: e.newAssignedToName || '—',
        // Mismo hallazgo del Bug #12526: correo/empresa son del gestor NUEVO (la misma persona que
        // ya nombra "gestor" arriba), no de quien ejecutó la reasignación.
        correo: e.newAssignedToEmail || '—',
        empresa: e.newAssignedToCompania || '—',
        rol: e.createdByName ? `Ejecutado por ${e.createdByName}` : 'Ejecutado por admin',
        fecha: formatFechaHora(e.createdAt),
        extra: `De ${e.previousAssignedToName || 'sin gestor asignado'} a ${e.newAssignedToName || '—'}`,
      },
    };
  }

  if (e.tipo === 'revocatoria_solicitada') {
    return {
      label: `Solicitud de revocatoria${e.revocationAttemptNumber ? ` · Intento ${e.revocationAttemptNumber}` : ''}`,
      color: WARN,
      info: {
        // El ejecutor ES el Administrador que solicitó (a diferencia de reasignar/reenvío, que
        // hablan de un TERCERO): su nombre/correo van directo en "Gestor"/"Correo".
        gestor: e.createdByName || '—',
        correo: e.createdByEmail || '—',
        empresa: e.createdByCompania || '—',
        rol: e.createdByName ? `Solicitado por ${e.createdByName}` : 'Solicitado por administrador',
        fecha: formatFechaHora(e.createdAt),
        extra: e.revocationReason?.trim() || 'Sin motivo adicional registrado',
      },
    };
  }

  if (e.tipo === 'revocatoria_aprobada' || e.tipo === 'revocatoria_rechazada') {
    const aprobada = e.tipo === 'revocatoria_aprobada';
    return {
      label: `Revocatoria ${aprobada ? 'aprobada' : 'rechazada'}${
        e.revocationAttemptNumber ? ` · Intento ${e.revocationAttemptNumber}` : ''
      }`,
      color: aprobada ? GREEN : RED,
      info: {
        // El ejecutor ES el OT que decidió, igual que en revocatoria_solicitada el ejecutor es
        // quien pidió: su nombre/correo van directo en "Gestor"/"Correo".
        gestor: e.createdByName || '—',
        correo: e.createdByEmail || '—',
        empresa: e.createdByCompania || '—',
        rol: e.createdByName
          ? `${aprobada ? 'Aprobada' : 'Rechazada'} por ${e.createdByName}`
          : `${aprobada ? 'Aprobada' : 'Rechazada'} por el organismo de tránsito`,
        fecha: formatFechaHora(e.createdAt),
        extra: e.revocationDecisionReason?.trim() || 'Sin motivo adicional registrado',
      },
    };
  }

  if (e.tipo === 'documento_cargado_admin') {
    return {
      label: tituloCambioDocumento(e.documentoTipo),
      color: BLUE,
      info: {
        gestorLabel: 'Ejecutado por',
        gestor: e.createdByName || '—',
        correo: e.createdByEmail || '—',
        empresa: e.createdByCompania || '—',
        rol:
          e.createdByRol?.trim() ||
          (e.createdByName ? `Cargado por ${e.createdByName}` : 'Cargado por administrador'),
        fecha: formatFechaHora(e.createdAt),
        extra: textoDocumentoCargadoAdmin(e),
      },
    };
  }

  if (e.tipo === 'observacion_fur_actualizada') {
    // HU #14950 — evento de control (no cambia el estado): el trámite sigue en Entregado.
    return {
      label: 'Observación del FUR actualizada',
      color: BLUE,
      info: {
        gestor: e.createdByName || '—',
        correo: e.createdByEmail || '—',
        empresa: e.createdByCompania || '—',
        rol: e.createdByName ? `Actualizada por ${e.createdByName}` : 'Actualizada por un usuario',
        fecha: formatFechaHora(e.createdAt),
        extra: textoObservacionFurActualizada(e),
      },
    };
  }

  if (e.tipo === 'identidad_manual_rechazada') {
    // Bug #14634 — deja ver el motivo de ESTE rechazo puntual aunque la validación ya se haya repetido o
    // aprobado después (a diferencia del nodo de `mapIdentidadToTimelineNodes`, que solo muestra el
    // estado VIGENTE). El motivo ya es texto seguro (lista cerrada); lo que sigue sin decirse es que la
    // revisión fue del flujo manual — por eso el título es genérico, igual que cualquier otra validación.
    const parteRechazo = e.partyRole ? PARTY_LABEL[e.partyRole] ?? e.partyRole : null;
    return {
      label: `Validación de identidad rechazada${parteRechazo ? ` · ${parteRechazo}` : ''}`,
      color: RED,
      info: {
        gestor: e.createdByName || '—',
        correo: '—',
        empresa: e.createdByCompania || '—',
        rol: e.createdByName ? `Revisado por ${e.createdByName}` : 'Revisado por un administrador',
        fecha: formatFechaHora(e.createdAt),
        extra: e.rejectionReasonLabel?.trim() || 'Sin motivo adicional registrado',
      },
    };
  }

  if (e.tipo === 'identidad_solicitada') {
    // Épica #14777 — misma lectura que el tracking del dashboard.
    const parteSol = e.partyRole ? PARTY_LABEL[e.partyRole] ?? e.partyRole : null;
    // Cada dato en su campo: Gestor = quien la pidió, Rol = su rol legible (no el código del JWT).
    const rolSol = e.requestedByRole?.trim() ? suiteRoleLabel([e.requestedByRole.trim()]) : null;
    return {
      label: `Validación de identidad solicitada${parteSol ? ` · ${parteSol}` : ''}`,
      color: BLUE,
      info: {
        gestor: e.createdByName?.trim() || '—',
        correo: '—',
        empresa: e.requestedByCompany?.trim() || e.createdByCompania || '—',
        rol: rolSol || '—',
        fecha: formatFechaHora(e.createdAt),
        extra: 'Envió la validación de identidad',
      },
    };
  }

  if (e.tipo === 'identidad_ayuda_solicitada') {
    const parteAyuda = e.partyRole ? PARTY_LABEL[e.partyRole] ?? e.partyRole : null;
    return {
      label: `El cliente solicitó ayuda${parteAyuda ? ` · ${parteAyuda}` : ''}`,
      color: WARN,
      // Lo pide el cliente desde la página pública (sin usuario FLIT). Rol = la parte; el caso va con la novedad.
      info: {
        gestor: 'Cliente',
        correo: '—',
        empresa: '—',
        rol: parteAyuda || '—',
        fecha: formatFechaHora(e.createdAt),
        extra: `${e.helpNovedad?.trim() || 'Sin detalle registrado'} · ${
          e.helpTicketId?.trim() ? `Caso #${e.helpTicketId.trim()}` : 'Caso en radicación'
        }`,
      },
    };
  }

  // reenvio_validacion_admin
  const parte = e.partyRole ? PARTY_LABEL[e.partyRole] ?? e.partyRole : null;
  return {
    label: `Reenvío de validación${parte ? ` · ${parte}` : ''}`,
    color: BLUE,
    info: {
      gestor: '—',
      correo: e.correoDestino || '—',
      // Aquí no hay un "gestor" propio del evento (el correo ya es el destino del reenvío): la
      // empresa que aporta información es la de quien lo ejecutó, ya nombrado en Rol.
      empresa: e.createdByCompania || '—',
      rol: e.createdByName ? `Ejecutado por ${e.createdByName}` : 'Ejecutado por admin',
      fecha: formatFechaHora(e.createdAt),
      extra: e.correoAnterior?.trim()
        ? `Correo actualizado: ${e.correoAnterior.trim()} → ${e.correoDestino?.trim() || '—'}`
        : e.emailActualizado
          ? 'Reenviado a un correo distinto del registrado'
          : 'Reenviado al correo actual',
    },
  };
}
