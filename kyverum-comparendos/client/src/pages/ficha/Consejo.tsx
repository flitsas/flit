import { useState } from "react";
import { Link } from "wouter";
import type { Recomendacion } from "@shared/recomendacion";
import { Modal, Notice } from "../../components/ui";
import { formatDay, trpc } from "../../lib/trpc";

const FUERZA = { alta: "Caso sólido", media: "Caso medio", baja: "Caso débil" } as const;
type Props = {
  numero: string; rec: Recomendacion; comparendoId: number | null; argumento: string;
  peticion: { codigo: string; estado: "generado" | "enviado" } | null; solicitud: "pendiente" | "aprobada" | null;
  /** La última decisión sobre una solicitud de pago, con la nota que dejó quien decidió. */
  decision?: { estado: "aprobada" | "rechazada"; nota: string; decidido: string | null; quien: string | null } | null;
  /** La empresa ya registró el pago: no se ofrece pedirlo otra vez. */
  registrado?: boolean;
};

/** Pide el pago de un comparendo: queda a la espera de que lo apruebe quien administra la empresa. */
function SolicitarPago({ numero, onClose }: { numero: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [motivo, setMotivo] = useState("");
  const [error, setError] = useState("");
  const pedir = trpc.aprobaciones.solicitarPago.useMutation({
    onSuccess: async () => { await Promise.all([utils.flota.invalidate(), utils.aprobaciones.invalidate(), utils.tareas.invalidate()]); onClose(); },
    onError: failure => setError(failure.message),
  });
  return (
    <Modal title="Solicitar el pago" lead={`Comparendo ${numero}. La solicitud pasa a aprobación; el pago se hace por el canal de la autoridad una vez aprobado.`} onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setError(""); pedir.mutate({ numero, motivo }); }}>
        <label className="field">
          <span>Por qué conviene pagarlo</span>
          <textarea value={motivo} onChange={event => setMotivo(event.target.value)} rows={3} maxLength={300} />
          <small>Opcional. Lo lee quien aprueba.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={pedir.isPending}>{pedir.isPending ? "Enviando" : "Solicitar el pago"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Qué conviene hacer con el comparendo, por qué, y el paso que lo resuelve. */
export function Consejo({ numero, rec, comparendoId, argumento, peticion, solicitud, decision = null, registrado = false, debe = true }: Props & { debe?: boolean }) {
  const [pidiendo, setPidiendo] = useState(false);
  const paso = rec.accion === "insistir" ? { href: "/peticiones?ver=enviado&plazo=vencidas", texto: "Ir a insistir" }
    : rec.accion === "seguir" ? (comparendoId ? { href: `/comparendos/${comparendoId}`, texto: "Ver su seguimiento" } : null)
    : rec.accion === "pedir" || rec.accion === "reclamar"
      ? peticion?.estado === "generado" ? { href: `/peticiones?${new URLSearchParams({ ver: "generado", q: peticion.codigo })}`, texto: "Ir a enviarlo" }
        : peticion ? null : { href: `/peticiones?${new URLSearchParams({ arg: argumento })}`, texto: "Generar el derecho de petición" }
      : null;
  const pagoPrimero = rec.accion === "evaluar_pago";
  return (
    <section className={`advice-card${rec.urgente ? " advice-card--urgent" : ""}`} aria-labelledby="que-conviene">
      <div className="advice-card__main">
        <p className="eyebrow">Qué conviene hacer</p>
        <h2 id="que-conviene">{rec.titulo}</h2>
        <p>{rec.razon}</p>
        {decision && (
          <p className="advice-card__decision">
            <strong>{decision.estado === "aprobada" ? "Pago aprobado" : "Pago rechazado"}{decision.quien ? ` por ${decision.quien}` : ""}{decision.decidido ? ` el ${formatDay(decision.decidido)}` : ""}.</strong>
            {decision.nota ? ` Nota: ${decision.nota}` : " Sin nota."}
          </p>
        )}
      </div>
      <dl className="advice-card__facts">
        <div><dt>Solidez para pedir su eliminación</dt><dd>{FUERZA[rec.fuerza]}</dd></div>
        {rec.urgente && <div><dt>Prioridad</dt><dd>Urgente</dd></div>}
      </dl>
      <div className="advice-card__actions">
        {paso && <Link href={paso.href} className="button button--primary">{paso.texto}</Link>}
        {solicitud
          ? <Link href="/aprobaciones" className="button button--ghost">{solicitud === "pendiente" ? "Pago solicitado: espera aprobación" : "Pago aprobado"}</Link>
          : debe && !registrado && <button className={`button ${pagoPrimero && !paso ? "button--primary" : "button--ghost"}`} type="button" onClick={() => setPidiendo(true)}>{decision?.estado === "rechazada" ? "Solicitar el pago de nuevo" : "Solicitar el pago"}</button>}
      </div>
      {pidiendo && <SolicitarPago numero={numero} onClose={() => setPidiendo(false)} />}
    </section>
  );
}
