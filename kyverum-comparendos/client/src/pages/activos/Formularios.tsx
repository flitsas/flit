/**
 * Formularios del control del activo: datos del activo, conciliación, siniestro, mantenimiento y lectura del odómetro.
 * Todos usan el modal compartido. No piden ni guardan personas: el conductor va por su código interno.
 */
import { useState, type FormEvent } from "react";
import { ESTADOS_ACTIVO, ESTADO_ACTIVO_TEXTO, ORIGEN_SINIESTRO_TEXTO, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO, TIPOS_SINIESTRO, type EstadoActivo, type TipoSiniestro } from "@shared/activos";
import { Modal, Notice } from "../../components/ui";
import { trpc } from "../../lib/trpc";

const hoy = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
/** «85.000.000», «$ 85000000» o vacío. */
const pesos = (texto: string): number | null => { const limpio = texto.replace(/[^\d]/g, ""); return limpio ? Number(limpio) : null; };
const entero = (texto: string): number | null => { const limpio = texto.replace(/[^\d]/g, ""); return limpio ? Number(limpio) : null; };
type Aviso = { tone: "ok" | "error"; text: string } | null;

function Acciones({ onClose, pendiente, verbo }: { onClose: () => void; pendiente: boolean; verbo: string }) {
  return (
    <div className="modal__actions">
      <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
      <button className="button button--primary" type="submit" disabled={pendiente}>{pendiente ? "Guardando" : verbo}</button>
    </div>
  );
}

export type DatosActivo = { placa: string; marca: string | null; linea: string | null; vin: string | null; entregado: string | null; valor: number | null };
export function EditarDatos({ datos, onClose }: { datos: DatosActivo; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [marca, setMarca] = useState(datos.marca ?? "");
  const [linea, setLinea] = useState(datos.linea ?? "");
  const [vin, setVin] = useState(datos.vin ?? "");
  const [entregado, setEntregado] = useState(datos.entregado ?? "");
  const [valor, setValor] = useState(datos.valor === null ? "" : datos.valor.toLocaleString("es-CO"));
  const [aviso, setAviso] = useState<Aviso>(null);
  const guardar = trpc.activos.guardarDatos.useMutation({
    onSuccess: async () => { await utils.activos.invalidate(); onClose(); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setAviso(null); guardar.mutate({ placa: datos.placa, marca, linea, vin, entregado: entregado || null, valor: pesos(valor) }); };
  return (
    <Modal title={`Datos del activo ${datos.placa}`} lead="Marca, línea y VIN se llenan solos con el registro de tránsito cuando están vacíos; lo que escribas aquí se respeta. La entrega y el valor los sabe la empresa. Lo que dejes vacío queda sin dato." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <div className="modal__pair">
          <label className="field"><span>Marca</span><input value={marca} onChange={event => setMarca(event.target.value)} maxLength={40} autoComplete="off" /></label>
          <label className="field"><span>Línea</span><input value={linea} onChange={event => setLinea(event.target.value)} maxLength={60} autoComplete="off" /></label>
        </div>
        <label className="field"><span>VIN o número de chasis</span><input value={vin} onChange={event => setVin(event.target.value.toUpperCase())} maxLength={21} autoComplete="off" spellCheck={false} /><small>17 letras y números, sin I, O ni Q.</small></label>
        <div className="modal__pair">
          <label className="field"><span>Fecha de entrega</span><input type="date" value={entregado} onChange={event => setEntregado(event.target.value)} max={hoy()} /></label>
          <label className="field"><span>Valor del activo</span><input value={valor} onChange={event => setValor(event.target.value)} inputMode="numeric" placeholder="85.000.000" /></label>
        </div>
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <Acciones onClose={onClose} pendiente={guardar.isPending} verbo="Guardar datos" />
      </form>
    </Modal>
  );
}

/** Concilia uno o varios vehículos: vendido, traspasado, dado de baja, por aclarar o de vuelta en la flota. */
export function Conciliar({ placas, actual, onClose, onDone }: { placas: string[]; actual?: EstadoActivo; onClose: () => void; onDone?: () => void }) {
  const utils = trpc.useUtils();
  const [estado, setEstado] = useState<EstadoActivo>(actual && actual !== "activo" ? actual : "por_aclarar");
  const [desde, setDesde] = useState("");
  const [nota, setNota] = useState("");
  const [aviso, setAviso] = useState<Aviso>(null);
  const cambiar = trpc.activos.estado.useMutation({
    onSuccess: async () => { await utils.activos.invalidate(); onDone?.(); onClose(); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  const pideFecha = estado === "vendido" || estado === "traspasado" || estado === "baja";
  const titulo = placas.length === 1 ? `Conciliar ${placas[0]}` : `Conciliar ${placas.length.toLocaleString("es-CO")} vehículos`;
  return (
    <Modal title={titulo} lead="Deja constancia de la situación del vehículo en el inventario de la empresa. Un vehículo vendido, traspasado o dado de baja deja de contar en el riesgo de documentos; sus comparendos se siguen viendo." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setAviso(null); cambiar.mutate({ placas, estado, desde: pideFecha ? desde || null : null, nota }); }}>
        <label className="field"><span>Situación</span>
          <select value={estado} onChange={event => setEstado(event.target.value as EstadoActivo)}>
            {ESTADOS_ACTIVO.map(item => <option key={item} value={item}>{ESTADO_ACTIVO_TEXTO[item]}</option>)}
          </select>
        </label>
        {pideFecha && <label className="field"><span>Desde qué fecha ya no es de la empresa</span><input type="date" value={desde} onChange={event => setDesde(event.target.value)} max={hoy()} required /></label>}
        <label className="field"><span>Nota</span><textarea value={nota} onChange={event => setNota(event.target.value)} rows={3} maxLength={300} placeholder="Por ejemplo: venta al locatario al terminar el contrato" /><small>No escribas nombres ni documentos de personas.</small></label>
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <Acciones onClose={onClose} pendiente={cambiar.isPending} verbo="Guardar situación" />
      </form>
    </Modal>
  );
}

export type SiniestroEditable = { id: number; placa: string; ocurrido: string; municipio: string | null; tipo: string; heridos: number; fallecidos: number; laboral: boolean | null; conductor: string | null; directo: number | null; indirecto: number | null; indemnizado: number | null; reclamo: string; origen: string; nota: string | null };
/** Registra un siniestro o corrige uno ya registrado. Heridos y fallecidos van como números, nunca como personas. */
export function RegistrarSiniestro({ placa, siniestro, onClose }: { placa?: string; siniestro?: SiniestroEditable; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [laPlaca, setPlaca] = useState(siniestro?.placa ?? placa ?? "");
  const [ocurrido, setOcurrido] = useState(siniestro?.ocurrido ?? "");
  const [tipo, setTipo] = useState<TipoSiniestro | "">((siniestro?.tipo as TipoSiniestro) ?? "");
  const [heridos, setHeridos] = useState(String(siniestro?.heridos ?? 0));
  const [fallecidos, setFallecidos] = useState(String(siniestro?.fallecidos ?? 0));
  const [municipio, setMunicipio] = useState(siniestro?.municipio ?? "");
  const [laboral, setLaboral] = useState(siniestro?.laboral === null || siniestro?.laboral === undefined ? "" : siniestro.laboral ? "si" : "no");
  const [conductor, setConductor] = useState(siniestro?.conductor ?? "");
  const [directo, setDirecto] = useState(siniestro?.directo?.toLocaleString("es-CO") ?? "");
  const [indirecto, setIndirecto] = useState(siniestro?.indirecto?.toLocaleString("es-CO") ?? "");
  const [indemnizado, setIndemnizado] = useState(siniestro?.indemnizado?.toLocaleString("es-CO") ?? "");
  const [reclamo, setReclamo] = useState((siniestro?.reclamo ?? "sin_reclamo") as keyof typeof RECLAMO_TEXTO);
  const [origen, setOrigen] = useState((siniestro?.origen ?? "") as keyof typeof ORIGEN_SINIESTRO_TEXTO | "");
  const [nota, setNota] = useState(siniestro?.nota ?? "");
  const [aviso, setAviso] = useState<Aviso>(null);
  const guardar = trpc.hojaVida.guardarSiniestro.useMutation({
    onSuccess: async () => { await Promise.all([utils.hojaVida.invalidate(), utils.activos.invalidate()]); onClose(); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  const submit = (event: FormEvent) => {
    event.preventDefault(); setAviso(null);
    if (!tipo) { setAviso({ tone: "error", text: "Elige el tipo de siniestro." }); return; }
    if (!origen) { setAviso({ tone: "error", text: "Indica quién reportó el siniestro." }); return; }
    guardar.mutate({ id: siniestro?.id, datos: {
      placa: laPlaca.toUpperCase().replace(/[\s-]/g, ""), ocurrido, tipo, heridos: entero(heridos) ?? 0, fallecidos: entero(fallecidos) ?? 0, municipio, laboral: laboral === "" ? null : laboral === "si",
      conductor, costoDirecto: pesos(directo), costoIndirecto: pesos(indirecto), indemnizado: pesos(indemnizado), reclamo, origen, nota,
    } });
  };
  return (
    <Modal title={siniestro ? `Corregir siniestro de ${siniestro.placa}` : placa ? `Registrar siniestro de ${placa}` : "Registrar siniestro"} lead="Lo que reporta el locatario, la aseguradora o la empresa. Los heridos y fallecidos se registran solo como números." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <div className="modal__pair">
          <label className="field"><span>Placa</span><input value={laPlaca} onChange={event => setPlaca(event.target.value)} required maxLength={8} readOnly={Boolean(placa || siniestro)} autoComplete="off" /></label>
          <label className="field"><span>Fecha del siniestro</span><input type="date" value={ocurrido} onChange={event => setOcurrido(event.target.value)} max={hoy()} required /></label>
        </div>
        <label className="field"><span>Tipo</span>
          <select value={tipo} onChange={event => setTipo(event.target.value as TipoSiniestro)} required>
            <option value="" disabled>Elige el tipo</option>
            {TIPOS_SINIESTRO.map(item => <option key={item} value={item}>{TIPO_SINIESTRO_TEXTO[item]}</option>)}
          </select>
        </label>
        <div className="modal__pair">
          <label className="field"><span>Heridos</span><input value={heridos} onChange={event => setHeridos(event.target.value)} inputMode="numeric" /></label>
          <label className="field"><span>Fallecidos</span><input value={fallecidos} onChange={event => setFallecidos(event.target.value)} inputMode="numeric" /></label>
        </div>
        <div className="modal__pair">
          <label className="field"><span>Municipio</span><input value={municipio} onChange={event => setMunicipio(event.target.value)} maxLength={80} /></label>
          <label className="field"><span>¿En un desplazamiento laboral?</span>
            <select value={laboral} onChange={event => setLaboral(event.target.value)}><option value="">No se sabe</option><option value="si">Sí</option><option value="no">No</option></select>
          </label>
        </div>
        <label className="field"><span>Código del conductor</span><input value={conductor} onChange={event => setConductor(event.target.value.toUpperCase())} maxLength={20} autoComplete="off" /><small>Opcional. El código interno que la empresa le da; nunca el nombre ni la cédula.</small></label>
        <div className="modal__pair">
          <label className="field"><span>Costo directo</span><input value={directo} onChange={event => setDirecto(event.target.value)} inputMode="numeric" /></label>
          <label className="field"><span>Costo indirecto</span><input value={indirecto} onChange={event => setIndirecto(event.target.value)} inputMode="numeric" /></label>
        </div>
        <div className="modal__pair">
          <label className="field"><span>Reclamación</span>
            <select value={reclamo} onChange={event => setReclamo(event.target.value as keyof typeof RECLAMO_TEXTO)}>{Object.entries(RECLAMO_TEXTO).map(([clave, texto]) => <option key={clave} value={clave}>{texto}</option>)}</select>
          </label>
          <label className="field"><span>Valor indemnizado</span><input value={indemnizado} onChange={event => setIndemnizado(event.target.value)} inputMode="numeric" /></label>
        </div>
        <label className="field"><span>Quién lo reportó</span>
          <select value={origen} onChange={event => setOrigen(event.target.value as keyof typeof ORIGEN_SINIESTRO_TEXTO)} required>
            <option value="" disabled>Elige quién lo reportó</option>
            {Object.entries(ORIGEN_SINIESTRO_TEXTO).map(([clave, texto]) => <option key={clave} value={clave}>{texto}</option>)}
          </select>
        </label>
        <label className="field"><span>Nota</span><textarea value={nota} onChange={event => setNota(event.target.value)} rows={2} maxLength={300} /><small>No escribas nombres ni documentos de personas.</small></label>
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <Acciones onClose={onClose} pendiente={guardar.isPending} verbo={siniestro ? "Guardar corrección" : "Registrar siniestro"} />
      </form>
    </Modal>
  );
}

/** Registra un mantenimiento. Si trae kilometraje, también queda como lectura del odómetro de ese día. */
export function RegistrarMantenimiento({ placa, onClose }: { placa?: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [laPlaca, setPlaca] = useState(placa ?? "");
  const [fecha, setFecha] = useState("");
  const [tipo, setTipo] = useState<"preventivo" | "correctivo" | "">("");
  const [km, setKm] = useState("");
  const [descripcion, setDescripcion] = useState("");
  const [taller, setTaller] = useState("");
  const [costo, setCosto] = useState("");
  const [aviso, setAviso] = useState<Aviso>(null);
  const guardar = trpc.hojaVida.guardarMantenimiento.useMutation({
    onSuccess: async () => { await Promise.all([utils.hojaVida.invalidate(), utils.activos.invalidate()]); onClose(); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  return (
    <Modal title={placa ? `Registrar mantenimiento de ${placa}` : "Registrar mantenimiento"} lead="El trabajo que hizo el taller o el locatario. Alimenta la hoja de vida del vehículo." onClose={onClose}>
      <form className="modal__form" onSubmit={event => {
        event.preventDefault(); setAviso(null);
        if (!tipo) { setAviso({ tone: "error", text: "Elige si fue preventivo o correctivo." }); return; }
        guardar.mutate({ placa: laPlaca.toUpperCase().replace(/[\s-]/g, ""), fecha, tipo, kilometraje: entero(km), descripcion, taller, costo: pesos(costo) });
      }}>
        <div className="modal__pair">
          <label className="field"><span>Placa</span><input value={laPlaca} onChange={event => setPlaca(event.target.value)} required maxLength={8} readOnly={Boolean(placa)} autoComplete="off" /></label>
          <label className="field"><span>Fecha</span><input type="date" value={fecha} onChange={event => setFecha(event.target.value)} max={hoy()} required /></label>
        </div>
        <div className="modal__pair">
          <label className="field"><span>Tipo</span>
            <select value={tipo} onChange={event => setTipo(event.target.value as "preventivo" | "correctivo")} required><option value="" disabled>Elige el tipo</option><option value="preventivo">Preventivo</option><option value="correctivo">Correctivo</option></select>
          </label>
          <label className="field"><span>Kilometraje</span><input value={km} onChange={event => setKm(event.target.value)} inputMode="numeric" placeholder="45.300" /></label>
        </div>
        <label className="field"><span>Trabajo realizado</span><textarea value={descripcion} onChange={event => setDescripcion(event.target.value)} rows={2} maxLength={300} /></label>
        <div className="modal__pair">
          <label className="field"><span>Taller</span><input value={taller} onChange={event => setTaller(event.target.value)} maxLength={80} /></label>
          <label className="field"><span>Costo</span><input value={costo} onChange={event => setCosto(event.target.value)} inputMode="numeric" /></label>
        </div>
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <Acciones onClose={onClose} pendiente={guardar.isPending} verbo="Registrar mantenimiento" />
      </form>
    </Modal>
  );
}

export function RegistrarLectura({ placa, onClose }: { placa: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [leido, setLeido] = useState(hoy());
  const [km, setKm] = useState("");
  const [aviso, setAviso] = useState<Aviso>(null);
  const guardar = trpc.hojaVida.guardarLectura.useMutation({
    onSuccess: async () => { await utils.activos.invalidate(); onClose(); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });
  return (
    <Modal title={`Kilometraje de ${placa}`} lead="Una lectura del odómetro por día. Con dos o más lecturas el sistema calcula los kilómetros por mes." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setAviso(null); const valor = entero(km); if (valor === null) { setAviso({ tone: "error", text: "Escribe el kilometraje." }); return; } guardar.mutate({ placa, leido, kilometraje: valor }); }}>
        <div className="modal__pair">
          <label className="field"><span>Fecha de la lectura</span><input type="date" value={leido} onChange={event => setLeido(event.target.value)} max={hoy()} required /></label>
          <label className="field"><span>Kilometraje</span><input value={km} onChange={event => setKm(event.target.value)} inputMode="numeric" placeholder="45.300" required /></label>
        </div>
        {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}
        <Acciones onClose={onClose} pendiente={guardar.isPending} verbo="Guardar lectura" />
      </form>
    </Modal>
  );
}
