/**
 * Consulta personalizada de IRUC (Feature #15162): contrato de `POST /api/v1/iruc/reportes/consulta-personalizada`
 * (HU #15164) y los filtros tal como los edita la pantalla.
 */
import { apiFetch } from "../api";
import { rangoDePeriodoRapido } from "../exportar/descarga";

/** Lista cerrada de campos, en el orden en que los devuelve el servidor. */
export const CAMPOS = ["fecha", "servicio", "resultado", "quienConsulto", "placa", "desde", "valorCobrado", "compania"] as const;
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
};

/** Campos que solo se ofrecen (y se piden) a quien ve dinero: el servidor no los entrega a nadie más. */
export const CAMPOS_DE_DINERO: readonly Campo[] = ["valorCobrado"];

/** Campos que ofrece la pantalla según quién la usa: la compañía solo para el Super Admin, el dinero solo para quien lo ve. */
export function camposDisponibles(superAdmin: boolean, verDinero: boolean): Campo[] {
  return CAMPOS.filter((c) => (superAdmin || c !== "compania") && (verDinero || !CAMPOS_DE_DINERO.includes(c)));
}

export type Periodo = "hoy" | "7dias" | "30dias" | "todo" | "propio";
export type Resultado = "Exitosa" | "Fallida";
export type Orden = "fecha" | "servicio";

/** Filtros como viajan al servidor (y como se guardan en «Mis consultas»). */
export interface FiltrosApi {
  tenantId?: string | null;
  periodo?: Periodo | null;
  desde?: string | null;
  hasta?: string | null;
  servicios?: string[] | null;
  resultados?: Resultado[] | null;
  placas?: string | null;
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
}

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
  orden: null,
};

/** Las fechas solo viajan con «Rango propio»: los demás periodos los calcula el servidor al ejecutar (hora de Colombia). */
export function filtrosParaApi(f: FiltrosPantalla, superAdmin: boolean): FiltrosApi {
  const propio = f.periodo === "propio";
  return {
    ...(superAdmin && f.tenantId ? { tenantId: f.tenantId } : {}),
    periodo: f.periodo,
    ...(propio && f.desde ? { desde: f.desde } : {}),
    ...(propio && f.hasta ? { hasta: f.hasta } : {}),
    ...(f.servicios.length ? { servicios: f.servicios } : {}),
    ...(f.resultados.length ? { resultados: f.resultados } : {}),
    ...(f.placas.trim() ? { placas: f.placas.trim() } : {}),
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
