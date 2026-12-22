import type { ReportesRepositorio } from "./repositorio";
import type { ActividadVivo, AlcanceReporte, FilaCompania, FilaServicio, ReportePorUsuario, ResumenReporte, TotalesFila } from "./tipos";

/** Datos de muestra FICTICIOS. «Compañía Demo 1» es la compañía del usuario cliente de la muestra. */
export const COMPANIA_PROPIA = "cmp-001";

export function companiasDeMuestra(): FilaCompania[] {
  return [
    { id: "cmp-001", nombre: "Compañía Demo 1", consultas: 1200, exitosas: 1150, fallidas: 50, ingreso: 3_600_000, margen: 1_080_000 },
    { id: "cmp-002", nombre: "Compañía Demo 2", consultas: 800, exitosas: 770, fallidas: 30, ingreso: 2_400_000, margen: 720_000 },
    { id: "cmp-003", nombre: "Compañía Demo 3", consultas: 450, exitosas: 420, fallidas: 30, ingreso: 1_350_000, margen: 405_000 },
  ];
}

export function serviciosDeMuestra(): FilaServicio[] {
  return [
    { id: "srv-001", nombre: "Consulta de ficha técnica", consultas: 900, exitosas: 860, fallidas: 40, ingreso: 2_700_000 },
    { id: "srv-003", nombre: "Validación de documento", consultas: 1100, exitosas: 1050, fallidas: 50, ingreso: 3_300_000 },
    { id: "srv-005", nombre: "Estado de cuenta", consultas: 450, exitosas: 420, fallidas: 30, ingreso: 1_350_000 },
  ];
}

function escalar<T extends TotalesFila>(f: T, factor: number): T {
  return { ...f, consultas: Math.round(f.consultas * factor), exitosas: Math.round(f.exitosas * factor), fallidas: Math.round(f.fallidas * factor), ingreso: Math.round(f.ingreso * factor) };
}

export function crearReportesDeMuestra(retardoMs = 150): ReportesRepositorio {
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  let lecturas = 0;
  return {
    async resumen(alcance: AlcanceReporte): Promise<ResumenReporte> {
      await espera();
      if (alcance === "todas") return { companias: companiasDeMuestra(), servicios: serviciosDeMuestra() };
      // El cliente ve solo su compañía y sin margen.
      const propia = companiasDeMuestra().find((c) => c.id === COMPANIA_PROPIA)!;
      return {
        companias: [{ ...propia, margen: null }],
        servicios: serviciosDeMuestra().map((s) => escalar(s, 0.4)),
      };
    },
    async porUsuario(): Promise<ReportePorUsuario> {
      await espera();
      const filas = [
        { usuario: "ana@ejemplo.com", nombreUsuario: "Ana Ruiz", consultas: 201, exitosas: 196, fallidas: 5, gasto: 289_500 },
        { usuario: "api", nombreUsuario: "Sistema contable", consultas: 150, exitosas: 150, fallidas: 0, gasto: 216_000 },
      ];
      const suma = (k: "consultas" | "exitosas" | "fallidas" | "gasto") => filas.reduce((n, f) => n + f[k], 0);
      return { filas, totales: { consultas: suma("consultas"), exitosas: suma("exitosas"), fallidas: suma("fallidas"), gasto: suma("gasto") } };
    },
    async enVivo(alcance: AlcanceReporte): Promise<ActividadVivo> {
      await espera();
      lecturas += 1;
      const factor = alcance === "todas" ? 1 : 0.4;
      const servicios = serviciosDeMuestra().map((s) => escalar({ ...s, consultas: s.consultas / 30 + lecturas, exitosas: s.exitosas / 30 + lecturas, fallidas: lecturas % 3, ingreso: s.ingreso / 30 }, factor));
      const consultas = servicios.reduce((n, s) => n + s.consultas, 0);
      const fallos = servicios.reduce((n, s) => n + s.fallidas, 0);
      return {
        generado: Date.now(),
        consultasUltimaHora: consultas,
        exitosasUltimaHora: consultas - fallos,
        fallosUltimaHora: fallos,
        porServicio: servicios,
      };
    },
  };
}

export const reportes: ReportesRepositorio = crearReportesDeMuestra();
