/**
 * Carta de cambio de infractor: la solicitud de la empresa propietaria a la autoridad de tránsito y, en la misma
 * pieza, la aceptación del conductor. Sale una carta por autoridad. Es un documento de la empresa: lleva su membrete
 * y su firma, no la marca de la plataforma. El PDF se guarda cifrado con el trámite (ver migración 0034); los datos
 * del conductor no se guardan sueltos.
 */
import { firmar, margenSuperior, membretar, type Papeleria } from "./papeleria";
import { COLOR, MARGEN_CARTA as M, TAM, encabezadoEmpresa, margenCarta, nitConDigito, nuevoDocumento, pie, redaccion, tabla } from "./pdfDiseno";

const BLANCO = "______________________";
const longDate = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeZone: "America/Bogota" });
const dia = (value: string | null) => (value && value > "1950-01-01" ? `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}` : "Sin dato");
const TIPOS: Record<string, string> = { CC: "cédula de ciudadanía", CE: "cédula de extranjería", PPT: "permiso por protección temporal", PA: "pasaporte" };

export type Conductor = { nombre: string; tipo: "CC" | "CE" | "PPT" | "PA"; documento: string; licencia: string; categoria: string; correo: string; telefono: string; direccion: string };
type Comparendo = { numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; notificacion: string | null; contrato: string | null; oficial: string | null; direccion: string | null; ciudad: string | null; correo: string | null };
type Datos = { empresa: { nombre: string; nit: string; peticionario: Record<string, string> | null }; comparendos: Comparendo[]; conductor: Conductor; papeleria: Papeleria };

/** Arma la carta y devuelve el PDF completo, para guardarlo con el trámite y entregarlo. */
export function cartaPdf(data: Datos): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    try { escribirCarta(data, resolve, reject); } catch (error) { reject(error as Error); }
  });
}

function escribirCarta(data: Datos, resolve: (pdf: Buffer) => void, reject: (error: Error) => void) {
  const pap = data.papeleria, p = data.empresa.peticionario ?? {}, c = data.conductor;
  const doc = nuevoDocumento({ margins: { top: pap.membrete ? margenSuperior(pap, M) : margenCarta(false), bottom: 72, left: M, right: M }, info: { Title: "Solicitud de cambio de infractor", Author: data.empresa.nombre } });
  const trozos: Buffer[] = [];
  doc.on("data", (trozo: Buffer) => trozos.push(trozo));
  doc.on("end", () => resolve(Buffer.concat(trozos)));
  doc.on("error", reject);
  const w = doc.page.width - 2 * M;
  const nit = nitConDigito(data.empresa.nit);
  const { room, para, heading, apertura, lineaFirma } = redaccion(doc, M, w);
  const identidad = `${c.nombre}, con ${TIPOS[c.tipo]} número ${c.documento}`;

  const grupos = new Map<string, Comparendo[]>();
  for (const row of data.comparendos) { const clave = row.secretaria ?? "Autoridad de tránsito"; grupos.set(clave, [...(grupos.get(clave) ?? []), row]); }
  let primera = true;
  for (const [secretaria, filas] of grupos) {
    if (!primera) doc.addPage();
    primera = false;
    const destino = filas[0], uno = filas.length === 1;
    const fecha = longDate.format(new Date());
    apertura(`Ante la autoridad de tránsito de ${secretaria}`, "Solicitud de cambio de infractor", [[uno ? "Comparendo" : "Comparendos", String(filas.length)], [new Set(filas.map(row => row.placa)).size === 1 ? "Vehículo" : "Vehículos", String(new Set(filas.map(row => row.placa)).size)], ["Conductor", c.nombre], ["Fecha", fecha]]);
    doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(`${p.ciudad || BLANCO}, ${fecha}`, M, doc.y, { width: w });
    doc.moveDown(1.4);
    doc.text("Señores");
    doc.font("b").text((destino.oficial || `Autoridad de tránsito de ${secretaria}`).toUpperCase(), { width: w });
    doc.font("r");
    if (destino.direccion) doc.text(destino.direccion, { width: w });
    if (destino.correo) doc.text(destino.correo, { width: w });
    if (destino.ciudad) doc.text(destino.ciudad, { width: w });
    doc.moveDown(1.2);
    const y = doc.y;
    doc.font("b").fillColor(COLOR.accion).text("Asunto:", M, y, { width: 70 });
    doc.font("r").fillColor(COLOR.texto).text(`Solicitud de cambio de infractor. ${uno ? "Comparendo" : `${filas.length} comparendos`} de detección por medios tecnológicos a nombre de ${data.empresa.nombre}, NIT ${nit}.`, M + 70, y, { width: w - 70, align: "justify", lineGap: 2.5 });
    doc.moveDown(1.2);

    para(`${p.firmante || BLANCO}, en calidad de ${p.calidad || BLANCO} de ${data.empresa.nombre}, sociedad identificada con NIT ${nit}, propietaria inscrita ${uno ? "del vehículo relacionado" : "de los vehículos relacionados"} en este escrito, solicito respetuosamente el cambio de infractor ${uno ? "del comparendo que se identifica" : "de los comparendos que se identifican"} a continuación.`);

    heading("I. Comparendos");
    tabla(doc, M, w, [{ title: "Comparendo", width: 0.28 }, { title: "Placa", width: 0.1 }, { title: "Infracción", width: 0.14 }, { title: "Fecha del hecho", width: 0.16 }, { title: "Notificación", width: 0.16 }, { title: "Contrato", width: 0.16 }],
      filas.map(row => [row.numero, row.placa ?? "", row.codigo ?? "", dia(row.fecha), dia(row.notificacion), row.contrato ?? ""]), doc.page.margins.bottom);
    doc.moveDown(0.8);

    heading("II. Hechos y fundamento");
    para(`${uno ? "El comparendo fue impuesto" : "Los comparendos fueron impuestos"} mediante sistemas de detección por medios tecnológicos y se ${uno ? "dirigió" : "dirigieron"} contra la sociedad por figurar como propietaria inscrita. La sociedad es una persona jurídica que no conduce los vehículos: para la fecha de los hechos ${uno ? "el vehículo estaba" : "los vehículos estaban"} bajo la tenencia y conducción de ${identidad}.`);
    para("El parágrafo 1 del artículo 129 de la Ley 769 de 2002 dispone: «Las multas no podrán ser impuestas a persona distinta de quien cometió la infracción». La Corte Constitucional, en la Sentencia C-038 de 2020, declaró inexequible el parágrafo 1 del artículo 8 de la Ley 1843 de 2017, que hacía al propietario del vehículo solidariamente responsable con el conductor. En la Sentencia C-321 de 2022, al examinar el artículo 10 de la Ley 2161 de 2021, la Corte reiteró que «la responsabilidad administrativa es personal e intransmisible» y condicionó la sanción al propietario por circular por lugares u horarios no permitidos, exceder los límites de velocidad o no respetar la luz roja del semáforo a que, dentro del procedimiento, «resulte probado que este, de manera culposa, incurrió en las infracciones de tránsito analizadas».");
    // La instrucción del Ministerio aplica a quien tiene licencia de conducción: sin ese dato el párrafo no se imprime.
    if (c.licencia) {
      para("En concordancia con lo anterior, el numeral 2.2 de la Circular Externa 20244000000407 del 5 de julio de 2024, de la Dirección de Transporte y Tránsito del Ministerio de Transporte, dirigida a los organismos y autoridades de tránsito y al SIMIT, instruye que los ciudadanos que posean licencia de conducción, comparezcan por citación al propietario del vehículo en detección por medios tecnológicos y manifiesten su responsabilidad contravencional con el propósito de acceder al pago con descuento y asistir al curso sobre normas de tránsito «se inscribirán como infractores sin que para ello medie formalidad adicional».");
      para(`${uno ? "La infracción relacionada no corresponde" : "Las infracciones relacionadas no corresponden"} a seguro obligatorio ni a revisión técnico-mecánica, y quien conducía comparece en este mismo escrito, manifiesta su responsabilidad y aporta los datos de su licencia de conducción.`);
    }

    heading("III. Solicitud");
    para(`Que se registre como infractor ${uno ? "del comparendo relacionado" : "de los comparendos relacionados"} a ${identidad}, quien conducía ${uno ? "el vehículo" : "los vehículos"} en la fecha de los hechos y acepta expresamente esa condición en este mismo escrito, y que en consecuencia se desvincule a ${data.empresa.nombre} de la actuación.`);
    para(`Recibiré la respuesta en ${p.direccion ? `la dirección ${p.direccion}${p.ciudad ? `, ${p.ciudad}` : ""}` : `la dirección ${BLANCO}`} y en ${p.correo ? `el correo electrónico ${p.correo}` : `el correo electrónico ${BLANCO}`}.`);

    room(pap.firma ? 200 : 150);
    doc.moveDown(0.4);
    doc.font("r").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text("Atentamente,", M, doc.y);
    firmar(doc, pap, M);
    lineaFirma();
    doc.font("b").fillColor(COLOR.texto).text(p.firmante || BLANCO, M, doc.y, { width: w });
    doc.font("r").text(p.calidad || BLANCO, { width: w }).text(data.empresa.nombre, { width: w }).text(`NIT ${nit}`, { width: w });

    heading("IV. Aceptación del conductor");
    para(`Yo, ${identidad}${c.licencia ? `, titular de la licencia de conducción número ${c.licencia}${c.categoria ? `, categoría ${c.categoria}` : ""}` : ""}, declaro bajo la gravedad de juramento que era quien conducía ${uno ? "el vehículo" : "los vehículos"} en el momento en que ${uno ? "ocurrió la infracción relacionada" : "ocurrieron las infracciones relacionadas"} en este escrito. Manifiesto mi responsabilidad contravencional y acepto el cambio de infractor para que ${uno ? "el comparendo quede" : "los comparendos queden"} a mi nombre, con el propósito de acceder al pago con descuento y asistir al curso sobre normas de tránsito dentro de los términos de ley.`);
    para(`Autorizo de manera previa, expresa e informada a ${data.empresa.nombre} para tratar mi nombre, mi documento de identidad, los datos de mi licencia de conducción y mis datos de contacto, y para entregarlos a la autoridad de tránsito competente, al SIMIT y al RUNT, con la única finalidad de tramitar este cambio de infractor y las actuaciones que se deriven de él. Conozco que puedo consultar, actualizar y rectificar mis datos, y presentar reclamos, ante ${data.empresa.nombre}, conforme a la Ley 1581 de 2012.`);
    para(`Recibo notificaciones en ${[c.direccion ? `la dirección ${c.direccion}` : "", c.correo ? `el correo electrónico ${c.correo}` : "", c.telefono ? `el teléfono ${c.telefono}` : ""].filter(Boolean).join(", ") || `el correo electrónico ${BLANCO}`}.`);
    room(90);
    doc.moveDown(3);
    lineaFirma();
    doc.font("b").fontSize(TAM.cuerpo).fillColor(COLOR.texto).text(c.nombre, M, doc.y, { width: w });
    doc.font("r").text(`${c.tipo} ${c.documento}`, { width: w });

    heading("Anexos");
    para("Certificado de existencia y representación legal de la sociedad. Copia del documento de identidad de quien firma por la sociedad. Copia del documento de identidad y de la licencia de conducción del conductor." + (filas.some(row => row.contrato) ? " Copia del contrato que acredita la tenencia del vehículo." : ""));
  }

  pie(doc, M, w, { documento: "Solicitud de cambio de infractor", empresa: data.empresa, logo: false }, () => {
    if (!pap.membrete) encabezadoEmpresa(doc, M, w, data.empresa);
    membretar(doc, pap, M, w, COLOR.secundario);
  });
  doc.end();
}
