"use client";

import Link from "next/link";
import { TarjetaMetrica } from "@flit/ui/TarjetaMetrica";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { cartasDp } from "@/lib/cartasDp";
import { cuentaDeTarjeta, hrefCartas, pieDeVencidas, TARJETAS_CARTAS, type TarjetaCartas } from "@/lib/cartasVista";
import { useCarga } from "@/lib/useCarga";

/** Qué se hace en cada una. «En curso» no va: sale sola y no pide nada. */
const QUE_HACER: Partial<Record<TarjetaCartas, string>> = {
  porRadicar: "Radicar y registrar el radicado",
  envioFallido: "Reintentar o descartar",
  porConfirmar: "Leer y registrar lo que respondió",
  vencidas: "Sin respuesta en el plazo",
};
const AVISOS = TARJETAS_CARTAS.filter((t) => QUE_HACER[t.id]);
const EN_RIESGO: readonly TarjetaCartas[] = ["envioFallido", "vencidas"];

const ENLACE_CLS =
  "inline-flex min-h-11 max-sm:-my-2 cursor-pointer items-center text-sm font-semibold text-[color:var(--kit-azul-texto)] underline-offset-2 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)] sm:min-h-0";

const cartas = (n: number) => `${n.toLocaleString("es-CO")} ${n === 1 ? "carta" : "cartas"}`;

/** Las cartas a organismos que piden algo hoy (DP 2.0, S4.4). Cada tarjeta abre la lista con su mismo filtro. */
export function CartasInicio({ empresa }: { empresa: string | null }) {
  const resumen = useCarga(`inicio-cartas:${empresa ?? ""}`, (signal) => cartasDp.resumen(empresa ?? undefined, signal));
  // Solo lo de esta empresa: useCarga conserva lo de la anterior mientras carga.
  const datos = resumen.estado === "ready" ? resumen.datos : null;
  const conCifra = AVISOS.filter((t) => (cuentaDeTarjeta(datos, t.id) ?? 0) > 0).length;
  const subtitulo = resumen.error
    ? "No se pudieron contar las cartas."
    : !datos
      ? "Contando las cartas que piden algo…"
      : conCifra === 0
        ? "Ninguna carta pide algo hoy."
        : "Lo que piden hoy. Cada tarjeta abre las cartas con ese filtro.";
  return (
    <PanelInicio
      titulo="Cartas a organismos"
      subtitulo={subtitulo}
      icono="documento"
      accion={
        <>
          {resumen.error && (
            <button type="button" className={ENLACE_CLS} onClick={resumen.recargar}>
              Reintentar
            </button>
          )}
          <Link href={hrefCartas(empresa)} className={ENLACE_CLS}>
            Ver todas
          </Link>
        </>
      }
      data-testid="cartas-inicio"
    >
      <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
        {AVISOS.map((t) => {
          const n = cuentaDeTarjeta(datos, t.id);
          const enlaza = n !== null && n > 0;
          const pie = t.id === "vencidas" ? pieDeVencidas(datos) : QUE_HACER[t.id];
          return (
            <TarjetaMetrica
              key={t.id}
              data-testid={`cartas-${t.id}`}
              etiqueta={t.texto}
              cifra={n === null ? "—" : n.toLocaleString("es-CO")}
              colorCifra={n === 0 ? "var(--di-text-tertiary)" : enlaza && EN_RIESGO.includes(t.id) ? "var(--badge-warning-fg)" : undefined}
              pie={pie}
              href={enlaza ? hrefCartas(empresa, t.id) : undefined}
              enlace={Link}
              aria-label={enlaza ? `${t.texto}: ${cartas(n)}. ${pie}` : undefined}
            />
          );
        })}
      </div>
    </PanelInicio>
  );
}
