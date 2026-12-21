import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { textoHace } from "@/lib/reportes/frescura";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";

const descargas: string[] = [];
vi.mock("@/lib/exportar/descarga", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/descarga")>()),
  descargarArchivo: (nombre: string) => {
    descargas.push(nombre);
  },
}));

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

describe("ReportesIruc: alcance (HUs #14860 y #14861)", () => {
  it("el Super Admin ve todas las compañías y el margen", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} />);
    expect(await screen.findByText("Margen")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Por compañía" }));
    const barras = await screen.findByTestId("barras-compania");
    expect(within(barras).getAllByRole("listitem")).toHaveLength(3);
  });

  it("el cliente ve solo su compañía y no ve el margen", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" />);
    await screen.findByText("Ingreso");
    expect(screen.queryByRole("radio", { name: /Super Admin/ })).not.toBeInTheDocument();
    expect(screen.queryByText("Margen")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Por compañía" }));
    const barras = await screen.findByTestId("barras-compania");
    expect(within(barras).getAllByRole("listitem")).toHaveLength(1);
    expect(screen.queryByText("Compañía Demo 2")).not.toBeInTheDocument();
  });

  it("muestra cargando, vacío y error con reintento", async () => {
    const base = crearReportesDeMuestra(0);
    const resumen = vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValueOnce({ companias: [], servicios: [] });
    render(<ReportesIruc repo={{ ...base, resumen }} />);
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudo cargar el reporte.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("No hay consultas en los últimos 30 días")).toBeInTheDocument();
  });
});

describe("ReportesIruc: periodo y recarga del resumen", () => {
  it("dice «Últimos 30 días» en Resumen y Por compañía, y vuelve a pedir los datos al entrar", async () => {
    const repo = crearReportesDeMuestra(0);
    const resumen = vi.spyOn(repo, "resumen");
    render(<ReportesIruc repo={repo} />);
    await screen.findByTestId("barras-servicio");
    expect(screen.getByText("Últimos 30 días")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Por compañía" }));
    await screen.findByTestId("barras-compania");
    expect(screen.getByText("Últimos 30 días")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Resumen" }));
    await screen.findByTestId("barras-servicio");
    expect(resumen).toHaveBeenCalledTimes(3);
  });

  it("el nombre del Excel dice el periodo", async () => {
    descargas.length = 0;
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} />);
    await screen.findByTestId("barras-servicio");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    fireEvent.click(screen.getByRole("tab", { name: "Por compañía" }));
    await screen.findByTestId("barras-compania");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(descargas[0]).toMatch(/^reporte-servicios-ultimos-30-dias-\d{4}-\d{2}-\d{2}\.xlsx$/);
    expect(descargas[1]).toMatch(/^reporte-companias-ultimos-30-dias-\d{4}-\d{2}-\d{2}\.xlsx$/);
  });
});

describe("ReportesIruc: en vivo (HU #14862)", () => {
  async function abrirVivo(repo: ReportesRepositorio) {
    render(<ReportesIruc repo={repo} intervaloVivoMs={10_000} />);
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
