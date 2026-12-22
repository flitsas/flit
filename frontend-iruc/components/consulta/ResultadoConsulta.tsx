"use client";

import { useId, useState } from "react";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Button } from "@flit/ui/Button";
import { Icono } from "@flit/ui/Icono";
import { VehicleLoader } from "@flit/ui/Loader";

/** Una fila del resumen. Las filas con `valor` son datos; sin `valor`, son encabezados de un grupo anidado. */
export interface FilaResumen {
  nivel: number;
  etiqueta: string;
  valor?: string;
}

export type Interpretacion =
  | { tipo: "campos"; filas: FilaResumen[]; json: string }
  | { tipo: "texto"; texto: string }
  | { tipo: "vacio" };

/** Convierte una clave técnica (`estado_licencia`, `fechaVencimiento`) en un rótulo en español normal. */
export function etiquetaDeClave(clave: string): string {
  const separada = clave
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/[_-]+/g, " ")
    .trim()
    .toLowerCase();
  return separada ? separada.charAt(0).toUpperCase() + separada.slice(1) : clave;
}

function valorPrimitivo(v: unknown): string {
  if (v === null || v === undefined || v === "") return "Sin dato";
  if (typeof v === "boolean") return v ? "Sí" : "No";
  if (typeof v === "number") return v.toLocaleString("es-CO");
  return String(v);
}

/** Aplana un valor en filas: los objetos y listas anidados se vuelven grupos con sangría, nunca JSON crudo. */
function aplanar(valor: unknown, etiqueta: string, nivel: number, filas: FilaResumen[]): void {
  if (valor === null || valor === undefined || typeof valor !== "object") {
    filas.push({ nivel, etiqueta, valor: valorPrimitivo(valor) });
    return;
  }
  if (Array.isArray(valor)) {
    if (valor.length === 0) {
      filas.push({ nivel, etiqueta, valor: "Ninguno" });
      return;
    }
    if (valor.every((x) => x === null || typeof x !== "object")) {
      filas.push({ nivel, etiqueta, valor: valor.map(valorPrimitivo).join(", ") });
      return;
    }
    filas.push({ nivel, etiqueta });
    valor.forEach((item, i) => aplanar(item, `${etiqueta} ${i + 1}`, nivel + 1, filas));
    return;
  }
  const entradas = Object.entries(valor as Record<string, unknown>);
  if (entradas.length === 0) {
    filas.push({ nivel, etiqueta, valor: "Ninguno" });
    return;
  }
  filas.push({ nivel, etiqueta });
  entradas.forEach(([k, v]) => aplanar(v, etiquetaDeClave(k), nivel + 1, filas));
}

/** Lee el dato que devuelve el proveedor: un objeto JSON se vuelve filas legibles; cualquier otro texto se muestra tal cual. */
export function interpretarDatos(datos: string | null | undefined): Interpretacion {
  if (datos === null || datos === undefined || datos.trim() === "") return { tipo: "vacio" };
  try {
    const parseado: unknown = JSON.parse(datos);
    if (parseado !== null && typeof parseado === "object") {
      const filas: FilaResumen[] = [];
      if (Array.isArray(parseado)) {
        parseado.forEach((item, i) => aplanar(item, `Resultado ${i + 1}`, 0, filas));
      } else {
        Object.entries(parseado as Record<string, unknown>).forEach(([k, v]) => aplanar(v, etiquetaDeClave(k), 0, filas));
      }
      return { tipo: "campos", filas, json: JSON.stringify(parseado, null, 2) };
    }
    return { tipo: "texto", texto: JSON.stringify(parseado, null, 2) };
  } catch {
    return { tipo: "texto", texto: datos };
  }
}

/**
 * Filas del PDF del resumen: las mismas que se ven en pantalla (etiqueta/valor). Un texto suelto va en una sola fila.
 * Sin resumen (el proveedor no devolvió datos) la lista queda vacía.
 */
export function filasParaPdf(datos: string | null | undefined): { etiqueta: string; valor: string }[] {
  const i = interpretarDatos(datos);
  if (i.tipo === "campos") return i.filas.map((f) => ({ etiqueta: f.etiqueta, valor: f.valor ?? "" }));
  if (i.tipo === "texto") return [{ etiqueta: "Resultado", valor: i.texto }];
  return [];
}

/** Da formato legible a una respuesta JSON; si no es JSON válido, la muestra tal cual. */
function formatearJson(texto: string): string {
  try {
    return JSON.stringify(JSON.parse(texto), null, 2);
  } catch {
    return texto;
  }
}

type Pestana = "resumen" | "json";

/** Resultado de una consulta: vista «Resumen» en lenguaje normal y vista «JSON» formateada, con botón de copiar. */
export function ResultadoConsulta({
  mensaje,
  datos,
  jsonCompleto,
  onDescargarPdf,
  descargandoPdf = false,
}: {
  mensaje?: string;
  datos: string | null;
  jsonCompleto?: string | null;
  /** Si se pasa, el encabezado muestra «Descargar PDF». Solo la consulta rápida lo pasa; el historial no. */
  onDescargarPdf?: () => void;
  /** Se está generando el PDF: el resultado se reemplaza por el cargador y el botón queda en espera. */
  descargandoPdf?: boolean;
}) {
  const id = useId();
  const [pestana, setPestana] = useState<Pestana>("resumen");
  const [copiado, setCopiado] = useState(false);
  const interpretado = interpretarDatos(datos);
  const sinResumen = filasParaPdf(datos).length === 0;
  const jsonTexto = jsonCompleto ? formatearJson(jsonCompleto) : interpretado.tipo === "campos" ? interpretado.json : interpretado.tipo === "texto" ? interpretado.texto : "";

  const copiar = async () => {
    try {
      await navigator.clipboard.writeText(jsonTexto);
      setCopiado(true);
      setTimeout(() => setCopiado(false), 2000);
    } catch {
      setCopiado(false);
    }
  };

  const boton = (valor: Pestana, texto: string) => (
    <button
      type="button"
      aria-pressed={pestana === valor}
      onClick={() => setPestana(valor)}
      className={`rounded-full px-4 py-1.5 text-sm font-semibold transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 ${
        pestana === valor
          ? "bg-[color:var(--di-action)] text-[color:var(--di-on-action)] shadow-sm"
          : "text-[color:var(--di-text-secondary)] hover:text-[color:var(--di-text-primary)]"
      }`}
    >
      {texto}
    </button>
  );

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex min-w-0 w-full flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-white p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={`${id}-titulo`} className="text-base font-bold text-[color:var(--di-text-primary)]">
          Resultado de la consulta
        </h2>
        <div className="flex flex-wrap items-center gap-3">
          {mensaje ? <InlineAlert tone="success">{mensaje}</InlineAlert> : null}
          {onDescargarPdf ? (
            <Button
              variant="secondary"
              size="sm"
              cargando={descargandoPdf}
              aria-disabled={sinResumen ? true : undefined}
              className={sinResumen ? "opacity-60" : undefined}
              onClick={onDescargarPdf}
            >
              {descargandoPdf ? null : <Icono nombre="nube-bajar" className="h-4 w-4" />}
              Descargar PDF
            </Button>
          ) : null}
        </div>
      </div>

      {descargandoPdf ? (
        <VehicleLoader label="Generando el PDF…" />
      ) : interpretado.tipo === "vacio" && !jsonCompleto ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">El proveedor respondió sin datos para mostrar.</p>
      ) : (
        <>
          <div
            role="group"
            aria-label="Forma de ver el resultado"
            className="inline-flex w-fit items-center gap-1 rounded-[9px] border border-[color:var(--di-border)] bg-[color:var(--di-surface-sunken)] p-1"
          >
            {boton("resumen", "Resumen")}
            {boton("json", "JSON")}
          </div>

          <div id={`${id}-panel`} className="min-w-0">
            {pestana === "resumen" ? (
              interpretado.tipo === "campos" ? (
                <dl className="flex min-w-0 flex-col gap-2">
                  {interpretado.filas.map((f, i) =>
                    f.valor === undefined ? (
                      <dt
                        key={i}
                        style={{ paddingLeft: `${f.nivel * 14}px` }}
                        className={`mt-2 break-words text-xs font-bold uppercase tracking-wide text-[color:var(--di-text-secondary)] ${f.nivel === 0 ? "border-t border-[color:var(--di-border)] pt-2" : ""}`}
                      >
                        {f.etiqueta}
                      </dt>
                    ) : (
                      <div
                        key={i}
                        style={{ paddingLeft: `${f.nivel * 14}px` }}
                        className="grid min-w-0 grid-cols-1 gap-x-4 sm:grid-cols-[minmax(10rem,14rem)_1fr]"
                      >
                        <dt className="break-words text-sm text-[color:var(--di-text-tertiary)]">{f.etiqueta}</dt>
                        <dd className="break-words text-sm font-medium text-[color:var(--di-text-primary)]">{f.valor}</dd>
                      </div>
                    ),
                  )}
                </dl>
              ) : (
                <p className="whitespace-pre-wrap break-words text-sm text-[color:var(--di-text-primary)]">{interpretado.tipo === "texto" ? interpretado.texto : "El proveedor no devolvió datos para mostrar en resumen."}</p>
              )
            ) : (
              <div className="min-w-0 overflow-hidden rounded-[9px] border border-[#1e293b] bg-[#0f172a] shadow-sm">
                <div className="flex items-center justify-between gap-3 border-b border-white/10 px-4 py-2">
                  <span className="font-mono text-xs text-[#94a3b8]">respuesta.json</span>
                  <button
                    type="button"
                    onClick={copiar}
                    aria-live="polite"
                    className={`rounded-full border px-3 py-1 text-xs font-semibold transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 ${
                      copiado ? "border-[#22c55e] text-[#4ade80]" : "border-white/20 text-[#e2e8f0] hover:bg-white/10"
                    }`}
                  >
                    {copiado ? "✓ Copiado" : "Copiar"}
                  </button>
                </div>
                <pre
                  tabIndex={0}
                  aria-label="Respuesta en formato JSON"
                  className="min-w-0 whitespace-pre-wrap break-words p-4 font-mono text-[13px] leading-6 text-[#e2e8f0]"
                >
                  {jsonTexto}
                </pre>
              </div>
            )}
          </div>
        </>
      )}
    </section>
  );
}
