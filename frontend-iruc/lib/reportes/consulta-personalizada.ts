/**
 * Consulta personalizada de IRUC (Feature #15162): contrato de `POST /api/v1/iruc/reportes/consulta-personalizada`
 * (HU #15164) y los filtros tal como los edita la pantalla.
 */
import { apiFetch } from "../api";
import { rangoDePeriodoRapido } from "../exportar/descarga";

/** Lista cerrada de campos, en el orden en que los devuelve el servidor. */
export const CAMPOS = ["fecha", "servicio", "resultado", "quienConsulto", "placa", "desde", "valorCobrado", "compania", "motivo", "ciclo", "duracion", "proveedor", "costoProveedor", "margen"] as const;
export type Campo = (typeof CAMPOS)[number];

export const TEXTO_CAMPO: Record<Campo, string> = {
  fecha: "Fecha",
  servicio: "Servicio",
  resultado: "Resultado",
  quienConsulto: "Quién consultó",
  placa: "Placa",
  desde: "Desde",
  valorCobrado: "Valor cobrado",
  compania: "Compañía",
  motivo: "Motivo",
  ciclo: "Ciclo",
  duracion: "Duración",
  proveedor: "Proveedor",
  costoProveedor: "Costo del proveedor",
  margen: "Margen",
};

/** Campos que solo se ofrecen (y se piden) a quien ve dinero: el servidor no los entrega a nadie más. */
export const CAMPOS_DE_DINERO: readonly Campo[] = ["valorCobrado", "ciclo"];

/** Campos que solo ve el Super Admin de FLIT (la compañía, el rendimiento y el costo del proveedor). */
export const CAMPOS_SOLO_SUPER_ADMIN: readonly Campo[] = ["compania", "duracion", "proveedor", "costoProveedor", "margen"];

/** Campos de pesos (se alinean a la derecha y en el Excel van como número). */
export const CAMPOS_EN_PESOS: readonly Campo[] = ["valorCobrado", "costoProveedor", "margen"];

/** Campos que ofrece la pantalla según quién la usa: lo propio del Super Admin solo para él, el dinero solo para quien lo ve. */
export function camposDisponibles(superAdmin: boolean, verDinero: boolean): Campo[] {
  return CAMPOS.filter((c) => (superAdmin || !CAMPOS_SOLO_SUPER_ADMIN.includes(c)) && (verDinero || !CAMPOS_DE_DINERO.includes(c)));
}

/** La duración llega en milisegundos: «850 ms», «1,2 s», «2 min 5 s». */
export function formatearDuracion(ms: number): string {
  if (ms < 1000) return `${Math.round(ms)} ms`;
  const seg = ms / 1000;
  if (seg < 60) return `${new Intl.NumberFormat("es-CO", { maximumFractionDigits: 1 }).format(seg)} s`;
  const min = Math.floor(seg / 60);
  const resto = Math.round(seg - min * 60);
  return resto === 60 ? `${min + 1} min` : resto ? `${min} min ${resto} s` : `${min} min`;
}

export type Periodo = "hoy" | "7dias" | "30dias" | "todo" | "propio";
export type Resultado = "Exitosa" | "Fallida";
export type Orden = "fecha" | "servicio" | "usuario" | "motivo" | "ciclo" | "proveedor";

/** Cómo se dice el orden en el chip de una consulta guardada o del sistema. */
export const TEXTO_ORDEN: Record<Orden, string> = {
  fecha: "Ordenadas por fecha",
  servicio: "Ordenadas por servicio",
  usuario: "Ordenadas por persona",
  motivo: "Ordenadas por motivo",
  ciclo: "Ordenadas por ciclo",
  proveedor: "Ordenadas por proveedor",
};

/** Filtros como viajan al servidor (y como se guardan en «Mis consultas»). */
export interface FiltrosApi {
  tenantId?: string | null;
  periodo?: Periodo | null;
  desde?: string | null;
  hasta?: string | null;
  servicios?: string[] | null;
  resultados?: Resultado[] | null;
  placas?: string | null;
  /** Ids de quienes consultaron (solo administrador de compañía y Super Admin). */
  usuarios?: string[] | null;
  /** Códigos de origen («Portal web», «Integración API»…). */
  origenes?: string[] | null;
  /** Códigos del motivo del fallo. */
  motivos?: string[] | null;
  /** Códigos de proveedor (solo Super Admin). */
  proveedores?: string[] | null;
  orden?: Orden | null;
}

export interface FilaPersonalizada {
  id: string;
  fecha?: string | null;
  servicio?: string | null;
  resultado?: Resultado | null;
  quienConsulto?: string | null;
  placa?: string | null;
  /** Origen legible de la consulta («Portal web», «Integración API»). */
  desde?: string | null;
  /** Pesos cobrados (0 si falló). Ausente o null si quien consulta no ve dinero. */
  valorCobrado?: number | null;
  compania?: string | null;
  /** Por qué falló (o el texto del motivo de la consulta). */
  motivo?: string | null;
  /** Ciclo de facturación de la consulta (administrador de compañía y Super Admin). */
  ciclo?: string | null;
  /** Milisegundos que tardó (solo Super Admin). */
  duracion?: number | null;
  proveedor?: string | null;
  /** Pesos que cobró el proveedor (solo Super Admin). */
  costoProveedor?: number | null;
  /** Valor cobrado menos costo del proveedor, en pesos (solo Super Admin). */
  margen?: number | null;
}

export interface SolicitudConsulta {
  filtros: FiltrosApi;
  campos: readonly Campo[];
  pagina: number;
  tamano: number;
}

export interface RespuestaPersonalizada {
  total: number;
  pagina: number;
  tamano: number;
  filas: FilaPersonalizada[];
  /** Pesos cobrados sobre TODO el filtro (no solo la página). null o ausente si no se ve dinero. */
  totalCobrado?: number | null;
  /** Pesos que cobraron los proveedores sobre TODO el filtro (solo Super Admin). */
  totalCosto?: number | null;
  /** Margen sobre TODO el filtro (solo Super Admin). */
  totalMargen?: number | null;
}

export interface OpcionesConsulta {
  usuarios: { id: string; nombre: string }[];
  origenes: { codigo: string; texto: string }[];
  motivos: { codigo: string; texto: string }[];
  proveedores: { codigo: string; texto: string }[];
}

export interface OpcionesConsultaRepositorio {
  opciones(tenantId?: string): Promise<OpcionesConsulta>;
}

/** Lo que falte en la respuesta se toma como «sin opciones»: la pantalla nunca se rompe por esto. */
export const opcionesConsulta: OpcionesConsultaRepositorio = {
  opciones: async (tenantId) => {
    const r = await apiFetch<Partial<OpcionesConsulta> | null>(`/reportes/consulta-personalizada/opciones${tenantId ? `?tenantId=${encodeURIComponent(tenantId)}` : ""}`);
    return { usuarios: r?.usuarios ?? [], origenes: r?.origenes ?? [], motivos: r?.motivos ?? [], proveedores: r?.proveedores ?? [] };
  },
};

export interface ConsultaPersonalizadaRepositorio {
  ejecutar(solicitud: SolicitudConsulta): Promise<RespuestaPersonalizada>;
}

export const consultaPersonalizada: ConsultaPersonalizadaRepositorio = {
  ejecutar: (solicitud) => apiFetch<RespuestaPersonalizada>("/reportes/consulta-personalizada", { method: "POST", body: solicitud }),
};

/** Filtros del formulario. `resultados` y `orden` no tienen control propio: solo llegan de una consulta guardada. */
export interface FiltrosPantalla {
  tenantId: string;
  periodo: Periodo;
  desde: string;
  hasta: string;
  servicios: string[];
  placas: string;
  resultados: Resultado[];
  usuarios: string[];
  origenes: string[];
  motivos: string[];
  proveedores: string[];
  orden: Orden | null;
}

export const FILTROS_INICIALES: FiltrosPantalla = {
  tenantId: "",
  periodo: "todo",
  desde: "",
  hasta: "",
  servicios: [],
  placas: "",
  resultados: [],
  usuarios: [],
  origenes: [],
  motivos: [],
  proveedores: [],
  orden: null,
};

/** Las fechas solo viajan con «Rango propio»: los demás periodos los calcula el servidor al ejecutar (hora de Colombia). */
export function filtrosParaApi(f: FiltrosPantalla, superAdmin: boolean, verDinero: boolean = superAdmin): FiltrosApi {
  const propio = f.periodo === "propio";
  return {
    ...(superAdmin && f.tenantId ? { tenantId: f.tenantId } : {}),
    periodo: f.periodo,
    ...(propio && f.desde ? { desde: f.desde } : {}),
    ...(propio && f.hasta ? { hasta: f.hasta } : {}),
    ...(f.servicios.length ? { servicios: f.servicios } : {}),
    ...(f.resultados.length ? { resultados: f.resultados } : {}),
    ...(f.placas.trim() ? { placas: f.placas.trim() } : {}),
    // Lo que el rol no ve no se pide, aunque venga en una consulta guardada.
    ...(verDinero && f.usuarios.length ? { usuarios: f.usuarios } : {}),
    ...(f.origenes.length ? { origenes: f.origenes } : {}),
    ...(f.motivos.length ? { motivos: f.motivos } : {}),
    ...(superAdmin && f.proveedores.length ? { proveedores: f.proveedores } : {}),
    ...(f.orden ? { orden: f.orden } : {}),
  };
}

export function filtrosDesdeApi(f: FiltrosApi): FiltrosPantalla {
  const periodo: Periodo = f.periodo ?? (f.desde || f.hasta ? "propio" : "todo");
  const rango = periodo === "propio" ? { desde: f.desde ?? "", hasta: f.hasta ?? "" } : rangoDePeriodoRapido(periodo);
  return {
    tenantId: f.tenantId ?? "",
    periodo,
    ...rango,
    servicios: f.servicios ?? [],
    placas: f.placas ?? "",
    resultados: f.resultados ?? [],
    usuarios: f.usuarios ?? [],
    origenes: f.origenes ?? [],
    motivos: f.motivos ?? [],
    proveedores: f.proveedores ?? [],
    orden: f.orden ?? null,
  };
}

/** «Mis consultas» (HU #15165): las 3 del sistema (solo lectura) y las propias de la persona. */
export interface ConsultaGuardada {
  id: string;
  nombre: string;
  tipo: "Sistema" | "Propia";
  soloLectura: boolean;
  filtros: FiltrosApi;
  campos: Campo[];
}

export interface GuardarConsulta {
  nombre: string;
  filtros: FiltrosApi;
  campos: readonly Campo[];
}

export interface MisConsultasRepositorio {
  listar(): Promise<ConsultaGuardada[]>;
  crear(consulta: GuardarConsulta): Promise<ConsultaGuardada>;
  actualizar(id: string, consulta: GuardarConsulta): Promise<ConsultaGuardada>;
  borrar(id: string): Promise<void>;
}

const RUTA_GUARDADAS = "/reportes/consultas-guardadas";

export const misConsultas: MisConsultasRepositorio = {
  listar: async () => (await apiFetch<{ consultas: ConsultaGuardada[] }>(RUTA_GUARDADAS)).consultas,
  crear: (consulta) => apiFetch<ConsultaGuardada>(RUTA_GUARDADAS, { method: "POST", body: consulta }),
  actualizar: (id, consulta) => apiFetch<ConsultaGuardada>(`${RUTA_GUARDADAS}/${encodeURIComponent(id)}`, { method: "PUT", body: consulta }),
  borrar: (id) => apiFetch<void>(`${RUTA_GUARDADAS}/${encodeURIComponent(id)}`, { method: "DELETE" }),
};
