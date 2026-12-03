/**
 * API para el sistema de la empresa: consulta de comparendos, vehículos y derechos de petición, y carga de
 * vehículos. Se entra con una clave de la empresa en la cabecera Authorization; cada clave solo ve su empresa.
 */
import express, { type Express, type Request, type Response } from "express";
import { CONTRATO_DE } from "./contratos";
import { esDiaReal } from "@shared/fechas";
import { db } from "./db";
import { huellaDe } from "./integraciones";

const POR_PAGINA = 100;
const TOPE_POR_MINUTO = 120;
const usos = new Map<number, { minuto: number; n: number }>();
const dia = (value: unknown) => (esDiaReal(value, "1990-01-01") ? value : null);
const pagina = (value: unknown) => { const n = Number(value ?? 1); return Number.isInteger(n) && n >= 1 && n <= 100_000 ? n : 1; };
const n = (value: string | null) => (value === null ? null : Number(value));

/** El primer filtro presente que no cumple su regla, o null. */
function filtrosInvalidos(query: Request["query"], reglas: Record<string, (value: unknown) => boolean>): string | null {
  for (const [nombre, valida] of Object.entries(reglas)) if (query[nombre] !== undefined && !valida(query[nombre])) return nombre;
  return null;
}

type Clave = { id: number; empresaId: number; escritura: boolean };
async function autenticar(req: Request, res: Response): Promise<Clave | null> {
  // Sin cabecera se dice que falta la clave; con una cabecera que no tiene la forma de una clave, que no es válida.
  if (!req.headers.authorization?.trim()) { res.status(401).setHeader("WWW-Authenticate", "Bearer").json({ error: "Falta la clave: envíala en la cabecera Authorization, con la palabra Bearer seguida de la clave." }); return null; }
  const dada = /^Bearer (cmp_[A-Za-z0-9_-]{20,80})$/.exec(req.headers.authorization ?? "")?.[1];
  const found = dada ? await db().query<{ id: number; empresaId: number; escritura: boolean }>(
    `UPDATE api_claves c SET ultimo_uso_at = now() FROM empresas e WHERE c.huella = $1 AND c.revocada_at IS NULL AND e.id = c.empresa_id AND e.activa RETURNING c.id, c.empresa_id AS "empresaId", c.escritura`,
    [huellaDe(dada)],
  ) : null;
  const clave = found?.rows[0];
  if (!clave) { res.status(401).json({ error: "Clave inválida o revocada." }); return null; }
  const minuto = Math.floor(Date.now() / 60_000), uso = usos.get(clave.id);
  if (!uso || uso.minuto !== minuto) usos.set(clave.id, { minuto, n: 1 });
  else if (++uso.n > TOPE_POR_MINUTO) { res.setHeader("Retry-After", "60"); res.status(429).json({ error: `Máximo ${TOPE_POR_MINUTO} consultas por minuto.` }); return null; }
  return clave;
}
const ruta = (work: (req: Request, res: Response, clave: Clave) => Promise<void>) => async (req: Request, res: Response) => {
  try {
    const clave = await autenticar(req, res);
    if (clave) await work(req, res, clave);
  } catch (error) {
    console.warn("[api v1] error:", (error as { code?: string }).code ?? (error as Error).name);
    if (!res.headersSent) res.status(500).json({ error: "Ocurrió un error. Inténtalo de nuevo en unos minutos." });
  }
};

export function registerApiPublica(app: Express) {
  // La carga de vehículos puede traer miles de placas: este tramo acepta cuerpos más grandes que el resto.
  app.use("/api/v1", express.json({ limit: "300kb" }));

  app.get("/api/v1/comparendos", ruta(async (req, res, clave) => {
    // Un filtro mal escrito no se ignora en silencio: devolver todo haría creer que se filtró.
    const malo = filtrosInvalidos(req.query, { estado: v => ["pendientes", "resueltos", "todos"].includes(String(v)), placa: v => typeof v === "string" && /^[A-Za-z0-9]{4,8}$/.test(v), desde: v => dia(v) !== null, pagina: v => pagina(v) === Number(v) });
    if (malo) { res.status(400).json({ error: `El filtro «${malo}» no es válido.` }); return; }
    const estado = req.query.estado === "resueltos" ? "resueltos" : req.query.estado === "todos" ? "todos" : "pendientes";
    const where = ["k.empresa_id = $1"], params: unknown[] = [clave.empresaId];
    if (estado !== "todos") where.push(estado === "pendientes" ? "k.figura" : "NOT k.figura");
    if (typeof req.query.placa === "string" && /^[A-Za-z0-9]{4,8}$/.test(req.query.placa)) { params.push(req.query.placa.toUpperCase()); where.push(`k.placa = $${params.length}`); }
    const desde = dia(req.query.desde);
    if (desde) { params.push(desde); where.push(`(k.primera_vez AT TIME ZONE 'America/Bogota')::date >= $${params.length}::date`); }
    const p = pagina(req.query.pagina);
    const total = await db().query<{ n: string }>(`SELECT count(*) AS n FROM cartera k WHERE ${where.join(" AND ")}`, params);
    const { rows } = await db().query<Record<string, string | boolean | null>>(
      `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.figura,
              coalesce(k.estado_cartera, k.estado_comparendo) AS estado, k.valor_pagar AS pagar, k.valor_infraccion AS sancion, k.nro_coactivo IS NOT NULL AS cobro, k.electronico, k.pago_abierto = 'SI' AS pagado,
              to_char(k.primera_vez AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') AS detectado, to_char(k.dejo_de_figurar_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') AS resuelto, p.codigo AS peticion, p.estado AS "peticionEstado", ct.referencia AS contrato
       FROM cartera k LEFT JOIN peticion_items i ON i.empresa_id = k.empresa_id AND i.numero = k.numero LEFT JOIN peticiones p ON p.id = i.peticion_id ${CONTRATO_DE}
       WHERE ${where.join(" AND ")} ORDER BY k.primera_vez DESC, k.numero LIMIT ${POR_PAGINA} OFFSET $${params.length + 1}`,
      [...params, (p - 1) * POR_PAGINA],
    );
    res.json({
      total: Number(total.rows[0].n), pagina: p, por_pagina: POR_PAGINA,
      comparendos: rows.map(row => ({
        numero: row.numero, placa: row.placa, autoridad: row.secretaria, infraccion: row.codigo, descripcion: row.descripcion, fecha: row.fecha, pendiente: row.figura, estado: row.figura ? row.estado ?? "Pendiente" : row.pagado ? "Pagado" : "Resuelto",
        valor_por_pagar: n(row.pagar as string | null), valor_sancion: n(row.sancion as string | null), en_cobro_coactivo: row.cobro, detectado_por_camara: row.electronico, detectado: row.detectado, resuelto: row.resuelto,
        contrato: row.contrato,
        derecho_peticion: row.peticion ? { codigo: row.peticion, estado: row.peticionEstado === "enviado" ? "enviado" : "por_enviar" } : null,
      })),
    });
  }));

  app.get("/api/v1/vehiculos", ruta(async (req, res, clave) => {
    if (filtrosInvalidos(req.query, { pagina: v => pagina(v) === Number(v) })) { res.status(400).json({ error: "El filtro «pagina» no es válido." }); return; }
    const p = pagina(req.query.pagina);
    const total = await db().query<{ n: string }>("SELECT count(*) AS n FROM vehiculos WHERE empresa_id = $1", [clave.empresaId]);
    const { rows } = await db().query<{ placa: string; verificada: string | null; pendientes: string; valor: string; soat: string | null; rtm: string | null }>(
      `SELECT v.placa, to_char(v.consultada_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"Z"') AS verificada, to_char(v.soat_vence, 'YYYY-MM-DD') AS soat, to_char(v.rtm_vence, 'YYYY-MM-DD') AS rtm, count(k.id) FILTER (WHERE k.figura) AS pendientes, coalesce(sum(k.valor_pagar) FILTER (WHERE k.figura), 0) AS valor
       FROM vehiculos v LEFT JOIN cartera k ON k.empresa_id = v.empresa_id AND k.placa = v.placa WHERE v.empresa_id = $1 GROUP BY v.id ORDER BY v.placa LIMIT ${POR_PAGINA} OFFSET $2`,
      [clave.empresaId, (p - 1) * POR_PAGINA],
    );
    res.json({ total: Number(total.rows[0].n), pagina: p, por_pagina: POR_PAGINA, vehiculos: rows.map(row => ({ placa: row.placa, comparendos_pendientes: Number(row.pendientes), valor_por_pagar: Number(row.valor), ultima_verificacion: row.verificada, vence_seguro_obligatorio: row.soat, vence_tecnico_mecanica: row.rtm })) });
  }));

  app.post("/api/v1/vehiculos", ruta(async (req, res, clave) => {
    if (!clave.escritura) { res.status(403).json({ error: "Esta clave es solo de consulta." }); return; }
    const lista: unknown = (req.body as { placas?: unknown } | undefined)?.placas;
    if (!Array.isArray(lista) || lista.length === 0 || lista.length > 5000) { res.status(400).json({ error: "Envía entre 1 y 5.000 placas en «placas»." }); return; }
    const limpias = lista.map(item => (typeof item === "string" ? item.trim().toUpperCase() : ""));
    const validas = [...new Set(limpias.filter(item => /^[A-Z0-9]{5,7}$/.test(item)))];
    const { rowCount } = validas.length ? await db().query("INSERT INTO vehiculos (empresa_id, placa) SELECT $1, unnest($2::text[]) ON CONFLICT DO NOTHING", [clave.empresaId, validas]) : { rowCount: 0 };
    await db().query("INSERT INTO audit_log (action, detail) VALUES ('api.flota.added', $1)", [JSON.stringify({ empresa: clave.empresaId, clave: clave.id, placas: rowCount })]);
    res.json({ recibidas: lista.length, validas: validas.length, nuevas: rowCount ?? 0, rechazadas: limpias.filter(item => !/^[A-Z0-9]{5,7}$/.test(item)).slice(0, 50) });
  }));

  app.get("/api/v1/peticiones", ruta(async (req, res, clave) => {
    if (filtrosInvalidos(req.query, { pagina: v => pagina(v) === Number(v) })) { res.status(400).json({ error: "El filtro «pagina» no es válido." }); return; }
    const p = pagina(req.query.pagina);
    const total = await db().query<{ n: string }>("SELECT count(*) AS n FROM peticiones WHERE empresa_id = $1", [clave.empresaId]);
    const { rows } = await db().query<Record<string, string | number | null>>(
      `SELECT codigo, secretaria, estado, comparendos, valor, to_char(created_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS generado, to_char(enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS enviado,
              canal, radicado, to_char(respuesta_at, 'YYYY-MM-DD') AS respuesta, respuesta_sentido AS sentido
       FROM peticiones WHERE empresa_id = $1 ORDER BY id DESC LIMIT ${POR_PAGINA} OFFSET $2`,
      [clave.empresaId, (p - 1) * POR_PAGINA],
    );
    res.json({
      total: Number(total.rows[0].n), pagina: p, por_pagina: POR_PAGINA,
      peticiones: rows.map(row => ({ codigo: row.codigo, autoridad: row.secretaria, estado: row.estado === "enviado" ? "enviado" : "por_enviar", comparendos: row.comparendos, valor: Number(row.valor), generado: row.generado, enviado: row.enviado, medio: row.canal, radicado: row.radicado, respuesta: row.respuesta, sentido: row.sentido })),
    });
  }));
}
