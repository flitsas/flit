/**
 * Ronda nocturna de la sede electrónica para cada empresa que guardó su cuenta: trae el estado de las solicitudes en
 * curso, prepara (valida sin radicar) el lote de comparendos con descuento que tienen conductor, termina de radicar lo
 * que una persona ya confirmó y quedó en cola, y completa el lugar de las infracciones. Nada se radica sin confirmación.
 * Uso: DATABASE_URL=... node dist/radicacion-sede.js
 */
import { closeDb, db } from "../server/db";
import { rondaNocturna } from "../server/sede/automatica";

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const { rows } = await db().query<{ id: number; nombre: string }>("SELECT e.id, e.nombre FROM sede_credenciales c JOIN empresas e ON e.id = c.empresa_id WHERE e.activa ORDER BY e.id");
  let fallas = 0;
  for (const empresa of rows) {
    try {
      const r = await rondaNocturna(empresa.id);
      console.log(`[sede] empresa ${empresa.id}: estados ${r.estados.actualizadas}/${r.estados.solicitudes}; preparados ${r.preparacion.listos} listos, ${r.preparacion.rechazados} rechazados, ${r.preparacion.sinConductor} sin conductor; cola ${r.cola.radicados} radicados, ${r.cola.errores} con error; lugares ${r.lugares.guardados}/${r.lugares.consultados}`);
    } catch (error) {
      fallas += 1;
      console.warn(`[sede] empresa ${empresa.id}: ${(error as Error).message.slice(0, 200)}`);
    }
  }
  if (rows.length === 0) console.log("[sede] ninguna empresa ha guardado su cuenta de la sede");
  return fallas;
}

main().then(async fallas => { await closeDb(); process.exit(fallas > 0 ? 1 : 0); }).catch(async error => { console.error(error); await closeDb(); process.exit(1); });
