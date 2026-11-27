"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from "@flit/ui/Button";
import { UiStateBoundary } from "@flit/ui/UiStateBoundary";
import { fetchComparendosMetrics } from "@/lib/api/analytics";
import { listMyApps, type MyApp } from "@/lib/api/platform";
import {
  RUTA_BANDEJA_COMPARENDOS,
  RUTA_RESOLUCIONES_COMPARENDOS,
  baseComparendos,
  urlComparendos,
} from "@/lib/comparendos/destinos";
import { ApiError } from "@/lib/api/types";
import type { ComparendosMetricsResponse, ComparendosNitMetric } from "@/lib/api/types";
import { formatCOP } from "@/lib/format/currency";
import { PanelInicio } from "./PanelInicio";

/**
 * Secciones «Estado de Comparendos» y «Estado de Resoluciones» del Inicio (HU #14764, Feature #14763, Épica #12553):
 * una tarjeta por NIT. Una sola llamada alimenta las dos. Con el módulo apagado no se pinta nada (ni títulos); si
 * Comparendos no responde, solo estas secciones muestran el error y el resto del Inicio sigue.
 * Se monta en el Inicio del Gestor/Admin y en el del SuperAdmin (con empresa elegida); el OT no la monta.
 */

type Estado = "loading" | "ready" | "error";

const MSG_ERROR = "No se pudo cargar la información de comparendos.";
const MSG_PRODUCTO_NO_DISPONIBLE = "Comparendos aún no está disponible para tu cuenta.";
const MSG_NO_DISPONIBLE = "Comparendos no está disponible por ahora. Intenta de nuevo en unos minutos.";

export interface EstadoComparendosNitProps {
  /** Solo SuperAdmin: la empresa elegida en su Inicio. */
  tenantId?: string;
}

interface SeccionProps {
  testId: string;
  titulo: string;
  icono: "comparendos" | "documento";
  prefijoTarjeta: string;
  etiquetaValor: string;
  etiquetaTotal: string;
  valorDe: (m: ComparendosNitMetric) => number;
  /** Enlace de «Más información» (HU #14765); `null` si Comparendos no está disponible para el usuario. */
  hrefDe: (m: ComparendosNitMetric) => string | null;
  /** Cuándo el botón se queda deshabilitado, ya sabido (no mientras se consulta `me/apps`). */
  productoListo: boolean;
  totalDe: (m: ComparendosNitMetric) => number;
  items: ComparendosNitMetric[];
  estado: Estado;
  error?: string;
  onRetry: () => void;
}

function MasInformacion({ href, razonSocial, explicar }: { href: string | null; razonSocial: string; explicar: boolean }) {
  const idMotivo = useId();
  if (href) {
    return (
      <a
        href={href}
        className={`${buttonClass({ variant: "primary", size: "sm" })} mt-2 self-start`}
        aria-label={`Más información de ${razonSocial}`}
      >
        Más información
      </a>
    );
  }
  return (
    <div className="mt-2 flex flex-col items-start gap-1">
      <button
        type="button"
        disabled
        aria-describedby={explicar ? idMotivo : undefined}
        className={buttonClass({ variant: "primary", size: "sm" })}
      >
        Más información
      </button>
      {explicar && (
        <p id={idMotivo} className="text-xs text-[color:var(--di-text-tertiary)]">
          {MSG_PRODUCTO_NO_DISPONIBLE}
        </p>
      )}
    </div>
  );
}

function SeccionNit({
  testId,
  titulo,
  icono,
  prefijoTarjeta,
  etiquetaValor,
  etiquetaTotal,
  valorDe,
  hrefDe,
  productoListo,
  totalDe,
  items,
  estado,
  error,
  onRetry,
}: SeccionProps) {
  const uiStatus = estado === "ready" && items.length === 0 ? "empty" : estado;
  return (
    <PanelInicio data-testid={testId} titulo={titulo} icono={icono}>
      <UiStateBoundary
        status={uiStatus}
        errorMessage={error}
        onRetry={onRetry}
        emptyMessage="No hay información"
        skeletonRows={2}
      >
        <ul className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4" aria-label={titulo}>
          {items.map((m) => (
            <li
              key={m.nitId}
              data-testid={`${prefijoTarjeta}-${m.nitId}`}
              className="flex min-w-0 flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4"
            >
              <h3 className="text-base font-semibold leading-tight text-[color:var(--kit-azul-texto)] break-words">
                {m.businessName}
              </h3>
              <p className="text-[0.8125rem] text-[color:var(--di-text-tertiary)]">
                {m.documentType} - {m.nit}
              </p>
              <dl className="mt-1 grid gap-1 text-sm text-[color:var(--di-text-primary)]">
                <div className="flex flex-wrap justify-between gap-x-2">
                  <dt className="text-[color:var(--di-text-secondary)]">{etiquetaValor}</dt>
                  <dd className="font-semibold">{formatCOP(valorDe(m))}</dd>
                </div>
                <div className="flex flex-wrap justify-between gap-x-2">
                  <dt className="text-[color:var(--di-text-secondary)]">{etiquetaTotal}</dt>
                  <dd className="font-semibold">{totalDe(m)}</dd>
                </div>
              </dl>
              <MasInformacion href={hrefDe(m)} razonSocial={m.businessName} explicar={productoListo} />
            </li>
          ))}
        </ul>
      </UiStateBoundary>
    </PanelInicio>
  );
}

export function EstadoComparendosNit({ tenantId }: EstadoComparendosNitProps) {
  const [estado, setEstado] = useState<Estado>("loading");
  const [datos, setDatos] = useState<ComparendosMetricsResponse | null>(null);
  const [error, setError] = useState<string>();
  const [reloadKey, setReloadKey] = useState(0);
  const retry = useCallback(() => setReloadKey((k) => k + 1), []);
  // HU #14765 — host de Comparendos desde me/apps; solo se pide cuando hay secciones que mostrar. `null` = aún no se sabe.
  const [apps, setApps] = useState<MyApp[] | null>(null);
  const [appsListas, setAppsListas] = useState(false);
  const hayModulo = estado === "ready" && datos?.moduleEnabled === true;

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setEstado("loading");
    fetchComparendosMetrics(tenantId, controller.signal)
      .then((res) => {
        if (controller.signal.aborted) return;
        setDatos(res);
        setEstado("ready");
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted || (err as Error).name === "AbortError") return;
        setError(err instanceof ApiError && err.status === 503 ? MSG_NO_DISPONIBLE : MSG_ERROR);
        setEstado("error");
      });
    return () => controller.abort();
  }, [tenantId, reloadKey]);

  useEffect(() => {
    if (!hayModulo) return;
    let vigente = true;
    listMyApps()
      .then((lista) => vigente && setApps(lista))
      .catch(() => vigente && setApps(null))
      .finally(() => vigente && setAppsListas(true));
    return () => {
      vigente = false;
    };
  }, [hayModulo]);

  // Módulo apagado: ni secciones ni títulos.
  if (estado === "ready" && datos && !datos.moduleEnabled) return null;

  // Aún no se sabe si el módulo está activo: un esqueleto sin títulos, para no pintar secciones a quien no las tiene.
  if (estado === "loading") {
    return (
      <div data-testid="estado-comparendos-cargando">
        <UiStateBoundary status="loading" skeletonRows={2} />
      </div>
    );
  }

  const items = datos?.items ?? [];
  const base = baseComparendos(apps);
  const hrefA = (ruta: string) => (m: ComparendosNitMetric) =>
    base ? urlComparendos(base, ruta, m.nitId, tenantId) : null;
  return (
    <>
      <SeccionNit
        testId="panel-estado-comparendos"
        titulo="Estado de Comparendos"
        icono="comparendos"
        prefijoTarjeta="tarjeta-nit"
        etiquetaValor="Valor comparendos:"
        etiquetaTotal="Total comparendos:"
        valorDe={(m) => m.comparendosValue}
        hrefDe={hrefA(RUTA_BANDEJA_COMPARENDOS)}
        productoListo={appsListas}
        totalDe={(m) => m.comparendosCount}
        items={items}
        estado={estado}
        error={error}
        onRetry={retry}
      />
      <SeccionNit
        testId="panel-estado-resoluciones"
        titulo="Estado de Resoluciones"
        icono="documento"
        prefijoTarjeta="tarjeta-res-nit"
        etiquetaValor="Valor resoluciones:"
        etiquetaTotal="Total resoluciones:"
        valorDe={(m) => m.resolutionsValue}
        hrefDe={hrefA(RUTA_RESOLUCIONES_COMPARENDOS)}
        productoListo={appsListas}
        totalDe={(m) => m.resolutionsCount}
        items={items}
        estado={estado}
        error={error}
        onRetry={retry}
      />
    </>
  );
}
