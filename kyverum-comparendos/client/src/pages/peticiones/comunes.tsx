import { X } from "lucide-react";
import { ARGUMENTO } from "@shared/argumentos";
import { formatNumber } from "../../lib/trpc";

export const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
export const documentos = (n: number) => `${formatNumber(n)} ${n === 1 ? "documento" : "documentos"}`;
export const comparendos = (n: number) => `${formatNumber(n)} ${n === 1 ? "comparendo" : "comparendos"}`;
const porLetra = (x: string, y: string) => ARGUMENTO[x].letra.localeCompare(ARGUMENTO[y].letra);

/**
 * Argumentos como letras, las mismas del anexo del documento. Si se pasa `onPick`, cada letra filtra por ese
 * argumento; si no, es solo una marca con su nombre al pasar el cursor.
 */
export function Letras({ ids, conteo, activo, onPick }: { ids: string[]; conteo?: Record<string, number>; activo?: string; onPick?: (id: string) => void }) {
  return (
    <span className="letters">
      {[...ids].sort(porLetra).map(id => {
        const label = `${ARGUMENTO[id].titulo}${conteo ? `: ${comparendos(conteo[id])}` : ""}`;
        const body = (
          <>
            <b aria-hidden="true">{ARGUMENTO[id].letra}</b>
            {conteo && <i aria-hidden="true">{formatNumber(conteo[id])}</i>}
            <span className="sr-only">{ARGUMENTO[id].corto}{conteo ? `, ${comparendos(conteo[id])}` : ""}</span>
          </>
        );
        const className = `letters__item${conteo ? " letters__item--count" : ""}${activo === id ? " is-on" : ""}`;
        return onPick
          ? <button key={id} type="button" className={className} title={`${label}. Filtrar por este argumento`} aria-pressed={activo === id} onClick={() => onPick(activo === id ? "" : id)}>{body}</button>
          : <span key={id} className={className} title={label}>{body}</span>;
      })}
    </span>
  );
}

export type Termino = { id: string; total: number };

/**
 * Glosario de argumentos: cada letra es un filtro. Al elegir una se abre su ficha, con lo que se alega, cuándo
 * aplica y la norma que lo sustenta.
 */
export function Glosario({ terminos, unidad, activo, onPick }: { terminos: Termino[]; unidad: (n: number) => string; activo: string; onPick: (id: string) => void }) {
  const visibles = terminos.filter(item => item.total > 0 || item.id === activo).sort((x, y) => porLetra(x.id, y.id));
  if (visibles.length === 0) return null;
  const elegido = activo ? ARGUMENTO[activo] : null;
  const total = terminos.find(item => item.id === activo)?.total ?? 0;
  return (
    <section className="gloss" aria-label="Glosario de argumentos">
      <div className="gloss__head">
        <p className="eyebrow">Glosario</p>
        <p className="gloss__hint">{elegido ? "Filtrando por un argumento." : "Toca una letra para ver qué se alega con ella y filtrar la lista."}</p>
      </div>
      <div className="gloss__chips">
        {visibles.map(item => (
          <button key={item.id} type="button" className="gloss__chip" aria-pressed={activo === item.id} onClick={() => onPick(activo === item.id ? "" : item.id)}>
            <b aria-hidden="true">{ARGUMENTO[item.id].letra}</b>
            <span>{ARGUMENTO[item.id].corto}</span>
            <i>{formatNumber(item.total)}</i>
          </button>
        ))}
      </div>
      {elegido && (
        <div className="gloss__card" role="status">
          <span className="gloss__letter" aria-hidden="true">{elegido.letra}</span>
          <div>
            <strong>{elegido.titulo}</strong>
            <p>{elegido.condicion}.</p>
            <p className="gloss__ask"><b>Se pide:</b> {elegido.peticion}</p>
            <small>{elegido.norma}</small>
          </div>
          <div className="gloss__side">
            <span><strong>{formatNumber(total)}</strong> {unidad(total).replace(/^[\d.]+\s/, "")}</span>
            <button className="link" type="button" onClick={() => onPick("")}><X size={15} aria-hidden="true" /> Quitar filtro</button>
          </div>
        </div>
      )}
    </section>
  );
}
