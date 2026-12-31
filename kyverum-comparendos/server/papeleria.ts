/**
 * Papelería de la empresa para sus derechos de petición: el membrete que encabeza cada hoja, la firma que va sobre el
 * nombre de quien suscribe y una línea de pie de página. Las imágenes se guardan en la base y solo las ve su empresa.
 */
import crypto from "node:crypto";
import type { PoolClient } from "pg";
import express, { type Express, type Request, type Response } from "express";
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageUsers } from "@shared/roles";
import { audit, db } from "./db";
import { createContext, empresaProcedure, router } from "./trpc";

export type Papeleria = { membrete: Buffer | null; firma: Buffer | null; pie: string };
export const SIN_PAPELERIA: Papeleria = { membrete: null, firma: null, pie: "" };
const TOPE = 400 * 1024;
type Cual = "membrete" | "firma";
const cualDe = (value: unknown): Cual | null => (value === "membrete" || value === "firma" ? value : null);
/** Ancho y alto de un PNG o JPEG, leídos de su encabezado; null si el archivo no los trae completos. */
export function medidas(data: Buffer): { ancho: number; alto: number } | null {
  if (tipoDeImagen(data) === "image/png") return data.length >= 24 && data.subarray(12, 16).toString("latin1") === "IHDR" ? { ancho: data.readUInt32BE(16), alto: data.readUInt32BE(20) } : null;
  // JPEG: se recorren los segmentos hasta el que declara el tamaño del cuadro.
  for (let i = 2; i + 9 < data.length;) {
    if (data[i] !== 0xff) return null;
    const marca = data[i + 1], largo = data.readUInt16BE(i + 2);
    if (marca >= 0xc0 && marca <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(marca)) return { alto: data.readUInt16BE(i + 5), ancho: data.readUInt16BE(i + 7) };
    i += 2 + largo;
  }
  return null;
}
/** Más que esto no aporta nitidez en una hoja carta y cuesta mucha memoria al armar cada documento. */
const TOPE_PIXELES = 6_000_000, TOPE_LADO = 5000;

/** PNG o JPEG por sus primeros bytes: el tipo que declara el navegador no se toma por cierto. */
export function tipoDeImagen(data: Buffer): "image/png" | "image/jpeg" | null {
  if (data.length > 8 && data.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))) return "image/png";
  if (data.length > 3 && data[0] === 0xff && data[1] === 0xd8 && data[2] === 0xff) return "image/jpeg";
  return null;
}

/** La papelería es parte del documento: si cambia, los aprobados sin enviar vuelven a necesitar aprobación. */
const retirarAprobaciones = (empresaId: number) => db().query("UPDATE peticiones SET aprobado_at = NULL, aprobado_por = NULL WHERE empresa_id = $1 AND estado = 'generado' AND aprobado_at IS NOT NULL", [empresaId]);

export async function papeleriaDe(empresaId: number): Promise<Papeleria> {
  const { rows } = await db().query<Papeleria>("SELECT membrete, firma, pie FROM empresa_papeleria WHERE empresa_id = $1", [empresaId]);
  return rows[0] ?? SIN_PAPELERIA;
}

/** Huella del contenido de la papelería; la misma fórmula que usa la migración 0038. */
const huellaDe = (p: Papeleria) => crypto.createHash("md5").update(`${p.membrete?.toString("hex") ?? ""}|${p.firma?.toString("hex") ?? ""}|${p.pie ?? ""}`).digest("hex");

/**
 * Guarda (o reutiliza) la versión de la papelería vigente de la empresa y devuelve su id. Se llama al enviar un documento
 * para que salga siempre con la papelería de ese momento, como su firmante.
 */
export async function congelarPapeleria(client: Pick<PoolClient, "query">, empresaId: number): Promise<number> {
  const { rows: [actual] } = await client.query<Papeleria>("SELECT membrete, firma, pie FROM empresa_papeleria WHERE empresa_id = $1", [empresaId]);
  const p = actual ?? SIN_PAPELERIA;
  const { rows: [v] } = await client.query<{ id: number }>(
    `INSERT INTO papeleria_versiones (empresa_id, huella, membrete, firma, pie) VALUES ($1, $2, $3, $4, $5)
     ON CONFLICT (empresa_id, huella) DO UPDATE SET huella = excluded.huella RETURNING id`,
    [empresaId, huellaDe(p), p.membrete, p.firma, p.pie ?? ""]);
  return v.id;
}

/** La papelería con que sale un documento: la congelada al enviarlo o, si aún no se envía, la vigente. */
export async function papeleriaDelDocumento(empresaId: number, versionId: number | null): Promise<Papeleria> {
  if (versionId === null) return papeleriaDe(empresaId);
  const { rows: [v] } = await db().query<Papeleria>("SELECT membrete, firma, pie FROM papeleria_versiones WHERE id = $1 AND empresa_id = $2", [versionId, empresaId]);
  return v ?? papeleriaDe(empresaId);
}

/** Margen superior de la hoja: con membrete, el texto empieza más abajo. */
export const margenSuperior = (pap: Papeleria, base: number) => (pap.membrete ? base + 46 : base);

const abiertas = new WeakMap<PDFKit.PDFDocument, unknown>();
/** Dibuja el membrete arriba y el pie abajo de la hoja actual. Una imagen dañada nunca tumba el documento. */
export function membretar(doc: PDFKit.PDFDocument, pap: Papeleria, margen: number, ancho: number, gris: string) {
  if (pap.membrete) {
    // La imagen se incrusta una sola vez y se repite en cada hoja.
    try {
      let imagen = abiertas.get(doc);
      if (imagen === undefined) { imagen = (doc as unknown as { openImage: (src: Buffer) => unknown }).openImage(pap.membrete); abiertas.set(doc, imagen); }
      if (imagen) doc.image(imagen as never, margen, 26, { fit: [ancho, 60] });
    } catch { abiertas.set(doc, null); /* imagen ilegible: la hoja sale sin membrete */ }
  }
  if (pap.pie) {
    // Un solo renglón: si el texto no cabe, se reduce la letra hasta 6 puntos y lo que sobre se corta con puntos suspensivos.
    let tam = 7.5;
    doc.font("r");
    while (tam > 6 && doc.fontSize(tam).widthOfString(pap.pie) > ancho) tam -= 0.25;
    doc.fontSize(tam).fillColor(gris).text(pap.pie, margen, doc.page.height - 66, { width: ancho, height: tam + 2, align: "center", lineBreak: false, ellipsis: true });
  }
}

/** El espacio de la firma, después de «Atentamente,»: la imagen si existe, o el espacio en blanco para firmar a mano. */
export function firmar(doc: PDFKit.PDFDocument, pap: Papeleria, x: number) {
  if (!pap.firma) { doc.moveDown(3.2); return; }
  const y = doc.y + 4;
  try { doc.image(pap.firma, x, y, { fit: [210, 58] }); } catch { /* imagen ilegible: queda el espacio */ }
  doc.y = y + 60;
}

export const papeleriaRouter = router({
  estado: empresaProcedure.query(async ({ ctx }) => {
    const [pap, muestra] = await Promise.all([
      db().query<{ membrete: boolean; firma: boolean; pie: string; actualizado: Date }>("SELECT membrete IS NOT NULL AS membrete, firma IS NOT NULL AS firma, pie, updated_at AS actualizado FROM empresa_papeleria WHERE empresa_id = $1", [ctx.empresaId]),
      db().query<{ id: number; codigo: string }>("SELECT id, codigo FROM peticiones WHERE empresa_id = $1 ORDER BY (estado = 'generado') DESC, id DESC LIMIT 1", [ctx.empresaId]),
    ]);
    const row = pap.rows[0];
    return { membrete: row?.membrete ?? false, firma: row?.firma ?? false, pie: row?.pie ?? "", actualizado: row ? row.actualizado.toISOString() : null, muestra: muestra.rows[0] ?? null, puedeEditar: canManageUsers(ctx.user.role) };
  }),

  guardarPie: empresaProcedure.input(z.object({ pie: z.string().trim().max(200).refine(value => !/[\u0000-\u001f]/.test(value), "El pie de página va en una sola línea.") })).mutation(async ({ ctx, input }) => {
    if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede cambiar la papelería." });
    await db().query("INSERT INTO empresa_papeleria (empresa_id, pie, updated_by) VALUES ($1, $2, $3) ON CONFLICT (empresa_id) DO UPDATE SET pie = excluded.pie, updated_by = excluded.updated_by, updated_at = now()", [ctx.empresaId, input.pie, ctx.user.id]);
    await retirarAprobaciones(ctx.empresaId);
    await audit({ actorId: ctx.user.id, action: "papeleria.pie", detail: { empresa: ctx.empresaId } });
    return { ok: true };
  }),
});

export function registerPapeleria(app: Express) {
  const sesion = async (req: Request, res: Response, escribe: boolean) => {
    const ctx = await createContext({ req, res } as never);
    if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).json({ error: "Inicia sesión para continuar." }); return null; }
    if (ctx.empresaId === null) { res.status(404).json({ error: "Aún no hay empresas creadas." }); return null; }
    if (escribe) {
      if (!canManageUsers(ctx.user.role)) { res.status(403).json({ error: "Tu cuenta no puede cambiar la papelería." }); return null; }
      // Los cambios solo se aceptan desde las propias páginas de la plataforma.
      let propio = false;
      try { propio = Boolean(req.headers.origin) && new URL(String(req.headers.origin)).host === req.headers.host; } catch { propio = false; }
      if (!propio) { res.status(403).json({ error: "Origen no permitido" }); return null; }
    }
    return { empresaId: ctx.empresaId, userId: ctx.user.id };
  };
  const seguro = (work: (req: Request, res: Response) => Promise<void>) => async (req: Request, res: Response) => {
    try { await work(req, res); } catch (error) {
      console.warn("[papeleria] error:", (error as { code?: string }).code ?? (error as Error).name);
      if (!res.headersSent) res.status(500).json({ error: "Ocurrió un error. Inténtalo de nuevo en unos minutos." });
    }
  };

  app.get("/api/papeleria/:cual", seguro(async (req, res) => {
    const cual = cualDe(req.params.cual), s = cual ? await sesion(req, res, false) : null;
    if (!cual) { res.status(404).json({ error: "No existe" }); return; }
    if (!s) return;
    const { rows } = await db().query<{ imagen: Buffer | null }>(`SELECT ${cual} AS imagen FROM empresa_papeleria WHERE empresa_id = $1`, [s.empresaId]);
    const imagen = rows[0]?.imagen, tipo = imagen ? tipoDeImagen(imagen) : null;
    if (!imagen || !tipo) { res.status(404).json({ error: "No hay imagen cargada." }); return; }
    res.setHeader("Content-Type", tipo);
    res.setHeader("Cache-Control", "private, no-store");
    res.end(imagen);
  }));

  app.put("/api/papeleria/:cual", express.raw({ type: ["image/png", "image/jpeg"], limit: TOPE }), seguro(async (req, res) => {
    const cual = cualDe(req.params.cual), s = cual ? await sesion(req, res, true) : null;
    if (!cual) { res.status(404).json({ error: "No existe" }); return; }
    if (!s) return;
    const data = Buffer.isBuffer(req.body) ? req.body : null;
    if (!data || !tipoDeImagen(data)) { res.status(400).json({ error: "La imagen debe ser PNG o JPG." }); return; }
    const tam = medidas(data);
    if (!tam || tam.ancho < 1 || tam.alto < 1) { res.status(400).json({ error: "La imagen está incompleta o dañada." }); return; }
    if (tam.ancho > TOPE_LADO || tam.alto > TOPE_LADO || tam.ancho * tam.alto > TOPE_PIXELES) { res.status(400).json({ error: `La imagen mide ${tam.ancho} por ${tam.alto} píxeles. Redúcela a máximo 5.000 píxeles por lado (y que ancho por alto no pase de 6 millones).` }); return; }
    await db().query(`INSERT INTO empresa_papeleria (empresa_id, ${cual}, updated_by) VALUES ($1, $2, $3) ON CONFLICT (empresa_id) DO UPDATE SET ${cual} = excluded.${cual}, updated_by = excluded.updated_by, updated_at = now()`, [s.empresaId, data, s.userId]);
    await retirarAprobaciones(s.empresaId);
    await audit({ actorId: s.userId, action: `papeleria.${cual}.cargado`, detail: { empresa: s.empresaId, bytes: data.length } });
    res.json({ ok: true });
  }));

  app.delete("/api/papeleria/:cual", seguro(async (req, res) => {
    const cual = cualDe(req.params.cual), s = cual ? await sesion(req, res, true) : null;
    if (!cual) { res.status(404).json({ error: "No existe" }); return; }
    if (!s) return;
    await db().query(`UPDATE empresa_papeleria SET ${cual} = NULL, updated_by = $2, updated_at = now() WHERE empresa_id = $1`, [s.empresaId, s.userId]);
    await retirarAprobaciones(s.empresaId);
    await audit({ actorId: s.userId, action: `papeleria.${cual}.quitado`, detail: { empresa: s.empresaId } });
    res.json({ ok: true });
  }));

  // Un archivo más grande que el tope responde con un mensaje propio.
  app.use("/api/papeleria", (error: { type?: string }, _req: Request, res: Response, next: (error?: unknown) => void) => {
    if (error?.type === "entity.too.large") { res.status(413).json({ error: "La imagen pesa más de 400 KB. Redúcela y vuelve a cargarla." }); return; }
    next(error);
  });
}
