/**
 * Envía el resumen diario por correo: una vez al día por empresa, a las cuentas que lo tienen activado (las de la
 * empresa y las de la plataforma), y solo si hay algo por atender.
 * Uso: DATABASE_URL=... SMTP_HOST=... SMTP_USER=... SMTP_PASS=... node dist/enviar-resumen.js
 */
import { cerrarCorreo, correoConfigurado, enviar, resumen } from "../server/correo";
import { closeDb, db } from "../server/db";
import { tareasDe } from "../server/tareas";

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  if (!correoConfigurado()) { console.log("correo sin configurar: no se envía nada"); return; }
  const { rows: empresas } = await db().query<{ id: number; nombre: string }>("SELECT id, nombre FROM empresas WHERE activa ORDER BY id");
  for (const empresa of empresas) {
    const tareas = await tareasDe(empresa.id, true);
    const { rows: cuentas } = await db().query<{ email: string }>("SELECT email FROM users WHERE active AND alertas AND (empresa_id = $1 OR empresa_id IS NULL) ORDER BY id", [empresa.id]);
    if (tareas.length === 0 || cuentas.length === 0) { console.log(`empresa ${empresa.id}: sin envío (${tareas.length} tareas, ${cuentas.length} cuentas)`); continue; }
    // La marca del día se pone antes de enviar: si el proceso se repite, no se manda dos veces.
    const marca = await db().query(
      "INSERT INTO resumenes_enviados (empresa_id, dia, destinatarios, tareas) VALUES ($1, (now() AT TIME ZONE 'America/Bogota')::date, 0, $2) ON CONFLICT DO NOTHING",
      [empresa.id, tareas.length],
    );
    if (!marca.rowCount) { console.log(`empresa ${empresa.id}: ya se envió hoy`); continue; }
    const mensaje = resumen(empresa, tareas);
    let enviados = 0;
    for (const cuenta of cuentas) {
      try { await enviar(cuenta.email, mensaje); enviados += 1; } catch (error) { console.warn(`empresa ${empresa.id}: un correo no salió (${(error as { code?: string }).code ?? (error as Error).name})`); }
      await new Promise(resolve => setTimeout(resolve, 1500));
    }
    // Si no salió ninguno, se quita la marca del día para poder reintentar.
    if (enviados === 0) await db().query("DELETE FROM resumenes_enviados WHERE empresa_id = $1 AND dia = (now() AT TIME ZONE 'America/Bogota')::date", [empresa.id]);
    else await db().query("UPDATE resumenes_enviados SET destinatarios = $2 WHERE empresa_id = $1 AND dia = (now() AT TIME ZONE 'America/Bogota')::date", [empresa.id, enviados]);
    console.log(`empresa ${empresa.id}: ${enviados} de ${cuentas.length} correos, ${tareas.length} tareas`);
  }
}

// Al terminar se cierra todo y se sale: una conexión de correo a medio cerrar no debe dejar el proceso vivo.
main().then(async () => { cerrarCorreo(); await closeDb(); process.exit(0); }).catch(async error => { console.error((error as Error).message); cerrarCorreo(); await closeDb().catch(() => undefined); process.exit(1); });
