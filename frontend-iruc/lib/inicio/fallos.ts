/**
 * Fallos, envíos programados, avisos enviados y vencimientos del Inicio (contratos nuevos de core-iruc). Nunca trae ni
 * guarda correos: de los envíos y los avisos solo se lee cuántos son.
 */
import { ApiError, apiFetch } from "../api";
import { finDelDia, inicioDelDia } from "../reportes/periodo";

export interface TotalesFallos {
  consultas: number;
  exitosas: number;
  fallidas: number;
  /** 0 a 100. */
  tasaExito: number;
}
export interface MotivoFallo {
  motivo: string;
  motivoTexto: string;
  cantidad: number;
}
export interface ServicioFallos {
  servicio: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  tasaExito: number;
}
/** Solo el Super Admin recibe proveedores y tiempos; el cliente nunca los ve. */
export interface ProveedorFallos {
  proveedor: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  tasaExito: number;
  duracionPromedioMs: number | null;
  duracionP95Ms: number | null;
}
/** Tiempo de respuesta de un servicio. Solo el Super Admin. */
export interface ServicioDuracion {
  servicio: string;
  consultas: number;
  duracionPromedioMs: number | null;
  duracionP95Ms: number | null;
}

/** Una semana de `GET /reportes/serie-semanal` (solo Super Admin). */
export interface SerieSemana {
  semana: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  ingreso: number;
  costo: number;
  margen: number;
}
/** `disponible` en falso = el servidor todavía no tiene el endpoint (404): el bloque no se pinta. */
export interface SerieSemanal {
  disponible: boolean;
  semanas: SerieSemana[];
}

export interface ReporteFallos {
  global: boolean;
  totales: TotalesFallos;
  porMotivo: MotivoFallo[];
  porServicio: ServicioFallos[];
  porProveedor: ProveedorFallos[] | null;
  masLenta: { servicio: string; duracionMs: number; ocurridoEn: string } | null;
  /** Solo Super Admin; null o ausente si el servidor aún no lo entrega. */
  porServicioDuracion?: ServicioDuracion[] | null;
  /** Solo Super Admin; null o ausente si el servidor aún no lo entrega. */
  porProveedorMotivo?: ProveedorMotivo[] | null;
}

/** Fallos de un proveedor por motivo (solo Super Admin). */
export interface ProveedorMotivo {
  proveedor: string;
  motivo: string;
  motivoTexto: string;
  cantidad: number;
}

/** Una recarga reciente (Super Admin). Nunca lleva datos de contacto. */
export interface RecargaReciente {
  fecha: string;
  tenantId: string;
  cliente: string;
  servicio: string;
  valor: number;
  consultas: number;
}
export interface RecargasRecientesAdmin {
  generadoEn: string;
  total: number;
  truncado: boolean;
  totalMes: number;
  cantidadMes: number;
  recargas: RecargaReciente[];
  /** En falso = el servidor aún no tiene el endpoint (404): el bloque no se pinta. */
  disponible?: boolean;
}

/** Envío programado que no se entregó (Super Admin). */
export interface EnvioFallido {
  consultaId: string;
  nombre: string;
  tenantId: string;
  cliente: string;
  fecha: string;
  estado: string;
}
export interface EnviosFallidos {
  total: number;
  programaciones: EnvioFallido[];
  /** En falso = el servidor aún no tiene el endpoint (404): el bloque no se pinta. */
  disponible?: boolean;
}

export interface EnvioProgramado {
  consultaId: string;
  nombre: string;
  periodicidad: string;
  frecuencia: string;
  hora: string;
  activa: boolean;
  estado: string;
  ultimoEnvio: { fecha: string; entregado: boolean } | null;
  proximoEnvio: string | null;
  /** Cantidad de destinatarios: nunca los correos. */
  destinatarios: number;
  esMia: boolean;
}
export interface ListaEnvios {
  total: number;
  activas: number;
  enPausa: number;
  programaciones: EnvioProgramado[];
}

export interface AvisoEnviado {
  tipo: string;
  tipoTexto: string;
  fecha: string;
  entregado: boolean;
  estado: string;
  /** Cuántos correos; null en avisos antiguos. */
  correos: number | null;
  servicio: string;
  cliente: string;
  tenantId: string;
}
export interface HistorialAvisos {
  total: number;
  truncado: boolean;
  avisos: AvisoEnviado[];
}

/** Habilitación con su vencimiento (GET /habilitaciones, administrador y Super Admin). */
export interface VenceHabilitacion {
  id: string;
  tenantId: string;
  cliente: string;
  servicioNombre: string;
  estado: string;
  fin: string | null;
  diasParaVencer: number | null;
  /** Solo si el servidor ya los entrega; hoy /habilitaciones no los trae. */
  saldo?: number | null;
  alcanzaDias?: number | null;
}
export interface HabilitacionesVencen {
  filas: VenceHabilitacion[];
  /** Hubo más páginas de las que se leyeron. */
  truncado: boolean;
}

export interface RangoFallos {
  desde: string;
  hasta: string;
  tenantId?: string;
}

/** Fuente de datos del Inicio; las pruebas la reemplazan. */
export interface FuenteInicio {
  fallos(rango: RangoFallos, conProveedor: boolean): Promise<ReporteFallos>;
  envios(tenantId?: string): Promise<ListaEnvios>;
  avisos(rango: { desde: string; hasta: string; tenantId?: string }): Promise<HistorialAvisos>;
  vencimientos(): Promise<HabilitacionesVencen>;
  /** Ingreso y costo por semana (Super Admin). 404 = aún no disponible, sin error. */
  serieSemanal(rango: { desde: string; hasta: string; tenantId?: string }): Promise<SerieSemanal>;
  /** Recargas recientes de todas las compañías (Super Admin). `disponible: false` = el servidor aún no lo tiene (404). */
  recargasRecientes(rango: { desde: string; hasta: string; tenantId?: string }): Promise<RecargasRecientesAdmin>;
  /** Envíos programados que fallaron (Super Admin). `disponible: false` = el servidor aún no lo tiene (404). */
  enviosFallidos(rango: { desde: string; hasta: string }): Promise<EnviosFallidos>;
}

async function opcional<T>(f: () => Promise<T>, vacio: T): Promise<T> {
  try {
    return await f();
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return vacio;
    throw e;
  }
}

const TAMANO_HABILITACIONES = 50;
const MAXIMO_PAGINAS_HABILITACIONES = 20;

function rango(r: { desde: string; hasta: string; tenantId?: string }): string {
  const q = new URLSearchParams({ desde: inicioDelDia(r.desde), hasta: finDelDia(r.hasta) });
  if (r.tenantId) q.set("tenantId", r.tenantId);
  return q.toString();
}

export const fuenteInicio: FuenteInicio = {
  async fallos(r, conProveedor) {
    const f = await apiFetch<ReporteFallos>(`/reportes/fallos?${rango(r)}`);
    return {
      global: Boolean(f.global),
      totales: f.totales,
      porMotivo: f.porMotivo ?? [],
      porServicio: f.porServicio ?? [],
      // El cliente no ve proveedores ni tiempos aunque el servidor los mandara.
      porProveedor: conProveedor ? (f.porProveedor ?? null) : null,
      masLenta: conProveedor ? (f.masLenta ?? null) : null,
      porServicioDuracion: conProveedor ? (f.porServicioDuracion ?? null) : null,
      porProveedorMotivo: conProveedor ? (f.porProveedorMotivo ?? null) : null,
    };
  },
  recargasRecientes(r) {
    return opcional<RecargasRecientesAdmin>(
      async () => {
        const x = await apiFetch<RecargasRecientesAdmin>(`/recargas/recientes?${rango(r)}`);
        return {
          generadoEn: x.generadoEn,
          total: x.total ?? 0,
          truncado: Boolean(x.truncado),
          totalMes: x.totalMes ?? 0,
          cantidadMes: x.cantidadMes ?? 0,
          // Solo los campos del contrato: nada más se guarda ni se pinta.
          recargas: (x.recargas ?? []).map((e) => ({
            fecha: e.fecha,
            tenantId: e.tenantId,
            cliente: e.cliente,
            servicio: e.servicio,
            valor: e.valor,
            consultas: e.consultas,
          })),
        };
      },
      { generadoEn: "", total: 0, truncado: false, totalMes: 0, cantidadMes: 0, recargas: [], disponible: false },
    );
  },
  enviosFallidos(r) {
    return opcional<EnviosFallidos>(
      async () => {
        const q = new URLSearchParams({ desde: inicioDelDia(r.desde), hasta: finDelDia(r.hasta) });
        const x = await apiFetch<EnviosFallidos>(`/reportes/programaciones-fallidas?${q.toString()}`);
        return {
          total: x.total ?? 0,
          programaciones: (x.programaciones ?? []).map((e) => ({
            consultaId: e.consultaId,
            nombre: e.nombre,
            tenantId: e.tenantId,
            cliente: e.cliente,
            fecha: e.fecha,
            estado: e.estado,
          })),
        };
      },
      { total: 0, programaciones: [], disponible: false },
    );
  },
  async envios(tenantId) {
    const q = tenantId ? `?${new URLSearchParams({ tenantId }).toString()}` : "";
    const r = await apiFetch<ListaEnvios>(`/reportes/programaciones${q}`);
    return { ...r, programaciones: r.programaciones ?? [] };
  },
  async avisos(r) {
    const a = await apiFetch<HistorialAvisos>(`/avisos/enviados?${rango(r)}`);
    return { total: a.total, truncado: Boolean(a.truncado), avisos: a.avisos ?? [] };
  },
  async serieSemanal(r) {
    try {
      const semanas = await apiFetch<SerieSemana[] | { semanas: SerieSemana[] }>(`/reportes/serie-semanal?${rango(r)}`);
      return { disponible: true, semanas: Array.isArray(semanas) ? semanas : (semanas.semanas ?? []) };
    } catch (e) {
      if (e instanceof ApiError && e.status === 404) return { disponible: false, semanas: [] };
      throw e;
    }
  },
  async vencimientos() {
    const filas: VenceHabilitacion[] = [];
    let truncado = false;
    for (let pagina = 1; pagina <= MAXIMO_PAGINAS_HABILITACIONES; pagina++) {
      const lote = await apiFetch<VenceHabilitacion[]>(`/habilitaciones?pagina=${pagina}&tamano=${TAMANO_HABILITACIONES}`);
      filas.push(...lote);
      if (lote.length < TAMANO_HABILITACIONES) break;
      truncado = pagina === MAXIMO_PAGINAS_HABILITACIONES;
    }
    return { filas, truncado };
  },
};

// ---------- Lógica pura ----------

const TEXTO_MOTIVO: Record<string, string> = {
  proveedor_sin_respuesta: "El proveedor no respondió",
  dato_no_encontrado: "Dato no encontrado",
  dato_invalido: "Dato inválido",
  credencial_rechazada: "Credencial rechazada",
  respuesta_inesperada: "Respuesta inesperada",
  otro: "Otro motivo",
  sin_motivo: "Sin motivo registrado",
};
export const SIN_MOTIVO = "Sin motivo registrado";

/** Motivo en español claro. El texto del servidor manda; sin él se traduce el código; sin ninguno, «Sin motivo registrado». */
export function textoMotivo(motivo?: string | null, motivoTexto?: string | null): string {
  if (!motivo || motivo === "sin_motivo") return SIN_MOTIVO;
  return motivoTexto?.trim() || TEXTO_MOTIVO[motivo] || TEXTO_MOTIVO.otro;
}

export type EstadoProveedor = "normal" | "atencion" | "degradado";
/** Normal desde 95 %; atención de 90 % a menos de 95 %; degradado por debajo de 90 %. */
export const UMBRAL_NORMAL = 95;
export const UMBRAL_ATENCION = 90;
export function estadoProveedor(tasaExito: number): EstadoProveedor {
  if (tasaExito >= UMBRAL_NORMAL) return "normal";
  if (tasaExito >= UMBRAL_ATENCION) return "atencion";
  return "degradado";
}

/** Consultas en el periodo para dar por confiable la tasa de un proveedor. */
export const MIN_CONSULTAS_PROVEEDOR = 20;
/** Fallos de hoy desde los cuales se avisa. */
export const MIN_FALLOS_ALERTA = 5;
/** Días de base para «lo normal». */
export const DIAS_BASE_FALLOS = 29;

/**
 * Promedio diario de fallos de los días anteriores a hoy dentro de los últimos 30 (redondeado). Null si en esos días
 * no hubo consultas: sin base no se dice «lo normal».
 */
export function promedioDiarioFallos(totales: Pick<TotalesFallos, "consultas" | "fallidas">, fallosHoy: number, consultasHoy: number): number | null {
  const consultasBase = totales.consultas - consultasHoy;
  if (consultasBase <= 0) return null;
  return Math.round(Math.max(0, totales.fallidas - fallosHoy) / DIAS_BASE_FALLOS);
}

/** Peligro si hoy hubo 5 o más fallos y al menos el doble de lo normal (o 5 o más sin base). */
export function fallosAltos(hoy: number, normal: number | null): boolean {
  if (hoy < MIN_FALLOS_ALERTA) return false;
  return normal === null || hoy >= 2 * normal;
}

/** Segundos con un decimal: 6800 → «6,8 s». */
export function segundos(ms: number | null | undefined): string {
  return ms == null ? "—" : `${(ms / 1000).toFixed(1).replace(".", ",")} s`;
}

/** Días de saldo desde los cuales un cupo entra a «Cupos por vencer» aunque su vencimiento sea lejano. */
export const ALCANZA_AVISO = 14;
export const ALCANZA_PELIGRO = 7;

export type FilaPorVencer = VenceHabilitacion & { dias: number | null };

/**
 * Cupos por vencer, lo más urgente primero. Entran los que vencen (los ya vencidos y los que no vencen quedan fuera) y
 * los que alcanzan 14 días o menos aunque su vencimiento sea lejano. La urgencia es el menor entre ambos.
 */
export function porVencer(filas: VenceHabilitacion[], hoy: string, tenantId?: string): FilaPorVencer[] {
  const dia = (iso: string) => Math.round((Date.parse(`${iso.slice(0, 10)}T00:00:00Z`) - Date.parse(`${hoy}T00:00:00Z`)) / 86_400_000);
  const urgencia = (f: FilaPorVencer) => Math.min(f.dias ?? Infinity, f.alcanzaDias ?? Infinity);
  return filas
    .filter((f) => !tenantId || f.tenantId === tenantId)
    .map((f): FilaPorVencer => ({ ...f, dias: f.fin ? (f.diasParaVencer ?? dia(f.fin)) : null }))
    .filter((f) => (f.dias !== null && f.dias >= 0) || (f.alcanzaDias != null && f.alcanzaDias <= ALCANZA_AVISO))
    .sort((a, b) => urgencia(a) - urgencia(b));
}

/** Por compañía, el menor `alcanzaDias` entre sus servicios no agotados y con consumo, si es de 14 días o menos (para «Para llamar hoy»). */
export function alcanzanPoco(filas: VenceHabilitacion[], tenantId?: string): { tenantId: string; cliente: string; dias: number }[] {
  const mapa = new Map<string, { tenantId: string; cliente: string; dias: number }>();
  for (const f of filas) {
    // 0 días o saldo en 0 es un servicio agotado (ya tiene su renglón); sin consumo no hay ritmo (alcanzaDias null).
    if (f.alcanzaDias == null || f.alcanzaDias > ALCANZA_AVISO || f.alcanzaDias <= 0) continue;
    if (f.saldo != null && f.saldo <= 0) continue;
    if (tenantId && f.tenantId !== tenantId) continue;
    const previo = mapa.get(f.tenantId);
    if (!previo || f.alcanzaDias < previo.dias) mapa.set(f.tenantId, { tenantId: f.tenantId, cliente: f.cliente, dias: f.alcanzaDias });
  }
  return [...mapa.values()].sort((a, b) => a.dias - b.dias);
}
