'use client';

import { useCallback, useEffect, useId, useState } from 'react';
import { tramitesClient } from '@/lib/api/tramites-client';
import {
  estadoDeIdentidad,
  hitosDeIdentidad,
  type HitoIdentidad,
  type TonoIdentidad,
} from '@/lib/tramites/identidad-lectura';
import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

import { formatFechaHora } from '@/lib/format/date';
import { VIGENCIA_DIAS } from '@/lib/identity/vigencia';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
/**
 * HU #12186 — la validación de identidad de UNA persona, contada para quien gestiona el trámite.
 *
 * <p>No construye ningún dato nuevo: es presentación sobre la bitácora que ya se consultaba. Delante, quién es y
 * en qué está; debajo, la validación actual con su historial y las anteriores plegadas (Bug #15279).</p>
 *
 * <p><b>Ninguna mención a servicios externos en la capa visible</b> (decisión de producto del
 * Feature #12180): eso lo hace valer `lib/tramites/identidad-lectura.ts`, que es lo único que
 * alimenta esta parte.</p>
 */
export function IdentidadLecturaHumana({
  validations,
  rolLabel,
  tenantId,
}: {
  /** Las validaciones de la MISMA persona, de la más reciente a la más antigua (al menos una). */
  validations: BiometricValidation[];
  /** «Comprador», «Vendedor»… El rol lo sabe quien abre el modal, no la validación. */
  rolLabel?: string | null;
  /**
   * Compañía DUEÑA del trámite.
   *
   * <p>No es opcional por comodidad: el endpoint de la bitácora compara el tenant de la validación
   * con el header `X-Tenant-Id` y responde <b>404</b> si no coinciden. Sin esto, quien mira un
   * trámite de otra compañía —el SuperAdmin, todos los días— recibía un 404 y la línea de tiempo
   * salía vacía.</p>
   */
  tenantId?: string | null;
}) {
  const [actual, ...anteriores] = validations;
  const [verTodas, setVerTodas] = useState(false);
  const bitacora = useBitacora(actual.id, tenantId);
  const estado = estadoDeIdentidad(actual, new Date(), bitacora.eventos);
  const enPantalla = new Set(validations.map((v) => v.id));
  const visibles = verTodas ? anteriores : anteriores.slice(0, ANTERIORES_A_LA_VISTA);
  const sinEnviar = actual.status === 'error_envio' || actual.status === 'pendiente_envio';

  return (
    <section
      aria-label={`Validación de identidad de ${actual.name}`}
      className="rounded-2xl border border-border bg-card"
    >
      <header className="flex flex-wrap items-baseline gap-x-2 gap-y-1 border-b border-border px-4 py-3">
        <span className="text-sm font-bold text-flit-primary dark:text-white">{actual.name}</span>
        <span className="text-xs text-flit-primary/55 dark:text-white/50">
          {[actual.documentType, actual.documentNumber].filter(Boolean).join(' ')}
          {rolLabel ? ` · ${rolLabel.toLocaleLowerCase('es')}` : ''}
        </span>
        <span className="ml-auto">
          <Pildora label={estado.label} tono={estado.tono} />
        </span>
      </header>

      {/* Qué pasó y, si hay algo que hacer, qué. Un rechazo que no dice por qué obliga a llamar a
          soporte; con el motivo y la salida, el gestor resuelve solo. */}
      {estado.explicacion || estado.accion ? (
        <div className="border-b border-border px-4 py-3">
          {estado.explicacion ? (
            <p className="text-xs leading-relaxed text-flit-primary/85 dark:text-white/75">
              {estado.explicacion}
            </p>
          ) : null}
          {estado.accion ? (
            <p className="mt-1 text-xs leading-relaxed text-flit-primary/60 dark:text-white/50">
              {estado.accion}
            </p>
          ) : null}
        </div>
      ) : null}

      <div className="px-4 py-3">
        <h3 className="mb-3 text-xs font-bold text-flit-primary dark:text-white">
          Validación actual
          {actual.createdAt ? ` · ${sinEnviar ? 'registrada' : 'enviada'} ${fecha(actual.createdAt)}` : ''}
        </h3>
        <Historial validation={actual} bitacora={bitacora} enPantalla={enPantalla} />
      </div>

      {anteriores.length > 0 ? (
        <ul aria-label="Validaciones anteriores" className="border-t border-border">
          {visibles.map((v) => (
            <Anterior key={v.id} validation={v} tenantId={tenantId} enPantalla={enPantalla} />
          ))}
        </ul>
      ) : null}
      {!verTodas && anteriores.length > ANTERIORES_A_LA_VISTA ? (
        <div className="border-t border-border px-4 py-2">
          <button
            type="button"
            onClick={() => setVerTodas(true)}
            className="min-h-11 text-xs font-semibold text-flit-brand-ink underline underline-offset-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          >
            Ver anteriores ({anteriores.length - ANTERIORES_A_LA_VISTA})
          </button>
        </div>
      ) : null}

      {/*
       * NO hay bitácora técnica aquí: este modal lo abre CUALQUIERA que pueda ver el listado y la bitácora enseña
       * proveedor, códigos HTTP y reintentos. `IdentityValidationTrackingPanel` sigue montado en el expediente, en el
       * paso de biometría y en los drawers de identidad. Si algún día vuelve aquí, tiene que ir detrás de un permiso.
       */}
    </section>
  );
}

/** Con la actual, las 3 últimas. */
const ANTERIORES_A_LA_VISTA = 2;

function Anterior({
  validation,
  tenantId,
  enPantalla,
}: {
  validation: BiometricValidation;
  tenantId?: string | null;
  enPantalla: ReadonlySet<string>;
}) {
  const [abierta, setAbierta] = useState(false);
  const cuerpoId = useId();

  return (
    <li className="border-b border-border last:border-b-0">
      <button
        type="button"
        aria-expanded={abierta}
        aria-controls={abierta ? cuerpoId : undefined}
        onClick={() => setAbierta((a) => !a)}
        className="flex min-h-11 w-full items-center justify-between gap-2 px-4 py-2 text-left text-xs font-semibold text-flit-primary/80 focus-visible:outline focus-visible:outline-2 focus-visible:-outline-offset-2 dark:text-white/70"
      >
        <span>{resumenAnterior(validation)}</span>
        <span aria-hidden="true">{abierta ? '▾' : '▸'}</span>
      </button>
      {abierta ? (
        <div id={cuerpoId} className="px-4 pb-3 pt-1">
          <DetalleAnterior validation={validation} tenantId={tenantId} enPantalla={enPantalla} />
        </div>
      ) : null}
    </li>
  );
}

/** Se monta al desplegar: la bitácora de una anterior solo se pide si alguien la abre. */
function DetalleAnterior({
  validation,
  tenantId,
  enPantalla,
}: {
  validation: BiometricValidation;
  tenantId?: string | null;
  enPantalla: ReadonlySet<string>;
}) {
  const bitacora = useBitacora(validation.id, tenantId);
  return <Historial validation={validation} bitacora={bitacora} enPantalla={enPantalla} />;
}

/** «Anterior · aprobada 18/11/2026 · venció 18/12/2026»: desenlace y fechas sin abrir. */
function resumenAnterior(v: BiometricValidation): string {
  const partes = ['Anterior'];
  const creada = v.createdAt ? fechaCorta(v.createdAt) : null;

  if (v.status === 'aprobado') {
    partes.push(v.validatedAt ? `aprobada ${fechaCorta(v.validatedAt)}` : 'aprobada');
    const fin = v.vencidaPorAdminAt ?? v.vigenciaHasta ?? finDeVigencia(v.validatedAt);
    if (fin && (v.identidadVencida || v.vencidaPorAdminAt || Date.parse(fin) <= Date.now()))
      partes.push(`venció ${fechaCorta(fin)}`);
  } else {
    const desenlace =
      v.status === 'rechazado'
        ? 'rechazada'
        : v.status === 'error_envio'
          ? 'no se pudo enviar'
          : v.status === 'expirado' || v.expired
            ? 'enlace vencido'
            : 'sin terminar';
    partes.push(desenlace);
    if (creada) partes.push(`${v.status === 'error_envio' ? 'registrada' : 'enviada'} ${creada}`);
  }
  return partes.join(' · ');
}

/** Medianoche de Colombia (UTC-5) del día 30: misma regla del servidor cuando no manda la fecha. */
function finDeVigencia(validatedAt: string | null | undefined): string | null {
  const aprobada = validatedAt ? Date.parse(validatedAt) : Number.NaN;
  if (Number.isNaN(aprobada)) return null;
  const CINCO_HORAS = 5 * 3_600_000;
  const DIA = 86_400_000;
  const dia = Math.floor((aprobada - CINCO_HORAS) / DIA);
  return new Date((dia + VIGENCIA_DIAS) * DIA + CINCO_HORAS).toISOString();
}

function useBitacora(validationId: string, tenantId?: string | null) {
  const [eventos, setEventos] = useState<IdentityAuditEvent[]>([]);
  const [cargando, setCargando] = useState(true);
  const [fallo, setFallo] = useState(false);
  const [reintento, setReintento] = useState(0);

  const cargar = useCallback(async () => {
    try {
      const res = await tramitesClient.getBiometricAuditByValidation(validationId, tenantId ?? undefined);
      return { eventos: res.events ?? [], fallo: false };
    } catch {
      // La lectura no se cae: el estado y el motivo salen de la validación misma. Pero el fallo SE DICE:
      // devolver lista vacía en silencio hacía que un error se leyera como «no tiene historial».
      return { eventos: [] as IdentityAuditEvent[], fallo: true };
    }
  }, [validationId, tenantId]);

  // No hace falta reponer `cargando` al cambiar de validación: quien lo usa se monta por validación (`key`).
  useEffect(() => {
    let cancelado = false;
    void (async () => {
      const res = await cargar();
      if (cancelado) return;
      setEventos(res.eventos);
      setFallo(res.fallo);
      setCargando(false);
    })();
    return () => {
      cancelado = true;
    };
    // `reintento` no lo usa `cargar`: es lo que vuelve a disparar ESTE efecto al pulsar el botón.
  }, [cargar, reintento]);

  const reintentar = () => {
    setCargando(true);
    setFallo(false);
    setReintento((n) => n + 1);
  };

  return { eventos, cargando, fallo, reintentar };
}

function Historial({
  validation,
  bitacora,
  enPantalla,
}: {
  validation: BiometricValidation;
  bitacora: ReturnType<typeof useBitacora>;
  enPantalla: ReadonlySet<string>;
}) {
  const { eventos, cargando, fallo, reintentar } = bitacora;
  // La bitácora de una validación nueva repite la aprobación y el vencimiento anteriores: si esa anterior ya
  // está en esta ventana, aquí no se pintan otra vez.
  const hitos = hitosDeIdentidad(
    validation,
    eventos.filter((e) => !e.validacionAnteriorId || !enPantalla.has(e.validacionAnteriorId)),
  );

  if (cargando)
    return (
      <p className="text-xs text-flit-primary/55 dark:text-white/50" role="status" aria-live="polite">
        Cargando el historial…
      </p>
    );
  // Un fallo NO se disfraza de «no hay nada»; con el reintento a mano se resuelve un corte pasajero.
  if (fallo)
    return (
      <div role="alert">
        <p className="text-xs text-flit-primary/70 dark:text-white/60">
          No se pudo cargar el historial de esta validación.
        </p>
        <button
          type="button"
          onClick={reintentar}
          className="mt-1 text-xs font-semibold text-flit-brand-ink underline underline-offset-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
        >
          Reintentar
        </button>
      </div>
    );
  if (hitos.length === 0)
    return (
      <p className="text-xs text-flit-primary/55 dark:text-white/50">Todavía no hay movimientos que mostrar.</p>
    );
  return (
    <ol
      aria-label="Historial de la validación"
      className="relative space-y-3 border-l pl-4"
      style={{ borderColor: 'var(--border)' }}
    >
      {hitos.map((hito, i) => (
        <Hito key={hito.id} hito={hito} vigente={i === 0} />
      ))}
    </ol>
  );
}

/** UI Kit 2026: tono de la etiqueta del kit por significado (el «neutro» de identidad es informativo). */
const TONO_KIT: Record<TonoIdentidad, 'success' | 'warning' | 'danger' | 'info'> = {
  ok: 'success',
  pendiente: 'warning',
  alerta: 'danger',
  neutro: 'info',
};

function Pildora({ label, tono }: { label: string; tono: TonoIdentidad }) {
  return (
    <span {...etiquetaKit(TONO_KIT[tono])}>
      <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
      {label}
    </span>
  );
}

const TONO_PUNTO: Record<TonoIdentidad, string> = {
  ok: 'var(--flit-success-ink)',
  pendiente: 'var(--badge-warning-fg)',
  alerta: 'var(--destructive)',
  neutro: 'var(--color-flit-brand)',
};

export function Hito({ hito, vigente }: { hito: HitoIdentidad; vigente: boolean }) {
  return (
    <li className="relative">
      <span
        className="absolute -left-[21px] top-1 h-2.5 w-2.5 rounded-full"
        style={{
          background: TONO_PUNTO[hito.tono],
          // El vigente lleva halo; los anteriores, no. La lista está en orden inverso, así que el
          // vigente es el primero. El color por sí solo no distingue nada: el texto ya lo dice.
          boxShadow: vigente ? `0 0 0 3px color-mix(in srgb, ${TONO_PUNTO[hito.tono]} 20%, transparent)` : undefined,
        }}
        aria-hidden="true"
      />
      <p className="text-xs font-semibold text-flit-primary dark:text-white">{hito.titulo}</p>
      {hito.detalle ? (
        <p
          className={
            hito.destacado
              ? 'mt-0.5 break-words text-xs font-semibold text-flit-primary dark:text-white'
              : 'mt-0.5 break-words text-xs text-flit-primary/70 dark:text-white/60'
          }
        >
          {hito.detalle}
        </p>
      ) : null}
      {hito.accion ? (
        <p
          className="mt-1 break-words rounded-lg px-2.5 py-1.5 text-xs"
          style={{ background: 'var(--di-warning-soft)', color: 'var(--di-warning)' }}
        >
          {hito.accion}
        </p>
      ) : null}
      {hito.reenviadoPor ? (
        <p className="mt-0.5 text-xs text-flit-primary/70 dark:text-white/60">{hito.reenviadoPor}</p>
      ) : null}
      {hito.activadoPor ? (
        <p className="mt-0.5 text-xs text-flit-primary/70 dark:text-white/60">{hito.activadoPor}</p>
      ) : null}
      {hito.revisadoPor ? (
        <p className="mt-0.5 text-xs text-flit-primary/70 dark:text-white/60">{hito.revisadoPor}</p>
      ) : null}
      <p className="mt-0.5 font-mono text-[11px] text-flit-primary/50 dark:text-white/40">
        {fecha(hito.cuando)}
        {hito.despuesDe ? ` · ${hito.despuesDe}` : ''}
      </p>
    </li>
  );
}

/** Solo el día («dd/mm/aaaa») para la línea plegada. */
function fechaCorta(iso: string): string {
  return fecha(iso).slice(0, 10);
}

function fecha(iso: string): string {
  try {
    return formatFechaHora(new Date(iso));
  } catch {
    return iso;
  }
}
