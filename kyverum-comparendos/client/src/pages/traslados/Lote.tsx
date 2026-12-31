import { useEffect, useMemo, useState, type FormEvent } from "react";
import { Link } from "wouter";
import { NOMBRE_TIPO, TIPOS_DOC_CONDUCTOR, conductoresDeTabla, type TipoDocConductor } from "@shared/conductoresPlaca";
import { Modal, Notice } from "../../components/ui";
import { tablaDeArchivo } from "../../lib/tablaDeArchivo";
import { formatDate, formatMoney, formatNumber, trpc } from "../../lib/trpc";

const cuenta = (n: number, uno: string, varios: string) => `${formatNumber(n)} ${n === 1 ? uno : varios}`;
const plazo = (dias: number | null, tramo: string | null) => (dias === null ? "" : `${tramo ?? ""} %: ${dias === 0 ? "vence hoy" : cuenta(dias, "día hábil", "días hábiles")}`);
const EJEMPLO = "Placa;Tipo de documento;Número de documento;Nombre del conductor\nAAA000;CC;1000000001;CONDUCTOR DE EJEMPLO\nBBB111;CE;E000000002;OTRO CONDUCTOR DE EJEMPLO\n";

/** Archivo del banco con el conductor habitual de cada placa. Se guarda cifrado y se usa para preparar la radicación. */
export function CargarConductoresPlaca({ onClose }: { onClose: () => void }) {
  const utils = trpc.useUtils();
  const cargar = trpc.sede.cargarConductores.useMutation();
  const [leido, setLeido] = useState<ReturnType<typeof conductoresDeTabla> | null>(null);
  const [pendiente, setPendiente] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const ejemplo = useMemo(() => URL.createObjectURL(new Blob(["﻿", EJEMPLO], { type: "text/csv;charset=utf-8" })), []);
  useEffect(() => () => URL.revokeObjectURL(ejemplo), [ejemplo]);
  const leer = async (file: File | undefined) => {
    if (!file) return;
    setNotice(null); setLeido(null);
    try {
      const resultado = conductoresDeTabla(await tablaDeArchivo(file));
      if (!resultado.conTitulos || !resultado.columnas.placa || !resultado.columnas.documento) throw new Error("El archivo debe tener una fila de títulos con la placa y el número de documento del conductor (por ejemplo «Placa» y «Número de documento»). Sin ella la plataforma no adivina columnas.");
      if (resultado.filas.length === 0) throw new Error("No se encontraron filas con una placa y un número de documento válidos.");
      setLeido(resultado);
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); }
  };
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!leido) return;
    setNotice(null); setPendiente(true);
    let guardados = 0;
    const rechazadas: string[] = [];
    try {
      for (let i = 0; i < leido.filas.length; i += 1000) {
        const r = await cargar.mutateAsync({ filas: leido.filas.slice(i, i + 1000) });
        guardados += r.guardados; rechazadas.push(...r.rechazadas);
      }
      await Promise.all([utils.sede.invalidate()]);
      setLeido(null);
      setNotice({ tone: "ok", text: `Quedó el conductor de ${cuenta(guardados, "placa", "placas")}.${rechazadas.length ? ` No se guardaron: ${rechazadas.join(", ")}.` : ""} La próxima preparación los tiene en cuenta.` });
    } catch (failure) { setNotice({ tone: "error", text: (failure as Error).message }); } finally { setPendiente(false); }
  };
  return (
    <Modal title="Conductores por placa" lead="Sube un archivo de Excel o CSV con la placa y el documento del conductor o tenedor habitual de cada vehículo. Si una placa ya tenía conductor, se reemplaza." onClose={onClose}>
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Archivo</span>
          <input type="file" accept=".xlsx,.csv,.txt,text/csv,text/plain,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" onChange={event => void leer(event.target.files?.[0])} />
          <small>Columnas: placa, tipo de documento (si falta, se toma cédula de ciudadanía), número de documento y, si se quiere, nombre. Se guardan cifrados y solo se usan para el cambio de infractor. <a className="text-link" href={ejemplo} download="conductores-por-placa-ejemplo.csv">Descargar un ejemplo</a></small>
        </label>
        {leido && (
          <dl className="facts">
            <div><dt>Placas</dt><dd>{formatNumber(leido.filas.length)}<small>Una por placa; si se repite, queda la última fila</small></dd></div>
            <div><dt>Tipo de documento</dt><dd>{leido.columnas.tipo ? "Del archivo" : "Cédula de ciudadanía"}<small>{leido.columnas.tipo ? "Tomado de la columna de tipo" : "El archivo no trae columna de tipo"}</small></dd></div>
            <div><dt>Nombre</dt><dd>{leido.columnas.nombre ? "Del archivo" : "Sin nombre"}<small>La sede confirma el nombre al validar</small></dd></div>
            {leido.incompletas > 0 && <div><dt>Filas que no se cargan</dt><dd>{formatNumber(leido.incompletas)}<small>Placa, tipo o documento no válidos</small></dd></div>}
          </dl>
        )}
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cerrar</button>
          <button className="button button--primary" type="submit" disabled={pendiente || !leido}>{pendiente ? "Guardando" : "Guardar los conductores"}</button>
        </div>
      </form>
    </Modal>
  );
}

/** Captura del conductor de una placa en la misma fila; se recuerda para los próximos comparendos de esa placa. */
function ConductorDePlaca({ placa, onGuardado }: { placa: string; onGuardado: () => void }) {
  const [tipo, setTipo] = useState<TipoDocConductor>("CC");
  const [documento, setDocumento] = useState("");
  const guardar = trpc.sede.conductor.useMutation({ onSuccess: onGuardado });
  return (
    <form className="inline-form" onSubmit={event => { event.preventDefault(); guardar.mutate({ placa, tipo, documento }); }}>
      <select value={tipo} onChange={event => setTipo(event.target.value as TipoDocConductor)} aria-label={`Tipo de documento del conductor de ${placa}`}>
        {TIPOS_DOC_CONDUCTOR.map(item => <option key={item} value={item}>{item}</option>)}
      </select>
      <input type="text" value={documento} onChange={event => setDocumento(event.target.value.trim())} required pattern="[A-Za-z0-9]{4,20}" maxLength={20} inputMode="numeric" autoComplete="off" placeholder="Documento" aria-label={`Número de documento del conductor de ${placa}`} />
      <button className="button button--ghost button--small" type="submit" disabled={guardar.isPending || !documento}>{guardar.isPending ? "Guardando" : "Guardar"}</button>
      {guardar.error && <small role="alert">{guardar.error.message}</small>}
    </form>
  );
}

/**
 * El lote preparado: lo que la sede ya validó, para que una persona de la empresa lo revise y confirme la declaración
 * bajo juramento con un clic. El sistema radica en segundo plano y trae los estados solo.
 */
export function Lote({ onAviso }: { onAviso: (aviso: { tone: "ok" | "error"; text: string }) => void }) {
  const utils = trpc.useUtils();
  const lote = trpc.sede.lote.useQuery(undefined, { refetchInterval: query => (query.state.data && (query.state.data.preparando || query.state.data.radicando || query.state.data.enCola.length > 0) ? 4_000 : 60_000) });
  const [quitados, setQuitados] = useState<string[]>([]);
  const [declaro, setDeclaro] = useState(false);
  const [cargar, setCargar] = useState(false);
  const preparar = trpc.sede.prepararAhora.useMutation({ onSuccess: () => utils.sede.lote.invalidate(), onError: failure => { void utils.sede.invalidate(); onAviso({ tone: "error", text: failure.message }); } });
  const confirmar = trpc.sede.confirmarLote.useMutation({
    onSuccess: async result => { setDeclaro(false); setQuitados([]); await Promise.all([utils.sede.lote.invalidate(), utils.traslados.invalidate()]); onAviso({ tone: "ok", text: `${cuenta(result.enCola, "solicitud quedó", "solicitudes quedaron")} en cola. El sistema las radica en segundo plano; puedes salir de esta pantalla.` }); },
    onError: failure => { void utils.sede.invalidate(); onAviso({ tone: "error", text: failure.message }); },
  });
  const radicandoAntes = lote.data?.radicando || (lote.data?.enCola.length ?? 0) > 0;
  useEffect(() => { if (!radicandoAntes) void utils.traslados.invalidate(); }, [radicandoAntes, utils]);
  if (lote.isLoading) return <section className="panel"><p role="status">Cargando el lote</p></section>;
  if (lote.isError || !lote.data) return <section className="panel"><Notice tone="error">{lote.error?.message ?? "No fue posible cargar el lote."}</Notice></section>;
  const d = lote.data;
  const elegidos = d.listos.filter(item => !quitados.includes(item.numero));
  const valor = elegidos.reduce((sum, item) => sum + (item.conDescuento ?? item.total ?? 0), 0);
  return (
    <section className="panel">
      <div className="panel__head">
        <div>
          <p className="eyebrow">Lote para radicar</p>
          <h2>{d.listos.length === 0 ? "No hay solicitudes listas para radicar" : `${cuenta(d.listos.length, "solicitud validada", "solicitudes validadas")} por la sede`}</h2>
        </div>
        <div className="admin__actions">
          <button className="button button--ghost button--small" type="button" onClick={() => setCargar(true)}>Conductores por placa</button>
          <button className="button button--ghost button--small" type="button" disabled={d.preparando || preparar.isPending} onClick={() => preparar.mutate()}>{d.preparando ? "Preparando" : "Preparar ahora"}</button>
        </div>
      </div>
      <p className="panel__lead">
        Cada mañana el sistema valida en la sede los comparendos con descuento que tienen conductor, sin radicar nada. Revisa el lote y confirma: el sistema radica una por una y trae el estado cada noche.
      </p>
      {d.preparadoAt && <small className="modal__note">Última preparación: {formatDate(d.preparadoAt)}</small>}

      {d.enCola.length > 0 && <Notice tone="ok">Radicando {cuenta(d.enCola.length, "solicitud", "solicitudes")} en segundo plano. Puedes salir de esta pantalla.</Notice>}
      {d.errores.length > 0 && (
        <details className="steps" open>
          <summary>{cuenta(d.errores.length, "solicitud no se pudo radicar", "solicitudes no se pudieron radicar")}</summary>
          <ul className="plain">{d.errores.map(item => <li key={item.numero}><span className="mono">{item.numero}</span><span>{item.placa ? `Placa ${item.placa} · ` : ""}{item.motivo}</span></li>)}</ul>
          <small>Se vuelven a validar en la próxima preparación.</small>
        </details>
      )}

      {d.listos.length > 0 && (
        <>
          <ul className="approvals approvals--wide">
            {d.listos.map(item => (
              <li key={item.numero}>
                <div className="approvals__main">
                  <span className="pick">
                    <input type="checkbox" checked={!quitados.includes(item.numero)} onChange={event => setQuitados(current => (event.target.checked ? current.filter(numero => numero !== item.numero) : [...current, item.numero]))} aria-label={`Incluir el comparendo ${item.numero} en el lote`} />
                    <Link href={`/flota/comparendo/${item.numero}`} className="mono text-link">{item.numero}</Link>
                  </span>
                  <span>{[item.placa ? `Placa ${item.placa}` : "", item.secretaria ?? ""].filter(Boolean).join(" · ")}</span>
                  <small>Conductor según la sede: <strong>{item.conductor}</strong></small>
                </div>
                <p className="approvals__figure"><strong>{formatMoney(item.conDescuento ?? item.total ?? 0)}</strong><span>{plazo(item.dias, item.tramo)}</span></p>
              </li>
            ))}
          </ul>
          <label className="check check--top">
            <input type="checkbox" checked={declaro} onChange={event => setDeclaro(event.target.checked)} />
            <span>Declaro bajo la gravedad de juramento que, en cada comparendo elegido, la persona indicada era quien conducía el vehículo. Entiendo que una solicitud radicada no se puede retirar.</span>
          </label>
          <div className="modal__actions">
            <button className="button button--primary" type="button" disabled={!declaro || elegidos.length === 0 || confirmar.isPending || Boolean(radicandoAntes)} onClick={() => confirmar.mutate({ numeros: elegidos.map(item => item.numero), declaro: true })}>
              {confirmar.isPending ? "Confirmando" : `Radicar ${cuenta(elegidos.length, "solicitud", "solicitudes")} por ${formatMoney(valor)}`}
            </button>
          </div>
        </>
      )}

      {d.sinConductor.total > 0 && (
        <details className="steps" open={d.listos.length === 0}>
          <summary>{cuenta(d.sinConductor.total, "comparendo con descuento no tiene", "comparendos con descuento no tienen")} conductor registrado</summary>
          <p className="panel__lead">Escribe el documento del conductor de la placa o carga el archivo del banco. Se guarda cifrado y sirve para los próximos comparendos de esa placa.</p>
          <ul className="plain">
            {d.sinConductor.filas.map(item => (
              <li key={item.numero}>
                <span className="mono">{item.numero}</span>
                <span>{[item.placa ? `Placa ${item.placa}` : "Sin placa", item.secretaria ?? "", plazo(item.dias, item.tramo)].filter(Boolean).join(" · ")}</span>
                {item.placa && <ConductorDePlaca placa={item.placa} onGuardado={() => void utils.sede.invalidate()} />}
              </li>
            ))}
          </ul>
          {d.sinConductor.total > d.sinConductor.filas.length && <small>Se muestran los {formatNumber(d.sinConductor.filas.length)} más urgentes.</small>}
        </details>
      )}

      {d.rechazados.length > 0 && (
        <details className="steps">
          <summary>{cuenta(d.rechazados.length, "comparendo no pasó", "comparendos no pasaron")} la validación de la sede</summary>
          <ul className="plain">{d.rechazados.map(item => <li key={item.numero}><span className="mono">{item.numero}</span><span>{item.placa ? `Placa ${item.placa} · ` : ""}{item.motivo}</span></li>)}</ul>
        </details>
      )}
      <small className="modal__note">Tipos de documento: {TIPOS_DOC_CONDUCTOR.map(item => `${item}, ${NOMBRE_TIPO[item].toLowerCase()}`).join("; ")}.</small>
      {cargar && <CargarConductoresPlaca onClose={() => setCargar(false)} />}
    </section>
  );
}
