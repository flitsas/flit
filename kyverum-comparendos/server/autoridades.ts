/**
 * Directorio de autoridades de tránsito: datos de contacto para enviar los derechos de petición. Lo ve cualquier
 * cuenta y lo administran las cuentas de plataforma, porque es común a todas las empresas.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { audit, db } from "./db";
import { empresaProcedure, router, soloPlataforma } from "./trpc";

const PAGE = 10;
/** Una autoridad `a` tiene a dónde enviarle: un correo de peticiones, uno propio de tránsito o una ventanilla. */
export const CON_CONTACTO = "(a.correo_peticiones <> '' OR a.ventanilla_url <> '' OR jsonb_array_length(a.correos_transito) > 0)";
const num = (value: string | number | null) => Number(value ?? 0);
const sinNulo = (value: string) => !value.includes("\u0000");
const texto = (max: number) => z.string().trim().max(max).refine(sinNulo).default("");
const correo = (campo: string) => z.union([z.literal(""), z.string().trim().max(160).email(`Escribe un correo válido en «${campo}».`)], { message: `Escribe un correo válido en «${campo}».` }).default("");
const enlace = z.union([z.literal(""), z.string().trim().max(300).regex(/^https?:\/\/[^\s]+$/i, "Escribe la dirección completa, empezando por https://")]).default("");

export const USOS = ["pqrs", "comparendos", "cobro_coactivo", "notificaciones", "fotodeteccion", "general_transito"] as const;
export type CorreoTransito = { correo: string; uso: (typeof USOS)[number]; fuente: string };
export const autoridadSchema = z.object({
  id: z.number().int().positive().max(2_147_483_647),
  nombreOficial: texto(200),
  correoPeticiones: correo("Correo para peticiones"),
  correoNotificaciones: correo("Correo de notificaciones judiciales"),
  ventanillaUrl: enlace,
  direccion: texto(200),
  ciudad: texto(80),
  /** Puede traer varios números con su rótulo, separados por punto y coma. */
  telefono: texto(200),
  sitioWeb: enlace,
  /** Lo ven todas las empresas: solo cómo pide la autoridad que se radique. Las notas de investigación van en `notas`. */
  canalIndicado: texto(300),
  notas: texto(2000),
  verificada: z.boolean().default(false),
  /** Correos propios de la oficina de tránsito, además de los generales de la alcaldía o gobernación. */
  correosTransito: z.array(z.object({ correo: z.string().trim().toLowerCase().max(160).email("Uno de los correos propios de la oficina de tránsito no es un correo válido."), uso: z.enum(USOS).default("general_transito"), fuente: z.string().trim().max(300).default("") })).max(10).default([]),
});

const COLUMNAS = `a.id, a.clave, a.nombre, a.nombre_oficial AS "nombreOficial", a.correo_peticiones AS "correoPeticiones", a.correo_notificaciones AS "correoNotificaciones",
  a.ventanilla_url AS "ventanillaUrl", a.direccion, a.ciudad, a.telefono, a.sitio_web AS "sitioWeb", a.canal_indicado AS "canalIndicado", a.notas, a.fuentes, a.verificada, a.updated_at AS actualizada,
  a.codigo_runt AS "codigoRunt", a.nombre_runt AS "nombreRunt", a.correos_transito AS "correosTransito", ${CON_CONTACTO} AS "tieneCanal"`;
type Fila = {
  id: number; clave: string; nombre: string; nombreOficial: string; correoPeticiones: string; correoNotificaciones: string; ventanillaUrl: string; direccion: string;
  ciudad: string; telefono: string; sitioWeb: string; canalIndicado: string; notas: string; fuentes: string[]; verificada: boolean; actualizada: Date; codigoRunt: string | null; nombreRunt: string; correosTransito: CorreoTransito[]; tieneCanal: boolean;
  pendientes: string; valor: string; porEnviar: string;
};

/** Las autoridades nuevas que traiga la verificación entran solas al directorio, sin datos de contacto. */
async function sincronizar(): Promise<void> {
  await db().query(
    `INSERT INTO autoridades (clave, nombre)
     SELECT clave_autoridad(secretaria), min(secretaria) FROM cartera WHERE secretaria IS NOT NULL AND btrim(secretaria) <> '' GROUP BY 1
     ON CONFLICT (clave) DO NOTHING`,
  );
}

export const autoridadesRouter = router({
  /** Directorio con lo que la empresa tiene pendiente ante cada autoridad y los documentos que esperan envío. */
  lista: empresaProcedure
    .input(z.object({ q: texto(60), ver: z.enum(["todas", "con_contacto", "sin_contacto", "sin_contacto_con_documentos"]).default("todas"), pagina: z.number().int().min(1).max(100_000).default(1) }))
    .query(async ({ ctx, input }) => {
      await sincronizar();
      const editor = ctx.user.empresaId === null && ctx.user.role !== "usuario";
      const params: unknown[] = [ctx.empresaId];
      const where: string[] = [];
      const contacto = CON_CONTACTO;
      if (input.ver === "con_contacto") where.push(contacto);
      if (input.ver === "sin_contacto") where.push(`NOT ${contacto}`);
      if (input.ver === "sin_contacto_con_documentos") where.push(`NOT ${contacto} AND coalesce(p.por_enviar, 0) > 0`);
      if (input.q) { params.push(`%${input.q.replace(/[\\%_]/g, "\\$&")}%`); where.push(`(a.clave LIKE clave_autoridad($${params.length}) OR clave_autoridad(a.nombre_oficial) LIKE clave_autoridad($${params.length}) OR clave_autoridad(a.ciudad) LIKE clave_autoridad($${params.length}))`); }
      const filter = where.length ? `WHERE ${where.join(" AND ")}` : "";
      const base = `FROM autoridades a
        LEFT JOIN (SELECT clave_autoridad(secretaria) AS clave, count(*) AS pendientes, coalesce(sum(valor_pagar), 0) AS valor FROM cartera WHERE empresa_id = $1 AND figura AND secretaria IS NOT NULL GROUP BY 1) k ON k.clave = a.clave
        LEFT JOIN (SELECT clave_autoridad(secretaria) AS clave, count(*) AS por_enviar FROM peticiones WHERE empresa_id = $1 AND estado = 'generado' GROUP BY 1) p ON p.clave = a.clave`;
      const [cuenta, filas] = await Promise.all([
        db().query<{ total: string; con: string; verificadas: string; sinContactoConDocumentos: string }>(`SELECT count(*) AS total, count(*) FILTER (WHERE ${contacto}) AS con, count(*) FILTER (WHERE a.verificada) AS verificadas,
                count(*) FILTER (WHERE NOT ${contacto} AND EXISTS (SELECT 1 FROM peticiones p2 WHERE p2.empresa_id = $1 AND p2.estado = 'generado' AND clave_autoridad(p2.secretaria) = a.clave)) AS "sinContactoConDocumentos" FROM autoridades a`, [ctx.empresaId]),
        db().query<Fila & { total: string }>(
          `SELECT ${COLUMNAS}, coalesce(k.pendientes, 0) AS pendientes, coalesce(k.valor, 0) AS valor, coalesce(p.por_enviar, 0) AS "porEnviar", count(*) OVER () AS total
           ${base} ${filter} ORDER BY coalesce(k.pendientes, 0) DESC, a.nombre LIMIT ${PAGE} OFFSET $${params.length + 1}`,
          [...params, (input.pagina - 1) * PAGE],
        ),
      ]);
      return {
        total: num(filas.rows[0]?.total ?? 0), porPagina: PAGE,
        directorio: { total: num(cuenta.rows[0].total), conContacto: num(cuenta.rows[0].con), verificadas: num(cuenta.rows[0].verificadas), sinContactoConDocumentos: num(cuenta.rows[0].sinContactoConDocumentos) },
        puedeEditar: editor,
        filas: filas.rows.map(({ total: _total, ...row }) => ({
          ...row, actualizada: row.actualizada.toISOString(), pendientes: num(row.pendientes), valor: num(row.valor), porEnviar: num(row.porEnviar),
          // Códigos, notas y de dónde salió cada dato son del equipo que mantiene el directorio, no de la empresa.
          ...(editor ? {} : { codigoRunt: null, nombreRunt: "", fuentes: [], notas: "", correosTransito: row.correosTransito.map(item => ({ ...item, fuente: "" })) }),
        })),
      };
    }),

  guardar: soloPlataforma("Solo la plataforma edita el directorio de secretarías.").input(autoridadSchema).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query(
      `UPDATE autoridades SET nombre_oficial = $2, correo_peticiones = $3, correo_notificaciones = $4, ventanilla_url = $5, direccion = $6, ciudad = $7, telefono = $8,
         sitio_web = $9, canal_indicado = $10, notas = $11, verificada = $12, actualizado_por = $13, correos_transito = $14::jsonb, updated_at = now() WHERE id = $1`,
      [input.id, input.nombreOficial, input.correoPeticiones.toLowerCase(), input.correoNotificaciones.toLowerCase(), input.ventanillaUrl, input.direccion, input.ciudad, input.telefono,
        input.sitioWeb, input.canalIndicado, input.notas, input.verificada, ctx.user.id, JSON.stringify(input.correosTransito)],
    );
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "La autoridad no existe." });
    await audit({ actorId: ctx.user.id, action: "autoridad.updated", detail: { autoridad: input.id } });
    return { ok: true };
  }),
});
