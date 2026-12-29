"use client";

import { Fragment, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { etiquetaKit, ETIQUETA_PUNTO_CLS, type StatusBadgeTone } from "@flit/ui/StatusBadge";
import { TarjetaPlegable } from "@flit/ui/TarjetaPlegable";
import { mensajeErrorFijo } from "@/lib/errores";
import { fechaCorta, formatearPesos } from "@/lib/tablero/detalle";
import { listarConsultasImpuesto, verificarPagoImpuesto, type ConsultaImpuesto } from "@/lib/tablero/impuestoConsultas";

const TITULO_CLS = "text-sm font-semibold text-flit-primary";
const SONDEO_MS = 5_000;
export const TEXTO_PASO_PAZ_Y_SALVO = "Pasó a paz y salvo";

type Carga = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; consultas: ConsultaImpuesto[] };

const enCurso = (c: ConsultaImpuesto) => c.estado === "EN_CURSO" || c.estado === "PENDIENTE";

/**
 * Total del acordeón. Solo un monto finito mayor o igual a cero, y nunca si la consulta terminó en error.
 * Sin dato, negativo o error: no se muestra (no se sustituye por «Sin dato» ni por $ 0).
 */
export function montoConsultaVisible(c: ConsultaImpuesto): number | null {
  if (c.estado === "ERROR") return null;
  return typeof c.monto_total === "number" && Number.isFinite(c.monto_total) && c.monto_total >= 0 ? c.monto_total : null;
}

/** Marca de resultado de una consulta (B10): Con deuda, Paz y salvo, En curso o Con error. Siempre con texto. */
export function marcaConsulta(c: ConsultaImpuesto): { texto: string; tono: StatusBadgeTone } {
  if (enCurso(c)) return { texto: "En curso", tono: "info" };
  if (c.estado === "ERROR") return { texto: "Con error", tono: "danger" };
  if (c.tiene_deuda === true) return { texto: "Con deuda", tono: "warning" };
  if (c.tiene_deuda === false) return { texto: "Paz y salvo", tono: "success" };
  return { texto: "Sin resultado", tono: "neutral" };
}

function Marca({ texto, tono }: { texto: string; tono: StatusBadgeTone }) {
  const kit = etiquetaKit(tono);
  return (
    <span className={kit.className} style={kit.style}>
      <span aria-hidden="true" className={ETIQUETA_PUNTO_CLS} />
      {texto}
    </span>
  );
}

const hora = (iso: string) => new Intl.DateTimeFormat("es-CO", { timeZone: "America/Bogota", hour: "2-digit", minute: "2-digit", hour12: false }).format(new Date(iso));
const fechaBogota = (iso: string) => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date(iso));

/**
 * B10: consultas de impuesto de la placa en acordeones (de la más reciente a la más antigua), cada una con su fecha y su
 * marca de resultado. El total solo si llegó un monto ≥ 0 y la consulta no terminó en error. Entre una consulta con
 * deuda y la siguiente en paz y salvo, el rótulo «Pasó a paz y salvo». «Verificar pago» (con permiso de consultar) pide una consulta nueva que ignora la regla del mismo día (D10.1);
 * mientras alguna está en curso, se vuelve a leer. Cuatro estados: cargando, error con Reintentar, vacío y lleno.
 */
export function ConsultasImpuesto({
  diagnosticoId,
  vehiculoId,
  puedeVerificar,
  intervaloSondeoMs = SONDEO_MS,
}: {
  diagnosticoId: string;
  vehiculoId: string;
  puedeVerificar: boolean;
  intervaloSondeoMs?: number;
}) {
  const [carga, setCarga] = useState<Carga>({ tipo: "cargando" });
  const [vuelta, setVuelta] = useState(0);
  const [enviando, setEnviando] = useState(false);
  const [aviso, setAviso] = useState<{ tono: "success" | "error"; texto: string } | null>(null);

  useEffect(() => {
    const control = new AbortController();
    listarConsultasImpuesto(diagnosticoId, vehiculoId, control.signal).then(
      (consultas) => {
        if (!control.signal.aborted) setCarga({ tipo: "listo", consultas });
      },
      (e: unknown) => {
        if (!control.signal.aborted) setCarga((c) => (c.tipo === "listo" ? c : { tipo: "error", texto: mensajeErrorFijo(e, "Revisa tu conexión e intenta de nuevo.") }));
      },
    );
    return () => control.abort();
  }, [diagnosticoId, vehiculoId, vuelta]);

  const sondear = carga.tipo === "listo" && carga.consultas.some(enCurso);
  useEffect(() => {
    if (!sondear) return;
    const t = setTimeout(() => setVuelta((n) => n + 1), intervaloSondeoMs);
    return () => clearTimeout(t);
  }, [sondear, carga, intervaloSondeoMs]);

  async function verificar() {
    setEnviando(true);
    setAviso(null);
    try {
      await verificarPagoImpuesto(diagnosticoId, vehiculoId);
      setAviso({ tono: "success", texto: "Consulta enviada: el resultado aparece en la lista." });
      setVuelta((n) => n + 1);
    } catch (e) {
      setAviso({ tono: "error", texto: mensajeErrorFijo(e, "No se pudo verificar el pago. Intenta de nuevo.") });
    } finally {
      setEnviando(false);
    }
  }

  let cuerpo;
  if (carga.tipo === "cargando") cuerpo = <VehicleLoader label="Cargando las consultas de impuesto…" />;
  else if (carga.tipo === "error")
    cuerpo = (
      <InlineAlert
        tone="error"
        title="No se pudieron cargar las consultas de impuesto"
        action={
          <Button
            variant="secondary"
            size="sm"
            onClick={() => {
              setCarga({ tipo: "cargando" });
              setVuelta((n) => n + 1);
            }}
          >
            Reintentar
          </Button>
        }
      >
        {carga.texto}
      </InlineAlert>
    );
  else if (carga.consultas.length === 0) cuerpo = <p className="text-sm text-muted-foreground">Aún no hay consultas de impuesto de esta placa.</p>;
  else {
    const lista = carga.consultas;
    cuerpo = (
      <div className="flex flex-col gap-2">
        {lista.map((c, i) => {
          const marca = marcaConsulta(c);
          const monto = montoConsultaVisible(c);
          const anterior = lista[i + 1];
          const pasoAPazYSalvo = anterior && marcaConsulta(anterior).texto === "Con deuda" && marca.texto === "Paz y salvo";
          // Clave por posición desde la más antigua: el id de la consulta en vuelo es el de su trabajo y al terminar pasa al
          // del intento (contrato 1.9.0), y la fecha puede moverse; con el id de clave el acordeón se remontaría y saltaría.
          return (
            <Fragment key={`consulta-${lista.length - 1 - i}`}>
              {pasoAPazYSalvo ? (
                <p role="note" className="rounded-[9px] border border-[var(--badge-success-border)] bg-[var(--badge-success-bg)] px-3 py-2 text-xs font-semibold text-[var(--badge-success-fg)]">
                  {TEXTO_PASO_PAZ_Y_SALVO}
                </p>
              ) : null}
              <TarjetaPlegable
                nivelTitulo={4}
                abiertaInicial={i === 0}
                titulo={
                  <span className="flex flex-wrap items-center gap-2">
                    <span className="sr-only">Consulta del </span>
                    <time dateTime={c.fecha} className="tabular-nums">{`${fechaCorta(fechaBogota(c.fecha))} ${hora(c.fecha)}`}</time>
                    <Marca {...marca} />
                    {monto === null ? null : <span className="ml-auto tabular-nums">{formatearPesos(monto)}</span>}
                  </span>
                }
              >
                <p className="text-sm">
                  {marca.texto === "Con deuda"
                    ? monto === null
                      ? "La fuente informó deuda."
                      : `La fuente informó deuda por ${formatearPesos(monto)}.`
                    : marca.texto === "Paz y salvo"
                      ? "La fuente informó paz y salvo."
                      : marca.texto === "En curso"
                        ? "La consulta sigue en curso."
                        : "La consulta terminó sin resultado."}
                </p>
              </TarjetaPlegable>
            </Fragment>
          );
        })}
      </div>
    );
  }

  return (
    <section aria-label="Consultas de impuesto de la placa" className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className={TITULO_CLS}>Consultas de impuesto</h3>
        {puedeVerificar ? (
          <Button size="sm" onClick={() => void verificar()} cargando={enviando}>
            Verificar pago
          </Button>
        ) : null}
      </div>
      <div role="status" aria-live="polite" aria-atomic="true">
        {aviso ? (
          <InlineAlert tone={aviso.tono} vivo={false}>
            {aviso.texto}
          </InlineAlert>
        ) : null}
      </div>
      {cuerpo}
    </section>
  );
}
