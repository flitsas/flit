/**
 * Actualiza el registro de ubicaciones autorizadas y vuelve a calcular los argumentos de los documentos generados
 * que aún no se han enviado.
 * Uso: DATABASE_URL=... node dist/cargar-camaras.js [archivo.json]
 */
import fs from "node:fs";
import pg from "pg";
import { deFuente } from "../shared/autorizacionFuente";
import { guardarRegistro } from "../server/camaras";
import { closeDb } from "../server/db";
import { actualizarArgumentos } from "../server/peticiones";

const ORIGEN = process.env.CAMARAS_URL ?? "https://fotodeteccion.ansv.gov.co/data/sast.json";

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const archivo = process.argv[2];
  let texto: string;
  if (archivo) texto = fs.readFileSync(archivo, "utf8");
  else {
    const response = await fetch(ORIGEN, { headers: { Accept: "application/json" }, signal: AbortSignal.timeout(120_000) });
    if (!response.ok) throw new Error(`el registro respondió ${response.status}`);
    texto = await response.text();
  }
  const { corte, ubicaciones } = deFuente(JSON.parse(texto));
  const client = new pg.Client({ connectionString: process.env.DATABASE_URL });
  await client.connect();
  try {
    const { antes, ahora } = await guardarRegistro(client, ubicaciones, corte);
    console.log(`registro actualizado: ${ahora} ubicaciones (había ${antes}), corte ${corte ? corte.toISOString() : "sin fecha"}`);
  } finally { await client.end(); }
  const cambio = await actualizarArgumentos();
  console.log(`documentos sin enviar actualizados: ${cambio.documentos}, comparendos: ${cambio.comparendos}, retirados: ${cambio.retirados}, anulados: ${cambio.anulados}`);
}

main().then(() => closeDb()).catch(async error => { console.error((error as Error).message); await closeDb().catch(() => undefined); process.exit(1); });
