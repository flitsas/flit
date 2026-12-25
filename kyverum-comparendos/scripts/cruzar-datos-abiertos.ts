/**
 * Cruza cada comparendo con los datos abiertos de multas para saber si la fuente lo registra como pagado.
 * Un comparendo que ya no figura y está pagado pasa a «pagado»: no cuenta como exitoso ni suma ahorro.
 * Uso: DATABASE_URL=... node dist/cruzar-datos-abiertos.js
 */
import pg from "pg";
import { cruzar, fechaDeCorte, multasDe } from "../server/datosAbiertos";

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const client = new pg.Client({ connectionString: process.env.DATABASE_URL });
  await client.connect();
  try {
    const corte = await fechaDeCorte();
    const { rows } = await client.query<{ id: number; placa: string; fecha: Date }>("SELECT id, placa, fecha_infraccion AS fecha FROM comparendos ORDER BY placa");
    const plates = [...new Set(rows.map(row => row.placa))];
    let found = 0, paid = 0, back = 0;
    for (let index = 0; index < plates.length; index += 40) {
      const batch = plates.slice(index, index + 40);
      const multas = await multasDe(batch);
      await client.query("BEGIN");
      for (const row of rows.filter(item => batch.includes(item.placa))) {
        const match = cruzar(multas, row.placa, row.fecha);
        // Sin cruce no se toca lo que ya se sabía: un hueco de la fuente no borra un «pagado» ni un «no pagado».
        if (!match) continue;
        found += 1;
        await client.query(
          "UPDATE comparendos SET pago_abierto = $2, pago_abierto_valor = $3, pago_abierto_corte = $4, pago_abierto_at = now() WHERE id = $1",
          [row.id, match.pagado, match.valor, corte],
        );
      }
      // El ajuste de estado va en la misma transacción del lote: nunca queda «exitoso» con pago registrado.
      const toPaid = await client.query("UPDATE comparendos SET estado = 'pagado', estado_desde = coalesce(estado_desde, now()) WHERE placa = ANY($1) AND estado = 'retirado' AND pago_abierto = 'SI'", [batch]);
      const toOk = await client.query("UPDATE comparendos SET estado = 'retirado' WHERE placa = ANY($1) AND estado = 'pagado' AND pago_abierto = 'NO' AND NOT pago_conocido(empresa_id, numero)", [batch]);
      paid += toPaid.rowCount ?? 0;
      back += toOk.rowCount ?? 0;
      await client.query("COMMIT");
      await new Promise(resolve => setTimeout(resolve, 500));
    }
    // Cartera: los comparendos que dejaron de estar pendientes y aún no tienen dato de pago, o lo tienen sin pago.
    const { rows: salidos } = await client.query<{ id: string; placa: string; fecha: string }>(
      `SELECT id, placa, to_char(fecha_comparendo, 'YYYY-MM-DD') AS fecha FROM cartera
       WHERE NOT figura AND placa ~ '^[A-Z0-9]{4,8}$' AND fecha_comparendo IS NOT NULL AND pago_abierto IS DISTINCT FROM 'SI' ORDER BY placa`,
    );
    const placasSalidas = [...new Set(salidos.map(row => row.placa))];
    let carteraCruzada = 0, carteraPagada = 0;
    for (let index = 0; index < placasSalidas.length; index += 40) {
      const batch = placasSalidas.slice(index, index + 40);
      const multas = await multasDe(batch);
      await client.query("BEGIN");
      for (const row of salidos.filter(item => batch.includes(item.placa))) {
        const match = cruzar(multas, row.placa, new Date(`${row.fecha}T12:00:00-05:00`));
        if (!match) continue;
        carteraCruzada += 1;
        if (match.pagado === "SI") carteraPagada += 1;
        await client.query("UPDATE cartera SET pago_abierto = $2, pago_abierto_valor = $3, pago_abierto_at = now() WHERE id = $1", [row.id, match.pagado, match.valor]);
      }
      await client.query("COMMIT");
      await new Promise(resolve => setTimeout(resolve, 500));
    }
    console.log(`cartera: ${carteraCruzada} de ${salidos.length} resueltos cruzados; ${carteraPagada} con pago registrado`);
    const summary = await client.query("SELECT estado, coalesce(pago_abierto, 'sin dato') AS pago, count(*)::int AS n FROM comparendos GROUP BY 1, 2 ORDER BY 1, 2");
    console.log(`corte de la fuente: ${corte.toISOString().slice(0, 10)}; ${found} de ${rows.length} comparendos cruzados; ${paid} pasan a pagado, ${back} vuelven a exitoso`);
    console.log(summary.rows.map(row => `${row.estado}/${row.pago}=${row.n}`).join(" "));
  } finally {
    await client.end();
  }
}

main().catch(error => {
  console.error((error as Error).message);
  process.exit(1);
});
