import { render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { MiCupo } from "@/components/reportes/MiCupo";
import { ApiError } from "@/lib/api";
import type { MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import { finDelDia, hoyColombia, inicioDelDia, rangoDePeriodoResumen } from "@/lib/reportes/periodo";

describe("Mi cupo: 403", () => {
  it("dice que el rol no puede ver el cupo y no ofrece reintentar", async () => {
    const repo: MiCupoRepositorio = {
      cupo: vi.fn(async () => Promise.reject(new ApiError(403, "no"))),
      recargas: vi.fn(async () => Promise.reject(new ApiError(403, "no"))),
    };
    render(<MiCupo repo={repo} />);
    expect((await screen.findAllByText("Tu rol no puede ver el cupo de la compañía.")).length).toBe(2);
    expect(screen.queryByRole("button", { name: /Reintentar/ })).toBeNull();
  });
  it("un error cualquiera sigue diciendo que no se pudo cargar, con reintento", async () => {
    const repo: MiCupoRepositorio = { cupo: vi.fn(async () => Promise.reject(new Error("x"))), recargas: vi.fn(async () => ({ total: 0, pagina: 1, tamano: 10, filas: [] })) };
    render(<MiCupo repo={repo} />);
    expect(await screen.findByText("No se pudo cargar tu cupo.")).toBeInTheDocument();
    expect(within(screen.getByRole("alert")).getByRole("button", { name: /Reintentar/ })).toBeInTheDocument();
  });
});

describe("Periodos en hora de Colombia", () => {
  it("el fin del día incluye hasta el último milisegundo", () => {
    expect(finDelDia("2026-12-21")).toBe("2026-12-21T23:59:59.999-05:00");
    expect(inicioDelDia("2026-12-21")).toBe("2026-12-21T00:00:00-05:00");
    expect(Number.isNaN(Date.parse(finDelDia("2026-12-21")))).toBe(false);
    expect(new Date(finDelDia("2026-12-21")).toISOString()).toBe("2026-12-22T04:59:59.999Z");
  });
  it("«hoy» sale de Colombia aunque en UTC ya sea otro día", () => {
    // 2026-12-22 03:00 UTC = 2026-12-21 22:00 en Bogotá.
    const ahora = new Date("2026-12-22T03:00:00Z");
    expect(hoyColombia(ahora)).toBe("2026-12-21");
    expect(rangoDePeriodoResumen("esteMes", ahora)).toEqual({ desde: "2026-12-01", hasta: "2026-12-21" });
    expect(rangoDePeriodoResumen("7dias", ahora)).toEqual({ desde: "2026-12-15", hasta: "2026-12-21" });
  });
  it("«Mes pasado» respeta el cambio de año y el largo del mes", () => {
    expect(rangoDePeriodoResumen("mesPasado", new Date("2027-01-10T15:00:00Z"))).toEqual({ desde: "2026-12-01", hasta: "2026-12-31" });
    expect(rangoDePeriodoResumen("mesPasado", new Date("2027-03-10T15:00:00Z"))).toEqual({ desde: "2027-02-01", hasta: "2027-02-28" });
    expect(rangoDePeriodoResumen("30dias", new Date("2027-01-10T15:00:00Z"))).toEqual({ desde: "2026-12-12", hasta: "2027-01-10" });
  });
});
