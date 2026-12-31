/**
 * Consulta en SIMIT, placa por placa, el estado de los comparendos cargados y lo registra como evidencia.
 * Consulta varias placas a la vez con una pausa entre consultas y se detiene sola si la fuente falla tres veces seguidas.
 * Uso: DATABASE_URL=... node dist/consultar-simit.js [--limite N] [--pausa segundos] [--hilos N] [--pendientes]
 *   --pendientes  solo las placas con algún comparendo que nunca se ha consultado
 */
import pg from "pg";
import { SIN_SEGUIMIENTO_POR_NIT, consultarConfirmada, registrarConsulta } from "../server/registro";
import { SimitError } from "../server/simit";
import { closeDb } from "../server/db";
import { actualizarArgumentos } from "../server/peticiones";

const arg = (name: string) => {
  const index = process.argv.indexOf(`--${name}`);
  return index > 0 ? process.argv[index + 1] : undefined;
};
const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const limit = Number(arg("limite") ?? 0);
  const pause = Math.max(0.5, Number(arg("pausa") ?? 2));
  const workers = Math.min(6, Math.max(1, Math.floor(Number(arg("hilos") ?? 3))));
  const onlyPending = process.argv.includes("--pendientes");
  const guard = new pg.Client({ connectionString: process.env.DATABASE_URL });
  const pool = new pg.Pool({ connectionString: process.env.DATABASE_URL, max: workers + 1 });
  await guard.connect();
  try {
    const lock = await guard.query<{ ok: boolean }>("SELECT pg_try_advisory_lock(7301002) AS ok");
    if (!lock.rows[0].ok) throw new Error("Ya hay una corrida de consulta en curso");
    // Se verifican las placas de los comparendos en seguimiento y las de la flota de cada empresa.
    const { rows: plates } = await pool.query<{ placa: string }>(
      `SELECT placa FROM (
         SELECT c.placa, c.consultado_at AS visto FROM comparendos c WHERE ${SIN_SEGUIMIENTO_POR_NIT}
         UNION ALL SELECT placa, consultada_at FROM vehiculos WHERE origen = 'manual'
       ) t ${onlyPending ? "WHERE visto IS NULL" : ""} GROUP BY placa
       ORDER BY min(visto) NULLS FIRST, placa ${limit > 0 ? `LIMIT ${Math.floor(limit)}` : ""}`,
    );
    const run = await pool.query<{ id: number }>("INSERT INTO corridas (fuente) VALUES ('SIMIT') RETURNING id");
    const runId = run.rows[0].id;
    console.log(`corrida ${runId}: ${plates.length} placas, ${workers} a la vez, pausa ${pause}s`);
    let next = 0, done = 0, errors = 0, streak = 0, note: string | null = null;

    // Varias placas a la vez, cada una con su pausa; tres fallos seguidos de la fuente detienen toda la corrida.
    const worker = async () => {
      while (!note && next < plates.length) {
        const { placa } = plates[next++];
        const client = await pool.connect();
        try {
          const account = await consultarConfirmada(client, placa);
          await client.query("BEGIN");
          await registrarConsulta(client, placa, account, runId);
          await client.query("COMMIT");
          done += 1;
          streak = 0;
        } catch (error) {
          await client.query("ROLLBACK").catch(() => undefined);
          errors += 1;
          streak += 1;
          console.warn(`fallo en una placa: ${error instanceof SimitError ? error.message : (error as Error).name}`);
          if (streak >= 3) note = "detenida: tres fallos seguidos de la fuente";
        } finally {
          client.release();
        }
        await pool.query("UPDATE corridas SET placas = $2, errores = $3 WHERE id = $1", [runId, done, errors]);
        if (done % 50 === 0 && done > 0) console.log(`${done} de ${plates.length}`);
        await sleep((pause + Math.random()) * 1000);
      }
    };
    await Promise.all(Array.from({ length: workers }, worker));

    await pool.query("UPDATE corridas SET fin = now(), placas = $2, errores = $3, nota = $4 WHERE id = $1", [runId, done, errors, note]);
    const summary = await pool.query("SELECT estado, count(*)::int AS n FROM comparendos GROUP BY 1 ORDER BY 2 DESC");
    console.log(`corrida ${runId} terminada: ${done} placas, ${errors} fallos${note ? `, ${note}` : ""}`);
    console.log(summary.rows.map(row => `${row.estado}=${row.n}`).join(" "));
    if (note) process.exitCode = 2;
  } finally {
    await pool.end();
    await guard.end();
  }
}

main()
  // Con la cartera recién verificada, los documentos por enviar se ponen al día.
  .then(async () => { const cambio = await actualizarArgumentos(); console.log(`documentos por enviar actualizados: ${cambio.documentos}, comparendos retirados: ${cambio.retirados}, anulados: ${cambio.anulados}`); await closeDb(); })
  .catch(async error => {
    console.error((error as Error).message);
    await closeDb().catch(() => undefined);
    process.exit(1);
  });
