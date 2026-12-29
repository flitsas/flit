// Seguimiento diario (épica #15278). Espejo de SeguimientoDtos.cs.
import type { Etiqueta } from "@/lib/etiquetas";

export type EstadoRonda = "Bien" | "ConFallas" | "NoRespondio" | "EnCurso" | "Pendiente" | "NoCorrio";

export interface Ronda {
  cuando: string;
  fuente: string;
  estado: EstadoRonda;
  manual: boolean;
  detalle: string;
  /** Lo que respondió la fuente, para Soporte. */
  tecnico: string | null;
  cicloId: string | null;
}

export interface Movimiento {
  id: string;
  placa: string | null;
  numero: string;
  organismo: string;
  valor: number | null;
  cuando: string;
  motivo: string;
}

export interface DescuentoPorVencer {
  id: string;
  placa: string | null;
  numero: string;
  organismo: string;
  valor: number | null;
  porcentaje: number;
  /** Día, sin hora. */
  vence: string;
}

export interface Falla {
  fuente: string;
  esMunicipio: boolean;
  esSimit: boolean;
  desde: string;
  motivo: string;
  /** La última consulta también falló; si no, ya respondió. */
  vigente: boolean;
}

export interface Seguimiento {
  empresa: { id: string; nombre: string };
  periodo: { desde: string; hasta: string; hastaAhora: boolean; desdeElCorte: boolean };
  mensaje: string;
  consultas: {
    corrieron: number;
    sinFallas: number;
    pendientes: number;
    noCorrieron: number;
    municipios: number;
    conSimit: boolean;
    corrioHoy: boolean;
    hayProgramadas: boolean;
    proxima: string | null;
    fallas: Falla[];
    /** Las que seguían corriendo al final del periodo. */
    enCurso: number;
  };
  rondas: Ronda[];
  activosAlInicio: number;
  activos: number;
  entraron: Movimiento[];
  salieron: Movimiento[];
  descuentos: DescuentoPorVencer[];
  enRevision: number;
}

export const ESTADO_RONDA: Record<EstadoRonda, Etiqueta> = {
  Bien: { texto: "Bien", tono: "success" },
  ConFallas: { texto: "Con fallas", tono: "danger" },
  NoRespondio: { texto: "No respondió", tono: "danger" },
  EnCurso: { texto: "En curso", tono: "info" },
  Pendiente: { texto: "Pendiente", tono: "neutral" },
  NoCorrio: { texto: "No corrió", tono: "warning" },
};
