import { useEffect, useState, type FormEvent } from "react";
import { Confirmar, Modal, Notice } from "../../components/ui";
import { Lote } from "./Lote";
import { conPunto, formatDate, formatMoney, formatNumber, trpc } from "../../lib/trpc";

/** Activación de la radicación: una persona de la empresa ingresa con su cuenta. (Interno: sede electrónica, clave y código de la imagen.) */
function Conectar({ nit, onClose }: { nit: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [captcha, setCaptcha] = useState<string | null>(null);
  const [error, setError] = useState("");
  const [clave, setClave] = useState("");
  const [letras, setLetras] = useState("");
  const abrir = trpc.sede.abrir.useMutation({ onSuccess: result => setCaptcha(result.captcha), onError: failure => setError(failure.message) });
  const otra = trpc.sede.otraImagen.useMutation({ onSuccess: result => { setCaptcha(result.captcha); setLetras(""); }, onError: failure => setError(failure.message) });
  const ingresar = trpc.sede.ingresar.useMutation({
    onSuccess: async result => {
      if (result.ok) { await utils.sede.invalidate(); onClose(); return; }
      setError(result.error); setCaptcha(result.captcha); setLetras(""); setClave("");
    },
    onError: failure => setError(failure.message),
  });
  // La pantalla de ingreso se abre una sola vez al mostrar el diálogo.
  const cancelar = trpc.sede.cancelar.useMutation();
  // Al cerrar el diálogo se cierra también el ingreso abierto en la sede.
  useEffect(() => { abrir.mutate(); return () => cancelar.mutate(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = (event: FormEvent) => { event.preventDefault(); setError(""); ingresar.mutate({ usuario: nit, clave, captcha: letras }); };
  return (
    <Modal title="Activar la radicación" lead="Usa la cuenta de la empresa para el trámite de cambio de infractor. No la guardamos." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field"><span>Usuario</span><input type="text" value={nit} readOnly /><small>El NIT de la empresa, sin dígito de verificación.</small></label>
        <label className="field"><span>Contraseña de la cuenta de la empresa</span><input type="password" value={clave} onChange={event => setClave(event.target.value)} required maxLength={128} autoComplete="off" /></label>
        <div className="field">
          <span>Código de seguridad</span>
          <div className="captcha">
            {captcha ? <img src={captcha} alt="Código de seguridad" /> : <p role="status">{abrir.isPending ? "Preparando el ingreso" : "Cargando"}</p>}
            <button className="button button--ghost button--small" type="button" disabled={otra.isPending || abrir.isPending} onClick={() => { setError(""); otra.mutate(); }}>Otro código</button>
          </div>
          <input type="text" value={letras} onChange={event => setLetras(event.target.value)} required minLength={3} maxLength={12} autoComplete="off" autoCapitalize="off" aria-label="Código de seguridad" />
        </div>
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={ingresar.isPending || !captcha}>{ingresar.isPending ? "Activando" : "Activar"}</button>
        </div>
      </form>
    </Modal>
  );
}

type Paso = { numero: string; estado: "pendiente" | "valido" | "error" | "radicado"; texto: string; direccion?: string; total?: number | null };

/** Radica en la sede el cambio de infractor de uno o varios comparendos de un mismo conductor. */
export function Radicar({ numeros, documentoInicial = "", onClose }: { numeros: string[]; documentoInicial?: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const parametros = trpc.sede.parametros.useQuery(undefined, { retry: false, staleTime: 300_000 });
  const preparar = trpc.sede.preparar.useMutation();
  const radicar = trpc.sede.radicar.useMutation();
  const [tipo, setTipo] = useState("");
  const [documento, setDocumento] = useState(documentoInicial);
  const [pasos, setPasos] = useState<Paso[]>(numeros.map(numero => ({ numero, estado: "pendiente", texto: "Por validar" })));
  const [conductor, setConductor] = useState("");
  const [juramento, setJuramento] = useState("");
  const [declaro, setDeclaro] = useState(false);
  const [ocupado, setOcupado] = useState(false);
  const [fin, setFin] = useState(false);
  const poner = (numero: string, cambio: Partial<Paso>) => setPasos(current => current.map(item => (item.numero === numero ? { ...item, ...cambio } : item)));
  const tipoElegido = tipo || parametros.data?.tipos[0]?.valor || "";
  const validos = pasos.filter(item => item.estado === "valido");

  const validar = async (event: FormEvent) => {
    event.preventDefault();
    setOcupado(true); setDeclaro(false); setConductor("");
    for (const item of pasos) {
      try {
        const r = await preparar.mutateAsync({ numero: item.numero, tipoDocumento: tipoElegido, numeroDocumento: documento });
        setConductor(r.conductor); setJuramento(r.juramento);
        poner(item.numero, r.yaSolicitado ? { estado: "error", texto: "Ya tiene una solicitud radicada." } : { estado: "valido", texto: `${r.comparendo.estado || "Pendiente"} · ${r.comparendo.autoridad}`, direccion: r.comparendo.direccion, total: r.comparendo.total });
      } catch (failure) { poner(item.numero, { estado: "error", texto: (failure as Error).message }); }
    }
    setOcupado(false);
  };
  const enviar = async () => {
    setOcupado(true);
    for (const item of validos) {
      try {
        const r = await radicar.mutateAsync({ numero: item.numero, tipoDocumento: tipoElegido, numeroDocumento: documento, declaro: true });
        poner(item.numero, { estado: "radicado", texto: `Radicado: solicitud ${r.solicitud || "registrada"}` });
      } catch (failure) { poner(item.numero, { estado: "error", texto: (failure as Error).message }); }
    }
    await Promise.all([utils.traslados.invalidate(), utils.tareas.invalidate()]);
    setOcupado(false); setFin(true);
  };

  return (
    <Modal title="Radicar el cambio de infractor" lead={`${numeros.length === 1 ? "1 comparendo" : `${formatNumber(numeros.length)} comparendos`} para un mismo conductor. Primero se valida cada uno; nada se radica hasta que lo confirmes.`} onClose={onClose}>
      <form className="modal__form" onSubmit={validar}>
        {parametros.isError && <Notice tone="error">{parametros.error.message}</Notice>}
        <div className="modal__pair">
          <label className="field"><span>Tipo de documento del conductor</span>
            <select value={tipoElegido} onChange={event => setTipo(event.target.value)} disabled={fin || !parametros.data}>{(parametros.data?.tipos ?? []).map(item => <option key={item.valor} value={item.valor}>{item.nombre}</option>)}</select>
          </label>
          <label className="field"><span>Número de documento</span><input type="text" value={documento} onChange={event => setDocumento(event.target.value.trim())} required pattern="[A-Za-z0-9]{2,20}" maxLength={20} autoComplete="off" disabled={fin} /></label>
        </div>
        <ul className="plain">
          {pasos.map(item => <li key={item.numero}><span className="mono">{item.numero}</span><span title={item.direccion}>{item.texto}{item.direccion ? ` · ${item.direccion}` : ""}</span><b>{item.estado === "valido" ? formatMoney(item.total ?? null) ?? "Válido" : item.estado === "radicado" ? "Listo" : item.estado === "error" ? "No" : ""}</b></li>)}
        </ul>
        {conductor && !fin && <Notice tone="ok">El conductor registrado es {conductor}. Confirma que es la persona correcta.</Notice>}
        {validos.length > 0 && !fin && (
          <label className="check check--top">
            <input type="checkbox" checked={declaro} onChange={event => setDeclaro(event.target.checked)} />
            <span>{juramento || "Declaro bajo la gravedad de juramento que la persona indicada era quien conducía el vehículo."} Entiendo que una solicitud radicada no se puede retirar.</span>
          </label>
        )}
        {parametros.data && (parametros.data.diasMaximos || parametros.data.limiteSemestral) && <small className="modal__note">El trámite admite el cambio hasta {parametros.data.diasMaximos || "un número no informado de"} días y hasta {parametros.data.limiteSemestral || "un número no informado de"} comparendos por conductor en el semestre.</small>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>{fin ? "Cerrar" : "Cancelar"}</button>
          {!fin && <button className="button button--ghost" type="submit" disabled={ocupado || !documento || !tipoElegido}>{ocupado && validos.length === 0 ? "Validando" : "Validar"}</button>}
          {!fin && validos.length > 0 && <button className="button button--primary" type="button" disabled={ocupado || !declaro} onClick={() => void enviar()}>{ocupado ? "Radicando" : `Radicar ${validos.length === 1 ? "la solicitud" : `las ${validos.length} solicitudes`}`}</button>}
        </div>
      </form>
    </Modal>
  );
}

/** La cuenta de la empresa en la sede, guardada cifrada: con ella el sistema entra solo. */
function Cuenta({ nit, onClose }: { nit: string; onClose: () => void }) {
  const utils = trpc.useUtils();
  const [clave, setClave] = useState("");
  const guardar = trpc.sede.guardarCuenta.useMutation({ onSuccess: async () => { await utils.sede.invalidate(); onClose(); } });
  return (
    <Modal title="Cuenta de la empresa en la sede" lead="Se guarda cifrada. Con ella el sistema entra solo a la sede para preparar las solicitudes cada mañana, radicar el lote que confirmes y traer los estados." onClose={onClose}>
      <form className="modal__form" onSubmit={event => { event.preventDefault(); guardar.mutate({ clave }); }}>
        <label className="field"><span>Usuario</span><input type="text" value={nit} readOnly /><small>El NIT de la empresa, sin dígito de verificación.</small></label>
        <label className="field"><span>Contraseña de la cuenta de la empresa</span><input type="password" value={clave} onChange={event => setClave(event.target.value)} required minLength={4} maxLength={128} autoComplete="new-password" /><small>Si la sede la rechaza, el sistema no vuelve a intentarlo solo, para no bloquear la cuenta: tendrás que guardarla de nuevo.</small></label>
        {guardar.error && <Notice tone="error">{guardar.error.message}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={guardar.isPending || !clave}>{guardar.isPending ? "Guardando" : "Guardar y probar el ingreso"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Radicación en la sede: cuenta guardada, ingreso automático, estados, lugares y el lote para confirmar. */
export function PanelSede({ nit, onAviso }: { nit: string; onAviso: (aviso: { tone: "ok" | "error"; text: string }) => void }) {
  const utils = trpc.useUtils();
  const estado = trpc.sede.estado.useQuery(undefined, { refetchInterval: query => (query.state.data?.credencial?.entrando ? 3_000 : 60_000) });
  const [conectar, setConectar] = useState(false);
  const [cuenta, setCuenta] = useState(false);
  const sincronizar = trpc.sede.sincronizar.useMutation({
    onSuccess: async result => { await utils.traslados.invalidate(); onAviso({ tone: "ok", text: `Se ${result.solicitudes === 1 ? "revisó 1 solicitud en curso" : `revisaron ${formatNumber(result.solicitudes)} solicitudes en curso`}; ${result.actualizadas === 1 ? "1 cambió de estado" : `${formatNumber(result.actualizadas)} cambiaron de estado`}.` }); },
    onError: async failure => { await utils.sede.invalidate(); onAviso({ tone: "error", text: failure.message }); },
  });
  const lugares = trpc.sede.lugares.useMutation({
    onSuccess: async result => { await Promise.all([utils.puntos.invalidate(), utils.flota.detalle.invalidate()]); onAviso({ tone: "ok", text: `Se completó el lugar de ${formatNumber(result.guardados)} comparendos.${result.faltan > 0 ? ` Quedan ${formatNumber(result.faltan)} por completar.` : " No falta ninguno."}` }); },
    onError: async failure => { await utils.sede.invalidate(); onAviso({ tone: "error", text: failure.message }); },
  });
  const salir = trpc.sede.salir.useMutation({ onSuccess: () => utils.sede.invalidate() });
  const quitar = trpc.sede.quitarCuenta.useMutation({ onSuccess: () => utils.sede.invalidate() });
  if (!estado.data?.disponible) return null;
  const c = estado.data.credencial;
  const automatica = Boolean(c?.guardada);
  const conductores = estado.data.conductores;
  return (
    <>
      <section className="panel">
        <div className="panel__head">
          <div>
            <p className="eyebrow">Sede electrónica</p>
            <h2>{automatica ? (c?.entrando ? "Probando el ingreso de la empresa" : c?.cuentaRechazada ? "La sede rechazó la cuenta de la empresa" : c?.ingresoOk === false ? "No fue posible entrar a la sede" : "Radicación automática") : estado.data.conectada ? "Radicación activa" : "Radica las solicitudes desde aquí"}</h2>
          </div>
          <div className="admin__actions">
            {estado.data.conectada && <>
              <button className="button button--ghost button--small" type="button" disabled={sincronizar.isPending} onClick={() => sincronizar.mutate()}>{sincronizar.isPending ? "Actualizando" : "Actualizar estados"}</button>
              <button className="button button--ghost button--small" type="button" disabled={lugares.isPending} onClick={() => lugares.mutate()}>{lugares.isPending ? "Completando" : "Completar el lugar de las infracciones"}</button>
            </>}
            {automatica
              ? <>
                <button className="button button--ghost button--small" type="button" onClick={() => setCuenta(true)}>Cambiar la contraseña</button>
                <Confirmar peligro pregunta="¿Quitar la cuenta guardada? El sistema dejará de preparar y radicar solo." si="Sí, quitarla" disabled={quitar.isPending} onConfirm={() => quitar.mutate()}>Quitar la cuenta</Confirmar>
              </>
              : <>
                {c?.disponible && <button className="button button--primary button--small" type="button" onClick={() => setCuenta(true)}>Guardar la cuenta de la empresa</button>}
                {estado.data.conectada
                  ? <button className="button button--ghost button--small" type="button" disabled={salir.isPending} onClick={() => salir.mutate()}>Desactivar</button>
                  : <button className="button button--ghost button--small" type="button" onClick={() => setConectar(true)}>Activar solo por ahora</button>}
              </>}
          </div>
        </div>
        {automatica && c?.ingresoOk === false && <Notice tone="error">{c.ingresoError ?? "La sede no aceptó el ingreso."} {c.cuentaRechazada ? "El sistema no lo volverá a intentar hasta que guardes de nuevo la contraseña de la empresa." : "El sistema lo intentará de nuevo en la próxima ronda."}</Notice>}
        <p className="panel__lead">
          {automatica
            ? `${c?.ingresoOk ? `El sistema entra solo con la cuenta de la empresa${c.ingresoAt ? ` (último ingreso: ${formatDate(c.ingresoAt)})` : ""}.` : c?.entrando ? "El sistema está entrando con la cuenta guardada." : "La cuenta está guardada."} Cada mañana prepara el lote; tú lo revisas y confirmas.`
            : estado.data.conectada ? `Radicación activa hasta el ${conPunto(formatDate(estado.data.hasta) ?? "")} Elige los comparendos de un conductor y usa «Radicar».`
              : "Guarda la cuenta de la empresa para que el sistema prepare y radique por lotes, o actívala solo por ahora para radicar a mano."}
          {conductores ? ` Conductores registrados: ${formatNumber(conductores.placas)} ${conductores.placas === 1 ? "placa" : "placas"}.` : ""}
        </p>
        {conectar && <Conectar nit={nit} onClose={() => setConectar(false)} />}
        {cuenta && <Cuenta nit={nit} onClose={() => setCuenta(false)} />}
      </section>
      {automatica && <Lote onAviso={onAviso} />}
    </>
  );
}
