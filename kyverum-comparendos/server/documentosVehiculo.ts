/**
 * Verificación de los documentos de un vehículo de la empresa (seguro obligatorio y revisión técnico-mecánica) en el
 * servicio de consultas de la casa. Se consulta por placa con el NIT de la empresa: nunca con datos de personas.
 */
import { VIN } from "@shared/activos";
import fs from "node:fs";
import path from "node:path";

export type DatosVehiculo = { organismo: string | null; departamento: string | null; ciudad: string | null; servicio: string | null; clase: string | null; modelo: number | null; cilindraje: number | null; marca: string | null; linea: string | null; vin: string | null };
export type DocumentosVehiculo = { resultado: "ok" | "otro_propietario" | "sin_datos"; soat: string | null; rtm: string | null; vehiculo?: DatosVehiculo };
export class ServicioOcupado extends Error { constructor(public esperaMs: number, message: string) { super(message); } }

export const verificacionConfigurada = () => Boolean(process.env.RUNT_URL && process.env.RUNT_KEY);
const dia = (value: unknown): string | null => (typeof value === "string" && /^\d{4}-\d{2}-\d{2}/.test(value) ? value.slice(0, 10) : null);
const mayor = (fechas: (string | null)[]) => fechas.filter((value): value is string => value !== null).sort().at(-1) ?? null;

type Organismo = { nombre: string; ciudad: string; departamento: string };
let organismos: Map<string, Organismo> | null = null;
const clave = (texto: string) => texto.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toUpperCase().replace(/[^A-Z0-9]/g, "");
/** El organismo de tránsito de matrícula, por su nombre exacto en el catálogo del RUNT: de ahí sale el departamento. */
function organismoPorNombre(nombre: string): Organismo | null {
  if (!organismos) {
    const archivo = ["assets/organismos-runt-1046.json", "../server/assets/organismos-runt-1046.json"].map(item => path.resolve(import.meta.dirname, item)).find(item => fs.existsSync(item));
    const lista = archivo ? (JSON.parse(fs.readFileSync(archivo, "utf8")) as Organismo[]) : [];
    organismos = new Map(lista.map(item => [clave(item.nombre), item]));
  }
  return organismos.get(clave(nombre)) ?? null;
}
const texto = (value: unknown) => (typeof value === "string" && value.trim() ? value.trim() : null);
const entero = (value: unknown, min: number, max: number) => { const n = Number(value); return Number.isInteger(n) && n >= min && n <= max ? n : null; };
/** El VIN solo se toma si tiene la forma válida (17 caracteres, sin I, O ni Q); si no, queda sin dato. */
const vinValido = (value: unknown) => { const v = texto(value)?.toUpperCase().replace(/[\s-]/g, "") ?? null; return v && VIN.test(v) ? v : null; };
/** Los datos del vehículo que definen su impuesto, y su marca, línea y VIN. No toma nada del propietario. */
export function datosDelVehiculo(vehiculo: unknown): DatosVehiculo | undefined {
  if (!vehiculo || typeof vehiculo !== "object") return undefined;
  const v = vehiculo as Record<string, unknown>;
  const organismo = texto(v.organismoTransito);
  const catalogo = organismo ? organismoPorNombre(organismo) : null;
  return {
    organismo, departamento: catalogo?.departamento ?? null, ciudad: catalogo?.ciudad ?? null,
    servicio: texto(v.tipoServicio), clase: texto(v.clase), modelo: entero(v.modelo, 1900, 2100), cilindraje: entero(v.cilindraje, 0, 100000),
    marca: texto(v.marca)?.slice(0, 40) ?? null, linea: texto(v.linea)?.slice(0, 60) ?? null, vin: vinValido(v.vin),
  };
}

/** La póliza que vence más tarde, sin contar las anuladas. */
export function vencimientoSoat(polizas: unknown): string | null {
  if (!Array.isArray(polizas)) return null;
  return mayor(polizas.filter(item => item && typeof item === "object" && !/ANULAD|CANCELAD|REVOCAD/i.test(String((item as Record<string, unknown>).estadoSoat ?? "")))
    .map(item => dia((item as Record<string, unknown>).fechaVencimSoat)));
}
/** La revisión que vence más tarde: se toma cualquier fecha de vigencia o vencimiento que traiga cada registro. */
export function vencimientoRtm(revisiones: unknown): string | null {
  if (!Array.isArray(revisiones)) return null;
  return mayor(revisiones.flatMap(item => (item && typeof item === "object" ? Object.entries(item as Record<string, unknown>).filter(([key]) => /venc|vigen/i.test(key) && !/inici|expedi/i.test(key)).map(([, value]) => dia(value)) : [])));
}

/** Por placa y documento del propietario: NIT («N», el de la flota) o el de una persona («C» cédula, «E» extranjería…). */
export async function consultarDocumentos(placa: string, documento: string, tipoDocumento = "N"): Promise<DocumentosVehiculo> {
  if (!verificacionConfigurada()) throw new Error("La verificación de documentos no está configurada.");
  const response = await fetch(`${process.env.RUNT_URL}/v1/vehiculos:consultar`, {
    method: "POST",
    headers: { Authorization: `Bearer ${process.env.RUNT_KEY}`, "Content-Type": "application/json" },
    body: JSON.stringify({ placa, documento, tipoDocumento }),
    signal: AbortSignal.timeout(90_000),
  });
  if (response.status === 429 || response.status >= 500) throw new ServicioOcupado(Number(response.headers.get("retry-after") ?? 60) * 1000, `el servicio respondió ${response.status}`);
  if (!response.ok) throw new Error(`el servicio respondió ${response.status}`);
  const body = (await response.json()) as { ok?: boolean; message?: string; data?: { soat?: unknown; rtm?: unknown; vehiculo?: unknown } };
  if (!body.ok) return { resultado: /propietarios activos/i.test(body.message ?? "") ? "otro_propietario" : "sin_datos", soat: null, rtm: null };
  return { resultado: "ok", soat: vencimientoSoat(body.data?.soat), rtm: vencimientoRtm(body.data?.rtm), vehiculo: datosDelVehiculo(body.data?.vehiculo) };
}
