import { fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ReporteDetallado } from "@/components/reportes/ReporteDetallado";
import { consulta } from "@/lib/consulta/api";
import { crearConsultaDeMuestra } from "@/lib/consulta/muestra";
import { apiFetch } from "@/lib/api";

vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn() }));

const item = (n: number) => ({ id: `c${n}`, ocurridoEn: "2026-12-02T11:00:00+00:00", servicioCodigo: "PLACA", servicioNombre: "Consulta de placa", usuario: "u", origen: "web", resultado: "Exitosa" });
const lote = (desde: number) => Array.from({ length: 100 }, (_, i) => item(desde + i));
const paginaDe = (ruta: string) => Number(new URLSearchParams(ruta.split("?")[1]).get("pagina"));

afterEach(() => vi.mocked(apiFetch).mockReset());

describe("Reporte detallado: recarga y totales", () => {
  it("«Buscar» y «Limpiar» con los mismos filtros vuelven a pedir el historial", async () => {
    const repo = crearConsultaDeMuestra({ retardoMs: 0 });
    const historial = vi.spyOn(repo, "historial");
    render(<ReporteDetallado repo={repo} />);
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByRole("table");
    expect(historial).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole("button", { name: "Limpiar" }));
    await screen.findByRole("table");
    expect(historial).toHaveBeenCalledTimes(3);
  });

  it("no muestra ceros mientras carga ni con error", async () => {
    const repo = crearConsultaDeMuestra({ retardoMs: 0 });
    vi.spyOn(repo, "historial").mockRejectedValue(new Error("x"));
    render(<ReporteDetallado repo={repo} />);
    expect(screen.getAllByText("—")).toHaveLength(4);
    await screen.findByText("No se pudo cargar el reporte detallado.");
    expect(screen.getAllByText("—")).toHaveLength(4);
    expect(screen.queryByText("0 %")).not.toBeInTheDocument();
  });

  it("avisa cuando el historial llega recortado", async () => {
    const repo = crearConsultaDeMuestra({ retardoMs: 0 });
    const filas = await repo.historial();
    vi.spyOn(repo, "historial").mockResolvedValue(Object.assign([...filas], { recortado: true }));
    render(<ReporteDetallado repo={repo} />);
    expect(await screen.findByText("Se muestran las 5.000 consultas más recientes; acota el periodo.")).toBeInTheDocument();
  });
});

describe("historial contra core-iruc: tope y repetidos", () => {
  it("corta en 50 páginas, lo marca y quita repetidos por id", async () => {
    // Cada página repite la última fila de la anterior, como cuando entran consultas mientras se pagina.
    vi.mocked(apiFetch).mockImplementation(async (ruta: string) => lote((paginaDe(ruta) - 1) * 99));
    const filas = await consulta.historial();
    expect(apiFetch).toHaveBeenCalledTimes(50);
    expect(new Set(filas.map((f) => f.id)).size).toBe(filas.length);
    expect(filas).toHaveLength(49 * 99 + 100);
    expect(filas.recortado).toBe(true);
  });

  it("con una página incompleta no está recortado", async () => {
    vi.mocked(apiFetch).mockResolvedValue([item(1), item(1)]);
    const filas = await consulta.historial();
    expect(filas).toHaveLength(1);
    expect(filas.recortado).toBeUndefined();
  });
});
