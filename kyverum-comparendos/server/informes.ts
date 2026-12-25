/**
 * Informes en PDF con la imagen de FLIT: uno por comparendo y uno general.
 * Las cifras salen de las mismas consultas que alimentan las pantallas, así el informe y el tablero nunca difieren.
 */
import type { Express, Request, Response } from "express";
import { EXITOSO_LARGO, MOTIVO_POR_CONFIRMAR, POR_CONFIRMAR_LABEL, estadoLabel } from "@shared/estados";
import { CAUSALES } from "@shared/fundamento";
import { db } from "./db";
import { COLOR, RADIO, TAM, antetitulo, logoFlit, nuevoDocumento, pastilla, pie, recuadros, tabla, titulo, type Columna, type Doc, type Recuadro } from "./pdfDiseno";
import { appRouter } from "./routers";
import { createContext } from "./trpc";

const M = 48; // margen de la hoja
const BOTTOM = 64;

export const number = (value: number) => Math.round(value).toLocaleString("es-CO");
export const money = (value: number | null) => (value === null ? "Pendiente" : `$ ${number(value)}`);
const dateTime = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeStyle: "short", timeZone: "America/Bogota" });
const dateOnly = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeZone: "America/Bogota" });
const cuenta = (n: number, uno: string, varios: string) => `${number(n)} ${n === 1 ? uno : varios}`;
export const when = (iso: string | null) => (iso ? dateTime.format(new Date(iso)) : "Sin fecha");
const day = (iso: string | null) => (iso ? dateOnly.format(new Date(iso)) : "Sin fecha");
export const short = (iso: string | null) => (iso ? new Date(iso).toLocaleDateString("es-CO", { timeZone: "America/Bogota" }) : "Sin fecha");
const diasTexto = (n: number) => `${number(n)} ${n === 1 ? "día" : "días"}`;

export const percent = (part: number, whole: number) => (whole ? `${((part / whole) * 100).toLocaleString("es-CO", { maximumFractionDigits: 1 })} %` : "0 %");
const daysBetween = (from: string, to: string) => Math.round((new Date(to).getTime() - new Date(from).getTime()) / 86_400_000);

export type { Doc };
export type Empresa = { nombre: string; nit: string } | null | undefined;

export function open(title: string): Doc {
  return nuevoDocumento({
    margins: { top: M, bottom: BOTTOM, left: M, right: M },
    info: { Title: title, Author: "FLIT", Subject: "Seguimiento de comparendos", Creator: "FLIT Seguimiento de comparendos", Producer: "FLIT" },
  });
}

const width = (doc: Doc) => doc.page.width - 2 * M;

/**
 * Encabezado institucional: el logo de FLIT, el antetítulo, el título con su subrayado, la pastilla de estado y el
 * resumen. Fondo blanco que pasa a cielo, con un círculo turquesa y un arco fino en la esquina, dentro de la tarjeta.
 */
export function cover(doc: Doc, eyebrow: string, title: string, lead: string, pill?: { text: string; ok: boolean }) {
  const w = width(doc), pad = 24, tw = w - 2 * pad - 90;
  const tamTitulo = title.length > 34 ? TAM.encabezado - 3 : TAM.encabezado;
  const altoTitulo = doc.font("b").fontSize(tamTitulo).heightOfString(title, { width: tw, lineGap: 1 });
  const altoLead = doc.font("r").fontSize(TAM.cuerpo - 0.5).heightOfString(lead, { width: tw, lineGap: 2 });
  const h = 58 + 12 + altoTitulo + 9 + (pill ? 30 : 12) + altoLead + 22;
  const y0 = M;
  const fondo = doc.linearGradient(M, 0, M + w, 0);
  fondo.stop(0, COLOR.blanco).stop(0.55, COLOR.blanco).stop(1, COLOR.cielo);
  doc.save();
  doc.roundedRect(M, y0, w, h, RADIO.cabecera).clip();
  doc.rect(M, y0, w, h).fill(fondo);
  doc.circle(M + w - 10, y0 - 8, 64).fill(COLOR.decorativo);
  doc.circle(M + w + 66, y0 + h + 36, 140).lineWidth(1.2).strokeColor(COLOR.lineaCielo).stroke();
  doc.restore();
  doc.roundedRect(M, y0, w, h, RADIO.cabecera).lineWidth(0.8).strokeColor(COLOR.borde).stroke();
  logoFlit(doc, M + pad, y0 + 22, 20);
  antetitulo(doc, eyebrow, M + pad, y0 + 58, tw);
  let y = titulo(doc, title, M + pad, doc.y + 3, tw, tamTitulo) + 10;
  if (pill) { pastilla(doc, pill.text, M + pad, y, pill.ok ? "ok" : "aviso"); y += 28; } else y += 4;
  doc.font("r").fontSize(TAM.cuerpo - 0.5).fillColor(COLOR.secundario).text(lead, M + pad, y, { width: tw, lineGap: 2 });
  doc.x = M;
  doc.y = y0 + h + 18;
}

export function need(doc: Doc, height: number) {
  if (doc.y + height > doc.page.height - doc.page.margins.bottom) doc.addPage();
}

export function heading(doc: Doc, eyebrow: string, title: string) {
  // El título nunca queda solo al pie: reserva su alto, el encabezado de la tabla y la primera fila.
  need(doc, 130);
  doc.moveDown(0.6);
  antetitulo(doc, eyebrow, M, doc.y, width(doc));
  doc.font("b").fontSize(TAM.titulo + 1).fillColor(COLOR.accion).text(title, M, doc.y + 2, { width: width(doc) });
  doc.moveDown(0.5);
}

export function paragraph(doc: Doc, text: string, color: string = COLOR.secundario) {
  doc.font("r").fontSize(TAM.cuerpo - 0.5).fillColor(color).text(text, M, doc.y, { width: width(doc), lineGap: 2.5, align: "left" });
  doc.moveDown(0.5);
}

/** Datos clave en recuadros cielo: etiqueta pequeña y cifra grande. */
export function tiles(doc: Doc, items: Recuadro[]) {
  recuadros(doc, M, width(doc), items, BOTTOM);
}

/** Tabla con cabecera hundida repetida en cada hoja. `width` en fracciones del ancho. */
export function table(doc: Doc, columns: Columna[], rows: string[][]) {
  tabla(doc, M, width(doc), columns, rows, BOTTOM);
  doc.moveDown(0.8);
}

/** Barras horizontales: magnitud en línea cielo y, encima, la parte exitosa en el color de acción. */
export function bars(doc: Doc, items: { label: string; total: number; part: number }[]) {
  const max = Math.max(1, ...items.map(item => item.total));
  const labelW = 150, valueW = 110, barW = width(doc) - labelW - valueW - 16;
  for (const item of items) {
    need(doc, 20);
    const y = doc.y;
    doc.font("b").fontSize(TAM.caption).fillColor(COLOR.texto).text(item.label, M, y + 2, { width: labelW, lineBreak: false, height: TAM.caption + 3 });
    doc.roundedRect(M + labelW + 8, y + 4, barW, 7, 3.5).fill(COLOR.hundida);
    const w = Math.max(2, (item.total / max) * barW);
    doc.roundedRect(M + labelW + 8, y + 4, w, 7, 3.5).fill(COLOR.lineaCielo);
    if (item.part > 0) doc.roundedRect(M + labelW + 8, y + 4, Math.max(2, (item.part / item.total) * w), 7, 3.5).fill(COLOR.accion);
    doc.font("r").fontSize(TAM.caption).fillColor(COLOR.secundario).text(item.part > 0 ? `${number(item.total)} · ${number(item.part)} ${item.part === 1 ? "exitoso" : "exitosos"}` : number(item.total), M + labelW + barW + 16, y + 2, { width: valueW, align: "right", lineBreak: false });
    doc.y = y + 18;
  }
  doc.x = M;
  doc.moveDown(0.6);
}

function legalSummary(doc: Doc, intro: string) {
  heading(doc, "Fundamento legal", "Por qué el derecho de petición retira un comparendo");
  paragraph(doc, intro);
  for (const item of CAUSALES) {
    doc.font("r").fontSize(TAM.caption + 0.5);
    const h = doc.heightOfString(item.texto, { width: width(doc) - 28, lineGap: 2 }) + doc.font("b").fontSize(TAM.cuerpo - 0.5).heightOfString(item.titulo, { width: width(doc) - 28 }) + doc.font("b").fontSize(TAM.micro + 0.5).heightOfString(item.norma, { width: width(doc) - 28 }) + 28;
    need(doc, h + 8);
    const y = doc.y;
    doc.roundedRect(M, y, width(doc), h, RADIO.recuadro).fill(COLOR.hundida);
    doc.font("b").fontSize(TAM.cuerpo - 0.5).fillColor(COLOR.texto).text(item.titulo, M + 14, y + 10, { width: width(doc) - 28 });
    doc.font("r").fontSize(TAM.caption + 0.5).fillColor(COLOR.secundario).text(item.texto, M + 14, doc.y + 2, { width: width(doc) - 28, lineGap: 2 });
    doc.font("b").fontSize(TAM.micro + 0.5).fillColor(COLOR.accion).text(item.norma, M + 14, doc.y + 4, { width: width(doc) - 28 });
    doc.x = M;
    doc.y = y + h + 8;
  }
  doc.font("r").fontSize(TAM.caption - 0.5).fillColor(COLOR.secundario).text("La causal aplicada en cada comparendo consta en la respuesta de la secretaría respectiva. Este resumen es informativo.", M, doc.y + 2, { width: width(doc) });
}

/** Pie de cada hoja con la empresa, el documento, la fecha de generación y la paginación; luego se entrega el PDF. */
export function finish(doc: Doc, res: Response, filename: string, documento: string, empresa: Empresa) {
  pie(doc, M, width(doc), { documento, empresa, logo: true });
  res.setHeader("Content-Type", "application/pdf");
  res.setHeader("Content-Disposition", `inline; filename="${filename}"`);
  res.setHeader("Cache-Control", "no-store");
  doc.pipe(res);
  doc.end();
}

type Api = ReturnType<typeof appRouter.createCaller>;

type Detalle = Awaited<ReturnType<Api["seguimiento"]["detalle"]>>;
type Ultima = { huella: string | null; fecha: Date } | undefined;

async function comparendoPdf(api: Api, id: number, res: Response) {
  const [c, me] = await Promise.all([api.seguimiento.detalle({ id }), api.auth.me()]);
  const last = await db().query<{ huella: string | null; fecha: Date }>(
    "SELECT detalle->>'huellaRespuesta' AS huella, consultado_at AS fecha FROM consultas WHERE comparendo_id = $1 ORDER BY consultado_at DESC LIMIT 1",
    [id],
  );
  comparendoDocumento(c, last.rows[0], me?.empresa, res);
}

/** El informe de un comparendo, con los datos ya consultados. */
export function comparendoDocumento(c: Detalle, ultima: Ultima, empresa: Empresa, res: Response) {
  // Solo el éxito confirmado se presenta como efecto del derecho de petición; el resto queda por confirmar.
  const exitoso = c.estado === "retirado" && c.confirmado;
  const porConfirmar = c.estado === "retirado" && !c.confirmado;
  const consultado = c.consultas.length > 0;
  const constatado = exitoso ? (c.consultas.find(item => item.estado === "retirado")?.fecha ?? c.estadoDesde) : null;
  const dias = constatado ? daysBetween(c.primerEnvio, constatado) : null;

  const doc = open(`Informe del comparendo ${c.numero}`);
  cover(doc, "Informe de seguimiento del comparendo", c.numero, `${c.codigo}. ${c.descripcion}`, {
    text: exitoso ? EXITOSO_LARGO : porConfirmar ? POR_CONFIRMAR_LABEL : consultado ? estadoLabel(c.estado) : "Con derecho de petición enviado",
    ok: exitoso,
  });

  tiles(doc, exitoso
    ? [
        { label: "Resultado", value: "Exitoso", tone: "ok", note: `Desde el ${short(constatado)}` },
        { label: "Ahorro", value: money(c.ahorro), tone: "ok", note: c.valorEstimado ? "Tarifa de la infracción" : "Valor de la sanción" },
        { label: "Del envío al resultado", value: dias === null ? "Sin dato" : `${number(dias)} días` },
        { label: "Envíos registrados", value: String(c.envios.length) },
      ]
    : [
        { label: "Estado", value: porConfirmar ? "Por confirmar" : consultado ? estadoLabel(c.estado) : "Sin verificar", tone: consultado ? "run" : undefined },
        porConfirmar ? { label: "Ahorro por confirmar", value: money(c.ahorroPorConfirmar) } : { label: "Valor por pagar", value: money(c.valor), tone: "run" },
        { label: "Valor de la sanción", value: money(c.valorReferencia) },
        { label: "Envíos registrados", value: String(c.envios.length) },
      ]);

  heading(doc, "Datos", "Identificación del comparendo");
  table(doc, [{ title: "Dato", width: 0.32 }, { title: "Valor", width: 0.68 }], [
    ["Número de comparendo", c.numero],
    ["Placa", c.placa],
    ["Secretaría de tránsito", c.secretaria],
    ["Infracción", `${c.codigo}. ${c.descripcion}`],
    ["A nombre de", c.infractor],
    ["Derecho de petición", `${c.derecho}${c.comparendosDelDerecho > 1 ? ` (agrupa ${number(c.comparendosDelDerecho)} comparendos)` : ""}`],
  ]);

  heading(doc, "Línea de tiempo", "Del comparendo al resultado");
  const steps: [string, string, string][] = [
    [when(c.fechaInfraccion), "Infracción", `${c.codigo}. ${c.descripcion}`],
    [c.fechaNotificacion ? day(`${c.fechaNotificacion}T12:00:00-05:00`) : "Sin fecha", "Notificación del comparendo", c.fechaNotificacion ? `${diasTexto(daysBetween(c.fechaInfraccion, `${c.fechaNotificacion}T12:00:00-05:00`))} después de la infracción` : "Sin fecha de notificación registrada"],
    [when(c.primerEnvio), "Derecho de petición enviado", `${c.derecho}. ${diasTexto(daysBetween(c.fechaInfraccion, c.primerEnvio))} después de la infracción`],
    ...c.envios.map((at, index): [string, string, string] => [when(at), `Seguimiento: envío ${index + 1} de ${c.envios.length}`, `Derecho de petición ${c.derecho}`]),
    ...c.consultas.filter(item => item.estado !== "retirado").slice(-3).map((item): [string, string, string] => [when(item.fecha), `Verificación: ${estadoLabel(item.estado).toLowerCase()}`, item.valor !== null ? `Valor por pagar: ${money(item.valor)}` : "El comparendo sigue pendiente"]),
    ...(exitoso || porConfirmar || c.estado === "pagado" ? [[c.pagoCorte ? `Información al ${day(c.pagoCorte)}` : "Pendiente", `Verificación de pago: ${c.pago === "NO" ? "sin pago registrado" : c.pago === "SI" ? "pagado" : "pendiente"}`, c.pago ? `La plataforma verificó que este comparendo ${c.pago === "NO" ? "no registra pago" : "registra pago"}.` : "Aún no hay información de pago para este comparendo."] as [string, string, string]] : []),
    exitoso
      ? [when(constatado), `Resultado: ${EXITOSO_LARGO.toLowerCase()}`, `El comparendo ya no figura como pendiente${dias !== null ? `, ${diasTexto(dias)} después del primer envío` : ""}.${c.ahorro !== null ? ` Ahorro: ${money(c.ahorro)}.` : ""}`]
      : porConfirmar
        ? [day(c.estadoDesde), `Resultado: ${POR_CONFIRMAR_LABEL.toLowerCase()}`, `El comparendo ya no figura como pendiente. ${MOTIVO_POR_CONFIRMAR[c.motivoPorConfirmar ?? "pago_sin_verificar"]}`]
        : [consultado ? day(c.estadoDesde) : "Pendiente", consultado ? `Estado actual: ${estadoLabel(c.estado).toLowerCase()}` : "Verificación pendiente", consultado ? "El comparendo sigue pendiente; el seguimiento continúa." : "Aún no se ha verificado este comparendo."],
  ];
  steps.forEach((step, index) => {
    const lastStep = index === steps.length - 1;
    const h = doc.font("r").fontSize(TAM.caption + 0.5).heightOfString(step[2], { width: width(doc) - 40 }) + doc.font("b").fontSize(TAM.cuerpo).heightOfString(step[1], { width: width(doc) - 40 }) + 22;
    need(doc, h);
    const y = doc.y;
    if (lastStep && exitoso) doc.roundedRect(M, y - 4, width(doc), h, RADIO.recuadro).fill(COLOR.cielo);
    if (!lastStep) doc.moveTo(M + 12, y + 10).lineTo(M + 12, y + h + 4).lineWidth(1.2).strokeColor(COLOR.borde).stroke();
    doc.circle(M + 12, y + 6, 4.5).fill(lastStep ? (exitoso ? COLOR.accion : COLOR.blanco) : index < 2 ? COLOR.accion : COLOR.lineaCielo);
    if (lastStep && !exitoso) doc.circle(M + 12, y + 6, 4.5).lineWidth(1).strokeColor(COLOR.terciario).stroke();
    doc.font("r").fontSize(TAM.micro + 0.5).fillColor(COLOR.secundario).text(step[0], M + 28, y, { width: width(doc) - 40 });
    doc.font("b").fontSize(TAM.cuerpo).fillColor(COLOR.accion).text(step[1], M + 28, doc.y + 1, { width: width(doc) - 40 });
    doc.font("r").fontSize(TAM.caption + 0.5).fillColor(COLOR.secundario).text(step[2], M + 28, doc.y + 1, { width: width(doc) - 40 });
    doc.x = M;
    doc.y = y + h;
  });

  if (exitoso) {
    legalSummary(doc, `El derecho de petición obligó a la secretaría de tránsito de ${c.secretaria} a revisar el expediente y decidir de fondo (Constitución, artículo 23; Ley 1755 de 2015, artículo 14). Un comparendo deja de ser exigible cuando se paga o cuando la autoridad así lo decide, por alguna de estas causales:`);
  }

  if (ultima) {
    need(doc, 50);
    doc.moveDown(0.8);
    antetitulo(doc, "Control del seguimiento", M, doc.y, width(doc));
    doc.font("r").fontSize(TAM.caption).fillColor(COLOR.secundario).text(`Verificaciones registradas: ${c.consultas.length}. Última verificación el ${short(ultima.fecha.toISOString())}${ultima.huella ? `. Código de verificación: ${ultima.huella.slice(0, 24)}` : ""}`, M, doc.y + 2, { width: width(doc) });
  }
  finish(doc, res, `comparendo-${c.numero}.pdf`, `Informe del comparendo ${c.numero}`, empresa);
}

export async function generalPdf(api: Api, res: Response) {
  const [data, me] = await Promise.all([api.seguimiento.resumen(), api.auth.me()]);
  const exitosos: Awaited<ReturnType<Api["seguimiento"]["lista"]>>["filas"] = [];
  for (let pagina = 1; pagina <= 500; pagina += 1) {
    const page = await api.seguimiento.lista({ estado: "retirado", pagina });
    exitosos.push(...page.filas);
    if (exitosos.length >= page.total || page.filas.length === 0) break;
  }

  const doc = open("Informe general de seguimiento de comparendos");
  cover(doc, "Informe general", "Seguimiento de comparendos", data.primerEnvio && data.ultimoEnvio ? `${cuenta(data.comparendos, "comparendo", "comparendos")} con derecho de petición enviado ante ${cuenta(data.secretarias, "secretaría", "secretarías")} de tránsito, entre el ${day(data.primerEnvio)} y el ${day(data.ultimoEnvio)}.` : "Aún no hay derechos de petición enviados en el seguimiento.", {
    text: `Efectividad ${percent(data.exitosos, data.consultados)}`,
    ok: true,
  });

  tiles(doc, [
    { label: EXITOSO_LARGO, value: number(data.exitosos), tone: "ok", note: `${percent(data.exitosos, data.consultados)} de ${number(data.consultados)} verificados` },
    { label: "Ahorro logrado", value: money(data.ahorro), tone: "ok", note: "Sanciones retiradas con verificación de que no se pagaron" },
    { label: "En proceso", value: number(data.enProceso), tone: "run", note: `${money(data.valorEnProceso)} por pagar` },
    { label: "Comparendos en seguimiento", value: number(data.comparendos), note: `${number(data.derechos)} derechos de petición` },
  ]);
  tiles(doc, [
    { label: "Envíos registrados", value: number(data.envios), note: `${(data.envios / Math.max(1, data.comparendos)).toLocaleString("es-CO", { maximumFractionDigits: 1 })} por comparendo` },
    { label: "Exitosos por confirmar", value: number(data.porConfirmar), note: data.porConfirmar ? `${money(data.ahorroPorConfirmar)} que aún no se cuentan como ahorro` : "Ninguno pendiente de verificar" },
    { label: "Del envío a la constatación", value: data.diasPromedio === null ? "Sin dato" : `${number(data.diasPromedio)} días`, note: "Promedio de los exitosos" },
    { label: "Última verificación", value: data.ultimaConsulta ? short(data.ultimaConsulta) : "Pendiente" },
  ]);

  heading(doc, "Dónde", "Resultados por secretaría de tránsito");
  bars(doc, data.mapa.slice(0, 12).map(item => ({ label: item.clave, total: item.total, part: item.exitosos })));

  heading(doc, "Línea de tiempo", "Derechos de petición por mes y su resultado");
  table(doc, [{ title: "Mes del primer envío", width: 0.4 }, { title: "Comparendos", width: 0.2, right: true }, { title: "Exitosos", width: 0.2, right: true }, { title: "Efectividad", width: 0.2, right: true }],
    data.porMes.map(item => [new Intl.DateTimeFormat("es-CO", { month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(`${item.clave}-15T12:00:00Z`)), number(item.total), number(item.exitosos), percent(item.exitosos, item.total)]));

  heading(doc, "Por qué", "Resultados por infracción");
  table(doc, [{ title: "Infracción", width: 0.62 }, { title: "Comparendos", width: 0.19, right: true }, { title: "Exitosos", width: 0.19, right: true }],
    data.porCodigo.map(item => [item.descripcion ? `${item.clave}. ${item.descripcion}` : item.clave, number(item.total), number(item.exitosos)]));

  doc.addPage();
  heading(doc, "Detalle", "Todas las secretarías de tránsito");
  table(doc, [{ title: "Secretaría", width: 0.34 }, { title: "Comparendos", width: 0.14, right: true }, { title: "Exitosos", width: 0.12, right: true }, { title: "En proceso", width: 0.13, right: true }, { title: "Ahorro", width: 0.13, right: true }, { title: "Por pagar", width: 0.14, right: true }],
    data.mapa.map(item => [item.clave, number(item.total), number(item.exitosos), number(item.proceso), money(item.ahorro), money(item.valor)]));

  if (exitosos.length > 0) {
    doc.addPage();
    heading(doc, "Evidencia", `Comparendos exitosos con derecho de petición (${number(exitosos.length)})`);
    table(doc, [{ title: "Comparendo", width: 0.27 }, { title: "Placa", width: 0.1 }, { title: "Secretaría", width: 0.2 }, { title: "Primer envío", width: 0.15 }, { title: "Resultado", width: 0.14 }, { title: "Ahorro", width: 0.14, right: true }],
      exitosos.map(row => [row.numero, row.placa, row.secretaria, new Date(row.primerEnvio).toLocaleDateString("es-CO", { timeZone: "America/Bogota" }), row.estadoDesde ? new Date(row.estadoDesde).toLocaleDateString("es-CO", { timeZone: "America/Bogota" }) : "", money(row.ahorro)]));
  }

  doc.addPage();
  legalSummary(doc, "El derecho de petición obliga a la secretaría de tránsito a revisar el expediente de cada comparendo y a decidir de fondo dentro de los quince días siguientes (Constitución, artículo 23; Ley 1755 de 2015, artículo 14). Un comparendo deja de ser exigible cuando se paga o cuando la autoridad así lo decide, por alguna de estas causales:");

  finish(doc, res, "informe-general-comparendos.pdf", "Informe general de seguimiento", me?.empresa);
}

/** Rutas de descarga. Exigen la misma sesión que las pantallas. */
export function registerInformes(app: Express) {
  const guarded = (work: (api: Api, req: Request, res: Response) => Promise<void>) => async (req: Request, res: Response) => {
    try {
      const ctx = await createContext({ req, res } as never);
      if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para descargar el informe."); return; }
      await work(appRouter.createCaller(ctx), req, res);
    } catch (error) {
      const notFound = (error as { code?: string }).code === "NOT_FOUND";
      console.warn("[informes] no se generó:", notFound ? "no existe" : ((error as Error).name ?? "error"));
      if (!res.headersSent) res.status(notFound ? 404 : 500).type("text").send(notFound ? "El comparendo no existe." : "No fue posible generar el informe.");
    }
  };
  app.get("/api/informes/general.pdf", guarded((api, _req, res) => generalPdf(api, res)));
  app.get("/api/informes/comparendo/:id.pdf", guarded(async (api, req, res) => {
    const id = Number(req.params.id);
    if (!Number.isInteger(id) || id <= 0 || id > 2_147_483_647) { res.status(404).type("text").send("El comparendo no existe."); return; }
    await comparendoPdf(api, id, res);
  }));
}
