/**
 * Archivo del banco con el conductor (o tenedor) habitual de cada placa, para el cambio de infractor. Se exige una fila
 * de títulos: sin ella no se adivinan columnas, para no tomar por error un nombre por un documento.
 */
export const TIPOS_DOC_CONDUCTOR = ["CC", "CE", "PPT", "PA", "TI"] as const;
export type TipoDocConductor = (typeof TIPOS_DOC_CONDUCTOR)[number];
export const NOMBRE_TIPO: Record<TipoDocConductor, string> = { CC: "Cédula de ciudadanía", CE: "Cédula de extranjería", PPT: "Permiso por protección temporal", PA: "Pasaporte", TI: "Tarjeta de identidad" };
export type FilaConductorPlaca = { placa: string; tipo: TipoDocConductor; documento: string; nombre?: string };

const normal = (value: string) => value.normalize("NFD").replace(/[̀-ͯ]/g, "").toLowerCase().trim();

/** «C.C.», «Cédula», «CE», «Pasaporte» → el tipo de la plataforma; `null` si no se reconoce. */
export function tipoDocDe(valor: string): TipoDocConductor | null {
  const v = normal(valor).replace(/[^a-z]/g, "");
  if (!v) return null;
  if (v === "cc" || v === "c" || v.includes("ciudadan") || v === "cedula") return "CC";
  if (v === "ce" || v === "e" || v.includes("extranjer")) return "CE";
  if (v === "ppt" || v.includes("proteccion") || v.includes("permiso")) return "PPT";
  if (v === "pa" || v === "p" || v.includes("pasaporte")) return "PA";
  if (v === "ti" || v === "t" || v.includes("tarjeta")) return "TI";
  return null;
}

/** Lee la tabla: busca la fila de títulos entre las cinco primeras y toma placa, tipo, documento y nombre. */
export function conductoresDeTabla(tabla: string[][]) {
  const inicio = tabla.slice(0, 5).findIndex(fila => fila.some(celda => /placa/.test(normal(celda))));
  const titulos = inicio >= 0 ? tabla[inicio].map(normal) : [];
  const buscar = (patron: RegExp, excluir?: number) => titulos.findIndex((celda, index) => index !== excluir && patron.test(celda));
  const placa = buscar(/placa/);
  const tipo = buscar(/^tipo|tipo de (documento|identificacion)/);
  const documento = buscar(/(numero|no\.?|nro\.?)\s*(de\s*)?(documento|identificacion|cedula)|^documento|^identificacion|^cedula|documento del conductor|documento del tenedor/, tipo);
  const nombre = buscar(/nombre|conductor|tenedor|locatario/, documento);
  const filas: FilaConductorPlaca[] = [];
  let incompletas = 0;
  if (inicio < 0 || placa < 0 || documento < 0) return { filas, incompletas, columnas: { placa: placa >= 0, documento: documento >= 0, tipo: tipo >= 0, nombre: nombre >= 0 }, conTitulos: inicio >= 0 };
  for (const fila of tabla.slice(inicio + 1)) {
    if (fila.every(celda => !celda.trim())) continue;
    const p = (fila[placa] ?? "").toUpperCase().replace(/[^A-Z0-9]/g, "");
    const d = (fila[documento] ?? "").replace(/[^A-Za-z0-9]/g, "");
    const t = tipo >= 0 ? tipoDocDe(fila[tipo] ?? "") : "CC";
    if (!/^[A-Z0-9]{5,7}$/.test(p) || !/^[A-Za-z0-9]{4,20}$/.test(d) || !t) { incompletas += 1; continue; }
    const n = nombre >= 0 ? (fila[nombre] ?? "").trim().slice(0, 120) : "";
    filas.push({ placa: p, tipo: t, documento: d.toUpperCase(), ...(n ? { nombre: n } : {}) });
  }
  // Una placa repetida se queda con su última fila.
  const unicas = [...new Map(filas.map(fila => [fila.placa, fila])).values()];
  return { filas: unicas, incompletas, columnas: { placa: true, documento: true, tipo: tipo >= 0, nombre: nombre >= 0 }, conTitulos: true };
}
