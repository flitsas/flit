import { useState, type CSSProperties } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { RECOBRO, type EstadoRecobro } from "@shared/contratos";
import { Confirmar, Notice } from "../components/ui";
import { descarga, formatDay, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";
import { CargarContratos, ListaContratos } from "./recobro/Contratos";

type Vista = EstadoRecobro | "sin_contrato";
const VISTAS: Vista[] = ["por_cobrar", "cobrado", "recuperado", "no_aplica", "sin_contrato"];
/** A qué estados se puede pasar desde cada uno, con el texto del botón. */
const PASOS: Record<EstadoRecobro, { a: EstadoRecobro; texto: string; principal?: boolean; lote?: string }[]> = {
  por_cobrar: [{ a: "no_aplica", texto: "No se cobra" }, { a: "cobrado", texto: "Marcar cobrado", principal: true, lote: "Marcar cobrados" }],
  cobrado: [{ a: "por_cobrar", texto: "Devolver" }, { a: "recuperado", texto: "Marcar recuperado", principal: true, lote: "Marcar recuperados" }],
  recuperado: [{ a: "cobrado", texto: "Devolver a cobrado" }],
  no_aplica: [{ a: "por_cobrar", texto: "Volver a por cobrar" }],
};
const HECHO: Record<EstadoRecobro, [string, string]> = { por_cobrar: ["por cobrar", "por cobrar"], cobrado: ["cobrado al cliente", "cobrados al cliente"], recuperado: ["recuperado", "recuperados"], no_aplica: ["sin cobro", "sin cobro"] };

/** Recobro: los comparendos de cada contrato y en qué va su cobro al cliente. */
export function Recobro() {
  const utils = trpc.useUtils();
  const [, navigate] = useLocation();
  const search = new URLSearchParams(useSearch());
  const estado = VISTAS.find(item => item === search.get("estado")) ?? "por_cobrar";
  const q = (search.get("q") ?? "").slice(0, 40);
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const go = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, value] of Object.entries(changes)) { if (value) next.set(key, value); else next.delete(key); }
    navigate(`/recobro${next.size ? `?${next}` : ""}`, { replace: "q" in changes });
  };
  const puede = usePuedeGestionar();
  const resumen = trpc.contratos.resumen.useQuery();
  const lista = trpc.contratos.recobro.useQuery({ estado, q, pagina }, { placeholderData: previous => previous });
  const [cargar, setCargar] = useState(false);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const marcando = useEnCurso((v: { numeros?: string[] }) => v.numeros ?? "lote");
  const marcar = trpc.contratos.marcar.useMutation({
    onMutate: marcando.empezar, onSettled: marcando.terminar,
    onSuccess: async (result, input) => { await Promise.all([utils.contratos.invalidate(), utils.flota.detalle.invalidate()]); setAviso({ tone: "ok", text: `${result.cambiados === 1 ? "1 comparendo quedó" : `${formatNumber(result.cambiados)} comparendos quedaron`} ${HECHO[input.estado][result.cambiados === 1 ? 0 : 1]}.` }); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });

  if (resumen.isLoading) return <p className="panel" role="status">Cargando el recobro</p>;
  if (resumen.isError && !resumen.data) return <p className="panel" role="alert">No fue posible cargar el recobro. {resumen.error.message}</p>;
  const r = resumen.data!;
  const cifras: Record<Vista, { n: number; valor: number }> = { por_cobrar: r.porCobrar, cobrado: r.cobrado, recuperado: r.recuperado, no_aplica: r.noAplica, sin_contrato: r.sinContrato };
  const filas = lista.data?.filas ?? [];
  const pages = lista.data ? Math.max(1, Math.ceil(lista.data.total / lista.data.porPagina)) : 1;
  const base = descarga("/api/exportar/recobro.xlsx");
  const excel = `${base}${base.includes("?") ? "&" : "?"}${new URLSearchParams({ estado })}`;
  const pasos = estado === "sin_contrato" || !puede ? [] : PASOS[estado];

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/recobro.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Contratos por vehículo</p>
          <h1>Recobro</h1>
        </div>
        <div className="admin__actions">
          {r.contratos > 0 && <a className="button button--ghost" href={excel}>Descargar Excel</a>}
          {puede && <button className="button button--primary" type="button" onClick={() => { setAviso(null); setCargar(true); }}>Cargar contratos</button>}
        </div>
        <p className="admin__count">
          {r.contratos === 0
            ? "Aún no hay contratos cargados."
            : <><strong>{r.contratos === 1 ? "1 contrato" : `${formatNumber(r.contratos)} contratos`}</strong> en {r.placas === 1 ? "1 vehículo" : `${formatNumber(r.placas)} vehículos`} de la flota · {formatNumber(r.vigentes)} vigentes hoy{r.fueraDeFlota > 0 ? ` · ${r.fueraDeFlota === 1 ? "1 placa con contrato no está" : `${formatNumber(r.fueraDeFlota)} placas con contrato no están`} en la flota` : ""}</>}
        </p>
      </div>

      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}

      {r.contratos === 0 ? (
        <section className="panel">
          <p className="eyebrow">Cómo empieza</p>
          <h2>Carga los contratos de la flota</h2>
          <p className="panel__lead">Con la placa, el número del contrato y sus fechas, la plataforma le atribuye cada comparendo al contrato que estaba vigente el día de la infracción y lleva el control de lo que se le cobra al cliente y lo que ya se recuperó.</p>
        </section>
      ) : (
        <section className="panel">
          <div className="panel__head">
            <div>
              <p className="eyebrow">Comparendos</p>
              <h2>{lista.data ? `${lista.data.total === 1 ? "1 comparendo" : `${formatNumber(lista.data.total)} comparendos`} por ${formatMoney(lista.data.valor)}` : RECOBRO[estado]}</h2>
            </div>
            <label className="toolbar__search">
              <Search size={18} aria-hidden="true" />
              <input type="search" value={q} onChange={event => go({ q: event.target.value })} placeholder="Contrato, placa o número" aria-label="Buscar por contrato, placa o número de comparendo" maxLength={40} />
            </label>
          </div>
          <div className="quick" role="group" aria-label="Filtrar por estado del recobro">
            {VISTAS.filter(item => cifras[item].n > 0 || item === estado || item === "por_cobrar").map(item => (
              <button key={item} type="button" className="filter" aria-pressed={estado === item} onClick={() => { setAviso(null); go({ estado: item === "por_cobrar" ? "" : item }); }}>
                {RECOBRO[item]} <b>{formatNumber(cifras[item].n)}</b>
              </button>
            ))}
          </div>
          {q && lista.data && lista.data.total > 1 && lista.data.total <= 500 && pasos.filter(paso => paso.principal).map(paso => (
            <p key={paso.a} className="batch">
              <span>La búsqueda trae {formatNumber(lista.data!.total)} comparendos.</span>
              <Confirmar className="button button--primary button--small" pregunta={`¿${paso.lote} los ${formatNumber(lista.data!.total)}? Para devolverlos hay que hacerlo uno por uno.`} si="Sí" disabled={marcando.alguna} onConfirm={() => { setAviso(null); marcar.mutate({ filtro: { estado: estado as EstadoRecobro, q }, estado: paso.a }); }}>{paso.lote} los {formatNumber(lista.data!.total)}</Confirmar>
            </p>
          ))}
          {estado === "sin_contrato" && <p className="panel__lead">Comparendos de fechas en que el vehículo no tenía un contrato cargado, o sin fecha de infracción conocida: no hay a quién cobrarlos.</p>}
          {lista.data && filas.length === 0 ? (
            <p className="panel__lead">{q ? "Ningún comparendo coincide con la búsqueda." : estado === "por_cobrar" ? "No hay comparendos por cobrar." : "No hay comparendos en este estado."}</p>
          ) : (
            <ul className="approvals approvals--wide">
              {filas.map(item => (
                <li key={item.numero}>
                  <div className="approvals__main">
                    <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link" title="Ver la ficha del comparendo">{item.numero}</Link>
                    <span>{[item.referencia ? `Contrato ${item.referencia}` : "", item.placa ? `Placa ${item.placa}` : "", item.secretaria ?? ""].filter(Boolean).join(" · ")}</span>
                    <small>Infracción {item.codigo ?? ""} {item.fecha ? `del ${formatPlainDay(item.fecha)}` : "sin fecha conocida"} · {item.situacion}{item.actualizado ? ` · Marcado el ${formatDay(item.actualizado)}` : ""}{item.nota ? `. ${item.nota}` : ""}</small>
                  </div>
                  <p className="approvals__figure"><strong>{formatMoney(item.valor)}</strong></p>
                  <div className="approvals__actions">
                    {pasos.map(paso => (
                      <button key={paso.a} className={`button button--small ${paso.principal ? "button--primary" : "button--ghost"}`} type="button" disabled={marcando.esta(item.numero) || marcando.esta("lote")} onClick={() => { setAviso(null); marcar.mutate({ numeros: [item.numero], estado: paso.a }); }}>{paso.texto}</button>
                    ))}
                  </div>
                </li>
              ))}
            </ul>
          )}
          {pages > 1 && (
            <nav className="pager" aria-label="Páginas de comparendos">
              <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina - 1)); navigate(`/recobro?${next}`); }}>Anterior</button>
              <span>Página {pagina} de {formatNumber(pages)}</span>
              <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina + 1)); navigate(`/recobro?${next}`); }}>Siguiente</button>
            </nav>
          )}
        </section>
      )}

      {r.contratos > 0 && <ListaContratos puede={puede} onPick={referencia => { setAviso(null); go({ q: referencia }); window.scrollTo({ top: 0, behavior: "smooth" }); }} />}
      {cargar && <CargarContratos onClose={() => setCargar(false)} />}
    </section>
  );
}
