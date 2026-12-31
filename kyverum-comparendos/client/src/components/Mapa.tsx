import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from "react";
import { Link } from "wouter";
import { DEPARTAMENTOS, MAPA, PUNTOS } from "../lib/colombia";
import { formatMoneyShort, formatNumber } from "../lib/trpc";

export type Sede = { clave: string; total: number; exitosos: number; proceso: number; ahorro: number; valor: number };
type Box = [number, number, number, number];

// El nombre de la secretaría llega del backend en formato título y sin tildes (autoridades.nombre), pero PUNTOS tiene
// las claves en mayúsculas y con tildes. Se compara sin tildes y en mayúsculas para que casen igual.
const norm = (name: string) => name.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase().trim();
const PUNTO_POR_NOMBRE = new Map(Object.entries(PUNTOS).map(([clave, xy]) => [norm(clave), xy]));
const puntoDe = (clave: string): [number, number] | undefined => PUNTO_POR_NOMBRE.get(norm(clave));

const around = (names: string[], pad: number): Box => {
  const points = names.map(name => puntoDe(name)).filter((p): p is [number, number] => Boolean(p));
  const xs = points.map(point => point[0]);
  const ys = points.map(point => point[1]);
  const x0 = Math.min(...xs) - pad, x1 = Math.max(...xs) + pad, y0 = Math.min(...ys) - pad, y1 = Math.max(...ys) + pad;
  // Se conserva la proporción del lienzo para que el mapa no se deforme al acercar.
  const ratio = MAPA.ancho / MAPA.alto;
  let w = x1 - x0, h = y1 - y0;
  if (w / h > ratio) h = w / ratio; else w = h * ratio;
  return [(x0 + x1) / 2 - w / 2, (y0 + y1) / 2 - h / 2, w, h];
};

const VISTAS: { clave: string; etiqueta: string; caja: Box }[] = [
  { clave: "pais", etiqueta: "Colombia", caja: [0, 0, MAPA.ancho, MAPA.alto] },
  { clave: "aburra", etiqueta: "Valle de Aburrá", caja: around(["BELLO", "SABANETA", "RIONEGRO", "SANTA FE DE ANTIOQUIA", "LA CEJA"], 10) },
  { clave: "caribe", etiqueta: "Caribe", caja: around(["CARTAGENA", "VALLEDUPAR", "SANTA MARTA", "COROZAL"], 16) },
  { clave: "centro", etiqueta: "Centro", caja: around(["BOGOTÁ D.C.", "MANIZALES", "VILLAVICENCIO", "CALI"], 18) },
];

const percent = (part: number, whole: number) => (whole ? `${Math.round((part / whole) * 100)} %` : "Sin verificar");

/** Azul de claro a oscuro según la proporción de exitosos; gris mientras no haya consultas. */
function color(sede: Sede): string {
  const seen = sede.exitosos + sede.proceso;
  if (!seen) return "var(--dato-neutro)";
  // Mezcla de las series de la paleta: cambia sola con el tema.
  return `color-mix(in srgb, var(--dato-5) ${Math.round((sede.exitosos / seen) * 100)}%, var(--dato-1))`;
}

export function Mapa({ sedes }: { sedes: Sede[] }) {
  const [vista, setVista] = useState("pais");
  const [box, setBox] = useState<Box>(VISTAS[0].caja);
  const [selected, setSelected] = useState<string | null>(null);
  // El paso del ratón sobre el mapa cambia la tarjeta de detalle; sobre la lista solo resalta la fila. Si la lista
  // cambiara la tarjeta, la tarjeta empujaría la lista y el clic caería en otra fila.
  const [hover, setHover] = useState<string | null>(null);
  const [hoverLista, setHoverLista] = useState<string | null>(null);
  const current = useRef<Box>(VISTAS[0].caja);
  const max = Math.max(1, ...sedes.map(sede => sede.total));
  const drawn = useMemo(() => sedes.filter(sede => puntoDe(sede.clave)).slice().sort((a, b) => b.total - a.total), [sedes]);
  const active = sedes.find(sede => sede.clave === (hover ?? selected)) ?? null;

  // Acercamiento animado entre vistas (sin animación si la persona pidió menos movimiento).
  useEffect(() => {
    const target = VISTAS.find(item => item.clave === vista)!.caja;
    const from = current.current;
    if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) { current.current = target; setBox(target); return; }
    const start = performance.now();
    let frame = 0;
    const step = (now: number) => {
      const t = Math.min(1, (now - start) / 420);
      const ease = 1 - Math.pow(1 - t, 3);
      const next = from.map((value, index) => value + (target[index] - value) * ease) as Box;
      current.current = next;
      setBox(next);
      if (t < 1) frame = requestAnimationFrame(step);
    };
    frame = requestAnimationFrame(step);
    return () => cancelAnimationFrame(frame);
  }, [vista]);

  const zoom = box[2] / MAPA.ancho;
  const onKey = (clave: string) => (event: KeyboardEvent) => {
    if (event.key === "Enter" || event.key === " ") { event.preventDefault(); setSelected(selected === clave ? null : clave); }
  };

  return (
    <div className="map">
      <div className="map__canvas">
        <div className="map__views" role="group" aria-label="Acercar el mapa">
          {VISTAS.map(item => (
            <button key={item.clave} type="button" className="filter filter--small" aria-pressed={vista === item.clave} onClick={() => setVista(item.clave)}>
              {item.etiqueta}
            </button>
          ))}
        </div>
        <svg viewBox={box.join(" ")} role="group" aria-label="Mapa de Colombia con los comparendos por secretaría de tránsito" onMouseLeave={() => setHover(null)}>
          <g className="map__land">{DEPARTAMENTOS.map(item => <path key={item.nombre} d={item.d} strokeWidth={0.8 * zoom} />)}</g>
          {drawn.map(sede => {
            const [x, y] = puntoDe(sede.clave)!;
            const r = (7 + 33 * Math.sqrt(sede.total / max)) * zoom;
            const on = sede.clave === (hoverLista ?? hover ?? selected);
            return (
              <g
                key={sede.clave}
                className={`map__dot${on ? " is-on" : ""}`}
                role="button"
                tabIndex={0}
                aria-pressed={selected === sede.clave}
                aria-label={`${sede.clave}: ${formatNumber(sede.total)} comparendos, ${formatNumber(sede.exitosos)} exitosos`}
                onMouseEnter={() => setHover(sede.clave)}
                onFocus={() => setHover(sede.clave)}
                onBlur={() => setHover(null)}
                onClick={() => setSelected(selected === sede.clave ? null : sede.clave)}
                onKeyDown={onKey(sede.clave)}
              >
                {/* Zona de toque más grande que la marca. */}
                <circle cx={x} cy={y} r={Math.max(r, 22 * zoom)} fill="transparent" />
                <circle cx={x} cy={y} r={r} style={{ fill: color(sede) }} stroke="var(--tarjeta)" strokeWidth={(on ? 3 : 1.5) * zoom} />
                {/* Al acercar, cada punto lleva su nombre: sin él la vista cercana queda sin referencia. */}
                {zoom < 0.6 && <text x={x} y={y + r + 13 * zoom} fontSize={11 * zoom} textAnchor="middle" className="map__name-tag">{sede.clave}</text>}
              </g>
            );
          })}
        </svg>
        <p className="map__legend" aria-hidden="true">
          <span><i className="map__size" />Tamaño: comparendos</span>
          <span><i className="map__scale" />Color: proporción de exitosos</span>
        </p>
      </div>

      <aside className="map__side">
        {active ? (
          <div className="map__card" aria-live="polite">
            <p className="eyebrow">Secretaría de tránsito</p>
            <h3>{active.clave}</h3>
            <dl>
              <div><dt>Comparendos</dt><dd>{formatNumber(active.total)}</dd></div>
              <div><dt>Exitosos</dt><dd>{formatNumber(active.exitosos)}<small>{percent(active.exitosos, active.exitosos + active.proceso)}</small></dd></div>
              <div><dt>En proceso</dt><dd>{formatNumber(active.proceso)}</dd></div>
              <div><dt>Ahorro</dt><dd>{formatMoneyShort(active.ahorro)}</dd></div>
            </dl>
            <Link href={`/comparendos?${new URLSearchParams({ secretaria: active.clave })}`} className="button button--primary button--small button--block">Ver sus comparendos</Link>
          </div>
        ) : (
          <p className="map__hint">Toca un punto del mapa o elige una secretaría de la lista para ver su detalle.</p>
        )}
        <ol className="map__list" aria-label="Secretarías por número de comparendos">
          {sedes.map(sede => {
            const seen = sede.exitosos + sede.proceso;
            return (
              <li key={sede.clave}>
                <button
                  type="button"
                  className={`map__row${sede.clave === (hoverLista ?? hover ?? selected) ? " is-on" : ""}`}
                  aria-pressed={selected === sede.clave}
                  onMouseEnter={() => setHoverLista(sede.clave)}
                  onMouseLeave={() => setHoverLista(null)}
                  onClick={() => setSelected(selected === sede.clave ? null : sede.clave)}
                >
                  <span className="map__name">{sede.clave}</span>
                  <span className="map__num">{formatNumber(sede.total)}</span>
                  <span className="map__bar" aria-hidden="true">
                    <i className="is-ok" style={{ width: `${(sede.exitosos / sede.total) * 100}%` }} />
                    <i className="is-run" style={{ width: `${(sede.proceso / sede.total) * 100}%` }} />
                  </span>
                  <span className="map__pct">{seen ? `${Math.round((sede.exitosos / seen) * 100)} % exitosos` : "Sin verificar"}</span>
                </button>
              </li>
            );
          })}
        </ol>
      </aside>
    </div>
  );
}
