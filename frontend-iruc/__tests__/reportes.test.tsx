import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { PorCompania } from "@/components/reportes/PorCompania";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { ApiError } from "@/lib/api";
import { textoHace } from "@/lib/reportes/frescura";
import { rangoDePeriodoResumen } from "@/lib/reportes/periodo";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";

const descargas: string[] = [];
vi.mock("@/lib/exportar/descarga", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/descarga")>()),
  descargarArchivo: (nombre: string) => {
    descargas.push(nombre);
  },
}));

const elegir = (campo: string, opcion: string) => {
  fireEvent.focus(screen.getByRole("combobox", { name: campo }));
  fireEvent.click(screen.getByRole("combobox", { name: campo }));
  fireEvent.mouseDown(screen.getByRole("option", { name: opcion }));
  const sigue = screen.queryByRole("option", { name: opcion });
  if (sigue) fireEvent.click(sigue);
};

function ocultarPestana(oculta: boolean) {
  Object.defineProperty(document, "hidden", { configurable: true, get: () => oculta });
  document.dispatchEvent(new Event("visibilitychange"));
}

afterEach(() => {
  vi.useRealTimers();
  ocultarPestana(false);
});

describe("textoHace (HU #14862)", () => {
  it("expresa segundos y luego minutos", () => {
    expect(textoHace(0)).toBe("hace 0 segundos");
    expect(textoHace(1)).toBe("hace 1 segundo");
    expect(textoHace(45)).toBe("hace 45 segundos");
    expect(textoHace(60)).toBe("hace 1 minuto");
    expect(textoHace(150)).toBe("hace 2 minutos");
  });
});

const SIN_CONSULTAS = { repo: { ejecutar: async () => ({ total: 0, pagina: 1, tamano: 10, filas: [] }) } };

describe("ReportesIruc: alcance (HUs #14860 y #14861)", () => {
  it("el Super Admin ve todas las compañías y el margen en «Por compañía»", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} consultas={SIN_CONSULTAS} />);
    fireEvent.click(screen.getByRole("tab", { name: "Por compañía" }));
    const tabla = await screen.findByRole("table", { name: "Consumo por compañía" });
    expect(within(tabla).getByRole("columnheader", { name: "Margen" })).toBeInTheDocument();
    expect(within(tabla).getAllByRole("row")).toHaveLength(4);
  });

  it("el cliente no ve «Por compañía» ni el margen", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" verDinero consultas={SIN_CONSULTAS} />);
    expect(screen.queryByRole("tab", { name: "Por compañía" })).not.toBeInTheDocument();
    expect(screen.queryByText("Margen")).not.toBeInTheDocument();
  });

  it("muestra cargando, vacío y error con reintento", async () => {
    const base = crearReportesDeMuestra(0);
    const resumen = vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValueOnce({ companias: [], servicios: [] });
    render(<PorCompania repo={{ resumen }} />);
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudo cargar el reporte.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("No hay consultas en los últimos 30 días")).toBeInTheDocument();
    expect(base).toBeDefined();
  });
});

describe("Por compañía: periodo y Excel", () => {
  it("dice «Últimos 30 días» y pide sin fechas (el servidor entrega esos 30 días)", async () => {
    const repo = crearReportesDeMuestra(0);
    const resumen = vi.spyOn(repo, "resumen");
    render(<PorCompania repo={repo} />);
    await screen.findByRole("table");
    expect(screen.getByTestId("estado-reporte")).toHaveTextContent("Últimos 30 días · 3 compañías");
    expect(resumen.mock.calls[0][1]).toEqual({});
  });

  it("el nombre del Excel dice el periodo", async () => {
    descargas.length = 0;
    render(<PorCompania repo={crearReportesDeMuestra(0)} />);
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(descargas[0]).toMatch(/^reporte-companias-ultimos-30-dias-\d{4}-\d{2}-\d{2}\.xlsx$/);
  });

  it("otro periodo: pide el rango elegido y lo muestra; el Excel lo lleva en el nombre", async () => {
    descargas.length = 0;
    const repo = crearReportesDeMuestra(0);
    const resumen = vi.spyOn(repo, "resumen");
    render(<PorCompania repo={repo} />);
    await screen.findByRole("table");
    elegir("Periodo", "Mes pasado");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(resumen).toHaveBeenCalledTimes(2));
    expect(resumen.mock.calls[1][1]).toEqual(rangoDePeriodoResumen("mesPasado"));
    await waitFor(() => expect(screen.getByTestId("estado-reporte")).toHaveTextContent(/^Mes pasado · Del \d{2}\/\d{2}\/\d{4} al \d{2}\/\d{2}\/\d{4}/));
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(descargas[0]).toMatch(/^reporte-companias-mes-pasado-/);
  });

  it("rango invertido o de más de 366 días: avisa y no busca", async () => {
    const repo = crearReportesDeMuestra(0);
    const resumen = vi.spyOn(repo, "resumen");
    render(<PorCompania repo={repo} />);
    await screen.findByRole("table");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2025-01-01" } });
    expect(screen.getByText("El rango no puede superar 366 días.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buscar" })).toBeDisabled();
    expect(resumen).toHaveBeenCalledTimes(1);
  });

  it("un 400 del servidor muestra su mensaje", async () => {
    const resumen = vi.fn().mockRejectedValueOnce(new ApiError(400, "x", undefined, { rango: ["El rango máximo es de 366 días."] }));
    render(<PorCompania repo={{ resumen }} />);
    expect(await screen.findByText("El rango máximo es de 366 días.")).toBeInTheDocument();
  });

  it("busca por nombre de compañía", async () => {
    render(<PorCompania repo={crearReportesDeMuestra(0)} />);
    await screen.findByRole("table");
    fireEvent.change(screen.getByLabelText("Buscar compañía"), { target: { value: "demo 2" } });
    const tabla = screen.getByRole("table", { name: "Consumo por compañía" });
    expect(within(tabla).getAllByRole("row")).toHaveLength(2);
    expect(within(tabla).getByText("Compañía Demo 2")).toBeInTheDocument();
  });
});

describe("ReportesIruc: en vivo (HU #14862)", () => {
  async function abrirVivo(repo: ReportesRepositorio) {
    render(<ReportesIruc repo={repo} intervaloVivoMs={10_000} consultas={SIN_CONSULTAS} />);
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
    fireEvent.click(screen.getByRole("tab", { name: "En vivo" }));
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
  }

  it("indica hace cuántos segundos se actualizó y se refresca solo", async () => {
    vi.useFakeTimers();
    const repo = crearReportesDeMuestra(0);
    const enVivo = vi.spyOn(repo, "enVivo");
    await abrirVivo(repo);
    expect(screen.getByTestId("frescura")).toHaveTextContent("Actualizado hace 0 segundos");
    await act(async () => {
      await vi.advanceTimersByTimeAsync(4000);
    });
    expect(screen.getByTestId("frescura")).toHaveTextContent("Actualizado hace 4 segundos");
    await act(async () => {
      await vi.advanceTimersByTimeAsync(6000);
      await vi.advanceTimersByTimeAsync(1); // la muestra simula la red con un setTimeout(0)
    });
    expect(enVivo).toHaveBeenCalledTimes(2);
    expect(screen.getByTestId("frescura")).toHaveTextContent("Actualizado hace 0 segundos");
  });

  it("con la pestaña oculta la actualización se pausa y al volver consulta de inmediato", async () => {
    vi.useFakeTimers();
    const repo = crearReportesDeMuestra(0);
    const enVivo = vi.spyOn(repo, "enVivo");
    await abrirVivo(repo);
    expect(enVivo).toHaveBeenCalledTimes(1);

    await act(async () => {
      ocultarPestana(true);
      await vi.advanceTimersByTimeAsync(60_000);
    });
    expect(enVivo).toHaveBeenCalledTimes(1);
    expect(screen.getByText("La actualización está en pausa mientras la pestaña está oculta.")).toBeInTheDocument();

    await act(async () => {
      ocultarPestana(false);
      await vi.advanceTimersByTimeAsync(0);
    });
    expect(enVivo).toHaveBeenCalledTimes(2);
    expect(screen.queryByText(/en pausa/)).not.toBeInTheDocument();
  });

  it("si la lectura falla muestra el error con reintento", async () => {
    vi.useFakeTimers();
    const base = crearReportesDeMuestra(0);
    const enVivo = vi.fn().mockRejectedValueOnce(new Error("x")).mockImplementation(base.enVivo);
    await abrirVivo({ ...base, enVivo });
    expect(screen.getByText("No se pudo leer la actividad en vivo.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    await act(async () => {
      await vi.advanceTimersByTimeAsync(0);
    });
    expect(screen.getByTestId("frescura")).toBeInTheDocument();
  });
});
