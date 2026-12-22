/** Pilares de comparendos e impuesto de una placa (Fase 1 de los monitores): lo que informan Comparendos e Impuestos a Flotas. */
export type EstadoPilar = "ok" | "sin_producto" | "sin_dato" | "no_disponible";

export interface PilarComparendos {
  estado: EstadoPilar;
  pendientes: number;
  valor: number;
  coactivo: number;
  consultadoEn?: string | null;
  modalidadCobro?: string | null;
  organismoTransito?: string | null;
}

export interface PilarImpuesto {
  estado: EstadoPilar;
  situacion: string | null;
  conDeuda: boolean;
  total: number | null;
  consultadoEn?: string | null;
  departamentoCodigo?: string | null;
  departamentoNombre?: string | null;
}

export interface ExposicionFlota {
  estadoComparendos: EstadoPilar;
  estadoImpuesto: EstadoPilar;
  evaluadas: number;
  truncada: boolean;
  placasConComparendos: number;
  comparendosPendientes: number;
  valorComparendos: number;
  comparendosCoactivo: number;
  placasConDeudaImpuesto: number;
  placasImpuestoCoactivo: number;
  totalImpuesto: number;
}

export type RespuestaExposicion = { habilitado: false } | { habilitado: true; exposicion: ExposicionFlota };

export type Tono = "danger" | "warning" | "success" | "neutral";

export const pesos = (n: number) => new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(n);

/** Por qué un pilar no trae cifras. «Sin producto» no es cero: la compañía no tiene ese producto activo. */
export const MOTIVO_SIN_CIFRAS: Record<Exclude<EstadoPilar, "ok">, string> = {
  sin_producto: "Producto no activo",
  sin_dato: "Placa sin consulta",
  no_disponible: "No disponible",
};

export function textoComparendos(p: PilarComparendos | null | undefined): { tono: Tono; texto: string; detalle: string | null } {
  if (!p) return { tono: "neutral", texto: "—", detalle: null };
  if (p.estado !== "ok") return { tono: "neutral", texto: MOTIVO_SIN_CIFRAS[p.estado], detalle: null };
  if (p.pendientes === 0) return { tono: "success", texto: "Sin pendientes", detalle: null };
  return {
    tono: p.coactivo > 0 ? "danger" : "warning",
    texto: `${p.pendientes} · ${pesos(p.valor)}`,
    detalle: [p.coactivo > 0 ? `${p.coactivo} en cobro coactivo` : null, p.consultadoEn ? `consulta externa del ${p.consultadoEn.slice(0, 10)}` : null].filter(Boolean).join(" · ") || null,
  };
}

const SITUACION: Record<string, { tono: Tono; texto: string }> = {
  CON_DEUDA: { tono: "warning", texto: "Con deuda" },
  COACTIVO: { tono: "danger", texto: "Cobro coactivo" },
  AL_DIA: { tono: "success", texto: "Al día" },
  SIN_OBLIGACION: { tono: "success", texto: "Sin obligación" },
  SIN_INFORMACION: { tono: "neutral", texto: "Sin información" },
  SIN_COBERTURA: { tono: "neutral", texto: "Sin cobertura" },
  EN_CURSO: { tono: "neutral", texto: "Consultando" },
  NO_APLICA: { tono: "neutral", texto: "No aplica" },
};

export function textoImpuesto(p: PilarImpuesto | null | undefined): { tono: Tono; texto: string; detalle: string | null } {
  if (!p) return { tono: "neutral", texto: "—", detalle: null };
  if (p.estado !== "ok") return { tono: "neutral", texto: MOTIVO_SIN_CIFRAS[p.estado], detalle: null };
  const s = (p.situacion && SITUACION[p.situacion]) || { tono: "neutral" as Tono, texto: p.situacion ?? "Sin información" };
  return { tono: s.tono, texto: s.texto, detalle: p.conDeuda && p.total ? pesos(p.total) : null };
}

/** Cifra y pie de las tarjetas de exposición de la flota. */
export function tarjetasExposicion(e: ExposicionFlota) {
  const parcial = e.truncada ? ` · primeras ${e.evaluadas.toLocaleString("es-CO")} placas` : "";
  const comparendos =
    e.estadoComparendos === "ok"
      ? { cifra: pesos(e.valorComparendos), pie: `${e.comparendosPendientes} pendientes en ${e.placasConComparendos} vehículos · ${e.comparendosCoactivo} en coactivo${parcial}` }
      : { cifra: "—", pie: MOTIVO_SIN_CIFRAS[e.estadoComparendos as Exclude<EstadoPilar, "ok">] };
  const impuesto =
    e.estadoImpuesto === "ok"
      ? { cifra: String(e.placasConDeudaImpuesto), pie: `${pesos(e.totalImpuesto)} por pagar · ${e.placasImpuestoCoactivo} en coactivo${parcial}` }
      : { cifra: "—", pie: MOTIVO_SIN_CIFRAS[e.estadoImpuesto as Exclude<EstadoPilar, "ok">] };
  return { comparendos, impuesto };
}
