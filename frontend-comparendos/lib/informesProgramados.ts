// Frente 6 (contrato congelado en F0): informe gerencial programado por correo. Espejo de InformesProgramadosDtos.cs.
export type PeriodicidadInforme = "semanal" | "mensual";

/** Cuerpo de POST /reportes/informes-programados. `hora` en «HH:mm» de Colombia; `diasSemana` ISO (1 = lunes … 7 = domingo). Con `id` edita. */
export type GuardarInformeProgramado = {
  id?: string | null;
  periodicidad: PeriodicidadInforme;
  diaMes?: number | null;
  diasSemana?: number[];
  hora: string;
  destinatarios: string[];
  cc?: string[];
  asunto?: string | null;
  cuerpo?: string | null;
  activa?: boolean;
};

export type InformeProgramado = {
  id: string;
  periodicidad: PeriodicidadInforme;
  diaMes: number | null;
  diasSemana: number[];
  hora: string;
  destinatarios: string[];
  cc: string[];
  asunto: string | null;
  cuerpo: string | null;
  activa: boolean;
  /** La regla de periodo en palabras: «Los últimos 7 días», «Los últimos 30 días». */
  periodoTexto: string;
  ultimaEjecucion: string | null;
  proximaEjecucion: string | null;
  ultimoResultado: string | null;
  programadoPor: string | null;
};
