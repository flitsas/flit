/**
 * Verifica por tandas los documentos de los vehículos de cada empresa: primero los que nunca se han verificado, luego
 * los verificados sin departamento de matrícula (se verificaron antes de que se guardara) y después los que llevan más
 * tiempo sin verificarse. El turno se reparte entre las empresas activas para que ninguna espere a que termine otra.
 * Se detiene sola al cumplir `--horas`, antes del tope del servicio, y lo que falte sigue en la próxima ventana. Va despacio; si el servicio falla o pide esperar, espera y
 * reintenta ese vehículo, y solo se detiene si fallan cinco vehículos seguidos. Lo que
 * queda «sin datos» tras los reintentos se vuelve a probar la noche siguiente.
 * Uso: DATABASE_URL=... RUNT_URL=... RUNT_KEY=... node dist/verificar-documentos.js [--lote 400] [--pausa 6] [--horas 5.5]
 */
import { ServicioOcupado, consultarDocumentos, verificacionConfigurada } from "../server/documentosVehiculo";
import { closeDb, db } from "../server/db";

const arg = (name: string, fallback: number) => { const index = process.argv.indexOf(`--${name}`); const value = index >= 0 ? Number(process.argv[index + 1]) : NaN; return Number.isFinite(value) && value > 0 ? value : fallback; };

/**
 * Un error del servicio o un «espera» se reintentan hasta tres veces, esperando cada vez más (lo que pida el servicio,
 * entre 15 segundos y 2 minutos). Si sigue fallando, el error sube y ese vehículo queda para la próxima noche.
 */
async function conEspera<T>(trabajo: () => Promise<T>): Promise<T> {
  for (let intento = 1; ; intento += 1) {
    try { return await trabajo(); } catch (error) {
      if (!(error instanceof ServicioOcupado) || intento >= 4) throw error;
      const espera = Math.min(Math.max(error.esperaMs, 15_000) * intento, 120_000);
      await new Promise(resolve => setTimeout(resolve, espera));
    }
  }
}

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  if (!verificacionConfigurada()) { console.log("verificación sin configurar: no se consulta nada"); return; }
  const lote = Math.min(arg("lote", 400), 5000), pausa = Math.max(arg("pausa", 6), 2) * 1000, hasta = Date.now() + Math.min(arg("horas", 5.5), 23) * 3_600_000;
  // Se reparte el lote entre las empresas activas (turnos alternados); lo verificado hace menos de siete días no se repite,
  // salvo lo que quedó sin datos o sin departamento de matrícula.
  const { rows } = await db().query<{ id: number; placa: string; nit: string }>(
    `SELECT id, placa, nit FROM (
       SELECT x.*, row_number() OVER (PARTITION BY x.empresa_id, x.prioridad ORDER BY x.documentos_verificado_at NULLS FIRST, x.vence NULLS LAST, x.id) AS turno
       FROM (
         SELECT v.id, v.placa, e.nit, v.empresa_id, v.documentos_verificado_at, least(v.soat_vence, v.rtm_vence) AS vence,
                CASE WHEN v.documentos_verificado_at IS NULL THEN 0 WHEN v.documentos_resultado = 'ok' AND v.departamento_matricula IS NULL THEN 1 ELSE 2 END AS prioridad
         FROM vehiculos v JOIN empresas e ON e.id = v.empresa_id
         WHERE e.activa AND (v.documentos_verificado_at IS NULL OR v.documentos_verificado_at < now() - interval '7 days'
                OR (v.documentos_resultado = 'sin_datos' AND v.documentos_verificado_at < now() - interval '20 hours')
                OR (v.documentos_resultado = 'ok' AND v.departamento_matricula IS NULL))
       ) x
     ) y ORDER BY prioridad, turno, id LIMIT $1`,
    [lote],
  );
  const cuenta = { ok: 0, otro_propietario: 0, sin_datos: 0, errores: 0 };
  let seguidos = 0, hechos = 0;
  for (const row of rows) {
    if (Date.now() > hasta) { console.log(`se detiene por horario: quedan ${rows.length - hechos} de esta tanda para la próxima ventana`); break; }
    hechos += 1;
    try {
      // «Sin datos» suele ser un tropiezo pasajero de la consulta: se reintenta dos veces antes de darlo por bueno.
      let d = await conEspera(() => consultarDocumentos(row.placa, row.nit));
      for (let intento = 0; intento < 2 && d.resultado === "sin_datos"; intento += 1) {
        await new Promise(resolve => setTimeout(resolve, pausa));
        d = await conEspera(() => consultarDocumentos(row.placa, row.nit));
      }
      // Un «sin datos» no borra lo que ya se sabía; una fecha verificada reemplaza la que hubiera cargado la empresa.
      // Marca, línea y VIN del registro solo llenan lo vacío: lo que la empresa cargó a mano se respeta.
      await db().query(
        `UPDATE vehiculos SET documentos_verificado_at = now(), documentos_resultado = $2,
           soat_vence = coalesce($3::date, soat_vence), rtm_vence = coalesce($4::date, rtm_vence),
           documentos_origen = CASE WHEN $3::date IS NOT NULL OR $4::date IS NOT NULL THEN 'plataforma' ELSE documentos_origen END,
           documentos_at = CASE WHEN $3::date IS NOT NULL OR $4::date IS NOT NULL THEN now() ELSE documentos_at END,
           organismo_matricula = coalesce($5, organismo_matricula), departamento_matricula = coalesce($6, departamento_matricula), ciudad_matricula = coalesce($7, ciudad_matricula),
           servicio = coalesce($8, servicio), clase = coalesce($9, clase), modelo = coalesce($10, modelo), cilindraje = coalesce($11, cilindraje),
           marca = coalesce(marca, $12), linea = coalesce(linea, $13), vin = coalesce(vin, $14)
         WHERE id = $1`,
        [row.id, d.resultado, d.soat, d.rtm, d.vehiculo?.organismo ?? null, d.vehiculo?.departamento ?? null, d.vehiculo?.ciudad ?? null, d.vehiculo?.servicio ?? null, d.vehiculo?.clase ?? null, d.vehiculo?.modelo ?? null, d.vehiculo?.cilindraje ?? null, d.vehiculo?.marca ?? null, d.vehiculo?.linea ?? null, d.vehiculo?.vin ?? null],
      );
      cuenta[d.resultado] += 1; seguidos = 0;
    } catch (error) {
      cuenta.errores += 1; seguidos += 1;
      console.warn(`${row.placa}: no se pudo verificar (${(error as Error).message})`);
      if (seguidos >= 5) { console.log(`se detiene: cinco vehículos seguidos fallaron; el último, ${(error as Error).message}`); break; }
    }
    await new Promise(resolve => setTimeout(resolve, pausa));
  }
  console.log(`vehículos por verificar en esta tanda: ${rows.length}; verificados: ${cuenta.ok}; a nombre de otro propietario: ${cuenta.otro_propietario}; sin datos: ${cuenta.sin_datos}; errores: ${cuenta.errores}`);
}

main().then(() => closeDb()).catch(async error => { console.error((error as Error).message); await closeDb().catch(() => undefined); process.exit(1); });
