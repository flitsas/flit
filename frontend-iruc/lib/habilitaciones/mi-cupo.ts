/**
 * «Mi cupo» (administrador de la compañía): saldo, precio y vencimiento por servicio, e historial de recargas.
 * Contrato: GET /habilitaciones/mi-cupo y GET /habilitaciones/mi-cupo/recargas. Los campos pueden faltar o venir nulos.
 */
import { apiFetch } from "../api";
import { finDelDia, inicioDelDia } from "../reportes/periodo";

export interface CupoServicio {
  habilitacionId: string;
  servicioCodigo: string;
  servicioNombre: string;
  estado?: string | null;
  /** Pesos disponibles. */
  saldo?: number | null;
  /** Consultas que se pueden hacer todavía. */
  cuposDisponibles?: number | null;
  precioUnitario?: number | null;
  periodoInicio?: string | null;
  periodoFin?: string | null;
  diasParaVencer?: number | null;
  /** Días que alcanza el cupo al ritmo de consumo actual; null si no hay datos suficientes. */
  alcanzaDias?: number | null;
}

export interface MiCupo {
  servicios: CupoServicio[];
}

export interface Recarga {
  id: string;
  fecha: string;
  servicioCodigo: string;
  servicioNombre: string;
  valorPagado: number;
  cupos: number;
  precioUnitario?: number | null;
  saldoAnterior?: number | null;
  saldoNuevo?: number | null;
}

export interface PaginaRecargas {
  total: number;
  pagina: number;
  tamano: number;
  filas: Recarga[];
}

export interface FiltroRecargas {
  /** Día YYYY-MM-DD (incluido). */
  desde?: string;
  hasta?: string;
  pagina: number;
  tamano: number;
}

export interface MiCupoRepositorio {
  cupo(): Promise<MiCupo>;
  recargas(filtro: FiltroRecargas): Promise<PaginaRecargas>;
}

export const miCupo: MiCupoRepositorio = {
  async cupo() {
    const r = await apiFetch<MiCupo>("/habilitaciones/mi-cupo");
    return { servicios: r?.servicios ?? [] };
  },
  async recargas(filtro) {
    const q = new URLSearchParams();
    if (filtro.desde) q.set("desde", inicioDelDia(filtro.desde));
    if (filtro.hasta) q.set("hasta", finDelDia(filtro.hasta));
    q.set("pagina", String(filtro.pagina));
    q.set("tamano", String(filtro.tamano));
    const r = await apiFetch<PaginaRecargas>(`/habilitaciones/mi-cupo/recargas?${q.toString()}`);
    return { total: r?.total ?? 0, pagina: r?.pagina ?? filtro.pagina, tamano: r?.tamano ?? filtro.tamano, filas: r?.filas ?? [] };
  },
};

const TAMANO_EXPORTE = 50;

/** Todas las recargas del filtro, recorriendo las páginas del servidor (igual que el Excel de la consulta personalizada). */
export async function todasLasRecargas(repo: MiCupoRepositorio, filtro: { desde?: string; hasta?: string }): Promise<Recarga[]> {
  const filas = new Map<string, Recarga>();
  for (let pagina = 1; ; pagina++) {
    const r = await repo.recargas({ ...filtro, pagina, tamano: TAMANO_EXPORTE });
    for (const f of r.filas) filas.set(f.id, f);
    if (r.filas.length === 0 || pagina * TAMANO_EXPORTE >= r.total) return [...filas.values()];
  }
}

/** Días que faltan para vencer; con 15 o menos se avisa en color. */
export const DIAS_ALERTA_VENCIMIENTO = 15;
