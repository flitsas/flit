/**
 * Consulta por tandas el impuesto vehicular de la flota en los portales que ya tienen conector (hoy Antioquia, Bogotá,
 * Bolívar, Cesar, Córdoba, Cundinamarca, Norte de Santander y Valle del Cauca). Toma los vehículos de servicio particular cuyo departamento de matrícula tiene conector: primero los
 * que nunca se han consultado, después los de consulta más vieja; lo consultado hace menos de `--dias` días no se repite,
 * salvo lo que falló, que se reintenta al día siguiente. Va despacio (algunos portales cuestan un captcha por consulta)
 * y se detiene si fallan cinco vehículos seguidos.
 * Uso: DATABASE_URL=... node dist/consultar-impuestos.js [--lote 300] [--pausa 4] [--dias 7]
 */
import { closeDb, db } from "../server/db";
import { ConsultaNoDisponible, consultarImpuesto } from "../server/impuestos/consultar";
import { tieneConector } from "../server/impuestos/portales";

const arg = (name: string, fallback: number) => { const index = process.argv.indexOf(`--${name}`); const value = index >= 0 ? Number(process.argv[index + 1]) : NaN; return Number.isFinite(value) && value > 0 ? value : fallback; };

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const lote = Math.min(arg("lote", 300), 3000), pausa = Math.max(arg("pausa", 4), 1) * 1000, dias = Math.min(arg("dias", 7), 90);
  const { rows } = await db().query<{ empresa: number; placa: string; departamento: string }>(
    `SELECT v.empresa_id AS empresa, v.placa, v.departamento_matricula AS departamento
     FROM vehiculos v JOIN empresas e ON e.id = v.empresa_id
     WHERE e.activa AND v.departamento_matricula IS NOT NULL AND coalesce(v.servicio, '') !~* 'p[uú]blic'
       AND (v.impuesto_at IS NULL OR v.impuesto_at < now() - make_interval(days => $1)
            OR (v.impuesto_resultado = 'error'))
     ORDER BY v.impuesto_at NULLS FIRST, v.id`,
    [dias],
  );
  const pendientes = rows.filter(row => tieneConector(row.departamento)).slice(0, lote);
  const cuenta = { con_vigencias: 0, con_deuda: 0, sin_registro: 0, errores: 0 };
  const porDepartamento = new Map<string, number>();
  let seguidos = 0;
  for (const row of pendientes) {
    try {
      const r = await consultarImpuesto(row.empresa, row.placa, null);
      if (r.resultado === "sin_registro") cuenta.sin_registro += 1; else cuenta.con_vigencias += 1;
      if (r.debe > 0) cuenta.con_deuda += 1;
      porDepartamento.set(row.departamento, (porDepartamento.get(row.departamento) ?? 0) + 1);
      seguidos = 0;
    } catch (error) {
      // Una falta de configuración no es culpa del portal: se informa y se sigue con los demás departamentos.
      if (error instanceof ConsultaNoDisponible && error.motivo === "precondicion") { console.warn(`${row.placa}: ${error.message}`); continue; }
      cuenta.errores += 1; seguidos += 1;
      console.warn(`${row.placa} (${row.departamento}): ${(error as Error).message}`);
      if (seguidos >= 5) { console.log("se detiene: cinco vehículos seguidos fallaron"); break; }
    }
    await new Promise(resolve => setTimeout(resolve, pausa));
  }
  const deptos = [...porDepartamento].map(([d, n]) => `${d} ${n}`).join(", ") || "ninguno";
  console.log(`vehículos por consultar: ${pendientes.length}; con vigencias: ${cuenta.con_vigencias} (con deuda: ${cuenta.con_deuda}); sin registro en el portal: ${cuenta.sin_registro}; errores: ${cuenta.errores}; por departamento: ${deptos}`);
}

main().then(() => closeDb()).catch(async error => { console.error((error as Error).message); await closeDb().catch(() => undefined); process.exit(1); });
