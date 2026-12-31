import { useState, type ReactNode } from "react";
import { Link } from "wouter";
import { formatNumber } from "../lib/trpc";

export type Barra = { clave: string; etiqueta: string; nota?: string | null; valor: number; texto: string; sub?: string; href?: string; parte?: number };

/** Barras horizontales: la etiqueta y la cifra van en texto; la barra muestra la magnitud. Cada fila lleva a su listado. */
export function Barras({ items }: { items: Barra[] }) {
  const max = Math.max(1, ...items.map(item => item.valor));
  return (
    <ul className="bars">
      {items.map(item => {
        const row = (
          <>
            <span className="bars__label">{item.etiqueta}{item.nota && <small>{item.nota}</small>}</span>
            <span className="bars__track" aria-hidden="true">
              <span className="bars__fill" style={{ width: `${Math.max(0.8, (item.valor / max) * 100)}%` }}>
                {item.parte ? <i style={{ width: `${Math.min(100, (item.parte / Math.max(1, item.valor)) * 100)}%` }} /> : null}
              </span>
            </span>
            <span className="bars__value">{item.texto}{item.sub && <small>{item.sub}</small>}</span>
          </>
        );
        const title = `${item.etiqueta}: ${item.texto}${item.sub ? `, ${item.sub}` : ""}`;
        return <li key={item.clave}>{item.href ? <Link href={item.href} className="bars__row bars__row--link" title={`${title}. Ver el listado`}>{row}</Link> : <div className="bars__row" title={title}>{row}</div>}</li>;
      })}
    </ul>
  );
}

export type Columna = { clave: string; etiqueta: string; largo: string; total: number; parte?: number; lectura: ReactNode; href?: string };

/** Columnas por periodo. La lectura de arriba dice en texto lo que muestra la columna activa. */
export function Columnas({ items, leyenda }: { items: Columna[]; leyenda?: { todo: string; parte: string } }) {
  const [active, setActive] = useState<number | null>(null);
  if (items.length === 0) return null;
  const max = Math.max(1, ...items.map(item => item.total));
  const step = Math.pow(10, Math.floor(Math.log10(max)));
  const top = Math.ceil(max / step) * step;
  const peak = items.reduce((best, item, index) => (item.total > items[best].total ? index : best), 0);
  const shown = active ?? peak;
  return (
    <figure className="months">
      <p className="months__readout" aria-live="polite">{items[shown].lectura}</p>
      {leyenda && <p className="legend" aria-hidden="true"><span><i className="legend__all" />{leyenda.todo}</span><span><i className="legend__ok" />{leyenda.parte}</span></p>}
      <div className="months__plot">
        <div className="months__axis" aria-hidden="true"><span>{formatNumber(top)}</span><span>{formatNumber(top / 2)}</span><span>0</span></div>
        <ol className="months__cols months__cols--all" onMouseLeave={() => setActive(null)}>
          {items.map((item, index) => {
            const bar = (
              <span className="months__bar" style={{ height: `${Math.max(1, (item.total / top) * 100)}%` }}>
                {item.parte ? <i style={{ height: `${(item.parte / Math.max(1, item.total)) * 100}%` }} /> : null}
              </span>
            );
            const props = { className: `months__col${index === shown ? " is-active" : ""}`, "aria-label": item.largo, onMouseEnter: () => setActive(index), onFocus: () => setActive(index), onBlur: () => setActive(null) };
            return (
              <li key={item.clave}>
                {item.href ? <Link href={item.href} {...props}>{bar}</Link> : <button type="button" {...props}>{bar}</button>}
                <span className="months__label" aria-hidden="true">{item.etiqueta}</span>
              </li>
            );
          })}
        </ol>
      </div>
    </figure>
  );
}

/** Anillo de proporción: una parte sobre un total, con la cifra en el centro. */
export function Dona({ parte, total, etiqueta, nota, href }: { parte: number; total: number; etiqueta: string; nota: string; href?: string }) {
  const ratio = total ? Math.min(1, parte / total) : 0;
  const length = 2 * Math.PI * 42;
  const texto = `${(ratio * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %`;
  const body = (
    <>
      <span className="dona__ring">
        <svg viewBox="0 0 100 100" aria-hidden="true">
          <circle cx="50" cy="50" r="42" className="dona__track" />
          <circle cx="50" cy="50" r="42" className="dona__value" strokeDasharray={`${length * ratio} ${length}`} transform="rotate(-90 50 50)" />
        </svg>
        <strong>{texto}</strong>
      </span>
      <span className="dona__text"><b>{etiqueta}</b><small>{nota}</small></span>
    </>
  );
  return href ? <Link href={href} className="dona dona--link" title={`${etiqueta}: ${texto}. ${nota}`}>{body}</Link> : <div className="dona" title={`${etiqueta}: ${texto}. ${nota}`}>{body}</div>;
}

export type Segmento = { clave: string; etiqueta: string; valor: number; texto: string; sub: string };

/** Una sola barra repartida en tramos, de claro a oscuro, con su leyenda en texto. Al pasar por un tramo se resalta su fila. */
export function Segmentos({ items }: { items: Segmento[] }) {
  const [active, setActive] = useState<string | null>(null);
  const total = Math.max(1, items.reduce((sum, item) => sum + item.valor, 0));
  return (
    <div className="segs" onMouseLeave={() => setActive(null)}>
      <div className="segs__bar" aria-hidden="true">
        {items.map((item, index) => (
          <span key={item.clave} className={`segs__part segs__part--${Math.min(index, 5)}${active === item.clave ? " is-active" : ""}`} style={{ flexGrow: Math.max(item.valor, total * 0.012) }} onMouseEnter={() => setActive(item.clave)} />
        ))}
      </div>
      <ul className="segs__legend">
        {items.map((item, index) => (
          <li key={item.clave} className={active === item.clave ? "is-active" : undefined} onMouseEnter={() => setActive(item.clave)}>
            <i className={`segs__part--${Math.min(index, 5)}`} aria-hidden="true" />
            <span>{item.etiqueta}</span>
            <strong>{item.texto}</strong>
            <small>{item.sub} · {((item.valor / total) * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %</small>
          </li>
        ))}
      </ul>
    </div>
  );
}

export type Etapa = { clave: string; etiqueta: string; nota: string; valor: number; href: string };

/** Etapas de un proceso, cada una con su ancho proporcional y su enlace. */
export function Embudo({ items }: { items: Etapa[] }) {
  const max = Math.max(1, ...items.map(item => item.valor));
  return (
    <ol className="funnel">
      {items.map((item, index) => (
        <li key={item.clave}>
          <Link href={item.href} className="funnel__row" title={`${item.etiqueta}: ${formatNumber(item.valor)}. Ver el listado`}>
            <span className="funnel__step" aria-hidden="true">{index + 1}</span>
            <span className="funnel__text"><b>{item.etiqueta}</b><small>{item.nota}</small></span>
            <strong>{formatNumber(item.valor)}</strong>
            <span className="funnel__bar" aria-hidden="true"><i style={{ width: `${Math.max(1.5, (item.valor / max) * 100)}%` }} /></span>
          </Link>
        </li>
      ))}
    </ol>
  );
}
