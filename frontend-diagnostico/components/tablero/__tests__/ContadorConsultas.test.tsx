import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { ContadorConsultas } from "@/components/tablero/ContadorConsultas";
import type { AvanceCeldas } from "@/lib/tablero/api";

// Uso de ejemplo (HU #14806, F#14800): <ContadorConsultas avance={avance} errorLectura={false} onReintentar={reintentar} />
// debajo del estado global del tablero. En curso pinta «80 de 120 consultas realizadas · faltan 40», la barra y el desglose;
// al terminar, «Completado» o «Completado con errores»; con errorLectura conserva el último conteo y ofrece «Reintentar».
// Si el lote trae estimado (ANTES_DE_LANZAR), lo pinta al lado con <EstimadoConsultas>.

const EN_CURSO: AvanceCeldas = {
  estado: "EN_PROCESO",
  en_vivo: true,
  terminado: false,
  celdas: { total: 120, realizadas: 80, faltantes: 40, pendientes: 30, en_curso: 10, completadas: 70, error: 8, na: 2 },
};
const TERMINADO_CON_ERRORES: AvanceCeldas = {
  estado: "INCOMPLETO",
  en_vivo: false,
  terminado: true,
  celdas: { total: 120, realizadas: 120, faltantes: 0, pendientes: 0, en_curso: 0, completadas: 110, error: 8, na: 2 },
};
const TERMINADO_SIN_ERRORES: AvanceCeldas = {
  estado: "COMPLETADO",
  en_vivo: false,
  terminado: true,
  celdas: { total: 120, realizadas: 120, faltantes: 0, pendientes: 0, en_curso: 0, completadas: 118, error: 0, na: 2 },
};
const ESTIMADO = [
  { fuente: "RUNT" as const, consultas: 60 },
  { fuente: "SIMIT_PROPIETARIO" as const, consultas: 60, minimo: true },
];

const nada = () => {};
const vivo = () => document.querySelector('[aria-live="polite"]') as HTMLElement;
/** Desglose: el «N con error» va resaltado en su propio span, así que se busca por el texto completo del párrafo. */
const desglose = (texto: string) => (_: string, el: Element | null) => el?.tagName === "P" && el.textContent === texto;
const barra = () => screen.getByRole("progressbar", { name: "Consultas realizadas" });

describe("ContadorConsultas — vacío", () => {
  it("sin avance o con celdas null (lote CREADO) no pinta nada", () => {
    const { container, rerender } = render(<ContadorConsultas avance={null} errorLectura={false} onReintentar={nada} />);
    expect(container).toBeEmptyDOMElement();
    rerender(<ContadorConsultas avance={{ estado: "CREADO", en_vivo: false, terminado: false, celdas: null }} errorLectura={false} onReintentar={nada} />);
    expect(container).toBeEmptyDOMElement();
  });
});

describe("ContadorConsultas — HU #14806 AC1: en curso", () => {
  it("muestra realizadas, total, faltantes, la barra con sus valores y el desglose", () => {
    render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    const region = screen.getByRole("region", { name: "Consultas del diagnóstico" });
    expect(within(region).getAllByText("80 de 120 consultas realizadas · faltan 40").length).toBeGreaterThan(0);
    expect(barra()).toHaveAttribute("aria-valuenow", "80");
    expect(barra()).toHaveAttribute("aria-valuemin", "0");
    expect(barra()).toHaveAttribute("aria-valuemax", "120");
    expect(barra()).toHaveAttribute("aria-valuetext", "80 de 120 consultas realizadas · faltan 40");
    expect(within(region).getByText(desglose("70 completadas · 8 con error · 2 no aplican · 10 en curso · 30 pendientes"))).toBeInTheDocument();
  });

  it("la barra avanza con cada lectura", () => {
    const { rerender } = render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    rerender(
      <ContadorConsultas
        avance={{ ...EN_CURSO, celdas: { ...EN_CURSO.celdas!, realizadas: 100, faltantes: 20, pendientes: 10, completadas: 90 } }}
        errorLectura={false}
        onReintentar={nada}
      />,
    );
    expect(barra()).toHaveAttribute("aria-valuenow", "100");
    expect(screen.getAllByText("100 de 120 consultas realizadas · faltan 20").length).toBeGreaterThan(0);
  });

  it("singulares: «1 consulta realizada» y «falta 1»", () => {
    render(
      <ContadorConsultas
        avance={{ ...EN_CURSO, celdas: { total: 1, realizadas: 0, faltantes: 1, pendientes: 1, en_curso: 0, completadas: 0, error: 0, na: 0 } }}
        errorLectura={false}
        onReintentar={nada}
      />,
    );
    expect(screen.getAllByText("0 de 1 consulta realizada · falta 1").length).toBeGreaterThan(0);
  });

  it("región viva con aria-atomic y el desglose fuera de ella (no se anuncia cada 3 s)", () => {
    render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    expect(vivo()).toHaveAttribute("aria-atomic", "true");
    expect(vivo()).toHaveTextContent("80 de 120 consultas realizadas · faltan 40");
    expect(vivo()).not.toHaveTextContent(/completadas/);
  });

  it("el mismo avance dos veces no cambia el texto vivo (sin anuncio repetido)", () => {
    const { rerender } = render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    const nodo = vivo().firstChild;
    const texto = vivo().textContent;
    rerender(<ContadorConsultas avance={{ ...EN_CURSO, celdas: { ...EN_CURSO.celdas! } }} errorLectura={false} onReintentar={nada} />);
    expect(vivo().textContent).toBe(texto);
    expect(vivo().firstChild).toBe(nodo);
  });

  it("anuncia como máximo cada 10 %: un salto dentro del mismo tramo no cambia el texto vivo, aunque el visible sí", () => {
    const { rerender } = render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    rerender(
      <ContadorConsultas
        avance={{ ...EN_CURSO, celdas: { ...EN_CURSO.celdas!, realizadas: 81, faltantes: 39, pendientes: 29, completadas: 71 } }}
        errorLectura={false}
        onReintentar={nada}
      />,
    );
    expect(vivo()).toHaveTextContent("80 de 120 consultas realizadas · faltan 40");
    expect(barra()).toHaveAttribute("aria-valuenow", "81");
    rerender(
      <ContadorConsultas
        avance={{ ...EN_CURSO, celdas: { ...EN_CURSO.celdas!, realizadas: 96, faltantes: 24, pendientes: 14, completadas: 86 } }}
        errorLectura={false}
        onReintentar={nada}
      />,
    );
    expect(vivo()).toHaveTextContent("96 de 120 consultas realizadas · faltan 24");
  });
});

describe("ContadorConsultas — HU #14806 AC2: el estimado sigue visible con el contador", () => {
  it("con estimado en el avance pinta «Estimado de consultas» junto al contador", () => {
    render(<ContadorConsultas avance={{ ...EN_CURSO, estimado: ESTIMADO }} errorLectura={false} onReintentar={nada} />);
    const estimado = screen.getByRole("region", { name: "Estimado de consultas" });
    expect(within(estimado).getByText("RUNT vehículo")).toBeInTheDocument();
    expect(within(estimado).getByText(/al menos/)).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Consultas del diagnóstico" })).toBeInTheDocument();
  });

  it("lote CREADO con estimado: solo el estimado, sin contador", () => {
    render(
      <ContadorConsultas avance={{ estado: "CREADO", en_vivo: false, terminado: false, celdas: null, estimado: ESTIMADO }} errorLectura={false} onReintentar={nada} />,
    );
    expect(screen.getByRole("region", { name: "Estimado de consultas" })).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Consultas del diagnóstico" })).not.toBeInTheDocument();
    expect(screen.queryByRole("progressbar")).not.toBeInTheDocument();
  });

  it("sin estimado (NO_MOSTRAR o AL_FINALIZAR) no pinta el estimado", () => {
    render(<ContadorConsultas avance={EN_CURSO} errorLectura={false} onReintentar={nada} />);
    expect(screen.queryByRole("region", { name: "Estimado de consultas" })).not.toBeInTheDocument();
  });
});

describe("ContadorConsultas — HU #14806 AC3: terminado", () => {
  it("con celdas en error: «Completado con errores», total de total, el error y barra al 100 %", () => {
    render(<ContadorConsultas avance={TERMINADO_CON_ERRORES} errorLectura={false} onReintentar={nada} />);
    expect(screen.getByRole("status", { name: "Consultas: Completado con errores" })).toHaveTextContent("Completado con errores");
    expect(screen.getAllByText("120 de 120 consultas realizadas · 8 con error").length).toBeGreaterThan(0);
    expect(barra()).toHaveAttribute("aria-valuenow", "120");
    expect(barra()).toHaveAttribute("aria-valuemax", "120");
    expect(screen.getByText(desglose("110 completadas · 8 con error · 2 no aplican"))).toBeInTheDocument();
    expect(vivo()).toHaveTextContent("120 de 120 consultas realizadas · 8 con error");
  });

  it("sin errores: «Completado» y total de total", () => {
    render(<ContadorConsultas avance={TERMINADO_SIN_ERRORES} errorLectura={false} onReintentar={nada} />);
    expect(screen.getByRole("status", { name: "Consultas: Completado" })).toHaveTextContent(/^Completado$/);
    expect(screen.getAllByText("120 de 120 consultas realizadas").length).toBeGreaterThan(0);
    expect(screen.getByText(desglose("118 completadas · 0 con error · 2 no aplican"))).toBeInTheDocument();
  });
});

describe("ContadorConsultas — error de lectura", () => {
  it("conserva el último conteo y avisa con «Reintentar», que llama una sola vez", () => {
    const onReintentar = vi.fn();
    render(<ContadorConsultas avance={EN_CURSO} errorLectura onReintentar={onReintentar} />);
    const alerta = screen.getByRole("alert");
    expect(alerta).toHaveTextContent("Se detuvo la actualización del contador");
    expect(alerta).toHaveTextContent("No se pudo leer el avance de las consultas. Lo que ves es la última lectura.");
    expect(barra()).toHaveAttribute("aria-valuenow", "80");
    fireEvent.click(within(alerta).getByRole("button", { name: "Reintentar" }));
    expect(onReintentar).toHaveBeenCalledTimes(1);
  });

  it("«Reintentar» es una sola parada de Tab (sin envoltorio enfocable)", () => {
    const { container } = render(<ContadorConsultas avance={EN_CURSO} errorLectura onReintentar={nada} />);
    const enfocables = container.querySelectorAll('button, a[href], input, select, textarea, [tabindex]:not([tabindex="-1"])');
    expect(enfocables).toHaveLength(1);
    expect(enfocables[0]).toBe(screen.getByRole("button", { name: "Reintentar" }));
    expect(enfocables[0]).not.toHaveAttribute("tabindex");
  });
});

// Corrección de la épica #14776 (auditoría UI #14806): si las primeras lecturas fallan no hay conteo que conservar, pero el
// error se ve igual (antes el contador no pintaba nada).
describe("ContadorConsultas — error de lectura sin lectura previa", () => {
  it("sin conteo (avance null) muestra la alerta de error con «Reintentar» y sin barra", () => {
    const onReintentar = vi.fn();
    render(<ContadorConsultas avance={null} errorLectura onReintentar={onReintentar} />);
    const alerta = screen.getByRole("alert");
    expect(alerta).toHaveTextContent("No se pudo leer el contador de consultas");
    expect(alerta).toHaveTextContent("No se pudo leer el avance de las consultas. Vuelve a intentarlo.");
    expect(screen.queryByRole("progressbar")).toBeNull();
    fireEvent.click(within(alerta).getByRole("button", { name: "Reintentar" }));
    expect(onReintentar).toHaveBeenCalledTimes(1);
  });
});
