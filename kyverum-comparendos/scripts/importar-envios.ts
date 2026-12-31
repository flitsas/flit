/**
 * Carga el archivo de envíos de derechos de petición ya normalizado a JSON ({ archivo, sha256, filas }).
 * Se puede repetir: lo que ya está cargado no se duplica. Las horas del archivo son de Bogotá.
 * Uso: DATABASE_URL=... node dist/importar-envios.js <archivo.json> [NIT de la empresa]
 */
import fs from "node:fs";
import pg from "pg";

const FILAS = `SELECT * FROM jsonb_to_recordset($1::jsonb) AS x(envio text, "envioInicial" text, codigo text, descripcion text,
  "fechaInfraccion" text, "fechaNotificacion" text, infractor text, numero text, placa text, secretaria text, derecho text)`;
const bogota = (column: string) => `(left(${column}, 19) || ' America/Bogota')::timestamptz`;

async function main() {
  const file = process.argv[2];
  if (!file || !process.env.DATABASE_URL) throw new Error("Uso: DATABASE_URL=... importar-envios <archivo.json>");
  const { archivo, sha256, filas } = JSON.parse(fs.readFileSync(file, "utf8")) as { archivo: string; sha256: string; filas: unknown[] };
  if (!Array.isArray(filas) || filas.length === 0) throw new Error("El archivo no trae filas");
  const data = JSON.stringify(filas);
  const client = new pg.Client({ connectionString: process.env.DATABASE_URL });
  await client.connect();
  try {
    await client.query("BEGIN");
    const imported = await client.query<{ id: number }>(
      `INSERT INTO importaciones (archivo, sha256, filas) VALUES ($1, $2, $3)
       ON CONFLICT (sha256) DO UPDATE SET importado_at = importaciones.importado_at RETURNING id`,
      [archivo, sha256, filas.length],
    );
    const importId = imported.rows[0].id;
    // La empresa dueña de los comparendos se indica por NIT (por defecto, la primera creada).
    const nitArg = process.argv[3];
    const owner = await client.query<{ id: number }>(nitArg ? "SELECT id FROM empresas WHERE nit = $1" : "SELECT id FROM empresas ORDER BY id LIMIT 1", nitArg ? [nitArg] : []);
    if (!owner.rows[0]) throw new Error("No existe la empresa indicada");
    const empresaId = owner.rows[0].id;
    await client.query("INSERT INTO vehiculos (empresa_id, placa) SELECT DISTINCT $2::int, x.placa FROM jsonb_to_recordset($1::jsonb) AS x(placa text) WHERE x.placa ~ '^[A-Z0-9]{4,8}$' ON CONFLICT DO NOTHING", [data, empresaId]);
    const derechos = await client.query(
      `WITH f AS (${FILAS}) INSERT INTO derechos_peticion (codigo, fecha_envio_inicial)
       SELECT DISTINCT derecho, ${bogota('"envioInicial"')} FROM f ON CONFLICT (codigo) DO NOTHING`,
      [data],
    );
    const comparendos = await client.query(
      `WITH f AS (${FILAS}) INSERT INTO comparendos (numero, placa, secretaria, codigo_infraccion, descripcion_infraccion,
         fecha_infraccion, fecha_notificacion, infractor, derecho_id, empresa_id)
       SELECT DISTINCT ON (f.numero) f.numero, f.placa, f.secretaria, f.codigo, replace(f.descripcion, '. además', '. Además'), ${bogota('f."fechaInfraccion"')},
         -- En el archivo, 2000-01-01 significa que no hay fecha de notificación registrada.
         NULLIF(left(f."fechaNotificacion", 10), '2000-01-01')::date, f.infractor, d.id, $2
       FROM f JOIN derechos_peticion d ON d.codigo = f.derecho ORDER BY f.numero ON CONFLICT (empresa_id, numero) DO NOTHING`,
      [data, empresaId],
    );
    const envios = await client.query(
      `WITH f AS (${FILAS}) INSERT INTO envios (comparendo_id, fecha_envio, importacion_id)
       SELECT c.id, (f.envio || ' America/Bogota')::timestamptz, $2 FROM f JOIN comparendos c ON c.numero = f.numero AND c.empresa_id = $3
       ON CONFLICT (comparendo_id, fecha_envio) DO NOTHING`,
      [data, importId, empresaId],
    );
    await client.query("COMMIT");
    const totals = await client.query("SELECT (SELECT count(*) FROM comparendos) AS comparendos, (SELECT count(*) FROM derechos_peticion) AS derechos, (SELECT count(*) FROM envios) AS envios");
    console.log(`nuevos: ${derechos.rowCount} derechos, ${comparendos.rowCount} comparendos, ${envios.rowCount} envíos`);
    console.log("en la base:", totals.rows[0]);
  } catch (error) {
    await client.query("ROLLBACK");
    throw error;
  } finally {
    await client.end();
  }
}

main().catch(error => {
  console.error((error as Error).message);
  process.exit(1);
});
