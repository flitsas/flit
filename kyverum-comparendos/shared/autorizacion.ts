/**
 * Autorización de las cámaras: cruza un comparendo detectado por medios tecnológicos con el registro público de
 * ubicaciones autorizadas. El comparendo no dice en qué cámara se tomó, así que la verificación es por autoridad,
 * fecha e infracción: si esa autoridad no tenía ninguna ubicación autorizada que cubriera el hecho, el argumento es
 * de fondo; si tenía varias, se le pide identificar la cámara y se listan las que podían operar ese día.
 */
export type Ubicacion = {
  id: number; solicitud: string; codigoUnico: string | null; departamento: string; municipio: string; jurisdiccion: string; solicitante: string;
  direccion: string; codigo: string | null; tecnologia: string | null; estadoOperacion: string; infracciones: string[];
  /** Fechas AAAA-MM-DD: aprobación de la solicitud, inicio de operación reportado, vencimiento y fin de la prórroga. */
  aprobada: string | null; inicio: string | null; vence: string | null; prorroga: string | null;
  /** Coordenadas del punto y velocidad máxima permitida allí, cuando el registro las trae. */
  latitud?: number | null; longitud?: number | null; velocidad?: string | null;
};

export type Veredicto = {
  estado: "sin_registro" | "fuera_de_vigencia" | "infraccion_no_autorizada" | "con_ubicaciones" | "anterior_al_registro";
  /** Ubicaciones de esa autoridad en el registro, en cualquier fecha. */
  total: number;
  /** Las que tenían autorización vigente en la fecha del hecho. */
  vigentes: Ubicacion[];
  /** De las vigentes, las autorizadas para la infracción imputada. */
  aplicables: Ubicacion[];
};
/** Veredictos que por sí solos sostienen la petición de revocar. */
export const SIN_AUTORIZACION = ["sin_registro", "fuera_de_vigencia", "infraccion_no_autorizada"] as const;
/** El registro público empieza en esta fecha: de lo anterior no dice nada. */
export const INICIO_DEL_REGISTRO = "2018-12-10";

export const normalizar = (text: string) => text.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase().replace(/[^A-Z0-9]+/g, " ").trim();
const DEPARTAMENTOS: Record<string, string[]> = {
  ATLANTICO: ["ATLANTICO"], BOLIVAR: ["BOLIVAR"], SUCRE: ["SUCRE"], MAGDALENA: ["MAGDALENA"], CESAR: ["CESAR"], VALLE: ["VALLE DEL CAUCA"], "VALLE DEL CAUCA": ["VALLE DEL CAUCA"], CUNDINAMARCA: ["CUNDINAMARCA"],
  ANTIOQUIA: ["ANTIOQUIA"], ANT: ["ANTIOQUIA"], SANTANDER: ["SANTANDER"], CALDAS: ["CALDAS"], CAUCA: ["CAUCA"], META: ["META"], CORDOBA: ["CORDOBA"], HUILA: ["HUILA"], TOLIMA: ["TOLIMA"], BOYACA: ["BOYACA"],
  QUINDIO: ["QUINDIO"], RISARALDA: ["RISARALDA"], NARINO: ["NARINO"], GUAJIRA: ["LA GUAJIRA", "GUAJIRA"], "NORTE DE SANTANDER": ["N DE SANTANDER", "NORTE DE SANTANDER"],
};
const MARCA_DEPARTAMENTAL = /\b(DPTAL|DEPT|DEPTO|DEPARTAMENTAL|DPTO)\b/;
const sinEspacios = (text: string) => text.replace(/ /g, "");

/**
 * Ubicaciones del registro que corresponden a una autoridad de tránsito, por su nombre tal como llega en el
 * comparendo. Ante la duda se devuelven de más: una coincidencia amplia nunca produce un «sin autorización» falso.
 */
export function ubicacionesDe(autoridad: string, todas: Ubicacion[]): Ubicacion[] {
  const nombre = normalizar(autoridad).replace(/ D C$/, "");
  if (!nombre) return [];
  const palabras = nombre.replace(MARCA_DEPARTAMENTAL, " ").replace(/\b(IDTRACESAR|DE|DEL)\b/g, " ").replace(/ +/g, " ").trim();
  const departamental = MARCA_DEPARTAMENTAL.test(nombre) || Boolean(DEPARTAMENTOS[nombre]);
  const municipio = (item: Ubicacion) => normalizar(item.municipio).replace(/ D C$/, "");
  const mismoMunicipio = (item: Ubicacion, buscado: string) => {
    const m = municipio(item);
    return m === buscado || sinEspacios(m) === sinEspacios(buscado) || m.endsWith(` ${buscado}`) || buscado.endsWith(` ${m}`) || m.startsWith(`${buscado} `);
  };
  if (!departamental) {
    // «Restrepo - Valle», «Caldas (Ant)»: el municipio va antes del departamento.
    const trozos = autoridad.split(/[()\-–]/).map(normalizar).filter(Boolean);
    const candidatos = [nombre, ...(trozos.length > 1 && DEPARTAMENTOS[trozos[trozos.length - 1]] ? [trozos.slice(0, -1).join(" ")] : [])];
    return todas.filter(item => candidatos.some(buscado => mismoMunicipio(item, buscado)));
  }
  // Autoridad departamental: sus ubicaciones están a nombre del departamento, en varios municipios.
  const tokens = palabras.split(" ");
  const departamentos = Object.entries(DEPARTAMENTOS).filter(([clave]) => palabras === clave || palabras.endsWith(` ${clave}`) || palabras.startsWith(`${clave} `) || tokens.includes(clave)).flatMap(([, valores]) => valores);
  if (departamentos.length === 0) return [];
  const delDepartamento = todas.filter(item => departamentos.includes(normalizar(item.departamento)));
  const propias = delDepartamento.filter(item => item.jurisdiccion === "Departamental" || /DEPARTAMENT|GOBERNACION|INSTITUTO DE TRANSITO DEL/.test(normalizar(item.solicitante)));
  // «Sampués - Dptal Sucre», «Dagua - Dept Valle»: además, lo que haya en ese municipio.
  const resto = tokens.filter(token => !Object.keys(DEPARTAMENTOS).includes(token)).join(" ");
  const delMunicipio = resto ? delDepartamento.filter(item => mismoMunicipio(item, resto)) : [];
  return [...new Set([...propias, ...delMunicipio])];
}

/** La ubicación tenía autorización vigente ese día: desde que se aprobó hasta su vencimiento o el fin de su prórroga. */
export function vigenteEn(item: Ubicacion, dia: string): boolean {
  const hasta = [item.vence, item.prorroga].filter((value): value is string => Boolean(value)).sort().at(-1) ?? null;
  return Boolean(item.aprobada) && item.aprobada! <= dia && (hasta === null || dia <= hasta);
}

export function veredicto(datos: { autoridad: string | null; fecha: string | null; codigo: string | null; electronico: boolean | null }, todas: Ubicacion[]): Veredicto | null {
  if (datos.electronico !== true || !datos.autoridad || !datos.fecha || todas.length === 0) return null;
  const suyas = ubicacionesDe(datos.autoridad, todas);
  if (datos.fecha < INICIO_DEL_REGISTRO) return { estado: "anterior_al_registro", total: suyas.length, vigentes: [], aplicables: [] };
  if (suyas.length === 0) return { estado: "sin_registro", total: 0, vigentes: [], aplicables: [] };
  const vigentes = suyas.filter(item => vigenteEn(item, datos.fecha!));
  if (vigentes.length === 0) return { estado: "fuera_de_vigencia", total: suyas.length, vigentes, aplicables: [] };
  const codigo = (datos.codigo ?? "").toUpperCase();
  // Una ubicación sin lista de infracciones no restringe: cuenta como aplicable.
  const aplicables = vigentes.filter(item => item.infracciones.length === 0 || !codigo || item.infracciones.includes(codigo));
  return { estado: aplicables.length === 0 ? "infraccion_no_autorizada" : "con_ubicaciones", total: suyas.length, vigentes, aplicables };
}
