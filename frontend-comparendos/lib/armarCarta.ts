// Lógica pura de «armar la carta» (DP 2.0, S4.1). La API decide qué cartas salen; aquí solo se resume para la gestora.
import type { CartaPreparada, Fuera } from "@/lib/cartasDp";
import type { Bloqueo } from "@/lib/dp";
import { formatoPesos } from "@/lib/format/date";
import { P } from "@/lib/nav";

/** El mismo tope de la API (PreparadorCartas.MaximoSeleccion). */
export const MAXIMO_SELECCION = 1000;

/** Hasta aquí, los comparendos de una carta se ven enteros en el diálogo; con más, la lista se desplaza aparte. */
export const MAXIMO_SIN_DESPLAZAR = 20;

/** Los escritos que siguen a mano, de a un comparendo: audiencia, notificación del acto y acto administrativo. */
export const ESCRITOS_A_MANO: readonly string[] = ["DA", "AN", "AA"];

const plural = (n: number, uno: string, varios: string) => `${n.toLocaleString("es-CO")} ${n === 1 ? uno : varios}`;
export const textoComparendos = (n: number) => plural(n, "comparendo", "comparendos");
export const textoCartas = (n: number) => plural(n, "carta", "cartas");

/** El total suma solo los que traen valor: si falta alguno se dice, y si faltan todos no hay total que mostrar. */
export function textoValor({ valor, sinValor, total }: { valor: number | null; sinValor: number; total: number }): string {
  if (sinValor === 0) return formatoPesos(valor);
  return sinValor >= total ? "Sin valor" : `${formatoPesos(valor)} · ${sinValor.toLocaleString("es-CO")} sin valor`;
}

export const sinValorDe = (carta: CartaPreparada) => carta.comparendos.filter((c) => c.valor === null).length;

export interface GrupoFuera {
  motivo: string;
  items: Fuera[];
}

/** Los que no entran a ninguna carta, por motivo; primero el que más se repite. */
export function agruparFuera(fuera: Fuera[]): GrupoFuera[] {
  const grupos = new Map<string, Fuera[]>();
  for (const f of fuera) grupos.set(f.motivo, [...(grupos.get(f.motivo) ?? []), f]);
  return [...grupos].map(([motivo, items]) => ({ motivo, items })).sort((a, b) => b.items.length - a.items.length);
}

/** Con varias cartas, lo que las frena a todas se dice una sola vez arriba. Con una sola, va en su tarjeta. */
export function bloqueosComunes(cartas: CartaPreparada[]): Bloqueo[] {
  if (cartas.length < 2) return [];
  return cartas[0].bloqueos.filter((b) => cartas.every((c) => c.bloqueos.some((x) => x.codigo === b.codigo && x.mensaje === b.mensaje)));
}

export interface ArgumentoDeCarta {
  letra: string;
  nombre: string;
  total: number;
}

/** Los argumentos de la carta y a cuántos de sus comparendos aplica cada uno, en el orden en que salen (A a J). */
export function argumentosDe(carta: CartaPreparada): ArgumentoDeCarta[] {
  const cuenta = new Map<string, ArgumentoDeCarta>();
  for (const a of carta.comparendos.flatMap((c) => c.argumentos))
    cuenta.set(a.letra, { letra: a.letra, nombre: a.nombre, total: (cuenta.get(a.letra)?.total ?? 0) + 1 });
  return [...cuenta.values()].sort((a, b) => a.letra.localeCompare(b.letra));
}

export interface ResumenEnvio {
  cartas: number;
  comparendos: number;
  valor: number;
  /** Comparendos que no traen valor. */
  sinValor: number;
  /** Salen solas por correo. */
  porCorreo: number;
  /** Se genera el PDF y una persona las radica (portal, ventanilla o correo certificado). */
  porRadicar: number;
}

export function resumirEnvio(cartas: CartaPreparada[]): ResumenEnvio {
  const porCorreo = cartas.filter((c) => c.canal === "Correo").length;
  return {
    cartas: cartas.length,
    comparendos: cartas.reduce((n, c) => n + c.total, 0),
    valor: cartas.reduce((n, c) => n + c.valorTotal, 0),
    sinValor: cartas.reduce((n, c) => n + sinValorDe(c), 0),
    porCorreo,
    porRadicar: cartas.length - porCorreo,
  };
}

/** Una carta por portal no se envía: se genera y alguien la radica. El botón no promete otra cosa. */
export function accionEnvio({ cartas, porCorreo, porRadicar }: Pick<ResumenEnvio, "cartas" | "porCorreo" | "porRadicar">): string {
  if (porRadicar === 0) return `Enviar ${textoCartas(cartas)}`;
  if (porCorreo === 0) return `Generar ${textoCartas(cartas)}`;
  return `Enviar ${porCorreo.toLocaleString("es-CO")} y generar ${porRadicar.toLocaleString("es-CO")}`;
}

/** Más de un comparendo en el mismo pedido es un envío masivo y lleva su propio permiso (la API valida igual). */
export const permisoDeEnvio = (comparendos: number): string => (comparendos > 1 ? P.dpEnviarMasivo : P.dpEnviar);

/** Dónde se resuelve cada bloqueo que la empresa puede arreglar. Los demás son del administrador de FLIT. */
const SOLUCION: Record<string, { href: string; texto: string; permiso: string }> = {
  SIN_NOMBRE_PROPIETARIO: { href: "/configuracion/monitoreo", texto: "Ir a NITs y placas", permiso: P.monitoreoVer },
  ANEXOS_MUY_PESADOS: { href: "/configuracion/representantes", texto: "Ir a representantes legales", permiso: P.representantesVer },
  SIN_REPRESENTANTE_LEGAL: { href: "/configuracion/representantes", texto: "Ir a representantes legales", permiso: P.representantesVer },
  SIN_TEXTO_APROBADO: { href: "/configuracion/textos-dp", texto: "Ir al texto de los derechos de petición", permiso: P.dpGenerar },
  SIN_CORREO_RESPUESTA: { href: "/configuracion/empresa", texto: "Ir a empresa y correo", permiso: P.configuracionVer },
};
export const solucionDe = (codigo: string) => SOLUCION[codigo] ?? null;

/**
 * La clave de un intento de envío: la misma mientras salgan las mismas cartas, así un reintento tras un corte de red no
 * envía dos veces. Otra selección es otro intento.
 */
export function crearClaveDeSolicitud(nueva: () => string = () => crypto.randomUUID()) {
  let ultima: { huella: string; clave: string } | null = null;
  return (claves: string[]): string => {
    const huella = [...claves].sort().join("|");
    if (ultima?.huella !== huella) ultima = { huella, clave: nueva() };
    return ultima.clave;
  };
}
