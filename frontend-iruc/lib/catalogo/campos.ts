/** Datos que trae la respuesta del proveedor y cuáles de ellos ve quien consulta (paso «Mapeo»). */
import type { CampoRespuesta } from "./tipos";

export type TipoCampo = "texto" | "numero" | "sino" | "lista" | "objeto" | "nulo";

/** Un campo detectado en la prueba. Los objetos vienen junto con sus hijos; una lista es un solo campo. */
export interface CampoDetectado {
  ruta: string;
  tipo: TipoCampo;
}

export const MAXIMO_CAMPOS = 30;
const MAXIMO_NOMBRE = 60;
/** La misma forma de ruta que acepta core-iruc. */
export const RUTA_CAMPO = /^[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*$/;

export const ETIQUETA_TIPO: Record<TipoCampo, string> = {
  texto: "Texto",
  numero: "Número",
  sino: "Sí o no",
  lista: "Lista",
  objeto: "Grupo",
  nulo: "Vacío",
};

/** Lo que se puede elegir: todo menos los objetos que tienen hijos (esos se muestran como grupo). */
export function camposElegibles(campos: readonly CampoDetectado[]): CampoDetectado[] {
  return campos.filter((c) => RUTA_CAMPO.test(c.ruta) && !(c.tipo === "objeto" && campos.some((h) => h.ruta.startsWith(`${c.ruta}.`))));
}

export interface GrupoCampos {
  /** Ruta del objeto que los contiene; vacía = primer nivel. */
  ruta: string;
  campos: CampoDetectado[];
}

export function agruparPorObjeto(campos: readonly CampoDetectado[]): GrupoCampos[] {
  const grupos = new Map<string, CampoDetectado[]>();
  for (const c of campos) {
    const punto = c.ruta.lastIndexOf(".");
    const padre = punto < 0 ? "" : c.ruta.slice(0, punto);
    grupos.set(padre, [...(grupos.get(padre) ?? []), c]);
  }
  return [...grupos].map(([ruta, hijos]) => ({ ruta, campos: hijos }));
}

/** «documentNumber» → «Document number». */
function legible(parte: string): string {
  const texto = parte.replace(/([a-z0-9])([A-Z])/g, "$1 $2").replace(/[_-]+/g, " ").trim().toLowerCase();
  return texto ? texto[0].toUpperCase() + texto.slice(1) : parte;
}

/** Nombre por defecto que no repite ninguno de los usados: el del dato, luego con su grupo y por último numerado. */
export function nombrePorDefecto(ruta: string, usados: readonly string[]): string {
  const ocupados = new Set(usados.map((u) => u.trim().toLowerCase()));
  const libre = (n: string) => !ocupados.has(n.toLowerCase());
  const partes = ruta.split(".");
  const propio = legible(partes[partes.length - 1]).slice(0, MAXIMO_NOMBRE);
  if (libre(propio)) return propio;
  const conGrupo = legible(partes.join("_")).slice(0, MAXIMO_NOMBRE);
  if (libre(conGrupo)) return conGrupo;
  for (let i = 2; ; i += 1) {
    const numerado = `${propio.slice(0, MAXIMO_NOMBRE - 4)} ${i}`;
    if (libre(numerado)) return numerado;
  }
}

/** Agrega al mapeo las rutas que todavía no están, cada una con su nombre por defecto. */
export function elegir(mapeo: readonly CampoRespuesta[], rutas: readonly string[]): CampoRespuesta[] {
  const salida = [...mapeo];
  for (const ruta of rutas) {
    if (salida.some((c) => c.campoProveedor === ruta)) continue;
    salida.push({ campoProveedor: ruta, campoIruc: nombrePorDefecto(ruta, salida.map((c) => c.campoIruc)) });
  }
  return salida;
}

/** Igual que core-iruc (`CampoMapeo.Aplicar`): objeto plano {nombre: valor en la ruta}; lo que no está queda en null. */
export function datosElegidos(datos: unknown, mapeo: readonly CampoRespuesta[]): Record<string, unknown> {
  return Object.fromEntries(
    mapeo
      .filter((c) => c.campoProveedor.trim() && c.campoIruc.trim())
      .map((c) => {
        let actual: unknown = datos;
        for (const parte of c.campoProveedor.trim().split(".")) {
          actual =
            actual !== null && typeof actual === "object" && !Array.isArray(actual) && Object.hasOwn(actual, parte)
              ? (actual as Record<string, unknown>)[parte]
              : null;
        }
        return [c.campoIruc.trim(), actual];
      }),
  );
}
