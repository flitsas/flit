import { useState } from "react";
import { ChevronDown, Search } from "lucide-react";
import { Link } from "wouter";
import { ARGUMENTO, SENTIDOS } from "@shared/argumentos";
import { Notice } from "../../components/ui";
import { descarga, formatDay, formatMoney, formatNumber, formatPlainDay, trpc } from "../../lib/trpc";
import { Glosario, Letras, comparendos, documentos } from "./comunes";
import { Confirmar, RegistrarEnvio, RegistrarInsistencia, RegistrarRespuesta, type Documento } from "./Dialogos";

type Plazo = "" | "vencidas" | "en_termino" | "por_vencer" | "respondidas";
const PLAZOS: { clave: Exclude<Plazo, "">; titulo: string; cifra: "vencidas" | "enTermino" | "porVencer" | "respondidas" }[] = [
  { clave: "vencidas", titulo: "Término vencido", cifra: "vencidas" },
  { clave: "en_termino", titulo: "En término", cifra: "enTermino" },
  { clave: "por_vencer", titulo: "Vencen en 3 días hábiles o menos", cifra: "porVencer" },
  { clave: "respondidas", titulo: "Respondidas", cifra: "respondidas" },
];
type Props = { estado: "generado" | "enviado"; puede: boolean; q: string; arg: string; plazo: Plazo; pagina: number; go: (changes: Record<string, string>) => void; page: (to: number) => void };

/** Correo listo en el programa de correo de la persona: destinatario, asunto y texto. El PDF se adjunta a mano. */
const correoPara = (row: { correo: string; copias: string[]; codigo: string; secretaria: string; oficial: string; comparendos: number }) =>
  `mailto:${row.correo}?${new URLSearchParams({
    ...(row.copias.length ? { cc: row.copias.join(",") } : {}),
    subject: `Derecho de petición ${row.codigo}: ${row.comparendos === 1 ? "1 comparendo" : `${row.comparendos} comparendos`}`,
    body: `Señores\n${row.oficial || `Autoridad de tránsito de ${row.secretaria}`}\n\nRemito el derecho de petición ${row.codigo}, presentado con fundamento en el artículo 23 de la Constitución Política y la Ley 1755 de 2015, con la relación de los comparendos a los que se refiere.\n\nAgradezco confirmar el recibo y el número de radicado.\n\nAtentamente,`,
  }).toString().replace(/\+/g, "%20")}`;

/** Lo que trae un documento por dentro: sus argumentos con cuántos comparendos cubre cada uno y los primeros comparendos. */
function Detalle({ id }: { id: number }) {
  const detalle = trpc.peticiones.detalle.useQuery({ id });
  if (detalle.isLoading) return <p className="doc__loading" role="status">Cargando el documento</p>;
  if (detalle.isError) return <p className="doc__loading" role="alert">No fue posible abrir el documento. {detalle.error.message}</p>;
  const data = detalle.data!;
  const usados = [...new Set(data.items.flatMap(item => item.causales))].sort((x, y) => ARGUMENTO[x].letra.localeCompare(ARGUMENTO[y].letra));
  const primeros = data.items.slice(0, 6);
  return (
    <div className="doc__body">
      <div>
        <p className="eyebrow">Qué se alega</p>
        <ul className="doc__args">
          {usados.map(causal => (
            <li key={causal}>
              <b aria-hidden="true">{ARGUMENTO[causal].letra}</b>
              <span>{ARGUMENTO[causal].titulo}<small>{ARGUMENTO[causal].norma}</small></span>
              <i>{formatNumber(data.items.filter(item => item.causales.includes(causal)).length)}</i>
            </li>
          ))}
        </ul>
      </div>
      <div>
        <p className="eyebrow">Comparendos incluidos</p>
        <ul className="doc__items">
          {primeros.map(item => (
            <li key={item.numero}>
              <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link" title="Ver la ficha del comparendo">{item.numero}</Link>
              <span>{item.placa ?? "Sin placa"} · {item.codigo ?? "Sin código"} · {formatPlainDay(item.fecha) ?? "Sin fecha"}</span>
              <strong>{formatMoney(item.valor) ?? ""}</strong>
            </li>
          ))}
        </ul>
        {data.items.length > primeros.length && <p className="doc__more">y {formatNumber(data.items.length - primeros.length)} más, todos relacionados en el anexo del documento.</p>}
      </div>
    </div>
  );
}

/** Documentos generados o enviados: glosario que filtra, selección de varios y fila que se abre para ver el contenido. */
export function Documentos({ estado, puede, q, arg, plazo, pagina, go, page }: Props) {
  const utils = trpc.useUtils();
  const lista = trpc.peticiones.lista.useQuery({ estado, q, pagina, causal: arg || undefined, plazo: estado === "enviado" && plazo ? plazo : undefined }, { placeholderData: previous => previous });
  const [abierto, setAbierto] = useState<number | null>(null);
  const [seleccion, setSeleccion] = useState<Map<number, Documento>>(new Map());
  const [enviando, setEnviando] = useState<Documento[] | null>(null);
  const [anulando, setAnulando] = useState<Documento[] | null>(null);
  const [respondiendo, setRespondiendo] = useState<number | null>(null);
  const [insistiendo, setInsistiendo] = useState<Documento | null>(null);
  const [aviso, setAviso] = useState("");
  const [error, setError] = useState("");
  const anular = trpc.peticiones.anular.useMutation({
    // El detalle del anulado ya no existe: no se vuelve a pedir (daba 404); la fila sale de la lista y el detalle se cierra.
    onSuccess: async result => { await utils.peticiones.invalidate(undefined, { predicate: query => !JSON.stringify(query.queryKey).includes("detalle") }); setAnulando(null); setSeleccion(new Map()); setAviso(`Se ${result.anulados === 1 ? "anuló 1 documento" : `anularon ${formatNumber(result.anulados)} documentos`}. Sus comparendos volvieron a «Por generar».`); },
    onError: failure => setError(failure.message),
  });

  if (lista.isLoading) return <p className="panel" role="status">Cargando los documentos</p>;
  if (lista.isError && !lista.data) return <p className="panel" role="alert">No fue posible cargar los documentos. {lista.error.message}</p>;
  const data = lista.data!;
  const pages = Math.max(1, Math.ceil(data.total / data.porPagina));
  const marcable = estado === "generado" && puede;
  const elegidos = [...seleccion.values()];
  const enPagina = data.filas.every(row => seleccion.has(row.id)) && data.filas.length > 0;
  const toggle = (row: Documento) => setSeleccion(current => { const next = new Map(current); if (next.has(row.id)) next.delete(row.id); else next.set(row.id, row); return next; });
  const togglePagina = () => setSeleccion(current => { const next = new Map(current); for (const row of data.filas) { if (enPagina) next.delete(row.id); else next.set(row.id, row); } return next; });
  const terminos = Object.entries(data.porArgumento).map(([id, value]) => ({ id, total: value.documentos }));

  return (
    <>
      {aviso && <Notice tone="ok">{aviso}</Notice>}
      <Glosario terminos={terminos} unidad={documentos} activo={arg} onPick={id => { setSeleccion(new Map()); go({ arg: id }); }} />

      <div className="filters">
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={q} onChange={event => go({ q: event.target.value })} placeholder="Buscar documento" aria-label="Buscar por autoridad, código, número de comparendo o placa" maxLength={60} />
        </label>
        <p className="admin__count" role="status">
          <strong>{documentos(data.total)}</strong> {estado === "generado" ? "por enviar" : "enviados"} · {comparendos(data.comparendos)} · <strong>{formatMoney(data.valor)}</strong>
        </p>
        {estado === "enviado" && (
          <div className="quick" role="group" aria-label="Filtrar por respuesta">
            {PLAZOS.map(item => (
              <button key={item.clave} type="button" className={`filter${item.clave === "vencidas" && data.plazos.vencidas > 0 ? " filter--alert" : ""}`} aria-pressed={plazo === item.clave} onClick={() => go({ plazo: plazo === item.clave ? "" : item.clave })}>{item.titulo} <b>{formatNumber(data.plazos[item.cifra])}</b></button>
            ))}
          </div>
        )}
        {marcable && data.total > 0 && (
          <button className="button button--ghost button--small" type="button" onClick={togglePagina} aria-pressed={enPagina}>
            {enPagina ? "Quitar los de esta página" : "Seleccionar esta página"}
          </button>
        )}
      </div>

      {data.total === 0 ? (
        <p className="panel">{q || arg ? "Ningún documento coincide con el filtro." : estado === "generado" ? "No hay documentos por enviar. Genéralos desde «Por generar»." : "Aún no se ha registrado ningún envío."}</p>
      ) : (
        <ul className="docs">
          {data.filas.map(row => {
            const open = abierto === row.id;
            const href = descarga(`/api/peticiones/${row.id}.pdf`);
            return (
              <li key={row.id} className={`doc${estado === "generado" && row.reciente ? " is-new" : ""}${open ? " is-open" : ""}${seleccion.has(row.id) ? " is-picked" : ""}`}>
                <div className={`doc__row doc__row--docs${marcable ? "" : " doc__row--plain"}`}>
                  {marcable && (
                    <label className="doc__check">
                      <input type="checkbox" checked={seleccion.has(row.id)} onChange={() => toggle(row)} />
                      <span className="sr-only">Seleccionar {row.codigo}</span>
                    </label>
                  )}
                  <button type="button" className="doc__main" aria-expanded={open} onClick={() => setAbierto(open ? null : row.id)}>
                    <strong>{row.secretaria}</strong>
                    <span className="mono">{row.codigo}</span>
                    {estado === "generado" && row.reciente && <span className="doc__new">Recién generado</span>}
                  </button>
                  <p className="doc__figure"><strong>{formatNumber(row.comparendos)}</strong><span>{row.comparendos === 1 ? "comparendo" : "comparendos"}</span></p>
                  <p className="doc__figure doc__figure--money"><strong>{formatMoney(row.valor)}</strong><span>{estado === "enviado" ? `Enviado el ${formatDay(row.enviado)}` : `Generado el ${formatDay(row.creado)}`}</span></p>
                  <div className="doc__letters"><Letras ids={row.causales} activo={arg} onPick={id => go({ arg: id })} /></div>
                  <div className="doc__actions">
                    <a href={href} target="_blank" rel="noopener" className="button button--ghost button--small">PDF</a>
                    {estado === "generado" && (row.correo
                      ? <a href={correoPara(row)} className="button button--ghost button--small" title={`Preparar el correo para ${row.correo}${row.copias.length ? ` con copia a ${row.copias.join(", ")}` : ""}. El correo se abre sin el documento: adjunta el PDF antes de enviarlo.`}>Correo</a>
                      : row.ventanilla
                        ? <a href={row.ventanilla} target="_blank" rel="noopener" className="button button--ghost button--small" title="Abrir la ventanilla virtual de la autoridad">Ventanilla</a>
                        : <Link href={`/secretarias?${new URLSearchParams({ q: row.secretaria })}`} className="button button--ghost button--small" title="Aún no hay correo ni ventanilla registrados para enviarle peticiones a esta autoridad">Sin canal</Link>)}
                    {marcable && (row.espera
                      ? <Link href="/aprobaciones" className="button button--ghost button--small" title="Este documento supera el valor que exige aprobación">Espera aprobación</Link>
                      : <button className="button button--primary button--small" type="button" onClick={() => setEnviando([row])}>Registrar envío</button>)}
                    {estado === "enviado" && puede && <button className="button button--ghost button--small" type="button" onClick={() => setRespondiendo(row.id)}>{row.respuesta ? "Respuesta" : "Registrar respuesta"}</button>}
                    {estado === "enviado" && <Link href={`/comparendos?${new URLSearchParams({ q: row.codigo })}`} className="button button--primary button--small">Ver seguimiento</Link>}
                    <button type="button" className="doc__toggle" aria-expanded={open} aria-label={open ? "Cerrar el detalle" : "Ver qué contiene"} onClick={() => setAbierto(open ? null : row.id)}><ChevronDown size={18} aria-hidden="true" /></button>
                  </div>
                </div>
                {estado === "enviado" && (
                  <p className={`doc__sent${!row.respuesta && (row.habiles ?? 0) < 0 ? " doc__sent--late" : ""}`}>
                    <span>{row.canal}{row.radicado ? ` · Radicado ${row.radicado}` : ""}</span>
                    {row.respuesta
                      ? <span className="doc__term">Respondió el {formatPlainDay(row.respuesta)}: {row.sentido ? SENTIDOS[row.sentido].toLowerCase() : ""}{row.aTiempo === false ? ", fuera del término" : ", dentro del término"}</span>
                      : row.vence && <span className="doc__term">{(row.habiles ?? 0) < 0 ? `${row.insistencia ? "El término de la insistencia" : "El término"} venció el ${formatPlainDay(row.vence)}, hace ${Math.abs(row.habiles ?? 0)} días hábiles sin respuesta` : (row.habiles ?? 0) === 0 ? `${row.insistencia ? "El término de la insistencia" : "El término"} vence hoy` : `${row.insistencia ? "El término de la insistencia" : "El término"} vence el ${formatPlainDay(row.vence)}, en ${row.habiles} días hábiles`}</span>}
                    {row.insistencia && <span className="doc__term">{row.insistencias === 1 ? "Insistencia enviada" : `${row.insistencias} insistencias; la última,`} el {formatPlainDay(row.insistencia)}</span>}
                  </p>
                )}
                {estado === "enviado" && puede && row.insistir && (
                  <p className="doc__insist">
                    <span>El término venció sin respuesta: corresponde insistir.</span>
                    <a href={descarga(`/api/peticiones/${row.id}/insistencia.pdf`)} target="_blank" rel="noopener" className="button button--ghost button--small">Escrito de insistencia en PDF</a>
                    <button className="button button--primary button--small" type="button" onClick={() => setInsistiendo(row)}>Registrar insistencia</button>
                  </p>
                )}
                {open && <Detalle id={row.id} />}
                {open && marcable && <p className="doc__foot"><button className="link link--muted" type="button" onClick={() => { setError(""); setAnulando([row]); }}>Anular este documento</button></p>}
              </li>
            );
          })}
        </ul>
      )}

      {pages > 1 && (
        <nav className="pager" aria-label="Páginas">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => page(pagina - 1)}>Anterior</button>
          <span>Página {Math.min(pagina, pages)} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => page(pagina + 1)}>Siguiente</button>
        </nav>
      )}

      {marcable && elegidos.length > 0 && (
        <div className="bulk" role="region" aria-label="Documentos seleccionados">
          <p><strong>{documentos(elegidos.length)}</strong> {elegidos.length === 1 ? "seleccionado" : "seleccionados"} · {comparendos(elegidos.reduce((sum, item) => sum + item.comparendos, 0))}</p>
          {data.ids.length > elegidos.length && data.ids.length <= 200 && data.total === data.ids.length && (
            <button className="link" type="button" onClick={() => setSeleccion(current => { const next = new Map(current); for (const id of data.ids) if (!next.has(id)) next.set(id, data.filas.find(row => row.id === id) ?? { id, codigo: "", secretaria: "", comparendos: 0 }); return next; })}>Seleccionar los {formatNumber(data.ids.length)}</button>
          )}
          <span className="bulk__actions">
            <button className="button button--light button--small" type="button" onClick={() => setEnviando(elegidos)}>Registrar envío</button>
            <button className="button button--outline button--small" type="button" onClick={() => { setError(""); setAnulando(elegidos); }}>Anular</button>
            <button className="button button--outline button--small" type="button" onClick={() => setSeleccion(new Map())}>Quitar selección</button>
          </span>
        </div>
      )}

      {enviando && <RegistrarEnvio peticiones={enviando} onDone={text => { setEnviando(null); setSeleccion(new Map()); setAviso(text); }} onClose={() => setEnviando(null)} />}
      {respondiendo !== null && data.filas.some(row => row.id === respondiendo) && (
        <RegistrarRespuesta peticion={data.filas.find(row => row.id === respondiendo)!} onDone={text => { setRespondiendo(null); setAviso(text); }} onClose={() => setRespondiendo(null)} />
      )}
      {insistiendo && <RegistrarInsistencia peticion={insistiendo} onDone={text => { setInsistiendo(null); setAviso(text); }} onClose={() => setInsistiendo(null)} />}
      {anulando && (
        <Confirmar
          titulo={anulando.length === 1 ? `Anular ${anulando[0].codigo || "el documento"}` : `Anular ${documentos(anulando.length)}`}
          texto={`${anulando.length === 1 ? "El documento se elimina" : "Los documentos se eliminan"} y sus comparendos vuelven a quedar por generar.`}
          accion={anulando.length === 1 ? "Anular documento" : "Anular documentos"}
          pendiente={anular.isPending}
          error={error}
          onConfirm={() => anular.mutate({ ids: anulando.map(item => item.id) })}
          onClose={() => setAnulando(null)}
        />
      )}
    </>
  );
}
