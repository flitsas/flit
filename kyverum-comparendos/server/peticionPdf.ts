/**
 * Documento del derecho de petición en PDF: una carta formal de la empresa a la autoridad de tránsito, con sus hechos,
 * los fundamentos que aplican a los comparendos incluidos, las peticiones, los documentos que se exigen y el anexo.
 * Es un documento de la empresa, por eso no lleva la marca de la plataforma.
 */
import type { Express, Request, Response } from "express";
import { ARGUMENTOS, DOCUMENTOS_BASE } from "@shared/argumentos";
import { appRouter } from "./routers";
import { SIN_PAPELERIA, firmar, margenSuperior, membretar, papeleriaDelDocumento, type Papeleria } from "./papeleria";
import { COLOR, MARGEN_CARTA as M, TAM, antetitulo, encabezadoEmpresa, margenCarta, nitConDigito, nuevoDocumento, pie, redaccion, tabla, titulo } from "./pdfDiseno";
import { createContext } from "./trpc";

type Api = ReturnType<typeof appRouter.createCaller>;
type Detalle = Awaited<ReturnType<Api["peticiones"]["detalle"]>>;
const number = (value: number) => Math.round(value).toLocaleString("es-CO");
const money = (value: number | null) => (value === null ? "" : `$ ${number(value)}`);
const longDate = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeZone: "America/Bogota" });
const plainDay = (day: string | null) => (day ? `${day.slice(8, 10)}/${day.slice(5, 7)}/${day.slice(0, 4)}` : "");
const BLANCO = "______________________";
const lista = (items: string[]) => (items.length <= 1 ? items.join("") : `${items.slice(0, -1).join(", ")} y ${items[items.length - 1]}`);

export function peticionPdf(data: Detalle, res: Response, pap: Papeleria = SIN_PAPELERIA) {
  const doc = nuevoDocumento({
    margins: { top: pap.membrete ? margenSuperior(pap, M) : margenCarta(false), bottom: 72, left: M, right: M },
    info: { Title: `Derecho de petición ${data.codigo}`, Author: data.empresa.nombre, Subject: `Derecho de petición ante la autoridad de tránsito de ${data.secretaria}` },
  });
  res.setHeader("Content-Type", "application/pdf");
  res.setHeader("Content-Disposition", `inline; filename="derecho-de-peticion-${data.codigo}.pdf"`);
  res.setHeader("Cache-Control", "private, no-store");
  doc.pipe(res);

  const w = doc.page.width - 2 * M;
  const p = data.peticionario;
  const usados = ARGUMENTOS.filter(item => data.items.some(row => row.causales.includes(item.id)));
  const cuantos = (id: string) => data.items.filter(row => row.causales.includes(id)).length;
  const uno = data.items.length === 1;
  const { room, para, heading, numbered, apertura, lineaFirma } = redaccion(doc, M, w);

  // Encabezado: el nombre del documento y sus datos clave, y luego la carta.
  const fecha = longDate.format(new Date(data.enviado ?? data.creado));
  apertura(`Ante la autoridad de tránsito de ${data.secretaria}`, "Derecho de petición", [["Radicado interno", data.codigo], [uno ? "Comparendo" : "Comparendos", number(data.items.length)], ["Valor total", money(data.valor)], ["Fecha", fecha]]);
  doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(`${p.ciudad || BLANCO}, ${fecha}`, M, doc.y, { width: w });
  doc.moveDown(1.4);
  doc.text("Señores");
  // Con los datos del directorio el destinatario sale con su nombre oficial, su dirección y su correo.
  const destino = data.autoridad;
  doc.font("b").text((destino.nombreOficial || `Autoridad de tránsito de ${data.secretaria}`).toUpperCase(), { width: w });
  doc.font("r");
  if (!destino.nombreOficial) doc.text("Secretaría u organismo de tránsito competente");
  if (destino.direccion) doc.text(destino.direccion, { width: w });
  if (destino.correo) doc.text(destino.correo, { width: w });
  if (destino.ciudad) doc.text(destino.ciudad, { width: w });
  doc.moveDown(1.2);
  const refY = doc.y;
  doc.font("b").fillColor(COLOR.accion).text("Referencia:", M, refY, { width: 70 });
  doc.font("r").fillColor(COLOR.texto).text(
    `Derecho de petición (artículo 23 de la Constitución Política y Ley 1755 de 2015). ${uno ? "Comparendo" : `${number(data.items.length)} comparendos`} a nombre de ${data.empresa.nombre}, NIT ${nitConDigito(data.empresa.nit)}. Radicado interno ${data.codigo}.`,
    M + 70, refY, { width: w - 70, align: "justify", lineGap: 2.5 },
  );
  doc.moveDown(1.2);

  para(
    `${p.firmante || BLANCO}, ${p.documento ? `con documento de identificación ${p.documento}, ` : ""}en calidad de ${p.calidad || BLANCO} de ${data.empresa.nombre}, sociedad identificada con NIT ${nitConDigito(data.empresa.nit)}, ` +
    `en ejercicio del derecho fundamental de petición consagrado en el artículo 23 de la Constitución Política y desarrollado por la Ley 1755 de 2015, presento respetuosamente la siguiente petición, con fundamento en los hechos y las razones de derecho que se exponen a continuación.`,
  );

  heading("I. Hechos");
  const tecnologicos = usados.filter(item => ["propietario", "culpa", "notificacion", "equipo", "calibracion", "sin-autorizacion", "competencia"].includes(item.id)).map(item => item.letra);
  numbered([
    `${data.empresa.nombre} figura como propietaria inscrita ${uno ? "del vehículo relacionado" : "de los vehículos relacionados"} en el anexo de este escrito.`,
    `En el estado de cuenta de la sociedad ${uno ? "figura un comparendo" : `figuran ${number(data.items.length)} comparendos`} de esa autoridad, por un valor total de ${money(data.valor)}, ${uno ? "identificado" : "identificados"} en el anexo con su número, placa, fecha, infracción y valor.`,
    ...(tecnologicos.length ? [`${uno ? "El comparendo fue detectado" : `Los comparendos marcados en el anexo con ${tecnologicos.length === 1 ? "la letra" : "las letras"} ${lista(tecnologicos)} fueron detectados`} por medios tecnológicos y se ${uno ? "dirigió" : "dirigieron"} contra la sociedad en su condición de propietaria inscrita. La sociedad es una persona jurídica que no conduce ${uno ? "el vehículo" : "los vehículos"}: su tenencia la ${uno ? "tiene un tercero" : "tienen terceros"}.`] : []),
    `A la sociedad no le consta haber sido notificada en debida forma de ${uno ? "la actuación adelantada" : "las actuaciones adelantadas"} con ocasión de ${uno ? "ese comparendo" : "esos comparendos"}, ni conoce el contenido de ${uno ? "su expediente" : "sus expedientes"}.`,
    `Frente a cada comparendo concurren las razones que se indican en el anexo con una letra y que se desarrollan en el capítulo siguiente.`,
  ]);

  heading("II. Fundamentos de derecho");
  for (const item of usados) {
    room(90);
    doc.font("b").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(`${item.letra}. ${item.titulo}`, M, doc.y, { width: w });
    doc.font("r").fontSize(TAM.caption).fillColor(COLOR.secundario).text(`${item.norma}. Aplica a ${uno ? "el comparendo" : `${number(cuantos(item.id))} de los ${number(data.items.length)} comparendos`} del anexo.`, { width: w });
    doc.moveDown(0.35);
    for (const text of item.fundamento) para(text, 6);
    doc.moveDown(0.3);
  }

  heading("III. Peticiones");
  numbered([
    ...usados.map(item => `${item.peticion.replace(/\.$/, "")}, respecto de ${uno ? "el comparendo relacionado en el anexo" : `los comparendos marcados en el anexo con la letra ${item.letra}`}.`),
    `Como consecuencia de lo anterior, actualizar el estado de cuenta de la sociedad y retirar ${uno ? "el comparendo" : "los comparendos"} de los sistemas de información en los que ${uno ? "esté reportado" : "estén reportados"}, incluido el sistema nacional de información sobre multas y sanciones por infracciones de tránsito.`,
    `Expedir, a costa de la sociedad si a ello hubiere lugar, copia de los documentos que se relacionan en el capítulo IV, dentro del término de diez días previsto para las peticiones de documentos en el artículo 14 de la Ley 1437 de 2011.`,
    `En caso de negar total o parcialmente lo pedido, indicar de manera expresa y motivada, comparendo por comparendo, las razones de hecho y de derecho de la decisión y los recursos que proceden contra ella.`,
    `Resolver de fondo esta petición dentro de los quince días siguientes a su recepción, como lo ordena el artículo 14 de la Ley 1437 de 2011, sustituido por la Ley 1755 de 2015.`,
  ]);

  heading("IV. Documentos que se solicitan");
  para(`Con fundamento en el derecho de acceso a los documentos públicos, solicito copia de los siguientes, respecto de ${uno ? "el comparendo relacionado" : "cada uno de los comparendos relacionados"} en el anexo:`, 6);
  numbered([...new Set([...DOCUMENTOS_BASE, ...usados.flatMap(item => item.pruebas)])]);

  heading("V. Anexos");
  numbered([
    `Relación de ${uno ? "el comparendo" : `los ${number(data.items.length)} comparendos`} objeto de esta petición.`,
    "Certificado de existencia y representación legal de la sociedad.",
    ...(p.calidad && /apoderad/i.test(p.calidad) ? ["Poder otorgado al suscrito."] : []),
  ]);

  // La última sección viaja con el cierre y la firma: así la firma no queda sola en otra hoja.
  room(pap.firma ? 300 : 250);
  heading("VI. Notificaciones");
  para(`Recibiré la respuesta en ${lista([p.direccion ? `la dirección ${p.direccion}${p.ciudad ? `, ${p.ciudad}` : ""}` : `la dirección ${BLANCO}`, p.correo ? `el correo electrónico ${p.correo}` : `el correo electrónico ${BLANCO}`])}${p.telefono ? `. Teléfono de contacto: ${p.telefono}` : ""}. Autorizo expresamente la notificación por medios electrónicos.`);

  room(pap.firma ? 200 : 150);
  doc.moveDown(0.6);
  doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text("Atentamente,", M, doc.y);
  firmar(doc, pap, M);
  lineaFirma();
  doc.font("b").fillColor(COLOR.texto).text(p.firmante || BLANCO, M, doc.y, { width: w });
  doc.font("r").text(`${p.calidad || BLANCO}`, { width: w });
  doc.text(`${data.empresa.nombre}`, { width: w });
  doc.text(`NIT ${nitConDigito(data.empresa.nit)}`, { width: w });

  // Anexo: relación de comparendos
  doc.addPage();
  antetitulo(doc, `Radicado interno ${data.codigo}`, M, doc.page.margins.top, w);
  doc.y = titulo(doc, "ANEXO. RELACIÓN DE COMPARENDOS", M, doc.y + 3, w, TAM.titulo + 2) + 12;
  doc.font("r").fontSize(TAM.caption).fillColor(COLOR.secundario).text(`Derecho de petición ${data.codigo} ante la autoridad de tránsito de ${data.secretaria}. ${number(data.items.length)} ${uno ? "comparendo" : "comparendos"} por ${money(data.valor)}.`, M, doc.y, { width: w });
  doc.moveDown(0.3);
  doc.text(`Argumentos: ${usados.map(item => `${item.letra}, ${item.corto.toLowerCase()}`).join("; ")}.`, { width: w });
  doc.moveDown(0.8);
  tabla(doc, M, w, [{ title: "N.º", width: 0.05 }, { title: "Comparendo", width: 0.26 }, { title: "Placa", width: 0.1 }, { title: "Fecha", width: 0.14 }, { title: "Código", width: 0.1 }, { title: "Valor", width: 0.16, right: true }, { title: "Argumentos", width: 0.19 }],
    data.items.map((row, index) => [String(index + 1), row.numero, row.placa ?? "", plainDay(row.fecha), row.codigo ?? "", money(row.valor), ARGUMENTOS.filter(item => row.causales.includes(item.id)).map(item => item.letra).join(", ")]),
    doc.page.margins.bottom, 40);
  doc.moveDown(0.8);
  // La tabla dejó sitio para el total junto a su última fila; esto solo protege contra un cálculo distinto.
  if (doc.y + 26 > doc.page.height - doc.page.margins.bottom) { doc.addPage(); doc.y = doc.page.margins.top; }
  const total = `Total: ${money(data.valor)}`;
  doc.font("b").fontSize(TAM.caption);
  const anchoTotal = doc.widthOfString(total) + 28;
  doc.roundedRect(M + w - anchoTotal, doc.y, anchoTotal, 22, 11).fill(COLOR.cielo);
  doc.font("b").fontSize(TAM.caption).fillColor(COLOR.accion).text(total, M + w - anchoTotal, doc.y + 6.2, { width: anchoTotal, align: "center", lineBreak: false });

  // Membrete (o encabezado con el nombre de la empresa) y pie de cada página.
  pie(doc, M, w, { documento: `Derecho de petición ${data.codigo}`, empresa: data.empresa, logo: false }, () => {
    if (!pap.membrete) encabezadoEmpresa(doc, M, w, data.empresa);
    membretar(doc, pap, M, w, COLOR.secundario);
  });
  doc.end();
}

export function registerPeticiones(app: Express) {
  app.get("/api/peticiones/:id.pdf", async (req: Request, res: Response) => {
    try {
      const ctx = await createContext({ req, res } as never);
      if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para descargar el documento."); return; }
      const id = Number(req.params.id);
      if (!Number.isInteger(id) || id <= 0 || id > 2_147_483_647) { res.status(404).type("text").send("El derecho de petición no existe."); return; }
      const data = await appRouter.createCaller(ctx).peticiones.detalle({ id });
      peticionPdf(data, res, ctx.empresaId === null ? SIN_PAPELERIA : await papeleriaDelDocumento(ctx.empresaId, data.papeleriaId));
    } catch (error) {
      const code = (error as { code?: string }).code;
      const notFound = code === "NOT_FOUND" || code === "PRECONDITION_FAILED";
      console.warn("[peticiones] no se generó el documento:", notFound ? "no existe" : ((error as Error).name ?? "error"));
      if (!res.headersSent) res.status(notFound ? 404 : 500).type("text").send(notFound ? "El derecho de petición no existe." : "No fue posible generar el documento.");
    }
  });
}
