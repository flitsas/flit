/**
 * Aplica en orden las migraciones de `migrations/` que falten. Cada una va en su propia transacción.
 * Uso: DATABASE_URL=... node dist/migrar.js [carpeta]
 */
import fs from "node:fs";
import path from "node:path";
import pg from "pg";

async function main() {
  const connectionString = process.env.DATABASE_URL;
  if (!connectionString) throw new Error("Falta DATABASE_URL");
  const folder = path.resolve(process.argv[2] ?? "migrations");
  const files = fs.readdirSync(folder).filter(file => /^\d{4}_.+\.sql$/.test(file)).sort();
  const client = new pg.Client({ connectionString });
  await client.connect();
  try {
    await client.query("SELECT pg_advisory_lock(7301000)");
    await client.query("CREATE TABLE IF NOT EXISTS schema_migrations (name text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())");
    const { rows } = await client.query<{ name: string }>("SELECT name FROM schema_migrations");
    const applied = new Set(rows.map(row => row.name));
    for (const file of files) {
      if (applied.has(file)) continue;
      await client.query("BEGIN");
      try {
        await client.query(fs.readFileSync(path.join(folder, file), "utf8"));
        await client.query("INSERT INTO schema_migrations (name) VALUES ($1)", [file]);
        await client.query("COMMIT");
        console.log(`aplicada ${file}`);
      } catch (error) {
        await client.query("ROLLBACK");
        throw new Error(`falló ${file}: ${(error as Error).message}`);
      }
    }
    console.log(`migraciones al día (${files.length})`);
  } finally {
    await client.end();
  }
}

main().catch(error => {
  console.error((error as Error).message);
  process.exit(1);
});
