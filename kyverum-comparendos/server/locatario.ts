/**
 * Portal del locatario. La empresa genera, para un contrato, un enlace de solo lectura que le comparte a su cliente:
 * con él ve los comparendos atribuidos a ese contrato y en qué va su cobro. No hay cuenta ni se guarda quién es el
 * locatario; del enlace se guarda solo su huella, su vigencia y cuántas veces se abrió. Se puede revocar.
 */
import crypto from "node:crypto";
import type { Express, Request, Response } from "express";
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { ESTADO_DOCUMENTO_TEXTO, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO, estadoDocumento, type TipoSiniestro } from "@shared/activos";
import { RECOBRO, type EstadoRecobro } from "@shared/contratos";
import { oraciones } from "@shared/textos";
import { attempt } from "./auth/throttle";
import { CONTRATO_DE, VALOR_RECOBRO } from "./contratos";
import { audit, db } from "./db";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

export const VIGENCIAS = [30, 90, 180] as const;
const MAX_ACTIVOS = 5;
const TOPE_FILAS = 1000;
const huellaDe = (token: string) => crypto.createHash("sha256").update(token).digest("hex");
const TOKEN = /^loc_[A-Za-z0-9_-]{43}$/;
const referencia = z.string().trim().regex(/^[A-Za-z0-9][A-Za-z0-9 ._/-]{0,39}$/);

export const locatarioRouter = router({
  /** Los enlaces de un contrato: los vigentes y los que vencieron o se revocaron en los últimos 90 días. */
  enlaces: empresaProcedure.input(z.object({ referencia })).query(async ({ ctx, input }) => {
    const { rows } = await db().query<{ id: number; prefijo: string; vence: Date; revocado: Date | null; creado: Date; ultimoUso: Date | null; usos: number }>(
      `SELECT id, prefijo, vence, revocado_at AS revocado, created_at AS creado, ultimo_uso AS "ultimoUso", usos FROM enlaces_locatario
       WHERE empresa_id = $1 AND referencia = $2 AND coalesce(revocado_at, vence) > now() - interval '90 days' ORDER BY created_at DESC LIMIT 20`,
      [ctx.empresaId, input.referencia],
    );
    const ahora = Date.now();
    return rows.map(row => ({ ...row, vigente: !row.revocado && row.vence.getTime() > ahora }));
  }),

  /** Crea un enlace. El enlace completo se muestra una sola vez: la plataforma no lo guarda. */
  crear: gestionProcedure.input(z.object({ referencia, dias: z.number().int().refine(value => (VIGENCIAS as readonly number[]).includes(value), "Elige una vigencia de 30, 90 o 180 días.") })).mutation(async ({ ctx, input }) => {
    const contrato = await db().query("SELECT 1 FROM contratos WHERE empresa_id = $1 AND referencia = $2 LIMIT 1", [ctx.empresaId, input.referencia]);
    if (!contrato.rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese contrato no está cargado." });
    const activos = await db().query<{ n: string }>("SELECT count(*) AS n FROM enlaces_locatario WHERE empresa_id = $1 AND referencia = $2 AND revocado_at IS NULL AND vence > now()", [ctx.empresaId, input.referencia]);
    if (Number(activos.rows[0].n) >= MAX_ACTIVOS) throw new TRPCError({ code: "BAD_REQUEST", message: `Este contrato ya tiene ${MAX_ACTIVOS} enlaces vigentes. Revoca uno antes de crear otro.` });
    const token = `loc_${crypto.randomBytes(32).toString("base64url")}`;
    const { rows } = await db().query<{ id: number; vence: Date }>(
      "INSERT INTO enlaces_locatario (empresa_id, referencia, prefijo, huella, vence, creado_por) VALUES ($1, $2, $3, $4, now() + make_interval(days => $5), $6) RETURNING id, vence",
      [ctx.empresaId, input.referencia, token.slice(0, 10), huellaDe(token), input.dias, ctx.user.id],
    );
    await audit({ actorId: ctx.user.id, action: "locatario.link_created", detail: { empresa: ctx.empresaId, enlace: rows[0].id, referencia: input.referencia, dias: input.dias } });
    return { id: rows[0].id, ruta: `/locatario/${token}`, vence: rows[0].vence };
  }),

  revocar: gestionProcedure.input(z.object({ id: z.number().int().positive().max(2_147_483_647) })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query("UPDATE enlaces_locatario SET revocado_at = now() WHERE id = $1 AND empresa_id = $2 AND revocado_at IS NULL", [input.id, ctx.empresaId]);
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese enlace ya no está vigente." });
    await audit({ actorId: ctx.user.id, action: "locatario.link_revoked", detail: { empresa: ctx.empresaId, enlace: input.id } });
    return { ok: true };
  }),
});

type Enlace = { id: number; empresaId: number; empresa: string; nit: string; referencia: string; vence: Date };
const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
/** Ventana del contrato para una placa: lo ocurrido entre el inicio y el fin (o hoy). */
const EN_VENTANA = (campo: string) => `EXISTS (SELECT 1 FROM contratos c WHERE c.empresa_id = $1 AND c.referencia = $2 AND c.placa = x.placa AND x.${campo} >= c.desde AND x.${campo} <= coalesce(c.hasta, ${HOY}))`;

/** El enlace vigente que corresponde al token, y cuenta el uso. `null` si no existe, venció o fue revocado. */
async function enlaceDe(token: string): Promise<Enlace | null> {
  if (!TOKEN.test(token)) return null;
  const { rows: [enlace] } = await db().query<Enlace>(
    `UPDATE enlaces_locatario l SET usos = usos + 1, ultimo_uso = now() FROM empresas e
     WHERE l.huella = $1 AND l.revocado_at IS NULL AND l.vence > now() AND e.id = l.empresa_id AND e.activa
     RETURNING l.id, l.empresa_id AS "empresaId", e.nombre AS empresa, e.nit, l.referencia, l.vence`,
    [huellaDe(token)],
  );
  return enlace ?? null;
}

/**
 * La carpeta del vehículo para el PESV del locatario: documentos, impuesto, siniestros declarados, mantenimiento,
 * último kilometraje e infracciones por código de cada año (paso 20, literal k). Solo lo ocurrido mientras el vehículo
 * estuvo bajo este contrato; no incluye costos de la empresa ni códigos de conductor.
 */
async function carpetaDe(empresaId: number, referencia: string) {
  const p = [empresaId, referencia];
  const [documentos, impuestos, siniestros, mantenimientos, lecturas, infracciones] = await Promise.all([
    db().query<{ placa: string; marca: string | null; linea: string | null; modelo: number | null; soat: string | null; rtm: string | null; verificado: Date | null }>(
      `SELECT v.placa, v.marca, v.linea, v.modelo, to_char(v.soat_vence, 'YYYY-MM-DD') AS soat, to_char(v.rtm_vence, 'YYYY-MM-DD') AS rtm, v.documentos_at AS verificado
       FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa IN (SELECT placa FROM contratos WHERE empresa_id = $1 AND referencia = $2) ORDER BY v.placa`, p),
    db().query<{ placa: string; vigencia: number; departamento: string | null; estado: string; valor: string | null; pagado: string | null }>(
      `SELECT x.placa, x.vigencia, x.departamento, x.estado, x.valor, to_char(x.fecha_pago, 'YYYY-MM-DD') AS pagado FROM impuestos x
       WHERE x.empresa_id = $1 AND EXISTS (SELECT 1 FROM contratos c WHERE c.empresa_id = $1 AND c.referencia = $2 AND c.placa = x.placa
             AND x.vigencia BETWEEN extract(year FROM c.desde) AND extract(year FROM coalesce(c.hasta, ${HOY})))
       ORDER BY x.placa, x.vigencia DESC`, p),
    db().query<{ placa: string; ocurrido: string; municipio: string | null; tipo: TipoSiniestro; heridos: number; fallecidos: number; laboral: boolean | null; reclamo: keyof typeof RECLAMO_TEXTO }>(
      `SELECT x.placa, to_char(x.ocurrido, 'YYYY-MM-DD') AS ocurrido, x.municipio, x.tipo, x.heridos, x.fallecidos, x.laboral, x.reclamo FROM siniestros x
       WHERE x.empresa_id = $1 AND ${EN_VENTANA("ocurrido")} ORDER BY x.ocurrido DESC LIMIT 500`, p),
    db().query<{ placa: string; fecha: string; kilometraje: number | null; tipo: string; descripcion: string | null; taller: string | null }>(
      `SELECT x.placa, to_char(x.fecha, 'YYYY-MM-DD') AS fecha, x.kilometraje, x.tipo, x.descripcion, x.taller FROM mantenimientos x
       WHERE x.empresa_id = $1 AND ${EN_VENTANA("fecha")} ORDER BY x.fecha DESC LIMIT 500`, p),
    db().query<{ placa: string; leido: string; kilometraje: number }>(
      `SELECT DISTINCT ON (x.placa) x.placa, to_char(x.leido, 'YYYY-MM-DD') AS leido, x.kilometraje FROM lecturas_odometro x
       WHERE x.empresa_id = $1 AND ${EN_VENTANA("leido")} ORDER BY x.placa, x.leido DESC`, p),
    db().query<{ anio: number; codigo: string | null; descripcion: string | null; n: string; valor: string }>(
      `SELECT extract(year FROM k.fecha_comparendo)::int AS anio, k.codigo_infraccion AS codigo, min(k.descripcion_infraccion) AS descripcion, count(*) AS n, sum(coalesce(k.valor_infraccion, k.valor, 0)) AS valor
       FROM cartera k ${CONTRATO_DE} WHERE k.empresa_id = $1 AND ct.referencia = $2 AND k.fecha_comparendo IS NOT NULL
       GROUP BY 1, 2 ORDER BY 1 DESC, count(*) DESC, 2`, p),
  ]);
  const hoy = hoyBogota();
  const km = new Map(lecturas.rows.map(row => [row.placa, { kilometraje: row.kilometraje, leido: row.leido }]));
  return {
    documentos: documentos.rows.map(row => {
      const soat = estadoDocumento(row.soat, hoy), rtm = estadoDocumento(row.rtm, hoy);
      return {
        placa: row.placa, vehiculo: [row.marca, row.linea, row.modelo].filter(Boolean).join(" ") || null, verificado: row.verificado?.toISOString() ?? null,
        soat: { vence: row.soat, estado: soat, texto: ESTADO_DOCUMENTO_TEXTO[soat] }, rtm: { vence: row.rtm, estado: rtm, texto: ESTADO_DOCUMENTO_TEXTO[rtm] },
        odometro: km.get(row.placa) ?? null,
      };
    }),
    impuestos: impuestos.rows.map(row => ({ placa: row.placa, vigencia: row.vigencia, departamento: row.departamento, estado: row.estado, texto: row.estado === "al_dia" ? "Al día" : row.estado === "en_cobro" ? "En cobro coactivo" : "En mora", valor: row.valor === null ? null : Number(row.valor), pagado: row.pagado })),
    siniestros: siniestros.rows.map(row => ({ placa: row.placa, ocurrido: row.ocurrido, municipio: row.municipio, tipo: row.tipo, texto: TIPO_SINIESTRO_TEXTO[row.tipo], heridos: row.heridos, fallecidos: row.fallecidos, laboral: row.laboral, reclamo: RECLAMO_TEXTO[row.reclamo] })),
    mantenimientos: mantenimientos.rows.map(row => ({ placa: row.placa, fecha: row.fecha, kilometraje: row.kilometraje, tipo: row.tipo === "preventivo" ? "Preventivo" : "Correctivo", descripcion: row.descripcion, taller: row.taller })),
    infracciones: infracciones.rows.map(row => ({ anio: row.anio, codigo: row.codigo ?? "Sin código", descripcion: oraciones(row.descripcion), n: Number(row.n), valor: Number(row.valor) })),
  };
}

/** Lo que ve el locatario con un enlace vigente. `null` si el enlace no existe, venció o fue revocado. */
export async function portalDe(token: string) {
  const enlace = await enlaceDe(token);
  if (!enlace) return null;
  const [vehiculos, filas, carpeta] = await Promise.all([
    db().query<{ placa: string; desde: string; hasta: string | null }>(
      "SELECT placa, to_char(desde, 'YYYY-MM-DD') AS desde, to_char(hasta, 'YYYY-MM-DD') AS hasta FROM contratos WHERE empresa_id = $1 AND referencia = $2 ORDER BY placa, desde",
      [enlace.empresaId, enlace.referencia],
    ),
    db().query<{ numero: string; placa: string | null; fecha: string | null; codigo: string | null; descripcion: string | null; secretaria: string | null; figura: boolean; pago: string | null; valor: string; recobro: string | null }>(
      `SELECT k.numero, k.placa, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion,
              k.secretaria, k.figura, k.pago_abierto AS pago, ${VALOR_RECOBRO} AS valor, r.estado AS recobro
       FROM cartera k ${CONTRATO_DE} LEFT JOIN recobros r ON r.empresa_id = k.empresa_id AND r.numero = k.numero
       WHERE k.empresa_id = $1 AND ct.referencia = $2 ORDER BY k.figura DESC, k.fecha_comparendo DESC NULLS LAST, k.numero LIMIT ${TOPE_FILAS + 1}`,
      [enlace.empresaId, enlace.referencia],
    ),
    carpetaDe(enlace.empresaId, enlace.referencia),
  ]);
  const comparendos = filas.rows.slice(0, TOPE_FILAS).map(row => ({
    numero: row.numero, placa: row.placa, fecha: row.fecha, codigo: row.codigo, descripcion: oraciones(row.descripcion), secretaria: row.secretaria,
    situacion: row.figura ? "Pendiente" : row.pago === "SI" ? "Pagado" : "Ya no está pendiente",
    pendiente: row.figura, valor: Number(row.valor),
    recobro: RECOBRO[(row.recobro ?? "por_cobrar") as EstadoRecobro],
  }));
  const pendientes = comparendos.filter(item => item.pendiente);
  const alertas = carpeta.documentos.filter(item => item.soat.estado === "vencido" || item.rtm.estado === "vencido").length;
  const sinDato = carpeta.documentos.filter(item => item.soat.estado === "sin_dato" || item.rtm.estado === "sin_dato").length;
  return {
    empresa: enlace.empresa, nit: enlace.nit, referencia: enlace.referencia, vence: enlace.vence.toISOString(), al: new Date().toISOString(),
    vehiculos: vehiculos.rows, comparendos, recortado: filas.rows.length > TOPE_FILAS, carpeta,
    resumen: {
      total: comparendos.length, pendientes: pendientes.length, valorPendiente: pendientes.reduce((sum, item) => sum + item.valor, 0),
      documentosVencidos: alertas, documentosSinDato: sinDato, impuestoPendiente: carpeta.impuestos.filter(item => item.estado !== "al_dia").length, siniestros: carpeta.siniestros.length,
    },
  };
}

type Portal = NonNullable<Awaited<ReturnType<typeof portalDe>>>;
const dia = (iso: string | null) => (iso ? new Date(`${iso}T12:00:00Z`).toLocaleDateString("es-CO", { timeZone: "UTC" }) : "Sin dato");

/** La carpeta en PDF, para que el locatario la guarde como evidencia de su PESV y use el literal k en su reporte anual. */
async function carpetaPdf(data: Portal, anio: number, res: Response) {
  // Carga diferida: informes importa el enrutador, que importa este módulo.
  const { cover, finish, heading, money, number, open, paragraph, table, tiles } = await import("./informes");
  const doc = open(`Carpeta PESV del contrato ${data.referencia}`);
  const del = data.carpeta.infracciones.filter(row => row.anio === anio);
  cover(doc, "Carpeta del vehículo para el PESV", `Contrato ${data.referencia}`,
    `Información de ${data.empresa} sobre los vehículos de este contrato, solo de lo ocurrido mientras estuvieron bajo él. Sirve como evidencia para los pasos 17 (mantenimiento) y 20 (literal k, infracciones por código) del Plan Estratégico de Seguridad Vial del locatario (Resolución 40595 de 2022).`,
    data.resumen.documentosVencidos ? { text: `${number(data.resumen.documentosVencidos)} con documentos vencidos`, ok: false }
      : data.resumen.documentosSinDato ? { text: "Documentos por verificar en el registro", ok: false }
        : { text: "Seguro y revisión al día", ok: true });
  tiles(doc, [
    { label: "Vehículos", value: number(data.vehiculos.length) },
    { label: "Comparendos pendientes", value: number(data.resumen.pendientes) },
    { label: `Infracciones ${anio}`, value: number(del.reduce((sum, row) => sum + row.n, 0)) },
    { label: "Siniestros declarados", value: number(data.resumen.siniestros) },
  ]);
  heading(doc, "Documentos", "Seguro obligatorio y revisión técnico-mecánica");
  const tono = (valor: string) => (valor.startsWith("Vigente") ? "ok" as const : valor.startsWith("Vencido") ? "peligro" as const : valor.startsWith("Por vencer") ? "aviso" as const : "neutro" as const);
  table(doc, [{ title: "Placa", width: 0.12 }, { title: "Vehículo", width: 0.26 }, { title: "Seguro obligatorio", width: 0.22, tono }, { title: "Revisión", width: 0.22, tono }, { title: "Kilometraje", width: 0.18, right: true }],
    data.carpeta.documentos.map(row => [row.placa, row.vehiculo ?? "", `${row.soat.texto}${row.soat.vence ? `, ${dia(row.soat.vence)}` : ""}`, `${row.rtm.texto}${row.rtm.vence ? `, ${dia(row.rtm.vence)}` : ""}`, row.odometro ? `${number(row.odometro.kilometraje)} km` : "Sin lectura"]));
  heading(doc, "Literal k", `Infracciones por código de ${anio}`);
  if (del.length) table(doc, [{ title: "Código", width: 0.12 }, { title: "Infracción", width: 0.58 }, { title: "Cantidad", width: 0.12, right: true }, { title: "Valor", width: 0.18, right: true }],
    del.map(row => [row.codigo, row.descripcion ?? "", number(row.n), money(row.valor)]));
  else paragraph(doc, `Sin comparendos de ${anio} atribuidos a este contrato.`);
  if (data.carpeta.impuestos.length) {
    heading(doc, "Impuesto", "Impuesto vehicular por vigencia");
    table(doc, [{ title: "Placa", width: 0.14 }, { title: "Vigencia", width: 0.12 }, { title: "Departamento", width: 0.3 }, { title: "Estado", width: 0.2, tono: valor => (valor === "Al día" ? "ok" : "aviso") }, { title: "Valor", width: 0.24, right: true }],
      data.carpeta.impuestos.map(row => [row.placa, String(row.vigencia), row.departamento ?? "", row.texto, money(row.valor)]));
  }
  heading(doc, "Siniestros", "Siniestros declarados");
  if (data.carpeta.siniestros.length) table(doc, [{ title: "Fecha", width: 0.13 }, { title: "Placa", width: 0.11 }, { title: "Tipo", width: 0.22 }, { title: "Municipio", width: 0.2 }, { title: "Lesionados", width: 0.12, right: true }, { title: "Reclamación", width: 0.22 }],
    data.carpeta.siniestros.map(row => [dia(row.ocurrido), row.placa, row.texto, row.municipio ?? "", `${number(row.heridos)} / ${number(row.fallecidos)}`, row.reclamo]));
  else paragraph(doc, "Sin siniestros declarados durante el contrato.");
  heading(doc, "Hoja de vida", "Mantenimientos registrados");
  if (data.carpeta.mantenimientos.length) table(doc, [{ title: "Fecha", width: 0.13 }, { title: "Placa", width: 0.11 }, { title: "Tipo", width: 0.14 }, { title: "Kilometraje", width: 0.14, right: true }, { title: "Trabajo", width: 0.32 }, { title: "Taller", width: 0.16 }],
    data.carpeta.mantenimientos.map(row => [dia(row.fecha), row.placa, row.tipo, row.kilometraje === null ? "" : `${number(row.kilometraje)} km`, row.descripcion ?? "", row.taller ?? ""]));
  else paragraph(doc, "Sin mantenimientos registrados durante el contrato.");
  paragraph(doc, "Lesionados: heridos / fallecidos, como cifras. Documento de solo lectura generado con la información registrada en la plataforma a la fecha de emisión.");
  finish(doc, res, `carpeta-pesv-${data.referencia.replace(/[^A-Za-z0-9_-]/g, "_")}-${anio}.pdf`, `Carpeta PESV del contrato ${data.referencia}`, { nombre: data.empresa, nit: data.nit });
}

export function registerLocatario(app: Express) {
  app.get("/api/locatario/:token/carpeta/:anio.pdf", async (req: Request, res: Response) => {
    res.setHeader("X-Robots-Tag", "noindex, nofollow");
    if (!attempt(`locatario:${req.ip}`, 120)) { res.status(429).type("text").send("Demasiadas consultas seguidas. Intenta de nuevo en unos minutos."); return; }
    const anio = Number(req.params.anio);
    if (!Number.isInteger(anio) || anio < 2000 || anio > 2100) { res.status(404).type("text").send("El año no es válido."); return; }
    try {
      const data = await portalDe(String(req.params.token));
      if (!data) { res.status(404).type("text").send("Este enlace no existe, venció o fue revocado. Pídele uno nuevo a la empresa."); return; }
      await carpetaPdf(data, anio, res);
    } catch {
      if (!res.headersSent) res.status(500).type("text").send("No fue posible generar la carpeta. Intenta de nuevo en unos minutos.");
    }
  });
  app.get("/api/locatario/:token", async (req: Request, res: Response) => {
    res.setHeader("X-Robots-Tag", "noindex, nofollow");
    if (!attempt(`locatario:${req.ip}`, 120)) { res.status(429).json({ error: "Demasiadas consultas seguidas. Intenta de nuevo en unos minutos." }); return; }
    try {
      const data = await portalDe(String(req.params.token));
      if (!data) { res.status(404).json({ error: "Este enlace no existe, venció o fue revocado. Pídele uno nuevo a la empresa." }); return; }
      res.json(data);
    } catch {
      res.status(500).json({ error: "No fue posible cargar la información. Intenta de nuevo en unos minutos." });
    }
  });
}
