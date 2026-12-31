/**
 * Descargas: los listados en Excel y la constancia del estado de un vehículo en PDF. Todo se limita a la empresa
 * que la persona está viendo.
 */
import fs from "node:fs";
import path from "node:path";
import type { Express, Request, Response } from "express";
import { ARGUMENTO } from "@shared/argumentos";
import { estadoLabel } from "@shared/estados";
import { RECOBRO, type EstadoRecobro } from "@shared/contratos";
import { recobroDe } from "./contratos";
import { db } from "./db";
import { PAGO_PARCIAL, condicionesCartera, filtrosCartera } from "./empresas";
import { condicionesSeguimiento, filtrosSeguimiento } from "./seguimiento";
import { cover, finish, heading, money, number, open, paragraph, table, tiles } from "./informes";
import { createContext } from "./trpc";
import { libro, type Celda, type Columna } from "./xlsx";

const dia = (value: string | null) => (value ? `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}` : "");
const hoy = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const n = (value: string | number | null) => (value === null ? null : Number(value));

type Contexto = { empresaId: number; empresa: { nombre: string; nit: string } };
export async function contexto(req: Request, res: Response): Promise<Contexto | null> {
  const ctx = await createContext({ req, res } as never);
  if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para descargar."); return null; }
  if (ctx.empresaId === null) { res.status(404).type("text").send("Aún no hay empresas creadas."); return null; }
  const { rows } = await db().query<{ nombre: string; nit: string }>("SELECT nombre, nit FROM empresas WHERE id = $1", [ctx.empresaId]);
  return { empresaId: ctx.empresaId, empresa: rows[0] };
}
export function enviar(res: Response, nombre: string, hojaNombre: string, columnas: Columna[], filas: Celda[][]) {
  res.setHeader("Content-Type", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
  res.setHeader("Content-Disposition", `attachment; filename="${nombre}-${hoy()}.xlsx"`);
  res.setHeader("Cache-Control", "private, no-store");
  res.end(libro(hojaNombre, columnas, filas));
}
export const seguro = (work: (req: Request, res: Response) => Promise<void>) => async (req: Request, res: Response) => {
  try { await work(req, res); } catch (error) {
    console.warn("[exportar] no se generó:", (error as Error).name ?? "error");
    if (!res.headersSent) res.status(500).type("text").send("No fue posible generar la descarga.");
  }
};

/** Una fila por vehículo de la flota, de mayor a menor valor pendiente. */
async function vehiculosDe(empresaId: number) {
  const { rows } = await db().query<{ placa: string; verificada: string | null; pendientes: string; valor: string; cobro: string; resueltos: string; soat: string | null; rtm: string | null }>(
    `SELECT v.placa, to_char(greatest(v.consultada_at, e.consultada_at) AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS verificada,
            count(k.id) FILTER (WHERE k.figura) AS pendientes, coalesce(sum(k.valor_pagar) FILTER (WHERE k.figura), 0) AS valor,
            count(k.id) FILTER (WHERE k.figura AND k.nro_coactivo IS NOT NULL) AS cobro, count(k.id) FILTER (WHERE NOT k.figura) AS resueltos,
            to_char(v.soat_vence, 'YYYY-MM-DD') AS soat, to_char(v.rtm_vence, 'YYYY-MM-DD') AS rtm
     FROM vehiculos v JOIN empresas e ON e.id = v.empresa_id LEFT JOIN cartera k ON k.empresa_id = v.empresa_id AND k.placa = v.placa
     WHERE v.empresa_id = $1 GROUP BY v.placa, v.consultada_at, e.consultada_at, v.soat_vence, v.rtm_vence ORDER BY 4 DESC, 3 DESC, v.placa`,
    [empresaId],
  );
  return rows.map(row => ({ placa: row.placa, verificada: row.verificada, pendientes: Number(row.pendientes), valor: Number(row.valor), cobro: Number(row.cobro), resueltos: Number(row.resueltos), soat: row.soat, rtm: row.rtm }));
}

type Vehiculo = Awaited<ReturnType<typeof vehiculosDe>>[number];

export function registerExportar(app: Express) {
  // Manual del sistema (PDF con capturas de pruebas reales). Solo con sesión: muestra pantallas con datos de la empresa.
  app.get("/api/manual.pdf", seguro(async (req, res) => {
    const ctx = await createContext({ req, res } as never);
    if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para ver el manual."); return; }
    const archivo = ["assets/manual-del-sistema.pdf", "../server/assets/manual-del-sistema.pdf"].map(item => path.resolve(import.meta.dirname, item)).find(item => fs.existsSync(item));
    if (!archivo) { res.status(404).type("text").send("El manual no está disponible en este momento."); return; }
    res.setHeader("Cache-Control", "private, max-age=300");
    res.setHeader("Content-Disposition", 'inline; filename="manual-del-sistema.pdf"');
    res.type("application/pdf").sendFile(archivo);
  }));
  // Cartera de la flota: pendientes, sin derecho de petición, con pago parcial o resueltos.
  app.get("/api/exportar/cartera.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    // Los mismos filtros de la lista (vista, búsqueda, secretaría, infracción y cámara): baja lo que se está viendo.
    const texto = (clave: string) => (typeof req.query[clave] === "string" ? (req.query[clave] as string) : undefined);
    const pedido = filtrosCartera.safeParse({ ver: texto("ver"), q: texto("q"), secretaria: texto("secretaria"), codigo: texto("codigo"), camara: texto("camara") === "1" });
    if (!pedido.success) { res.status(400).type("text").send("Los filtros de la descarga no son válidos."); return; }
    const ver = pedido.data.ver;
    const { where, params } = condicionesCartera(c.empresaId, pedido.data);
    const { rows } = await db().query<Record<string, string | boolean | null>>(
      `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha,
              k.estado_comparendo AS estado, k.estado_cartera AS cartera, k.valor_pagar AS pagar, k.valor_infraccion AS sancion, CASE WHEN k.figura AND ${PAGO_PARCIAL} THEN k.valor_infraccion - k.valor END AS abonado,
              k.electronico, k.numero_resolucion AS resolucion, k.nro_coactivo AS coactivo, k.figura, k.pago_abierto AS pago, k.salida, to_char(k.dejo_de_figurar_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS salio,
              EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = k.empresa_id AND c.numero = k.numero) AS seguimiento,
              (SELECT p.codigo FROM peticion_items i JOIN peticiones p ON p.id = i.peticion_id WHERE i.empresa_id = k.empresa_id AND i.numero = k.numero) AS peticion
       FROM cartera k WHERE ${where.join(" AND ")} ORDER BY k.fecha_comparendo DESC NULLS LAST, k.numero`,
      params,
    );
    enviar(res, `comparendos-${ver.replace("_", "-")}`, "Comparendos", [
      { titulo: "Comparendo", ancho: 26 }, { titulo: "Placa", ancho: 10 }, { titulo: "Autoridad de tránsito", ancho: 26 }, { titulo: "Infracción", ancho: 11 }, { titulo: "Descripción", ancho: 50 },
      { titulo: "Fecha de la infracción", ancho: 20 }, { titulo: "Estado", ancho: 28 }, { titulo: "Por pagar", ancho: 15, dinero: true }, { titulo: "Valor de la sanción", ancho: 18, dinero: true },
      { titulo: "Ya pagado", ancho: 15, dinero: true }, { titulo: "Detectado por cámara", ancho: 20 }, { titulo: "Resolución", ancho: 18 }, { titulo: "Cobro coactivo", ancho: 18 },
      { titulo: "Derecho de petición", ancho: 22 }, { titulo: "Dejó de estar pendiente", ancho: 22 },
    ], rows.map(row => [
      row.numero as string, row.placa as string | null, row.secretaria as string | null, row.codigo as string | null, row.descripcion as string | null, dia(row.fecha as string | null),
      !row.figura ? (row.pago === "SI" ? "Pagado" : row.salida === "probable_volante" || row.salida === "probable_saldo" ? "Probable pago" : "Resuelto") : (row.cartera ?? row.estado ?? "Pendiente") as string,
      n(row.pagar as string | null), n(row.sancion as string | null), n(row.abonado as string | null), row.electronico === true ? "Sí" : row.electronico === false ? "No" : "",
      row.resolucion as string | null, row.coactivo as string | null, row.seguimiento ? "Enviado, en seguimiento" : row.peticion ? `Generado: ${row.peticion}` : "Sin derecho de petición", dia(row.salio as string | null),
    ]));
  }));

  // Seguimiento: los comparendos con derecho de petición enviado y su resultado.
  app.get("/api/exportar/seguimiento.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    // Los mismos filtros de la lista: baja lo que se está viendo.
    const pedido = filtrosSeguimiento.safeParse(Object.fromEntries(Object.entries(req.query).filter(([clave]) => clave !== "empresa" && clave !== "pagina").map(([clave, valor]) => [clave, String(valor)])));
    if (!pedido.success) { res.status(400).type("text").send("Los filtros de la descarga no son válidos."); return; }
    const filtro = condicionesSeguimiento(pedido.data);
    // Las condiciones vienen numeradas desde $1; aquí $1 es la empresa, así que se corren un lugar.
    const condiciones = filtro.where.map(clause => clause.replace(/\$(\d+)/g, (_, n: string) => `$${Number(n) + 1}`));
    const { rows } = await db().query<Record<string, string | null>>(
      `SELECT c.numero, c.placa, c.secretaria, c.codigo_infraccion AS codigo, to_char(c.fecha_infraccion AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS fecha, d.codigo AS derecho,
              to_char(d.fecha_envio_inicial AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS enviado, (SELECT count(*) FROM envios e WHERE e.comparendo_id = c.id) AS envios, c.estado,
              to_char(c.estado_desde AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS desde, c.valor, v.valor_referencia AS sancion, v.ahorro
       FROM comparendos c JOIN derechos_peticion d ON d.id = c.derecho_id JOIN comparendos_valor v ON v.id = c.id WHERE c.empresa_id = $1 ${condiciones.map(clause => `AND ${clause} `).join("")}ORDER BY d.fecha_envio_inicial DESC, c.numero`,
      [c.empresaId, ...filtro.params],
    );
    enviar(res, "seguimiento-derechos-de-peticion", "Seguimiento", [
      { titulo: "Comparendo", ancho: 26 }, { titulo: "Placa", ancho: 10 }, { titulo: "Autoridad de tránsito", ancho: 26 }, { titulo: "Infracción", ancho: 11 }, { titulo: "Fecha de la infracción", ancho: 20 },
      { titulo: "Derecho de petición", ancho: 24 }, { titulo: "Primer envío", ancho: 14 }, { titulo: "Envíos", ancho: 9 }, { titulo: "Resultado", ancho: 22 }, { titulo: "Desde", ancho: 14 },
      { titulo: "Por pagar", ancho: 15, dinero: true }, { titulo: "Valor de la sanción", ancho: 18, dinero: true }, { titulo: "Ahorro", ancho: 15, dinero: true },
    ], rows.map(row => [row.numero, row.placa, row.secretaria, row.codigo, dia(row.fecha), row.derecho, dia(row.enviado), n(row.envios), estadoLabel(row.estado ?? ""), dia(row.desde), n(row.valor), n(row.sancion), n(row.ahorro)]));
  }));

  // Derechos de petición generados y enviados, con su término y su respuesta.
  app.get("/api/exportar/peticiones.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const { rows } = await db().query<Record<string, string | string[] | null>>(
      `SELECT p.codigo, p.secretaria, a.nombre_oficial AS oficial, a.correo_peticiones AS correo, p.estado, p.comparendos, p.valor, to_char(p.created_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS creado,
              to_char(p.enviado_at AT TIME ZONE 'America/Bogota', 'YYYY-MM-DD') AS enviado, p.canal, p.radicado, to_char(p.respuesta_at, 'YYYY-MM-DD') AS respuesta, p.respuesta_sentido AS sentido,
              (SELECT array_agg(DISTINCT x) FROM peticion_items i, unnest(i.causales) AS x WHERE i.peticion_id = p.id) AS causales,
              (SELECT count(*) FROM peticion_insistencias s WHERE s.peticion_id = p.id) AS insistencias
       FROM peticiones p LEFT JOIN autoridades a ON a.clave = clave_autoridad(p.secretaria) WHERE p.empresa_id = $1 ORDER BY p.estado, p.comparendos DESC, p.codigo`,
      [c.empresaId],
    );
    const SENTIDO: Record<string, string> = { favorable: "Favorable", parcial: "Parcialmente favorable", desfavorable: "Desfavorable", sin_fondo: "Sin respuesta de fondo" };
    enviar(res, "derechos-de-peticion", "Derechos de petición", [
      { titulo: "Código", ancho: 20 }, { titulo: "Autoridad de tránsito", ancho: 26 }, { titulo: "Nombre oficial", ancho: 40 }, { titulo: "Correo de peticiones", ancho: 34 }, { titulo: "Estado", ancho: 12 },
      { titulo: "Comparendos", ancho: 13 }, { titulo: "Valor", ancho: 16, dinero: true }, { titulo: "Generado", ancho: 12 }, { titulo: "Enviado", ancho: 12 }, { titulo: "Medio", ancho: 20 },
      { titulo: "Radicado", ancho: 18 }, { titulo: "Respuesta", ancho: 12 }, { titulo: "Sentido", ancho: 22 }, { titulo: "Insistencias", ancho: 12 }, { titulo: "Argumentos", ancho: 60 },
    ], rows.map(row => [
      row.codigo as string, row.secretaria as string, row.oficial as string | null, row.correo as string | null, row.estado === "enviado" ? "Enviado" : "Por enviar", n(row.comparendos as string), n(row.valor as string),
      dia(row.creado as string), dia(row.enviado as string | null), row.canal as string | null, row.radicado as string | null, dia(row.respuesta as string | null), SENTIDO[row.sentido as string] ?? "", n(row.insistencias as string),
      ((row.causales as string[] | null) ?? []).map(id => ARGUMENTO[id]?.corto ?? id).join(", "),
    ]));
  }));

  // Estado de cada vehículo de la flota: una fila por placa.
  app.get("/api/exportar/vehiculos.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const filas = await vehiculosDe(c.empresaId);
    enviar(res, "estado-de-la-flota", "Vehículos", [
      { titulo: "Placa", ancho: 10 }, { titulo: "Estado", ancho: 18 }, { titulo: "Comparendos pendientes", ancho: 22 }, { titulo: "Por pagar", ancho: 16, dinero: true },
      { titulo: "En cobro coactivo", ancho: 18 }, { titulo: "Ya no están pendientes", ancho: 22 }, { titulo: "Última verificación", ancho: 18 }, { titulo: "Vence el seguro obligatorio", ancho: 24 }, { titulo: "Vence la técnico-mecánica", ancho: 24 },
    ], filas.map(row => [row.placa, row.pendientes === 0 ? "Sin pendientes" : "Con pendientes", row.pendientes, row.valor, row.cobro, row.resueltos, dia(row.verificada), dia(row.soat), dia(row.rtm)]));
  }));

  // Recobro: los comparendos de un estado con el contrato al que corresponden.
  app.get("/api/exportar/recobro.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const estado = (["por_cobrar", "cobrado", "recuperado", "no_aplica", "sin_contrato"] as const).find(item => item === req.query.estado) ?? "por_cobrar";
    const { filas } = await recobroDe(c.empresaId, estado, "", 50_000, 0);
    enviar(res, `recobro-${estado.replace(/_/g, "-")}`, "Recobro", [
      { titulo: "Contrato", ancho: 20 }, { titulo: "Placa", ancho: 10 }, { titulo: "Comparendo", ancho: 26 }, { titulo: "Fecha de la infracción", ancho: 20 }, { titulo: "Infracción", ancho: 12 },
      { titulo: "Autoridad", ancho: 28 }, { titulo: "Situación del comparendo", ancho: 24 }, { titulo: "Valor", ancho: 16, dinero: true }, { titulo: "Recobro", ancho: 22 }, { titulo: "Nota", ancho: 40 },
    ], filas.map(row => [row.referencia ?? "", row.placa ?? "", row.numero, dia(row.fecha), row.codigo ?? "", row.secretaria ?? "", row.situacion, row.valor, RECOBRO[estado as EstadoRecobro | "sin_contrato"], row.nota ?? ""]));
  }));

  // Constancia de toda la empresa: el estado de la flota completa en un solo documento.
  app.get("/api/constancias/empresa.pdf", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const filas = await vehiculosDe(c.empresaId);
    constanciaFlotaPdf(c.empresa, filas, res);
  }));

  // Constancia del estado de un vehículo: lo que tiene pendiente a la fecha, o que no tiene nada.
  app.get("/api/constancias/placa/:placa.pdf", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const placa = String(req.params.placa).toUpperCase();
    if (!/^[A-Z0-9]{4,8}$/.test(placa)) { res.status(404).type("text").send("La placa no es válida."); return; }
    const [vehiculo, filas] = await Promise.all([
      db().query<{ verificada: Date | null }>("SELECT greatest(v.consultada_at, e.consultada_at) AS verificada FROM vehiculos v JOIN empresas e ON e.id = v.empresa_id WHERE v.empresa_id = $1 AND v.placa = $2", [c.empresaId, placa]),
      db().query<{ numero: string; secretaria: string | null; codigo: string | null; fecha: string | null; valor: string | null; figura: boolean; pago: string | null; visto: Date }>(
        "SELECT numero, secretaria, codigo_infraccion AS codigo, to_char(fecha_comparendo, 'YYYY-MM-DD') AS fecha, valor_pagar AS valor, figura, pago_abierto AS pago, ultima_vez AS visto FROM cartera WHERE empresa_id = $1 AND placa = $2 ORDER BY figura DESC, fecha_comparendo DESC NULLS LAST",
        [c.empresaId, placa],
      ),
    ]);
    if (!vehiculo.rows[0] && filas.rows.length === 0) { res.status(404).type("text").send("Este vehículo no está en la flota de la empresa."); return; }
    constanciaPlacaPdf(c.empresa, placa, vehiculo.rows[0]?.verificada ?? null, filas.rows, res);
  }));
}

/** Constancia del estado de toda la flota, con los vehículos ya consultados. */
export function constanciaFlotaPdf(empresa: { nombre: string; nit: string }, filas: Vehiculo[], res: Response) {
  const con = filas.filter(row => row.pendientes > 0), sin = filas.filter(row => row.pendientes === 0);
  const total = con.reduce((sum, row) => sum + row.valor, 0), comparendos = con.reduce((sum, row) => sum + row.pendientes, 0);
  const verificada = filas.map(row => row.verificada).filter(Boolean).sort().at(-1) ?? null;
  const TOPE = 400;
  const doc = open(`Constancia de estado de la flota de ${empresa.nombre}`);
  cover(doc, "Constancia de estado", empresa.nombre,
    `A la fecha de la última verificación, ${number(sin.length)} de los ${number(filas.length)} vehículos de la flota no registran comparendos pendientes a nombre de la empresa${con.length > 0 ? `, y ${number(con.length)} registran ${number(comparendos)} por ${money(total)}` : ""}.`,
    { text: con.length === 0 ? "Flota sin pendientes" : `${number(con.length)} con pendientes`, ok: con.length === 0 });
  tiles(doc, [
    { label: "Vehículos sin pendientes", value: number(sin.length), tone: "ok" },
    { label: "Vehículos con pendientes", value: number(con.length), tone: con.length === 0 ? "ok" : "run" },
    { label: "Por pagar", value: money(total), tone: con.length === 0 ? "ok" : "run" },
    { label: "Última verificación", value: verificada ? dia(verificada) : "Pendiente" },
  ]);
  if (con.length > 0) {
    heading(doc, "Detalle", "Vehículos con comparendos pendientes");
    table(doc, [{ title: "Placa", width: 0.2 }, { title: "Pendientes", width: 0.2, right: true }, { title: "En cobro coactivo", width: 0.22, right: true }, { title: "Por pagar", width: 0.38, right: true }],
      con.slice(0, TOPE).map(row => [row.placa, number(row.pendientes), row.cobro ? number(row.cobro) : "", money(row.valor)]));
    if (con.length > TOPE) paragraph(doc, `Se relacionan los ${number(TOPE)} vehículos con mayor valor pendiente. Los ${number(con.length - TOPE)} restantes están en el archivo de Excel del estado de la flota.`);
  }
  if (sin.length > 0) {
    heading(doc, "Sin pendientes", `${number(sin.length)} ${sin.length === 1 ? "vehículo no registra" : "vehículos no registran"} comparendos pendientes`);
    paragraph(doc, sin.slice(0, 1500).map(row => row.placa).join("   "));
    if (sin.length > 1500) paragraph(doc, `Y ${number(sin.length - 1500)} más, relacionados en el archivo de Excel del estado de la flota.`);
  }
  paragraph(doc, "Esta constancia refleja lo registrado en la plataforma en la fecha de la última verificación de cada vehículo. No reemplaza el paz y salvo que expide la autoridad de tránsito.");
  finish(doc, res, "constancia-flota.pdf", "Constancia de estado de la flota", empresa);
}

type FilaPlaca = { numero: string; secretaria: string | null; codigo: string | null; fecha: string | null; valor: string | null; figura: boolean; pago: string | null; visto: Date };
/** Constancia del estado de un vehículo, con sus comparendos ya consultados. */
export function constanciaPlacaPdf(empresa: { nombre: string; nit: string }, placa: string, verificadaVehiculo: Date | null, filas: FilaPlaca[], res: Response) {
  const pendientes = filas.filter(row => row.figura), resueltos = filas.filter(row => !row.figura);
  const total = pendientes.reduce((sum, row) => sum + Number(row.valor ?? 0), 0);
  const verificada = verificadaVehiculo ?? filas.map(row => row.visto).sort((a, b) => b.getTime() - a.getTime())[0] ?? null;
  const limpio = pendientes.length === 0;
  const doc = open(`Constancia de estado del vehículo ${placa}`);
  cover(doc, "Constancia de estado", `Vehículo ${placa}`,
    limpio ? `A la fecha de la última verificación, el vehículo no registra comparendos pendientes a nombre de ${empresa.nombre}.` : `A la fecha de la última verificación, el vehículo registra ${number(pendientes.length)} ${pendientes.length === 1 ? "comparendo pendiente" : "comparendos pendientes"} a nombre de ${empresa.nombre}, por ${money(total)}.`,
    { text: limpio ? "Sin pendientes" : `${number(pendientes.length)} ${pendientes.length === 1 ? "pendiente" : "pendientes"}`, ok: limpio });
  tiles(doc, [
    { label: "Comparendos pendientes", value: number(pendientes.length), tone: limpio ? "ok" : "run" },
    { label: "Por pagar", value: money(total), tone: limpio ? "ok" : "run" },
    { label: "Ya no están pendientes", value: number(resueltos.length) },
    { label: "Última verificación", value: verificada ? new Date(verificada).toLocaleDateString("es-CO", { timeZone: "America/Bogota" }) : "Pendiente" },
  ]);
  if (pendientes.length > 0) {
    heading(doc, "Detalle", "Comparendos pendientes");
    table(doc, [{ title: "Comparendo", width: 0.3 }, { title: "Autoridad", width: 0.26 }, { title: "Infracción", width: 0.12 }, { title: "Fecha", width: 0.14 }, { title: "Por pagar", width: 0.18, right: true }],
      pendientes.map(row => [row.numero, row.secretaria ?? "", row.codigo ?? "", dia(row.fecha), money(row.valor === null ? null : Number(row.valor))]));
  }
  if (resueltos.length > 0) {
    heading(doc, "Historial", "Comparendos que dejaron de estar pendientes");
    table(doc, [{ title: "Comparendo", width: 0.3 }, { title: "Autoridad", width: 0.26 }, { title: "Infracción", width: 0.12 }, { title: "Fecha", width: 0.14 }, { title: "Resultado", width: 0.18, tono: valor => (valor === "Pagado" ? "neutro" : "ok") }],
      resueltos.map(row => [row.numero, row.secretaria ?? "", row.codigo ?? "", dia(row.fecha), row.pago === "SI" ? "Pagado" : "Resuelto"]));
  }
  paragraph(doc, "Esta constancia refleja lo registrado en la plataforma en la fecha de la última verificación. No reemplaza el paz y salvo que expide la autoridad de tránsito.");
  finish(doc, res, `constancia-${placa}.pdf`, `Constancia de estado del vehículo ${placa}`, empresa);
}
