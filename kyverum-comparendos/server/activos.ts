/**
 * Control del activo: qué riesgo tiene hoy cada vehículo para la empresa propietaria, su ficha (todo lo que se sabe de
 * él en una sola página), la conciliación del inventario y el cumplimiento de cada contrato. Reúne lo que ya vigilan
 * otros módulos (comparendos, documentos, impuesto, contratos, recobro) con los siniestros y los mantenimientos.
 */
import { TRPCError } from "@trpc/server";
import { z } from "zod";
import { CLAVES_MOTIVO, ESTADOS_ACTIVO, FILTROS_MOTIVO, clavesDelFiltro, type FiltroMotivo, FUERA_DEL_INVENTARIO, MOTIVOS, SINIESTRO_GRAVE, VIN, riesgoDelActivo, type ClaveMotivo, type EstadoActivo, type Motivo, type Nivel } from "@shared/activos";
import { esDiaReal } from "@shared/fechas";
import { CONTRATO_DE, VALOR_RECOBRO } from "./contratos";
import { audit, db } from "./db";
import { EN_COBRO } from "./empresas";
import { empresaProcedure, gestionProcedure, router } from "./trpc";

const HOY = "(now() AT TIME ZONE 'America/Bogota')::date";
const POR_PAGINA = 50;
const hoyBogota = () => new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota" }).format(new Date());
const placa = z.string().trim().toUpperCase().regex(/^[A-Z0-9]{4,8}$/, "La placa no es válida.");
const dia = z.string().refine(value => esDiaReal(value, "1990-01-01", "2100-12-31"), "La fecha no es válida.");
const pesos = z.number().min(0, "El valor no puede ser negativo.").max(99_999_999_999, "El valor es demasiado grande.");
const GRAVES = `ARRAY[${SINIESTRO_GRAVE.map(item => `'${item}'`).join(", ")}]`;
const n = (value: string | number | null | undefined) => Number(value ?? 0);

type FilaSituacion = {
  placa: string; estado: EstadoActivo; otro: boolean; soat: string | null; rtm: string | null; marca: string | null; linea: string | null; modelo: number | null;
  pendientes: string | null; valor: string | null; cobro: string | null; multas12: string | null;
  mora: string | null; cobroImpuesto: string | null; deudaImpuesto: string | null; impuestoPagado12: string | null;
  siniestros12: string | null; graves12: string | null; costoSiniestros12: string | null; mantenimiento12: string | null;
  contrato: string | null; cdesde: string | null; chasta: string | null;
};

/**
 * La situación de los vehículos de una empresa (o de unas placas): cifras de comparendos, impuesto, siniestros y
 * mantenimiento, contrato vigente hoy y, calculado encima, el riesgo con sus motivos.
 */
export async function situacionDe(empresaId: number, placas?: string[]) {
  const params: unknown[] = [empresaId];
  let filtro = "";
  if (placas) { params.push(placas); filtro = " AND v.placa = ANY($2::text[])"; }
  const [{ rows }, contratos] = await Promise.all([
    db().query<FilaSituacion>(
      `SELECT v.placa, v.estado_activo AS estado, (v.documentos_resultado = 'otro_propietario') AS otro, to_char(v.soat_vence, 'YYYY-MM-DD') AS soat, to_char(v.rtm_vence, 'YYYY-MM-DD') AS rtm,
              v.marca, v.linea, v.modelo,
              k.pendientes, k.valor, k.cobro, k.multas12, i.mora, i.cobro AS "cobroImpuesto", i.deuda AS "deudaImpuesto", i.pagado12 AS "impuestoPagado12",
              s.n12 AS siniestros12, s.graves12, s.costo12 AS "costoSiniestros12", m.costo12 AS mantenimiento12,
              ct.referencia AS contrato, to_char(ct.desde, 'YYYY-MM-DD') AS cdesde, to_char(ct.hasta, 'YYYY-MM-DD') AS chasta
       FROM vehiculos v
       LEFT JOIN (SELECT k.placa, count(*) FILTER (WHERE k.figura) AS pendientes, sum(k.valor_pagar) FILTER (WHERE k.figura) AS valor, count(*) FILTER (WHERE k.figura AND ${EN_COBRO}) AS cobro,
                         sum(${VALOR_RECOBRO}) FILTER (WHERE k.fecha_comparendo >= ${HOY} - 365) AS multas12
                  FROM cartera k WHERE k.empresa_id = $1 GROUP BY k.placa) k ON k.placa = v.placa
       LEFT JOIN (SELECT placa, count(*) FILTER (WHERE estado = 'en_mora') AS mora, count(*) FILTER (WHERE estado = 'en_cobro') AS cobro, sum(valor) FILTER (WHERE estado <> 'al_dia') AS deuda,
                         sum(valor_pagado) FILTER (WHERE fecha_pago >= ${HOY} - 365) AS pagado12
                  FROM impuestos WHERE empresa_id = $1 GROUP BY placa) i ON i.placa = v.placa
       LEFT JOIN (SELECT placa, count(*) FILTER (WHERE ocurrido >= ${HOY} - 365) AS n12, count(*) FILTER (WHERE ocurrido >= ${HOY} - 365 AND tipo = ANY(${GRAVES})) AS graves12,
                         sum(greatest(coalesce(costo_directo, 0) + coalesce(costo_indirecto, 0) - coalesce(indemnizado, 0), 0)) FILTER (WHERE ocurrido >= ${HOY} - 365) AS costo12
                  FROM siniestros WHERE empresa_id = $1 GROUP BY placa) s ON s.placa = v.placa
       LEFT JOIN (SELECT placa, sum(costo) FILTER (WHERE fecha >= ${HOY} - 365) AS costo12 FROM mantenimientos WHERE empresa_id = $1 GROUP BY placa) m ON m.placa = v.placa
       LEFT JOIN LATERAL (SELECT c.referencia, c.desde, c.hasta FROM contratos c WHERE c.empresa_id = v.empresa_id AND c.placa = v.placa AND c.desde <= ${HOY} AND (c.hasta IS NULL OR c.hasta >= ${HOY})
                          ORDER BY c.desde DESC, c.id DESC LIMIT 1) ct ON true
       WHERE v.empresa_id = $1${filtro}`,
      params,
    ),
    db().query<{ n: string }>("SELECT count(*) AS n FROM contratos WHERE empresa_id = $1", [empresaId]),
  ]);
  const hoy = hoyBogota();
  const usaContratos = n(contratos.rows[0].n) > 0;
  return rows.map(row => {
    const costo = { multas: n(row.multas12), impuesto: n(row.impuestoPagado12), siniestros: n(row.costoSiniestros12), mantenimiento: n(row.mantenimiento12) };
    const riesgo = riesgoDelActivo({
      estado: row.estado, otroPropietario: row.otro, soat: row.soat, rtm: row.rtm, hoy,
      pendientes: n(row.pendientes), valorPendiente: n(row.valor), enCobroCoactivo: n(row.cobro),
      impuestoMora: n(row.mora), impuestoCobro: n(row.cobroImpuesto), siniestros12: n(row.siniestros12), siniestrosGraves12: n(row.graves12),
      usaContratos, contratoVigente: row.contrato !== null,
    });
    return {
      placa: row.placa, estado: row.estado, otroPropietario: row.otro, soat: row.soat, rtm: row.rtm, marca: row.marca, linea: row.linea, modelo: row.modelo,
      pendientes: n(row.pendientes), valor: n(row.valor), enCobro: n(row.cobro), impuestoMora: n(row.mora) + n(row.cobroImpuesto), deudaImpuesto: n(row.deudaImpuesto),
      siniestros12: n(row.siniestros12), contrato: row.contrato ? { referencia: row.contrato, desde: row.cdesde!, hasta: row.chasta } : null,
      costo: { ...costo, total: costo.multas + costo.impuesto + costo.siniestros + costo.mantenimiento },
      nivel: riesgo.nivel, motivos: riesgo.motivos,
    };
  });
}
export type Situacion = Awaited<ReturnType<typeof situacionDe>>[number];
const ORDEN: Record<Nivel, number> = { alto: 0, medio: 1, bajo: 2 };
const porRiesgo = (a: Situacion, b: Situacion) => ORDEN[a.nivel] - ORDEN[b.nivel] || b.motivos.length - a.motivos.length || b.valor - a.valor || a.placa.localeCompare(b.placa);
const busca = (q: string) => { const t = q.toUpperCase(); return (row: Situacion) => !t || row.placa.includes(t) || (row.contrato?.referencia.toUpperCase().includes(t) ?? false); };

export const activosRouter = router({
  /** Cifras del control del activo: cuántos vehículos en cada nivel de riesgo, por qué, y el costo conocido. */
  resumen: empresaProcedure.query(async ({ ctx }) => {
    const filas = await situacionDe(ctx.empresaId);
    const enInventario = filas.filter(row => !FUERA_DEL_INVENTARIO.includes(row.estado));
    // Cuántos vehículos tienen cada clase de motivo; cada fila filtra la lista por ese motivo.
    const motivos = new Map<ClaveMotivo, { nivel: Motivo["nivel"]; n: number }>();
    for (const row of filas) for (const motivo of row.motivos) motivos.set(motivo.clave, { nivel: motivo.nivel, n: (motivos.get(motivo.clave)?.n ?? 0) + 1 });
    const suma = (clave: keyof Situacion["costo"]) => filas.reduce((total, row) => total + row.costo[clave], 0);
    const estados = Object.fromEntries(ESTADOS_ACTIVO.map(estado => [estado, filas.filter(row => row.estado === estado).length])) as Record<EstadoActivo, number>;
    // Indicadores del mes para la gerencia (decisión del equipo, docs/investigacion/pesv-y-flota.md, sección 12).
    const contratos = await db().query<{ n: string }>("SELECT count(DISTINCT referencia) AS n FROM contratos WHERE empresa_id = $1", [ctx.empresaId]);
    const recobro = await db().query<{ estado: string; valor: string }>(
      `SELECT coalesce(r.estado, 'por_cobrar') AS estado, coalesce(sum(${VALOR_RECOBRO}), 0) AS valor FROM cartera k ${CONTRATO_DE}
       LEFT JOIN recobros r ON r.empresa_id = k.empresa_id AND r.numero = k.numero WHERE k.empresa_id = $1 AND ct.id IS NOT NULL GROUP BY 1`, [ctx.empresaId]);
    const deRecobro = (estado: string) => n(recobro.rows.find(row => row.estado === estado)?.valor);
    const base = enInventario.length;
    const conMotivo = (...claves: ClaveMotivo[]) => enInventario.filter(row => row.motivos.some(m => claves.includes(m.clave))).length;
    const causal = new Set(filas.filter(row => row.contrato && row.nivel === "alto").map(row => row.contrato!.referencia));
    const indicadores = {
      exposicion: { vehiculos: enInventario.filter(row => row.pendientes > 0).length, valor: enInventario.reduce((total, row) => total + row.valor, 0), base },
      recobro: { recuperado: deRecobro("recuperado"), cobrado: deRecobro("cobrado"), porCobrar: deRecobro("por_cobrar") },
      siniestralidad: { siniestros: enInventario.reduce((total, row) => total + row.siniestros12, 0), base },
      documentos: { vencidos: conMotivo("soat_vencido", "rtm_vencida"), base },
      sinControl: { vehiculos: conMotivo("sin_conciliar", "por_aclarar"), base },
      contratosEnCausal: causal.size, contratos: n(contratos.rows[0].n),
    };
    return {
      indicadores,
      vehiculos: filas.length, enInventario: enInventario.length,
      alto: filas.filter(row => row.nivel === "alto").length, medio: filas.filter(row => row.nivel === "medio").length, bajo: filas.filter(row => row.nivel === "bajo").length,
      motivos: [...motivos.entries()].map(([clave, item]) => ({ clave, texto: MOTIVOS[clave], ...item })).sort((a, b) => (a.nivel === b.nivel ? b.n - a.n : a.nivel === "alto" ? -1 : 1)),
      estados, porConciliar: filas.filter(row => row.otroPropietario && row.estado === "activo").length,
      siniestros12: filas.reduce((total, row) => total + row.siniestros12, 0),
      costo: { multas: suma("multas"), impuesto: suma("impuesto"), siniestros: suma("siniestros"), mantenimiento: suma("mantenimiento"), total: suma("total") },
    };
  }),

  /** Vehículos ordenados de mayor a menor riesgo, con sus motivos. */
  riesgo: empresaProcedure.input(z.object({ nivel: z.enum(["alto", "medio", "bajo"]).optional(), motivo: z.enum(FILTROS_MOTIVO as [FiltroMotivo, ...FiltroMotivo[]]).optional(), q: z.string().trim().max(40).default(""), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const filas = (await situacionDe(ctx.empresaId)).filter(row => !input.nivel || row.nivel === input.nivel).filter(row => !input.motivo || row.motivos.some(item => clavesDelFiltro(input.motivo!).includes(item.clave))).filter(busca(input.q)).sort(porRiesgo);
    return { total: filas.length, porPagina: POR_PAGINA, filas: filas.slice((input.pagina - 1) * POR_PAGINA, input.pagina * POR_PAGINA) };
  }),

  /**
   * Cumplimiento por contrato vigente: lo que el locatario tiene pendiente con los vehículos que tiene hoy. El nivel del
   * contrato es el del vehículo más riesgoso; lo por cobrar son los comparendos atribuidos al contrato sin recobro.
   */
  cumplimiento: empresaProcedure.input(z.object({ q: z.string().trim().max(40).default(""), nivel: z.enum(["alto", "medio", "bajo"]).optional(), pagina: z.number().int().min(1).max(100_000).default(1) })).query(async ({ ctx, input }) => {
    const [filas, porCobrar] = await Promise.all([
      situacionDe(ctx.empresaId),
      db().query<{ referencia: string; n: string; valor: string }>(
        `SELECT ct.referencia, count(*) AS n, sum(${VALOR_RECOBRO}) AS valor FROM cartera k ${CONTRATO_DE}
         WHERE k.empresa_id = $1 AND ct.id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM recobros r WHERE r.empresa_id = k.empresa_id AND r.numero = k.numero) GROUP BY ct.referencia`,
        [ctx.empresaId],
      ),
    ]);
    const cobro = new Map(porCobrar.rows.map(row => [row.referencia, { n: n(row.n), valor: n(row.valor) }]));
    const contratos = new Map<string, { referencia: string; placas: string[]; nivel: Nivel; pendientes: number; valor: number; documentosVencidos: number; impuestoMora: number; siniestros12: number; costo12: number; motivos: string[] }>();
    const hoy = hoyBogota();
    for (const row of filas) {
      if (!row.contrato) continue;
      const actual = contratos.get(row.contrato.referencia) ?? { referencia: row.contrato.referencia, placas: [], nivel: "bajo" as Nivel, pendientes: 0, valor: 0, documentosVencidos: 0, impuestoMora: 0, siniestros12: 0, costo12: 0, motivos: [] };
      actual.placas.push(row.placa);
      if (ORDEN[row.nivel] < ORDEN[actual.nivel]) actual.nivel = row.nivel;
      actual.pendientes += row.pendientes; actual.valor += row.valor; actual.impuestoMora += row.impuestoMora; actual.siniestros12 += row.siniestros12; actual.costo12 += row.costo.total;
      actual.documentosVencidos += [row.soat, row.rtm].filter(fecha => fecha !== null && fecha < hoy).length;
      for (const motivo of row.motivos.filter(item => item.nivel === "alto")) actual.motivos.push(`${row.placa}: ${motivo.texto}`);
      contratos.set(row.contrato.referencia, actual);
    }
    const t = input.q.toUpperCase();
    const todos = [...contratos.values()];
    const cuentas = { alto: todos.filter(item => item.nivel === "alto").length, medio: todos.filter(item => item.nivel === "medio").length, bajo: todos.filter(item => item.nivel === "bajo").length };
    const lista = todos
      .map(item => ({ ...item, porCobrar: cobro.get(item.referencia) ?? { n: 0, valor: 0 }, motivos: item.motivos.slice(0, 4) }))
      .filter(item => !input.nivel || item.nivel === input.nivel)
      .filter(item => !t || item.referencia.toUpperCase().includes(t) || item.placas.some(p => p.includes(t)))
      .sort((a, b) => ORDEN[a.nivel] - ORDEN[b.nivel] || b.valor + b.porCobrar.valor - (a.valor + a.porCobrar.valor) || a.referencia.localeCompare(b.referencia));
    return { total: lista.length, porPagina: POR_PAGINA, cuentas, sinContrato: filas.filter(row => !row.contrato && !FUERA_DEL_INVENTARIO.includes(row.estado)).length, filas: lista.slice((input.pagina - 1) * POR_PAGINA, input.pagina * POR_PAGINA) };
  }),

  /** Todo lo que se sabe de un vehículo, en una página. */
  ficha: empresaProcedure.input(z.object({ placa })).query(async ({ ctx, input }) => {
    const { rows: [v] } = await db().query<{ id: number; placa: string; marca: string | null; linea: string | null; vin: string | null; entregado: string | null; valor: string | null; estado: EstadoActivo; estadoNota: string | null; estadoDesde: string | null; estadoAt: Date | null;
      clase: string | null; servicio: string | null; modelo: number | null; cilindraje: number | null; organismo: string | null; departamento: string | null; resultado: string | null; verificado: Date | null; consultada: Date | null; agregado: Date }>(
      `SELECT id, placa, marca, linea, vin, to_char(entregado, 'YYYY-MM-DD') AS entregado, valor_activo AS valor, estado_activo AS estado, estado_nota AS "estadoNota", to_char(estado_desde, 'YYYY-MM-DD') AS "estadoDesde", estado_at AS "estadoAt",
              clase, servicio, modelo, cilindraje, organismo_matricula AS organismo, departamento_matricula AS departamento, documentos_resultado AS resultado, documentos_verificado_at AS verificado, consultada_at AS consultada, created_at AS agregado
       FROM vehiculos WHERE empresa_id = $1 AND placa = $2`,
      [ctx.empresaId, input.placa],
    );
    if (!v) throw new TRPCError({ code: "NOT_FOUND", message: `${input.placa} no está en la flota de la empresa.` });
    const [[situacion], contratos, impuestos, conductor, comparendos, siniestros, mantenimientos, lecturas, recuperado] = await Promise.all([
      situacionDe(ctx.empresaId, [input.placa]),
      db().query<{ referencia: string; desde: string; hasta: string | null }>("SELECT referencia, to_char(desde, 'YYYY-MM-DD') AS desde, to_char(hasta, 'YYYY-MM-DD') AS hasta FROM contratos WHERE empresa_id = $1 AND placa = $2 ORDER BY desde DESC", [ctx.empresaId, input.placa]),
      db().query<{ vigencia: number; estado: string; valor: string | null; departamento: string | null }>("SELECT vigencia, estado, valor, departamento FROM impuestos WHERE empresa_id = $1 AND placa = $2 ORDER BY vigencia DESC LIMIT 10", [ctx.empresaId, input.placa]),
      db().query<{ conductor: string }>(`SELECT conductor FROM asignaciones WHERE empresa_id = $1 AND placa = $2 AND desde <= ${HOY} AND (hasta IS NULL OR hasta >= ${HOY}) ORDER BY desde DESC LIMIT 1`, [ctx.empresaId, input.placa]),
      db().query<{ total: string; camara: string; codigo: string | null }>(
        "SELECT count(*) AS total, count(*) FILTER (WHERE electronico IS TRUE) AS camara, mode() WITHIN GROUP (ORDER BY codigo_infraccion) AS codigo FROM cartera WHERE empresa_id = $1 AND placa = $2", [ctx.empresaId, input.placa]),
      db().query<{ id: number; ocurrido: string; municipio: string | null; tipo: string; heridos: number; fallecidos: number; laboral: boolean | null; conductor: string | null; directo: string | null; indirecto: string | null; indemnizado: string | null; reclamo: string; origen: string; nota: string | null }>(
        `SELECT id, to_char(ocurrido, 'YYYY-MM-DD') AS ocurrido, municipio, tipo, heridos, fallecidos, laboral, conductor, costo_directo AS directo, costo_indirecto AS indirecto, indemnizado, reclamo, origen, nota
         FROM siniestros WHERE empresa_id = $1 AND placa = $2 ORDER BY ocurrido DESC, id DESC LIMIT 100`, [ctx.empresaId, input.placa]),
      db().query<{ id: number; fecha: string; kilometraje: number | null; tipo: string; descripcion: string | null; taller: string | null; costo: string | null; origen: string }>(
        "SELECT id, to_char(fecha, 'YYYY-MM-DD') AS fecha, kilometraje, tipo, descripcion, taller, costo, origen FROM mantenimientos WHERE empresa_id = $1 AND placa = $2 ORDER BY fecha DESC, id DESC LIMIT 100", [ctx.empresaId, input.placa]),
      db().query<{ leido: string; kilometraje: number; origen: string }>("SELECT to_char(leido, 'YYYY-MM-DD') AS leido, kilometraje, origen FROM lecturas_odometro WHERE empresa_id = $1 AND placa = $2 ORDER BY leido DESC LIMIT 12", [ctx.empresaId, input.placa]),
      db().query<{ valor: string | null }>(`SELECT sum(${VALOR_RECOBRO}) AS valor FROM cartera k JOIN recobros r ON r.empresa_id = k.empresa_id AND r.numero = k.numero AND r.estado = 'recuperado' WHERE k.empresa_id = $1 AND k.placa = $2`, [ctx.empresaId, input.placa]),
    ]);
    const money = (value: string | null) => (value === null ? null : Number(value));
    const ultima = lecturas.rows[0] ?? null;
    // Kilómetros por mes entre la lectura más antigua y la más reciente que se tienen.
    const primera = lecturas.rows.at(-1);
    const meses = ultima && primera && primera !== ultima ? (Date.parse(ultima.leido) - Date.parse(primera.leido)) / (30.44 * 86_400_000) : 0;
    return {
      vehiculo: { ...v, valor: money(v.valor), estadoAt: v.estadoAt?.toISOString() ?? null, verificado: v.verificado?.toISOString() ?? null, consultada: v.consultada?.toISOString() ?? null, agregado: v.agregado.toISOString(), otroPropietario: v.resultado === "otro_propietario" },
      situacion, hoy: hoyBogota(), contratos: contratos.rows, conductor: conductor.rows[0]?.conductor ?? null,
      impuestos: impuestos.rows.map(row => ({ ...row, valor: money(row.valor) })),
      comparendos: { total: n(comparendos.rows[0].total), camara: n(comparendos.rows[0].camara), masFrecuente: comparendos.rows[0].codigo, recuperado: n(recuperado.rows[0].valor) },
      siniestros: siniestros.rows.map(row => ({ ...row, directo: money(row.directo), indirecto: money(row.indirecto), indemnizado: money(row.indemnizado) })),
      mantenimientos: mantenimientos.rows.map(row => ({ ...row, costo: money(row.costo) })),
      odometro: { ultima, kmMes: meses >= 1 ? Math.round((ultima!.kilometraje - primera!.kilometraje) / meses) : null, lecturas: lecturas.rows },
    };
  }),

  /** Datos del activo: marca, línea y VIN (la verificación los llena desde el registro de tránsito si están vacíos), entrega y valor. */
  guardarDatos: gestionProcedure.input(z.object({
    placa,
    marca: z.string().trim().max(40, "La marca puede tener máximo 40 caracteres.").transform(value => value || null),
    linea: z.string().trim().max(60, "La línea puede tener máximo 60 caracteres.").transform(value => value || null),
    vin: z.string().trim().toUpperCase().transform(value => value.replace(/[\s-]/g, "") || null).refine(value => value === null || VIN.test(value), "El VIN tiene 17 letras y números, sin I, O ni Q."),
    entregado: dia.nullable(), valor: pesos.nullable(),
  })).mutation(async ({ ctx, input }) => {
    const { rowCount } = await db().query(
      "UPDATE vehiculos SET marca = $3, linea = $4, vin = $5, entregado = $6, valor_activo = $7 WHERE empresa_id = $1 AND placa = $2",
      [ctx.empresaId, input.placa, input.marca, input.linea, input.vin, input.entregado, input.valor],
    );
    if (!rowCount) throw new TRPCError({ code: "NOT_FOUND", message: `${input.placa} ya no está en la flota.` });
    await audit({ actorId: ctx.user.id, action: "activos.datos", detail: { empresa: ctx.empresaId, placa: input.placa } });
    return { ok: true };
  }),

  /** Carga por tandas de los datos del activo desde un archivo. Lo que no viene en el archivo no se borra. */
  cargarDatos: gestionProcedure.input(z.object({
    filas: z.array(z.object({
      placa, marca: z.string().max(40).nullable(), linea: z.string().max(60).nullable(), vin: z.string().regex(VIN).nullable(),
      entregado: dia.nullable(), valor: pesos.nullable(), kilometraje: z.number().int().min(0).max(5_000_000).nullable(),
    })).min(1).max(2000),
  })).mutation(async ({ ctx, input }) => {
    const datos = JSON.stringify(input.filas);
    const tabla = "jsonb_to_recordset($2::jsonb) AS x(placa text, marca text, linea text, vin text, entregado text, valor numeric, kilometraje integer)";
    const client = await db().connect();
    try {
      await client.query("BEGIN");
      const actualizados = await client.query(
        `UPDATE vehiculos v SET marca = coalesce(x.marca, v.marca), linea = coalesce(x.linea, v.linea), vin = coalesce(x.vin, v.vin), entregado = coalesce(x.entregado::date, v.entregado), valor_activo = coalesce(x.valor, v.valor_activo)
         FROM ${tabla} WHERE v.empresa_id = $1 AND v.placa = x.placa`, [ctx.empresaId, datos]);
      const lecturas = await client.query(
        `INSERT INTO lecturas_odometro (empresa_id, placa, leido, kilometraje, origen) SELECT DISTINCT ON (x.placa) $1::int, x.placa, ${HOY}, x.kilometraje, 'archivo' FROM ${tabla}
         WHERE x.kilometraje IS NOT NULL AND EXISTS (SELECT 1 FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa = x.placa)
         ON CONFLICT (empresa_id, placa, leido) DO UPDATE SET kilometraje = excluded.kilometraje, origen = excluded.origen`, [ctx.empresaId, datos]);
      const result = { actualizados: actualizados.rowCount ?? 0, lecturas: lecturas.rowCount ?? 0, fuera: input.filas.length - (actualizados.rowCount ?? 0) };
      await audit({ actorId: ctx.user.id, action: "activos.cargados", detail: { empresa: ctx.empresaId, ...result } }, client);
      await client.query("COMMIT");
      return result;
    } catch (error) {
      await client.query("ROLLBACK").catch(() => undefined);
      throw error;
    } finally { client.release(); }
  }),

  /** Concilia un vehículo: lo marca como vendido, traspasado, dado de baja, por aclarar o de vuelta en la flota. */
  estado: gestionProcedure.input(z.object({
    placas: z.array(placa).min(1).max(500),
    estado: z.enum(ESTADOS_ACTIVO),
    desde: dia.nullable().default(null),
    nota: z.string().trim().max(300, "La nota puede tener máximo 300 caracteres.").default(""),
  }).refine(item => item.estado === "activo" || item.estado === "por_aclarar" || item.desde !== null, { message: "Indica desde qué fecha el vehículo ya no es de la empresa.", path: ["desde"] }))
    .mutation(async ({ ctx, input }) => {
      const { rows } = await db().query<{ placa: string }>(
        `UPDATE vehiculos SET estado_activo = $3, estado_desde = $4, estado_nota = nullif($5, ''), estado_at = now(), estado_por = $6
         WHERE empresa_id = $1 AND placa = ANY($2::text[]) RETURNING placa`,
        [ctx.empresaId, input.placas, input.estado, input.estado === "activo" ? null : input.desde, input.nota, ctx.user.id],
      );
      if (rows.length === 0) throw new TRPCError({ code: "NOT_FOUND", message: "Ninguno de esos vehículos está en la flota." });
      await audit({ actorId: ctx.user.id, action: "activos.estado", detail: { empresa: ctx.empresaId, estado: input.estado, placas: rows.map(row => row.placa) } });
      return { cambiados: rows.length };
    }),

  /**
   * Cola de conciliación del inventario: los vehículos que el registro de tránsito ya no muestra a nombre de la
   * empresa y los que alguien marcó por aclarar o fuera del inventario, para darles un estado definitivo.
   */
  conciliacion: empresaProcedure.input(z.object({
    ver: z.enum(["por_conciliar", "por_aclarar", "fuera"]).default("por_conciliar"),
    q: z.string().trim().max(10).default(""), pagina: z.number().int().min(1).max(100_000).default(1),
  })).query(async ({ ctx, input }) => {
    const condicion = {
      por_conciliar: "v.documentos_resultado = 'otro_propietario' AND v.estado_activo = 'activo'",
      por_aclarar: "v.estado_activo = 'por_aclarar'",
      fuera: "v.estado_activo IN ('vendido', 'traspasado', 'baja')",
    }[input.ver];
    const term = `%${input.q.toUpperCase().replace(/[\\%_]/g, "\\$&")}%`;
    const base = `FROM vehiculos v WHERE v.empresa_id = $1 AND v.placa LIKE $2 AND ${condicion}`;
    const [total, cuentas, filas] = await Promise.all([
      db().query<{ n: string }>(`SELECT count(*) AS n ${base}`, [ctx.empresaId, term]),
      db().query<{ por_conciliar: string; por_aclarar: string; fuera: string }>(
        `SELECT count(*) FILTER (WHERE documentos_resultado = 'otro_propietario' AND estado_activo = 'activo') AS por_conciliar, count(*) FILTER (WHERE estado_activo = 'por_aclarar') AS por_aclarar,
                count(*) FILTER (WHERE estado_activo IN ('vendido', 'traspasado', 'baja')) AS fuera FROM vehiculos WHERE empresa_id = $1`, [ctx.empresaId]),
      db().query<{ placa: string; estado: EstadoActivo; nota: string | null; desde: string | null; verificado: Date | null; pendientes: string; valor: string | null; contrato: string | null }>(
        `SELECT v.placa, v.estado_activo AS estado, v.estado_nota AS nota, to_char(v.estado_desde, 'YYYY-MM-DD') AS desde, v.documentos_verificado_at AS verificado,
                (SELECT count(*) FROM cartera k WHERE k.empresa_id = v.empresa_id AND k.placa = v.placa AND k.figura) AS pendientes,
                (SELECT sum(k.valor_pagar) FROM cartera k WHERE k.empresa_id = v.empresa_id AND k.placa = v.placa AND k.figura) AS valor,
                (SELECT c.referencia FROM contratos c WHERE c.empresa_id = v.empresa_id AND c.placa = v.placa ORDER BY c.desde DESC LIMIT 1) AS contrato
         ${base} ORDER BY 6 DESC, v.placa LIMIT ${POR_PAGINA} OFFSET $3`,
        [ctx.empresaId, term, (input.pagina - 1) * POR_PAGINA],
      ),
    ]);
    const c = cuentas.rows[0];
    return {
      total: n(total.rows[0].n), porPagina: POR_PAGINA, cuentas: { porConciliar: n(c.por_conciliar), porAclarar: n(c.por_aclarar), fuera: n(c.fuera) },
      filas: filas.rows.map(row => ({ ...row, verificado: row.verificado?.toISOString() ?? null, pendientes: n(row.pendientes), valor: n(row.valor) })),
    };
  }),
});
