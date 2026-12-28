// DP 2.0 (S4.6): el texto legal partido en partes que se editan de a una. Lógica pura; la API vuelve a revisar todo al guardar y al aprobar.
import type { ContenidoTexto, EstadoTextos, Letra, VersionTexto, VersionTextoResumen } from "@/lib/textosDp";
import { formatoFecha } from "@/lib/format/date";

/** Los párrafos se escriben en una sola caja: cada renglón es un párrafo. */
export interface FormArgumento {
  activo: boolean;
  corto: string;
  titulo: string;
  norma: string;
  fundamento: string;
  peticion: string;
  pruebas: string;
}

export interface FormTexto {
  argumentos: Record<Letra, FormArgumento>;
  bloques: Record<string, string>;
}

/** Una letra o la clave de un bloque. */
export interface Parte {
  clave: string;
  grupo: string;
  nombre: string;
}

export const GRUPO_ARGUMENTOS = "Argumentos";
const LETRAS: readonly Letra[] = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
export const esLetra = (clave: string): clave is Letra => (LETRAS as readonly string[]).includes(clave);

const renglones = (t: string) => t.split(/\r\n|[\r\n\u2028\u2029]/).map((r) => r.replace(/\s+/g, " ").trim()).filter(Boolean);
const limpio = (t: string) => renglones(t).join("\n");

export function aForm(v: VersionTexto): FormTexto {
  return {
    argumentos: Object.fromEntries(
      v.argumentos.map((a) => [a.letra, { activo: a.activo, corto: a.corto, titulo: a.titulo, norma: a.norma, fundamento: a.fundamento.join("\n\n"), peticion: a.peticion, pruebas: a.pruebas.join("\n") }]),
    ) as Record<Letra, FormArgumento>,
    bloques: Object.fromEntries(v.bloques.map((b) => [b.clave, b.texto])),
  };
}

export function aContenido(f: FormTexto): ContenidoTexto {
  return {
    argumentos: LETRAS.filter((l) => f.argumentos[l]).map((letra) => {
      const a = f.argumentos[letra];
      return { letra, activo: a.activo, corto: a.corto, titulo: a.titulo, norma: a.norma, fundamento: renglones(a.fundamento), peticion: a.peticion, pruebas: renglones(a.pruebas) };
    }),
    bloques: f.bloques,
  };
}

export const partesDe = (v: VersionTexto): Parte[] => [
  ...v.argumentos.map((a) => ({ clave: a.letra, grupo: GRUPO_ARGUMENTOS, nombre: `${a.letra} · ${a.corto || "Sin nombre"}` })),
  ...v.bloques.map((b) => ({ clave: b.clave, grupo: b.grupo, nombre: b.nombre })),
];

/** «A · Prescripción», «Hechos (Carta)»: la carta y la insistencia tienen partes con el mismo nombre. */
export const nombreDeParte = (p: Parte) => (p.grupo === GRUPO_ARGUMENTOS ? p.nombre : `${p.nombre} (${p.grupo})`);

const huella = (f: FormTexto, clave: string) =>
  esLetra(clave) ? JSON.stringify(Object.values(f.argumentos[clave] ?? {}).map((x) => (typeof x === "string" ? limpio(x) : x))) : limpio(f.bloques[clave] ?? "");

const CAMPOS: [keyof FormArgumento, string][] = [
  ["activo", "Usar este argumento"], ["corto", "Nombre corto"], ["titulo", "Título"], ["norma", "Norma"], ["fundamento", "Fundamento"], ["peticion", "Petición"], ["pruebas", "Documentos que se piden"],
];

/** Lo que dice la otra versión donde no coinciden, con el nombre del campo. Un bloque es un solo texto, sin nombre. */
export function diferencias(f: FormTexto, base: FormTexto, clave: string): [string, string][] {
  if (!esLetra(clave)) return [["", base.bloques[clave] ?? ""]];
  const [a, b] = [f.argumentos[clave], base.argumentos[clave]];
  const texto = (x: string | boolean) => (typeof x === "string" ? limpio(x) : x ? "Sí" : "No");
  return CAMPOS.filter(([campo]) => texto(a[campo]) !== texto(b[campo])).map(([campo, nombre]) => [nombre, texto(b[campo])]);
}

/** Los espacios y renglones de más no cuentan: la API los quita al guardar. */
export const igualParte = (a: FormTexto, b: FormTexto, clave: string) => huella(a, clave) === huella(b, clave);

export const distintas = (a: FormTexto, b: FormTexto, partes: Parte[]) => partes.filter((p) => !igualParte(a, b, p.clave));

export const conParteDe = (f: FormTexto, origen: FormTexto, clave: string): FormTexto =>
  esLetra(clave) ? { ...f, argumentos: { ...f.argumentos, [clave]: origen.argumentos[clave] } } : { ...f, bloques: { ...f.bloques, [clave]: origen.bloques[clave] ?? "" } };

/**
 * Otra persona guardó mientras se escribía. Se parte de lo último y se conserva cada parte que se cambió aquí. `chocan` son las que
 * cambiaron las dos: queda lo de aquí, y se dice cuáles son para revisarlas.
 */
export function unir(leido: FormTexto, mio: FormTexto, ultimo: FormTexto, partes: Parte[]): { form: FormTexto; chocan: Parte[] } {
  const mias = distintas(leido, mio, partes);
  return {
    form: mias.reduce((f, p) => conParteDe(f, mio, p.clave), ultimo),
    chocan: mias.filter((p) => !igualParte(leido, ultimo, p.clave) && !igualParte(mio, ultimo, p.clave)),
  };
}

// ── Lo que falta corregir ─────────────────────────────────────────────────────────────────────────────────────────────────
/** Los datos de un texto que no se pueden insertar ahí, y si una condición o unas llaves quedaron abiertas. */
function revisarDatos(textos: string[], admite: readonly string[]): string[] {
  const problemas = new Set<string>();
  for (const texto of textos) {
    /** Las condiciones abiertas, de afuera hacia adentro, y si cada una ya tiene su «sino». */
    const abiertas: boolean[] = [];
    let malCerrada = false;
    let dosSino = false;
    const resto = texto.replace(/\{\{([^{}]*)\}\}/g, (_, dentro: string) => {
      const d = dentro.trim();
      const si = /^#si\s+([a-z_]+(?:\.[a-z_0-9]+)?)\s*(?:(?:==|!=)\s*"[^"]*")?$/.exec(d);
      if (d === "/si") {
        if (abiertas.pop() === undefined) malCerrada = true;
      } else if (d === "#sino") {
        if (abiertas.length === 0) malCerrada = true;
        else if (abiertas[abiertas.length - 1]) dosSino = true;
        else abiertas[abiertas.length - 1] = true;
      } else if (d.startsWith("#si") && !si) malCerrada = true;
      else {
        if (si) abiertas.push(false);
        const dato = si ? si[1] : d;
        if (!admite.includes(dato)) problemas.add(dato ? `«${dato}» no se puede insertar aquí.` : "Hay unas llaves sin ningún dato adentro.");
      }
      return "";
    });
    if (dosSino) problemas.add("Hay una condición con dos «{{#sino}}»: solo puede llevar uno.");
    if (malCerrada || abiertas.length > 0) problemas.add("Hay una condición sin cerrar: cada «{{#si …}}» termina en «{{/si}}».");
    if (/\{\{|\}\}/.test(resto)) problemas.add("Hay llaves sin cerrar: un dato se escribe {{así}}.");
  }
  return [...problemas];
}

const ENCABEZADO: [keyof FormArgumento, string][] = [["corto", "el nombre corto"], ["titulo", "el título"], ["norma", "la norma"], ["fundamento", "el fundamento"], ["peticion", "la petición"]];

/** Lo que hay que corregir en una parte antes de aprobar. Un argumento apagado no se revisa: no sale en ninguna carta. */
export function problemasDe(f: FormTexto, v: VersionTexto, clave: string): string[] {
  if (esLetra(clave)) {
    const a = f.argumentos[clave];
    if (!a.activo) return [];
    return [
      ...ENCABEZADO.filter(([campo]) => !limpio(a[campo] as string)).map(([, nombre]) => `Falta ${nombre}.`),
      ...revisarDatos([a.corto, a.titulo, a.norma], []),
      ...revisarDatos([a.fundamento, a.peticion, a.pruebas], v.variablesArgumento),
    ];
  }
  const texto = f.bloques[clave] ?? "";
  const bloque = v.bloques.find((b) => b.clave === clave);
  return [...(!limpio(texto) && !bloque?.opcional ? ["Está vacía."] : []), ...revisarDatos([texto], bloque?.variables ?? [])];
}

// ── Qué hay que mirar ─────────────────────────────────────────────────────────────────────────────────────────────────────
export type VistaTexto = "carta" | "insistencia" | "correoCarta" | "correoInsistencia";
/** Cómo se nombra cada una en una frase. */
export const NOMBRE_VISTA: Record<VistaTexto, string> = {
  carta: "la carta",
  insistencia: "la insistencia",
  correoCarta: "el correo con la carta",
  correoInsistencia: "el correo con la insistencia",
};
const VISTAS = Object.keys(NOMBRE_VISTA) as VistaTexto[];

/** Dónde sale una parte. */
export const vistaDeParte = (clave: string): VistaTexto =>
  clave.startsWith("correo_insistencia.") ? "correoInsistencia" : clave.startsWith("correo.") ? "correoCarta" : clave.startsWith("insistencia.") ? "insistencia" : "carta";

/** Lo que hay que ver antes de aprobar: donde salen las partes que cambian. Sin texto anterior con qué comparar, todo. */
export const vistasPorVer = (cambian: Parte[] | null): VistaTexto[] =>
  VISTAS.filter((v) => cambian === null || cambian.length === 0 || cambian.some((p) => vistaDeParte(p.clave) === v));

// ── Los datos que se insertan ─────────────────────────────────────────────────────────────────────────────────────────────
const DATOS: Record<string, string> = {
  "empresa.nombre": "Nombre del propietario",
  "empresa.nit": "NIT del propietario",
  "organismo.nombre": "Nombre del organismo",
  "carta.radicado": "Radicado de la carta",
  "carta.fecha": "Fecha de la carta",
  "carta.total": "Cuántos comparendos lleva",
  "carta.varios": "Si lleva varios comparendos",
  "carta.comparendo": "Número del comparendo, si es uno solo",
  "carta.valor": "Valor total",
  "carta.datos": "Qué datos trae el anexo",
  "carta.flota": "Quién tiene los vehículos («Arrendada» si son sus clientes)",
  "carta.de_camara": "Los detectados por cámara",
  "carta.sin_notificar": "Los que no tienen notificación",
  "argumento.letra": "Letra del argumento",
  "argumento.cuantos": "A cuántos aplica",
  "argumento.peticion": "Petición del argumento",
  "argumento.sin_notificar": "Los de este argumento sin notificación",
  "argumento.acuerdo_pago": "Si alguno tiene acuerdo de pago",
  "camaras.corte": "Fecha del registro de cámaras",
  "representante.nombre": "Nombre del representante",
  "representante.documento": "Documento del representante",
  "representante.cargo": "Cargo del representante",
  "respuesta.direccion": "Dirección para la respuesta",
  "respuesta.ciudad": "Ciudad para la respuesta",
  "respuesta.correo": "Correo para la respuesta",
  "insistencia.radicado": "Radicado de la insistencia",
  "insistencia.fecha": "Fecha de la insistencia",
  "insistencia.presentada": "Cuándo se presentó la carta",
  "insistencia.canal": "Por dónde se presentó",
  "insistencia.radicado_organismo": "Radicado que dio el organismo",
  "insistencia.vencio": "Cuándo venció el plazo",
  "insistencia.habiles": "Días hábiles vencidos",
  "insistencia.sin_fondo": "Los que respondieron sin resolver",
  "insistencia.en_estudio": "Cuándo avisó que está en estudio",
  "insistencia.total_carta": "Cuántos llevaba la carta",
  "insistencia.parcial": "Si se insiste solo por algunos",
  "insistencia.silencio": "Si no respondió nada",
  "insistencia.con_anexo": "Si la carta llevaba anexo",
};
/** Un dato nuevo de la API se muestra con su clave hasta que tenga nombre aquí. */
export const nombreDeDato = (clave: string) => DATOS[clave] ?? clave;

export function insertar(texto: string, desde: number, hasta: number, dato: string): { texto: string; cursor: number } {
  const nuevo = `{{${dato}}}`;
  return { texto: texto.slice(0, desde) + nuevo + texto.slice(hasta), cursor: desde + nuevo.length };
}

// ── Las versiones ─────────────────────────────────────────────────────────────────────────────────────────────────────────
/** «texto de FLIT, versión 3», «tu texto, versión 2». Con el de FLIT solo cambia el número. */
export const nombreDeVersion = (v: VersionTextoResumen, quien: "flit" | "empresa" | "superAdmin") =>
  quien === "flit" ? `versión ${v.numero}` : `${v.esDeFlit ? "texto de FLIT" : quien === "empresa" ? "tu texto" : "texto propio"}, versión ${v.numero}`;

export const aprobada = (v: VersionTextoResumen) => `Aprobada el ${formatoFecha(v.aprobadaEn)}${v.aprobadaPor ? ` por ${v.aprobadaPor}` : ""}.`;

/** Las que ya no se usan. */
export const anteriores = (e: EstadoTextos) => e.historial.filter((v) => v.id !== e.vigente?.id);
