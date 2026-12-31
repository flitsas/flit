import { useState, type FormEvent } from "react";
import { estadoVencimiento, textoVencimiento, vencimientosDeTabla, type VencimientosLeidos } from "@shared/vencimientos";
import { Modal, Notice } from "../../components/ui";
import { tablaDeArchivo } from "../../lib/tablaDeArchivo";
import { cuenta, formatNumber, formatPlainDay, trpc } from "../../lib/trpc";

export type Doc = "" | "vencidos" | "por_vencer" | "sin_dato" | "otro_propietario";

/** Una fecha de vencimiento con su estado: la fecha arriba y cuánto falta o hace cuánto venció debajo. */
export function Vence({ fecha, hoy }: { fecha: string | null; hoy: string }) {
  const estado = estadoVencimiento(fecha, hoy);
  if (estado.clave === "sin_dato") return <span className="table__none">Sin dato</span>;
  return <span className={`due due--${estado.clave}`}><strong>{formatPlainDay(fecha)}</strong><small>{textoVencimiento(estado)}</small></span>;
}

/** Filtros de la vista de vehículos por el estado de sus documentos. Cada uno dice cuántos hay y filtra al tocarlo. */
export function FiltrosDocumentos({ doc, onPick }: { doc: Doc; onPick: (doc: Doc) => void }) {
  const resumen = trpc.vencimientos.resumen.useQuery(undefined, { refetchInterval: 120_000 });
  if (!resumen.data) return null;
  const r = resumen.data;
  const chips: { clave: Exclude<Doc, "">; titulo: string; n: number; alerta?: boolean }[] = [
    { clave: "vencidos", titulo: "Con un documento vencido", n: r.vencidos, alerta: true },
    { clave: "por_vencer", titulo: `Vencen en ${r.avisoDias} días o menos`, n: r.porVencer },
    { clave: "otro_propietario", titulo: "Ya no figuran a nombre de la empresa", n: r.otroPropietario },
    { clave: "sin_dato", titulo: "Sin datos de vencimiento", n: r.sinDato },
  ];
  return (
    <div className="docfilters">
      <div className="quick" role="group" aria-label="Filtrar por documentos del vehículo">
        {chips.filter(item => item.n > 0 || doc === item.clave).map(item => (
          <button key={item.clave} type="button" className={`filter${item.alerta && item.n > 0 ? " filter--alert" : ""}`} aria-pressed={doc === item.clave} onClick={() => onPick(doc === item.clave ? "" : item.clave)}>
            {item.titulo} <b>{formatNumber(item.n)}</b>
          </button>
        ))}
      </div>
      <p className="docfilters__note">
        {r.verificados > 0
          ? `${formatNumber(r.verificados)} de ${formatNumber(r.total)} ${r.total === 1 ? "vehículo ya fue consultado" : "vehículos ya fueron consultados"}${r.verificados < r.total ? "; los demás se consultan en los próximos días" : ""}.${r.sinDato > 0 ? ` ${r.sinDato === 1 ? "1 no tiene" : `${formatNumber(r.sinDato)} no tienen`} fecha de vencimiento registrada: puedes cargarla desde un archivo.` : ""}`
          : "La plataforma verifica los documentos de la flota de forma progresiva. También puedes cargarlos desde un archivo."}
      </p>
    </div>
  );
}

/** Carga los vencimientos desde un archivo de la empresa: se lee en el navegador, se muestra qué se encontró y se confirma. */
export function CargarVencimientos({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState<(VencimientosLeidos & { nombre: string }) | null>(null);
  const [agregar, setAgregar] = useState(false);
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const cargar = trpc.vencimientos.cargar.useMutation();
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null); setLeido(null);
    try {
      const resultado = vencimientosDeTabla(await tablaDeArchivo(file));
      if (resultado.filas.length === 0) throw new Error("No se encontraron placas con fechas de vencimiento en el archivo.");
      setLeido({ nombre: file.name, ...resultado });
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setNotice(null); setPendiente(true);
    let actualizados = 0, agregados = 0, fuera = 0;
    try {
      for (let i = 0; i < leido.filas.length; i += 2000) {
        const result = await cargar.mutateAsync({ filas: leido.filas.slice(i, i + 2000), agregar });
        actualizados += result.actualizados; agregados += result.agregados; fuera += result.fuera;
      }
      await Promise.all([utils.flota.invalidate(), utils.vencimientos.invalidate(), utils.tareas.invalidate()]);
      setLeido(null);
      setNotice({ tone: "ok", text: `${actualizados === 1 ? "Se actualizó 1 vehículo" : `Se actualizaron ${formatNumber(actualizados)} vehículos`}${agregados ? `, ${cuenta(agregados, "nuevo", "nuevos")} en la flota` : ""}.${fuera ? ` ${fuera === 1 ? "1 placa del archivo no está en la flota y no se cargó." : `${formatNumber(fuera)} placas del archivo no están en la flota y no se cargaron.`}` : ""}` });
    } catch (failure) {
      await utils.flota.invalidate();
      setNotice({ tone: "error", text: `${(failure as Error).message}${actualizados ? ` Alcanzaron a actualizarse ${formatNumber(actualizados)} vehículos.` : ""}` });
    } finally { setPendiente(false); }
  };
  const conSoat = leido?.filas.filter(item => item.soat).length ?? 0, conRtm = leido?.filas.filter(item => item.rtm).length ?? 0;
  return (
    <Modal title="Cargar vencimientos" lead="Sube un archivo de Excel o CSV con la placa y las fechas de vencimiento del seguro obligatorio y de la revisión técnico-mecánica. Una fecha vacía no borra la que ya estaba." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>El archivo se lee en tu equipo; a la plataforma solo viajan las placas y las fechas.</small>
        </label>
        {leido && (
          <dl className="facts">
            <div><dt>Vehículos en el archivo</dt><dd>{formatNumber(leido.filas.length)}</dd></div>
            <div><dt>Seguro obligatorio</dt><dd>{formatNumber(conSoat)}<small>{leido.columnas.soat ? `Tomado de: ${leido.columnas.soat}` : "No se encontró la columna"}</small></dd></div>
            <div><dt>Técnico-mecánica</dt><dd>{formatNumber(conRtm)}<small>{leido.columnas.rtm ? `Tomado de: ${leido.columnas.rtm}` : "No se encontró la columna"}</small></dd></div>
            {leido.sinFecha > 0 && <div><dt>Sin ninguna fecha</dt><dd>{formatNumber(leido.sinFecha)}<small>No se cargan</small></dd></div>}
            {leido.fechasInvalidas > 0 && <div><dt>Fechas que no existen</dt><dd>{formatNumber(leido.fechasInvalidas)}<small>Por ejemplo, un 31 de febrero: esa fecha no se carga y queda la que ya estaba</small></dd></div>}
            {leido.repetidas > 0 && <div><dt>Placas repetidas</dt><dd>{formatNumber(leido.repetidas)}<small>Vienen en más de una fila: se toma la última fecha de cada documento</small></dd></div>}
          </dl>
        )}
        {leido && (
          <label className="check">
            <input type="checkbox" checked={agregar} onChange={event => setAgregar(event.target.checked)} />
            <span>Agregar a la flota las placas del archivo que aún no estén</span>
          </label>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente || !leido}>{pendiente ? "Cargando" : leido ? `Cargar ${cuenta(leido.filas.length, "vehículo", "vehículos")}` : "Cargar"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Corrige a mano las dos fechas de un vehículo. Dejar una vacía la borra. */
export function EditarVencimientos({ vehiculo, onClose }: { vehiculo: { id: number; placa: string; soat: string | null; rtm: string | null }; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [soat, setSoat] = useState(vehiculo.soat ?? "");
  const [rtm, setRtm] = useState(vehiculo.rtm ?? "");
  const [error, setError] = useState("");
  const guardar = trpc.vencimientos.editar.useMutation({
    onSuccess: async () => { await Promise.all([utils.flota.invalidate(), utils.vencimientos.invalidate(), utils.tareas.invalidate()]); onClose(); },
    onError: failure => setError(failure.message),
  });
  return (
    <Modal title={`Documentos de ${vehiculo.placa}`} lead="Fechas de vencimiento del seguro obligatorio y de la revisión técnico-mecánica." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setError(""); guardar.mutate({ id: vehiculo.id, soat: soat || null, rtm: rtm || null }); }}>
        <div className="modal__pair">
          <label className="field"><span>Vence el seguro obligatorio</span><input type="date" value={soat} onChange={event => setSoat(event.target.value)} min="2000-01-01" max="2100-12-31" /></label>
          <label className="field"><span>Vence la técnico-mecánica</span><input type="date" value={rtm} onChange={event => setRtm(event.target.value)} min="2000-01-01" max="2100-12-31" /></label>
        </div>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar"}</button>
        </div>
      </form>
    </Modal>
  );
}
