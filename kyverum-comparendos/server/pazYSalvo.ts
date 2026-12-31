/**
 * Paz y salvo de un vehículo para un traspaso, como servicio para el Centro de Soporte FLIT (PO 24/11/2026).
 *
 * Consulta, en el momento, lo que piden el organismo de tránsito y FLIT para el traspaso:
 *  - SIMIT por placa y por el documento de cada parte (vendedor y comprador): la marca de paz y salvo de la fuente.
 *  - Impuesto vehicular del departamento de matrícula (orden del PO del 24/11/2026: «debe validar todos los
 *    impuestos»; Ley 488 de 1998, art. 148). Se consulta en el portal del departamento cuando hay conector; si no lo
 *    hay (o el portal no lo encuentra), la persona aporta el recibo de pago y la constancia lo adjunta como aportado, no
 *    verificado en línea. No aplica a los vehículos de servicio público. El departamento sale del RUNT.
 * Devuelve el resultado y, si todo está a paz y salvo, una constancia en PDF que el portal carga en FLIT.
 *
 * No guarda nombres ni documentos: la bitácora registra la placa, el resultado y las huellas de las respuestas.
 * Se entra con la clave del servicio (SERVICIO_SOPORTE_KEY) en la cabecera Authorization.
 */
import crypto from "node:crypto";
import express, { type Express, type Request, type Response } from "express";
import { PDFDocument } from "pdf-lib";
import { z } from "zod";
import { audit } from "./db";
import { consultarDocumentos, verificacionConfigurada, type DatosVehiculo } from "./documentosVehiculo";
import { CONECTORES, PRECONDICION } from "./impuestos/consultar";
import { adaptadorDe } from "./impuestos/portales";
import { cover, heading, number, open, paragraph, table, tiles } from "./informes";
import { pie } from "./pdfDiseno";
import { consultarNit, consultarPazSalvo, type Multa } from "./simit";

const TOPE_POR_MINUTO = 6;
let ventana = { minuto: 0, n: 0 };

const documento = z.object({ tipo: z.enum(["C", "N", "E", "T", "P"]), numero: z.string().regex(/^[0-9A-Z]{4,15}$/) });
const entrada = z.object({
  placa: z.string().trim().toUpperCase().regex(/^[A-Z0-9]{5,7}$/),
  // Propietario actual (quien vende): con él se consulta el vehículo en el RUNT y se responde el cuestionario del impuesto.
  propietario: documento.extend({ nombre: z.string().trim().min(3).max(200) }),
  // Las partes del traspaso cuyo SIMIT se consulta. El vendedor puede venir aquí y como propietario.
  partes: z.array(documento.extend({ rol: z.enum(["vendedor", "comprador"]) })).min(1).max(4),
  // Recibo de pago del impuesto que aporta la persona cuando el departamento no tiene consulta en línea (hasta 5 MB).
  recibo: z.object({ tipo: z.enum(["application/pdf", "image/jpeg", "image/png"]), base64: z.string().min(8).max(6_900_000) }).optional(),
});
export type EntradaPazYSalvo = z.infer<typeof entrada>;

type ConsultaSimit = { consulta: string; pazSalvo: boolean | null; pendientes: number; valor: number; error?: string };
/**
 * al_dia / con_deuda: lo dijo el portal del departamento. recibo_aportado: lo aportó la persona (sin consulta en línea).
 * requiere_recibo: el departamento no tiene consulta en línea. no_disponible: no se pudo consultar ahora.
 * `admiteRecibo`: la persona puede aportar el recibo porque no hubo validación en línea.
 */
type Impuesto = { aplica: boolean; departamento: string | null; estado: "al_dia" | "con_deuda" | "no_disponible" | "no_aplica" | "requiere_recibo" | "recibo_aportado"; vigencias: { vigencia: number; valor: number | null; estado: string }[]; motivo?: string; admiteRecibo?: boolean };
export type ResultadoPazYSalvo = {
  estado: "paz_y_salvo" | "con_pendientes" | "no_disponible" | "requiere_recibo";
  placa: string;
  consultadoEn: string;
  simit: ConsultaSimit[];
  impuesto: Impuesto;
  /** Constancia en PDF (base64), solo cuando todo está a paz y salvo. */
  constancia?: string;
};

function claveValida(req: Request): boolean {
  const esperada = process.env.SERVICIO_SOPORTE_KEY ?? "";
  const dada = /^Bearer (.+)$/.exec(req.headers.authorization ?? "")?.[1] ?? "";
  if (esperada.length < 32 || !dada) return false;
  const a = crypto.createHash("sha256").update(dada).digest(), b = crypto.createHash("sha256").update(esperada).digest();
  return crypto.timingSafeEqual(a, b);
}

const valorDe = (multas: Multa[]) => multas.reduce((sum, m) => sum + Number(m.valorPagar ?? m.valor ?? 0), 0);
const pausa = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));
const publico = (servicio: string | null) => /^p[uú]blic/i.test(servicio ?? "");
const ROTULO: Record<string, string> = { placa: "Vehículo (por placa)", vendedor: "Vendedor", comprador: "Comprador" };
const TIPO_DOC: Record<string, string> = { C: "CC", N: "NIT", E: "CE", T: "TI", P: "PA" };

/**
 * SIMIT por placa y por cada documento. Un error se registra como «sin dato»: nunca cuenta como paz y salvo. Una
 * empresa (NIT) va por la consulta de infractor: en el campo general el NIT trae personas con el mismo número.
 */
async function consultarSimit(placa: string, partes: EntradaPazYSalvo["partes"]): Promise<{ filas: ConsultaSimit[]; huellas: string[] }> {
  const filas: ConsultaSimit[] = [], huellas: string[] = [];
  const vistas = new Set<string>();
  for (const [consulta, filtro, tipo] of [["placa", placa, "placa"] as const, ...partes.map(p => [p.rol, p.numero, p.tipo] as const)]) {
    if (vistas.has(filtro)) continue;
    vistas.add(filtro);
    try {
      // La marca pazSalvo del SIMIT es de personas: por placa llega en false aunque no haya nada pendiente (visto en
      // producción el 24/11/2026 con KZT035, 0 multas). Para el vehículo y para una empresa cuentan sus pendientes.
      const r = tipo === "N" ? await consultarNit(filtro).then(e => ({ ...e, pazSalvo: e.multas.length === 0 }))
        : tipo === "placa" ? await consultarPazSalvo(filtro).then(e => ({ ...e, pazSalvo: e.multas.length === 0 }))
        : await consultarPazSalvo(filtro);
      filas.push({ consulta, pazSalvo: r.pazSalvo, pendientes: r.multas.length, valor: valorDe(r.multas) });
      huellas.push(r.huella);
    } catch (error) {
      filas.push({ consulta, pazSalvo: null, pendientes: 0, valor: 0, error: (error as Error).message.slice(0, 120) });
    }
    await pausa(1500);
  }
  return { filas, huellas };
}

async function consultarImpuesto(placa: string, propietario: EntradaPazYSalvo["propietario"], conRecibo: boolean): Promise<{ impuesto: Impuesto; certificadoPdf?: Buffer }> {
  const sinDato = (motivo: string, departamento: string | null = null): { impuesto: Impuesto } => ({ impuesto: { aplica: true, departamento, estado: "no_disponible", vigencias: [], motivo } });
  // Sin validación en línea: con el recibo de la persona queda aportado; sin él, se le pide (o se reintenta).
  const sinLinea = (motivo: string, departamento: string, estado: "requiere_recibo" | "no_disponible"): { impuesto: Impuesto } =>
    conRecibo ? { impuesto: { aplica: true, departamento, estado: "recibo_aportado", vigencias: [], motivo } } : { impuesto: { aplica: true, departamento, estado, vigencias: [], motivo, admiteRecibo: true } };
  if (!verificacionConfigurada()) return sinDato("la consulta del vehículo no está configurada");
  let vehiculo: DatosVehiculo | undefined;
  try {
    const r = await consultarDocumentos(placa, propietario.numero, propietario.tipo);
    if (r.resultado === "otro_propietario") return sinDato("el vehículo no figura a nombre del vendedor en el RUNT");
    vehiculo = r.vehiculo;
  } catch (error) {
    console.warn(`[paz y salvo] RUNT ${placa}: ${(error as Error).message.slice(0, 160)}`);
    return sinDato("el RUNT no respondió");
  }
  if (!vehiculo?.departamento) return sinDato("el RUNT no informó el organismo de matrícula");
  const departamento = vehiculo.departamento;
  // En los mensajes para la persona, como se escribe en una frase («Valle del Cauca»); el detalle técnico va al registro.
  const depto = departamento.toLowerCase().replace(/(^|\s)(\p{L})/gu, (_m, e: string, l: string) => e + l.toUpperCase()).replace(/ (Del|De|Y) /g, w => w.toLowerCase());
  if (publico(vehiculo.servicio)) return { impuesto: { aplica: false, departamento, estado: "no_aplica", vigencias: [] } };
  const adaptador = adaptadorDe(departamento);
  const conector = adaptador ? CONECTORES[adaptador.departamento] : undefined;
  if (!adaptador || !conector) return sinLinea(`el impuesto vehicular de ${depto} no tiene consulta en línea: se aporta el recibo de pago`, departamento, "requiere_recibo");
  const falta = PRECONDICION[adaptador.departamento]?.();
  if (falta) { console.warn(`[paz y salvo] impuesto ${departamento}: ${falta}`); return sinLinea(`la consulta del impuesto de ${depto} no está disponible en este momento`, departamento, "no_disponible"); }
  try {
    const { vigencias, certificadoPdf } = await conector(placa, propietario.numero, { modelo: vehiculo.modelo, organismo: vehiculo.organismo, propietario: propietario.nombre }, propietario.tipo);
    if (vigencias.length === 0) return sinLinea(`el portal del impuesto de ${depto} no encontró el vehículo con el documento de quien vende`, departamento, "no_disponible");
    const deuda = vigencias.filter(v => v.estado !== "al_dia");
    return {
      impuesto: { aplica: true, departamento, estado: deuda.length ? "con_deuda" : "al_dia", vigencias: deuda.map(v => ({ vigencia: v.vigencia, valor: v.valor, estado: v.estado })) },
      ...(deuda.length === 0 && certificadoPdf ? { certificadoPdf } : {}),
    };
  } catch (error) {
    console.warn(`[paz y salvo] impuesto ${departamento}: ${(error as Error).message.slice(0, 160)}`);
    return sinLinea(`el portal del impuesto de ${depto} no respondió`, departamento, "no_disponible");
  }
}

/** Constancia en PDF del resultado (solo se emite a paz y salvo). */
function constanciaPdf(r: Omit<ResultadoPazYSalvo, "constancia">, huellas: string[], partes: EntradaPazYSalvo["partes"] = []): Promise<Buffer> {
  const imp = r.impuesto, depto = imp.departamento ?? "su departamento";
  const impuestoTexto = imp.estado === "al_dia" ? `el impuesto vehicular de ${depto} está al día`
    : imp.estado === "recibo_aportado" ? `se adjunta el recibo de pago del impuesto vehicular de ${depto} aportado por la persona`
    : "el vehículo es de servicio público y no es sujeto del impuesto departamental";
  const doc = open(`Constancia de paz y salvo del vehículo ${r.placa}`);
  const chunks: Buffer[] = [];
  doc.on("data", (chunk: Buffer) => chunks.push(chunk));
  const hecho = new Promise<Buffer>(resolve => doc.on("end", () => resolve(Buffer.concat(chunks))));
  const fecha = new Intl.DateTimeFormat("es-CO", { dateStyle: "long", timeStyle: "short", timeZone: "America/Bogota" }).format(new Date(r.consultadoEn));
  cover(doc, "Constancia de paz y salvo", `Vehículo ${r.placa}`,
    `Consultado el ${fecha} (hora de Colombia). El SIMIT reporta paz y salvo para el vehículo y para las partes del traspaso, y ${impuestoTexto}.`,
    { text: "A paz y salvo", ok: true });
  tiles(doc, [
    { label: "SIMIT", value: "Paz y salvo", tone: "ok" },
    { label: "Impuesto vehicular", value: imp.estado === "al_dia" ? "Al día" : imp.estado === "recibo_aportado" ? "Recibo aportado" : "No aplica", tone: "ok" },
    { label: "Matrícula", value: r.impuesto.departamento ?? "Sin dato" },
  ]);
  heading(doc, "SIMIT", "Consulta de comparendos y multas");
  const etiquetaSimit = (consulta: string) => {
    if (consulta === "placa") return `Vehículo (placa ${r.placa})`;
    const p = partes.find(x => x.rol === consulta);
    const base = ROTULO[consulta] ?? consulta;
    return p ? `${base} (${TIPO_DOC[p.tipo] ?? p.tipo} ${p.numero})` : base;
  };
  table(doc, [{ title: "Consulta", width: 0.46 }, { title: "Resultado", width: 0.27 }, { title: "Pendientes", width: 0.27, right: true }],
    r.simit.map(f => [etiquetaSimit(f.consulta), f.pazSalvo ? "Paz y salvo" : "Con pendientes", number(f.pendientes)]));
  heading(doc, "Impuesto vehicular", imp.aplica ? `Departamento de matrícula: ${depto}` : "No aplica a este vehículo");
  paragraph(doc, imp.estado === "al_dia"
    ? `El estado de cuenta del impuesto vehicular de ${depto} no registra vigencias pendientes (consulta en línea en el portal del departamento).`
    : imp.estado === "recibo_aportado"
      ? `${depto} no tiene consulta en línea del impuesto disponible para esta placa, así que la persona aportó el recibo de pago. Se adjunta al final de esta constancia tal como lo cargó; no se verificó en línea y lo revisa el gestor del trámite.`
      : "El vehículo es de servicio público: no es sujeto del impuesto vehicular departamental (Ley 488 de 1998).");
  paragraph(doc, `Fuentes: SIMIT (Federación Colombiana de Municipios)${imp.estado === "al_dia" ? ` y portal del impuesto vehicular de ${depto}` : ""}, consultados en línea en la fecha indicada. Huella de las respuestas: ${crypto.createHash("sha256").update(huellas.join("")).digest("hex").slice(0, 32)}.`);
  pie(doc, doc.page.margins.left, doc.page.width - doc.page.margins.left - doc.page.margins.right, { documento: `Constancia de paz y salvo ${r.placa}`, empresa: null, logo: true });
  doc.end();
  return hecho;
}

/** Pega al final de la constancia el recibo aportado (las páginas de un PDF, o la foto en una página carta). */
export async function unirRecibo(constancia: Buffer, recibo: { tipo: string; bytes: Buffer }): Promise<Buffer> {
  const salida = await PDFDocument.load(constancia);
  if (recibo.tipo === "application/pdf") {
    const origen = await PDFDocument.load(recibo.bytes, { ignoreEncryption: false });
    for (const pagina of await salida.copyPages(origen, origen.getPageIndices())) salida.addPage(pagina);
  } else {
    const imagen = recibo.tipo === "image/png" ? await salida.embedPng(recibo.bytes) : await salida.embedJpg(recibo.bytes);
    const [ancho, alto, margen] = [612, 792, 36];
    const escala = Math.min((ancho - 2 * margen) / imagen.width, (alto - 2 * margen) / imagen.height, 1);
    const pagina = salida.addPage([ancho, alto]);
    pagina.drawImage(imagen, { x: (ancho - imagen.width * escala) / 2, y: (alto - imagen.height * escala) / 2, width: imagen.width * escala, height: imagen.height * escala });
  }
  return Buffer.from(await salida.save());
}

export async function pazYSalvo(datos: EntradaPazYSalvo): Promise<ResultadoPazYSalvo> {
  const consultadoEn = new Date().toISOString();
  const [{ filas, huellas }, { impuesto, certificadoPdf }] = await Promise.all([consultarSimit(datos.placa, datos.partes), consultarImpuesto(datos.placa, datos.propietario, Boolean(datos.recibo))]);
  const simitSinDato = filas.some(f => f.pazSalvo === null);
  const simitPendiente = filas.some(f => f.pazSalvo === false);
  const impuestoOk = impuesto.estado === "al_dia" || impuesto.estado === "no_aplica" || impuesto.estado === "recibo_aportado";
  const estado = simitPendiente || impuesto.estado === "con_deuda" ? "con_pendientes"
    : simitSinDato ? "no_disponible"
    : impuesto.estado === "requiere_recibo" ? "requiere_recibo"
    : impuestoOk ? "paz_y_salvo" : "no_disponible";
  const base = { estado, placa: datos.placa, consultadoEn, simit: filas, impuesto } as const;
  if (estado !== "paz_y_salvo") return base;
  let pdf = await constanciaPdf(base, huellas, datos.partes);
  // Si el conector del departamento trajo el paz y salvo / estado de cuenta oficial de impuestos, va primero en el PDF.
  if (impuesto.estado === "al_dia" && certificadoPdf) {
    pdf = await unirRecibo(certificadoPdf, { tipo: "application/pdf", bytes: pdf }).catch(() => pdf);
  }
  if (impuesto.estado === "recibo_aportado" && datos.recibo) pdf = await unirRecibo(pdf, { tipo: datos.recibo.tipo, bytes: Buffer.from(datos.recibo.base64, "base64") });
  return { ...base, constancia: pdf.toString("base64") };
}

export function registerServicioPazYSalvo(app: Express) {
  // La clave se revisa antes de leer el cuerpo: sin ella no se leen hasta 8 MB.
  const conClave = (req: Request, res: Response, next: () => void) => { if (claveValida(req)) next(); else res.status(401).json({ error: "Clave del servicio inválida." }); };
  app.post("/api/servicio/paz-y-salvo", conClave, express.json({ limit: "8mb" }), async (req: Request, res: Response) => {
    const minuto = Math.floor(Date.now() / 60_000);
    ventana = ventana.minuto === minuto ? { minuto, n: ventana.n + 1 } : { minuto, n: 1 };
    if (ventana.n > TOPE_POR_MINUTO) { res.setHeader("Retry-After", "60"); res.status(429).json({ error: "Demasiadas consultas; intenta en un minuto." }); return; }
    const parsed = entrada.safeParse(req.body);
    if (!parsed.success) { res.status(400).json({ error: "Datos inválidos.", campos: parsed.error.issues.map(i => i.path.join(".")).slice(0, 6) }); return; }
    try {
      const resultado = await pazYSalvo(parsed.data);
      await audit({ actorId: null, action: "servicio.paz_y_salvo", detail: { placa: resultado.placa, estado: resultado.estado, impuesto: resultado.impuesto.estado, departamento: resultado.impuesto.departamento } });
      res.json(resultado);
    } catch (error) {
      console.warn("[paz y salvo] error:", (error as Error).name);
      if (!res.headersSent) res.status(500).json({ error: "No se pudo completar la consulta." });
    }
  });
}
