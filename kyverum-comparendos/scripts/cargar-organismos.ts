/**
 * Carga al directorio de autoridades el catálogo de organismos de tránsito del registro nacional (nombre por código)
 * y, si se indica, los correos propios de cada oficina de tránsito hallados en sus páginas oficiales.
 * Uso: DATABASE_URL=... node dist/cargar-organismos.js <catalogo.json> [correos.json]
 * No pisa lo que ya esté escrito a mano: completa el sitio, la ventanilla y el nombre oficial solo si están vacíos.
 */
import fs from "node:fs";
import { USOS } from "../server/autoridades";
import { closeDb, db } from "../server/db";

type Organismo = { id: string; nombre: string };
type Hallazgo = { codigo: string; entidad?: string; sitio?: string; ventanilla?: string; correos?: { correo?: string; uso?: string; fuente?: string }[] };
const CORREO = /^[a-z0-9._%+-]+@[a-z0-9-]+(\.[a-z0-9-]+)+$/;
const enlace = (value: unknown) => (typeof value === "string" && /^https?:\/\/[^\s]+$/i.test(value.trim()) ? value.trim().slice(0, 300) : "");

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const [catalogo, correos] = process.argv.slice(2);
  if (!catalogo) throw new Error("Indica el archivo del catálogo de organismos.");
  const organismos = JSON.parse(fs.readFileSync(catalogo, "utf8")) as Organismo[];
  const validos = organismos.filter(item => /^\d{8}$/.test(item.id) && item.nombre);
  if (validos.length < 100) throw new Error(`El catálogo trae ${validos.length} organismos: parece incompleto.`);
  const nombrados = await db().query(
    "UPDATE autoridades a SET nombre_runt = x.nombre FROM jsonb_to_recordset($1::jsonb) AS x(id text, nombre text) WHERE a.codigo_runt = x.id AND a.nombre_runt IS DISTINCT FROM x.nombre",
    [JSON.stringify(validos.map(item => ({ id: item.id, nombre: item.nombre.slice(0, 200) })))],
  );
  const fuera = await db().query<{ n: string }>("SELECT count(*) AS n FROM autoridades WHERE codigo_runt IS NOT NULL AND NOT (codigo_runt = ANY($1::text[]))", [validos.map(item => item.id)]);
  console.log(`catálogo: ${validos.length} organismos; nombres puestos a ${nombrados.rowCount} autoridades; ${fuera.rows[0].n} autoridades con código que no figura en el catálogo`);
  if (!correos) return;

  const hallazgos = JSON.parse(fs.readFileSync(correos, "utf8")) as Hallazgo[];
  let conCorreos = 0, total = 0, sinAutoridad = 0;
  for (const h of hallazgos) {
    if (!/^\d{8}$/.test(h.codigo ?? "")) continue;
    const vistos = new Set<string>();
    const lista = (h.correos ?? []).map(item => ({ correo: String(item.correo ?? "").trim().toLowerCase(), uso: (USOS as readonly string[]).includes(item.uso ?? "") ? item.uso! : "general_transito", fuente: enlace(item.fuente) }))
      // Solo entra un correo bien formado y con la página oficial donde se vio.
      .filter(item => CORREO.test(item.correo) && item.fuente && !vistos.has(item.correo) && vistos.add(item.correo)).slice(0, 10);
    const done = await db().query(
      `UPDATE autoridades SET correos_transito = CASE WHEN $2::jsonb <> '[]'::jsonb THEN $2::jsonb ELSE correos_transito END, sitio_web = CASE WHEN sitio_web = '' THEN $3 ELSE sitio_web END, ventanilla_url = CASE WHEN ventanilla_url = '' THEN $4 ELSE ventanilla_url END,
         nombre_oficial = CASE WHEN nombre_oficial = '' THEN $5 ELSE nombre_oficial END, updated_at = now()
       WHERE codigo_runt = $1 AND ($2::jsonb <> '[]'::jsonb OR $3 <> '' OR $4 <> '')`,
      [h.codigo, JSON.stringify(lista), enlace(h.sitio), enlace(h.ventanilla), String(h.entidad ?? "").trim().slice(0, 200)],
    );
    if (!done.rowCount) { if (lista.length) sinAutoridad += 1; continue; }
    if (lista.length) { conCorreos += 1; total += lista.length; }
  }
  console.log(`correos de tránsito: ${total} correos en ${conCorreos} autoridades; ${sinAutoridad} hallazgos sin autoridad en el directorio`);
}

main().then(() => closeDb()).catch(async error => { console.error((error as Error).message); await closeDb().catch(() => undefined); process.exit(1); });
