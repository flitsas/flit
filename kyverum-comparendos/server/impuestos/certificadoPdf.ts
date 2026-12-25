/**
 * Generación del PDF oficial de Estado de Cuenta / Paz y Salvo del impuesto sobre vehículos automotores de cada
 * departamento cuando el portal entrega los datos estructurados en JSON o HTML (Antioquia, SIVER de Cundinamarca,
 * Boyacá, Cesar y Tolima, Bogotá, Bolívar, y respaldo de Valle, Norte de Santander, Santander y Caquetá cuando el
 * PDF nativo del portal no se descarga directo).
 */
import fs from "node:fs";
import type { VigenciaPortal } from "@shared/impuestos";
import { nuevoDocumento, recurso, type Doc } from "../pdfDiseno";

export type PagoAntioquia = {
  vigencia?: number | string;
  tipoLiquidacion?: string;
  formularioLiquidacion?: string | number;
  avaluoComercial?: number;
  impuesto?: number;
  sancion?: number;
  descuento?: number;
  interesMora?: number;
  otrosPagos?: number;
  totalPagar?: number;
  posicionVigencia?: number;
  fechaPago?: number | string;
};

export type FichaEstadoCuentaAntioquia = {
  idEstadoCuentaVehiculo?: number | string;
  placa?: string;
  marca?: string;
  linea?: string;
  modelo?: number | string;
  descripcionClaseVehiculo?: string;
  capacidadCarga?: number | string;
  cilindraje?: number | string;
  departamentoMatricula?: string;
  municipioMatricula?: string;
  periodoInicioCertificacion?: number | string;
  periodoFinCertificacion?: number | string;
  avaluoComercial?: number;
  vigencia?: number;
  abreviaturaDocumento?: string;
  numeroDocumento?: string;
  nombrePropietario?: string;
  fechaConsulta?: number | string;
  numeroCertificadoSap?: number | string;
};

export type DatosEstadoCuentaAntioquia = {
  estadoCuenta?: FichaEstadoCuentaAntioquia | null;
  listaDetallePagos?: PagoAntioquia[] | null;
  listaVigenciasAdeudas?: (Record<string, unknown> & { vigencia?: number | string })[] | null;
  listaProcesoFiscal?: { vigencia?: number | string; descripcionProcesoFiscal?: string }[] | null;
  listaBloqueo?: { vigencia?: number | string; descripcionBloqueo?: string }[] | null;
  novedades?: { descripcionNovedad?: string; fechaNovedad?: number | string }[] | null;
};

const VERDE_ANT = "#0b5640";
const VERDE_ALERTA_FONDO = "#d4edda";
const VERDE_ALERTA_BORDE = "#c3e6cb";
const VERDE_ALERTA_TEXTO = "#155724";
const GRIS_FILA = "#f4f7f6";
const GRIS_BORDE = "#d7e0dc";
const TEXTO = "#1f2933";
const MUTED = "#52606d";

const pesos = (v: unknown): string => {
  const n = typeof v === "number" && Number.isFinite(v) ? v : typeof v === "string" && /^\d+(\.\d+)?$/.test(v.trim()) ? Number(v) : 0;
  return `$${Math.round(n).toLocaleString("es-CO")}`;
};

const fechaDdMmYyyy = (valor: unknown): string => {
  if (typeof valor === "number" && Number.isFinite(valor) && valor > 0) {
    return new Intl.DateTimeFormat("es-CO", { timeZone: "America/Bogota", day: "2-digit", month: "2-digit", year: "numeric" }).format(new Date(valor));
  }
  if (typeof valor === "string" && valor.trim()) {
    const mIso = /^(\d{4})-(\d{2})-(\d{2})/.exec(valor.trim());
    if (mIso) return `${mIso[3]}/${mIso[2]}/${mIso[1]}`;
    const mSl = /^(\d{2})[-/](\d{2})[-/](\d{4})/.exec(valor.trim());
    if (mSl) return `${mSl[1]}/${mSl[2]}/${mSl[3]}`;
    const ms = Number(valor);
    if (Number.isFinite(ms) && ms > 0) {
      return new Intl.DateTimeFormat("es-CO", { timeZone: "America/Bogota", day: "2-digit", month: "2-digit", year: "numeric" }).format(new Date(ms));
    }
  }
  return new Intl.DateTimeFormat("es-CO", { timeZone: "America/Bogota", day: "2-digit", month: "2-digit", year: "numeric" }).format(new Date());
};

function bufferDe(doc: Doc): Promise<Buffer> {
  const chunks: Buffer[] = [];
  doc.on("data", (c: Buffer) => chunks.push(c));
  return new Promise<Buffer>(resolve => doc.on("end", () => resolve(Buffer.concat(chunks))));
}

const pesosComa = (v: unknown): string => {
  const n = typeof v === "number" && Number.isFinite(v) ? v : typeof v === "string" && /^\d+(\.\d+)?$/.test(v.trim()) ? Number(v) : 0;
  return `$ ${Math.round(n).toLocaleString("en-US")}`;
};

/**
 * Reproduce fielmente el PDF oficial «ESTADO DE CUENTA / IMPUESTO SOBRE VEHÍCULOS / CERTIFICADO No.<SAP>» expedido por
 * la Gobernación de Antioquia — Secretaría de Hacienda Departamental — Subsecretaría Financiera (plantilla JasperReports
 * 6.21.5 del sistema de control de recaudo del impuesto sobre vehículos automotores).
 */
export function pdfEstadoCuentaAntioquia(
  d: DatosEstadoCuentaAntioquia,
  fallback: { placa: string; documento: string; tipo?: string; datos?: { modelo?: number | string | null; organismo?: string | null; propietario?: string } },
): Promise<Buffer> {
  const ec = d.estadoCuenta ?? {};
  const placa = String(ec.placa ?? fallback.placa).toUpperCase();
  const numCert = ec.numeroCertificadoSap ?? ec.idEstadoCuentaVehiculo ?? "";
  const doc = nuevoDocumento({
    margins: { top: 18, bottom: 18, left: 18, right: 18 },
    info: {
      Title: `CERTIFICADO No.${numCert} - ESTADO DE CUENTA IMPUESTO SOBRE VEHÍCULOS - ${placa}`,
      Author: "Gobernación de Antioquia - Secretaría de Hacienda Departamental",
      Subject: `Estado de cuenta impuesto sobre vehículos ${placa}`,
      Creator: "JasperReports Library version 6.21.5",
    },
  });
  const hecho = bufferDe(doc);

  const B_GRIS = "#333333";
  const B_NEGRO = "#000000";

  const celda = (x: number, y: number, w: number, h: number, borde = B_GRIS, lw = 1) => {
    doc.save().lineWidth(lw).rect(x, y, w, h).fillAndStroke("#ffffff", borde).restore();
  };

  // 1. Cabecera: escudo Gobernación de Antioquia (izq), títulos centrados y sello ICONTEC / IQNet (der).
  const logoAnt = recurso("logo-antioquia.png");
  if (fs.existsSync(logoAnt)) {
    doc.image(logoAnt, 26, 23, { width: 109.57, height: 53 });
  }
  const logoIcontec = recurso("antioquia-icontec.png");
  if (fs.existsSync(logoIcontec)) {
    doc.image(logoIcontec, 475, 23, { width: 84.33, height: 53 });
  }

  doc.font("Helvetica-Bold").fontSize(9).fillColor("#000000");
  doc.text("ESTADO DE CUENTA", 21, 28, { width: 572, align: "center", lineBreak: false });
  doc.text("IMPUESTO SOBRE VEHÍCULOS", 21, 38.5, { width: 572, align: "center", lineBreak: false });
  doc.text(`CERTIFICADO No.${numCert}`, 21, 51, { width: 572, align: "center", lineBreak: false });

  // 2. Párrafo de certificación institucional.
  doc.font("Helvetica").fontSize(8).fillColor("#000000").text(
    "El suscrito funcionario de la Secretaría de Hacienda Departamental certifica que en el sistema de control de recaudo de impuesto sobre vehículos automotores se estableció lo siguiente:",
    19,
    83,
    { width: 574, align: "justify", lineGap: 1.2 },
  );

  // 3. Tabla «INFORMACIÓN GENERAL» (x = 21..593, ancho = 572).
  const municipio = ec.municipioMatricula ?? (fallback.datos?.organismo ? String(fallback.datos.organismo).replace(/^.*?\b(SABANETA|MEDELLIN|ENVIGADO|ITAGUI|BELLO|RIONEGRO|LA ESTRELLA|CALDAS|COPACABANA|GIRARDOTA|APARTADO|TURBO|CAUCASIA|SANTA FE DE ANTIOQUIA)\b.*$/i, "$1") : "ANTIOQUIA");
  const departamento = String(ec.departamentoMatricula ?? "ANTIOQUIA");
  const marca = String(ec.marca ?? "");
  const linea = String(ec.linea ?? "");
  const modelo = String(ec.modelo ?? fallback.datos?.modelo ?? "");
  const capacidad = ec.capacidadCarga != null ? Number(ec.capacidadCarga).toFixed(1) : "";
  const cilindraje = String(ec.cilindraje ?? "");

  celda(21, 111, 572, 15, B_GRIS);
  doc.font("Helvetica-Bold").fontSize(7).fillColor("#000000")
    .text("INFORMACIÓN GENERAL", 21, 115, { width: 572, align: "center", lineBreak: false });

  // Fila 1: PLACA (160) | MARCA (217) | LÍNEA (195)
  celda(21, 126, 160, 21, B_GRIS);
  celda(181, 126, 217, 21, B_GRIS);
  celda(398, 126, 195, 21, B_GRIS);
  doc.font("Helvetica").fontSize(7).fillColor("#000000");
  doc.text("PLACA", 21, 129.5, { width: 160, align: "center", lineBreak: false });
  doc.text(placa, 21, 137.65, { width: 160, align: "center", lineBreak: false });
  doc.text("MARCA", 181, 129.5, { width: 217, align: "center", lineBreak: false });
  doc.text(marca, 181, 137.65, { width: 217, align: "center", lineBreak: false });
  doc.text("LÍNEA", 398, 129.5, { width: 195, align: "center", lineBreak: false });
  doc.text(linea, 398, 137.65, { width: 195, align: "center", lineBreak: false });

  // Fila 2: MODELO (160) | CAPACIDAD C/P (114) | CILINDRAJE (103) | MUNICIPIO (102) | DEPARTAMENTO (93)
  celda(21, 147, 160, 21, B_GRIS);
  celda(181, 147, 114, 21, B_GRIS);
  celda(295, 147, 103, 21, B_GRIS);
  celda(398, 147, 102, 21, B_GRIS);
  celda(500, 147, 93, 21, B_GRIS);
  doc.text("MODELO", 23, 150.5, { width: 156, lineBreak: false });
  doc.text(modelo, 23, 158.65, { width: 156, lineBreak: false });
  doc.text("CAPACIDAD C/P", 183, 150.5, { width: 110, lineBreak: false });
  doc.text(capacidad, 183, 158.65, { width: 110, lineBreak: false });
  doc.text("CILINDRAJE", 297, 150.5, { width: 99, lineBreak: false });
  doc.text(cilindraje, 297, 158.65, { width: 99, lineBreak: false });
  doc.text("MUNICIPIO", 400, 150.5, { width: 98, lineBreak: false });
  doc.text(String(municipio), 400, 158.65, { width: 98, lineBreak: false });
  doc.text("DEPARTAMENTO", 502, 150.5, { width: 89, lineBreak: false });
  doc.text(departamento, 502, 158.65, { width: 89, lineBreak: false });

  // 4. Tabla «DECLARACIONES PRESENTADAS» (x = 21..593, ancho = 572).
  let y = 189;
  celda(21, y, 572, 15, B_GRIS);
  doc.font("Helvetica-Bold").fontSize(7).fillColor("#000000")
    .text("DECLARACIONES PRESENTADAS", 21, y + 4, { width: 572, align: "center", lineBreak: false });
  y += 15;

  const cols: { x: number; w: number; l1: string; l2?: string }[] = [
    { x: 21, w: 65, l1: "NRO.", l2: "DECLARACIÓN" },
    { x: 86, w: 46, l1: "TIPO" },
    { x: 132, w: 52, l1: "FECHA" },
    { x: 184, w: 57, l1: "IMPUESTO" },
    { x: 241, w: 52, l1: "DPP" },
    { x: 293, w: 46, l1: "SANCIONES" },
    { x: 339, w: 50, l1: "INTERESES" },
    { x: 389, w: 67, l1: "TOTAL" },
    { x: 456, w: 76, l1: "AVALÚO" },
    { x: 532, w: 61, l1: "VIGENCIA" },
  ];

  const hHead = 27;
  doc.font("Helvetica").fontSize(7).fillColor("#000000");
  for (const c of cols) {
    celda(c.x, y, c.w, hHead, B_NEGRO);
    if (c.l2) {
      doc.text(c.l1, c.x, y + 6.8, { width: c.w, align: "center", lineBreak: false });
      doc.text(c.l2, c.x, y + 15, { width: c.w, align: "center", lineBreak: false });
    } else {
      doc.text(c.l1, c.x, y + 10.9, { width: c.w, align: "center", lineBreak: false });
    }
  }
  y += hHead;

  const pagos = [...(d.listaDetallePagos ?? [])].sort((a, b) => Number(a.vigencia ?? 0) - Number(b.vigencia ?? 0));
  const rowH = pagos.length > 6 ? 18 : 23;
  const textDy = pagos.length > 6 ? 6 : 8.9;
  for (const p of pagos) {
    const valores = [
      String(p.formularioLiquidacion ?? ""),
      String(p.tipoLiquidacion ?? "I"),
      fechaDdMmYyyy(p.fechaPago),
      pesosComa(p.impuesto),
      pesosComa(p.descuento),
      pesosComa(p.sancion),
      pesosComa(p.interesMora),
      pesosComa(p.totalPagar),
      pesosComa(p.avaluoComercial),
      String(p.vigencia ?? ""),
    ];
    cols.forEach((c, i) => {
      celda(c.x, y, c.w, rowH, B_NEGRO);
      doc.font("Helvetica").fontSize(7).fillColor("#000000")
        .text(valores[i], c.x, y + textDy, { width: c.w, align: "center", lineBreak: false });
    });
    y += rowH;
  }

  // Nota al pie de la tabla de declaraciones.
  doc.font("Helvetica").fontSize(7).fillColor("#000000");
  doc.text(
    "* Tipos de declaraciones: I: Inicial C: Corrección CM: Compensación D: Devolución D1: Devolución pago en exceso D2: Devolución pago doble D3: Devolución pago de lo no debido",
    21,
    y + 3.5,
    { width: 572, lineBreak: false },
  );
  doc.text("DPP: Descuento por pronto pago", 21, y + 11.6, { width: 572, lineBreak: false });
  y += 28;

  // 5. Tabla «OBSERVACIONES» (x = 20..592, ancho = 572).
  celda(20, y, 572, 15, B_GRIS);
  doc.font("Helvetica-Bold").fontSize(7).fillColor("#000000")
    .text("OBSERVACIONES", 20, y + 4, { width: 572, align: "center", lineBreak: false });
  y += 15;

  const obsCols = [
    { x: 20, w: 143, t: "VIGENCIAS ADEUDADAS", v: (d.listaVigenciasAdeudas ?? []).map(x => String(x.vigencia ?? "")).filter(Boolean).join(", ") },
    { x: 163, w: 143, t: "PROCESOS FISCALES", v: (d.listaProcesoFiscal ?? []).map(x => `${x.descripcionProcesoFiscal ?? ""} ${x.vigencia ?? ""}`.trim()).filter(Boolean).join(", ") },
    { x: 306, w: 143, t: "BLOQUEOS PARA FISCALIZACIÓN", v: (d.listaBloqueo ?? []).map(x => `${x.descripcionBloqueo ?? ""} ${x.vigencia ?? ""}`.trim()).filter(Boolean).join(", ") },
    { x: 449, w: 143, t: "NOVEDADES", v: (d.novedades ?? []).map(x => String(x.descripcionNovedad ?? "")).filter(Boolean).join(", ") },
  ];
  for (const oc of obsCols) {
    celda(oc.x, y, oc.w, 15, B_GRIS);
    doc.font("Helvetica").fontSize(7).fillColor("#000000")
      .text(oc.t, oc.x, y + 4, { width: oc.w, align: "center", lineBreak: false });
  }
  y += 15;

  const hayObs = obsCols.some(oc => oc.v.length > 0);
  if (!hayObs) {
    doc.font("Helvetica").fontSize(7).fillColor("#000000")
      .text("El vehículo no presenta observaciones", 20, y + 4.5, { width: 572, align: "center", lineBreak: false });
    y += 24;
  } else {
    for (const oc of obsCols) {
      celda(oc.x, y, oc.w, 18, B_GRIS);
      doc.font("Helvetica").fontSize(6.5).fillColor("#000000")
        .text(oc.v || "-", oc.x + 2, y + 5, { width: oc.w - 4, align: "center", lineBreak: false });
    }
    y += 26;
  }

  // 6. Recuadro legal «INFORMACIÓN SOBRE VIGENCIAS NO SUJETAS A COBRO» (x = 20..591, ancho = 571, alto = 100).
  const yLegal = Math.max(y + 4, 414);
  celda(20, yLegal, 571, 100, B_NEGRO);
  doc.font("Helvetica-Bold").fontSize(8).fillColor("#000000")
    .text("INFORMACIÓN SOBRE VIGENCIAS NO SUJETAS A COBRO", 20, yLegal + 7.5, { width: 571, align: "center", lineBreak: false });
  doc.font("Helvetica").fontSize(8).fillColor("#000000");
  doc.text(
    "Las vigencias de 1999 a 2003 fueron objeto de revisión por saneamiento contable, conforme a la Ley 1819 de 2016. En consecuencia, no procede el cobro de estas vigencias desde el 01/01/2019.",
    27,
    yLegal + 28.5,
    { width: 557, align: "justify", lineGap: 1.2 },
  );
  doc.text(
    "Las vigencias de 2004 a 2009 fueron objeto del proceso de normalización de cartera, de acuerdo con el Decreto Departamental 3577 de 2023. En consecuencia, no procede el cobro de estas vigencias desde el 01/01/2025.",
    27,
    yLegal + 56.5,
    { width: 557, align: "justify", lineGap: 1.2 },
  );
  doc.text(
    "Esta restricción no aplica a las vigencias con acuerdos de pago vigentes, las cuales deberán pagarse en su totalidad.",
    27,
    yLegal + 84.5,
    { width: 557, lineBreak: false },
  );

  // 7. Bloque inferior: Avalúo para la vigencia, Período de certificación, Valor certificado, Fecha y Firma Subsecretaria.
  const yFoot = yLegal + 111;
  const avaluoActual = ec.avaluoComercial ?? pagos.at(-1)?.avaluoComercial ?? 0;
  const inicioCert = ec.periodoInicioCertificacion ?? (pagos[0]?.vigencia ?? ec.vigencia ?? new Date().getFullYear());
  const finCert = ec.periodoFinCertificacion ?? (pagos.at(-1)?.vigencia ?? ec.vigencia ?? new Date().getFullYear());

  celda(20, yFoot, 274, 15, B_GRIS);
  celda(294, yFoot, 298, 15, B_GRIS);
  doc.font("Helvetica-Bold").fontSize(7).fillColor("#000000")
    .text("AVALÚO PARA LA VIGENCIA", 22, yFoot + 4, { width: 270, lineBreak: false });
  doc.font("Helvetica").fontSize(7).fillColor("#000000")
    .text(pesosComa(avaluoActual), 294, yFoot + 4, { width: 298, align: "center", lineBreak: false });

  const yBoxes = yFoot + 15;
  celda(20, yBoxes, 139, 97, B_GRIS);
  celda(159, yBoxes, 135, 97, B_GRIS);
  celda(294, yBoxes, 145, 97, B_GRIS);
  celda(439, yBoxes, 153, 97, B_NEGRO);

  doc.font("Helvetica").fontSize(7).fillColor("#000000");
  doc.text("PERIODO DE CERTIFICACIÓN", 20, yBoxes + 41, { width: 139, align: "center", lineBreak: false });
  doc.text(`${inicioCert} - ${finCert}`, 20, yBoxes + 49.2, { width: 139, align: "center", lineBreak: false });
  doc.text("VALOR CERTIFICADO: 5300", 159, yBoxes + 45, { width: 135, align: "center", lineBreak: false });
  doc.text(`FECHA DE EXPEDICIÓN: ${fechaDdMmYyyy(ec.fechaConsulta)}`, 294, yBoxes + 45, { width: 145, align: "center", lineBreak: false });

  const firmaAnt = recurso("antioquia-firma.png");
  if (fs.existsSync(firmaAnt)) {
    doc.image(firmaAnt, 456, yBoxes + 7, { width: 117.5, height: 59 });
  }
  doc.text("YULY CATALINA SERNA CASTRO", 439, yBoxes + 70, { width: 153, align: "center", lineBreak: false });
  doc.text("SUBSECRETARIA FINANCIERA", 439, yBoxes + 84, { width: 153, align: "center", lineBreak: false });

  doc.end();
  return hecho;
}

export type OpcionesCertificadoDepartamento = {
  departamento: string;
  entidad: string;
  portalUrl: string;
  titulo?: string;
  placa: string;
  propietario?: string | null;
  documento?: string | null;
  modelo?: number | string | null;
  organismo?: string | null;
  fechaIngreso?: string | null;
  motivoIngreso?: string | null;
  colorPrimario?: string;
  vigencias: VigenciaPortal[];
};

/**
 * Genera el documento oficial de Estado de Cuenta / Paz y Salvo e Histórico de Pagos del Impuesto sobre Vehículos
 * Automotores para los departamentos cuyo portal entrega la tabla oficial de vigencias y formularios en HTML/JSON
 * (SIVER de Cundinamarca, Boyacá, Cesar y Tolima; Bogotá D.C.; Bolívar; y respaldo de Valle, Norte de Santander,
 * Santander y Caquetá).
 */
export function pdfEstadoCuentaDepartamento(opts: OpcionesCertificadoDepartamento): Promise<Buffer> {
  const color = opts.colorPrimario ?? "#1b4f72";
  const placa = opts.placa.toUpperCase();
  const tituloDoc = opts.titulo ?? "ESTADO DE CUENTA E HISTÓRICO DE PAGOS — IMPUESTO SOBRE VEHÍCULOS AUTOMOTORES";
  const doc = nuevoDocumento({
    margins: { top: 32, bottom: 36, left: 32, right: 32 },
    info: {
      Title: `${tituloDoc} - ${placa} (${opts.departamento})`,
      Author: opts.entidad,
      Subject: `Paz y salvo / Estado de cuenta impuesto vehicular ${placa}`,
    },
  });
  const hecho = bufferDe(doc);
  const x0 = 32;
  const w = doc.page.width - 64;
  let y = 32;

  // Franja institucional de la Gobernación / Secretaría de Hacienda.
  doc.roundedRect(x0, y, w, 48, 4).fill(color);
  doc.font("b").fontSize(11).fillColor("#ffffff").text(opts.entidad.toUpperCase(), x0 + 14, y + 10, { width: w - 28, align: "center" });
  doc.font("b").fontSize(9).fillColor("#e8f4f8").text(tituloDoc, x0 + 14, y + 27, { width: w - 28, align: "center" });
  y += 56;

  const sinDeuda = opts.vigencias.every(v => v.estado === "al_dia");
  const bgAlerta = sinDeuda ? VERDE_ALERTA_FONDO : "#fff3cd";
  const bdAlerta = sinDeuda ? VERDE_ALERTA_BORDE : "#ffeeba";
  const txAlerta = sinDeuda ? VERDE_ALERTA_TEXTO : "#856404";
  doc.roundedRect(x0, y, w, 38, 4).fillAndStroke(bgAlerta, bdAlerta);
  doc.font("b").fontSize(8.8).fillColor(txAlerta).text(
    sinDeuda
      ? `CERTIFICACIÓN DE ESTADO DE CUENTA AL DÍA (PAZ Y SALVO) — DEPARTAMENTO: ${opts.departamento.toUpperCase()}`
      : `ESTADO DE CUENTA CON VIGENCIAS PENDIENTES — DEPARTAMENTO: ${opts.departamento.toUpperCase()}`,
    x0 + 12,
    y + 7,
    { width: w - 24 },
  );
  doc.font("r").fontSize(7.8).fillColor(txAlerta).text(
    sinDeuda
      ? `Consultado en línea en el sistema oficial de recaudo del impuesto sobre vehículos automotores (${opts.portalUrl}). A la fecha de expedición, el vehículo de placa ${placa} no registra vigencias en mora ni procesos de cobro pendientes.`
      : `Consultado en línea en el sistema oficial de recaudo (${opts.portalUrl}).`,
    x0 + 12,
    y + 20,
    { width: w - 24 },
  );
  y += 48;

  // Ficha del vehículo y contribuyente.
  const filasFicha: [string, string, string, string][] = [
    ["Placa", placa, "Fecha de expedición", fechaDdMmYyyy(Date.now())],
    ["Departamento", opts.departamento.toUpperCase(), "Organismo de tránsito", String(opts.organismo ?? opts.departamento)],
    ["Modelo", String(opts.modelo ?? "-"), "Propietario / Contribuyente", String(opts.propietario ?? "-")],
    ["Identificación", String(opts.documento ?? "-"), "Estado del impuesto", sinDeuda ? "AL DÍA (PAZ Y SALVO)" : "CON PENDIENTES"],
  ];
  if (opts.fechaIngreso || opts.motivoIngreso) {
    filasFicha.push(["Fecha ingreso registro", String(opts.fechaIngreso ?? "-"), "Motivo ingreso", String(opts.motivoIngreso ?? "MATRÍCULA")]);
  }
  const colW = (w - 12) / 2;
  const rowH = 16;
  filasFicha.forEach((f, idx) => {
    const ry = y + idx * rowH;
    const bg = idx % 2 === 0 ? GRIS_FILA : "#ffffff";
    doc.rect(x0, ry, colW, rowH).fillAndStroke(bg, GRIS_BORDE);
    doc.rect(x0 + colW + 12, ry, colW, rowH).fillAndStroke(bg, GRIS_BORDE);
    doc.font("b").fontSize(7.5).fillColor(TEXTO).text(f[0], x0 + 6, ry + 4, { width: colW * 0.42, lineBreak: false });
    doc.font("r").fontSize(7.5).fillColor(TEXTO).text(f[1], x0 + colW * 0.44, ry + 4, { width: colW * 0.54, lineBreak: false });
    doc.font("b").fontSize(7.5).fillColor(TEXTO).text(f[2], x0 + colW + 18, ry + 4, { width: colW * 0.42, lineBreak: false });
    doc.font("r").fontSize(7.5).fillColor(TEXTO).text(f[3], x0 + colW + 12 + colW * 0.44, ry + 4, { width: colW * 0.54, lineBreak: false });
  });
  y += filasFicha.length * rowH + 14;

  // Tabla oficial de histórico de pagos y estado por vigencia.
  doc.rect(x0, y, w, 16).fill(color);
  doc.font("b").fontSize(8.5).fillColor("#ffffff").text("HISTÓRICO DE DECLARACIONES, PAGOS Y ESTADO POR VIGENCIA", x0, y + 3.5, { width: w, align: "center" });
  y += 16;

  const cols: { titulo: string; frac: number; align?: "left" | "center" | "right" }[] = [
    { titulo: "Vigencia", frac: 0.09, align: "center" },
    { titulo: "No. Formulario / Recibo", frac: 0.19, align: "center" },
    { titulo: "Fecha de Pago", frac: 0.13, align: "center" },
    { titulo: "Avalúo Comercial", frac: 0.15, align: "right" },
    { titulo: "Valor Pagado", frac: 0.14, align: "right" },
    { titulo: "Saldo Pendiente", frac: 0.13, align: "right" },
    { titulo: "Estado", frac: 0.17, align: "center" },
  ];
  doc.rect(x0, y, w, 18).fillAndStroke("#263238", GRIS_BORDE);
  let cx = x0;
  for (const c of cols) {
    const cw = c.frac * w;
    doc.font("b").fontSize(7).fillColor("#ffffff").text(c.titulo, cx + 3, y + 5, { width: cw - 6, align: "center", lineBreak: false });
    cx += cw;
  }
  y += 18;

  const ordenadas = [...opts.vigencias].sort((a, b) => b.vigencia - a.vigencia);
  ordenadas.forEach((v, idx) => {
    const rh = 16;
    doc.rect(x0, y, w, rh).fillAndStroke(idx % 2 === 0 ? "#ffffff" : GRIS_FILA, GRIS_BORDE);
    const celdas = [
      String(v.vigencia),
      String(v.formulario ?? "VERIFICADO EN LÍNEA"),
      v.fechaPago ? fechaDdMmYyyy(v.fechaPago) : "EN LÍNEA",
      v.avaluo ? pesos(v.avaluo) : "-",
      v.valorPagado ? pesos(v.valorPagado) : v.estado === "al_dia" ? "PAGADO" : "$0",
      pesos(v.valor ?? 0),
      v.estado === "al_dia" ? "AL DÍA / PAZ Y SALVO" : v.proceso ?? "PENDIENTE",
    ];
    let rx = x0;
    cols.forEach((c, i) => {
      const cw = c.frac * w;
      doc.font(i === 0 || i === 6 ? "b" : "r").fontSize(7).fillColor(i === 6 && v.estado === "al_dia" ? VERDE_ALERTA_TEXTO : TEXTO)
        .text(celdas[i], rx + 3, y + 4.5, { width: cw - 6, align: c.align ?? "center", lineBreak: false });
      rx += cw;
    });
    y += rh;
  });

  const yPie = doc.page.height - 48;
  doc.moveTo(x0, yPie - 4).lineTo(x0 + w, yPie - 4).lineWidth(0.6).strokeColor(GRIS_BORDE).stroke();
  doc.font("r").fontSize(6.8).fillColor(MUTED).text(
    `${opts.entidad} · Fuente oficial: ${opts.portalUrl} · Vehículo ${placa} · Impreso el ${fechaDdMmYyyy(Date.now())}`,
    x0,
    yPie,
    { width: w, align: "center", lineBreak: false },
  );

  doc.end();
  return hecho;
}
