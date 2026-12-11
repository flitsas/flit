"use client";

import { InlineAlert } from "@flit/ui";
import { Cargador } from "@flit/ui/Loader";
import { BarrasSimples } from "@/components/inicio/BarrasSimples";
import { PanelInicio } from "@/components/inicio/PanelInicio";
import { VerComoTabla } from "@/components/reportes/gerente/VerComoTabla";
import { formatoPesos } from "@/lib/format/date";
import type { DpGerente as Datos } from "@/lib/gerente";
import { formatoTasa, pesosCorto } from "@/lib/reportes";
import type { Carga } from "@/lib/useCarga";

const n = (x: number) => x.toLocaleString("es-CO");

/** «11 meses» desde los 60 días; antes, «45 días». Sin dato, «—». */
export function textoEdad(dias: number | null | undefined): string {
  if (dias === null || dias === undefined) return "—";
  if (dias < 60) {
    const d = Math.round(dias);
    return `${d} ${d === 1 ? "día" : "días"}`;
  }
  const m = Math.round(dias / 30.4);
  return `${m} ${m === 1 ? "mes" : "meses"}`;
}

/** «5 de 11» respondidos a tiempo. */
export const enTermino = (aTiempo: number, respondidos: number) => (respondidos === 0 ? "—" : `${n(aTiempo)} de ${n(respondidos)}`);

/**
 * Lo nuevo de Reportes › Derechos de petición (Epic #14971, `GET /reportes/gerente/dp`): las tipologías alegadas y la edad
 * al radicar. Las tipologías no llevan enlace: cuentan los DP radicados en el periodo y la bandeja no filtra por fecha de
 * radicación, así que el número no coincidiría (contrato).
 */
export function DpGerente({ carga }: { carga: Carga<Datos> }) {
  if (carga.estado === "loading")
    return (
      <div className="flex min-h-48 items-center justify-center" role="status" aria-label="Cargando las tipologías y la edad al radicar">
        <Cargador />
      </div>
    );
  if (carga.estado === "error")
    return (
      <InlineAlert tone="error" compact>
        No se pudieron cargar las tipologías, el cumplimiento del término ni la edad al radicar. {carga.error}{" "}
        <button type="button" className="font-semibold underline" onClick={carga.recargar}>
          Reintentar
        </button>
      </InlineAlert>
    );
  const d = carga.datos;
  if (!d) return null;
  return (
    // Forma (Samuel): tipologías y edad en pareja con el mismo alto; «Ver como tabla» ya no las estira (es un modal).
    <div className="grid grid-cols-1 gap-6 xl:grid-cols-2">
      <PanelInicio
        titulo="Tipologías alegadas"
        subtitulo="De los derechos de petición radicados en el periodo: cuántos, por cuánto valor y cuántos salieron favorables."
        icono="documento"
        data-testid="dp-tipologias"
      >
        <BarrasSimples
          color="var(--kit-verde)"
          maximo={1000}
          vacio="Ningún derecho de petición radicado en el periodo."
          filas={d.tipologias.map((t) => ({
            clave: t.codigo,
            etiqueta: (
              <>
                {t.nombre} <span className="text-[color:var(--di-text-tertiary)]">({t.codigo})</span>
              </>
            ),
            // La barra es la tasa de éxito (0–1).
            valor: Math.round((t.tasaExito ?? 0) * 1000),
            cifra: `${n(t.enviados)} · ${pesosCorto(t.valor)} · ${t.tasaExito === null ? "sin respuestas" : formatoTasa(t.tasaExito)}`,
            detalle: `${n(t.favorables)} ${t.favorables === 1 ? "favorable" : "favorables"} · ${n(t.desfavorables)} ${t.desfavorables === 1 ? "desfavorable" : "desfavorables"}`,
          }))}
        />
        <VerComoTabla
          titulo="Tipologías alegadas"
          columnas={[
            { titulo: "Tipología" },
            { titulo: "Enviados", numero: true },
            { titulo: "Valor", numero: true },
            { titulo: "Favorables", numero: true },
            { titulo: "Desfavorables", numero: true },
            { titulo: "Tasa de éxito", numero: true },
          ]}
          filas={d.tipologias.map((t) => ({
            clave: t.codigo,
            celdas: [`${t.nombre} (${t.codigo})`, n(t.enviados), formatoPesos(t.valor), n(t.favorables), n(t.desfavorables), formatoTasa(t.tasaExito)],
          }))}
        />
      </PanelInicio>
      <PanelInicio
        titulo="Edad al radicar"
        subtitulo="Cuánto tiempo pasó entre la infracción y el derecho de petición. Entre más pronto, más opciones."
        icono="reloj"
        data-testid="dp-edad"
      >
        <p className="m-0 text-2xl font-bold tabular-nums text-[color:var(--kit-azul-texto)]">{textoEdad(d.edad.promedioDias)}</p>
        <p className="mb-3 mt-0 text-xs text-[color:var(--di-text-tertiary)]">en promedio desde la infracción</p>
        <BarrasSimples
          color="var(--kit-gris)"
          vacio="Ningún derecho de petición radicado en el periodo."
          filas={d.edad.tramos.map((t) => ({ clave: t.tramo, etiqueta: t.tramo, valor: t.cantidad, cifra: n(t.cantidad) }))}
        />
        <VerComoTabla
          titulo="Edad al radicar por tramo"
          columnas={[{ titulo: "Tramo" }, { titulo: "Derechos de petición", numero: true }]}
          filas={d.edad.tramos.map((t) => ({ clave: t.tramo, celdas: [t.tramo, n(t.cantidad)] }))}
        />
      </PanelInicio>
    </div>
  );
}
