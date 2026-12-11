import { useState, type CSSProperties, type FormEvent } from "react";
import { Search } from "lucide-react";
import { Link, useLocation, useSearch } from "wouter";
import { conductoresDeTabla } from "@shared/conductores";
import { Confirmar, Modal, Notice } from "../components/ui";
import { tablaDeArchivo } from "../lib/tablaDeArchivo";
import { cuenta, formatMoney, formatNumber, formatPlainDay, trpc, usePuedeGestionar } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

type Ver = "todos" | "con_pendientes" | "vencida" | "por_vencer";
const LICENCIA: Record<string, string> = { vencida: "Licencia vencida", por_vencer: "Licencia por vencer", vigente: "Licencia vigente", sin_dato: "Sin dato de licencia" };

/** Carga desde un archivo de la empresa: se lee en el navegador y solo viajan placa, código, fechas y licencia. */
function CargarConductores({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState<ReturnType<typeof conductoresDeTabla> | null>(null);
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const cargar = trpc.conductores.cargar.useMutation();
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null); setLeido(null);
    try {
      const resultado = conductoresDeTabla(await tablaDeArchivo(file));
      if (!resultado.conTitulos || !resultado.columnas.conductor) throw new Error("El archivo debe tener una fila de títulos con la placa y el código interno del conductor (por ejemplo «Placa» y «Código conductor»). Sin ella la plataforma no adivina columnas, para no tomar un nombre o una cédula.");
      if (resultado.asignaciones.length + resultado.licencias.length === 0) throw new Error(resultado.descartadas ? `La columna «${resultado.columnas.conductor}» trae nombres o documentos, no códigos internos: no se carga nada. Usa el código que la empresa le da a cada conductor.` : resultado.finAntes ? `En ${cuenta(resultado.finAntes, "fila", "filas")} la fecha de fin es anterior a la de inicio, y no hay otras filas para cargar.` : "No se encontraron filas con placa, código del conductor y fecha de inicio.");
      setLeido(resultado);
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setNotice(null); setPendiente(true);
    let asignaciones = 0, nuevos = 0;
    try {
      const vueltas = Math.max(Math.ceil(leido.asignaciones.length / 2000), Math.ceil(leido.licencias.length / 2000), 1);
      for (let i = 0; i < vueltas; i += 1) {
        const result = await cargar.mutateAsync({ asignaciones: leido.asignaciones.slice(i * 2000, (i + 1) * 2000), licencias: leido.licencias.slice(i * 2000, (i + 1) * 2000) as never });
        asignaciones += result.asignaciones; nuevos += result.conductoresNuevos;
      }
      await utils.conductores.invalidate();
      setLeido(null);
      setNotice({ tone: "ok", text: `Se cargaron ${cuenta(asignaciones, "asignación", "asignaciones")}; ${cuenta(nuevos, "conductor nuevo", "conductores nuevos")}.` });
    } catch (failure) {
      await utils.conductores.invalidate();
      setNotice({ tone: "error", text: (failure as Error).message });
    } finally { setPendiente(false); }
  };
  return (
    <Modal title="Cargar conductores" lead="Sube un archivo de Excel o CSV con la placa, el código interno del conductor y las fechas en que tuvo el vehículo. Si trae la categoría y el vencimiento de la licencia, también se cargan." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>El archivo se lee en tu equipo. A la plataforma solo viajan la placa, el código del conductor, las fechas y la licencia: los nombres y documentos no salen de tu equipo.</small>
        </label>
        {leido && (
          <dl className="facts">
            <div><dt>Asignaciones</dt><dd>{formatNumber(leido.asignaciones.length)}<small>{leido.columnas.desde ? `Inicio: ${leido.columnas.desde}` : "Sin columna de inicio"}{leido.columnas.hasta ? `. Fin: ${leido.columnas.hasta}` : ""}</small></dd></div>
            <div><dt>Código del conductor</dt><dd>{leido.asignaciones[0]?.conductor ?? leido.licencias[0]?.conductor}<small>Tomado de: {leido.columnas.conductor}</small></dd></div>
            <div><dt>Licencias</dt><dd>{formatNumber(leido.licencias.length)}<small>{leido.columnas.licencia ? `Vencimiento: ${leido.columnas.licencia}` : "Sin columna de vencimiento"}</small></dd></div>
            {leido.descartadas > 0 && <div><dt>No se cargan</dt><dd>{formatNumber(leido.descartadas)}<small>Traen un nombre o un documento en vez del código</small></dd></div>}
            {leido.incompletas > 0 && <div><dt>Filas incompletas</dt><dd>{formatNumber(leido.incompletas)}<small>Sin placa válida o sin fecha de inicio: no se cargan</small></dd></div>}
            {leido.finAntes > 0 && <div><dt>Fechas que no cuadran</dt><dd>{formatNumber(leido.finAntes)}<small>La fecha de fin es anterior a la de inicio: no se cargan</small></dd></div>}
          </dl>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente || !leido}>{pendiente ? "Cargando" : "Cargar"}</button>
        </div>
      </form>
    </Modal>
  );
}

function ComparendosDe({ codigo }: { codigo: string }) {
  const lista = trpc.conductores.comparendos.useQuery({ codigo });
  if (!lista.data) return <p className="table__none" role="status">Cargando</p>;
  if (lista.data.length === 0) return <p className="table__none">Sin comparendos atribuidos.</p>;
  return (
    <ul className="conductor__comparendos">
      {lista.data.map(item => (
        <li key={item.numero}>
          <Link href={`/flota/comparendo/${encodeURIComponent(item.numero)}`} className="mono">{item.numero}</Link>
          <span>{item.codigo ?? "Sin código"} · {item.fecha ? formatPlainDay(item.fecha) : "sin fecha"} · Placa {item.placa}{item.electronico ? " · Cámara" : ""}</span>
          <strong>{item.figura ? formatMoney(item.valor) ?? "Pendiente" : "Ya no está pendiente"}</strong>
        </li>
      ))}
    </ul>
  );
}

const TIPOS: { v: "CC" | "CE" | "PA" | "PT" | "NIT"; t: string }[] = [
  { v: "CC", t: "Cédula de ciudadanía" }, { v: "CE", t: "Cédula de extranjería" }, { v: "PA", t: "Pasaporte" }, { v: "PT", t: "Permiso por protección temporal" }, { v: "NIT", t: "NIT" },
];

/**
 * Datos del tenedor del vehículo (persona que lo tiene en leasing), solo para conocer el impuesto de los vehículos que
 * facturan al tenedor. Es dato personal de un tercero: se guarda cifrado y minimizado, con la instrucción del banco.
 */
function TenedorModal({ codigo, cargado, onClose }: { codigo: string; cargado: boolean; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [tipo, setTipo] = useState<"CC" | "CE" | "PA" | "PT" | "NIT">("CC");
  const [documento, setDocumento] = useState("");
  const [nombre, setNombre] = useState("");
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const guardar = trpc.conductores.tenedor.useMutation({
    onSuccess: async result => { await utils.conductores.invalidate(); setNotice({ tone: "ok", text: result.tenedor ? `Tenedor guardado (documento ${result.tenedor.documento}).` : "Se quitó el tenedor." }); if (!result.tenedor) onClose(); },
    onError: failure => setNotice({ tone: "error", text: failure.message }),
  });
  return (
    <Modal title={`Tenedor del conductor ${codigo}`} lead="Se usa solo para conocer el impuesto de los vehículos que se facturan a nombre del tenedor. Se guarda cifrado. Se guarda con la autorización del banco sobre los datos de sus clientes." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setNotice(null); guardar.mutate({ codigo, tipo, documento: documento.replace(/[.\s-]/g, ""), nombre: nombre.trim() }); }}>
        <label className="field"><span>Tipo de documento</span>
          <select value={tipo} onChange={event => setTipo(event.target.value as typeof tipo)}>{TIPOS.map(item => <option key={item.v} value={item.v}>{item.t}</option>)}</select>
        </label>
        <label className="field"><span>Número de documento</span><input value={documento} onChange={event => setDocumento(event.target.value)} maxLength={30} autoComplete="off" required /><small>Puedes escribirlo con o sin puntos.</small></label>
        <label className="field"><span>Nombre del tenedor</span><input value={nombre} onChange={event => setNombre(event.target.value)} maxLength={120} autoComplete="off" required /></label>
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          {cargado && <Confirmar peligro pregunta="¿Quitar los datos del tenedor?" si="Quitar" disabled={guardar.isPending} onConfirm={() => { setNotice(null); guardar.mutate({ codigo, tipo: null, documento: null, nombre: null }); }}>Quitar</Confirmar>}
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar"}</button>
        </div>
        <p className="modal__note">Dato personal de un tercero (Ley 1581). La plataforma solo guarda tipo, número y nombre, cifrados, y registra cada cambio.</p>
      </form>
    </Modal>
  );
}

export function Conductores() {
  const search = new URLSearchParams(useSearch());
  const [, navigate] = useLocation();
  const ver = (["todos", "con_pendientes", "vencida", "por_vencer"] as const).find(item => item === search.get("ver")) ?? "todos";
  const [q, setQ] = useState("");
  const [pagina, setPagina] = useState(1);
  const [abierto, setAbierto] = useState<string | null>(null);
  const [tenedor, setTenedor] = useState<{ codigo: string; cargado: boolean } | null>(null);
  const [cargando, setCargando] = useState(false);
  const [error, setError] = useState("");
  const puede = usePuedeGestionar();
  const utils = trpc.useUtils();
  const resumen = trpc.conductores.resumen.useQuery();
  const lista = trpc.conductores.lista.useQuery({ ver, q, pagina }, { placeholderData: previous => previous });
  const quitando = useEnCurso((v: { codigo: string }) => v.codigo);
  const quitar = trpc.conductores.quitar.useMutation({ onMutate: quitando.empezar, onSettled: quitando.terminar, onSuccess: () => utils.conductores.invalidate(), onError: failure => setError(failure.message) });
  const ir = (clave: Ver) => { setPagina(1); navigate(clave === "todos" ? "/conductores" : `/conductores?ver=${clave}`); };
  const r = resumen.data;
  const filtros: { clave: Ver; titulo: string; cifra: number | undefined; nota: string }[] = [
    { clave: "todos", titulo: "Conductores", cifra: r?.conductores, nota: r ? `${formatNumber(r.asignados)} vehículos asignados hoy` : "" },
    { clave: "con_pendientes", titulo: "Comparendos atribuidos", cifra: r?.atribuidosPendientes, nota: !r ? "" : r.conductores === 0 ? "Se atribuyen al cargar los conductores y sus vehículos" : r.sinConductor > 0 ? `pendientes; ${cuenta(r.sinConductor, "comparendo de un vehículo con asignaciones no tiene", "comparendos de vehículos con asignaciones no tienen")} conductor en su fecha` : "pendientes" },
    { clave: "vencida", titulo: "Licencias vencidas", cifra: r?.vencidas, nota: "No deberían conducir" },
    { clave: "por_vencer", titulo: "Por vencer", cifra: r?.porVencer, nota: "En los próximos 30 días" },
  ];
  const pages = lista.data ? Math.max(1, Math.ceil(lista.data.total / lista.data.porPagina)) : 1;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/conductores.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Flota</p>
          <h1>Conductores</h1>
        </div>
        <div className="admin__actions">
          <Link href="/cambio-de-infractor" className="button button--ghost">Cambio de infractor</Link>
          {puede && <button className="button button--primary" type="button" onClick={() => setCargando(true)}>Cargar conductores</button>}
        </div>
        <p className="admin__count">Cada comparendo se atribuye al conductor que tenía el vehículo el día de la infracción. Los conductores se identifican con el código interno de la empresa, sin sus nombres ni documentos. La única excepción es el tenedor del vehículo: su tipo, número de documento y nombre se guardan cifrados, con la autorización del banco, solo para consultar el impuesto que se le factura.</p>
      </div>

      <div className="kpis" role="tablist" aria-label="Qué ver de los conductores">
        {filtros.map(item => (
          <button key={item.clave} type="button" role="tab" aria-selected={ver === item.clave} className={`kpi kpi--tab${ver === item.clave ? " is-on" : ""}`} onClick={() => ir(item.clave)}>
            <span className="kpi__label">{item.titulo}</span>
            <strong className="kpi__value">{item.cifra === undefined ? "Cargando" : formatNumber(item.cifra)}</strong>
            <span className="kpi__note">{item.nota}</span>
          </button>
        ))}
      </div>

      <div className="table-card" role="tabpanel">
        <div className="toolbar">
          <label className="toolbar__search">
            <Search size={18} aria-hidden="true" />
            <input type="search" value={q} onChange={event => { setQ(event.target.value); setPagina(1); }} placeholder="Código o placa" aria-label="Buscar por código del conductor o placa" maxLength={20} />
          </label>
        </div>
        {error && <Notice tone="error">{error}</Notice>}
        {!lista.data ? (
          <p className="table-card__empty" role="status">Cargando conductores</p>
        ) : lista.data.filas.length === 0 ? (
          <p className="table-card__empty">{r && r.conductores === 0 ? "Aún no hay conductores cargados. Carga el archivo de asignaciones con el botón de arriba." : "Ningún conductor coincide con este filtro."}</p>
        ) : (
          <ul className="approvals approvals--wide">
            {lista.data.filas.map(item => (
              <li key={item.codigo}>
                <div className="approvals__main">
                  <strong className="mono">{item.codigo}</strong>
                  <span>{LICENCIA[item.estado]}{item.vence ? ` (${formatPlainDay(item.vence)})` : ""}{item.categoria ? ` · Categoría ${item.categoria}` : ""}</span>
                  <small>{item.placas.length ? `Hoy tiene ${item.placas.join(", ")}` : "Sin vehículo asignado hoy"}{item.infraccion ? ` · Infracción más frecuente: ${item.infraccion}` : ""}{item.ultimo ? ` · Último comparendo: ${formatPlainDay(item.ultimo)}` : ""}</small>
                </div>
                <p className="approvals__figure">
                  <strong>{item.pendientes ? formatMoney(item.valor) : "Sin pendientes"}</strong>
                  <span>{cuenta(item.pendientes, "pendiente", "pendientes")} de {cuenta(item.total, "comparendo", "comparendos")}{item.camara ? `; ${formatNumber(item.camara)} de cámara` : ""}</span>
                </p>
                <div className="approvals__actions">
                  {item.total > 0 && <button className="button button--ghost button--small" type="button" aria-expanded={abierto === item.codigo} onClick={() => setAbierto(abierto === item.codigo ? null : item.codigo)}>{abierto === item.codigo ? "Ocultar comparendos" : "Ver comparendos"}</button>}
                  {puede && <button className="button button--ghost button--small" type="button" onClick={() => setTenedor({ codigo: item.codigo, cargado: item.tieneTenedor })}>{item.tieneTenedor ? "Tenedor cargado" : "Datos del tenedor"}</button>}
                  {puede && <Confirmar peligro pregunta={item.total ? "Sus comparendos quedan sin conductor. ¿Quitarlo?" : "¿Quitar este conductor?"} si="Quitar" disabled={quitando.esta(item.codigo)} onConfirm={() => { setError(""); quitar.mutate({ codigo: item.codigo }); }}>Quitar</Confirmar>}
                </div>
                {abierto === item.codigo && <div className="conductor__detalle"><ComparendosDe codigo={item.codigo} /></div>}
              </li>
            ))}
          </ul>
        )}
      </div>
      {pages > 1 && (
        <nav className="pager" aria-label="Páginas de conductores">
          <button className="button button--ghost button--small" type="button" disabled={pagina <= 1} onClick={() => setPagina(pagina - 1)}>Anterior</button>
          <span>Página {pagina} de {formatNumber(pages)}</span>
          <button className="button button--ghost button--small" type="button" disabled={pagina >= pages} onClick={() => setPagina(pagina + 1)}>Siguiente</button>
        </nav>
      )}
      {cargando && <CargarConductores onClose={() => setCargando(false)} />}
      {tenedor && <TenedorModal codigo={tenedor.codigo} cargado={tenedor.cargado} onClose={() => setTenedor(null)} />}
    </section>
  );
}
