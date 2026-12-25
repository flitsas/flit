/** Formularios del PESV. Los responsables van por cargo, nunca por nombre de persona. */
import { useState, type FormEvent, type ReactNode } from "react";
import { ESTADOS_PASO, ESTADO_PASO_TEXTO, INDICADORES, MISIONALIDAD_TEXTO, ORIGEN_HALLAZGO_TEXTO, PASOS, TIPO_ACTIVIDAD_TEXTO, type EstadoPaso } from "@shared/pesv";
import { Modal, Notice } from "../../components/ui";
import { trpc } from "../../lib/trpc";

const hoy = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const entero = (texto: string) => { const limpio = texto.replace(/[^\d]/g, ""); return limpio ? Number(limpio) : null; };
const numero = (texto: string) => { const limpio = texto.replace(/\./g, "").replace(",", ".").replace(/[^\d.]/g, ""); return limpio ? Number(limpio) : null; };

/** Envoltorio común: modal, formulario, aviso de error y botones. Al guardar invalida el PESV y cierra. */
function Formulario({ titulo, lead, verbo, onClose, guardar, children }: { titulo: string; lead?: string; verbo: string; onClose: () => void; guardar: () => Promise<unknown>; children: ReactNode }) {
  const utils = trpc.useUtils();
  const [pendiente, setPendiente] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = async (event: FormEvent) => {
    event.preventDefault(); setError(null); setPendiente(true);
    try { await guardar(); await utils.pesv.invalidate(); onClose(); } catch (failure) { setError((failure as Error).message); } finally { setPendiente(false); }
  };
  return (
    <Modal title={titulo} lead={lead} onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        {children}
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={pendiente}>{pendiente ? "Guardando" : verbo}</button>
        </div>
      </form>
    </Modal>
  );
}
const Responsable = ({ value, onChange }: { value: string; onChange: (v: string) => void }) => (
  <label className="field"><span>Responsable (cargo)</span><input value={value} onChange={event => onChange(event.target.value)} maxLength={120} placeholder="Por ejemplo: jefe de flota" /><small>El cargo, no el nombre de la persona.</small></label>
);

export type ConfigPesv = { misionalidad: 1 | 2; conductores: number; colaboradores: number; contratistas: number; vehiculosPropios: number | null; vehiculosFlota: number; cargoLider: string | null };
export function Configurar({ actual, onClose }: { actual: ConfigPesv; onClose: () => void }) {
  const guardar = trpc.pesv.guardarConfig.useMutation();
  const [misionalidad, setMisionalidad] = useState<1 | 2>(actual.misionalidad);
  const [conductores, setConductores] = useState(String(actual.conductores));
  const [colaboradores, setColaboradores] = useState(String(actual.colaboradores));
  const [contratistas, setContratistas] = useState(String(actual.contratistas));
  const [vehiculos, setVehiculos] = useState(actual.vehiculosPropios === null ? "" : String(actual.vehiculosPropios));
  const [cargo, setCargo] = useState(actual.cargoLider ?? "");
  return (
    <Formulario titulo="Datos del PESV" lead="Con la misionalidad, los vehículos y los conductores el sistema define el nivel del PESV y los pasos que aplican." verbo="Guardar datos" onClose={onClose}
      guardar={() => guardar.mutateAsync({ misionalidad, conductores: entero(conductores) ?? 0, colaboradores: entero(colaboradores) ?? 0, contratistas: entero(contratistas) ?? 0, vehiculos: entero(vehiculos), cargoLider: cargo })}>
      <label className="field"><span>Misionalidad</span>
        <select value={misionalidad} onChange={event => setMisionalidad(Number(event.target.value) as 1 | 2)}>{([1, 2] as const).map(m => <option key={m} value={m}>{MISIONALIDAD_TEXTO[m]}</option>)}</select>
      </label>
      <div className="modal__pair">
        <label className="field"><span>Vehículos del PESV</span><input value={vehiculos} onChange={event => setVehiculos(event.target.value)} inputMode="numeric" placeholder={String(actual.vehiculosFlota)} /><small>Vacío: los {actual.vehiculosFlota.toLocaleString("es-CO")} de la flota en el inventario.</small></label>
        <label className="field"><span>Conductores</span><input value={conductores} onChange={event => setConductores(event.target.value)} inputMode="numeric" /></label>
      </div>
      <div className="modal__pair">
        <label className="field"><span>Colaboradores</span><input value={colaboradores} onChange={event => setColaboradores(event.target.value)} inputMode="numeric" /></label>
        <label className="field"><span>Contratistas</span><input value={contratistas} onChange={event => setContratistas(event.target.value)} inputMode="numeric" /></label>
      </div>
      <label className="field"><span>Cargo del líder del PESV</span><input value={cargo} onChange={event => setCargo(event.target.value)} maxLength={120} /></label>
    </Formulario>
  );
}

export type PasoEditable = { n: number; estado: EstadoPaso; evidencia: string | null; responsable: string | null; revisado: string | null };
export function ActualizarPaso({ anio, paso, onClose }: { anio: number; paso: PasoEditable; onClose: () => void }) {
  const guardar = trpc.pesv.guardarPaso.useMutation();
  const [estado, setEstado] = useState<EstadoPaso>(paso.estado);
  const [evidencia, setEvidencia] = useState(paso.evidencia ?? "");
  const [responsable, setResponsable] = useState(paso.responsable ?? "");
  const [revisado, setRevisado] = useState(paso.revisado ?? hoy());
  return (
    <Formulario titulo={`Paso ${paso.n}. ${PASOS[paso.n - 1].nombre}`} verbo="Guardar paso" onClose={onClose}
      guardar={() => guardar.mutateAsync({ anio, paso: paso.n, estado, evidencia, responsable, revisado: revisado || null })}>
      <label className="field"><span>Estado</span><select value={estado} onChange={event => setEstado(event.target.value as EstadoPaso)}>{ESTADOS_PASO.map(item => <option key={item} value={item}>{ESTADO_PASO_TEXTO[item]}</option>)}</select></label>
      <label className="field"><span>Evidencia</span><textarea value={evidencia} onChange={event => setEvidencia(event.target.value)} rows={4} maxLength={600} placeholder="Qué documento, acta o registro lo demuestra y dónde está" /></label>
      <div className="modal__pair">
        <Responsable value={responsable} onChange={setResponsable} />
        <label className="field"><span>Revisado el</span><input type="date" value={revisado} onChange={event => setRevisado(event.target.value)} max={hoy()} /></label>
      </div>
    </Formulario>
  );
}

export function ProgramarActividad({ anio, onClose }: { anio: number; onClose: () => void }) {
  const crear = trpc.pesv.crearActividad.useMutation();
  const [tipo, setTipo] = useState<keyof typeof TIPO_ACTIVIDAD_TEXTO>("general");
  const [paso, setPaso] = useState("");
  const [descripcion, setDescripcion] = useState("");
  const [responsable, setResponsable] = useState("");
  const [programada, setProgramada] = useState("");
  return (
    <Formulario titulo={`Programar actividad del plan ${anio}`} lead="Las de formación alimentan el indicador 11 y las de mantenimiento preventivo, el 10." verbo="Programar" onClose={onClose}
      guardar={() => crear.mutateAsync({ anio, tipo, paso: paso ? Number(paso) : null, descripcion, responsable, programada })}>
      <label className="field"><span>Actividad</span><textarea value={descripcion} onChange={event => setDescripcion(event.target.value)} rows={2} maxLength={300} required /></label>
      <div className="modal__pair">
        <label className="field"><span>Tipo</span><select value={tipo} onChange={event => setTipo(event.target.value as keyof typeof TIPO_ACTIVIDAD_TEXTO)}>{Object.entries(TIPO_ACTIVIDAD_TEXTO).map(([clave, texto]) => <option key={clave} value={clave}>{texto}</option>)}</select></label>
        <label className="field"><span>Paso del PESV</span><select value={paso} onChange={event => setPaso(event.target.value)}><option value="">Ninguno en particular</option>{PASOS.map(item => <option key={item.n} value={item.n}>{item.n}. {item.nombre}</option>)}</select></label>
      </div>
      <div className="modal__pair">
        <Responsable value={responsable} onChange={setResponsable} />
        <label className="field"><span>Fecha programada</span><input type="date" value={programada} onChange={event => setProgramada(event.target.value)} min={`${anio}-01-01`} max={`${anio}-12-31`} required /></label>
      </div>
    </Formulario>
  );
}

export function RegistrarHallazgo({ anio, onClose }: { anio: number; onClose: () => void }) {
  const crear = trpc.pesv.crearHallazgo.useMutation();
  const [origen, setOrigen] = useState<keyof typeof ORIGEN_HALLAZGO_TEXTO>("auditoria");
  const [descripcion, setDescripcion] = useState("");
  const [accion, setAccion] = useState("");
  const [responsable, setResponsable] = useState("");
  const [vence, setVence] = useState("");
  return (
    <Formulario titulo="Registrar hallazgo" lead="Una no conformidad o una oportunidad de mejora, con la acción que la resuelve. Las de auditoría alimentan el indicador 13." verbo="Registrar hallazgo" onClose={onClose}
      guardar={() => crear.mutateAsync({ anio, origen, descripcion, accion, responsable, vence: vence || null })}>
      <label className="field"><span>Origen</span><select value={origen} onChange={event => setOrigen(event.target.value as keyof typeof ORIGEN_HALLAZGO_TEXTO)}>{Object.entries(ORIGEN_HALLAZGO_TEXTO).map(([clave, texto]) => <option key={clave} value={clave}>{texto}</option>)}</select></label>
      <label className="field"><span>Hallazgo</span><textarea value={descripcion} onChange={event => setDescripcion(event.target.value)} rows={2} maxLength={400} required /></label>
      <label className="field"><span>Acción preventiva o correctiva</span><textarea value={accion} onChange={event => setAccion(event.target.value)} rows={2} maxLength={400} /></label>
      <div className="modal__pair">
        <Responsable value={responsable} onChange={setResponsable} />
        <label className="field"><span>Fecha límite</span><input type="date" value={vence} onChange={event => setVence(event.target.value)} /></label>
      </div>
    </Formulario>
  );
}

const PERIODOS: { valor: string; texto: string }[] = [
  { valor: "A", texto: "Todo el año" }, ...[1, 2, 3, 4].map(t => ({ valor: `T${t}`, texto: `Trimestre ${t}` })),
  ...["Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio", "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre"].map((mes, i) => ({ valor: `M${String(i + 1).padStart(2, "0")}`, texto: mes })),
];
export function RegistrarMedicion({ anio, indicador, onClose }: { anio: number; indicador: number; onClose: () => void }) {
  const guardar = trpc.pesv.guardarMedicion.useMutation();
  const ind = INDICADORES[indicador - 1];
  const [periodo, setPeriodo] = useState(ind.frecuencia === "mensual" ? "M01" : ind.frecuencia === "anual" ? "A" : "T1");
  const [numerador, setNumerador] = useState("");
  const [denominador, setDenominador] = useState("");
  const [nota, setNota] = useState("");
  const porcentaje = ind.unidad === "%";
  return (
    <Formulario titulo={`Indicador ${ind.n}. ${ind.nombre}`} lead={`Fórmula: ${ind.formula}.`} verbo="Guardar medición" onClose={onClose}
      guardar={() => guardar.mutateAsync({ anio, indicador, periodo, numerador: numero(numerador) ?? 0, denominador: porcentaje ? numero(denominador) : null, nota })}>
      <label className="field"><span>Periodo</span><select value={periodo} onChange={event => setPeriodo(event.target.value)}>{PERIODOS.map(item => <option key={item.valor} value={item.valor}>{item.texto}</option>)}</select></label>
      <div className="modal__pair">
        <label className="field"><span>{porcentaje ? "Numerador" : "Valor"}</span><input value={numerador} onChange={event => setNumerador(event.target.value)} inputMode="decimal" required /></label>
        {porcentaje && <label className="field"><span>Denominador</span><input value={denominador} onChange={event => setDenominador(event.target.value)} inputMode="decimal" required /></label>}
      </div>
      <label className="field"><span>Nota</span><textarea value={nota} onChange={event => setNota(event.target.value)} rows={2} maxLength={300} placeholder="De dónde sale el dato" /></label>
    </Formulario>
  );
}
