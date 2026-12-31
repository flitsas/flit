import { useState, type FormEvent } from "react";
import { CANALES, SENTIDOS, type Sentido } from "@shared/argumentos";
import { Modal, Notice } from "../../components/ui";
import { formatNumber, trpc } from "../../lib/trpc";
import { comparendos, documentos, hoyBogota } from "./comunes";

export type Peticionario = { firmante: string; calidad: string; documento: string; direccion: string; ciudad: string; correo: string; telefono: string };
export type Documento = { id: number; codigo: string; secretaria: string; comparendos: number; correo?: string; ventanilla?: string };

export function DatosPeticionario({ inicial, empresa, onClose, onDone }: { inicial: Peticionario; empresa: string; onClose: () => void; onDone?: (text: string) => void }) {
  const utils = trpc.useUtils();
  const [form, setForm] = useState(inicial);
  const [error, setError] = useState("");
  const guardar = trpc.peticiones.guardarPeticionario.useMutation({
    onSuccess: async () => { await utils.invalidate(); onDone?.("Quedaron guardados los datos de quien firma. Los documentos que aún no se envían los toman; si alguno estaba aprobado, vuelve a pedir aprobación."); onClose(); },
    onError: failure => setError(failure.message),
  });
  const campo = (clave: keyof Peticionario, etiqueta: string, extra: { type?: string; required?: boolean; max: number; ayuda?: string; auto?: string }) => (
    <label className="field">
      <span>{etiqueta}</span>
      <input type={extra.type ?? "text"} value={form[clave]} onChange={event => setForm(current => ({ ...current, [clave]: event.target.value }))} maxLength={extra.max} required={extra.required} autoComplete={extra.auto ?? "off"} />
      {extra.ayuda && <small>{extra.ayuda}</small>}
    </label>
  );
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); guardar.mutate(form); };
  return (
    <Modal title="Quién firma y dónde responde la autoridad" lead={`Estos datos van en cada derecho de petición, insistencia y carta de cambio de infractor de ${empresa.replace(/\.$/, "")}. Los documentos aún no enviados se actualizan con ellos.`} onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        {campo("firmante", "Nombre de quien firma", { required: true, max: 120 })}
        <div className="modal__pair">
          {campo("calidad", "En calidad de", { required: true, max: 80, ayuda: "Por ejemplo: representante legal o apoderado." })}
          {campo("documento", "Documento de identificación", { max: 30, ayuda: "Opcional." })}
        </div>
        <div className="modal__pair">
          {campo("direccion", "Dirección para notificaciones", { required: true, max: 160 })}
          {campo("ciudad", "Ciudad", { required: true, max: 60 })}
        </div>
        <div className="modal__pair">
          {campo("correo", "Correo para notificaciones", { type: "email", required: true, max: 160, auto: "email" })}
          {campo("telefono", "Teléfono", { type: "tel", max: 30, ayuda: "Opcional." })}
        </div>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar datos"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Registra el envío de uno o de varios documentos a la vez, con la misma fecha y el mismo medio. */
export function RegistrarEnvio({ peticiones, onDone, onClose }: { peticiones: Documento[]; onDone: (text: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [fecha, setFecha] = useState(hoyBogota());
  // El medio arranca en el canal que tiene la autoridad: correo si lo tiene; si solo tiene ventanilla, la ventanilla.
  const [canal, setCanal] = useState<(typeof CANALES)[number]>(peticiones.every(item => !item.correo) && peticiones.some(item => item.ventanilla) ? "Ventanilla virtual" : CANALES[0]);
  const [radicado, setRadicado] = useState("");
  const [error, setError] = useState("");
  const enviar = trpc.peticiones.marcarEnviado.useMutation({
    onSuccess: async result => { await utils.invalidate(); onDone(`Se registró el envío de ${documentos(result.documentos)}. ${comparendos(result.comparendos)} ${result.comparendos === 1 ? "entró" : "entraron"} al seguimiento.`); },
    onError: failure => setError(failure.message),
  });
  const uno = peticiones.length === 1 ? peticiones[0] : null;
  const cuantos = peticiones.reduce((sum, item) => sum + item.comparendos, 0);
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); enviar.mutate({ ids: peticiones.map(item => item.id), fecha, canal, radicado }); };
  return (
    <Modal
      title={uno ? "Registrar el envío" : `Registrar el envío de ${documentos(peticiones.length)}`}
      lead={`${uno ? `${uno.secretaria}, ${uno.codigo}. ` : ""}Al registrarlo, ${cuantos === 1 ? "su comparendo entra" : `${uno ? "sus" : "los"} ${formatNumber(cuantos)} comparendos entran`} al seguimiento con su línea de tiempo.`}
      onClose={onClose}
    >
      <form className="modal__form" onSubmit={submit}>
        <div className="modal__pair">
          <label className="field">
            <span>Fecha del envío</span>
            <input type="date" value={fecha} max={hoyBogota()} onChange={event => setFecha(event.target.value)} required />
          </label>
          <label className="field">
            <span>Medio</span>
            <select value={canal} onChange={event => setCanal(event.target.value as (typeof CANALES)[number])}>
              {CANALES.map(item => <option key={item} value={item}>{item}</option>)}
            </select>
          </label>
        </div>
        <label className="field">
          <span>Número de radicado</span>
          <input value={radicado} onChange={event => setRadicado(event.target.value)} maxLength={80} autoComplete="off" />
          <small>Opcional. {uno ? "El que entrega la autoridad al recibir la petición." : "Si cada documento tiene el suyo, regístralos uno por uno."}</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={enviar.isPending}>{enviar.isPending ? "Registrando" : "Registrar envío"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Lo que contestó la autoridad: fecha, sentido y una nota. Con eso se sabe si respondió dentro del término. */
export function RegistrarRespuesta({ peticion, onDone, onClose }: { peticion: Documento & { respuesta: string | null; sentido: Sentido | null; nota: string; enviadoDia?: string }; onDone: (text: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [fecha, setFecha] = useState(peticion.respuesta ?? hoyBogota());
  // Sin valor elegido de antemano: guardar sin mirar no puede dejar un sentido que la autoridad no dio.
  const [sentido, setSentido] = useState<Sentido | "">(peticion.sentido ?? "");
  const [quitando, setQuitando] = useState(false);
  const [nota, setNota] = useState(peticion.nota);
  const [error, setError] = useState("");
  const guardar = trpc.peticiones.registrarRespuesta.useMutation({
    onSuccess: async (_result, input) => { await utils.peticiones.invalidate(); onDone(input.fecha ? `Respuesta registrada: ${peticion.secretaria}, ${peticion.codigo}` : `Respuesta retirada: ${peticion.secretaria}, ${peticion.codigo}`); },
    onError: failure => setError(failure.message),
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); if (!sentido) { setError("Elige el sentido de la respuesta."); return; } guardar.mutate({ id: peticion.id, fecha, sentido, nota }); };
  return (
    <Modal title="Registrar la respuesta" lead={`${peticion.secretaria}, ${peticion.codigo}. Con la fecha se calcula si la autoridad contestó dentro del término.`} onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Fecha de la respuesta</span>
          <input type="date" value={fecha} max={hoyBogota()} onChange={event => setFecha(event.target.value)} required />
        </label>
        <label className="field">
          <span>Sentido</span>
          <select value={sentido} onChange={event => setSentido(event.target.value as Sentido | "")} required>
            <option value="" disabled>Elige el sentido de la respuesta</option>
            {(Object.keys(SENTIDOS) as Sentido[]).map(item => <option key={item} value={item}>{SENTIDOS[item]}</option>)}
          </select>
        </label>
        <label className="field">
          <span>Qué respondió</span>
          <textarea value={nota} onChange={event => setNota(event.target.value)} rows={3} maxLength={400} />
          <small>Opcional. Por ejemplo, el número del acto o lo que decidió.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          {peticion.respuesta && (quitando
            ? <button className="button button--danger" type="button" disabled={guardar.isPending} onClick={() => guardar.mutate({ id: peticion.id, fecha: "" })}>Sí, quitar la respuesta</button>
            : <button className="link link--muted" type="button" onClick={() => setQuitando(true)}>Quitar la respuesta</button>)}
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar respuesta"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Registra que se envió la insistencia de una petición vencida sin respuesta. */
export function RegistrarInsistencia({ peticion, onDone, onClose }: { peticion: Documento; onDone: (text: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [fecha, setFecha] = useState(hoyBogota());
  const [canal, setCanal] = useState<(typeof CANALES)[number]>(!peticion.correo && peticion.ventanilla ? "Ventanilla virtual" : CANALES[0]);
  const [radicado, setRadicado] = useState("");
  const [error, setError] = useState("");
  const registrar = trpc.insistencias.registrar.useMutation({
    onSuccess: async () => { await utils.invalidate(); onDone(`Insistencia registrada: ${peticion.secretaria}, ${peticion.codigo}`); },
    onError: failure => setError(failure.message),
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); registrar.mutate({ id: peticion.id, fecha, canal, radicado }); };
  return (
    <Modal title="Registrar la insistencia" lead={`${peticion.secretaria}, ${peticion.codigo}. Queda como un nuevo envío en la línea de tiempo de ${peticion.comparendos === 1 ? "su comparendo" : `sus ${formatNumber(peticion.comparendos)} comparendos`}.`} onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <div className="modal__pair">
          <label className="field">
            <span>Fecha del envío</span>
            <input type="date" value={fecha} max={hoyBogota()} onChange={event => setFecha(event.target.value)} required />
          </label>
          <label className="field">
            <span>Medio</span>
            <select value={canal} onChange={event => setCanal(event.target.value as (typeof CANALES)[number])}>
              {CANALES.map(item => <option key={item} value={item}>{item}</option>)}
            </select>
          </label>
        </div>
        <label className="field">
          <span>Número de radicado</span>
          <input value={radicado} onChange={event => setRadicado(event.target.value)} maxLength={60} autoComplete="off" />
          <small>Opcional. El que entrega la autoridad al recibir la insistencia.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={registrar.isPending}>{registrar.isPending ? "Registrando" : "Registrar insistencia"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Confirmar({ titulo, texto, accion, pendiente, error, onConfirm, onClose }: { titulo: string; texto: string; accion: string; pendiente: boolean; error: string; onConfirm: () => void; onClose: () => void }) {
  return (
    <Modal title={titulo} lead={texto} onClose={onClose}>
      <div className="modal__form">
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className={`button ${/^(Anular|Quitar|Borrar)/.test(accion) ? "button--danger" : "button--primary"}`} type="button" disabled={pendiente} onClick={onConfirm}>{pendiente ? "Un momento" : accion}</button>
        </div>
      </div>
    </Modal>
  );
}
