import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { SALIDA } from "./entorno";

/** Un comparendo inventado; sin `valor`, el proveedor no lo informa. */
export interface Multa {
  numero?: string;
  valor?: number;
}
type Multas = Multa[] | "caido" | "sin_lista";

/** Lo que responden los proveedores de prueba para una placa. Ver `proveedores.mjs`. */
export interface Vehiculo {
  runt?: "caido" | "no_existe";
  clase?: string;
  organismo?: string;
  cilindraje?: number | string;
  modelo?: number;
  vin?: string;
  /** Sin él, el RUNT no informa la vigencia. */
  soat?: "vencido" | "vigente" | "sin_estado";
  fasecolda?: number | "caido";
  multas?: Multas;
  simulado?: boolean;
  demoraRuntMs?: number;
  demoraAvaluoMs?: number;
  demoraMultasMs?: number;
}
interface Datos {
  vehiculos: Record<string, Vehiculo>;
  personas: Record<string, Multas>;
}

const ARCHIVO = join(SALIDA, "escenarios.json");
const LLAMADAS = join(SALIDA, "llamadas.jsonl");
const leer = (): Datos => (existsSync(ARCHIVO) ? JSON.parse(readFileSync(ARCHIVO, "utf8")) : { vehiculos: {}, personas: {} });

export function ponerVehiculo(placa: string, vehiculo: Vehiculo) {
  const datos = leer();
  datos.vehiculos[placa] = vehiculo;
  writeFileSync(ARCHIVO, JSON.stringify(datos, null, 2));
}

export function ponerPersona(documento: string, multas: Multas) {
  const datos = leer();
  datos.personas[documento] = multas;
  writeFileSync(ARCHIVO, JSON.stringify(datos, null, 2));
}

export interface Llamada {
  metodo: "ConsultarVehiculo" | "ConsultarAvaluos" | "ConsultarMultas";
  placa: string;
  documento: string;
}

/** Consultas que recibió el doble para una placa o un documento, en orden. */
export function llamadas(placaODocumento: string): Llamada[] {
  if (!existsSync(LLAMADAS)) return [];
  return readFileSync(LLAMADAS, "utf8").split("\n").filter(Boolean).map((l) => JSON.parse(l) as Llamada)
    .filter((l) => l.placa === placaODocumento || l.documento === placaODocumento);
}
