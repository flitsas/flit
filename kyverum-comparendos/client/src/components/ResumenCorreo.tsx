import { useState } from "react";
import { Notice } from "./ui";
import { formatPlainDay, trpc } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

/** Quién recibe el resumen diario por correo, con un envío de prueba a la propia cuenta. */
export function ResumenCorreo() {
  const utils = trpc.useUtils();
  const estado = trpc.alertas.estado.useQuery();
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const cambiando = useEnCurso((v: { id: number }) => v.id);
  const cambiar = trpc.alertas.cambiar.useMutation({ onMutate: cambiando.empezar, onSettled: cambiando.terminar, onSuccess: () => utils.alertas.invalidate(), onError: failure => setNotice({ tone: "error", text: failure.message }) });
  const probar = trpc.alertas.probar.useMutation({
    onSuccess: result => setNotice({ tone: "ok", text: `Resumen enviado a ${result.enviado}, con ${result.tareas === 1 ? "1 frente" : `${result.tareas} frentes`} por atender.` }),
    onError: failure => setNotice({ tone: "error", text: failure.message }),
  });
  if (!estado.data) return null;
  const data = estado.data;
  return (
    <section className="panel" aria-labelledby="resumen-correo">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Avisos</p>
          <h2 id="resumen-correo">Resumen diario por correo</h2>
          <p className="panel__lead">Cada mañana, quien lo tenga activado recibe lo que hay por atender: peticiones vencidas o por vencer, documentos por enviar, comparendos nuevos y casos para reclamar. Si no hay nada pendiente, no se envía. Cada quien activa o apaga el suyo; el de otra cuenta lo cambia quien la administra.</p>
        </div>
        <button className="button button--ghost button--small" type="button" disabled={probar.isPending || !data.configurado} onClick={() => { setNotice(null); probar.mutate(); }}>{probar.isPending ? "Enviando" : "Enviarme una prueba"}</button>
      </div>
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
      {!data.configurado && <Notice tone="error">El envío de correos no está disponible en este momento: no sale ningún resumen y las casillas no se pueden cambiar. Cuando se active, aquí se elige quién lo recibe.</Notice>}
      <ul className="mailing">
        {data.cuentas.map(cuenta => (
          <li key={cuenta.id}>
            <label className="check">
              <input type="checkbox" checked={cuenta.alertas} disabled={!data.configurado || !cuenta.editable || cambiando.esta(cuenta.id)} onChange={event => { setNotice(null); cambiar.mutate({ id: cuenta.id, recibe: event.target.checked }); }} />
              <span><b>{cuenta.name}</b><small>{cuenta.email}{cuenta.empresa ? ` · ${cuenta.empresa}` : " · Todas las empresas"}{!cuenta.editable ? " · Solo un superusuario la cambia" : ""}</small></span>
            </label>
          </li>
        ))}
      </ul>
      {data.ultimo && <p className="panel__foot">Último envío: {formatPlainDay(data.ultimo)}.</p>}
    </section>
  );
}
