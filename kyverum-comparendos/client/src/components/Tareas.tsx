import { Link } from "wouter";
import { formatMoneyShort, formatNumber, trpc } from "../lib/trpc";

/** Para hoy: lo que hay por hacer, de lo más urgente a lo menos. Cada fila lleva a donde se resuelve. */
export function Tareas() {
  const lista = trpc.tareas.lista.useQuery(undefined, { refetchInterval: 120_000 });
  if (!lista.data) return null;
  const tareas = lista.data;
  return (
    <section className="panel tasks" aria-labelledby="para-hoy">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Para hoy</p>
          <h2 id="para-hoy">{tareas.length === 0 ? "Todo al día" : tareas.length === 1 ? "Hay una cosa por hacer" : `Hay ${tareas.length} frentes por atender`}</h2>
        </div>
      </div>
      {tareas.length === 0 ? (
        <p className="panel__lead">No hay documentos por enviar, peticiones vencidas ni comparendos nuevos sin gestionar.</p>
      ) : (
        <ul className="tasks__list">
          {tareas.map(item => (
            <li key={item.clave}>
              <Link href={item.href} className={`task task--${item.tono}`}>
                <strong className="task__figure">{formatNumber(item.cifra)}</strong>
                <span className="task__text"><b>{item.titulo}</b><small>{item.detalle}{item.valor ? ` ${item.valorRotulo ? `${item.valorRotulo} ` : ""}${formatMoneyShort(item.valor)}.` : ""}</small></span>
                <span className="task__go">{item.accion}</span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
