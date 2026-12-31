/**
 * Verifica por NIT el estado de cuenta de cada empresa activa: trae todos sus comparendos pendientes, en
 * cualquier placa, y marca como resueltos los que dejaron de aparecer.
 * Uso: DATABASE_URL=... node dist/consultar-nit.js [NIT]
 */
import pg from "pg";
import { MOTIVO_DE_SALIDA, aplicarPagos, consultarConfirmada, registrarConsulta, seguirPorNit } from "../server/registro";
import { SimitError, consultarNit, senales, valorInfraccion } from "../server/simit";
import { closeDb } from "../server/db";
import { actualizarArgumentos } from "../server/peticiones";

const fecha = (text: string | null | undefined) => {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})/.exec(text ?? "");
  return match ? `${match[3]}-${match[2]}-${match[1]}` : null;
};

/** Tope de placas que se confirman por empresa en cada pasada; las demás quedan para la siguiente. */
const MAX_CONFIRMACIONES = 60;

async function main() {
  if (!process.env.DATABASE_URL) throw new Error("Falta DATABASE_URL");
  const only = process.argv[2];
  const client = new pg.Client({ connectionString: process.env.DATABASE_URL });
  await client.connect();
  try {
    const lock = await client.query<{ ok: boolean }>("SELECT pg_try_advisory_lock(7301003) AS ok");
    if (!lock.rows[0].ok) throw new Error("Ya hay una verificación por NIT en curso");
    const { rows: empresas } = await client.query<{ id: number; nit: string }>(`SELECT id, nit FROM empresas WHERE activa ${only ? "AND nit = $1" : ""} ORDER BY id`, only ? [only] : []);
    for (const empresa of empresas) {
      try {
        const account = await consultarNit(empresa.nit);
        // Una respuesta sin multas para una empresa que tenía cientos se toma como fallo de la fuente, no como «todo resuelto».
        const before = await client.query<{ n: number }>("SELECT count(*)::int AS n FROM cartera WHERE empresa_id = $1 AND origen = 'nit' AND figura", [empresa.id]);
        if (account.multas.length === 0 && before.rows[0].n > 20) throw new SimitError("respuesta vacía inesperada");
        const rows = account.multas.map(multa => ({
          numero: String(multa.numeroComparendo ?? "").trim(),
          placa: multa.placa ? String(multa.placa).trim().toUpperCase() : null,
          secretaria: multa.organismoTransito?.trim() || null,
          codigo: multa.infracciones?.[0]?.codigoInfraccion ?? null,
          fecha: fecha(multa.fechaComparendo),
          notificacion: fecha(multa.fechaNotificacion),
          estado: multa.estadoComparendo ?? null,
          cartera: multa.estadoCartera ?? null,
          valor: multa.valor ?? null,
          pagar: multa.valorPagar ?? multa.valor ?? null,
          infraccion: valorInfraccion(multa),
          resolucion: multa.numeroResolucion ?? null,
          coactivo: multa.nroCoactivo ?? null,
          electronico: typeof multa.comparendoElectronico === "boolean" ? multa.comparendoElectronico : null,
          fresolucion: fecha(multa.fechaResolucion),
          fcoactivo: fecha(multa.fechaCoactivo),
          descripcion: multa.infracciones?.[0]?.descripcionInfraccion?.trim().slice(0, 600) || null,
        })).filter(row => row.numero);
        await client.query("BEGIN");
        const upsert = await client.query(
          `INSERT INTO cartera (empresa_id, numero, placa, secretaria, codigo_infraccion, fecha_comparendo, fecha_notificacion, estado_comparendo,
             estado_cartera, valor, valor_pagar, valor_infraccion, numero_resolucion, nro_coactivo, origen, electronico, fecha_resolucion, fecha_coactivo, descripcion_infraccion)
           SELECT $1, x.numero, x.placa, x.secretaria, x.codigo, x.fecha::date, CASE WHEN x.notificacion::date > '1950-01-01' THEN x.notificacion::date END, x.estado, x.cartera, x.valor, x.pagar, x.infraccion, x.resolucion, x.coactivo, 'nit', x.electronico, x.fresolucion::date, x.fcoactivo::date, x.descripcion
           FROM jsonb_to_recordset($2::jsonb) AS x(numero text, placa text, secretaria text, codigo text, fecha text, notificacion text, estado text, cartera text,
             valor numeric, pagar numeric, infraccion numeric, resolucion text, coactivo text, electronico boolean, fresolucion text, fcoactivo text, descripcion text)
           ON CONFLICT (empresa_id, numero) DO UPDATE SET placa = COALESCE(EXCLUDED.placa, cartera.placa), secretaria = EXCLUDED.secretaria,
             estado_comparendo = EXCLUDED.estado_comparendo, estado_cartera = EXCLUDED.estado_cartera, valor = EXCLUDED.valor, valor_pagar = EXCLUDED.valor_pagar,
             valor_infraccion = COALESCE(EXCLUDED.valor_infraccion, cartera.valor_infraccion), numero_resolucion = EXCLUDED.numero_resolucion,
             nro_coactivo = EXCLUDED.nro_coactivo, electronico = COALESCE(EXCLUDED.electronico, cartera.electronico), fecha_resolucion = EXCLUDED.fecha_resolucion,
             fecha_coactivo = EXCLUDED.fecha_coactivo, descripcion_infraccion = COALESCE(EXCLUDED.descripcion_infraccion, cartera.descripcion_infraccion), origen = 'nit', figura = true, ultima_vez = now(), dejo_de_figurar_at = NULL`,
          [empresa.id, JSON.stringify(rows)],
        );
        await client.query(
          "UPDATE cartera k SET senales = x.senales, salida = NULL FROM jsonb_to_recordset($2::jsonb) AS x(numero text, senales jsonb) WHERE k.empresa_id = $1 AND k.numero = x.numero",
          [empresa.id, JSON.stringify(account.multas.map(multa => ({ numero: String(multa.numeroComparendo ?? "").trim(), senales: senales(multa) })).filter(item => item.numero))],
        );
        const gone = await client.query(
          `UPDATE cartera SET figura = false, dejo_de_figurar_at = now(), salida = ${MOTIVO_DE_SALIDA} WHERE empresa_id = $1 AND origen = 'nit' AND figura AND NOT (numero = ANY($2))`,
          [empresa.id, rows.map(row => row.numero)],
        );
        // Las placas que aparecen a nombre de la empresa entran a su flota.
        const fleet = await client.query(
          "INSERT INTO vehiculos (empresa_id, placa, origen, consultada_at) SELECT DISTINCT $1::int, p, 'nit', now() FROM unnest($2::text[]) AS p WHERE p ~ '^[A-Z0-9]{4,8}$' ON CONFLICT (empresa_id, placa) DO UPDATE SET consultada_at = now()",
          [empresa.id, rows.map(row => row.placa).filter(Boolean)],
        );
        await client.query("UPDATE empresas SET consultada_at = now() WHERE id = $1", [empresa.id]);
        // Cursos pedagógicos reportados: un curso aplicado a un comparendo es un pago con descuento.
        if (account.cursos?.length) {
          await client.query(
            `INSERT INTO cursos (empresa_id, numero, curso, fecha, estado, ciudad, centro)
             SELECT $1, x.numero, x.curso, x.fecha::date, x.estado, x.ciudad, x.centro
             FROM jsonb_to_recordset($2::jsonb) AS x(numero text, curso text, fecha text, estado text, ciudad text, centro text)
             ON CONFLICT (empresa_id, numero, curso) DO UPDATE SET fecha = EXCLUDED.fecha, estado = EXCLUDED.estado, ciudad = EXCLUDED.ciudad, centro = EXCLUDED.centro`,
            [empresa.id, JSON.stringify(account.cursos)],
          );
        }
        const seguimiento = await seguirPorNit(client, empresa.id, account);
        const pagos = await aplicarPagos(client, empresa.id);
        await client.query("COMMIT");
        // Los que ya no aparecen se confirman consultando su placa (dos veces si hace falta) antes de darlos por resueltos.
        let confirmadas = 0;
        for (const placa of seguimiento.ausentes.slice(0, MAX_CONFIRMACIONES)) {
          try {
            const cuenta = await consultarConfirmada(client, placa);
            await client.query("BEGIN");
            await registrarConsulta(client, placa, cuenta, null);
            await client.query("COMMIT");
            confirmadas += 1;
          } catch (error) {
            await client.query("ROLLBACK").catch(() => undefined);
            console.warn(`empresa ${empresa.id}: no se pudo confirmar una placa (${error instanceof SimitError ? error.message : (error as Error).name})`);
            break;
          }
          await new Promise(resolve => setTimeout(resolve, 2000));
        }
        console.log(`empresa ${empresa.id}: ${account.cursos?.length ?? 0} cursos reportados; ${pagos.comparendos} en seguimiento y ${pagos.cartera} de la cartera pasan a pagado`);
        if (seguimiento.actualizados || seguimiento.ausentes.length) console.log(`empresa ${empresa.id}: seguimiento de ${seguimiento.actualizados} comparendos al día; ${confirmadas} de ${seguimiento.ausentes.length} placas confirmadas`);
        console.log(`empresa ${empresa.id}: ${rows.length} comparendos pendientes, ${gone.rowCount} resueltos, ${fleet.rowCount} placas (${upsert.rowCount} filas)`);
      } catch (error) {
        await client.query("ROLLBACK").catch(() => undefined);
        console.warn(`empresa ${empresa.id}: no se pudo verificar (${error instanceof SimitError ? error.message : (error as Error).name})`);
        process.exitCode = 2;
      }
      await new Promise(resolve => setTimeout(resolve, 5000));
    }
  } finally {
    await client.end();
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
