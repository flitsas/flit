import { useState, type CSSProperties, type FormEvent } from "react";
import { Link } from "wouter";
import { Confirmar, Modal, Notice } from "../components/ui";
import { descarga, formatDay, formatMoney, formatNumber, trpc } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";

type Decision = { id: number; numero: string; valor: number | null; aprobar: boolean };

/** Regla de la empresa: desde qué valor un derecho de petición necesita visto bueno antes de enviarse. */
function Regla({ desde, onClose }: { desde: number | null; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [valor, setValor] = useState(desde === null ? "" : String(Math.round(desde)));
  const [error, setError] = useState("");
  const guardar = trpc.aprobaciones.regla.useMutation({
    onSuccess: async () => { await Promise.all([utils.aprobaciones.invalidate(), utils.peticiones.invalidate(), utils.tareas.invalidate()]); onClose(); },
    onError: failure => setError(failure.message),
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError("");
    const texto = valor.trim();
    if (texto === "") { guardar.mutate({ desde: null }); return; }
    // Se aceptan solo pesos enteros, con o sin puntos de miles y signo: «5.000.000», «$ 5000000».
    if (!/^\$?\s*\d{1,3}(\.\d{3})*$|^\$?\s*\d+$/.test(texto)) { setError("Escribe el valor en pesos, sin decimales ni letras. Por ejemplo, 5.000.000."); return; }
    const pesos = Number(texto.replace(/[^\d]/g, ""));
    if (pesos > 100_000_000_000) { setError("El valor es demasiado alto."); return; }
    guardar.mutate({ desde: pesos });
  };
  return (
    <Modal title="Cuándo se necesita aprobación" lead="Los derechos de petición cuyo valor sea igual o mayor a este monto no se pueden enviar hasta que otra persona que administre la empresa los apruebe. Un documento que ya quedó esperando aprobación la sigue necesitando aunque después subas el monto o quites la regla." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Valor desde el que se exige aprobación</span>
          <input type="text" inputMode="numeric" value={valor} onChange={event => setValor(event.target.value)} maxLength={16} placeholder="Por ejemplo, 5000000" autoComplete="off" />
          <small>Escribe 0 para exigirla en todos. Deja el campo vacío para no exigirla en ninguno.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending}>{guardar.isPending ? "Guardando" : "Guardar regla"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Aprueba o rechaza una solicitud de pago, con una nota opcional para quien la pidió. */
function DecidirPago({ decision, onDone, onClose }: { decision: Decision; onDone: (text: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [nota, setNota] = useState("");
  const [error, setError] = useState("");
  const decidir = trpc.aprobaciones.decidirPago.useMutation({
    onSuccess: async () => { await Promise.all([utils.aprobaciones.invalidate(), utils.flota.invalidate(), utils.tareas.invalidate()]); onDone(decision.aprobar ? "El pago quedó aprobado." : "La solicitud de pago quedó rechazada."); },
    onError: failure => setError(failure.message),
  });
  return (
    <Modal title={decision.aprobar ? "Aprobar el pago" : "Rechazar el pago"} lead={`Comparendo ${decision.numero}, por ${formatMoney(decision.valor) ?? "un valor que aún no se conoce"}. La decisión queda registrada con tu nombre y la fecha.`} onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setError(""); decidir.mutate({ id: decision.id, aprobar: decision.aprobar, nota }); }}>
        <label className="field">
          <span>Nota</span>
          <textarea value={nota} onChange={event => setNota(event.target.value)} rows={3} maxLength={300} />
          <small>Opcional. La ve quien pidió el pago en la ficha del comparendo.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className={`button ${decision.aprobar ? "button--primary" : "button--danger"}`} type="submit" disabled={decidir.isPending}>{decidir.isPending ? "Guardando" : decision.aprobar ? "Aprobar el pago" : "Rechazar el pago"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Aprobaciones() {
  const utils = trpc.useUtils();
  const estado = trpc.aprobaciones.estado.useQuery();
  const [regla, setRegla] = useState(false);
  const [decision, setDecision] = useState<Decision | null>(null);
  const [aviso, setAviso] = useState("");
  const [error, setError] = useState("");
  const aprobando = useEnCurso((v: { ids: number[] }) => v.ids);
  const aprobar = trpc.aprobaciones.aprobarEnvios.useMutation({
    onMutate: aprobando.empezar, onSettled: aprobando.terminar,
    onSuccess: async result => { await Promise.all([utils.aprobaciones.invalidate(), utils.peticiones.invalidate(), utils.tareas.invalidate()]); setError(""); setAviso(result.aprobados === 1 ? "Se aprobó 1 documento: ya se puede enviar." : `Se aprobaron ${formatNumber(result.aprobados)} documentos: ya se pueden enviar.`); },
    onError: failure => { setAviso(""); setError(failure.message); },
  });

  if (estado.isLoading) return <p className="panel" role="status">Cargando las aprobaciones</p>;
  if (estado.isError && !estado.data) return <p className="panel" role="alert">No fue posible cargar las aprobaciones. {estado.error.message}</p>;
  const data = estado.data!;
  const aprobables = data.documentos.filter(item => item.aprobable);
  const pendientes = data.documentos.length + data.pagos.length;

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/aprobaciones.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Control interno</p>
          <h1>Aprobaciones</h1>
        </div>
        {data.puedeAprobar && (
          <div className="admin__actions">
            <button className="button button--primary" type="button" onClick={() => setRegla(true)}>{data.desde === null ? "Definir la regla" : "Cambiar la regla"}</button>
          </div>
        )}
        <p className="admin__count">
          <strong>{pendientes === 0 ? "Nada espera una decisión" : pendientes === 1 ? "1 decisión pendiente" : `${formatNumber(pendientes)} decisiones pendientes`}</strong> · {data.desde === null
            ? data.documentos.length > 0 ? "No hay regla: los documentos nuevos no necesitan aprobación, pero los que ya quedaron marcados la siguen esperando." : "Hoy ningún derecho de petición necesita aprobación para enviarse."
            : data.desde === 0 ? "Todos los derechos de petición necesitan aprobación antes de enviarse." : `Los derechos de petición desde ${formatMoney(data.desde)} necesitan aprobación antes de enviarse.`}
        </p>
      </div>

      {aviso && <Notice tone="ok">{aviso}</Notice>}
      {error && <Notice tone="error">{error}</Notice>}
      {!data.puedeAprobar && <Notice tone="ok">Tu cuenta es de consulta: puede ver lo que espera aprobación y pedir el pago de un comparendo, pero las decisiones y la regla las toma quien administra la empresa.</Notice>}

      <section className="panel">
        <div className="panel__head">
          <div>
            <p className="eyebrow">Derechos de petición</p>
            <h2>{data.documentos.length === 0 ? "Ningún documento espera aprobación" : data.documentos.length === 1 ? "1 documento espera aprobación" : `${formatNumber(data.documentos.length)} documentos esperan aprobación`}</h2>
          </div>
          {data.puedeAprobar && aprobables.length > 1 && (
            <Confirmar className="button button--primary button--small" pregunta={`¿Aprobar los ${formatNumber(aprobables.length)} documentos? Una aprobación no se retira.`} si="Sí, aprobar" disabled={aprobando.alguna} onConfirm={() => aprobar.mutate({ ids: aprobables.map(item => item.id) })}>Aprobar los {formatNumber(aprobables.length)}</Confirmar>
          )}
        </div>
        {data.documentos.length === 0 ? (
          <p className="panel__lead">{data.desde === null ? "Define la regla para que los documentos de mayor valor pasen por una segunda persona antes de salir." : "Aquí aparecen los documentos generados cuyo valor iguale o supere el de la regla. Uno que ya quedó esperando aprobación sigue aquí aunque después se suba el monto o se quite la regla."}</p>
        ) : (
          <ul className="approvals">
            {data.documentos.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <strong>{item.secretaria}</strong>
                  <span className="mono">{item.codigo}</span>
                  <small>Generado el {formatDay(item.creado)}{item.autor ? ` por ${item.autor}` : ""}</small>
                </div>
                <p className="approvals__figure"><strong>{formatMoney(item.valor)}</strong><span>{item.comparendos === 1 ? "1 comparendo" : `${formatNumber(item.comparendos)} comparendos`}</span></p>
                <div className="approvals__actions">
                  <a href={descarga(`/api/peticiones/${item.id}.pdf`)} target="_blank" rel="noopener" className="button button--ghost button--small">PDF</a>
                  {data.puedeAprobar && (item.aprobable
                    ? <Confirmar className="button button--primary button--small" pregunta="¿Aprobar este documento?" si="Sí, aprobar" disabled={aprobando.esta(item.id)} onConfirm={() => aprobar.mutate({ ids: [item.id] })}>Aprobar</Confirmar>
                    : <small className="approvals__note">Lo generaste tú: lo aprueba otra persona.</small>)}
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="panel">
        <p className="eyebrow">Pagos</p>
        <h2>{data.pagos.length === 0 ? "Ninguna solicitud de pago pendiente" : data.pagos.length === 1 ? "1 solicitud de pago por decidir" : `${formatNumber(data.pagos.length)} solicitudes de pago por decidir`}</h2>
        {data.pagos.length === 0 ? (
          <p className="panel__lead">El pago de un comparendo se pide desde su ficha. Aprobarlo aquí deja constancia de quién lo autorizó; el pago se hace por el canal de la autoridad.</p>
        ) : (
          <ul className="approvals">
            {data.pagos.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link" title="Ver la ficha del comparendo">{item.numero}</Link>
                  <span>{[item.placa ? `Placa ${item.placa}` : "", item.secretaria ?? ""].filter(Boolean).join(" · ")}</span>
                  <small>Pedido el {formatDay(item.creado)}{item.autor ? ` por ${item.autor}` : ""}.</small>
                  {item.motivo && <small>Motivo: {item.motivo.trim().charAt(0).toUpperCase()}{item.motivo.trim().slice(1)}</small>}
                </div>
                <p className="approvals__figure"><strong>{formatMoney(item.valor) ?? "Sin valor"}</strong><span>por pagar</span></p>
                <div className="approvals__actions">
                  {data.puedeAprobar && (item.aprobable ? (
                    <>
                      <button className="button button--ghost button--small" type="button" onClick={() => { setAviso(""); setDecision({ id: item.id, numero: item.numero, valor: item.valor, aprobar: false }); }}>Rechazar</button>
                      <button className="button button--primary button--small" type="button" onClick={() => { setAviso(""); setDecision({ id: item.id, numero: item.numero, valor: item.valor, aprobar: true }); }}>Aprobar</button>
                    </>
                  ) : <small className="approvals__note">La pediste tú: la decide otra persona.</small>)}
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>

      {data.recientes.length > 0 && (
        <section className="panel">
          <p className="eyebrow">Historial</p>
          <h2>Últimas decisiones de pago</h2>
          <ul className="approvals approvals--done">
            {data.recientes.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link" title="Ver la ficha del comparendo">{item.numero}</Link>
                  <span>{item.estado === "aprobada" ? "Pago aprobado" : "Pago rechazado"}{item.quien ? ` por ${item.quien}` : ""}{item.decidido ? ` el ${formatDay(item.decidido)}` : ""}</span>
                  {item.nota && <small>{item.nota}</small>}
                </div>
                <p className="approvals__figure"><strong>{formatMoney(item.valor) ?? "Sin valor"}</strong></p>
              </li>
            ))}
          </ul>
        </section>
      )}

      {regla && <Regla desde={data.desde} onClose={() => setRegla(false)} />}
      {decision && <DecidirPago decision={decision} onDone={text => { setDecision(null); setError(""); setAviso(text); }} onClose={() => setDecision(null)} />}
    </section>
  );
}
