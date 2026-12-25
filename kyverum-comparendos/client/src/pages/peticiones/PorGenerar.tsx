import { Link } from "wouter";
import { formatMoney, formatNumber } from "../../lib/trpc";
import { Glosario, Letras, comparendos, documentos } from "./comunes";

type Autoridad = { secretaria: string; comparendos: number; valor: number; sinArgumento: number; argumentos: Record<string, number> };
type Props = {
  autoridades: Autoridad[];
  argumentos: { id: string; total: number }[];
  sinArgumento: number;
  maximo: number;
  puede: boolean;
  arg: string;
  pagina: number;
  go: (changes: Record<string, string>) => void;
  page: (to: number) => void;
  onGenerar: (pedido: { secretaria?: string; comparendos: number; documentos: number }) => void;
};

/** Comparendos que esperan su derecho de petición, por autoridad; el glosario filtra por argumento. */
export function PorGenerar({ autoridades, argumentos, sinArgumento, maximo, puede, arg, pagina, go, page, onGenerar }: Props) {
  const filtradas = arg ? autoridades.filter(row => row.argumentos[arg]) : autoridades;
  const pages = Math.max(1, Math.ceil(filtradas.length / 10));
  const actual = Math.min(pagina, pages);
  const filas = filtradas.slice((actual - 1) * 10, actual * 10);
  const docsDe = (n: number) => Math.ceil(n / maximo);
  const mayor = Math.max(1, ...autoridades.map(row => row.comparendos));

  if (autoridades.length === 0) {
    return <p className="panel">Todos los comparendos pendientes ya tienen su derecho de petición. Los nuevos que aparezcan en la próxima verificación llegan aquí solos.</p>;
  }
  return (
    <>
      <Glosario terminos={argumentos} unidad={comparendos} activo={arg} onPick={id => go({ arg: id })} />
      {sinArgumento > 0 && <p className="admin__count">{comparendos(sinArgumento)} {sinArgumento === 1 ? "no tiene" : "no tienen"} todavía un argumento aplicable y no se {sinArgumento === 1 ? "incluye" : "incluyen"}.</p>}

      <ul className="docs">
        {filas.map(row => (
          <li key={row.secretaria} className="doc">
            <div className="doc__row doc__row--plain">
              <Link href={`/flota?${new URLSearchParams({ ver: "sin_derecho", secretaria: row.secretaria })}`} className="doc__main" title="Ver estos comparendos en la flota">
                <strong>{row.secretaria}</strong>
                <span>{documentos(docsDe(row.comparendos))} por generar</span>
              </Link>
              <p className="doc__figure">
                <strong>{formatNumber(row.comparendos)}</strong><span>{row.comparendos === 1 ? "comparendo" : "comparendos"}</span>
                <span className="doc__meter" aria-hidden="true"><i style={{ width: `${Math.max(3, (row.comparendos / mayor) * 100)}%` }} /></span>
              </p>
              <p className="doc__figure doc__figure--money"><strong>{formatMoney(row.valor)}</strong><span>por pagar</span></p>
              <div className="doc__letters"><Letras ids={Object.keys(row.argumentos)} conteo={row.argumentos} activo={arg} onPick={id => go({ arg: id })} /></div>
              <div className="doc__actions">
                {puede && (
                  <button className="button button--primary button--small" type="button" onClick={() => onGenerar({ secretaria: row.secretaria, comparendos: row.comparendos, documentos: docsDe(row.comparendos) })}>
                    Generar
                  </button>
                )}
              </div>
            </div>
          </li>
        ))}
      </ul>

      {pages > 1 && (
        <nav className="pager" aria-label="Páginas">
          <button className="button button--ghost button--small" type="button" disabled={actual <= 1} onClick={() => page(actual - 1)}>Anterior</button>
          <span>Página {actual} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={actual >= pages} onClick={() => page(actual + 1)}>Siguiente</button>
        </nav>
      )}
    </>
  );
}
