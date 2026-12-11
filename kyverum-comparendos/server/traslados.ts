/**
 * Cambio de infractor: qué comparendos de cámara se pueden trasladar al conductor, con cuánto descuento, y en qué va
 * el trámite de cada uno. La solicitud la radica la empresa en la sede electrónica del registro de tránsito y la
 * acepta el conductor con su propio usuario: aquí se prepara, se documenta y se le hace seguimiento.
 */
import express, { type Express, type Request, type Response } from "express";
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { canManageUsers } from "@shared/roles";
import { ESTADOS_TRASLADO, SIN_TRASLADO, TRASLADO, elegibilidad, valorConDescuento, type Elegibilidad, type EstadoTraslado } from "@shared/traslado";
import { cifradoConfigurado, cifrarBytes, descifrarBytes } from "./cifrado";
import { CONTRATO_DE } from "./contratos";
import { audit, db } from "./db";
import { contexto, enviar, seguro } from "./exportar";
import { papeleriaDe } from "./papeleria";
import { recordarConductor } from "./sede/automatica";
import { cartaPdf, type Conductor } from "./trasladoPdf";
import { createContext, empresaProcedure, gestionProcedure, router } from "./trpc";

const VISTAS = ["con50", "con25", "sin_descuento", "tramite", "trasladados", "rechazados"] as const;
type Vista = (typeof VISTAS)[number];
const POR_PAGINA = 50;
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());

/** La última carta guardada que incluye un comparendo, para unirla a su trámite (usa el índice de `numeros`). */
export const ULTIMA_CARTA = (empresa: string, numero: string) =>
  `SELECT c.id FROM traslado_cartas c WHERE c.empresa_id = ${empresa} AND c.numeros @> ARRAY[${numero}]::text[] ORDER BY c.id DESC LIMIT 1`;

export type FilaTraslado = {
  numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; notificacion: string | null; sancion: number; conDescuento: number;
  contrato: string | null; estado: EstadoTraslado | "trasladado" | null; via: string | null; nota: string | null; actualizado: string | null; vista: Vista | null; e: Elegibilidad;
  /** Carta guardada: la unida al trámite o, si aún no se registra, la última generada para ese comparendo. */
  carta: number | null;
};

/** Todos los comparendos de cámara que admiten o tuvieron un traslado, cada uno con su situación. */
export async function trasladosDe(empresaId: number, hoy = hoyBogota()): Promise<FilaTraslado[]> {
  const { rows } = await db().query<{
    numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; notificacion: string | null; estadoComparendo: string | null; resolucion: string | null; coactivo: string | null;
    figura: boolean; sancion: string; contrato: string | null; estado: EstadoTraslado | null; via: string | null; nota: string | null; actualizado: Date | null; carta: number | null;
  }>(
    `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, to_char(k.fecha_notificacion, 'YYYY-MM-DD') AS notificacion, k.estado_comparendo AS "estadoComparendo",
            k.numero_resolucion AS resolucion, k.nro_coactivo AS coactivo, k.figura, coalesce(k.valor_infraccion, k.valor_pagar, k.valor, 0) AS sancion, ct.referencia AS contrato, t.estado, t.via, t.nota, t.actualizado_at AS actualizado,
            coalesce(t.carta_id, (${ULTIMA_CARTA("k.empresa_id", "k.numero")})) AS carta
     FROM cartera k LEFT JOIN traslados t ON t.empresa_id = k.empresa_id AND t.numero = k.numero ${CONTRATO_DE}
     WHERE k.empresa_id = $1 AND k.electronico IS TRUE AND (t.numero IS NOT NULL OR (k.figura AND k.numero_resolucion IS NULL AND k.nro_coactivo IS NULL AND k.fecha_comparendo > now() - interval '366 days'))`,
    [empresaId],
  );
  return rows.map(row => {
    const e = elegibilidad({ electronico: true, figura: row.figura, codigo: row.codigo, estado: row.estadoComparendo, resolucion: row.resolucion, coactivo: row.coactivo, notificacion: row.notificacion, fecha: row.fecha }, hoy);
    // Un comparendo con solicitud en curso que dejó de figurar a nombre de la empresa ya se trasladó.
    const estado: FilaTraslado["estado"] = row.estado && !row.figura && row.estado !== "rechazado" ? "trasladado" : row.estado;
    const vista: Vista | null = estado === "rechazado" ? "rechazados" : estado === "trasladado" || estado === "aprobado" ? "trasladados" : estado ? "tramite"
      : !e.elegible ? null : e.tramo === "50" ? "con50" : e.tramo === "25" ? "con25" : "sin_descuento";
    const sancion = Number(row.sancion);
    return { numero: row.numero, placa: row.placa, secretaria: row.secretaria, codigo: row.codigo, fecha: row.fecha, notificacion: row.notificacion && row.notificacion > "1950-01-01" ? row.notificacion : null, sancion, conDescuento: valorConDescuento(sancion, e.tramo),
      contrato: row.contrato, estado, via: row.via, nota: row.nota, actualizado: row.actualizado ? row.actualizado.toISOString() : null, vista, e, carta: row.carta };
  }).filter(row => row.vista !== null);
}
const orden = (a: FilaTraslado, b: FilaTraslado) => (a.e.dias ?? 9999) - (b.e.dias ?? 9999) || (b.fecha ?? "").localeCompare(a.fecha ?? "") || a.numero.localeCompare(b.numero);

/** De qué estado se puede llegar a cada paso ('' = sin trámite registrado). */
const ANTERIOR: Record<EstadoTraslado | "quitar", string[]> = {
  solicitado: [""], aceptado: ["solicitado", "aprobado"], aprobado: ["aceptado"], rechazado: ["solicitado", "aceptado"], quitar: ["solicitado", "aceptado", "rechazado"],
};

export const trasladosRouter = router({
  lista: empresaProcedure.input(z.object({ ver: z.enum(VISTAS).default("con50"), q: z.string().trim().max(40).default(""), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const todas = await trasladosDe(ctx.empresaId);
    const cifras = Object.fromEntries(VISTAS.map(clave => { const suyas = todas.filter(row => row.vista === clave); return [clave, { n: suyas.length, valor: suyas.reduce((sum, row) => sum + row.sancion, 0) }]; })) as Record<Vista, { n: number; valor: number }>;
    const q = input.q.toUpperCase();
    const filas = todas.filter(row => row.vista === input.ver && (!q || row.numero.toUpperCase().includes(q) || (row.placa ?? "").includes(q) || (row.contrato ?? "").toUpperCase().includes(q) || (row.secretaria ?? "").toUpperCase().includes(q))).sort(orden);
    return {
      cifras, total: filas.length, valor: filas.reduce((sum, row) => sum + row.sancion, 0), ahorro: filas.reduce((sum, row) => sum + (row.sancion - row.conDescuento), 0), porPagina: POR_PAGINA,
      filas: filas.slice((input.pagina - 1) * POR_PAGINA, input.pagina * POR_PAGINA).map(row => ({ ...row, tramo: row.e.tramo, hasta: row.e.hasta, dias: row.e.dias, base: row.e.base, aviso: row.e.motivo, e: undefined })),
    };
  }),

  /** Registra en qué va el trámite de uno o varios comparendos, o lo borra si se registró por error. */
  registrar: gestionProcedure
    .input(z.object({ numeros: z.array(z.string().regex(/^[A-Za-z0-9-]{4,40}$/)).min(1).max(200), estado: z.enum([...ESTADOS_TRASLADO, "quitar"]), via: z.enum(["linea", "autoridad"]).default("linea"), nota: z.string().trim().max(300).default("") }))
    .mutation(async ({ ctx, input }) => {
      // Solo comparendos de cámara propios que admiten el traslado (no seguro obligatorio ni técnico-mecánica), y solo el
      // paso que corresponde al estado actual del trámite: nadie aprueba lo que no se solicitó.
      const propios = "SELECT k.numero FROM cartera k WHERE k.empresa_id = $1 AND k.numero = ANY($2::text[]) AND k.electronico IS TRUE AND upper(coalesce(k.codigo_infraccion, '')) <> ALL($3::text[])";
      const desde = ANTERIOR[input.estado];
      const done = input.estado === "quitar"
        ? await db().query("DELETE FROM traslados WHERE empresa_id = $1 AND numero = ANY($2::text[]) AND estado = ANY($3::text[])", [ctx.empresaId, input.numeros, desde])
        : await db().query(
          `INSERT INTO traslados (empresa_id, numero, estado, via, nota, actualizado_por, carta_id)
           SELECT $1, x.numero, $4, $5, nullif($6, ''), $7, (${ULTIMA_CARTA("$1", "x.numero")}) FROM (${propios}) x
           LEFT JOIN traslados t ON t.empresa_id = $1 AND t.numero = x.numero WHERE coalesce(t.estado, '') = ANY($8::text[])
           ON CONFLICT (empresa_id, numero) DO UPDATE SET estado = excluded.estado, nota = coalesce(excluded.nota, traslados.nota), actualizado_por = excluded.actualizado_por, actualizado_at = now(),
             carta_id = coalesce(excluded.carta_id, traslados.carta_id)`,
          [ctx.empresaId, input.numeros, SIN_TRASLADO, input.estado, input.via, input.nota, ctx.user.id, desde]);
      if (!done.rowCount && input.numeros.length === 1) {
        // Un solo comparendo: se dice por qué no aplica, no solo que el paso no corresponde.
        const { rows: [k] } = await db().query<{ codigo: string | null; electronico: boolean | null }>("SELECT codigo_infraccion AS codigo, electronico FROM cartera WHERE empresa_id = $1 AND numero = $2", [ctx.empresaId, input.numeros[0]]);
        if (k && SIN_TRASLADO.includes((k.codigo ?? "").toUpperCase())) throw new TRPCError({ code: "BAD_REQUEST", message: "El cambio de infractor no aplica: el seguro obligatorio y la revisión técnico-mecánica son obligación del propietario." });
        if (k && k.electronico !== true) throw new TRPCError({ code: "BAD_REQUEST", message: "El cambio de infractor solo aplica a comparendos de cámara." });
      }
      if (!done.rowCount) throw new TRPCError({ code: "BAD_REQUEST", message: input.numeros.length === 1 ? "Ese paso no corresponde al estado actual del trámite de este comparendo." : "Ninguno de esos comparendos está en el estado que permite ese paso." });
      await audit({ actorId: ctx.user.id, action: "traslado.registrado", detail: { empresa: ctx.empresaId, estado: input.estado, comparendos: done.rowCount ?? 0 } });
      return { cambiados: done.rowCount ?? 0 };
    }),
});

const dia = (value: string | null) => (value ? `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}` : "");
const TITULO: Record<Vista, string> = { con50: "Con 50 % de descuento", con25: "Con 25 % de descuento", sin_descuento: "Sin descuento", tramite: "En trámite", trasladados: "Trasladados", rechazados: "Rechazados" };
const campo = (tope: number) => z.string().trim().min(1).max(tope).refine(value => !/[\u0000-\u001f<>]/.test(value));
const conductorSchema = z.object({
  numeros: z.string().transform(value => [...new Set(value.split(/[\s,;]+/).filter(Boolean))]).pipe(z.array(z.string().regex(/^[A-Za-z0-9-]{4,40}$/)).min(1).max(40)),
  nombre: campo(120), tipo: z.enum(["CC", "CE", "PPT", "PA"]), documento: z.string().trim().regex(/^[A-Za-z0-9]{4,20}$/), licencia: z.string().trim().min(3).max(30), categoria: z.string().trim().max(6).default(""),
  correo: z.union([z.literal(""), z.string().trim().max(160).email()]).default(""), telefono: z.string().trim().max(30).default(""), direccion: z.string().trim().max(160).default(""),
});

function enviarCarta(res: Response, pdf: Buffer) {
  res.setHeader("Content-Type", "application/pdf");
  res.setHeader("Content-Disposition", 'inline; filename="cambio-de-infractor.pdf"');
  res.setHeader("Cache-Control", "private, no-store");
  res.end(pdf);
}

export function registerTraslados(app: Express) {
  // La carta guardada de un trámite. Lleva datos del conductor: solo la abre quien gestiona y queda en auditoría.
  app.get("/api/traslados/carta/:id.pdf", seguro(async (req, res) => {
    const ctx = await createContext({ req, res } as never);
    if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para abrir la carta."); return; }
    if (ctx.empresaId === null) { res.status(404).type("text").send("Aún no hay empresas creadas."); return; }
    if (!canManageUsers(ctx.user.role)) { res.status(403).type("text").send("Tu cuenta es de consulta: no puede abrir la carta."); return; }
    const id = Number(req.params.id);
    const { rows: [row] } = Number.isSafeInteger(id) && id > 0 && id <= 2_147_483_647
      ? await db().query<{ pdf: Buffer }>("SELECT pdf FROM traslado_cartas WHERE id = $1 AND empresa_id = $2", [id, ctx.empresaId])
      : { rows: [] as { pdf: Buffer }[] };
    const pdf = row ? descifrarBytes(row.pdf) : null;
    if (!pdf) { res.status(404).type("text").send("No encontramos esa carta."); return; }
    await audit({ actorId: ctx.user.id, action: "traslado.carta_abierta", detail: { empresa: ctx.empresaId, carta: id } });
    enviarCarta(res, pdf);
  }));

  // La lista de una vista, para pasarla al área o al cliente que debe identificar al conductor.
  app.get("/api/exportar/traslados.xlsx", seguro(async (req, res) => {
    const c = await contexto(req, res);
    if (!c) return;
    const ver = VISTAS.find(item => item === req.query.ver) ?? "con50";
    const filas = (await trasladosDe(c.empresaId)).filter(row => row.vista === ver).sort(orden);
    enviar(res, `cambio-de-infractor-${ver.replace(/_/g, "-")}`, "Cambio de infractor", [
      { titulo: "Comparendo", ancho: 26 }, { titulo: "Placa", ancho: 10 }, { titulo: "Contrato", ancho: 18 }, { titulo: "Autoridad", ancho: 26 }, { titulo: "Infracción", ancho: 12 }, { titulo: "Fecha de la infracción", ancho: 20 }, { titulo: "Notificación", ancho: 14 },
      { titulo: "Situación", ancho: 30 }, { titulo: "Descuento hasta", ancho: 16 }, { titulo: "Días hábiles que quedan", ancho: 22 }, { titulo: "Sanción", ancho: 16, dinero: true }, { titulo: "Pagaría el conductor", ancho: 20, dinero: true }, { titulo: "Nota", ancho: 36 },
    ], filas.map(row => [row.numero, row.placa ?? "", row.contrato ?? "", row.secretaria ?? "", row.codigo ?? "", dia(row.fecha), dia(row.notificacion), row.estado ? TRASLADO[row.estado] : TITULO[ver], dia(row.e.hasta), row.e.dias, row.sancion, row.conDescuento, row.nota ?? ""]));
  }));

  // Carta de solicitud y aceptación del conductor. Los datos del conductor llegan del formulario; la carta y el
  // conductor de cada placa se guardan cifrados (autorización del banco del 18/11/2026).
  app.post("/api/traslados/carta.pdf", express.urlencoded({ extended: false, limit: "20kb" }), async (req: Request, res: Response) => {
    try {
      const ctx = await createContext({ req, res } as never);
      if (!ctx.user || ctx.user.mustChangePassword) { res.status(401).type("text").send("Inicia sesión para generar la carta."); return; }
      if (ctx.empresaId === null) { res.status(404).type("text").send("Aún no hay empresas creadas."); return; }
      if (!canManageUsers(ctx.user.role)) { res.status(403).type("text").send("Tu cuenta es de consulta: no puede generar la carta."); return; }
      let propio = false;
      try { propio = Boolean(req.headers.origin) && new URL(String(req.headers.origin)).host === req.headers.host; } catch { propio = false; }
      if (!propio) { res.status(403).type("text").send("Origen no permitido."); return; }
      const parsed = conductorSchema.safeParse(req.body);
      if (!parsed.success) { res.status(400).type("text").send("Revisa los datos del conductor: nombre, documento y licencia de conducción son obligatorios."); return; }
      const { numeros, ...conductor } = parsed.data;
      const [empresa, comparendos] = await Promise.all([
        db().query<{ nombre: string; nit: string; peticionario: Record<string, string> | null }>("SELECT nombre, nit, peticionario FROM empresas WHERE id = $1", [ctx.empresaId]),
        db().query<{ numero: string; placa: string | null; secretaria: string | null; codigo: string | null; fecha: string | null; notificacion: string | null; contrato: string | null; oficial: string | null; direccion: string | null; ciudad: string | null; correo: string | null; estado: string | null; resolucion: string | null; coactivo: string | null }>(
          `SELECT k.numero, k.placa, k.secretaria, k.codigo_infraccion AS codigo, to_char(k.fecha_comparendo, 'YYYY-MM-DD') AS fecha, to_char(k.fecha_notificacion, 'YYYY-MM-DD') AS notificacion, ct.referencia AS contrato,
                  a.nombre_oficial AS oficial, a.direccion, a.ciudad, a.correo_peticiones AS correo, k.estado_comparendo AS estado, k.numero_resolucion AS resolucion, k.nro_coactivo AS coactivo
           FROM cartera k LEFT JOIN autoridades a ON a.clave = clave_autoridad(k.secretaria) ${CONTRATO_DE}
           WHERE k.empresa_id = $1 AND k.numero = ANY($2::text[]) AND k.electronico IS TRUE AND k.figura ORDER BY k.secretaria, k.fecha_comparendo, k.numero`,
          [ctx.empresaId, numeros],
        ),
      ]);
      // La carta solo lleva comparendos que admiten el cambio: lo que afirma su texto tiene que ser cierto para todos.
      const hoy = hoyBogota();
      const validos = comparendos.rows.filter(row => elegibilidad({ electronico: true, figura: true, codigo: row.codigo, estado: row.estado, resolucion: row.resolucion, coactivo: row.coactivo, notificacion: row.notificacion, fecha: row.fecha }, hoy).elegible);
      if (validos.length === 0) { res.status(404).type("text").send("Ninguno de esos comparendos admite el cambio de infractor."); return; }
      const pdf = await cartaPdf({ empresa: empresa.rows[0], comparendos: validos, conductor: conductor as Conductor, papeleria: await papeleriaDe(ctx.empresaId) });
      // La carta queda guardada (cifrada) y unida al trámite: si ya estaba registrado se une ahora; si no, al registrarlo.
      let carta: number | null = null;
      if (cifradoConfigurado()) {
        const lista = validos.map(row => row.numero);
        const { rows: [guardada] } = await db().query<{ id: number }>("INSERT INTO traslado_cartas (empresa_id, numeros, pdf, creado_por) VALUES ($1, $2, $3, $4) RETURNING id", [ctx.empresaId, lista, cifrarBytes(pdf), ctx.user.id]);
        carta = guardada.id;
        await db().query("UPDATE traslados SET carta_id = $3 WHERE empresa_id = $1 AND numero = ANY($2::text[])", [ctx.empresaId, lista, carta]);
      }
      // El conductor de la carta se recuerda (cifrado) por placa, para preparar la radicación sin volver a pedirlo.
      for (const placa of new Set(validos.map(row => row.placa).filter((value): value is string => Boolean(value)))) {
        await recordarConductor(ctx.empresaId, placa, { tipo: conductor.tipo, documento: conductor.documento, nombre: conductor.nombre }, "manual", ctx.user.id).catch(() => false);
      }
      await audit({ actorId: ctx.user.id, action: "traslado.carta", detail: { empresa: ctx.empresaId, comparendos: validos.length, carta } });
      if (carta) res.setHeader("X-Carta", String(carta));
      enviarCarta(res, pdf);
    } catch (error) {
      console.warn("[traslados] no se generó la carta:", (error as Error).name ?? "error");
      if (!res.headersSent) res.status(500).type("text").send("No fue posible generar la carta.");
    }
  });
}
