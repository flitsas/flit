'use client';

import { useCallback, useEffect, useState } from 'react';
import { tramitesClient } from '@/lib/api/tramites-client';
import {
  estadoDeIdentidad,
  hitosDeIdentidad,
  type HitoIdentidad,
  type TonoIdentidad,
} from '@/lib/tramites/identidad-lectura';
import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

import { formatFechaHora } from '@/lib/format/date';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
/**

 * HU #12186 — la validación de identidad de UNA persona, contada para quien gestiona el trámite.
 *
 * <p>No construye ningún dato nuevo: es presentación sobre la bitácora que ya se consultaba. Lo que
 * cambia es qué se ve primero. Delante, quién se validó, en qué quedó y cuándo; detrás, la bitácora
 * técnica de siempre, intacta, para cuando algo falla de verdad y soporte necesita diagnosticar.</p>
 *
 * <p><b>Ninguna mención a servicios externos en la capa visible</b> (decisión de producto del
 * Feature #12180): eso lo hace valer `lib/tramites/identidad-lectura.ts`, que es lo único que
 * alimenta esta parte.</p>
 */
export function IdentidadLecturaHumana({
  validation,
  rolLabel,
  tenantId,
}: {
  validation: BiometricValidation;
  /** «Comprador», «Vendedor»… El rol lo sabe quien abre el modal, no la validación. */
  rolLabel?: string | null;
  /**
   * Compañía DUEÑA del trámite.
   *
   * <p>No es opcional por comodidad: el endpoint de la bitácora compara el tenant de la validación
   * con el header `X-Tenant-Id` y responde <b>404</b> si no coinciden. Sin esto, quien mira un
   * trámite de otra compañía —el SuperAdmin, todos los días— recibía un 404 y la línea de tiempo
   * salía vacía, mientras las tarjetas de al lado sí cargaban porque el expediente sí lo mandaba.
   * Las dos llamadas del mismo modal tienen que hablar de la misma compañía.</p>
   */
  tenantId?: string | null;
}) {
  const [eventos, setEventos] = useState<IdentityAuditEvent[]>([]);
  const [cargando, setCargando] = useState(true);
  const [fallo, setFallo] = useState(false);
  const [reintento, setReintento] = useState(0);

  const cargar = useCallback(async () => {
    try {
      const res = await tramitesClient.getBiometricAuditByValidation(
        validation.id,
        tenantId ?? undefined,
      );
      return { eventos: res.events ?? [], fallo: false };
    } catch {
      // La lectura no se cae: el estado y el motivo salen de la validación misma, y son lo que
      // responde la pregunta. Pero el fallo SE DICE. Devolver lista vacía en silencio hacía que un
      // error se leyera como «esta persona no tiene historial», que es una afirmación falsa — y fue
      // exactamente lo que escondió durante semanas el 404 por tenant.
      return { eventos: [] as IdentityAuditEvent[], fallo: true };
    }
  }, [validation.id, tenantId]);

  // No hace falta reponer `cargando` al cambiar de validación: el padre monta un componente por
  // validación (`key={v.id}`), así que otra validación es otra instancia y arranca en `true`.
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

  const estado = estadoDeIdentidad(validation, new Date(), eventos);
  const hitos = hitosDeIdentidad(validation, eventos);

  return (
    <section
      aria-label={`Validación de identidad de ${validation.name}`}
      className="rounded-2xl border border-border bg-card"
    >
      <header className="flex flex-wrap items-baseline gap-x-2 gap-y-1 border-b border-border px-4 py-3">
        <span className="text-sm font-bold text-flit-primary dark:text-white">{validation.name}</span>
        <span className="text-xs text-flit-primary/55 dark:text-white/50">
          {[validation.documentType, validation.documentNumber].filter(Boolean).join(' ')}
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
        {cargando ? (
          <p className="text-xs text-flit-primary/55 dark:text-white/50" role="status" aria-live="polite">
            Cargando el historial…
          </p>
        ) : fallo ? (
          /* Un fallo NO se disfraza de «no hay nada»: son cosas distintas y el gestor tiene que
             poder distinguirlas. Con el reintento a mano, además, se resuelve solo el caso más
             común, que es un corte de red pasajero. */
          <div role="alert">
            <p className="text-xs text-flit-primary/70 dark:text-white/60">
              No se pudo cargar el historial de esta validación.
            </p>
            <button
              type="button"
              onClick={() => {
                setCargando(true);
                setFallo(false);
                setReintento((n) => n + 1);
              }}
              className="mt-1 text-xs font-semibold text-flit-brand-ink underline underline-offset-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
            >
              Reintentar
            </button>
          </div>
        ) : hitos.length === 0 ? (
          <p className="text-xs text-flit-primary/55 dark:text-white/50">
            Todavía no hay movimientos que mostrar.
          </p>
        ) : (
          <ol
            aria-label="Historial de la validación"
            className="relative space-y-3 border-l pl-4"
            style={{ borderColor: 'var(--border)' }}
          >
            {hitos.map((hito, i) => (
              <Hito key={hito.id} hito={hito} vigente={i === 0} />
            ))}
          </ol>
        )}
      </div>

      {/*
       * NO hay bitácora técnica aquí.
       *
       * La hubo: un desplegable «Bitácora técnica (soporte)» al pie de este panel. Se quitó porque
       * este modal lo abre CUALQUIERA que pueda ver el listado —no hay permiso que lo acote—, y lo
       * que la bitácora enseña es el nombre del proveedor de biometría, los códigos HTTP y los
       * reintentos de integración. Eso no es información del gestor: es diagnóstico, y ponerlo a un
       * clic de la fila lo convierte en parte de la lectura normal del trámite.
       *
       * No se pierde: `IdentityValidationTrackingPanel` sigue vivo y sigue montado en el expediente
       * (`detalle/TramiteDetalleIdentidad`), en el paso de biometría y en los drawers de identidad,
       * que es donde soporte lo consulta. Si algún día debe volver a este panel, tiene que venir
       * detrás de un permiso —`usePermissions` / `hasPermission`—, no abierto.
       */}
    </section>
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

function fecha(iso: string): string {
  try {
    return formatFechaHora(new Date(iso));
  } catch {
    return iso;
  }
}
