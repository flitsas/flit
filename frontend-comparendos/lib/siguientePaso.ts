// Frente 4: lo que la pantalla decide sobre el «siguiente paso» que calcula el servidor: el tono, el botón (según
// permiso y capacidad de la empresa) y la línea de contexto. Nunca es consejo legal: solo hechos del sistema y a dónde ir.
import type { StatusTone } from "@flit/ui";
import { P } from "@/lib/nav";
import { capacidades, tienePermiso, type SesionComparendos } from "@/lib/sesion";
import type { CodigoSiguientePaso, DetalleComparendo, UrgenciaPaso } from "@/lib/tipos";

export const URGENCIA: Record<UrgenciaPaso, { texto: string; tono: StatusTone }> = {
  Urgente: { texto: "Urgente", tono: "danger" },
  Pronto: { texto: "Pronto", tono: "warning" },
  Revisar: { texto: "Revisar", tono: "info" },
  AlDia: { texto: "Al día", tono: "success" },
};

/** Qué acción se resalta al llegar: el bloque de la sección donde ya vive (la cabecera para el aviso). */
export type DestinoPaso = "aviso" | "contraventor" | "cambio" | "dp" | "pago";

interface Regla {
  etiqueta: string;
  destino: DestinoPaso;
  /** Permiso que pide la acción de destino (null = solo ver). */
  permiso: string | null;
  /** Capacidad de la empresa que pide (null = ninguna). */
  capacidad: "derechosPeticion" | "cambioContraventor" | null;
}

const REGLAS: Partial<Record<CodigoSiguientePaso, Regla>> = {
  RevisarRespuestaCorreo: { etiqueta: "Revisar respuesta", destino: "dp", permiso: P.dpResponder, capacidad: "derechosPeticion" },
  ReintentarEnvioDp: { etiqueta: "Reintentar envío", destino: "dp", permiso: P.dpEnviar, capacidad: "derechosPeticion" },
  ConfirmarFavorable: { etiqueta: "Confirmar", destino: "dp", permiso: P.dpResponder, capacidad: "derechosPeticion" },
  RevisarRechazoCambio: { etiqueta: "Revisar y volver a solicitar", destino: "cambio", permiso: P.cambioSolicitar, capacidad: "cambioContraventor" },
  AsignarConductorDescuento: { etiqueta: "Asignar conductor", destino: "contraventor", permiso: P.contraventorAsignar, capacidad: null },
  SolicitarCambioDescuento: { etiqueta: "Solicitar cambio", destino: "cambio", permiso: P.cambioSolicitar, capacidad: "cambioContraventor" },
  AsignarConductor: { etiqueta: "Asignar o consultar", destino: "contraventor", permiso: P.contraventorAsignar, capacidad: null },
  EnviarAviso: { etiqueta: "Enviar aviso", destino: "aviso", permiso: P.avisosEnviar, capacidad: null },
  OrganismoSinResponder: { etiqueta: "Registrar respuesta", destino: "dp", permiso: P.dpResponder, capacidad: "derechosPeticion" },
  CobroCoactivo: { etiqueta: "Ver pago", destino: "pago", permiso: null, capacidad: null },
};

/** El botón de la tarjeta, o null si no hay acción, es solo lectura (superadmin) o falta el permiso o la capacidad. */
export function botonDelPaso(
  codigo: CodigoSiguientePaso,
  seccion: string,
  sesion: SesionComparendos | null,
  soloLectura: boolean,
): { etiqueta: string; destino: DestinoPaso } | null {
  const r = REGLAS[codigo];
  if (!r || seccion === "Ninguna" || soloLectura) return null;
  if (r.capacidad && !capacidades(sesion)[r.capacidad]) return null;
  if (r.permiso && !tienePermiso(sesion, r.permiso)) return null;
  return { etiqueta: r.etiqueta, destino: r.destino };
}

/** «1 día» / «2 días»: la concordancia de los conteos que arma la pantalla. */
export const diasTexto = (n: number) => `${n} ${n === 1 ? "día" : "días"}`;

/** Una línea de contexto con datos que ya trae el detalle; null si no hay nada que sumar al texto del paso. */
export function contextoDelPaso(d: DetalleComparendo, fecha: (v: string | null | undefined) => string): string | null {
  const p = d.siguientePaso;
  if (!p) return null;
  switch (p.codigo) {
    case "ReintentarEnvioDp":
    case "RevisarRespuestaCorreo":
    case "ConfirmarFavorable":
      return d.dp ? `Derecho de petición ${d.dp.radicado}.` : null;
    case "OrganismoSinResponder":
      return d.dp?.fechaLimiteRespuestaOt ? `El plazo de respuesta venció el ${fecha(d.dp.fechaLimiteRespuestaOt)}.` : null;
    case "AsignarConductorDescuento":
    case "SolicitarCambioDescuento":
      return d.situacion.finDescuentoVigente ? `El descuento termina el ${fecha(d.situacion.finDescuentoVigente)}${p.dias !== null ? ` (${diasTexto(p.dias)} hábiles)` : ""}.` : null;
    default:
      return null;
  }
}
