import { afterEach, describe, expect, it, vi } from "vitest";
import { consulta } from "@/lib/consulta/api";
import { apiFetch } from "@/lib/api";

vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn() }));

const item = (n: number) => ({ id: `c${n}`, ocurridoEn: "2026-12-02T11:00:00+00:00", servicioCodigo: "PLACA", servicioNombre: "Consulta de placa", usuario: "u", origen: "web", resultado: "Exitosa" });
const lote = (desde: number) => Array.from({ length: 100 }, (_, i) => item(desde + i));
const paginaDe = (ruta: string) => Number(new URLSearchParams(ruta.split("?")[1]).get("pagina"));

afterEach(() => vi.mocked(apiFetch).mockReset());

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
