"use client";

import { useState } from "react";
import { formatearNumero } from "@/lib/formato";

/** Colores de la serie de los gráficos: solo tokens del kit. */
export const COLORES_SERIE = ["var(--kit-azul-relleno)", "var(--kit-verde)", "var(--kit-naranja-boton)", "var(--kit-tinta)", "var(--kit-gris)"];

export interface Porcion {
  key: string;
  label: string;
  valor: number;
  /** Texto del valor en la leyenda (por defecto el número). */
  texto?: string;
}

/**
 * Dona con su leyenda. El texto de la leyenda dice lo mismo que el gráfico (nombre, valor y porcentaje), así que el
 * dibujo es decorativo para el lector de pantalla.
 */
export function Dona({ porciones, total, etiquetaTotal, nombre }: { porciones: Porcion[]; total: string; etiquetaTotal: string; nombre: string }) {
  const suma = porciones.reduce((s, p) => s + p.valor, 0);
  const R = 52;
  const C = 2 * Math.PI * R;
  // Largo de cada arco y dónde empieza (suma de los anteriores).
  const arcos = porciones.map((p) => (suma > 0 ? (p.valor / suma) * C : 0));
  const inicios = arcos.map((_, i) => arcos.slice(0, i).reduce((a, b) => a + b, 0));
  return (
    <div className="flex flex-wrap items-center gap-5">
      <svg viewBox="0 0 140 140" width={150} height={150} aria-hidden="true" focusable="false">
        <circle cx="70" cy="70" r={R} fill="none" stroke="var(--di-surface-sunken)" strokeWidth="22" />
        {porciones.map((p, i) => {
          const largo = arcos[i];
          const desfase = -inicios[i];
          return (
            <circle
              key={p.key}
              cx="70"
              cy="70"
              r={R}
              fill="none"
              stroke={COLORES_SERIE[i % COLORES_SERIE.length]}
              strokeWidth="22"
              strokeDasharray={`${largo} ${C - largo}`}
              strokeDashoffset={desfase}
              transform="rotate(-90 70 70)"
            />
          );
        })}
      </svg>
      <div className="min-w-[180px] flex-1">
        <ul aria-label={nombre} className="m-0 flex list-none flex-col gap-2 p-0">
          {porciones.map((p, i) => (
            <li key={p.key} className="flex items-baseline justify-between gap-3 text-sm">
              <span className="min-w-0 break-words">
                <span
                  aria-hidden="true"
                  className="mr-2 inline-block h-2.5 w-2.5 rounded-full"
                  style={{ background: COLORES_SERIE[i % COLORES_SERIE.length] }}
                />
                {p.label}
              </span>
              <strong className="shrink-0">
                {p.texto ?? formatearNumero(p.valor)}
                {suma > 0 ? ` · ${Math.round((p.valor / suma) * 100)} %` : ""}
              </strong>
            </li>
          ))}
        </ul>
        <p className="mt-3 text-sm text-[color:var(--di-text-secondary)]">
          {etiquetaTotal}: <strong className="text-[color:var(--di-text-primary)]">{total}</strong>
        </p>
      </div>
    </div>
  );
}

export interface PuntoDia {
  dia: string;
  exitosas: number;
  fallidas: number;
}

const diaCorto = (d: string) => `${d.slice(8, 10)}/${d.slice(5, 7)}`;

/** Escala «bonita»: tope redondo y 3 o 4 valores para el eje (0 incluido). */
export function escalaEje(maximo: number): { tope: number; ticks: number[] } {
  const m = Math.max(1, maximo);
  const paso0 = m / 3;
  const pot = Math.pow(10, Math.floor(Math.log10(paso0)));
  const paso = [1, 2, 2.5, 5, 10].map((f) => f * pot).find((p) => p >= paso0) ?? 10 * pot;
  const n = Math.ceil(m / paso);
  return { tope: paso * n, ticks: Array.from({ length: n + 1 }, (_, k) => k * paso) };
}

/**
 * Barras apiladas por día (exitosas y fallidas) con eje, líneas de guía suaves, fechas cada ~7 días y cifra al pasar el
 * mouse o enfocar cada día (con teclado). Lleva una tabla equivalente solo para lector de pantalla.
 */
export function BarrasPorDia({ puntos }: { puntos: PuntoDia[] }) {
  const [activo, setActivo] = useState<number | null>(null);
  const maximo = Math.max(...puntos.map((p) => p.exitosas + p.fallidas), 0);
  const { tope, ticks } = escalaEje(maximo);
  const total = puntos.reduce((s, p) => s + p.exitosas + p.fallidas, 0);
  const etiquetas = new Set(puntos.map((_, i) => i).filter((i) => i % 7 === 0 || i === puntos.length - 1));
  if (puntos.length > 7 && puntos.length - 1 - Math.floor((puntos.length - 1) / 7) * 7 < 3) etiquetas.delete(Math.floor((puntos.length - 1) / 7) * 7);
  const texto = (p: PuntoDia) =>
    `${diaCorto(p.dia)}: ${formatearNumero(p.exitosas)} ${p.exitosas === 1 ? "exitosa" : "exitosas"}, ${formatearNumero(p.fallidas)} ${p.fallidas === 1 ? "fallida" : "fallidas"}`;
  return (
    <div>
      <div
        className="flex gap-2 pt-3"
        role="group"
        aria-label={`Consultas por día, de ${diaCorto(puntos[0].dia)} a ${diaCorto(puntos[puntos.length - 1].dia)}: ${formatearNumero(total)} en total`}
      >
        <div className="relative h-40 w-9 shrink-0 text-xs text-[color:var(--di-text-secondary)]" aria-hidden="true">
          {ticks.map((t) => (
            <span key={t} className="absolute right-0 -translate-y-1/2 tabular-nums" style={{ bottom: `${(t / tope) * 100}%` }}>
              {formatearNumero(t)}
            </span>
          ))}
        </div>
        <div className="relative h-40 min-w-0 flex-1">
          {ticks.map((t) => (
            <div
              key={t}
              aria-hidden="true"
              className="absolute inset-x-0 border-t border-[color:var(--di-border)] opacity-60"
              style={{ bottom: `${(t / tope) * 100}%` }}
            />
          ))}
          <div className="absolute inset-0 flex items-end gap-px">
            {puntos.map((p, i) => (
              <div
                key={p.dia}
                tabIndex={0}
                aria-label={texto(p)}
                onMouseEnter={() => setActivo(i)}
                onMouseLeave={() => setActivo((a) => (a === i ? null : a))}
                onFocus={() => setActivo(i)}
                onBlur={() => setActivo((a) => (a === i ? null : a))}
                className="group relative flex h-full min-w-0 flex-1 flex-col justify-end rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-[var(--kit-azul-relleno)]"
              >
                <div
                  style={{
                    height: `${(p.fallidas / tope) * 100}%`,
                    background: "var(--kit-naranja-boton)",
                  }}
                />
                <div
                  style={{
                    height: `${(p.exitosas / tope) * 100}%`,
                    background: "var(--kit-azul-relleno)",
                  }}
                />
                {activo === i ? (
                  <span
                    role="tooltip"
                    className="pointer-events-none absolute bottom-full z-10 mb-1 whitespace-nowrap rounded-md bg-[color:var(--kit-tinta)] px-2 py-1 text-xs text-white"
                    style={{
                      left: i > puntos.length / 2 ? "auto" : "50%",
                      right: i > puntos.length / 2 ? "0" : "auto",
                      transform: i > puntos.length / 2 ? undefined : "translateX(-50%)",
                    }}
                  >
                    {texto(p)}
                  </span>
                ) : null}
              </div>
            ))}
          </div>
        </div>
      </div>
      <div className="ml-11 mt-1 flex" aria-hidden="true">
        {puntos.map((p, i) => (
          <span key={p.dia} className="min-w-0 flex-1 overflow-visible whitespace-nowrap text-xs text-[color:var(--di-text-secondary)]">
            {etiquetas.has(i) ? diaCorto(p.dia) : ""}
          </span>
        ))}
      </div>
      <ul className="m-0 mt-2 flex list-none flex-wrap gap-4 p-0 text-sm">
        <li>
          <span aria-hidden="true" className="mr-2 inline-block h-2.5 w-2.5 rounded-sm bg-[color:var(--kit-azul-relleno)]" />
          Exitosas
        </li>
        <li>
          <span aria-hidden="true" className="mr-2 inline-block h-2.5 w-2.5 rounded-sm bg-[color:var(--kit-naranja-boton)]" />
          Fallidas
        </li>
      </ul>
      <table className="sr-only">
        <caption>Consultas por día</caption>
        <thead>
          <tr>
            <th scope="col">Día</th>
            <th scope="col">Exitosas</th>
            <th scope="col">Fallidas</th>
          </tr>
        </thead>
        <tbody>
          {puntos.map((p) => (
            <tr key={p.dia}>
              <th scope="row">{diaCorto(p.dia)}</th>
              <td>{p.exitosas}</td>
              <td>{p.fallidas}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export interface PuntoSemana {
  semana: string;
  ingreso: number;
  costo: number;
}

/** Pesos abreviados para el eje: «$ 50 mil», «$ 1,5 M», «$ 2 mil M». */
export function pesosAbreviados(v: number): string {
  const n = (x: number) => new Intl.NumberFormat("es-CO", { maximumFractionDigits: 1 }).format(x);
  const a = Math.abs(v);
  if (a === 0) return "$ 0";
  if (a < 1_000_000) return `$ ${n(v / 1000)} mil`;
  if (a < 1_000_000_000) return `$ ${n(v / 1_000_000)} M`;
  return `$ ${n(v / 1_000_000_000)} mil M`;
}

function ddmm(dia: string): string {
  return `${dia.slice(8, 10)}/${dia.slice(5, 7)}`;
}
function sumarDias(dia: string, n: number): string {
  const d = new Date(`${dia}T12:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}

/**
 * Ingreso (línea continua) y costo (punteada) por semana, con eje Y en pesos abreviados, fechas «dd/mm» cada 2-3 semanas,
 * margen derecho y cifras al pasar el mouse o enfocar cada semana. La última semana, si no ha terminado, lleva punto hueco.
 * La leyenda lo dice en frase y hay una tabla equivalente para lector de pantalla.
 */
export function LineaIngresoCosto({ puntos, formato, hoy }: { puntos: PuntoSemana[]; formato: (v: number) => string; hoy?: string }) {
  const [activo, setActivo] = useState<number | null>(null);
  const w = 600;
  const h = 150;
  const { tope, ticks } = escalaEje(Math.max(...puntos.flatMap((p) => [p.ingreso, p.costo]), 0));
  const n = puntos.length;
  const x = (i: number) => (n === 1 ? w / 2 : (i / (n - 1)) * w);
  const y = (v: number) => h - (v / tope) * (h - 6) - 3;
  const xPct = (i: number) => (n === 1 ? 50 : (i / (n - 1)) * 100);
  const yPct = (v: number) => (y(v) / h) * 100;
  const linea = (f: (p: PuntoSemana) => number) => puntos.map((p, i) => `${i === 0 ? "M" : "L"}${x(i).toFixed(1)} ${y(f(p)).toFixed(1)}`).join(" ");
  const area = `${linea((p) => p.ingreso)} ${[...puntos]
    .reverse()
    .map((p, k) => `L${x(n - 1 - k).toFixed(1)} ${y(p.costo).toFixed(1)}`)
    .join(" ")} Z`;
  const parcial = n > 0 && (!hoy || sumarDias(puntos[n - 1].semana, 6) >= hoy);
  const paso = n > 8 ? 3 : 2;
  const conEtiqueta = new Set(puntos.map((_, i) => i).filter((i) => (n - 1 - i) % paso === 0));
  const texto = (p: PuntoSemana, i: number) =>
    `Semana del ${ddmm(p.semana)}${parcial && i === n - 1 ? " (en curso)" : ""}: ingreso ${formato(p.ingreso)}, costo ${formato(p.costo)}, margen ${formato(p.ingreso - p.costo)}`;
  return (
    <div>
      <div className="flex gap-2 pt-3" role="group" aria-label="Ingreso y costo por semana">
        <div className="relative h-40 w-16 shrink-0 text-xs text-[color:var(--di-text-secondary)]" aria-hidden="true">
          {ticks.map((t) => (
            <span key={t} className="absolute right-0 -translate-y-1/2 whitespace-nowrap tabular-nums" style={{ top: `${yPct(t)}%` }}>
              {pesosAbreviados(t)}
            </span>
          ))}
        </div>
        <div className="relative h-40 min-w-0 flex-1 pr-5">
          <div className="relative h-full w-full">
            <svg
              viewBox={`0 0 ${w} ${h}`}
              preserveAspectRatio="none"
              aria-hidden="true"
              focusable="false"
              className="absolute inset-0 h-full w-full overflow-visible"
            >
              {ticks.map((t) => (
                <line key={t} x1="0" x2={w} y1={y(t)} y2={y(t)} stroke="var(--di-border)" opacity="0.6" vectorEffect="non-scaling-stroke" />
              ))}
              <path d={area} fill="var(--kit-azul-relleno)" opacity="0.12" />
              <path d={linea((p) => p.ingreso)} fill="none" stroke="var(--kit-azul-relleno)" strokeWidth="2.5" vectorEffect="non-scaling-stroke" />
              <path
                d={linea((p) => p.costo)}
                fill="none"
                stroke="var(--kit-naranja-boton)"
                strokeWidth="2.5"
                strokeDasharray="6 4"
                vectorEffect="non-scaling-stroke"
              />
            </svg>
            {puntos.map((p, i) => {
              const hueco = parcial && i === n - 1;
              return (
                <div key={p.semana}>
                  {[
                    { v: p.ingreso, c: "var(--kit-azul-relleno)" },
                    { v: p.costo, c: "var(--kit-naranja-boton)" },
                  ].map((d) => (
                    <span
                      key={d.c}
                      aria-hidden="true"
                      className="pointer-events-none absolute h-2.5 w-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2"
                      style={{
                        left: `${xPct(i)}%`,
                        top: `${yPct(d.v)}%`,
                        borderColor: d.c,
                        background: hueco ? "white" : d.c,
                      }}
                    />
                  ))}
                  <div
                    tabIndex={0}
                    aria-label={texto(p, i)}
                    onMouseEnter={() => setActivo(i)}
                    onMouseLeave={() => setActivo((a) => (a === i ? null : a))}
                    onFocus={() => setActivo(i)}
                    onBlur={() => setActivo((a) => (a === i ? null : a))}
                    className="absolute top-0 h-full -translate-x-1/2 rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-[var(--kit-azul-relleno)]"
                    style={{ left: `${xPct(i)}%`, width: `${Math.max(100 / n, 4)}%` }}
                  >
                    {activo === i ? (
                      <span
                        role="tooltip"
                        className="pointer-events-none absolute bottom-full z-10 mb-1 whitespace-nowrap rounded-md bg-[color:var(--kit-tinta)] px-2 py-1 text-xs text-white"
                        style={{
                          left: i > n / 2 ? "auto" : "50%",
                          right: i > n / 2 ? "0" : "auto",
                          transform: i > n / 2 ? undefined : "translateX(-50%)",
                        }}
                      >
                        {texto(p, i)}
                      </span>
                    ) : null}
                  </div>
                </div>
              );
            })}
          </div>
        </div>
      </div>
      <div className="ml-[4.5rem] mt-1 pr-5" aria-hidden="true">
        <div className="relative h-4 text-xs text-[color:var(--di-text-secondary)]">
          {puntos.map((p, i) =>
            conEtiqueta.has(i) ? (
              <span key={p.semana} className="absolute -translate-x-1/2 whitespace-nowrap" style={{ left: `${xPct(i)}%` }}>
                {ddmm(p.semana)}
              </span>
            ) : null,
          )}
        </div>
      </div>
      <p className="mt-2 text-sm text-[color:var(--di-text-secondary)]">
        La línea azul continua es lo que pagan las compañías; la naranja punteada, lo que cuesta. La distancia entre las dos es el margen. Las fechas son el
        primer día de cada semana.
        {parcial ? " El punto hueco es la semana en curso, todavía incompleta." : ""}
      </p>
      <table className="sr-only">
        <caption>Ingreso y costo por semana</caption>
        <thead>
          <tr>
            <th scope="col">Semana</th>
            <th scope="col">Ingreso</th>
            <th scope="col">Costo</th>
            <th scope="col">Margen</th>
          </tr>
        </thead>
        <tbody>
          {puntos.map((p) => (
            <tr key={p.semana}>
              <th scope="row">{p.semana}</th>
              <td>{formato(p.ingreso)}</td>
              <td>{formato(p.costo)}</td>
              <td>{formato(p.ingreso - p.costo)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
