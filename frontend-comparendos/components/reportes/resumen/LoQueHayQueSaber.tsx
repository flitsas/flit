"use client";

import Link from "next/link";
import { InlineAlert } from "@flit/ui";
import { Cargador } from "@flit/ui/Loader";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { accionEnlace, cifraHallazgo, hrefEnlace, type AlcanceEnlace, type Hallazgo } from "@/lib/gerente";
import type { Carga } from "@/lib/useCarga";

type EstadoCarga = Carga<unknown>["estado"];

const TARJETA_CLS =
  "flex min-w-0 flex-col gap-1 rounded-[9px] border border-[color:var(--di-border)] bg-card px-4 py-3 no-underline";

function Tarjeta({ h, alcance }: { h: Hallazgo; alcance: AlcanceEnlace }) {
  const alerta = h.gravedad === "alerta";
  const cifra = cifraHallazgo(h);
  const contenido = (
    <>
      <span
        className="text-2xl font-bold leading-tight tabular-nums"
        style={{ color: alerta ? "var(--badge-warning-fg)" : "var(--kit-azul-texto)" }}
      >
        {cifra}
      </span>
      <span className="text-sm font-semibold leading-snug text-[color:var(--di-text-primary)]">{h.titulo}</span>
      <span className="text-xs text-[color:var(--di-text-tertiary)]">{h.detalle}</span>
      {h.enlace && <span className="mt-auto pt-1 text-[0.8125rem] font-semibold text-[color:var(--kit-azul-texto)]">{accionEnlace(h.enlace)}</span>}
    </>
  );
  if (!h.enlace) return <li className={TARJETA_CLS}>{contenido}</li>;
  return (
    <li className="flex min-w-0">
      <Link
        href={hrefEnlace(h.enlace, alcance)}
        aria-label={`${cifra} ${h.titulo}. ${h.detalle} ${accionEnlace(h.enlace)}`}
        className={`${TARJETA_CLS} w-full hover:bg-[var(--kit-hover)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]`}
      >
        {contenido}
      </Link>
    </li>
  );
}

/**
 * «Lo que hay que saber» (Epic #14971): hasta 6 hallazgos en frases, en el orden que manda la API (primero el riesgo, luego
 * el valor). Cada uno abre la bandeja o la pestaña con el mismo número. Sin hallazgos el panel no aparece; si fallan, el
 * aviso se queda en el panel y el resto del Resumen sigue.
 */
export function LoQueHayQueSaber({
  estado,
  hallazgos,
  error,
  onReintentar,
  alcance,
}: {
  estado: EstadoCarga;
  hallazgos: Hallazgo[] | null;
  error: string | null;
  onReintentar: () => void;
  alcance: AlcanceEnlace;
}) {
  if (estado === "ready" && (hallazgos ?? []).length === 0) return null;
  return (
    <PanelInicio
      titulo="Lo que hay que saber"
      subtitulo="Ordenado por lo que más dinero o riesgo representa. Cada hallazgo abre los comparendos que cuenta."
      icono="alerta"
      data-testid="hallazgos"
    >
      {estado === "loading" && (
        // Reserva el alto de dos filas de tarjetas: al llegar no empuja el resto (MAIA/HANNAH).
        <div className="flex min-h-48 items-center justify-center" role="status" aria-label="Cargando los hallazgos">
          <Cargador />
        </div>
      )}
      {estado === "error" && (
        <InlineAlert tone="error" compact>
          No se pudieron cargar los hallazgos. {error}{" "}
          <button type="button" className="font-semibold underline" onClick={onReintentar}>
            Reintentar
          </button>
        </InlineAlert>
      )}
      {estado === "ready" && (
        <ul className="m-0 grid list-none grid-cols-1 gap-3 p-0 sm:grid-cols-2 xl:grid-cols-3">
          {(hallazgos ?? []).slice(0, 6).map((h) => (
            <Tarjeta key={h.tipo} h={h} alcance={alcance} />
          ))}
        </ul>
      )}
    </PanelInicio>
  );
}
