import { useState, type FormEvent, type CSSProperties } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { Confirmar, Modal, Notice } from "../components/ui";
import { descarga, formatDate, formatDay, formatMoney, formatMoneyShort, formatNumber, formatPlainDay, cuenta, trpc, usePuedeGestionar } from "../lib/trpc";
import { placasDeArchivo } from "../lib/placasDeArchivo";
import { useEnCurso } from "../lib/enCurso";
import { leerPlacas } from "@shared/placas";
import { CargarVencimientos, EditarVencimientos, FiltrosDocumentos, Vence, type Doc } from "./flota/Vencimientos";

const FUERZA = { alta: "Caso sólido", media: "Caso medio", baja: "Caso débil" } as const;
type Ver = "pendientes" | "sin_derecho" | "con_derecho" | "resueltos" | "pago_parcial" | "cobro" | "en_pago" | "vehiculos";
const VISTAS: { clave: Ver; titulo: string }[] = [
  { clave: "pendientes", titulo: "Comparendos pendientes" },
  { clave: "sin_derecho", titulo: "Sin derecho de petición enviado" },
  { clave: "con_derecho", titulo: "Con derecho de petición enviado" },
  { clave: "resueltos", titulo: "Resueltos" },
  { clave: "pago_parcial", titulo: "Con pago parcial registrado" },
  { clave: "cobro", titulo: "En cobro coactivo" },
  { clave: "en_pago", titulo: "Con liquidación o pago en curso" },
  { clave: "vehiculos", titulo: "Vehículos" },
];
/** Cómo se dice la cifra de cada vista, en singular y en plural. */
const CONTEO: Record<Ver, [string, string]> = {
  pendientes: ["comparendo pendiente", "comparendos pendientes"],
  sin_derecho: ["comparendo pendiente sin derecho de petición enviado", "comparendos pendientes sin derecho de petición enviado"],
  con_derecho: ["comparendo pendiente con derecho de petición enviado", "comparendos pendientes con derecho de petición enviado"],
  resueltos: ["comparendo resuelto", "comparendos resueltos"],
  pago_parcial: ["comparendo con pago parcial registrado", "comparendos con pago parcial registrado"],
  cobro: ["comparendo en cobro coactivo", "comparendos en cobro coactivo"],
  en_pago: ["comparendo con liquidación o pago en curso", "comparendos con liquidación o pago en curso"],
  vehiculos: ["vehículo", "vehículos"],
};

function AgregarPlacas({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [texto, setTexto] = useState("");
  const [archivo, setArchivo] = useState("");
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const agregar = trpc.flota.agregar.useMutation();
  // Se cuentan las placas que de verdad se van a agregar; lo que no es placa se dice, no se descarta en silencio.
  const leidas = leerPlacas(texto);
  const cuantas = leidas.placas.length;
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null);
    try {
      const placas = await placasDeArchivo(file);
      if (placas.length === 0) throw new Error("No se encontró ninguna placa en el archivo.");
      setTexto(placas.join(" "));
      setArchivo(`${file.name}: ${formatNumber(placas.length)} placas encontradas. Revísalas y agrégalas.`);
    } catch (failure) { setArchivo(""); setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  // Las listas largas viajan por tandas; el resultado se suma.
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setNotice(null);
    if (leidas.placas.length === 0) { setNotice({ tone: "error", text: "No hay ninguna placa válida en la lista." }); return; }
    setPendiente(true);
    const placas = leidas.placas;
    let nuevas = 0, recibidas = 0;
    try {
      for (let i = 0; i < placas.length; i += 4000) {
        const result = await agregar.mutateAsync({ placas: placas.slice(i, i + 4000).join(" ") });
        nuevas += result.nuevas; recibidas += result.recibidas;
      }
      await Promise.all([utils.flota.invalidate(), utils.empresas.invalidate()]);
      setTexto(""); setArchivo("");
      setNotice({ tone: "ok", text: `${cuenta(nuevas, "placa nueva", "placas nuevas")} en la flota${recibidas > nuevas ? `; ${cuenta(recibidas - nuevas, "ya estaba", "ya estaban")}` : ""}. Pronto verás sus comparendos.` });
    } catch (failure) {
      await utils.flota.invalidate();
      setNotice({ tone: "error", text: `${(failure as Error).message}${nuevas ? ` Alcanzaron a entrar ${formatNumber(nuevas)} placas.` : ""}` });
    } finally { setPendiente(false); }
  };
  return (
    <Modal title="Agregar vehículos" lead="Carga un archivo de Excel, CSV o texto con las placas, o pégalas separadas por espacios, comas o renglones." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo con las placas</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>{archivo || "Opcional. Se toman las celdas que son placas, estén en la columna que estén. El archivo no sale de tu equipo."}</small>
        </label>
        <label className="field">
          <span>Placas{cuantas > 0 ? `: ${cuenta(cuantas, "válida", "válidas")}` : ""}</span>
          <textarea value={texto} onChange={event => { setTexto(event.target.value); setArchivo(""); }} rows={6} required placeholder="ABC123 DEF456" />
          {leidas.descartes.length > 0 && <small className="field__alerta">{leidas.descartes.length === 1 ? "No es una placa y no se agrega" : `No son placas y no se agregan (${formatNumber(leidas.descartes.length)})`}: {leidas.descartes.slice(0, 12).join(", ")}{leidas.descartes.length > 12 ? " y otras" : ""}.</small>}
          {leidas.repetidas > 0 && <small>{leidas.repetidas === 1 ? "1 placa viene repetida" : `${formatNumber(leidas.repetidas)} placas vienen repetidas`}: se agrega una sola vez.</small>}
        </label>
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente}>{pendiente ? "Guardando" : "Agregar a la flota"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Flota() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const ver: Ver = VISTAS.find(item => item.clave === search.get("ver"))?.clave ?? "pendientes";
  const q = (search.get("q") ?? "").slice(0, 40);
  const secretaria = (search.get("secretaria") ?? "").slice(0, 80);
  const camara = search.get("camara") === "1";
  const codigo = (search.get("codigo") ?? "").replace(/[^A-Za-z0-9]/g, "").slice(0, 12).toUpperCase();
  const pagina = Math.max(1, Number(search.get("pagina")) || 1);
  const doc = ((["vencidos", "por_vencer", "sin_dato", "otro_propietario"] as const).find(item => item === search.get("doc")) ?? "") as Doc;
  const [adding, setAdding] = useState(false);
  const [cargando, setCargando] = useState(false);
  const [editando, setEditando] = useState<{ id: number; placa: string; soat: string | null; rtm: string | null } | null>(null);
  const utils = trpc.useUtils();
  const puede = usePuedeGestionar();
  const resumen = trpc.flota.resumen.useQuery(undefined, { refetchInterval: 60_000 });
  const cartera = trpc.flota.cartera.useQuery({ ver: ver === "vehiculos" ? "pendientes" : ver, q, secretaria, codigo, camara, pagina }, { enabled: ver !== "vehiculos", placeholderData: previous => previous });
  const vehiculos = trpc.flota.vehiculos.useQuery({ q: q.slice(0, 10), doc: doc || undefined, pagina }, { enabled: ver === "vehiculos", placeholderData: previous => previous });
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  // Quitar un vehículo bloquea solo su fila; si ya no estaba (otra persona lo quitó), se avisa y la lista se pone al día.
  const quitando = useEnCurso((v: { id: number }) => v.id);
  const quitar = trpc.flota.quitar.useMutation({
    onMutate: quitando.empezar, onSettled: quitando.terminar,
    onSuccess: async result => { await Promise.all([utils.flota.invalidate(), utils.empresas.invalidate()]); setAviso({ tone: "ok", text: `${result.placa} salió de la flota: deja de vigilarse.` }); },
    onError: async failure => { await utils.flota.invalidate(); setAviso({ tone: "error", text: failure.message }); },
  });
  const go = (changes: Record<string, string>) => {
    const next = new URLSearchParams(search);
    next.delete("pagina");
    for (const [key, value] of Object.entries(changes)) { if (value) next.set(key, value); else next.delete(key); }
    navigate(`/flota?${next}`, { replace: true });
  };
  const data = resumen.data;
  const total = ver === "vehiculos" ? vehiculos.data?.total ?? 0 : cartera.data?.total ?? 0;
  const perPage = (ver === "vehiculos" ? vehiculos.data?.porPagina : cartera.data?.porPagina) ?? 10;
  const pages = Math.max(1, Math.ceil(total / perPage));
  const loading = ver === "vehiculos" ? vehiculos.isLoading : cartera.isLoading;
  const failed = ver === "vehiculos" ? vehiculos.error : cartera.error;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/flota.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Control de flota</p>
          <h1>Flota</h1>
        </div>
        <div className="admin__actions">
          {ver === "vehiculos" ? (
            <>
              <a href={descarga("/api/constancias/empresa.pdf")} target="_blank" rel="noopener" className="button button--ghost">Constancia de la flota en PDF</a>
              <a href={descarga("/api/exportar/vehiculos.xlsx")} className="button button--ghost">Estado de la flota en Excel</a>
              {puede && <button className="button button--ghost" type="button" onClick={() => setCargando(true)}>Cargar vencimientos</button>}
            </>
          ) : <a href={`${descarga("/api/exportar/cartera.xlsx")}${descarga("").includes("?") ? "&" : "?"}${new URLSearchParams(Object.entries({ ver, q, secretaria, codigo, camara: camara ? "1" : "" }).filter(([, valor]) => valor))}`} className="button button--ghost" title="Baja los comparendos que se ven, con la búsqueda y los filtros puestos">Descargar en Excel</a>}
          <Link href="/activos" className="button button--ghost">Control del activo</Link>
          <Link href="/conductores" className="button button--ghost">Conductores</Link>
          <Link href="/impuestos" className="button button--ghost">Impuesto vehicular</Link>
          <Link href="/cambio-de-infractor" className="button button--ghost">Cambio de infractor</Link>
          {puede && <button className="button button--primary" type="button" onClick={() => setAdding(true)}>Agregar vehículos</button>}
        </div>
        <p className="admin__count">
          {ver === "vehiculos" ? "Los vehículos de la empresa que la plataforma vigila: sus documentos y lo que tienen pendiente." : "Todos los comparendos que tienen pendientes los vehículos de la empresa, tengan o no derecho de petición."}
          {data?.ultimaVerificacion && <> Última verificación: {formatDate(data.ultimaVerificacion)}</>}
        </p>
      </div>

      <div className="kpis" role="tablist" aria-label="Qué ver de la flota">
        <button type="button" role="tab" aria-selected={ver === "vehiculos"} className={`kpi kpi--tab${ver === "vehiculos" ? " is-on" : ""}`} onClick={() => go({ ver: "vehiculos" })}>
          <span className="kpi__label">Vehículos</span>
          <strong className="kpi__value">{data ? formatNumber(data.vehiculos) : "Cargando"}</strong>
          <span className="kpi__note">{data ? `${formatNumber(data.verificados)} verificados; ${formatNumber(data.conPendientes)} con comparendos` : ""}</span>
        </button>
        <button type="button" role="tab" aria-selected={ver === "pendientes"} className={`kpi kpi--tab kpi--run${ver === "pendientes" ? " is-on" : ""}`} onClick={() => go({ ver: "pendientes" })}>
          <span className="kpi__label">Comparendos pendientes</span>
          <strong className="kpi__value">{data ? formatNumber(data.pendientes) : "Cargando"}</strong>
          <span className="kpi__note">{data ? `${formatMoneyShort(data.valor)} por pagar` : ""}</span>
        </button>
        <button type="button" role="tab" aria-selected={ver === "sin_derecho"} className={`kpi kpi--tab${ver === "sin_derecho" ? " is-on" : ""}`} onClick={() => go({ ver: "sin_derecho" })}>
          <span className="kpi__label">Sin derecho de petición enviado</span>
          <strong className="kpi__value">{data ? formatNumber(data.sinDerecho) : "Cargando"}</strong>
          <span className="kpi__note">Pendientes cuyo derecho de petición no se ha enviado, tenga o no documento generado</span>
        </button>
        <button type="button" role="tab" aria-selected={ver === "resueltos"} className={`kpi kpi--tab kpi--ok${ver === "resueltos" ? " is-on" : ""}`} onClick={() => go({ ver: "resueltos" })}>
          <span className="kpi__label">Resueltos</span>
          <strong className="kpi__value">{data ? formatNumber(data.resueltos) : "Cargando"}</strong>
          <span className="kpi__note">{data && data.resueltos > 0 ? [`${formatNumber(data.resueltosPagados)} con pago registrado`, `${formatNumber(data.resueltosProbables)} con pago probable`, `${formatNumber(data.resueltosSinPago)} sin pago`, `${formatNumber(data.resueltos - data.resueltosPagados - data.resueltosProbables - data.resueltosSinPago)} aún sin información de pago`].join("; ") : "Dejaron de estar pendientes durante el seguimiento"}</span>
        </button>
      </div>

      {data && data.porSecretaria.length > 0 && ver !== "vehiculos" && (
        <section className="panel">
          <p className="eyebrow">Dónde</p>
          <h2>{data.porSecretaria.length >= 12 ? "Las 12 secretarías con más comparendos pendientes" : "Pendientes por secretaría de tránsito"}</h2>
          <p className="panel__lead">Cifras de todos los pendientes. Al elegir una secretaría se filtra la lista que estás viendo.</p>
          <ul className="bars">
            {data.porSecretaria.map(item => (
              <li key={item.clave}>
                <button type="button" className={`bars__row bars__row--link bars__row--button${secretaria === item.clave ? " is-on" : ""}`} onClick={() => go({ ver: ver === "resueltos" ? "pendientes" : ver, secretaria: secretaria === item.clave ? "" : item.clave })} title="Filtrar por esta secretaría">
                  <span className="bars__label">{item.clave}</span>
                  <span className="bars__track" aria-hidden="true"><span className="bars__fill" style={{ width: `${Math.max(0.8, (item.total / data.porSecretaria[0].total) * 100)}%` }} /></span>
                  <span className="bars__value">{formatNumber(item.total)}<small>{formatMoneyShort(item.valor)}</small></span>
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}

      <div className="filters">
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={q} onChange={event => go({ q: event.target.value })} placeholder={ver === "vehiculos" ? "Buscar placa" : "Número o placa"} aria-label={ver === "vehiculos" ? "Buscar placa" : "Buscar por número de comparendo o placa"} maxLength={40} />
        </label>
        <p className="admin__count" role="status">
          <strong>{formatNumber(total)}</strong> {CONTEO[ver][total === 1 ? 0 : 1]}
          {ver !== "vehiculos" && cartera.data && cartera.data.valor > 0 && <> · <strong>{formatMoney(cartera.data.valor)}</strong> {ver === "resueltos" ? "que se cobraban" : ver === "pago_parcial" ? "de saldo por pagar" : "por pagar"}</>}
          {(ver === "cobro" || ver === "en_pago" || ver === "pago_parcial") && <> <button className="link" type="button" onClick={() => go({ ver: "" })}>Ver todos los pendientes</button></>}
          {secretaria && ver !== "vehiculos" && <> · {secretaria} <button className="link" type="button" onClick={() => go({ secretaria: "" })}>Quitar filtro</button></>}
          {camara && ver !== "vehiculos" && <> · Detectados por cámara <button className="link" type="button" onClick={() => go({ camara: "" })}>Quitar filtro</button></>}
          {codigo && ver !== "vehiculos" && <> · Infracción {codigo} <button className="link" type="button" onClick={() => go({ codigo: "" })}>Quitar filtro</button></>}
        </p>
      </div>

      {ver === "vehiculos" && <FiltrosDocumentos doc={doc} onPick={next => go({ doc: next })} />}
      {aviso && ver === "vehiculos" && <Notice tone={aviso.tone}>{aviso.text}</Notice>}

      <div className="table-card" role="tabpanel">
        {loading ? (
          <p className="table-card__empty" role="status">Cargando</p>
        ) : failed ? (
          <p className="table-card__empty" role="alert">No fue posible cargar la flota. {failed.message}</p>
        ) : total === 0 ? (
          <p className="table-card__empty">
            {ver === "vehiculos" ? (doc ? "Ningún vehículo está en esta situación." : q ? "Ningún vehículo de la flota coincide con la búsqueda." : "Aún no hay vehículos en la flota. Agrégalos con el botón de arriba.") : ver === "resueltos" ? "Todavía ningún comparendo de la flota ha dejado de estar pendiente." : "No hay comparendos en este grupo."}
          </p>
        ) : ver === "vehiculos" ? (
          <table className="table table--cards table--vehiculos">
            <thead><tr><th>Placa</th><th>Pendientes</th><th className="table__money">Por pagar</th><th>Seguro obligatorio</th><th>Técnico-mecánica</th><th><span className="sr-only">Acciones</span></th></tr></thead>
            <tbody>
              {vehiculos.data!.filas.map(row => (
                <tr key={row.id}>
                  <td data-label="Placa" className="table__lead"><Link href={`/activos/vehiculo/${row.placa}`} className="table__main" title="Ver la ficha del vehículo"><strong>{row.placa}</strong></Link><span className="table__note">{row.verificada ? `Comparendos verificados el ${formatDay(row.verificada)}` : "Verificación pendiente"}</span>{row.otroPropietario && <span className="table__note table__note--alert">Ya no figura a nombre de la empresa</span>}</td>
                  <td data-label="Pendientes">{formatNumber(row.pendientes)}</td>
                  <td data-label="Por pagar" className="table__money">{row.pendientes ? formatMoney(row.valor) : <span className="table__none">Sin pendientes</span>}</td>
                  <td data-label="Seguro obligatorio"><Vence fecha={row.soat} hoy={vehiculos.data!.hoy} /></td>
                  <td data-label="Técnico-mecánica"><Vence fecha={row.rtm} hoy={vehiculos.data!.hoy} /></td>
                  <td className="table__actions">{puede && <button className="link" type="button" onClick={() => setEditando({ id: row.id, placa: row.placa, soat: row.soat, rtm: row.rtm })}>Editar documentos</button>}<a className="link" href={descarga(`/api/constancias/placa/${row.placa}.pdf`)} target="_blank" rel="noopener">Constancia en PDF</a>{puede && <Confirmar peligro className="link" pregunta={`¿Quitar ${row.placa} de la flota? Deja de vigilarse.`} si="Sí, quitar" disabled={quitando.esta(row.id)} onConfirm={() => { setAviso(null); quitar.mutate({ id: row.id }); }}>Quitar de la flota</Confirmar>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <table className="table table--cards">
            <thead><tr><th>Comparendo</th><th>Secretaría</th><th>Infracción</th><th>Estado</th><th>Qué conviene</th><th className="table__money">Por pagar</th></tr></thead>
            <tbody>
              {cartera.data!.filas.map(row => (
                <tr key={row.id}>
                  <td data-label="Comparendo" className="table__lead">
                    {row.comparendoId ? <Link href={`/comparendos/${row.comparendoId}`} className="table__main"><strong>{row.numero}</strong></Link> : <Link href={`/flota/comparendo/${row.numero}`} className="table__main" title="Ver la ficha del comparendo"><strong>{row.numero}</strong></Link>}
                    <span>Placa {row.placa ?? "sin dato"}</span>
                  </td>
                  <td data-label="Secretaría">{row.secretaria ?? "Sin dato"}</td>
                  <td data-label="Infracción">{row.codigo ?? "Sin dato"}<span className="table__note">{formatPlainDay(row.fecha) ?? ""}</span></td>
                  <td data-label="Estado">{row.figura ? (row.cartera ?? row.estado ?? "Pendiente") : row.pago === "SI" ? "Pagado" : row.motivo === "probable_volante" ? "Probable pago: tenía liquidación generada" : row.motivo === "probable_saldo" ? "Probable pago del saldo" : row.pago === "NO" ? "Salió sin pago registrado" : "Resuelto"}{row.abonado !== null && <span className="table__note">Ya se pagaron {formatMoney(row.abonado)}; se cobra el saldo</span>}<span className="table__note">{row.figura ? `En seguimiento desde el ${formatDay(row.desde)}` : `Desde el ${formatDay(row.salio)}`}</span></td>
                  <td data-label="Qué conviene">{row.recomendacion ? (
                    <Link href={row.comparendoId && row.recomendacion.accion === "seguir" ? `/comparendos/${row.comparendoId}` : `/flota/comparendo/${row.numero}`} className={`advice advice--${row.recomendacion.fuerza}${row.recomendacion.urgente ? " advice--urgent" : ""}`} title={row.recomendacion.razon}>
                      <strong>{row.recomendacion.titulo}</strong>
                      <span>{row.recomendacion.urgente ? "Urgente" : row.recomendacion.accion === "seguir" ? "En curso" : FUERZA[row.recomendacion.fuerza]}</span>
                    </Link>
                  ) : row.comparendoId ? <Link href={`/comparendos/${row.comparendoId}`} className="chip chip--link chip--estado-acuerdo_pago">Con derecho de petición</Link> : <span className="table__none">Sin derecho de petición</span>}</td>
                  <td data-label="Por pagar" className="table__money">{formatMoney(row.valor) ?? <span className="table__none">Sin dato</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {pages > 1 && (
        <nav className="pager" aria-label="Páginas">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina - 1)); navigate(`/flota?${next}`); }}>Anterior</button>
          <span>Página {pagina} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => { const next = new URLSearchParams(search); next.set("pagina", String(pagina + 1)); navigate(`/flota?${next}`); }}>Siguiente</button>
        </nav>
      )}

      {adding && <AgregarPlacas onClose={() => setAdding(false)} />}
      {cargando && <CargarVencimientos onClose={() => setCargando(false)} />}
      {editando && <EditarVencimientos vehiculo={editando} onClose={() => setEditando(null)} />}
    </section>
  );
}
