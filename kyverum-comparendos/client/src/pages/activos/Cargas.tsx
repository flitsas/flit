/**
 * Carga por archivo de los datos del activo, los siniestros de la aseguradora y los mantenimientos del taller. El
 * archivo se lee en el navegador, se muestra qué se encontró y se confirma; las filas viajan por tandas.
 */
import { useState, type FormEvent } from "react";
import { activosDeTabla, mantenimientosDeTabla, siniestrosDeTabla, ORIGEN_SINIESTRO_TEXTO } from "@shared/activos";
import { Modal, Notice } from "../../components/ui";
import { tablaDeArchivo } from "../../lib/tablaDeArchivo";
import { cuenta, formatNumber, trpc } from "../../lib/trpc";

export type Carga = "datos" | "siniestros" | "mantenimientos";
const TEXTOS: Record<Carga, { titulo: string; lead: string; columnas: string }> = {
  datos: { titulo: "Cargar datos de los vehículos", lead: "Un archivo con la placa y lo que tengas del activo. Lo que no venga en el archivo no se borra.", columnas: "Placa, marca, línea, VIN o chasis, fecha de entrega, valor y kilometraje." },
  siniestros: { titulo: "Cargar siniestros", lead: "El archivo que entrega la aseguradora o el locatario. Un siniestro ya cargado (misma placa, fecha y tipo) no se repite.", columnas: "Placa, fecha, tipo o amparo, heridos, fallecidos, ciudad, valor, valor pagado y estado. Si el archivo trae nombres o documentos de personas, se ignoran." },
  mantenimientos: { titulo: "Cargar mantenimientos", lead: "El archivo del taller o del locatario. Una fila ya cargada no se duplica y su kilometraje alimenta el odómetro.", columnas: "Placa, fecha, tipo (preventivo o correctivo) o trabajo realizado, kilometraje, taller y valor." },
};
type Leido =
  | { tipo: "datos"; filas: ReturnType<typeof activosDeTabla>["filas"]; avisos: string[] }
  | { tipo: "siniestros"; filas: ReturnType<typeof siniestrosDeTabla>["filas"]; avisos: string[] }
  | { tipo: "mantenimientos"; filas: ReturnType<typeof mantenimientosDeTabla>["filas"]; avisos: string[] };

function leer(tipo: Carga, tabla: string[][]): Leido {
  const avisos: string[] = [];
  const incompletas = (n: number) => { if (n) avisos.push(`${cuenta(n, "fila no tiene", "filas no tienen")} placa o fecha válida y no se carga${n === 1 ? "" : "n"}.`); };
  if (tipo === "datos") {
    const r = activosDeTabla(tabla);
    incompletas(r.incompletas);
    if (r.vinInvalidos) avisos.push(`${cuenta(r.vinInvalidos, "VIN no tiene", "VIN no tienen")} 17 caracteres válidos y se deja${r.vinInvalidos === 1 ? "" : "n"} sin cargar.`);
    return { tipo, filas: r.filas, avisos };
  }
  if (tipo === "siniestros") {
    const r = siniestrosDeTabla(tabla);
    incompletas(r.incompletas);
    if (r.sinTipo) avisos.push(`${cuenta(r.sinTipo, "fila no dice", "filas no dicen")} qué tipo de siniestro fue y no se carga${r.sinTipo === 1 ? "" : "n"}.`);
    return { tipo, filas: r.filas, avisos };
  }
  const r = mantenimientosDeTabla(tabla);
  incompletas(r.incompletas);
  if (r.sinTipo) avisos.push(`${cuenta(r.sinTipo, "fila no dice", "filas no dicen")} si fue preventivo o correctivo y no se carga${r.sinTipo === 1 ? "" : "n"}.`);
  return { tipo, filas: r.filas, avisos };
}

export function CargarArchivo({ tipo, onClose }: { tipo: Carga; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState<(Leido & { nombre: string }) | null>(null);
  const [origen, setOrigen] = useState<keyof typeof ORIGEN_SINIESTRO_TEXTO>("aseguradora");
  const [pendiente, setPendiente] = useState(false);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const datos = trpc.activos.cargarDatos.useMutation();
  const siniestros = trpc.hojaVida.cargarSiniestros.useMutation();
  const mantenimientos = trpc.hojaVida.cargarMantenimientos.useMutation();
  const textos = TEXTOS[tipo];
  const abrir = async (file: File | undefined) => {
    if (!file) return;
    setAviso(null); setLeido(null);
    try {
      const resultado = leer(tipo, await tablaDeArchivo(file));
      if (resultado.filas.length === 0) throw new Error(`No se encontraron filas para cargar en el archivo. ${resultado.avisos.join(" ")} Revisa que tenga una fila de títulos con la placa.`);
      setLeido({ ...resultado, nombre: file.name });
    } catch (failure) { setAviso({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setAviso(null); setPendiente(true);
    let hechos = 0, repetidos = 0, fuera = 0;
    try {
      for (let i = 0; i < leido.filas.length; i += 2000) {
        if (leido.tipo === "datos") { const r = await datos.mutateAsync({ filas: leido.filas.slice(i, i + 2000) }); hechos += r.actualizados; fuera += r.fuera; }
        else if (leido.tipo === "siniestros") { const r = await siniestros.mutateAsync({ filas: leido.filas.slice(i, i + 2000), origen }); hechos += r.nuevos; repetidos += r.yaEstaban; fuera += r.fueraDeFlota; }
        else { const r = await mantenimientos.mutateAsync({ filas: leido.filas.slice(i, i + 2000) }); hechos += r.nuevos; repetidos += r.yaEstaban; fuera += r.fueraDeFlota; }
      }
      await Promise.all([utils.activos.invalidate(), utils.hojaVida.invalidate()]);
      setLeido(null);
      const que = tipo === "datos" ? cuenta(hechos, "vehículo actualizado", "vehículos actualizados") : cuenta(hechos, tipo === "siniestros" ? "siniestro nuevo" : "mantenimiento nuevo", tipo === "siniestros" ? "siniestros nuevos" : "mantenimientos nuevos");
      setAviso({ tone: "ok", text: `${que}.${repetidos ? ` ${cuenta(repetidos, "ya estaba cargado", "ya estaban cargados")}.` : ""}${fuera ? ` ${cuenta(fuera, "fila es", "filas son")} de placas que no están en la flota y no se cargaron.` : ""}` });
    } catch (failure) {
      setAviso({ tone: "error", text: `${(failure as Error).message}${hechos ? ` Alcanzaron a cargarse ${formatNumber(hechos)}.` : ""} Revisa el archivo y vuelve a cargarlo: lo ya cargado no se duplica.` });
    } finally { setPendiente(false); }
  };
  return (
    <Modal title={textos.titulo} lead={textos.lead} onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo de Excel o CSV</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void abrir(event.target.files?.[0])} />
          <small>{textos.columnas} Las columnas se reconocen por su título. El archivo se lee en tu equipo.</small>
        </label>
        {tipo === "siniestros" && (
          <label className="field"><span>Quién entrega el archivo</span>
            <select value={origen} onChange={event => setOrigen(event.target.value as keyof typeof ORIGEN_SINIESTRO_TEXTO)}>{Object.entries(ORIGEN_SINIESTRO_TEXTO).map(([clave, texto]) => <option key={clave} value={clave}>{texto}</option>)}</select>
          </label>
        )}
        {leido && (
          <div className="notice notice--ok" role="status">
            <strong>{leido.nombre}</strong>: {cuenta(leido.filas.length, "fila lista para cargar", "filas listas para cargar")}.
            {leido.avisos.map(texto => <span key={texto} className="table__note">{texto}</span>)}
          </div>
        )}
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={!leido || pendiente}>{pendiente ? "Cargando" : "Cargar"}</button>
        </div>
      </form>
    </Modal>
  );
}
