/**
 * Puntos de fotodetección: cruza los comparendos de cámara de la flota con el registro público de ubicaciones
 * autorizadas para mostrar en qué autoridades y en qué puntos se concentran, y así advertir a los conductores.
 * El comparendo no dice en qué cámara se tomó: se atribuye con certeza cuando la autoridad solo tenía un punto
 * autorizado para esa infracción ese día; si tenía varios, se reparte por partes iguales como estimación.
 */
import type { Express, Response } from "express";
import { z } from "zod";
import type { Ubicacion, Veredicto } from "@shared/autorizacion";
import { puntoDe } from "@shared/lugar";
import { registro, veredictoDe } from "./camaras";
import { db } from "./db";
import { contexto, enviar, seguro } from "./exportar";
import { cover, finish, heading, money, number, open, paragraph, table, tiles } from "./informes";
import { empresaProcedure, router } from "./trpc";

export type Punto = { u: Ubicacion; seguros: number; estimado: number };
export type Grupo = { clave: string; total: number; pendientes: number; valor: number; placas: Map<string, number>; ultimo: string; codigos: Map<string, number>; meses: Map<string, number>; puntos: Map<number, Punto>; sinPunto: number };
type Analisis = { corte: string | null; grupos: Grupo[]; descripciones: Map<string, string>; total: number; valor: number; placas: number; conLugar: number };
const cache = new Map<number, { at: number; data: Analisis }>();
export const olvidarPuntos = () => cache.clear();

export async function analisisDe(empresaId: number): Promise<Analisis> {
  const previo = cache.get(empresaId);
  if (previo && Date.now() - previo.at < 60_000) return previo.data;
  const reg = await registro();
  const { rows } = await db().query<{ secretaria: string; fecha: string; codigo: string | null; descripcion: string | null; placa: string | null; figura: boolean; valor: string; direccion: string | null }>(
    `SELECT k.secretaria, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, k.codigo_infraccion AS codigo, k.descripcion_infraccion AS descripcion, k.placa, k.figura, coalesce(k.valor_infraccion, k.valor_pagar, k.valor, 0) AS valor, k.direccion
     FROM cartera k WHERE k.empresa_id = $1 AND k.electronico IS TRUE AND k.secretaria IS NOT NULL AND k.fecha_comparendo IS NOT NULL`,
    [empresaId],
  );
  const vistos = new Map<string, Veredicto | null>();
  const grupos = new Map<string, Grupo>();
  const descripciones = new Map<string, string>();
  const placas = new Set<string>();
  let valor = 0, conLugar = 0;
  for (const row of rows) {
    const llave = `${row.secretaria}|${row.fecha}|${row.codigo ?? ""}`;
    if (!vistos.has(llave)) vistos.set(llave, veredictoDe(reg, { autoridad: row.secretaria, fecha: row.fecha, codigo: row.codigo, electronico: true }));
    const v = vistos.get(llave) ?? null;
    let g = grupos.get(row.secretaria);
    if (!g) { g = { clave: row.secretaria, total: 0, pendientes: 0, valor: 0, placas: new Map(), ultimo: "", codigos: new Map(), meses: new Map(), puntos: new Map(), sinPunto: 0 }; grupos.set(row.secretaria, g); }
    g.total += 1; g.valor += Number(row.valor); valor += Number(row.valor);
    if (row.figura) g.pendientes += 1;
    if (row.fecha > g.ultimo) g.ultimo = row.fecha;
    if (row.placa) { g.placas.set(row.placa, (g.placas.get(row.placa) ?? 0) + 1); placas.add(row.placa); }
    if (row.codigo) { g.codigos.set(row.codigo, (g.codigos.get(row.codigo) ?? 0) + 1); if (row.descripcion && !descripciones.has(row.codigo)) descripciones.set(row.codigo, row.descripcion); }
    g.meses.set(row.fecha.slice(0, 7), (g.meses.get(row.fecha.slice(0, 7)) ?? 0) + 1);
    if (v?.estado === "con_ubicaciones") {
      // Con el lugar de la infracción el comparendo va completo a su punto; sin él, se reparte entre los posibles.
      const exacto = row.direccion ? puntoDe(row.direccion, v.aplicables) : null;
      if (exacto) conLugar += 1;
      const suyos = exacto ? [exacto] : v.aplicables;
      for (const u of suyos) {
        const p = g.puntos.get(u.id) ?? { u, seguros: 0, estimado: 0 };
        if (suyos.length === 1) p.seguros += 1;
        p.estimado += 1 / suyos.length;
        g.puntos.set(u.id, p);
      }
    } else g.sinPunto += 1;
  }
  const data: Analisis = { corte: reg.corte, grupos: [...grupos.values()].sort((a, b) => b.total - a.total || a.clave.localeCompare(b.clave)), descripciones, total: rows.length, valor, placas: placas.size, conLugar };
  cache.set(empresaId, { at: Date.now(), data });
  return data;
}

const mayores = (map: Map<string, number>, tope: number) => [...map.entries()].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])).slice(0, tope);
const puntosDe = (g: Grupo) => [...g.puntos.values()].sort((a, b) => b.estimado - a.estimado || b.seguros - a.seguros || a.u.direccion.localeCompare(b.u.direccion));
const puntoPublico = (p: Punto) => ({
  id: p.u.id, direccion: p.u.direccion || "Sin dirección conocida", municipio: p.u.municipio, latitud: p.u.latitud ?? null, longitud: p.u.longitud ?? null, velocidad: p.u.velocidad ?? null,
  tecnologia: p.u.tecnologia, estado: p.u.estadoOperacion, infracciones: p.u.infracciones.slice(0, 12), seguros: p.seguros, estimado: Math.round(p.estimado * 10) / 10,
});

export const puntosRouter = router({
  /** Dónde se concentran los comparendos de cámara de la flota. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const a = await analisisDe(ctx.empresaId);
    const todos = a.grupos.flatMap(g => puntosDe(g).map(p => ({ ...puntoPublico(p), autoridad: g.clave })));
    return {
      corte: a.corte, total: a.total, valor: a.valor, placas: a.placas, puntos: todos.length, conLugar: a.conLugar,
      autoridades: a.grupos.slice(0, 80).map(g => ({ clave: g.clave, total: g.total, pendientes: g.pendientes, valor: g.valor, placas: g.placas.size, ultimo: g.ultimo, puntos: g.puntos.size, sinPunto: g.sinPunto })),
      destacados: todos.sort((x, y) => y.estimado - x.estimado).slice(0, 10),
    };
  }),

  /** El detalle de una autoridad: sus puntos, las infracciones que más impone, los vehículos más sancionados y la tendencia. */
  autoridad: empresaProcedure.input(z.object({ clave: z.string().trim().min(1).max(80) })).query(async ({ ctx, input }) => {
    const a = await analisisDe(ctx.empresaId);
    const g = a.grupos.find(item => item.clave === input.clave);
    if (!g) return null;
    const meses: { mes: string; n: number }[] = [];
    const hoy = new Date();
    for (let i = 11; i >= 0; i -= 1) { const d = new Date(Date.UTC(hoy.getUTCFullYear(), hoy.getUTCMonth() - i, 1)); const mes = d.toISOString().slice(0, 7); meses.push({ mes, n: g.meses.get(mes) ?? 0 }); }
    return {
      clave: g.clave, total: g.total, pendientes: g.pendientes, valor: g.valor, ultimo: g.ultimo, sinPunto: g.sinPunto, puntosTotal: g.puntos.size,
      puntos: puntosDe(g).slice(0, 60).map(puntoPublico),
      infracciones: mayores(g.codigos, 6).map(([codigo, n]) => ({ codigo, n, descripcion: a.descripciones.get(codigo) ?? "" })),
      vehiculos: mayores(g.placas, 8).map(([placa, n]) => ({ placa, n })), meses,
    };
  }),
});

export function registerPuntos(app: Express) {
  // Todos los puntos de las autoridades donde la flota tiene comparendos de cámara, con sus coordenadas.
  app.get("/api/exportar/puntos.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const a = await analisisDe(c.empresaId);
    enviar(res, "puntos-de-fotodeteccion", "Puntos", [
      { titulo: "Autoridad", ancho: 26 }, { titulo: "Municipio", ancho: 20 }, { titulo: "Dirección del punto", ancho: 44 }, { titulo: "Latitud", ancho: 12 }, { titulo: "Longitud", ancho: 12 }, { titulo: "Velocidad máxima", ancho: 16 },
      { titulo: "Tecnología", ancho: 26 }, { titulo: "Estado", ancho: 22 }, { titulo: "Infracciones que detecta", ancho: 26 }, { titulo: "Comparendos de cámara en la autoridad", ancho: 30 }, { titulo: "Atribuidos con certeza al punto", ancho: 26 }, { titulo: "Estimados para el punto", ancho: 22 },
    ], a.grupos.flatMap(g => puntosDe(g).map(p => [g.clave, p.u.municipio, p.u.direccion, p.u.latitud ?? null, p.u.longitud ?? null, p.u.velocidad ?? "", p.u.tecnologia ?? "", p.u.estadoOperacion, p.u.infracciones.join(", "), g.total, p.seguros, Math.round(p.estimado * 10) / 10])));
  }));

  // Aviso para conductores: los puntos de una autoridad (o de las cinco con más comparendos) listos para repartir.
  app.get("/api/puntos/aviso.pdf", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const a = await analisisDe(c.empresaId);
    const pedida = typeof req.query.autoridad === "string" ? req.query.autoridad.slice(0, 80) : "";
    const grupos = pedida ? a.grupos.filter(g => g.clave === pedida) : a.grupos.filter(g => g.puntos.size > 0).slice(0, 5);
    if (grupos.length === 0) { res.status(404).type("text").send("No hay puntos de fotodetección para mostrar."); return; }
    avisoPdf(c.empresa, grupos, a.descripciones, pedida, res);
  }));
}

/** El aviso para conductores con los puntos de las autoridades elegidas. */
export function avisoPdf(empresa: { nombre: string; nit: string }, grupos: Grupo[], descripciones: Map<string, string>, pedida: string, res: Response) {
  const total = grupos.reduce((sum, g) => sum + g.total, 0);
  const doc = open("Aviso para conductores: puntos de fotodetección");
  cover(doc, "Aviso para conductores", pedida ? `Puntos de fotodetección en ${pedida}` : "Puntos de fotodetección donde más se sanciona a la flota",
    `${number(total)} ${total === 1 ? "comparendo" : "comparendos"} de cámara de la flota en ${grupos.length === 1 ? "esta autoridad" : "estas autoridades"}. Conviene transitar con especial cuidado por estos puntos autorizados.`);
  for (const g of grupos) {
    heading(doc, g.clave, `${number(g.total)} ${g.total === 1 ? "comparendo" : "comparendos"} de cámara por ${money(g.valor)}`);
    tiles(doc, [
      { label: "Puntos autorizados", value: number(g.puntos.size) }, { label: "Vehículos sancionados", value: number(g.placas.size) },
      { label: "Infracción más frecuente", value: mayores(g.codigos, 1)[0]?.[0] ?? "Sin dato" }, { label: "Último comparendo", value: g.ultimo ? `${g.ultimo.slice(8, 10)}/${g.ultimo.slice(5, 7)}/${g.ultimo.slice(0, 4)}` : "Sin dato" },
    ]);
    const frecuentes = mayores(g.codigos, 3).map(([codigo, n]) => `${codigo}${descripciones.get(codigo) ? ` (${descripciones.get(codigo)!.split(/\.\s/)[0].slice(0, 110).trim().replace(/\.$/, "")})` : ""}: ${number(n)}`);
    if (frecuentes.length > 0) paragraph(doc, `Lo que más se sanciona aquí. ${frecuentes.join(". ")}.`);
    const puntos = puntosDe(g).slice(0, 40);
    if (puntos.length === 0) paragraph(doc, "No hay puntos autorizados conocidos de esta autoridad para las fechas de estos comparendos.");
    else table(doc, [{ title: "Punto", width: 0.47 }, { title: "Municipio", width: 0.2 }, { title: "Velocidad", width: 0.15 }, { title: "Detecta", width: 0.18 }],
      puntos.map(p => [p.u.direccion || "Sin dirección conocida", p.u.municipio, p.u.velocidad ? `${p.u.velocidad}${/km/i.test(p.u.velocidad) ? "" : " km/h"}` : "Sin dato", p.u.infracciones.slice(0, 4).join(", ") || "Sin lista"]));
    if (g.puntos.size > puntos.length) paragraph(doc, `Se muestran los ${number(puntos.length)} puntos con más comparendos estimados de ${number(g.puntos.size)}.`);
  }
  finish(doc, res, "aviso-puntos-de-fotodeteccion.pdf", "Aviso para conductores", empresa);
}
