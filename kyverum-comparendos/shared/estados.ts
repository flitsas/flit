/**
 * Estado de un comparendo según la última consulta en una fuente oficial.
 * Mientras no haya ninguna consulta, el comparendo está «sin consultar»: no se supone ningún desenlace.
 */
export const ESTADOS = ["sin_consultar", "vigente", "acuerdo_pago", "en_cobro", "retirado", "pagado"] as const;
export type Estado = (typeof ESTADOS)[number];

export const ESTADO_LABEL: Record<Estado, string> = {
  sin_consultar: "Sin verificar",
  vigente: "En proceso",
  acuerdo_pago: "Con acuerdo de pago",
  en_cobro: "En cobro coactivo",
  retirado: "Exitoso",
  pagado: "Pagado",
};

export const estadoLabel = (estado: string) => ESTADO_LABEL[estado as Estado] ?? estado;

/** Nombre largo del resultado favorable, para títulos y fichas. */
export const EXITOSO_LARGO = "Exitoso con derecho de petición";

/** Dejó de figurar, pero aún no consta que fue por el derecho de petición: no cuenta como éxito ni como ahorro. */
export const POR_CONFIRMAR_LABEL = "Exitoso por confirmar";
export const MOTIVO_POR_CONFIRMAR: Record<"traslado" | "figura_por_nit" | "pago_sin_verificar", string> = {
  pago_sin_verificar: "Aún no hay información de pago de este comparendo: hasta verificar que no se pagó, no se cuenta como éxito ni como ahorro.",
  traslado: "La empresa registró el cambio de infractor al conductor: pudo dejar de figurar por el traslado y no por el derecho de petición.",
  figura_por_nit: "La consulta por NIT de la empresa todavía lo muestra pendiente: falta que las dos verificaciones coincidan.",
};
