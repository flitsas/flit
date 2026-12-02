import type { ReportesRepositorio } from "./repositorio";
import type { ActividadVivo, AlcanceReporte, FilaCompania, FilaServicio, ResumenReporte } from "./tipos";

/** Datos de muestra FICTICIOS. «Compañía Demo 1» es la compañía del usuario cliente de la muestra. */
export const COMPANIA_PROPIA = "cmp-001";

export function companiasDeMuestra(): FilaCompania[] {
  return [
    { id: "cmp-001", nombre: "Compañía Demo 1", consultas: 1200, ingreso: 3_600_000, margen: 1_080_000 },
    { id: "cmp-002", nombre: "Compañía Demo 2", consultas: 800, ingreso: 2_400_000, margen: 720_000 },
    { id: "cmp-003", nombre: "Compañía Demo 3", consultas: 450, ingreso: 1_350_000, margen: 405_000 },
  ];
}

export function serviciosDeMuestra(): FilaServicio[] {
  return [
    { id: "srv-001", nombre: "Consulta de ficha técnica", consultas: 900 },
    { id: "srv-003", nombre: "Validación de documento", consultas: 1100 },
    { id: "srv-005", nombre: "Estado de cuenta", consultas: 450 },
  ];
}

export function crearReportesDeMuestra(retardoMs = 150): ReportesRepositorio {
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  let lecturas = 0;
  return {
    async resumen(alcance: AlcanceReporte): Promise<ResumenReporte> {
      await espera();
      if (alcance === "todas") return { companias: companiasDeMuestra(), servicios: serviciosDeMuestra() };
      const propia = companiasDeMuestra().find((c) => c.id === COMPANIA_PROPIA)!;
      // El cliente ve solo su compañía y sin margen.
      return {
        companias: [{ ...propia, margen: null }],
        servicios: serviciosDeMuestra().map((s) => ({ ...s, consultas: Math.round(s.consultas * 0.4) })),
      };
    },
    async enVivo(alcance: AlcanceReporte): Promise<ActividadVivo> {
      await espera();
      lecturas += 1;
      const factor = alcance === "todas" ? 1 : 0.4;
      const servicios = serviciosDeMuestra().map((s) => ({ ...s, consultas: Math.round((s.consultas / 30 + lecturas) * factor) }));
      return {
        generado: Date.now(),
        consultasUltimaHora: servicios.reduce((n, s) => n + s.consultas, 0),
        fallosUltimaHora: alcance === "todas" ? 3 : 1,
        porServicio: servicios,
      };
    },
  };
}

export const reportes: ReportesRepositorio = crearReportesDeMuestra();
