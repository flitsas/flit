import { useState } from "react";
import { oraciones } from "@shared/textos";
import { Link } from "wouter";
import { Notice } from "../components/ui";
import { EXITOSO_LARGO, MOTIVO_POR_CONFIRMAR, POR_CONFIRMAR_LABEL, estadoLabel } from "@shared/estados";
import { CAUSALES } from "@shared/fundamento";
import { SENTIDOS, type Sentido } from "@shared/argumentos";
import { conPunto, cuenta, descarga, formatDate, formatDay, formatMoney, formatNumber, trpc, usePuedeGestionar } from "../lib/trpc";

type Step = { at: string | null; title: string; detail?: string; kind: "hecho" | "envio" | "consulta" | "pendiente" | "exito"; day?: boolean };

const daysBetween = (from: string, to: string) => Math.round((new Date(to).getTime() - new Date(from).getTime()) / 86_400_000);

export function Comparendo({ id }: { id: number }) {
  const query = trpc.seguimiento.detalle.useQuery({ id }, { enabled: Number.isInteger(id) && id > 0, refetchInterval: 30_000 });
  const utils = trpc.useUtils();
  const [notice, setNotice] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  // Verificar consulta un portal externo y escribe el resultado: es de quien gestiona, no de la cuenta de consulta.
  const puede = usePuedeGestionar();
  const ahora = trpc.seguimiento.consultarAhora.useMutation({
    onSuccess: async result => {
      await Promise.all([utils.seguimiento.detalle.invalidate({ id }), utils.seguimiento.resumen.invalidate(), utils.seguimiento.lista.invalidate()]);
      setNotice({ tone: "ok", text: `Verificación hecha en este momento. Resultado: ${estadoLabel(result.estado).toLowerCase()}.` });
    },
    onError: failure => setNotice({ tone: "error", text: failure.message }),
  });
  if (!Number.isInteger(id) || id <= 0 || (query.isError && query.error.data?.code === "NOT_FOUND")) {
    return (
      <section className="panel">
        <h1>Este comparendo no existe</h1>
        <p className="panel__lead"><Link href="/comparendos" className="text-link">Volver al listado</Link></p>
      </section>
    );
  }
  if (query.isLoading) return <p className="panel" role="status">Cargando el comparendo</p>;
  if (query.isError && !query.data) return <p className="panel" role="alert">No fue posible cargar el comparendo. {query.error.message}</p>;
  const c = query.data!;
  // Solo el éxito confirmado (sin pago, sin cambio de infractor y sin figurar por NIT) se presenta como efecto del derecho de petición.
  const exitoso = c.estado === "retirado" && c.confirmado;
  const porConfirmar = c.estado === "retirado" && !c.confirmado;
  const consultado = c.consultas.length > 0;
  // La primera consulta en la que el comparendo dejó de registrarse.
  const constatado = exitoso ? (c.consultas.find(item => item.estado === "retirado")?.fecha ?? c.estadoDesde) : null;
  const diasAlResultado = constatado ? daysBetween(c.primerEnvio, constatado) : null;

  // Varias consultas seguidas con el mismo resultado se cuentan como una sola entrada, con su número y su rango.
  const consultasAgrupadas: Step[] = [];
  const previas = c.consultas.filter(item => item.estado !== "retirado");
  for (let index = 0; index < previas.length; ) {
    let end = index;
    while (end + 1 < previas.length && previas[end + 1].estado === previas[index].estado) end += 1;
    const first = previas[index], last = previas[end], total = end - index + 1;
    consultasAgrupadas.push({
      at: last.fecha,
      title: `Verificación: ${estadoLabel(first.estado).toLowerCase()}`,
      detail: `${last.valor !== null ? `Valor por pagar: ${formatMoney(last.valor)}` : "El comparendo sigue pendiente"}${total > 1 ? `. ${total} verificaciones con el mismo resultado desde el ${formatDay(first.fecha)}` : ""}`,
      kind: "consulta",
    });
    index = end + 1;
  }
  // Una hora que nadie registró no se muestra: la infracción sin hora y los envíos (que se registran por día) van como día.
  const medianoche = (at: string) => new Intl.DateTimeFormat("en-GB", { timeZone: "America/Bogota", hour: "2-digit", minute: "2-digit", hour12: false }).format(new Date(at)) === "00:00";
  const medio = (canal: string | null, radicado: string | null) => [canal, radicado ? `radicado ${radicado}` : ""].filter(Boolean).join(", ");
  const dia = (fecha: string) => `${fecha}T12:00:00-05:00`;
  const insistenciaDel = (at: string) => c.insistencias.find(item => dia(item.fecha) === at || formatDay(at) === formatDay(dia(item.fecha)));
  const steps: Step[] = [
    { at: c.fechaInfraccion, title: "Infracción", detail: `${c.codigo}. ${oraciones(c.descripcion)}`, kind: "hecho", day: medianoche(c.fechaInfraccion) },
    c.fechaNotificacion
      ? { at: `${c.fechaNotificacion}T12:00:00-05:00`, title: "Notificación del comparendo", detail: `${cuenta(daysBetween(c.fechaInfraccion, `${c.fechaNotificacion}T12:00:00-05:00`), "día", "días")} después de la infracción`, kind: "hecho", day: true }
      : { at: null, title: "Notificación del comparendo", detail: "Sin fecha de notificación registrada", kind: "pendiente" },
    {
      at: c.primerEnvio,
      title: "Derecho de petición enviado",
      detail: `${c.derecho}${c.comparendosDelDerecho > 1 ? `, que agrupa ${formatNumber(c.comparendosDelDerecho)} comparendos` : ""}. ${cuenta(daysBetween(c.fechaInfraccion, c.primerEnvio), "día", "días")} después de la infracción${medio(c.envio.canal, c.envio.radicado) ? `. ${medio(c.envio.canal, c.envio.radicado)}` : ""}`,
      kind: "envio", day: true,
    },
    // El envío inicial ya tiene su entrada («Derecho de petición enviado»): no se repite como «envío 1 de N».
    ...c.envios.flatMap((at, index): Step[] => {
      const insistencia = insistenciaDel(at);
      if (!insistencia && index === 0 && c.primerEnvio && at.slice(0, 10) === c.primerEnvio.slice(0, 10)) return [];
      return [{ at, title: insistencia ? `Insistencia: envío ${index + 1} de ${c.envios.length}` : `Seguimiento: envío ${index + 1} de ${c.envios.length}`, detail: `Derecho de petición ${c.derecho}${insistencia && medio(insistencia.canal, insistencia.radicado) ? `. ${medio(insistencia.canal, insistencia.radicado)}` : ""}`, kind: "envio", day: true }];
    }),
    ...(c.respuesta ? [{ at: dia(c.respuesta.fecha), title: "Respuesta de la autoridad", detail: `${c.respuesta.sentido && c.respuesta.sentido in SENTIDOS ? SENTIDOS[c.respuesta.sentido as Sentido] : "Respuesta registrada"}${c.respuesta.nota ? `: ${c.respuesta.nota}` : ""}`, kind: "hecho", day: true } satisfies Step] : []),
    ...consultasAgrupadas,
  ];
  const pagoTexto = c.pago === "NO"
    ? "La plataforma verificó que este comparendo no registra pago."
    : c.pago === "SI"
      ? "La plataforma verificó que este comparendo registra pago."
      : "Aún no hay información de pago para este comparendo.";
  // Orden cronológico; la notificación sin fecha va en su lugar natural, justo después de la infracción.
  const ordered = steps.filter(step => step.at).sort((a, b) => new Date(a.at!).getTime() - new Date(b.at!).getTime());
  const sinFecha = steps.filter(step => !step.at);
  const timeline = [ordered[0], ...sinFecha, ...ordered.slice(1)];

  return (
    <>
      <p className="crumb"><Link href="/comparendos" className="text-link">Comparendos</Link> / {c.numero}</p>

      <section className={`case${exitoso ? " case--ok" : ""}`}>
        <div className="case__main">
          <Link href={`/comparendos?${new URLSearchParams({ estado: porConfirmar ? "por_confirmar" : c.estado })}`} className="case__state" title="Ver todos los comparendos en este estado">{exitoso ? EXITOSO_LARGO : porConfirmar ? POR_CONFIRMAR_LABEL : c.estado === "pagado" ? "Pagado" : consultado ? estadoLabel(c.estado) : "Con derecho de petición enviado"}</Link>
          <h1 className="mono">{c.numero}</h1>
          <p className="case__lead">{c.codigo}. {oraciones(c.descripcion)}</p>
        </div>
        <dl className="case__figures">
          {exitoso ? (
            <>
              <div><dt>Ahorro</dt><dd>{formatMoney(c.ahorro) ?? "Sin valor de referencia"}</dd></div>
              {diasAlResultado !== null && <div><dt>Del envío al resultado</dt><dd>{formatNumber(diasAlResultado)} días</dd></div>}
            </>
          ) : porConfirmar ? (
            <>
              <div><dt>Ahorro por confirmar</dt><dd>{formatMoney(c.ahorroPorConfirmar) ?? "Sin valor de referencia"}</dd></div>
              <div><dt>Valor de la sanción</dt><dd>{formatMoney(c.valorReferencia) ?? "Sin dato"}</dd></div>
            </>
          ) : (
            <>
              <div><dt>Valor por pagar</dt><dd>{formatMoney(c.valor) ?? "Sin dato"}</dd></div>
              <div><dt>Valor de la sanción</dt><dd>{formatMoney(c.valorReferencia) ?? "Sin dato"}</dd></div>
            </>
          )}
        </dl>
      </section>

      <nav className="facts facts--links" aria-label="Datos del comparendo">
        <Link href={`/comparendos?${new URLSearchParams({ q: c.placa })}`}><span>Placa</span><strong>{c.placa}</strong><small>Ver los comparendos de esta placa</small></Link>
        <Link href={`/comparendos?${new URLSearchParams({ secretaria: c.secretaria })}`}><span>Secretaría</span><strong>{c.secretaria}</strong><small>Ver los comparendos de esta secretaría</small></Link>
        <Link href={`/comparendos?${new URLSearchParams({ q: c.derecho })}`}><span>Derecho de petición</span><strong>{c.derecho}</strong><small>{c.comparendosDelDerecho > 1 ? `Ver los ${formatNumber(c.comparendosDelDerecho)} comparendos que agrupa` : "Ver en el listado"}</small></Link>
        <Link href={`/comparendos?${new URLSearchParams({ codigo: c.codigo })}`}><span>Infracción</span><strong>{c.codigo}</strong><small>Ver los comparendos con esta infracción</small></Link>
        <a href="#linea-de-tiempo"><span>Envíos registrados</span><strong>{c.envios.length}</strong><small>Ir a la línea de tiempo</small></a>
        <a href={descarga(`/api/informes/comparendo/${id}.pdf`)} target="_blank" rel="noopener"><span>Informe</span><strong>PDF</strong><small>Abrir el informe de este comparendo</small></a>
      </nav>
      <p className="case__owner">{conPunto(`A nombre de ${c.infractor}`)} Valor de la sanción: {formatMoney(c.valorReferencia) ?? "sin dato"}{c.valorReferencia !== null && c.valorEstimado ? " (según la tarifa de la misma infracción)" : ""}.</p>

      <section className="panel" id="linea-de-tiempo">
        <div className="panel__head">
          <div>
            <p className="eyebrow">Línea de tiempo</p>
            <h2>Del comparendo al resultado</h2>
          </div>
          <div className="panel__actions">
            <a href={descarga(`/api/informes/comparendo/${id}.pdf`)} target="_blank" rel="noopener" className="button button--primary button--small">Informe en PDF</a>
            {puede && <button className="button button--ghost button--small" type="button" disabled={ahora.isPending} onClick={() => { setNotice(null); ahora.mutate({ id }); }}>
              {ahora.isPending ? "Verificando" : "Verificar ahora"}
            </button>}
          </div>
        </div>
        {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}
        <ol className="timeline">
          {timeline.map((step, index) => (
            <li key={index} className={`timeline__item timeline__item--${step.kind}`}>
              <time dateTime={step.at ?? undefined}>{!step.at ? "Sin fecha" : step.day ? formatDay(step.at) : formatDate(step.at)}</time>
              <strong>{step.title}</strong>
              {step.detail && <span>{step.detail}</span>}
            </li>
          ))}
          {(exitoso || porConfirmar || c.estado === "pagado") && (
            <li className={`timeline__item timeline__item--${c.pago ? "consulta" : "pendiente"}`}>
              <time>{c.pagoCorte ? `Información al ${formatDay(c.pagoCorte)}` : "Pendiente"}</time>
              <strong>Verificación de pago: {c.pago === "NO" ? "sin pago registrado" : c.pago === "SI" ? "pagado" : "pendiente"}</strong>
              <span>{pagoTexto}</span>
            </li>
          )}
          {exitoso ? (
            <li className="timeline__item timeline__item--exito">
              <time dateTime={constatado ?? undefined}>{formatDate(constatado)}</time>
              <strong>Resultado: {EXITOSO_LARGO.toLowerCase()}</strong>
              <span>
                Seguimiento: el comparendo ya no figura como pendiente
                {diasAlResultado !== null ? `, ${formatNumber(diasAlResultado)} días después del primer envío del derecho de petición` : ""}.
                {c.ahorro !== null ? ` Ahorro: ${formatMoney(c.ahorro)}.` : ""}
              </span>
            </li>
          ) : porConfirmar ? (
            <li className="timeline__item timeline__item--pendiente">
              <time dateTime={c.estadoDesde ?? undefined}>{formatDay(c.estadoDesde)}</time>
              <strong>Resultado: {POR_CONFIRMAR_LABEL.toLowerCase()}</strong>
              <span>El comparendo ya no figura como pendiente. {MOTIVO_POR_CONFIRMAR[c.motivoPorConfirmar ?? "pago_sin_verificar"]}</span>
            </li>
          ) : (
            <li className="timeline__item timeline__item--pendiente">
              <time>{consultado ? formatDay(c.estadoDesde) : "Pendiente"}</time>
              <strong>{consultado ? `Estado actual: ${estadoLabel(c.estado).toLowerCase()}` : "Verificación pendiente"}</strong>
              <span>{c.estado === "pagado" ? "El comparendo ya no figura como pendiente porque fue pagado; no cuenta como resultado del derecho de petición." : consultado ? "El comparendo sigue pendiente; el seguimiento continúa." : "Este comparendo aún no se ha verificado; no se supone ningún resultado."}</span>
            </li>
          )}
        </ol>
      </section>

      {exitoso && (
        <section className="panel">
          <p className="eyebrow">Fundamento legal</p>
          <h2>Por qué este resultado es efecto del derecho de petición</h2>
          <p className="panel__lead panel__lead--wide">
            El derecho de petición obligó a la secretaría de tránsito de {c.secretaria} a revisar el expediente y decidir de fondo
            (Constitución, artículo 23; Ley 1755 de 2015, artículo 14). Un comparendo deja de ser exigible cuando se paga o cuando
            la autoridad decide que ya no es exigible por alguna de estas causales; la que se aplicó consta en la respuesta de la secretaría.
          </p>
          <div className="causes causes--four">
            {CAUSALES.map(item => (
              <Link key={item.id} href={`/fundamento#${item.id}`} className="cause cause--link">
                <h3>{item.corto}</h3>
                <small>{item.norma}</small>
                <span className="cause__go">Leer la explicación</span>
              </Link>
            ))}
          </div>
        </section>
      )}
    </>
  );
}
