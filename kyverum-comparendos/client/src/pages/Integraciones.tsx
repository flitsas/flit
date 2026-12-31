import { useState, type CSSProperties, type FormEvent } from "react";
import { Confirmar, Modal, Notice } from "../components/ui";
import { formatDate, formatDay, formatNumber, trpc } from "../lib/trpc";
import { useEnCurso } from "../lib/enCurso";
import { Guia } from "./integraciones/Guia";

/** Lo que se muestra una sola vez: la clave recién creada o el secreto de una dirección de avisos. */
function UnaVez({ titulo, texto, valor, onClose }: { titulo: string; texto: string; valor: string; onClose: () => void }) {
  const [copiado, setCopiado] = useState(false);
  const copiar = async () => { try { await navigator.clipboard.writeText(valor); setCopiado(true); } catch { setCopiado(false); } };
  return (
    <Modal title={titulo} lead={texto} onClose={onClose} fijo>
      <div className="modal__form">
        <label className="field">
          <span>Cópiala ahora: no se vuelve a mostrar</span>
          <input type="text" className="mono" readOnly value={valor} onFocus={event => event.target.select()} />
        </label>
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={copiar}>{copiado ? "Copiada" : "Copiar"}</button>
          <button className="button button--primary" type="button" onClick={onClose}>Ya la guardé</button>
        </div>
      </div>
    </Modal>
  );
}

function NuevaClave({ onDone, onClose }: { onDone: (clave: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [nombre, setNombre] = useState("");
  const [escritura, setEscritura] = useState(false);
  const [error, setError] = useState("");
  const crear = trpc.integraciones.crearClave.useMutation({
    onSuccess: async result => { await utils.integraciones.invalidate(); onDone(result.clave); },
    onError: failure => setError(failure.message),
  });
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); crear.mutate({ nombre, escritura }); };
  return (
    <Modal title="Crear una clave" lead="Con ella tu sistema consulta los datos de la empresa. Dale un nombre que diga dónde se va a usar." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Nombre</span>
          <input type="text" value={nombre} onChange={event => setNombre(event.target.value)} minLength={3} maxLength={60} required placeholder="Sistema de cartera" autoComplete="off" />
        </label>
        <label className="check">
          <input type="checkbox" checked={escritura} onChange={event => setEscritura(event.target.checked)} />
          <span>Permitir que también cargue vehículos a la flota</span>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={crear.isPending}>{crear.isPending ? "Creando" : "Crear la clave"}</button>
        </div>
      </form>
    </Modal>
  );
}

function NuevoAviso({ onDone, onClose }: { onDone: (secreto: string) => void; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [url, setUrl] = useState("");
  const [error, setError] = useState("");
  const crear = trpc.integraciones.crearAviso.useMutation({
    onSuccess: async result => { await utils.integraciones.invalidate(); onDone(result.secreto); },
    onError: failure => setError(failure.message),
  });
  return (
    <Modal title="Registrar una dirección de avisos" lead="La plataforma le envía lo que cambie: comparendos nuevos o resueltos y derechos de petición enviados o respondidos." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); setError(""); crear.mutate({ url }); }}>
        <label className="field">
          <span>Dirección de tu sistema</span>
          <input type="url" value={url} onChange={event => setUrl(event.target.value)} maxLength={300} required placeholder="https://sistema.tuempresa.com/avisos" autoComplete="off" />
          <small>Debe empezar por https:// y ser accesible desde internet.</small>
        </label>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={crear.isPending}>{crear.isPending ? "Comprobando" : "Registrar"}</button>
        </div>
      </form>
    </Modal>
  );
}

export function Integraciones() {
  const utils = trpc.useUtils();
  const estado = trpc.integraciones.estado.useQuery();
  const [dialogo, setDialogo] = useState<"clave" | "aviso" | null>(null);
  const [unaVez, setUnaVez] = useState<{ titulo: string; texto: string; valor: string } | null>(null);
  const [aviso, setAviso] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const tras = { onSuccess: () => utils.integraciones.invalidate(), onError: (failure: { message: string }) => setAviso({ tone: "error", text: failure.message }) };
  const porId = (v: { id: number }) => v.id;
  const enRevocar = useEnCurso(porId), enActivar = useEnCurso(porId), enQuitar = useEnCurso(porId), enProbar = useEnCurso(porId);
  const revocar = trpc.integraciones.revocarClave.useMutation({ ...tras, onMutate: enRevocar.empezar, onSettled: enRevocar.terminar, onSuccess: async () => { await utils.integraciones.invalidate(); setAviso({ tone: "ok", text: "La clave quedó revocada: ya no sirve." }); } });
  const activar = trpc.integraciones.activarAviso.useMutation({ ...tras, onMutate: enActivar.empezar, onSettled: enActivar.terminar });
  const quitar = trpc.integraciones.quitarAviso.useMutation({ ...tras, onMutate: enQuitar.empezar, onSettled: enQuitar.terminar });
  const probar = trpc.integraciones.probarAviso.useMutation({
    onMutate: enProbar.empezar, onSettled: enProbar.terminar,
    onSuccess: async result => { await utils.integraciones.invalidate(); setAviso(result.ok ? { tone: "ok", text: "Tu sistema recibió el aviso de prueba." } : { tone: "error", text: `El aviso de prueba no llegó: ${result.detalle}.` }); },
    onError: failure => setAviso({ tone: "error", text: failure.message }),
  });

  if (estado.isLoading) return <p className="panel" role="status">Cargando las integraciones</p>;
  if (estado.isError && !estado.data) return <p className="panel" role="alert">No fue posible cargar las integraciones. {estado.error.message}</p>;
  const data = estado.data!;
  const vivas = data.claves.filter(item => !item.revocada);

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/integraciones.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Conexión con tu sistema</p>
          <h1>Integraciones</h1>
        </div>
        <div className="admin__actions">
          <button className="button button--ghost" type="button" onClick={() => { setAviso(null); setDialogo("aviso"); }}>Registrar avisos</button>
          <button className="button button--primary" type="button" onClick={() => { setAviso(null); setDialogo("clave"); }}>Crear una clave</button>
        </div>
        <p className="admin__count">
          <strong>{vivas.length === 1 ? "1 clave activa" : `${formatNumber(vivas.length)} claves activas`}</strong> · {data.avisos.length === 0 ? "sin direcciones de avisos" : data.avisos.length === 1 ? "1 dirección de avisos" : `${formatNumber(data.avisos.length)} direcciones de avisos`}
        </p>
      </div>

      {aviso && <Notice tone={aviso.tone}>{aviso.text}</Notice>}

      <section className="panel">
        <p className="eyebrow">Claves</p>
        <h2>{data.claves.length === 0 ? "Aún no hay claves" : "Claves de la empresa"}</h2>
        {data.claves.length === 0 ? (
          <p className="panel__lead">Crea una clave para que tu sistema de cartera o de flota consulte los comparendos, los vehículos y los derechos de petición sin entrar a la plataforma.</p>
        ) : (
          <ul className="approvals">
            {data.claves.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <strong>{item.nombre}</strong>
                  <span>Empieza por <span className="mono">{item.prefijo}</span></span>
                  <small>Creada el {formatDay(item.creada)}{item.autor ? ` por ${item.autor}` : ""} · {item.escritura ? "Consulta y carga de vehículos" : "Solo consulta"}</small>
                </div>
                <p className="approvals__figure"><strong>{item.revocada ? "Revocada" : "Activa"}</strong><span>{item.revocada ? `el ${formatDay(item.revocada)}` : item.uso ? `Último uso: ${formatDate(item.uso)}` : "Sin uso todavía"}</span></p>
                <div className="approvals__actions">
                  {!item.revocada && <Confirmar peligro pregunta="El sistema que la use dejará de funcionar." si="Sí, revocar" disabled={enRevocar.esta(item.id)} onConfirm={() => { setAviso(null); revocar.mutate({ id: item.id }); }}>Revocar</Confirmar>}
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="panel">
        <p className="eyebrow">Avisos</p>
        <h2>{data.avisos.length === 0 ? "Ninguna dirección recibe avisos" : "Direcciones que reciben avisos"}</h2>
        {data.avisos.length === 0 ? (
          <p className="panel__lead">Registra la dirección de tu sistema y la plataforma le avisa cuando aparece un comparendo, cuando deja de estar pendiente y cuando un derecho de petición se envía o recibe respuesta.</p>
        ) : (
          <ul className="approvals">
            {data.avisos.map(item => (
              <li key={item.id}>
                <div className="approvals__main">
                  <strong>{item.url}</strong>
                  <span>{item.activo ? "Activa" : item.fallos > 0 ? "En pausa por fallos seguidos" : "En pausa"} · {formatNumber(item.entregados)} {item.entregados === 1 ? "evento entregado" : "eventos entregados"}</span>
                  <small>{item.error ? `Último intento: ${item.error}` : item.ok ? `Última entrega: ${formatDate(item.ok)}` : "Aún sin entregas"}</small>
                </div>
                <p className="approvals__figure"><span>Desde el {formatDay(item.creado)}</span></p>
                <div className="approvals__actions">
                  <button className="button button--ghost button--small" type="button" disabled={enProbar.esta(item.id)} onClick={() => { setAviso(null); probar.mutate({ id: item.id }); }}>{enProbar.esta(item.id) ? "Probando" : "Probar"}</button>
                  <button className="button button--ghost button--small" type="button" disabled={enActivar.esta(item.id)} onClick={() => { setAviso(null); activar.mutate({ id: item.id, activo: !item.activo }); }}>{item.activo ? "Pausar" : "Reanudar"}</button>
                  <Confirmar peligro pregunta="Deja de recibir avisos y su secreto se pierde. No se puede deshacer." si="Sí, quitar" disabled={enQuitar.esta(item.id)} onConfirm={() => { setAviso(null); quitar.mutate({ id: item.id }); }}>Quitar</Confirmar>
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>

      <Guia sitio={window.location.origin} />

      {dialogo === "clave" && <NuevaClave onClose={() => setDialogo(null)} onDone={clave => { setDialogo(null); setUnaVez({ titulo: "Clave creada", texto: "Guárdala en un lugar seguro. Quien la tenga puede consultar los datos de la empresa.", valor: clave }); }} />}
      {dialogo === "aviso" && <NuevoAviso onClose={() => setDialogo(null)} onDone={secreto => { setDialogo(null); setUnaVez({ titulo: "Dirección registrada", texto: "Con este secreto tu sistema comprueba la firma de cada aviso.", valor: secreto }); }} />}
      {unaVez && <UnaVez {...unaVez} onClose={() => setUnaVez(null)} />}
    </section>
  );
}
