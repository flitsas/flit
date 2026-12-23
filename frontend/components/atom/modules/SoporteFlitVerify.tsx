"use client";

import { useCallback, useEffect, useId, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from "@flit/ui/Button";
import { ChipsFiltro } from "@flit/ui/ChipsFiltro";
import { Cargador } from "@flit/ui/Loader";
import { etiquetaKit } from "@flit/ui/StatusBadge";
import { InlineAlert, type InlineAlertTone } from "@/components/atom/InlineAlert";
import { StatusBadge, type StatusTone } from "@/components/atom/StatusBadge";
import { Pagination } from "@/components/atom/Pagination";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { tramitesClient } from "@/lib/api/tramites-client";
import { formatFechaCalendario, formatHoraColombia } from "@/lib/format/date";
import type {
  IdentityAuditSoporte,
  SoporteEstadoPaso,
  SoportePaso,
  SoporteTono,
} from "@/lib/api/types/procedure-runtime";

const TONO_AVISO: Record<SoporteTono, InlineAlertTone> = {
  ok: "success",
  info: "info",
  atencion: "warning",
  fallo: "error",
};

const ESTADO_PASO: Record<SoporteEstadoPaso, { label: string; tone: StatusTone }> = {
  bien: { label: "Bien", tone: "success" },
  esperando: { label: "Esperando", tone: "info" },
  atencion: { label: "Atención", tone: "warning" },
  fallo: { label: "Falló", tone: "danger" },
};

type Filtro = "todos" | "problemas";

/** Desde este número de filas aparece la paginación (el tamaño de página más pequeño del estándar). */
const FILAS_SIN_PAGINAR = 10;

function esProblema(p: SoportePaso): boolean {
  return p.estado === "atencion" || p.estado === "fallo";
}

function horaDelPaso(p: SoportePaso): string {
  const desde = formatHoraColombia(p.desde);
  const hasta = formatHoraColombia(p.hasta);
  return p.veces > 1 && hasta && hasta !== desde ? `${desde} a ${hasta}` : desde;
}

/**
 * Bug #15224 — «Soporte: FLIT y Verify», solo para el Super Admin de FLIT (quien lo monta decide). Muestra el campo
 * `soporte` de la bitácora tal cual llega: el backend redacta los textos (los mismos del PDF) y aquí no se recalculan.
 */
export function SoporteFlitVerify({
  validationId,
  tenantId,
  refreshKey = 0,
}: {
  validationId: string;
  tenantId?: string | null;
  refreshKey?: number;
}) {
  const [soporte, setSoporte] = useState<IdentityAuditSoporte | null>(null);
  const [cargado, setCargado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reintento, setReintento] = useState(0);
  const [abierto, setAbierto] = useState(true);
  const [filtro, setFiltro] = useState<Filtro>("todos");
  const pg = usePaginacion("atom.SoporteFlitVerify");
  const tituloId = useId();
  const listaId = useId();

  const consultar = useCallback(
    () => tramitesClient.getBiometricAuditByValidation(validationId, tenantId ?? undefined),
    [validationId, tenantId],
  );

  useEffect(() => {
    let cancelado = false;
    consultar().then(
      (res) => {
        if (cancelado) return;
        setSoporte(res.soporte ?? null);
        setError(null);
        setCargado(true);
      },
      (err: unknown) => {
        if (cancelado) return;
        // Un fallo de la recarga no borra lo ya mostrado.
        setError(err instanceof Error ? err.message : "No se pudo cargar la vista de soporte.");
        setCargado(true);
      },
    );
    return () => {
      cancelado = true;
    };
  }, [consultar, refreshKey, reintento]);

  const reintentar = () => {
    if (!soporte) {
      setCargado(false);
      setError(null);
    }
    setReintento((n) => n + 1);
  };

  const pasos = soporte?.pasos ?? [];
  // La clave cuenta desde el más antiguo: un paso nuevo arriba no cierra el «Detalle técnico» que se está leyendo.
  const filas = pasos.map((p, i) => ({ p, clave: `${pasos.length - i}-${p.desde}` }));
  const filtradas = filtro === "problemas" ? filas.filter((f) => esProblema(f.p)) : filas;
  const paginar = filtradas.length > FILAS_SIN_PAGINAR;
  const visibles = paginar ? pg.paginar(filtradas) : filtradas;

  const diagnostico = soporte?.diagnostico;
  return (
    <section aria-labelledby={tituloId} className="space-y-3 rounded-xl border border-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <h3 id={tituloId} className="text-[13px] font-semibold text-foreground">
          Soporte: FLIT y Verify
        </h3>
        <span {...etiquetaKit("neutral", { className: "text-[11px]" })}>
          solo administrador FLIT
        </span>
      </div>

      {!cargado ? (
        <div
          role="status"
          aria-busy="true"
          className="flex items-center gap-2 text-xs text-foreground"
        >
          <Cargador className="!h-10 !w-10" />
          <span>Cargando la vista de soporte…</span>
        </div>
      ) : null}

      {cargado && error ? (
        <InlineAlert
          tone={soporte ? "warning" : "error"}
          title="No se pudo cargar la vista de soporte."
        >
          <p>{soporte ? "Se muestra lo último que se cargó." : error}</p>
          <button
            type="button"
            onClick={reintentar}
            className={buttonClass({ variant: "secondary", className: "mt-2" })}
          >
            Reintentar
          </button>
        </InlineAlert>
      ) : null}

      {cargado && !error && !soporte ? (
        <p className="text-xs text-muted-foreground">
          Todavía no hay información de soporte para esta validación.
        </p>
      ) : null}

      {diagnostico ? (
        <InlineAlert
          tone={TONO_AVISO[diagnostico.tono] ?? "info"}
          title={diagnostico.titulo}
          vivo={false}
        >
          <p>{diagnostico.explicacion}</p>
          {diagnostico.responsable ? (
            <p className="mt-1">
              <span className="font-semibold">Responsable:</span> {diagnostico.responsable}
            </p>
          ) : null}
        </InlineAlert>
      ) : null}

      {soporte && pasos.length === 0 ? (
        <p className="text-xs text-muted-foreground">Sin pasos registrados todavía.</p>
      ) : null}

      {pasos.length > 0 ? (
        <>
          <button
            type="button"
            onClick={() => setAbierto((a) => !a)}
            aria-expanded={abierto}
            aria-controls={listaId}
            className="flex min-h-11 items-center gap-1.5 rounded px-1 text-xs font-semibold text-flit-brand-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          >
            <Icono nombre="derecha" className={`h-3 w-3 ${abierto ? "rotate-90" : ""}`} />
            Ver paso a paso
          </button>
          {abierto ? (
            <div id={listaId} className="space-y-2">
              <ChipsFiltro<Filtro>
                ariaLabel="Filtrar los pasos"
                className="[&>button]:min-h-11"
                valor={filtro}
                onChange={(v) => {
                  setFiltro(v);
                  pg.setPage(1);
                }}
                opciones={[
                  { valor: "todos", etiqueta: "Ver todo" },
                  { valor: "problemas", etiqueta: "Ver solo problemas" },
                ]}
              />
              {filtradas.length === 0 ? (
                <p className="text-xs text-muted-foreground" role="status">
                  No hay pasos con problemas.
                </p>
              ) : (
                <ol
                  className="space-y-2"
                  aria-label="Pasos entre FLIT y Verify, del más reciente al más antiguo"
                >
                  {visibles.map(({ p, clave }, i) => {
                    const estado = ESTADO_PASO[p.estado] ?? ESTADO_PASO.atencion;
                    const dia = formatFechaCalendario(p.hasta);
                    const nuevoDia =
                      i === 0 || formatFechaCalendario(visibles[i - 1].p.hasta) !== dia;
                    return (
                      <li key={clave} className="space-y-2">
                        {nuevoDia ? (
                          <p className="pt-1 text-[11px] font-semibold text-muted-foreground">
                            {dia}
                          </p>
                        ) : null}
                        <div className="rounded-xl border border-border bg-card px-3 py-2.5 text-xs">
                          <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
                            <p className="font-semibold text-foreground">
                              {horaDelPaso(p)} · {p.quien}
                            </p>
                            <StatusBadge
                              label={estado.label}
                              tone={estado.tone}
                              ariaLabel={`Estado: ${estado.label}`}
                            />
                          </div>
                          <p className="mt-1 break-words text-foreground">
                            {p.descripcion}
                            {p.veces > 1 ? (
                              <span className="text-muted-foreground"> ({p.veces} veces)</span>
                            ) : null}
                          </p>
                          {p.detalleTecnico ? (
                            <details className="mt-1">
                              <summary className="inline-flex min-h-9 cursor-pointer items-center font-semibold text-flit-brand-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2">
                                Detalle técnico
                              </summary>
                              <p className="break-all font-mono text-[11px] text-muted-foreground">
                                {p.detalleTecnico}
                              </p>
                            </details>
                          ) : null}
                        </div>
                      </li>
                    );
                  })}
                </ol>
              )}
              {paginar ? (
                <Pagination
                  page={Math.min(pg.page, Math.ceil(filtradas.length / pg.pageSize))}
                  pageSize={pg.pageSize}
                  totalCount={filtradas.length}
                  onPageChange={pg.setPage}
                  onPageSizeChange={pg.setPageSize}
                  ariaLabel="Paginación del paso a paso"
                />
              ) : null}
            </div>
          ) : null}
        </>
      ) : null}
    </section>
  );
}
