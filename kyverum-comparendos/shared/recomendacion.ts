/**
 * Recomendación por comparendo: qué conviene hacer con él según sus datos y el estado de su gestión. No decide nada
 * por la empresa: ordena los casos y explica por qué.
 */
export type Recomendacion = {
  accion: "insistir" | "reclamar" | "pedir" | "evaluar_pago" | "esperar" | "seguir";
  titulo: string;
  razon: string;
  /** Qué tan sólido es el caso para pedir la eliminación. */
  fuerza: "alta" | "media" | "baja";
  urgente: boolean;
};

export type DatosRecomendacion = {
  figura: boolean;
  argumentos: string[];
  codigo: string | null;
  enCobro: boolean;
  pagoParcial: boolean;
  /** Estado de su derecho de petición, si lo tiene. */
  peticion: "ninguna" | "generada" | "enviada";
  /** Días hábiles que faltan para que venza el término de respuesta; negativo si ya venció. */
  habiles: number | null;
  respondida: boolean;
  /**
   * Pago del comparendo según la empresa: «registrado» si ya registró que lo pagó (falta que la fuente lo confirme) y
   * «aprobado» si su pago está aprobado y falta hacerlo. Con cualquiera de los dos ya no se recomienda insistir.
   */
  pago?: "registrado" | "aprobado" | null;
};

/** Argumentos que por sí solos extinguen la sanción o descartan al propietario. */
const DE_FONDO = ["prescripcion", "prescripcion-cobro", "caducidad", "propietario", "sin-autorizacion"];
/** Infracciones por las que el propietario responde aunque no conduzca. */
const DEBER_DEL_PROPIETARIO = ["D02", "C35"];

export function recomendar(d: DatosRecomendacion): Recomendacion | null {
  if (!d.figura) return null;
  const urgente = d.enCobro;
  const deFondo = d.argumentos.filter(id => DE_FONDO.includes(id));
  const fuerza: Recomendacion["fuerza"] = deFondo.length > 0 ? "alta" : d.argumentos.includes("culpa") ? "media" : "baja";

  if (d.pago === "registrado") return { accion: "seguir", titulo: "Esperar que se confirme el pago", razon: "La empresa registró que ya lo pagó y falta que la fuente lo confirme. No hay que pagarlo de nuevo.", fuerza, urgente: false };
  if (d.pago === "aprobado") return { accion: "seguir", titulo: "Hacer el pago aprobado", razon: "El pago ya está aprobado: falta hacerlo por el canal de la autoridad. Cuando se pague, regístralo en Pagos.", fuerza, urgente };

  if (d.peticion === "enviada" && d.respondida) return { accion: "seguir", titulo: "Revisar la respuesta", razon: "La autoridad ya respondió y el comparendo sigue pendiente: según lo que contestó, corresponde insistir o evaluar el pago.", fuerza, urgente };
  if (d.peticion === "enviada") {
    if (d.habiles !== null && d.habiles < 0) return { accion: "insistir", titulo: "Insistir", razon: "El término de respuesta venció sin que la autoridad contestara.", fuerza, urgente: true };
    return { accion: "seguir", titulo: "Esperar la respuesta", razon: d.habiles === null ? "El derecho de petición ya se envió." : `El derecho de petición está en término: ${d.habiles === 0 ? "vence hoy" : `faltan ${d.habiles} días hábiles`}.`, fuerza, urgente };
  }
  if (d.pagoParcial) return { accion: "reclamar", titulo: "Reclamar el saldo", razon: "Ya tiene un pago registrado y solo se cobra el saldo por falta del curso, que una empresa no puede tomar.", fuerza: "alta", urgente };
  if (d.peticion === "generada") return { accion: "pedir", titulo: "Enviar el derecho de petición", razon: "El documento ya está generado y falta enviarlo.", fuerza, urgente };
  if (deFondo.length > 0) return { accion: "pedir", titulo: "Pedir su eliminación", razon: deFondo.includes("prescripcion") || deFondo.includes("prescripcion-cobro") ? "Ya pasó el plazo de prescripción." : deFondo.includes("caducidad") ? "Pasó más de un año sin decisión sancionatoria." : deFondo.includes("sin-autorizacion") ? "La autoridad no figura con una ubicación autorizada para esa fecha y esa infracción." : "La ley no hace responsable al propietario por esta infracción.", fuerza: "alta", urgente };
  if (d.argumentos.includes("culpa")) return { accion: "pedir", titulo: "Pedir su eliminación", razon: "El propietario solo responde si la autoridad prueba su culpa, y eso no consta.", fuerza: "media", urgente };
  if (DEBER_DEL_PROPIETARIO.includes((d.codigo ?? "").toUpperCase())) {
    return { accion: "evaluar_pago", titulo: "Evaluar el pago", razon: `Por esta infracción el propietario responde aunque no conduzca${d.argumentos.length > 0 ? "; solo quedan argumentos de procedimiento" : ""}. Pagar dentro del plazo de descuento reduce el valor.`, fuerza: "baja", urgente };
  }
  if (d.argumentos.length > 0) return { accion: "pedir", titulo: "Pedir los documentos", razon: "Hay argumentos de procedimiento: conviene exigir la notificación y la autorización del equipo.", fuerza: "baja", urgente };
  // En cobro coactivo no se puede «esperar»: hay riesgo de embargo. Sin argumento para pedir su eliminación, la acción es revisar el pago.
  if (d.enCobro) return { accion: "evaluar_pago", titulo: "Revisar el cobro coactivo", razon: "Está en cobro coactivo y todavía no aplica ningún argumento para pedir su eliminación: hay riesgo de embargo. Conviene decidir si se paga o se pide un acuerdo de pago.", fuerza: "baja", urgente: true };
  return { accion: "esperar", titulo: "Sin acción por ahora", razon: "Todavía no aplica ningún argumento. Se revisa de nuevo en cada verificación.", fuerza: "baja", urgente: false };
}
