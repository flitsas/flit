import { useState, type FormEvent } from "react";
import type React from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { Modal, Notice } from "../components/ui";
import { formatMoney, formatNumber, trpc } from "../lib/trpc";
import { enlaceTelefono, telefonos } from "@shared/telefonos";
import type { inferRouterOutputs } from "@trpc/server";
import type { AppRouter } from "../../../server/routers";

type Autoridad = inferRouterOutputs<AppRouter>["autoridades"]["lista"]["filas"][number];
type Ver = "todas" | "con_contacto" | "sin_contacto" | "sin_contacto_con_documentos";
type Uso = Autoridad["correosTransito"][number]["uso"];
const USO: Record<Uso, string> = { pqrs: "Peticiones de tránsito", comparendos: "Comparendos", cobro_coactivo: "Cobro coactivo", notificaciones: "Notificaciones de tránsito", fotodeteccion: "Fotodetección", general_transito: "Oficina de tránsito" };
const llano = (value: string) => value.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase().replace(/[\s_]+/g, " ").trim();
/** El uso se escribe con su nombre («Cobro coactivo»); se acepta también la clave interna por compatibilidad. */
const usoDe = (texto: string): Uso | undefined => (Object.keys(USO) as Uso[]).find(item => llano(item) === llano(texto) || llano(USO[item]) === llano(texto));
// «Canal para peticiones» es la misma regla del servidor: correo de peticiones, ventanilla virtual o correo propio de tránsito.
const VISTAS: { clave: Ver; titulo: string }[] = [
  { clave: "todas", titulo: "Todas" },
  { clave: "con_contacto", titulo: "Con canal para peticiones" },
  { clave: "sin_contacto", titulo: "Sin canal para peticiones" },
  { clave: "sin_contacto_con_documentos", titulo: "Sin canal y con documentos por enviar" },
];

/** Correo con forma de correo: algo, arroba, dominio con punto. El servidor lo vuelve a validar. */
const CORREO = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

function Editar({ autoridad, onClose, onSaved }: { autoridad: Autoridad; onClose: () => void; onSaved: (texto: string) => void }) {
  const utils = trpc.useUtils();
  const [form, setForm] = useState({
    nombreOficial: autoridad.nombreOficial, correoPeticiones: autoridad.correoPeticiones, correoNotificaciones: autoridad.correoNotificaciones, ventanillaUrl: autoridad.ventanillaUrl,
    direccion: autoridad.direccion, ciudad: autoridad.ciudad, telefono: autoridad.telefono, sitioWeb: autoridad.sitioWeb, canalIndicado: autoridad.canalIndicado, notas: autoridad.notas,
  });
  const [verificada, setVerificada] = useState(autoridad.verificada);
  // Un correo por renglón; si se quiere, seguido de su uso con su nombre (por ejemplo «correo@dominio.gov.co Cobro coactivo»).
  const [transito, setTransito] = useState(autoridad.correosTransito.map(item => `${item.correo} ${USO[item.uso]}`).join("\n"));
  const [error, setError] = useState("");
  const guardar = trpc.autoridades.guardar.useMutation({
    onSuccess: async () => { await Promise.all([utils.autoridades.invalidate(), utils.peticiones.invalidate()]); onSaved(`Se guardaron los datos de ${autoridad.nombre}.`); },
    onError: failure => setError(failure.message),
  });
  const campo = (clave: keyof typeof form, etiqueta: string, extra: { type?: string; max: number; ayuda?: string }) => (
    <label className="field">
      <span>{etiqueta}</span>
      <input type={extra.type ?? "text"} value={form[clave]} onChange={event => setForm(current => ({ ...current, [clave]: event.target.value }))} maxLength={extra.max} autoComplete="off" />
      {extra.ayuda && <small>{extra.ayuda}</small>}
    </label>
  );
  const submit = (event: FormEvent) => {
    event.preventDefault(); setError("");
    const previos = new Map(autoridad.correosTransito.map(item => [item.correo, item]));
    const renglones = transito.split("\n").map((line, index) => ({ numero: index + 1, partes: line.trim().split(/[\s,;]+/).filter(Boolean) })).filter(item => item.partes.length > 0);
    if (renglones.length > 10) { setError("Escribe máximo 10 correos propios de la oficina de tránsito."); return; }
    const correosTransito: { correo: string; uso: Uso; fuente: string }[] = [];
    // Cada renglón se revisa por separado: el aviso dice cuál falla, y un uso que no se reconoce no se cambia en silencio por otro.
    for (const { numero, partes: [correo, ...resto] } of renglones) {
      const limpio = correo.toLowerCase();
      if (!CORREO.test(limpio)) { setError(`El renglón ${numero} de los correos propios de tránsito («${correo}») no es un correo válido.`); return; }
      const escrito = resto.join(" ");
      const uso = escrito ? usoDe(escrito) : previos.get(limpio)?.uso ?? "general_transito";
      if (!uso) { setError(`En el renglón ${numero}, «${escrito}» no es un uso conocido. Escribe uno de estos: ${Object.values(USO).join(", ")}; o déjalo sin uso.`); return; }
      correosTransito.push({ correo: limpio, uso, fuente: previos.get(limpio)?.fuente ?? "" });
    }
    for (const [clave, etiqueta] of [["correoPeticiones", "Correo para peticiones"], ["correoNotificaciones", "Correo de notificaciones judiciales"]] as const) {
      if (form[clave].trim() && !CORREO.test(form[clave].trim())) { setError(`Escribe un correo válido en «${etiqueta}».`); return; }
    }
    guardar.mutate({ id: autoridad.id, ...form, verificada, correosTransito });
  };
  return (
    <Modal title={autoridad.nombre} lead="Datos de contacto para enviar los derechos de petición. Los usan todas las empresas." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        {campo("nombreOficial", "Nombre oficial del organismo", { max: 200, ayuda: "Sale como destinatario en el documento." })}
        <div className="modal__pair">
          {campo("correoPeticiones", "Correo para peticiones", { type: "email", max: 160 })}
          {campo("correoNotificaciones", "Correo de notificaciones judiciales", { type: "email", max: 160 })}
        </div>
        <label className="field">
          <span>Correos propios de la oficina de tránsito</span>
          <textarea rows={3} value={transito} onChange={event => setTransito(event.target.value)} maxLength={1800} placeholder={"Ejemplo: correo@dominio.gov.co Comparendos"} />
          <small>Uno por renglón. Son los de la secretaría o el instituto de tránsito, distintos de los generales de la alcaldía. Van en copia al preparar el correo de cada derecho de petición. Después del correo puedes escribir su uso: {Object.values(USO).join(", ")}. Si no se escribe, conserva el que tenía o, si es nuevo, queda como «{USO.general_transito}».</small>
        </label>
        {campo("ventanillaUrl", "Ventanilla virtual", { type: "url", max: 300, ayuda: "Dirección completa, si la autoridad exige radicar por formulario." })}
        <div className="modal__pair">
          {campo("direccion", "Dirección de radicación", { max: 200 })}
          {campo("ciudad", "Ciudad", { max: 80 })}
        </div>
        <div className="modal__pair">
          {campo("telefono", "Teléfonos", { type: "tel", max: 200, ayuda: "Si son varios, sepáralos con punto y coma." })}
          {campo("sitioWeb", "Sitio web oficial", { type: "url", max: 300 })}
        </div>
        {campo("canalIndicado", "Canal que indica la autoridad", { max: 300, ayuda: "Lo ven todas las empresas. Solo cómo pide la autoridad que se radiquen estas solicitudes, si lo dice; lo que se averiguó y cómo, va en las notas internas." })}
        <label className="field">
          <span>Notas internas</span>
          <textarea value={form.notas} onChange={event => setForm(current => ({ ...current, notas: event.target.value }))} rows={4} maxLength={2000} />
          <small>Solo las ve la plataforma: de dónde salió cada dato y qué falta confirmar.</small>
        </label>
        <label className="check">
          <input type="checkbox" checked={verificada} onChange={event => setVerificada(event.target.checked)} />
          <span>Datos de contacto confirmados</span>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar datos"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Autoridades() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const ver: Ver = VISTAS.find(item => item.clave === search.get("ver"))?.clave ?? "todas";
  const q = (search.get("q") ?? "").slice(0, 60);
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const lista = trpc.autoridades.lista.useQuery({ q, ver, pagina }, { placeholderData: previous => previous });
  const [editando, setEditando] = useState<Autoridad | null>(null);
  const [aviso, setAviso] = useState("");
  const go = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, value] of Object.entries(changes)) { if (value) next.set(key, value); else next.delete(key); }
    navigate(`/secretarias?${next}`, { replace: true });
  };
  const page = (to: number) => { const next = new URLSearchParams(search); next.set("pagina", String(to)); navigate(`/secretarias?${next}`); };

  if (lista.isLoading) return <p className="panel" role="status">Cargando las secretarías</p>;
  if (lista.isError && !lista.data) return <p className="panel" role="alert">No fue posible cargar las secretarías. {lista.error.message}</p>;
  const data = lista.data!;
  const pages = Math.max(1, Math.ceil(data.total / data.porPagina));
  const cifras: Record<Ver, number> = { todas: data.directorio.total, con_contacto: data.directorio.conContacto, sin_contacto: data.directorio.total - data.directorio.conContacto, sin_contacto_con_documentos: data.directorio.sinContactoConDocumentos };

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/secretarias.webp)" } as React.CSSProperties}>
        <div>
          <p className="eyebrow">Directorio</p>
          <h1>Secretarías de tránsito</h1>
          <p className="admin__count">
          A dónde se envía cada derecho de petición y dónde responde la autoridad. {formatNumber(data.directorio.verificadas)} de {formatNumber(data.directorio.total)} tienen sus datos de contacto confirmados.
          </p>
        </div>
      </div>

      {aviso && <Notice tone="ok">{aviso}</Notice>}

      <div className="filters">
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={q} onChange={event => go({ q: event.target.value })} placeholder="Secretaría o ciudad" aria-label="Buscar por secretaría o ciudad" maxLength={60} />
        </label>
        <div className="quick" role="group" aria-label="Qué secretarías ver">
          {VISTAS.map(item => (
            <button key={item.clave} type="button" className="filter" aria-pressed={ver === item.clave} onClick={() => go({ ver: item.clave === "todas" ? "" : item.clave })}>{item.titulo} <b>{formatNumber(cifras[item.clave])}</b></button>
          ))}
        </div>
      </div>

      {data.total === 0 ? (
        <p className="panel">Ninguna secretaría coincide con el filtro.</p>
      ) : (
        <ul className="docs">
          {data.filas.map(row => {
            const contacto = row.tieneCanal;
            const algunDato = contacto || Boolean(row.correoNotificaciones || row.direccion || row.ciudad || row.telefono);
            return (
              <li key={row.id} className="doc">
                <div className="dir">
                  <div className="dir__name">
                    <strong>{row.nombre}</strong>
                    <span>{row.nombreOficial || "Sin nombre oficial registrado"}</span>
                    {row.codigoRunt && <span className="dir__code" title={row.nombreRunt || undefined}>Organismo {row.codigoRunt}</span>}
                    {row.verificada
                      ? <span className="dir__state dir__state--ok">Datos comprobados</span>
                      : <span className="dir__state">{contacto ? "Por comprobar" : algunDato ? "Sin canal para peticiones" : "Sin datos de contacto"}</span>}
                  </div>
                  <ul className="dir__contact">
                    {row.correoPeticiones && <li><a href={`mailto:${row.correoPeticiones}`}>{row.correoPeticiones}</a><small>Peticiones</small></li>}
                    {row.correoNotificaciones && <li><a href={`mailto:${row.correoNotificaciones}`}>{row.correoNotificaciones}</a><small>Notificaciones judiciales</small></li>}
                    {row.correosTransito.map(item => <li key={item.correo}><a href={`mailto:${item.correo}`}>{item.correo}</a><small>{USO[item.uso]}</small></li>)}
                    {row.ventanillaUrl && <li><a href={row.ventanillaUrl} target="_blank" rel="noopener">Ventanilla virtual</a></li>}
                    {(row.direccion || row.ciudad) && <li><span>{[row.direccion, row.ciudad].filter(Boolean).join(", ")}</span></li>}
                    {telefonos(row.telefono).map(item => <li key={item.texto}>{item.numero ? <a href={enlaceTelefono(item)}>{item.texto}</a> : <span>{item.texto}</span>}</li>)}
                    {row.canalIndicado && <li className="dir__note">{row.canalIndicado}</li>}
                    {!algunDato && <li className="dir__note">{data.puedeEditar ? "Agrégalos con el botón Editar." : "La plataforma aún no los ha registrado."}</li>}
                  </ul>
                  <div className="dir__figures">
                    <Link href={`/flota?${new URLSearchParams({ secretaria: row.nombre })}`} className="dir__figure" title="Ver los comparendos pendientes ante esta autoridad">
                      <strong>{formatNumber(row.pendientes)}</strong><span>{row.pendientes === 1 ? "pendiente" : "pendientes"}{row.pendientes ? ` · ${formatMoney(row.valor)}` : ""}</span>
                    </Link>
                    {row.porEnviar > 0 && (
                      <Link href={`/peticiones?${new URLSearchParams({ ver: "generado", q: row.nombre })}`} className="dir__figure" title="Ver los documentos por enviar a esta autoridad">
                        <strong>{formatNumber(row.porEnviar)}</strong><span>{row.porEnviar === 1 ? "documento por enviar" : "documentos por enviar"}</span>
                      </Link>
                    )}
                  </div>
                  <div className="doc__actions">
                    {row.sitioWeb && <a href={row.sitioWeb} target="_blank" rel="noopener" className="button button--ghost button--small">Sitio</a>}
                    {data.puedeEditar && <button className="button button--primary button--small" type="button" onClick={() => { setAviso(""); setEditando(row); }}>Editar</button>}
                  </div>
                </div>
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
      {editando && <Editar autoridad={editando} onClose={() => setEditando(null)} onSaved={texto => { setEditando(null); setAviso(texto); }} />}
    </section>
  );
}
