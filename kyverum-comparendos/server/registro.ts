import type pg from "pg";
import { consultarPlaca, estadoDe, evidencia, senales, valorInfraccion, type EstadoCuenta, type Multa } from "./simit";

/**
 * Registra el resultado de consultar una placa: una fila de evidencia por cada comparendo de esa placa y su estado
 * al día. Lo usan la corrida programada y la consulta de un solo comparendo; va dentro de la transacción de quien llama.
 */
export async function registrarConsulta(client: pg.PoolClient | pg.Client, placa: string, account: EstadoCuenta, runId: number | null): Promise<number> {
  const byNumber = new Map(account.multas.map(multa => [String(multa.numeroComparendo ?? "").toUpperCase(), multa]));
  const { rows: own } = await client.query<{ id: number; numero: string; pago: string | null }>("SELECT id, numero, pago_abierto AS pago FROM comparendos WHERE placa = $1", [placa]);
  let written = 0;
  for (const row of own) {
    const multa = byNumber.get(row.numero.toUpperCase());
    // Un número que no tiene los 20 dígitos del formato nacional no se puede dar por ausente: se deja sin cambio.
    if (!multa && !/^\d{20}$/.test(row.numero)) continue;
    // Si ya no figura y los datos abiertos lo registran como pagado, es un pago y no un retiro.
    const estado = multa ? estadoDe(multa) : row.pago === "SI" ? "pagado" : "retirado";
    const valor = multa ? (multa.valorPagar ?? multa.valor ?? null) : null;
    const detalle = { ...(multa ? evidencia(multa) : { numeroComparendo: row.numero, figura: false }), multasDeLaPlaca: account.multas.length, huellaRespuesta: account.huella };
    await client.query("INSERT INTO consultas (comparendo_id, fuente, estado, valor, detalle, corrida_id) VALUES ($1, 'SIMIT', $2, $3, $4, $5)", [row.id, estado, valor, JSON.stringify(detalle), runId]);
    await client.query(
      `UPDATE comparendos SET estado = $2, valor = $3, consultado_at = now(), valor_infraccion = COALESCE($4, valor_infraccion),
         estado_desde = CASE WHEN estado IS DISTINCT FROM $2 OR estado_desde IS NULL THEN now() ELSE estado_desde END WHERE id = $1`,
      [row.id, estado, valor, multa ? valorInfraccion(multa) : null],
    );
    written += 1;
  }
  await registrarCartera(client, placa, account);
  return written;
}

/**
 * Por qué pudo salir un comparendo, según su última foto mientras estuvo pendiente: tenía un pago en línea en curso,
 * tenía la liquidación generada, o solo le faltaba el saldo de un pago parcial. Sin ninguna de esas señales, no se dice nada.
 */
export const MOTIVO_DE_SALIDA = `CASE
  WHEN senales ? 'estadoPago' OR senales ? 'referenciaPago' THEN 'pago_en_linea'
  WHEN senales ? 'impreso' THEN 'probable_volante'
  WHEN estado_comparendo ILIKE 'pendiente curso' AND valor > 0 AND valor_infraccion > 0 AND valor < valor_infraccion * 0.99 THEN 'probable_saldo'
END`;

const fecha = (text: string | null | undefined) => {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})/.exec(text ?? "");
  return match ? `${match[3]}-${match[2]}-${match[1]}` : null;
};

/**
 * Control de flota: guarda, para cada empresa que vigila la placa, todos los comparendos que la placa tiene
 * pendientes (tengan o no derecho de petición) y marca como resueltos los que dejaron de aparecer.
 */
async function registrarCartera(client: pg.PoolClient | pg.Client, placa: string, account: EstadoCuenta): Promise<void> {
  const { rows: owners } = await client.query<{ empresa_id: number }>("UPDATE vehiculos SET consultada_at = now() WHERE placa = $1 RETURNING empresa_id", [placa]);
  for (const { empresa_id: empresaId } of owners) {
    const seen: string[] = [];
    for (const multa of account.multas) {
      const numero = String(multa.numeroComparendo ?? "").trim();
      if (!numero) continue;
      seen.push(numero);
      await client.query(
        `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo,
           estado_cartera, valor, valor_pagar, valor_infraccion, numero_resolucion, nro_coactivo, electronico, fecha_resolucion, fecha_coactivo, descripcion_infraccion)
         VALUES ($1, $2, $3, $4, $5, $6, CASE WHEN $7::date > '1950-01-01' THEN $7::date END, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18)
         ON CONFLICT (empresa_id, numero) DO UPDATE SET secretaria = EXCLUDED.secretaria, estado_comparendo = EXCLUDED.estado_comparendo,
           estado_cartera = EXCLUDED.estado_cartera, valor = EXCLUDED.valor, valor_pagar = EXCLUDED.valor_pagar,
           valor_infraccion = COALESCE(EXCLUDED.valor_infraccion, cartera.valor_infraccion), numero_resolucion = EXCLUDED.numero_resolucion,
           nro_coactivo = EXCLUDED.nro_coactivo, electronico = COALESCE(EXCLUDED.electronico, cartera.electronico), fecha_resolucion = EXCLUDED.fecha_resolucion,
           fecha_coactivo = EXCLUDED.fecha_coactivo, descripcion_infraccion = COALESCE(EXCLUDED.descripcion_infraccion, cartera.descripcion_infraccion), figura = true, ultima_vez = now(), dejo_de_figurar_at = NULL`,
        [empresaId, numero, placa, multa.organismoTransito?.trim() || null, multa.infracciones?.[0]?.codigoInfraccion ?? null, fecha(multa.fechaComparendo), fecha(multa.fechaNotificacion),
          multa.estadoComparendo ?? null, multa.estadoCartera ?? null, multa.valor ?? null, multa.valorPagar ?? multa.valor ?? null, valorInfraccion(multa),
          multa.numeroResolucion ?? null, multa.nroCoactivo ?? null, typeof multa.comparendoElectronico === "boolean" ? multa.comparendoElectronico : null,
          fecha(multa.fechaResolucion), fecha(multa.fechaCoactivo), multa.infracciones?.[0]?.descripcionInfraccion?.trim().slice(0, 600) || null],
      );
    }
    await client.query("UPDATE cartera k SET senales = x.senales, salida = NULL FROM jsonb_to_recordset($2::jsonb) AS x(numero text, senales jsonb) WHERE k.empresa_id = $1 AND k.numero = x.numero",
      [empresaId, JSON.stringify(account.multas.map(multa => ({ numero: String(multa.numeroComparendo ?? "").trim(), senales: senales(multa) })).filter(item => item.numero))]);
    await client.query(`UPDATE cartera SET figura = false, dejo_de_figurar_at = now(), salida = ${MOTIVO_DE_SALIDA} WHERE empresa_id = $1 AND placa = $2 AND figura AND origen = 'placa' AND NOT (numero = ANY($3))`, [empresaId, placa, seen]);
  }
}

/**
 * Consulta una placa y, si algún comparendo que antes figuraba ahora falta, vuelve a consultar antes de darlo por
 * ausente. Un comparendo solo se considera ausente cuando no aparece en ninguna de las dos respuestas: así una
 * respuesta vacía aislada de la fuente no convierte en exitosos todos los comparendos de la placa.
 */
export async function consultarConfirmada(on: Pick<pg.Pool, "query">, placa: string): Promise<EstadoCuenta> {
  const first = await consultarPlaca(placa);
  const seen = new Set(first.multas.map(multa => String(multa.numeroComparendo ?? "").toUpperCase()));
  const { rows } = await on.query<{ numero: string }>("SELECT numero FROM comparendos WHERE placa = $1 AND estado NOT IN ('retirado', 'pagado')", [placa]);
  const missing = rows.some(row => /^\d{20}$/.test(row.numero) && !seen.has(row.numero.toUpperCase()));
  if (!missing) return first;
  await new Promise(resolve => setTimeout(resolve, 2500));
  const second = await consultarPlaca(placa);
  const merged = new Map<string, Multa>();
  for (const multa of [...first.multas, ...second.multas]) merged.set(String(multa.numeroComparendo ?? "").toUpperCase(), multa);
  return { multas: [...merged.values()], huella: second.huella };
}

/** Comparendos que entraron al seguimiento desde la plataforma y cuya placa se conoce por el NIT de la empresa. */
const POR_NIT = `EXISTS (SELECT 1 FROM derechos_peticion d JOIN cartera k ON k.empresa_id = c.empresa_id AND k.numero = c.numero
  WHERE d.id = c.derecho_id AND d.peticion_id IS NOT NULL AND k.origen = 'nit')`;
/** Para la pasada por placa: esos comparendos no necesitan su propia consulta. */
export const SIN_SEGUIMIENTO_POR_NIT = `NOT ${POR_NIT}`;

/**
 * Seguimiento con la verificación por NIT: los comparendos que siguen pendientes se actualizan con esa misma
 * respuesta, sin consultar placa por placa. Devuelve las placas de los que ya no aparecen, para confirmarlas
 * una a una antes de darlos por resueltos. Va dentro de la transacción de quien llama.
 */
export async function seguirPorNit(client: pg.PoolClient | pg.Client, empresaId: number, account: EstadoCuenta): Promise<{ actualizados: number; ausentes: string[] }> {
  const byNumber = new Map(account.multas.map(multa => [String(multa.numeroComparendo ?? "").toUpperCase(), multa]));
  const { rows } = await client.query<{ id: number; numero: string; placa: string; estado: string; visto: Date | null }>(
    `SELECT c.id, c.numero, c.placa, c.estado, c.consultado_at AS visto FROM comparendos c WHERE c.empresa_id = $1 AND c.estado NOT IN ('retirado', 'pagado') AND ${POR_NIT}`,
    [empresaId],
  );
  const ausentes = new Set<string>();
  let actualizados = 0;
  for (const row of rows) {
    const multa = byNumber.get(row.numero.toUpperCase());
    if (!multa) { if (/^\d{20}$/.test(row.numero)) ausentes.add(row.placa); continue; }
    const estado = estadoDe(multa);
    const valor = multa.valorPagar ?? multa.valor ?? null;
    // La evidencia se guarda la primera vez y cada vez que cambia el estado, no en cada pasada.
    if (row.visto === null || row.estado !== estado) {
      const detalle = { ...evidencia(multa), huellaRespuesta: account.huella };
      await client.query("INSERT INTO consultas (comparendo_id, fuente, estado, valor, detalle) VALUES ($1, 'SIMIT', $2, $3, $4)", [row.id, estado, valor, JSON.stringify(detalle)]);
    }
    await client.query(
      `UPDATE comparendos SET estado = $2, valor = $3, consultado_at = now(), valor_infraccion = COALESCE($4, valor_infraccion),
         estado_desde = CASE WHEN estado IS DISTINCT FROM $2 OR estado_desde IS NULL THEN now() ELSE estado_desde END WHERE id = $1`,
      [row.id, estado, valor, valorInfraccion(multa)],
    );
    actualizados += 1;
  }
  return { actualizados, ausentes: [...ausentes] };
}

/**
 * Pone al día el pago conocido de una empresa: un comparendo que ya no está pendiente y tiene pago (registrado por
 * la empresa o con curso aplicado) es «pagado», no exitoso. Va dentro de la transacción de quien llama.
 */
export async function aplicarPagos(client: Pick<pg.Pool, "query">, empresaId: number): Promise<{ comparendos: number; cartera: number }> {
  const seguimiento = await client.query(
    "UPDATE comparendos SET estado = 'pagado', estado_desde = coalesce(estado_desde, now()) WHERE empresa_id = $1 AND estado = 'retirado' AND pago_conocido(empresa_id, numero)",
    [empresaId],
  );
  const cartera = await client.query(
    "UPDATE cartera SET pago_abierto = 'SI', pago_abierto_at = now() WHERE empresa_id = $1 AND NOT figura AND pago_abierto IS DISTINCT FROM 'SI' AND (pago_conocido(empresa_id, numero) OR salida = 'pago_en_linea')",
    [empresaId],
  );
  return { comparendos: seguimiento.rowCount ?? 0, cartera: cartera.rowCount ?? 0 };
}
