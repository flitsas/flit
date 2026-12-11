import { Link } from "wouter";
import { oraciones } from "@shared/textos";
import { SENTIDOS, type Sentido } from "@shared/argumentos";
import { RECOBRO } from "@shared/contratos";
import { TRASLADO } from "@shared/traslado";
import { descarga, formatDate, formatDay, formatMoney, formatPlainDay, trpc } from "../lib/trpc";
import { Camaras } from "./ficha/Camaras";
import { Consejo } from "./ficha/Consejo";

/** Ficha de un comparendo de la cartera: sus datos, lo que se puede alegar y en qué va su gestión. */
export function FichaCartera({ numero }: { numero: string }) {
  const valido = /^[A-Za-z0-9-]{4,40}$/.test(numero);
  const query = trpc.flota.detalle.useQuery({ numero }, { enabled: valido, retry: false });

  if (!valido || (query.isError && !query.data)) {
    return (
      <section className="panel">
        <h1>Este comparendo no existe</h1>
        <p className="panel__lead">No está entre los comparendos de la empresa que estás viendo. <Link href="/flota" className="text-link">Volver a la flota</Link></p>
      </section>
    );
  }
  if (query.isLoading) return <p className="panel" role="status">Cargando el comparendo</p>;
  const c = query.data!;
  const estado = !c.figura ? (c.pago === "SI" ? "Pagado" : c.motivo === "probable_volante" ? "Probable pago: tenía liquidación generada" : c.motivo === "probable_saldo" ? "Probable pago del saldo" : c.pago === "NO" ? "Salió sin pago registrado" : "Ya no está pendiente") : c.coactivo ? "En cobro coactivo" : c.cartera ?? c.estado ?? "Pendiente";
  const pasos: { at: string | null; dia?: boolean; titulo: string; detalle?: string; tipo: string }[] = [
    { at: c.fecha, dia: true, titulo: "Infracción", detalle: [c.codigo, c.electronico === true ? "detectada por cámara" : c.electronico === false ? "impuesta en vía" : null].filter(Boolean).join(", "), tipo: "consulta" },
    ...(c.notificacion ? [{ at: c.notificacion, dia: true, titulo: "Notificación registrada", tipo: "consulta" }] : []),
    ...(c.fechaResolucion || c.resolucion ? [{ at: c.fechaResolucion, dia: true, titulo: "Resolución sancionatoria", detalle: c.resolucion ?? undefined, tipo: "consulta" }] : []),
    ...(c.fechaCoactivo || c.coactivo ? [{ at: c.fechaCoactivo, dia: true, titulo: "Cobro coactivo", detalle: c.coactivo ?? undefined, tipo: "pendiente" }] : []),
    { at: c.desde, titulo: "Entró al control de la plataforma", tipo: "consulta" },
    ...(c.figura && c.enPago ? [{ at: c.visto, titulo: "Tiene un pago en línea en curso", tipo: "consulta" }] : []),
    ...(c.figura && c.conLiquidacion ? [{ at: c.visto, titulo: "Tiene una liquidación de pago generada", tipo: "consulta" }] : []),
    ...(c.pagoRegistrado ? [{ at: c.pagoRegistrado.registrado, titulo: "Pago registrado por la empresa", detalle: [c.pagoRegistrado.fecha ? `Pagado el ${formatPlainDay(c.pagoRegistrado.fecha)}` : "", formatMoney(c.pagoRegistrado.valor) ?? "", c.pagoRegistrado.quien ? `registrado por ${c.pagoRegistrado.quien}` : ""].filter(Boolean).join(", ") || undefined, tipo: "envio" }] : []),
    ...(c.decisionPago ? [{ at: c.decisionPago.decidido, titulo: c.decisionPago.estado === "aprobada" ? "Pago aprobado" : "Pago rechazado", detalle: [c.decisionPago.quien ? `Por ${c.decisionPago.quien}` : "", c.decisionPago.nota ? `Nota: ${c.decisionPago.nota}` : ""].filter(Boolean).join(". ") || undefined, tipo: c.decisionPago.estado === "aprobada" ? "consulta" : "pendiente" }] : []),
    ...(c.peticion ? [{ at: c.peticion.estado === "enviado" ? c.peticion.enviado : c.peticion.creada, titulo: c.peticion.estado === "enviado" ? "Derecho de petición enviado" : "Derecho de petición generado, por enviar", detalle: c.peticion.codigo, tipo: c.peticion.estado === "enviado" ? "envio" : "pendiente" }] : []),
    ...(c.peticion?.respuesta ? [{ at: c.peticion.respuesta, dia: true, titulo: "Respuesta de la autoridad", detalle: c.peticion.sentido ? SENTIDOS[c.peticion.sentido as Sentido] : undefined, tipo: "consulta" }] : []),
    ...(c.salio ? [{ at: c.salio, titulo: estado, tipo: "exito" }] : [{ at: c.visto, titulo: "Última verificación: sigue pendiente", tipo: "pendiente" }]),
  ];
  const secretaria = c.secretaria ?? "";

  return (
    <>
      <p className="crumb"><Link href="/flota" className="text-link">Flota</Link> / {c.numero}</p>

      <section className={`case${c.figura ? "" : " case--ok"}`}>
        <div className="case__main">
          <Link href={c.figura ? "/flota" : "/flota?ver=resueltos"} className="case__state" title="Ver todos los comparendos en este estado">{estado}</Link>
          <h1 className="mono page-title">{c.numero}</h1>
          <p className="case__lead">{c.codigo ?? "Sin código"}{c.descripcion ? `. ${oraciones(c.descripcion)}` : ""}</p>
        </div>
        <dl className="case__figures">
          <div><dt>{c.figura ? "Valor por pagar" : "Valor que tenía"}</dt><dd>{formatMoney(c.pagar) ?? "Sin dato"}</dd></div>
          <div><dt>Valor de la sanción</dt><dd>{formatMoney(c.infraccion ?? c.valor) ?? "Sin dato"}</dd></div>
          {c.abonado !== null && <div><dt>Ya pagado</dt><dd>{formatMoney(c.abonado)}</dd></div>}
        </dl>
      </section>

      {c.figura && c.pagoRegistrado && (
        <p className="notice notice--ok" role="status">
          La empresa registró el pago de este comparendo el {formatDay(c.pagoRegistrado.registrado)}{c.pagoRegistrado.fecha ? `, con fecha de pago del ${formatPlainDay(c.pagoRegistrado.fecha)}` : ""}{c.pagoRegistrado.valor !== null ? ` por ${formatMoney(c.pagoRegistrado.valor)}` : ""}. Sigue figurando pendiente hasta que la fuente confirme el pago: no lo pagues de nuevo. <Link href="/pagos" className="text-link">Ver los pagos registrados</Link>
        </p>
      )}

      {c.recomendacion && <Consejo numero={c.numero} rec={c.recomendacion} comparendoId={c.comparendoId} peticion={c.peticion} argumento={c.argumentos[0]?.id ?? ""} solicitud={c.solicitudPago} decision={c.decisionPago} registrado={c.pagoRegistrado !== null} debe={Boolean(c.figura && (c.pagar ?? 0) > 0)} />}

      <nav className="facts facts--links" aria-label="Datos del comparendo">
        {c.placa && <Link href={`/estadisticas?${new URLSearchParams({ placa: c.placa })}`}><span>Placa</span><strong>{c.placa}</strong><small>Ver la ficha del vehículo</small></Link>}
        {secretaria && <Link href={`/secretarias?${new URLSearchParams({ q: secretaria })}`}><span>Autoridad de tránsito</span><strong>{secretaria}</strong><small>{c.autoridad.correo || (c.autoridad.ventanilla ? "Recibe por ventanilla virtual" : "Ver sus datos de contacto")}</small></Link>}
        {c.codigo && <Link href={`/flota?${new URLSearchParams({ codigo: c.codigo })}`}><span>Infracción</span><strong>{c.codigo}</strong><small>Ver los comparendos con esta infracción</small></Link>}
        {c.contrato && <Link href={`/recobro?${new URLSearchParams({ ...(c.contrato.recobro === "por_cobrar" ? {} : { estado: c.contrato.recobro }), q: c.contrato.referencia })}`}><span>Contrato en la fecha</span><strong>{c.contrato.referencia}</strong><small>Recobro: {RECOBRO[c.contrato.recobro].toLowerCase()}</small></Link>}
        {(c.traslado.estado || c.traslado.elegible) && <Link href={`/cambio-de-infractor?${new URLSearchParams({ ...(c.traslado.estado ? { ver: c.traslado.estado === "rechazado" ? "rechazados" : c.traslado.estado === "aprobado" ? "trasladados" : "tramite" } : c.traslado.tramo === "25" ? { ver: "con25" } : c.traslado.tramo === "sin_descuento" ? { ver: "sin_descuento" } : {}), q: c.numero })}`}><span>Cambio de infractor</span><strong>{c.traslado.estado ? TRASLADO[c.traslado.estado].split(",")[0] : c.traslado.tramo === "sin_descuento" ? "Posible, ya sin descuento" : `Posible con ${c.traslado.tramo} % de descuento`}</strong><small>{c.traslado.estado ? "Ver su trámite" : c.traslado.dias !== null ? (c.traslado.dias === 0 ? "El descuento vence hoy" : `${c.traslado.dias === 1 ? "Queda 1 día hábil" : `Quedan ${c.traslado.dias} días hábiles`} de descuento`) : "El conductor puede asumirlo"}</small></Link>}
        {c.lugar && <Link href={`/puntos?${new URLSearchParams({ autoridad: secretaria })}`}><span>Lugar de la infracción</span><strong>{c.lugar}</strong><small>Ver los puntos de fotodetección de esta autoridad</small></Link>}
        <a href="#linea-de-tiempo"><span>Fecha de la infracción</span><strong>{formatPlainDay(c.fecha) ?? "Sin fecha"}</strong><small>Ir a la línea de tiempo</small></a>
        {c.comparendoId
          ? <Link href={`/comparendos/${c.comparendoId}`}><span>Seguimiento</span><strong>En seguimiento</strong><small>Ver su seguimiento completo</small></Link>
          : c.peticion
            ? <a href={descarga(`/api/peticiones/${c.peticion.id}.pdf`)} target="_blank" rel="noopener"><span>Derecho de petición</span><strong>{c.peticion.codigo}</strong><small>Abrir el documento en PDF</small></a>
            : c.argumentos.length > 0
              ? <Link href={`/peticiones?${new URLSearchParams({ arg: c.argumentos[0].id })}`}><span>Derecho de petición</span><strong>Sin generar</strong><small>Ir a generar los documentos</small></Link>
              : <div className="facts__plain"><span>Derecho de petición</span><strong>Sin argumento aplicable</strong><small>Hoy no hay qué pedir sobre este comparendo</small></div>}
      </nav>

      {c.autorizacion && <Camaras fecha={c.fecha} codigo={c.codigo} autoridad={secretaria} cruce={c.autorizacion} />}

      <section className="panel" id="linea-de-tiempo">
        <p className="eyebrow">Línea de tiempo</p>
        <h2>Qué ha pasado con este comparendo</h2>
        <ol className="timeline">
          {pasos.map((step, index) => (
            <li key={index} className={`timeline__item timeline__item--${step.tipo}`}>
              <time dateTime={step.at ?? undefined}>{!step.at ? "Sin fecha" : step.dia ? formatPlainDay(step.at) : formatDate(step.at)}</time>
              <strong>{step.titulo}</strong>
              {step.detalle && <span>{step.detalle}</span>}
            </li>
          ))}
        </ol>
      </section>

      <section className="panel">
        <p className="eyebrow">Argumentos</p>
        <h2>{c.argumentos.length > 0 ? "Qué se puede alegar contra este comparendo" : "Aún no hay un argumento aplicable"}</h2>
        {c.argumentos.length === 0 ? (
          <p className="panel__lead">Por sus datos (fecha, tipo de infracción y forma en que se impuso) ninguna causal aplica todavía. La plataforma lo vuelve a revisar en cada verificación.</p>
        ) : (
          <ul className="args">
            {c.argumentos.map(item => (
              <li key={item.id}>
                <span className="args__letter" aria-hidden="true">{item.letra}</span>
                <div>
                  <strong>{item.titulo}</strong>
                  <p>{item.condicion}.</p>
                  <p><b>Se pide:</b> {item.peticion}</p>
                  <small>{item.norma}</small>
                </div>
                <Link href={`/fundamento#${item.id === "culpa" ? "propietario" : item.id === "notificacion" || item.id === "equipo" || item.id === "calibracion" || item.id === "sin-autorizacion" || item.id === "competencia" ? "debido-proceso" : item.id === "prescripcion-cobro" ? "prescripcion" : item.id}`} className="text-link">Fundamento</Link>
              </li>
            ))}
          </ul>
        )}
        {c.peticion && <p className="panel__foot">Incluido en el derecho de petición {c.peticion.codigo}{c.peticion.estado === "enviado" && c.peticion.enviado ? `, enviado el ${formatDay(c.peticion.enviado)}` : ", aún sin enviar"}.</p>}
      </section>
    </>
  );
}
