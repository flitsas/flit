'use client';

import { useCallback, useEffect, useState } from 'react';
import { BotonDescargarPdf } from '@/components/atom/BotonDescargarPdf';
import { guardarBlob } from '@/lib/guardar-blob';
import { Icono } from "@flit/ui/Icono";
import { tramitesClient } from '@/lib/api/tramites-client';
import type { IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';
import { StatusBadge, type StatusTone } from '@/components/atom/StatusBadge';
import { DataTable, type DataTableColumn } from '@/components/atom/DataTable';
import { Pagination } from '@/components/atom/Pagination';
import { usePaginacion } from '@/components/atom/usePaginacion';

import { formatFechaHora } from '@/lib/format/date';
import { descripcionRevisor } from '@/lib/tramites/identidad-lectura';
/**

 * Etiquetas legibles de `stage` (código técnico en BD sin cambiar).
 * Desconocidas se muestran tal cual. "webhook" → "Notificación" en UI.
 */
const STAGE_LABEL: Record<string, string> = {
  send: 'Envío al proveedor',
  send_response: 'Respuesta del proveedor',
  send_error: 'Error de envío',
  webhook_received: 'Notificación recibida',
  webhook_not_verifiable: 'Notificación no verificable',
  ronda_rechazada: 'Ronda cerrada en rechazo (intentos agotados)',
  ronda_reemitida: 'Ronda nueva: enlace reemitido',
  ronda_agotada: 'Rechazo final: sin rondas disponibles',
  webhook_signature_invalid: 'Firma de notificación inválida',
  webhook_applied: 'Resultado de la notificación aplicado',
  reconcile: 'Consulta de estado (reconciliación)',
  expired: 'Enlace vencido',
  contact_edited: 'Datos de contacto editados',
  resend: 'Reenvío',
};

/**
 * Etiquetas legibles de `outcome`. Desconocidas (p. ej. estado biométrico crudo) se muestran tal cual.
 */
const OUTCOME_LABEL: Record<string, string> = {
  ok: 'OK',
  error: 'Error',
  received: 'Recibido',
  not_found: 'No encontrado',
  aprobado: 'Aprobado',
  rechazado: 'Rechazado',
  pendiente: 'Pendiente',
  secret_missing: 'Secreto ausente',
  decrypt_failed: 'Fallo al descifrar',
  firma_invalida: 'Firma inválida',
  proveedor_no_disponible: 'Proveedor no disponible',
  expirado: 'Expirado',
  cuerpo_invalido: 'Cuerpo inválido',
};

const STAGE_LABEL_DETAIL: Record<string, string> = {
  send_response: 'Respuesta proveedor',
  reconcile: 'Consulta de estado',
  ronda_rechazada: 'Ronda cerrada en rechazo',
  ronda_reemitida: 'Ronda nueva: enlace reemitido',
  ronda_agotada: 'Rechazo final: sin rondas disponibles',
  expired: 'Cierre por vencimiento',
};

function auditStageLabel(stage: string, detail = false): string {
  if (detail && STAGE_LABEL_DETAIL[stage]) return STAGE_LABEL_DETAIL[stage];
  return STAGE_LABEL[stage] ?? stage;
}

function auditOutcomeText(outcome: string): string {
  return OUTCOME_LABEL[outcome] ?? outcome;
}

/**
 * Texto de la columna «Detalle».
 *
 * Antes era `errorType ?? providerStatus ?? message`, y los tres son nulos cuando el paso salió
 * bien: la columna quedaba vacía justo en las filas que el gestor más mira, las que fueron bien.
 * El error sigue teniendo prioridad —es lo que hay que leer primero—, y cuando no hay ninguno se
 * dice qué pasó en vez de dejar el hueco.
 *
 * La bitácora del backend es diagnóstico de soporte y no trae una descripción redactada por
 * evento; esto compone la mejor frase posible con lo que sí manda, sin inventar nada.
 */
/**
 * ¿El evento fue bien? Gobierna el verde de la columna «Resultado», como en la referencia.
 * Se decide por el `outcome` conocido y no por ausencia de error: un `outcome` nuevo del proveedor
 * no debe pintarse en verde solo porque todavía no tenga etiqueta.
 */
function eventoCorrecto(e: IdentityAuditEvent): boolean {
  return ['ok', 'received', 'aprobado'].includes(e.outcome);
}

/**
 * Columna «Cifrado».
 *
 * La referencia muestra ahí el algoritmo (`AES-256`, `SHA-256`). El contrato del backend NO lo
 * manda: `IdentityAuditEvent` solo trae `decryptOk`, es decir si el cuerpo cifrado del proveedor se
 * pudo descifrar. Se conserva el nombre de columna de la referencia porque habla de lo mismo —la
 * capa de cifrado del envío— pero el valor dice lo que de verdad se sabe: que se verificó, que
 * falló, o que ese evento no cifra nada. Inventar «AES-256» sería afirmar un algoritmo que este
 * frontend no conoce, en la pantalla que certifica una identidad.
 */
function auditCifradoText(e: IdentityAuditEvent, detail = false): string {
  if (e.decryptOk == null) return detail ? '—' : 'No aplica';
  if (e.decryptOk) return detail ? 'OK' : 'Verificado';
  return 'Falló';
}

function auditOutcomeTone(e: IdentityAuditEvent): StatusTone {
  if (eventoCorrecto(e)) return 'success';
  if (e.outcome === 'pendiente') return 'info';
  if (e.outcome === 'expirado') return 'warning';
  if (['error', 'rechazado', 'decrypt_failed', 'firma_invalida', 'cuerpo_invalido'].includes(e.outcome)) {
    return 'danger';
  }
  return 'neutral';
}

function auditDetailText(e: IdentityAuditEvent): string {
  // La compañía recibe el error genérico (sin nombre de proveedor ni de excepción); el Super Admin ve el técnico.
  if (e.errorType === 'error_proveedor') return 'Error al comunicar con el proveedor de identidad';
  if (e.errorType) return e.errorType;
  // Revisión manual: el mensaje crudo trae el id del revisor. Solo se muestra quién revisó (nombre, correo, rol),
  // que el backend manda únicamente al Super Admin; sin ese dato no se enseña ningún id.
  if (e.stage === 'manual_aprobado' || e.stage === 'manual_rechazado') {
    const quien = descripcionRevisor(e.revisor);
    const verbo = e.stage === 'manual_aprobado' ? 'Aprobada' : 'Rechazada';
    return quien ? `${verbo} por ${quien}` : `${verbo} en revisión manual`;
  }
  if (e.stage === 'manual_activado') {
    const quien = descripcionRevisor(e.revisor);
    return quien ? `Flujo manual activado por ${quien}` : 'Flujo manual activado';
  }
  if (e.message) {
    // Otros eventos manuales (p. ej. consulta de imágenes) citan «usuario <id>»: nunca se muestra el id.
    return e.stage.startsWith('manual_')
      ? e.message.replace(/(?:El )?usuario [0-9a-f-]{36}/gi, 'Un revisor')
      : e.message;
  }
  if (e.providerStatus) return `Estado del proveedor: ${e.providerStatus}`;
  if (e.httpStatus != null) return `Respuesta HTTP ${e.httpStatus}`;
  return 'Sin novedad';
}

/**
 * Bug #13449 — el tracking se lee de lo más reciente a lo más antiguo. El backend entrega los eventos en
 * orden cronológico; aquí se invierte para mostrar (copia; empates por fecha conservan el último registrado arriba).
 */
function masRecientePrimero(events: IdentityAuditEvent[]): IdentityAuditEvent[] {
  return [...events].reverse().sort((a, b) => Date.parse(b.occurredAt) - Date.parse(a.occurredAt));
}

/**
 * Panel de tracking de identidad compartido (CF-07, Feature #11004, HU #11007). Extraído del
 * `IdentityAuditPanel` original de `BiometricStep` y generalizado para consumirse desde Validaciones,
 * Prevalidaciones y el propio trámite con un único punto de entrada: `validationId`.
 *
 * D2 — visible para cualquier usuario autenticado del tenant con acceso al módulo (NO restringido a
 * SuperAdmin): el backend ya sanea la bitácora (sin secretos ni PII cruda), así que este componente no
 * evalúa ningún gate de rol.
 *
 * Disclosure colapsable con carga perezosa (o auto-abierto) que consulta
 * `GET /biometric-validations/{validationId}/audit` — el endpoint SIN instancia (CF-07).
 * `refreshKey` permite al drawer de prevalidación re-sincronizar la bitácora en cada poll.
 */
export function IdentityValidationTrackingPanel({
  validationId,
  tenantId,
  refreshKey = 0,
  defaultOpen = false,
  embebido = false,
  detailLayout = false,
  compacto = false,
  network = false,
}: {
  validationId: string;
  /**
   * HU #12709 — la validación es de la red de la cabeza (modo consulta): la bitácora se lee por la ruta
   * `network/**` (el servidor comprueba que la compañía dueña esté en su red). Ignora `tenantId`.
   */
  network?: boolean;
  /**
   * Compañía DUEÑA de la validación. El endpoint compara el tenant de la validación con el header
   * `X-Tenant-Id` y responde 404 si no coinciden, así que sin esto la bitácora sale vacía cada vez
   * que quien mira no pertenece a la compañía del trámite —el caso del SuperAdmin—. Opcional: quien
   * consulta dentro de su propia compañía no necesita pasarlo.
   */
  tenantId?: string | null;
  /** Cuando cambia (p. ej. cada poll del detalle), recarga la bitácora si el panel está abierto. */
  refreshKey?: number;
  /** Abrir el disclosure al montar (detalle en vivo de prevalidación). */
  defaultOpen?: boolean;
  /**
   * Oculta el botón «Ver tracking» propio del panel. Se usa cuando quien lo embebe YA ofrece el
   * desplegable —el asistente lo mete dentro del acordeón «Ver trazabilidad de validación»—, donde
   * el botón propio obligaba a un segundo clic para ver la misma tabla: dos desplegables anidados
   * para un solo contenido. Los demás consumidores (Validaciones, Prevalidaciones) lo conservan.
   */
  embebido?: boolean;
  /** Tabla del modal de Identidad: badges de resultado, «Detalle técnico», cifrado OK. */
  detailLayout?: boolean;
  /**
   * Columna angosta (detalle del trámite): cada evento va en su propia tarjeta (fecha · etapa · resultado ·
   * detalle) en vez de la tabla de cinco columnas, que ahí se estrangulaba y cortaba el texto.
   */
  compacto?: boolean;
}) {
  const [open, setOpen] = useState(defaultOpen || embebido);
  const [events, setEvents] = useState<IdentityAuditEvent[] | null>(null);
  const [referenced, setReferenced] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // HU #13919 — la bitácora se pagina (10/20/30/50) igual que el resto de tablas; una validación con
  // reenvíos y reconsultas acumula decenas de eventos.
  const pg = usePaginacion('atom.IdentityValidationTrackingPanel');
  // Los eventos no traen id: el índice (sobre la lista completa, no sobre la página) hace de clave.
  const filas = (events ?? []).map((e, i) => ({ e, i }));
  const filasVisibles = pg.paginar(filas);
  const paginacion = (
    <Pagination
      page={pg.page}
      pageSize={pg.pageSize}
      totalCount={filas.length}
      onPageChange={pg.setPage}
      onPageSizeChange={pg.setPageSize}
      ariaLabel="Paginación de la bitácora"
    />
  );
  const columnas: DataTableColumn<{ e: IdentityAuditEvent; i: number }>[] = [
    {
      key: 'fecha',
      header: 'Fecha',
      cellClassName: 'whitespace-nowrap align-top',
      render: ({ e }) => <span className="opacity-70">{formatFecha(e.occurredAt)}</span>,
    },
    {
      key: 'etapa',
      header: 'Etapa',
      cellClassName: 'font-medium align-top',
      render: ({ e }) => auditStageLabel(e.stage, detailLayout),
    },
    {
      key: 'resultado',
      header: 'Resultado',
      cellClassName: 'font-semibold align-top',
      render: ({ e }) =>
        detailLayout ? (
          <StatusBadge
            label={auditOutcomeLabel(e)}
            tone={auditOutcomeTone(e)}
            ariaLabel={`Resultado: ${auditOutcomeLabel(e)}`}
          />
        ) : (
          <span style={eventoCorrecto(e) ? { color: 'var(--flit-success-ink)' } : undefined}>
            {auditOutcomeLabel(e)}
          </span>
        ),
    },
    {
      key: 'cifrado',
      header: 'Cifrado',
      cellClassName: 'whitespace-nowrap align-top',
      render: ({ e }) => auditCifradoText(e, detailLayout),
    },
    {
      key: 'detalle',
      header: detailLayout ? 'Detalle técnico' : 'Detalle',
      cellClassName: 'align-top',
      render: ({ e }) => <span className="opacity-70">{auditDetailText(e)}</span>,
    },
  ];

  const loadAudit = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const res = network
        ? await tramitesClient.getNetworkIdentityAudit(validationId)
        : await tramitesClient.getBiometricAuditByValidation(validationId, tenantId ?? undefined);
      setEvents(masRecientePrimero(res.events));
      setReferenced(res.referencedFromOtherProcedure ?? false);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'No se pudo cargar la bitácora.');
    } finally {
      setLoading(false);
    }
  }, [validationId, tenantId, network]);

  // Carga inicial si defaultOpen; re-sync cuando el padre hace poll (refreshKey).
  useEffect(() => {
    if (!open) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga async: setState ocurre tras el await
    void loadAudit();
  }, [open, refreshKey, loadAudit]);

  const toggle = () => {
    setOpen((prev) => !prev);
  };

  return (
    <div className={embebido ? "" : "mt-3 border-t pt-3"}>
      {!embebido && (
      <button
        type="button"
        onClick={toggle}
        className="flex items-center gap-1.5 text-xs font-semibold opacity-70 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
        style={{ outlineColor: 'var(--di-action)' }}
        aria-expanded={open}
        aria-label="Ver tracking de la validación"
      >
        <Icono nombre="derecha" className={`h-3 w-3 transition-transform ${open ? 'rotate-90' : ''}`} />
        Ver tracking
      </button>
      )}

      {open && (
        <div className="mt-2 space-y-2">
          {loading && (
            <p className="text-xs opacity-60" role="status" aria-live="polite">
              Cargando bitácora…
            </p>
          )}
          {error && (
            <p className="text-xs" style={{ color: 'var(--destructive)' }} role="alert" aria-live="polite">
              {error}
            </p>
          )}
          {/*
           * HU #10350 — identidad reutilizada ("apalancada"): la validación se realizó en otro trámite
           * del mismo cliente. Aviso informativo (no error); debajo se muestra su bitácora real.
           */}
          {referenced && (
            <p
              className="rounded-lg px-2.5 py-1.5 text-xs"
              style={{ background: 'var(--di-info-soft)', color: 'var(--di-action)' }}
              role="status"
            >
              Validación reutilizada de otro trámite del mismo cliente (identidad ya verificada). El
              historial técnico corresponde a ese trámite.
            </p>
          )}
          {!loading && !error && events && events.length === 0 && (
            <p className="text-xs opacity-60">Sin eventos registrados todavía.</p>
          )}
          {events && events.length > 0 && compacto && (
            <ul className="space-y-2" aria-label="Bitácora de la validación">
              {filasVisibles.map(({ e, i }) => (
                <li key={i} className="rounded-xl border bg-card px-3 py-2.5 text-xs dark:bg-card" style={{ borderColor: 'var(--border)' }}>
                  <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
                    <span className="font-semibold">{auditStageLabel(e.stage, true)}</span>
                    <StatusBadge
                      label={auditOutcomeLabel(e)}
                      tone={auditOutcomeTone(e)}
                      ariaLabel={`Resultado: ${auditOutcomeLabel(e)}`}
                    />
                  </div>
                  <p className="mt-1 opacity-70">{formatFecha(e.occurredAt)}</p>
                  <p className="mt-1 break-words opacity-70">{auditDetailText(e)}</p>
                </li>
              ))}
            </ul>
          )}
          {events && events.length > 0 && compacto && paginacion}
          {events && events.length > 0 && !compacto && (
            // La referencia del diseño reserva un ancho mínimo y deja que la tabla ruede en
            // horizontal: son cinco columnas y la última es texto largo. Sin el mínimo, «Detalle»
            // se estrangula hasta una palabra por línea en cuanto la tarjeta va a media pantalla.
            <DataTable
              columns={columnas}
              rows={filasVisibles}
              getRowKey={({ i }) => String(i)}
              minWidth={520}
              ariaLabel="Bitácora de la validación"
              tarjeta={false}
              pagination={{
                page: pg.page,
                pageSize: pg.pageSize,
                totalCount: filas.length,
                onPageChange: pg.setPage,
                onPageSizeChange: pg.setPageSize,
              }}
            />
          )}
          {/* Épica #14781 — mismo origen que la bitácora; sin descarga si falló al cargar o es de la red. */}
          {events && events.length > 0 && !error && !network && (
            <BotonDescargarPdf
              ariaLabel="Descargar PDF de la trazabilidad de identidad"
              onDescargar={async () => {
                const { blob, filename } = await tramitesClient.downloadIdentityAuditPdf(validationId, tenantId ?? undefined);
                guardarBlob(blob, filename);
                return filename;
              }}
            />
          )}
          {events && events.length > 0 && !embebido && (
            <button
              type="button"
              onClick={() => void loadAudit()}
              disabled={loading}
              className="flex items-center gap-1 text-xs font-semibold disabled:opacity-50 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
              style={{ color: 'var(--di-action)', outlineColor: 'var(--di-action)' }}
              aria-label="Refrescar bitácora"
            >
              <Icono nombre="reintento" className={`h-2.5 w-2.5 ${loading ? 'animate-spin' : ''}`} />
              Refrescar
            </button>
          )}
        </div>
      )}
    </div>
  );
}

/** Formatea una fecha ISO a texto legible (es-CO). Devuelve el ISO crudo si no parsea. */
function formatFecha(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return formatFechaHora(d);
}

/** Texto del resultado de un evento de bitácora, anexando el código HTTP si lo hay. */
function auditOutcomeLabel(e: IdentityAuditEvent): string {
  const label = auditOutcomeText(e.outcome);
  return e.httpStatus != null ? `${label} (HTTP ${e.httpStatus})` : label;
}
