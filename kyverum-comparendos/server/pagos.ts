/**
 * Pagos conocidos por vías distintas de la fuente de pagos: el historial de cursos pedagógicos aplicados (pagos con
 * descuento) y los pagos que la propia empresa registra. Con cualquiera de los dos, un comparendo que ya no está
 * pendiente cuenta como pagado y no como exitoso.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { esDiaReal } from "@shared/fechas";
import { canManageUsers } from "@shared/roles";
import { audit, db } from "./db";
import { PAGO_PARCIAL } from "./empresas";
import { aplicarPagos } from "./registro";
import { empresaProcedure, router } from "./trpc";

const num = (value: string | number | null | undefined) => Number(value ?? 0);
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());

/**
 * Cada renglón: número del comparendo y, si se tienen, fecha y valor del pago, en cualquier orden. Lo que parece una
 * fecha o un valor y no sirve (31 de febrero, una fecha futura, un valor negativo o de pocos pesos) se cuenta en
 * `descartes` para avisarle a quien registra; el pago queda sin ese dato. Un comparendo repetido se queda con su
 * último renglón y se cuenta en `descartes.repetidos`.
 */
export function leerPagos(texto: string, descartes: { fechas: number; valores: number; repetidos?: number } = { fechas: 0, valores: 0 }): { numero: string; fecha: string | null; valor: number | null }[] {
  const hoy = hoyBogota();
  const pagos = new Map<string, { numero: string; fecha: string | null; valor: number | null }>();
  for (const original of texto.split(/\r?\n/)) {
    // «468,500» o «1,250,000» son miles con coma, no dos columnas.
    const linea = original.replace(/\b\d{1,3}(?:,\d{3})+\b/g, item => item.replace(/,/g, "."));
    const partes = linea.split(/[\s;,\t|]+/).map(item => item.trim().replace(/^'+/, "")).filter(Boolean);
    const numero = partes.find(item => /^[A-Za-z]?\d{15,22}$/.test(item))?.toUpperCase();
    if (!numero) continue;
    let fecha: string | null = null, valor: number | null = null, fechaMala = false, valorMalo = false;
    for (const item of partes) {
      if (item.toUpperCase() === numero) continue;
      const dmy = /^(\d{1,2})[/-](\d{1,2})[/-](\d{4})$/.exec(item), ymd = /^(\d{4})-(\d{2})-(\d{2})$/.exec(item);
      if (dmy) fecha = `${dmy[3]}-${dmy[2].padStart(2, "0")}-${dmy[1].padStart(2, "0")}`;
      else if (ymd) fecha = item;
      else if (/^\$?\d{1,3}(\.\d{3}){1,3}$/.test(item) || /^\$?\d{5,10}$/.test(item)) { const n = Number(item.replace(/[$.]/g, "")); valor = n > 0 && n < 1e10 ? n : null; valorMalo = valor === null; }
      else if (/^[-+]?\$?[\d.]+$/.test(item)) valorMalo = true;
    }
    // Una fecha imposible o futura se descarta: el pago queda registrado sin fecha, y se avisa.
    if (fecha && !esDiaReal(fecha, "2000-01-01", hoy)) { fecha = null; fechaMala = true; }
    if (fechaMala) descartes.fechas += 1;
    if (valorMalo && valor === null) descartes.valores += 1;
    if (pagos.has(numero)) descartes.repetidos = (descartes.repetidos ?? 0) + 1;
    pagos.set(numero, { numero, fecha, valor });
  }
  return [...pagos.values()];
}

export const pagosRouter = router({
  /** Historial de pagos con descuento por año y lo que la empresa ha registrado. */
  historial: empresaProcedure.query(async ({ ctx }) => {
    const [porAnio, totales] = await Promise.all([
      db().query<{ anio: string; total: string }>(
        "SELECT to_char(fecha, 'YYYY') AS anio, count(DISTINCT numero) AS total FROM cursos WHERE empresa_id = $1 AND lower(estado) = 'aplicado' AND fecha IS NOT NULL GROUP BY 1 ORDER BY 1",
        [ctx.empresaId],
      ),
      db().query<Record<string, string | null>>(
        `SELECT (SELECT count(DISTINCT numero) FROM cursos WHERE empresa_id = $1 AND lower(estado) = 'aplicado') AS cursos,
                (SELECT to_char(max(fecha), 'YYYY-MM-DD') FROM cursos WHERE empresa_id = $1 AND lower(estado) = 'aplicado') AS ultimo,
                (SELECT count(*) FROM pagos_registrados WHERE empresa_id = $1) AS registrados,
                (SELECT count(*) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${PAGO_PARCIAL}) AS parciales,
                (SELECT coalesce(sum(k.valor_infraccion - k.valor), 0) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${PAGO_PARCIAL}) AS abonado,
                (SELECT coalesce(sum(k.valor_pagar), 0) FROM cartera k WHERE k.empresa_id = $1 AND k.figura AND ${PAGO_PARCIAL}) AS saldo,
                (SELECT count(*) FROM cartera WHERE empresa_id = $1 AND NOT figura) AS resueltos,
                (SELECT count(*) FROM cartera WHERE empresa_id = $1 AND NOT figura AND pago_abierto = 'SI') AS "resueltosPagados"`,
        [ctx.empresaId],
      ),
    ]);
    const t = totales.rows[0];
    return {
      porAnio: porAnio.rows.map(row => ({ anio: row.anio, total: num(row.total) })),
      cursos: num(t.cursos), ultimo: t.ultimo, registrados: num(t.registrados), parciales: num(t.parciales), abonado: num(t.abonado), saldo: num(t.saldo), resueltos: num(t.resueltos), resueltosPagados: num(t.resueltosPagados),
      puedeRegistrar: canManageUsers(ctx.user.role),
    };
  }),

  /** La empresa registra los pagos que hizo: pegando los números de comparendo, con fecha y valor si los tiene. */
  registrar: empresaProcedure.input(z.object({ texto: z.string().max(400_000).refine(value => !value.includes("\u0000")) })).mutation(async ({ ctx, input }) => {
    if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede registrar pagos." });
    const descartes = { fechas: 0, valores: 0, repetidos: 0 };
    const pagos = leerPagos(input.texto, descartes);
    if (pagos.length === 0) throw new TRPCError({ code: "BAD_REQUEST", message: "No se encontró ningún número de comparendo en lo que pegaste." });
    if (pagos.length > 5000) throw new TRPCError({ code: "BAD_REQUEST", message: "Registra máximo 5.000 pagos a la vez." });
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      // Solo cuentan los comparendos que la plataforma conoce de esta empresa.
      const conocidos = await client.query<{ numero: string }>(
        `SELECT x.numero FROM jsonb_to_recordset($2::jsonb) AS x(numero text)
         WHERE EXISTS (SELECT 1 FROM cartera k WHERE k.empresa_id = $1 AND k.numero = x.numero) OR EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = $1 AND c.numero = x.numero)`,
        [ctx.empresaId, JSON.stringify(pagos)],
      );
      const validos = new Set(conocidos.rows.map(row => row.numero));
      await client.query(
        `INSERT INTO pagos_registrados (empresa_id, numero, fecha, valor, registrado_por)
         SELECT $1, x.numero, x.fecha::date, x.valor, $3 FROM jsonb_to_recordset($2::jsonb) AS x(numero text, fecha text, valor numeric)
         ON CONFLICT (empresa_id, numero) DO UPDATE SET fecha = COALESCE(EXCLUDED.fecha, pagos_registrados.fecha), valor = COALESCE(EXCLUDED.valor, pagos_registrados.valor), registrado_por = EXCLUDED.registrado_por`,
        [ctx.empresaId, JSON.stringify(pagos.filter(item => validos.has(item.numero))), ctx.user.id],
      );
      const aplicados = await aplicarPagos(client, ctx.empresaId);
      // Qué pasó con cada renglón: el pago de un comparendo que ya no figura pendiente lo deja como pagado; el de uno que
      // sigue pendiente queda registrado y a la espera de que la fuente lo confirme.
      const estados = await client.query<{ numero: string; pagado: boolean }>(
        `SELECT x.numero, (EXISTS (SELECT 1 FROM comparendos c WHERE c.empresa_id = $1 AND c.numero = x.numero AND c.estado = 'pagado')
                           OR EXISTS (SELECT 1 FROM cartera k WHERE k.empresa_id = $1 AND k.numero = x.numero AND NOT k.figura AND k.pago_abierto = 'SI')) AS pagado
         FROM unnest($2::text[]) AS x(numero)`,
        [ctx.empresaId, [...validos]],
      );
      const pagado = new Map(estados.rows.map(row => [row.numero, row.pagado]));
      const lineas = pagos.map(item => ({ numero: item.numero, resultado: !validos.has(item.numero) ? "desconocido" as const : pagado.get(item.numero) ? "pagado" as const : "en_espera" as const }));
      const result = {
        recibidos: pagos.length, registrados: validos.size, desconocidos: pagos.length - validos.size, pasanAPagado: aplicados.comparendos + aplicados.cartera,
        pagados: lineas.filter(item => item.resultado === "pagado").length, enEspera: lineas.filter(item => item.resultado === "en_espera").length,
        fechasDescartadas: descartes.fechas, valoresDescartados: descartes.valores, repetidos: descartes.repetidos,
      };
      // La auditoría va en la misma conexión: pedir otra mientras se retiene esta puede agotar el grupo.
      await audit({ actorId: ctx.user.id, action: "pagos.registered", detail: { empresa: ctx.empresaId, ...result } }, client);
      await client.query("COMMIT");
      // El detalle por renglón va a la pantalla, no a la auditoría; se limita para no devolver miles de filas.
      return { ...result, lineas: lineas.slice(0, 200) };
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
  }),

  /** Los pagos que registró la empresa, del más reciente al más antiguo, para revisarlos o quitar uno puesto por error. */
  registrados: empresaProcedure.input(z.object({ pagina: z.number().int().min(1).max(10_000).default(1) }).default({ pagina: 1 })).query(async ({ ctx, input }) => {
    const porPagina = 25;
    const [filas, total] = await Promise.all([
      db().query<{ numero: string; fecha: string | null; valor: string | null; registrado: Date; placa: string | null }>(
        `SELECT p.numero, to_char(p.fecha, 'YYYY-MM-DD') AS fecha, p.valor, p.created_at AS registrado,
                coalesce((SELECT k.placa FROM cartera k WHERE k.empresa_id = p.empresa_id AND k.numero = p.numero LIMIT 1),
                         (SELECT c.placa FROM comparendos c WHERE c.empresa_id = p.empresa_id AND c.numero = p.numero LIMIT 1)) AS placa
         FROM pagos_registrados p WHERE p.empresa_id = $1 ORDER BY p.created_at DESC, p.id DESC LIMIT $2 OFFSET $3`,
        [ctx.empresaId, porPagina, (input.pagina - 1) * porPagina],
      ),
      db().query<{ n: string }>("SELECT count(*) AS n FROM pagos_registrados WHERE empresa_id = $1", [ctx.empresaId]),
    ]);
    return {
      filas: filas.rows.map(row => ({ numero: row.numero, fecha: row.fecha, valor: row.valor === null ? null : Number(row.valor), registrado: row.registrado, placa: row.placa })),
      total: num(total.rows[0].n), porPagina, puedeQuitar: canManageUsers(ctx.user.role),
    };
  }),

  /**
   * Quita un pago registrado por error. Si ese registro era lo único que lo hacía contar como pagado, el comparendo
   * vuelve a contar como exitoso; un pago que conste por otra vía (curso aplicado, pago en línea) se respeta.
   */
  quitar: empresaProcedure.input(z.object({ numero: z.string().trim().regex(/^[A-Za-z]?\d{15,22}$/) })).mutation(async ({ ctx, input }) => {
    if (!canManageUsers(ctx.user.role)) throw new TRPCError({ code: "FORBIDDEN", message: "Tu cuenta no puede quitar pagos." });
    const numero = input.numero.toUpperCase();
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      const borrado = await client.query("DELETE FROM pagos_registrados WHERE empresa_id = $1 AND numero = $2", [ctx.empresaId, numero]);
      if (!borrado.rowCount) throw new TRPCError({ code: "NOT_FOUND", message: "Ese pago ya no está registrado." });
      const seguimiento = await client.query(
        "UPDATE comparendos SET estado = 'retirado' WHERE empresa_id = $1 AND numero = $2 AND estado = 'pagado' AND NOT pago_conocido(empresa_id, numero) AND pago_abierto IS DISTINCT FROM 'SI'",
        [ctx.empresaId, numero],
      );
      const cartera = await client.query(
        "UPDATE cartera SET pago_abierto = NULL, pago_abierto_at = now() WHERE empresa_id = $1 AND numero = $2 AND pago_abierto = 'SI' AND NOT pago_conocido(empresa_id, numero) AND salida IS DISTINCT FROM 'pago_en_linea'",
        [ctx.empresaId, numero],
      );
      const result = { numero, vuelvenAExitoso: (seguimiento.rowCount ?? 0) + (cartera.rowCount ?? 0) };
      await audit({ actorId: ctx.user.id, action: "pagos.removed", detail: { empresa: ctx.empresaId, ...result } }, client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally {
      client.release();
    }
  }),
});
