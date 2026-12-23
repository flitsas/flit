// Frente 4: lo que la línea de tiempo calcula en pantalla (el servidor y el PDF no cambian): el «Resultado» del DP y la
// agrupación de eventos que se repiten seguidos. Funciones puras.
import { diaColombia } from "@/lib/format/date";
import { SENTIDO_POR_CONFIRMAR, SENTIDO_SIN_FONDO } from "@/lib/dp";
import { estadoDp } from "@/lib/etiquetas";
import type { StatusTone } from "@flit/ui";
import type { DetalleComparendo, EventoTimeline } from "@/lib/tipos";

/** Tipos que, si se repiten seguidos, se agrupan en una sola línea. */
export const EVENTOS_AGRUPABLES: ReadonlySet<string> = new Set(["PlazosCalculados", "ContraventorConsultado", "DatosActualizados", "ComunicacionEstado"]);

export interface GrupoEventos {
  tipo: string;
  /** Del más reciente al más antiguo (el orden de la lista). */
  eventos: EventoTimeline[];
}

/** Une los eventos CONSECUTIVOS del mismo tipo agrupable y con la misma descripción (así un rebote nunca queda tapado por entregas) (de 2 en adelante); lo demás queda suelto, con su orden. */
export function agruparEventos(eventos: readonly EventoTimeline[]): GrupoEventos[] {
  const salida: GrupoEventos[] = [];
  for (const e of eventos) {
    const ultimo = salida[salida.length - 1];
    if (ultimo && ultimo.tipo === e.tipo && EVENTOS_AGRUPABLES.has(e.tipo) && ultimo.eventos[0].descripcion === e.descripcion && ultimo.eventos[0].relacionadoId === e.relacionadoId) ultimo.eventos.push(e);
    else salida.push({ tipo: e.tipo, eventos: [e] });
  }
  return salida;
}

export interface ResultadoDp {
  /** «Favorable», «Favorable por confirmar», «Desfavorable», «Enviado, sin respuesta»… */
  estado: string;
  tono: StatusTone;
  radicadoEn: string | null;
  respondidoEn: string | null;
  /** Días de la radicación a la respuesta (calendario de Colombia); null si falta alguna fecha. */
  dias: number | null;
  /** Contestó sin resolver lo pedido: la respuesta no cierra nada. */
  sigueEsperando: boolean;
  /** Solo con el favorable confirmado: el valor del comparendo al radicar. */
  ahorro: number | null;
}

const MS_DIA = 86_400_000;

type DetalleParaResultado = Pick<DetalleComparendo, "dp">;

/** El resumen del DP para el encabezado de la línea de tiempo; null si el comparendo no tiene DP. */
export function resultadoDelDp(d: DetalleParaResultado): ResultadoDp | null {
  const dp = d.dp;
  if (!dp) return null;
  const r = dp.respuesta;
  const radicadoEn = dp.fechaRadicacion;
  const respondidoEn = r?.respuestaFecha ?? null;
  let dias: number | null = null;
  if (radicadoEn && respondidoEn) {
    const n = Math.round((Date.parse(`${diaColombia(respondidoEn)}T00:00:00Z`) - Date.parse(`${diaColombia(radicadoEn)}T00:00:00Z`)) / MS_DIA);
    dias = Number.isFinite(n) && n >= 0 ? n : null;
  }
  let estado: string;
  let tono: StatusTone;
  if (r) {
    if (r.sentido === SENTIDO_POR_CONFIRMAR) [estado, tono] = ["Favorable por confirmar", "warning"];
    else if (r.sentido === "Favorable") [estado, tono] = ["Favorable confirmado", "success"];
    else if (r.sentido === "Desfavorable") [estado, tono] = ["Desfavorable", "danger"];
    else if (r.sentido === SENTIDO_SIN_FONDO) [estado, tono] = ["Sin respuesta de fondo", "warning"];
    else [estado, tono] = ["Respondido", "success"];
  } else if (dp.estado === "EnvioFallido") [estado, tono] = ["No se pudo enviar", "danger"];
  else if (dp.estado === "Enviando") [estado, tono] = ["Enviándose", "info"];
  else if (dp.estado === "Enviado") [estado, tono] = ["Enviado, sin respuesta", "info"];
  else {
    // Un estado no previsto se muestra tal cual lo dice el servidor, sin forzarlo a «Enviado».
    const e = estadoDp(dp.estado);
    [estado, tono] = [e.texto, e.tono];
  }
  // El ahorro solo con el favorable confirmado (Samuel, 2026-12-15): nunca con el «por confirmar».
  const ahorro = r?.sentido === "Favorable" && typeof dp.valorAlRadicar === "number" && dp.valorAlRadicar > 0 ? dp.valorAlRadicar : null;
  return { estado, tono, radicadoEn, respondidoEn, dias, sigueEsperando: r?.sentido === SENTIDO_SIN_FONDO, ahorro };
}
