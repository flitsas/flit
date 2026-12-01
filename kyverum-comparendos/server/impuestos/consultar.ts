/**
 * Consulta el impuesto de un vehículo en el portal de su departamento y guarda lo que el portal afirma. Lo usan la
 * pantalla (una placa) y el guion en lote (toda la flota con conector). Resultado guardado en el vehículo:
 *  - portal: el portal respondió y se guardaron sus vigencias;
 *  - sin_registro: el portal no tiene el vehículo con ese NIT (no se inventa «al día»);
 *  - error: la consulta falló; no se toca la fecha de la última consulta buena, para reintentar pronto.
 */
import type { VigenciaPortal } from "@shared/impuestos";
import { audit, db } from "../db";
import { consultarAntioquia, type DatosVehiculo } from "./antioquia";
import { consultarBogota } from "./bogota";
import { consultarBolivar } from "./bolivar";
import { capsolverConfigurado } from "./capsolver";
import { consultarCordoba } from "./cordoba";
import { consultarBoyaca, consultarCauca, consultarCesar, consultarCundinamarca, consultarGuaviare, consultarTolima, proxyColombiaConfigurado } from "./cundinamarca";
import { consultarNorteDeSantander } from "./nortedesantander";
import { consultarArauca, consultarCaqueta, consultarHuilaPrisma, consultarLaGuajira, consultarPutumayo, consultarSantander } from "./prisma";
import { adaptadorDe } from "./portales";
import { consultarValle } from "./valle";

type Vigencia = VigenciaPortal;
/** `documento` es el del propietario: NIT de la flota, o el de una persona con su `tipo` (letra del RUNT; N por defecto). */
type Conector = (placa: string, documento: string, datos: DatosVehiculo, tipo?: string) => Promise<{ vigencias: Vigencia[]; certificadoPdf?: Buffer }>;

/** Conectores implementados y validados en vivo, por departamento (clave del registro de portales). */
export const CONECTORES: Record<string, Conector> = {
  ANTIOQUIA: (placa, documento, datos, tipo) => consultarAntioquia(placa, documento, datos, tipo),
  ARAUCA: (placa, documento, datos) => consultarArauca(placa, documento, datos),
  BOGOTA: (placa, documento, _datos, tipo) => consultarBogota(placa, documento, tipo),
  BOLIVAR: (placa, documento, datos) => consultarBolivar(placa, documento, datos),
  BOYACA: (placa, documento, datos) => consultarBoyaca(placa, documento, datos),
  CAQUETA: (placa, documento, datos) => consultarCaqueta(placa, documento, datos),
  CAUCA: (placa, documento, datos) => consultarCauca(placa, documento, datos),
  CESAR: (placa, documento, datos) => consultarCesar(placa, documento, datos),
  CORDOBA: placa => consultarCordoba(placa),
  CUNDINAMARCA: (placa, documento, datos) => consultarCundinamarca(placa, documento, datos),
  GUAVIARE: (placa, documento, datos) => consultarGuaviare(placa, documento, datos),
  HUILA: (placa, documento, datos) => consultarHuilaPrisma(placa, documento, datos),
  "LA GUAJIRA": (placa, documento, datos) => consultarLaGuajira(placa, documento, datos),
  "NORTE DE SANTANDER": (placa, documento, datos, tipo) => consultarNorteDeSantander(placa, documento, datos, tipo),
  PUTUMAYO: (placa, documento, datos) => consultarPutumayo(placa, documento, datos),
  SANTANDER: (placa, documento, datos) => consultarSantander(placa, documento, datos),
  TOLIMA: (placa, documento, datos) => consultarTolima(placa, documento, datos),
  "VALLE DEL CAUCA": (placa, documento, datos, tipo) => consultarValle(placa, documento, datos, tipo),
};

/** Lo que cada conector necesita configurado antes de salir a la red (se revisa sin tocar el portal). */
export const PRECONDICION: Record<string, () => string | null> = {
  ANTIOQUIA: () => (capsolverConfigurado() ? null : "CAPSOLVER_KEY sin configurar"),
  BOGOTA: () => (capsolverConfigurado() ? null : "CAPSOLVER_KEY sin configurar"),
  BOYACA: () => (proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
  CESAR: () => (proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
  CORDOBA: () => (proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
  CUNDINAMARCA: () => (proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
  TOLIMA: () => (proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
  "VALLE DEL CAUCA": () => (!capsolverConfigurado() ? "CAPSOLVER_KEY sin configurar" : proxyColombiaConfigurado() ? null : "IMPUESTO_PROXY sin configurar"),
};

export class ConsultaNoDisponible extends Error {
  constructor(public motivo: "no_existe" | "publico" | "sin_conector" | "precondicion" | "portal", message: string) { super(message); }
}

export type ResultadoConsulta = { placa: string; departamento: string | null; vigencias: number; debe: number; resultado: "portal" | "sin_registro" };

export async function consultarImpuesto(empresaId: number, placa: string, actorId: number | null): Promise<ResultadoConsulta> {
  const { rows: [vehiculo] } = await db().query<{ departamento: string | null; servicio: string | null; nit: string; modelo: number | null; organismo: string | null; propietario: string }>(
    `SELECT v.departamento_matricula AS departamento, v.servicio, e.nit, v.modelo, v.organismo_matricula AS organismo, e.nombre AS propietario
     FROM vehiculos v JOIN empresas e ON e.id = v.empresa_id WHERE v.empresa_id = $1 AND v.placa = $2`,
    [empresaId, placa],
  );
  if (!vehiculo) throw new ConsultaNoDisponible("no_existe", "Esa placa no está en la flota de la empresa.");
  if (/públic|public/i.test(vehiculo.servicio ?? "")) throw new ConsultaNoDisponible("publico", "Un vehículo de servicio público no es sujeto del impuesto departamental.");
  const adaptador = adaptadorDe(vehiculo.departamento);
  const conector = adaptador ? CONECTORES[adaptador.departamento] : undefined;
  // Los mensajes son para la empresa: no dicen cómo ni dónde se obtiene el dato. El motivo técnico va al registro.
  if (!adaptador || !conector) throw new ConsultaNoDisponible("sin_conector", "Para este departamento, carga el estado de cuenta desde un archivo.");
  const falta = PRECONDICION[adaptador.departamento]?.();
  if (falta) { console.warn(`impuesto ${placa}: ${falta}`); throw new ConsultaNoDisponible("precondicion", "La actualización del impuesto de este departamento no está disponible en este momento."); }
  let vigencias: Vigencia[];
  try {
    vigencias = (await conector(placa, vehiculo.nit, { modelo: vehiculo.modelo, organismo: vehiculo.organismo, propietario: vehiculo.propietario })).vigencias;
  } catch (error) {
    await db().query("UPDATE vehiculos SET impuesto_resultado = 'error' WHERE empresa_id = $1 AND placa = $2", [empresaId, placa]);
    console.warn(`impuesto ${placa} (${vehiculo.departamento}): ${(error as Error).message}`);
    throw new ConsultaNoDisponible("portal", "No fue posible actualizar el impuesto de esta placa en este momento. Intenta de nuevo más tarde.");
  }
  // Un portal que ya había dado vigencias de esta placa y ahora no la reconoce no es «sin registro»: es un intento
  // fallido (pasó con Bogotá). Se trata como error para reintentar pronto y no dejar un dato viejo como si fuera de hoy.
  if (vigencias.length === 0) {
    const { rowCount } = await db().query("SELECT 1 FROM impuestos WHERE empresa_id = $1 AND placa = $2 AND fuente = 'portal' LIMIT 1", [empresaId, placa]);
    if (rowCount) {
      await db().query("UPDATE vehiculos SET impuesto_resultado = 'error' WHERE empresa_id = $1 AND placa = $2", [empresaId, placa]);
      console.warn(`impuesto ${placa} (${vehiculo.departamento}): el portal no devolvió vigencias de una placa que antes sí tenía`);
      throw new ConsultaNoDisponible("portal", "No fue posible actualizar el impuesto de esta placa en este momento. Intenta de nuevo más tarde.");
    }
  }
  if (vigencias.length > 0) {
    await db().query(
      `INSERT INTO impuestos (empresa_id, placa, vigencia, departamento, valor, estado, vence, fecha_pago, valor_pagado, avaluo, formulario, proceso, fuente)
       SELECT $1, $2, x.vigencia, $3, x.valor, x.estado, x.vence::date, x."fechaPago"::date, x."valorPagado", x.avaluo, x.formulario, x.proceso, 'portal'
       FROM jsonb_to_recordset($4::jsonb) AS x(vigencia int, valor numeric, estado text, vence text, "fechaPago" text, "valorPagado" numeric, avaluo numeric, formulario text, proceso text)
       ON CONFLICT (empresa_id, placa, vigencia) DO UPDATE SET valor = excluded.valor, estado = excluded.estado, vence = excluded.vence, departamento = excluded.departamento,
         fecha_pago = coalesce(excluded.fecha_pago, impuestos.fecha_pago), valor_pagado = coalesce(excluded.valor_pagado, impuestos.valor_pagado), avaluo = coalesce(excluded.avaluo, impuestos.avaluo),
         formulario = coalesce(excluded.formulario, impuestos.formulario), proceso = excluded.proceso, fuente = 'portal', consultado_at = now()`,
      [empresaId, placa, vehiculo.departamento, JSON.stringify(vigencias)],
    );
  }
  const resultado = vigencias.length > 0 ? "portal" : "sin_registro";
  await db().query("UPDATE vehiculos SET impuesto_at = now(), impuesto_resultado = $3 WHERE empresa_id = $1 AND placa = $2", [empresaId, placa, resultado]);
  const salida: ResultadoConsulta = { placa, departamento: vehiculo.departamento, vigencias: vigencias.length, debe: vigencias.filter(v => v.estado !== "al_dia").length, resultado };
  await audit({ actorId, action: "impuestos.consulted", detail: { empresa: empresaId, ...salida } });
  return salida;
}
