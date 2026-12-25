/**
 * Insistencia: cuando el término de un derecho de petición vence sin respuesta, la empresa reitera la petición.
 * Aquí está el documento en PDF y el registro del nuevo envío, que queda en la línea de tiempo de cada comparendo.
 */
import type { Express, Request, Response } from "express";
import { TERMINO_PETICION, habilesEntre, sumarHabiles } from "@shared/habiles";
import { db } from "./db";
import { appRouter } from "./routers";
import { peticionarioDe } from "./peticiones";
import { SIN_PAPELERIA, firmar, margenSuperior, membretar, papeleriaDe, type Papeleria } from "./papeleria";
import { COLOR, MARGEN_CARTA as M, TAM, encabezadoEmpresa, margenCarta, nitConDigito, nuevoDocumento, pie, redaccion } from "./pdfDiseno";
import { createContext } from "./trpc";

const BLANCO = "______________________";
const longDate = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeZone: "America/Bogota" });
const largo = (dia: string) => longDate.format(new Date(`${dia}T12:00:00-05:00`));
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const number = (value: number) => Math.round(value).toLocaleString("es-CO");

type Api = ReturnType<typeof appRouter.createCaller>;
type Detalle = Awaited<ReturnType<Api["peticiones"]["detalle"]>>;

export function insistenciaPdf(data: Detalle, res: Response, pap: Papeleria = SIN_PAPELERIA) {
  const enviado = new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date(data.enviado!));
  const vence = sumarHabiles(enviado, TERMINO_PETICION);
  const hoy = hoyBogota();
  const p = data.peticionario;
  const uno = data.items.length === 1;
  const doc = nuevoDocumento({ margins: { top: pap.membrete ? margenSuperior(pap, M) : margenCarta(false), bottom: 72, left: M, right: M }, info: { Title: `Insistencia del derecho de petición ${data.codigo}`, Author: data.empresa.nombre } });
  res.setHeader("Content-Type", "application/pdf");
  res.setHeader("Content-Disposition", `inline; filename="insistencia-${data.codigo}.pdf"`);
  res.setHeader("Cache-Control", "private, no-store");
  doc.pipe(res);
  const w = doc.page.width - 2 * M;
  const { room, para: parrafo, heading, numbered, apertura, lineaFirma } = redaccion(doc, M, w);
  const para = (text: string) => parrafo(text, 8.4);

  apertura(`Ante la autoridad de tránsito de ${data.secretaria}`, "Insistencia del derecho de petición", [["Derecho de petición", data.codigo], ["Radicado", data.radicado || "Sin radicado registrado"], ["Presentado", largo(enviado)], ["Término vencido", largo(vence)]]);
  doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(`${p.ciudad || BLANCO}, ${largo(hoy)}`, M, doc.y, { width: w });
  doc.moveDown(1.4);
  doc.text("Señores");
  doc.font("b").text((data.autoridad.nombreOficial || `Autoridad de tránsito de ${data.secretaria}`).toUpperCase(), { width: w });
  doc.font("r");
  if (data.autoridad.direccion) doc.text(data.autoridad.direccion, { width: w });
  if (data.autoridad.correo) doc.text(data.autoridad.correo, { width: w });
  if (data.autoridad.ciudad) doc.text(data.autoridad.ciudad, { width: w });
  doc.moveDown(1.2);
  const refY = doc.y;
  doc.font("b").fillColor(COLOR.accion).text("Referencia:", M, refY, { width: 70 });
  doc.font("r").fillColor(COLOR.texto).text(`Insistencia. Derecho de petición ${data.codigo}${data.radicado ? `, radicado ${data.radicado}` : ""}, presentado el ${largo(enviado)}, sobre ${uno ? "un comparendo" : `${number(data.items.length)} comparendos`} a nombre de ${data.empresa.nombre}, NIT ${nitConDigito(data.empresa.nit)}.`, M + 70, refY, { width: w - 70, align: "justify", lineGap: 2.5 });
  doc.moveDown(1.2);

  para(`${p.firmante || BLANCO}, en calidad de ${p.calidad || BLANCO} de ${data.empresa.nombre}, reitero respetuosamente la petición de la referencia, que a la fecha no ha sido resuelta.`);

  heading("I. Hechos");
  numbered([
    `El ${largo(enviado)} la sociedad presentó ante esa autoridad el derecho de petición ${data.codigo}${data.canal ? `, por ${data.canal.toLowerCase()}` : ""}${data.radicado ? `, al que se asignó el radicado ${data.radicado}` : ""}.`,
    `El término para resolverlo venció el ${largo(vence)}. A la fecha ${Math.max(0, habilesEntre(vence, hoy)) === 1 ? "ha transcurrido 1 día hábil" : `han transcurrido ${number(Math.max(0, habilesEntre(vence, hoy)))} días hábiles`} desde ese vencimiento sin que la sociedad haya recibido respuesta de fondo.`,
    `Tampoco se ha informado a la sociedad una prórroga del término ni los motivos de la demora.`,
  ]);

  heading("II. Fundamentos de derecho");
  para("El artículo 23 de la Constitución Política reconoce el derecho a presentar peticiones respetuosas a las autoridades «y a obtener pronta resolución». El artículo 14 de la Ley 1437 de 2011, sustituido por la Ley 1755 de 2015, dispone que «toda petición deberá resolverse dentro de los quince (15) días siguientes a su recepción», y que la prórroga solo procede si se informa antes del vencimiento y «no podrá exceder del doble del inicialmente previsto».");
  para("Respecto de los documentos solicitados, el numeral 1 del mismo artículo establece que, si en diez días no se ha dado respuesta, «se entenderá, para todos los efectos legales, que la respectiva solicitud ha sido aceptada y, por consiguiente, la administración ya no podrá negar la entrega de dichos documentos al peticionario, y como consecuencia las copias se entregarán dentro de los tres (3) días siguientes».");
  para("El artículo 31 de la Ley 1437 de 2011 señala que «la falta de atención a las peticiones y a los términos para resolver» constituye falta para el servidor público.");

  heading("III. Peticiones");
  numbered([
    `Resolver de fondo, de manera inmediata y comparendo por comparendo, el derecho de petición ${data.codigo}, cuyo texto y anexo se adjuntan de nuevo.`,
    "Entregar dentro de los tres días siguientes las copias de los documentos solicitados en esa petición, respecto de los cuales operó la aceptación prevista en el numeral 1 del artículo 14 de la Ley 1437 de 2011.",
    "Informar el nombre y el cargo del funcionario responsable de resolver la petición y la fecha en que se dará respuesta.",
  ]);
  para("De persistir la falta de respuesta, la sociedad acudirá a los mecanismos constitucionales y legales previstos para la protección del derecho de petición y pondrá los hechos en conocimiento de la autoridad disciplinaria.");

  heading("IV. Anexos");
  numbered([`Copia del derecho de petición ${data.codigo} con su relación de ${uno ? "un comparendo" : `${number(data.items.length)} comparendos`}.`, "Constancia de su presentación."]);

  // La última sección viaja con el cierre y la firma: así la firma no queda sola en otra hoja.
  room(pap.firma ? 300 : 250);
  heading("V. Notificaciones");
  para(`Recibiré la respuesta en ${p.direccion ? `la dirección ${p.direccion}${p.ciudad ? `, ${p.ciudad}` : ""}` : `la dirección ${BLANCO}`} y en ${p.correo ? `el correo electrónico ${p.correo}` : `el correo electrónico ${BLANCO}`}. Autorizo expresamente la notificación por medios electrónicos.`);

  // El cierre y la firma van juntos en la misma hoja.
  room(pap.firma ? 200 : 150);
  doc.moveDown(0.6);
  doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text("Atentamente,", M, doc.y);
  firmar(doc, pap, M);
  lineaFirma();
  doc.font("b").fillColor(COLOR.texto).text(p.firmante || BLANCO, M, doc.y, { width: w });
  doc.font("r").text(p.calidad || BLANCO, { width: w }).text(data.empresa.nombre, { width: w }).text(`NIT ${nitConDigito(data.empresa.nit)}`, { width: w });

  pie(doc, M, w, { documento: `Insistencia del derecho de petición ${data.codigo}`, empresa: data.empresa, logo: false }, () => {
    if (!pap.membrete) encabezadoEmpresa(doc, M, w, data.empresa);
    membretar(doc, pap, M, w, COLOR.secundario);
  });
  doc.end();
}

export function registerInsistencia(app: Express) {
  app.get("/api/peticiones/:id/insistencia.pdf", async (req: Request, res: Response) => {
    try {
      const ctx = await createContext({ req, res } as never);
      if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para descargar el documento."); return; }
      const id = Number(req.params.id);
      const data = Number.isInteger(id) && id > 0 && id <= 2_147_483_647 ? await appRouter.createCaller(ctx).peticiones.detalle({ id }) : null;
      if (!data || data.estado !== "enviado" || !data.enviado) { res.status(404).type("text").send("Este derecho de petición no se ha enviado."); return; }
      // La insistencia procede cuando el término venció sin respuesta; antes, el escrito afirmaría algo que no ha pasado.
      const { rows: [plazo] } = await db().query<{ enviado: string; respondida: boolean; hoy: string }>(
        "SELECT to_char(enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS enviado, respuesta_at IS NOT NULL AS respondida, to_char(now() AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS hoy FROM peticiones WHERE id = $1",
        [data.id],
      );
      if (plazo?.respondida) { res.status(409).type("text").send("La autoridad ya respondió este derecho de petición: no corresponde insistir."); return; }
      const vence = plazo ? sumarHabiles(plazo.enviado, TERMINO_PETICION) : null;
      if (!plazo || !vence || plazo.hoy <= vence) {
        const [a, m, d] = (vence ?? "").split("-");
        res.status(409).type("text").send(vence ? `El término para responder vence el ${d}/${m}/${a}. La insistencia procede desde el día hábil siguiente si no hay respuesta.` : "Este derecho de petición no se ha enviado.");
        return;
      }
      // El escrito de insistencia es un documento nuevo con fecha de hoy: lleva el firmante y la papelería vigentes, juntos.
      const { rows: [empresa] } = await db().query<{ peticionario: unknown }>("SELECT peticionario FROM empresas WHERE id = $1", [ctx.empresaId]);
      insistenciaPdf({ ...data, peticionario: peticionarioDe(empresa?.peticionario) }, res, ctx.empresaId === null ? SIN_PAPELERIA : await papeleriaDe(ctx.empresaId));
    } catch (error) {
      const notFound = ["NOT_FOUND", "PRECONDITION_FAILED"].includes((error as { code?: string }).code ?? "");
      if (!res.headersSent) res.status(notFound ? 404 : 500).type("text").send(notFound ? "El derecho de petición no existe." : "No fue posible generar el documento.");
    }
  });
}
