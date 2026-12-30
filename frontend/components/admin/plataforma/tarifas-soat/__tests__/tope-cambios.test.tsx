// HU #15300 — la pantalla aplica el máximo de cambios del contrato. Se baja a 1: teclear 501 campos en jsdom tarda minutos.
// Uso de ejemplo: con MAX_CAMBIOS_TARIFAS_SOAT = 1, guardar dos cambios no envía nada.
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import AdminTarifasSoatPage from "@/app/admin/plataforma/tarifas-soat/page";
import { crearServidorSoat, rutaTarifas } from "./servidor-soat";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  useSearchParams: () => new URLSearchParams("year=2026"),
}));
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => ({ isSuperAdmin: true }) }));

vi.mock("@/lib/api/admin-plataforma-tarifas-soat", async (importOriginal) => ({ ...(await importOriginal<object>()), MAX_CAMBIOS_TARIFAS_SOAT: 1 }));

let servidor: ReturnType<typeof crearServidorSoat>;
beforeEach(() => {
  servidor = crearServidorSoat();
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

it("con un cambio de más no envía nada y dice cuántos hay", async () => {
  const user = userEvent.setup({ delay: null, pointerEventsCheck: 0 });
  render(<AdminTarifasSoatPage />);
  await user.type(await screen.findByLabelText("Valor de CARRO · Carro, Tramo bajo, en pesos"), "5");
  await user.type(screen.getByLabelText("Valor de MOTO · Moto, Tramo bajo, en pesos"), "5");
  await user.click(screen.getByRole("button", { name: "Guardar" }));
  expect(screen.getByRole("alert")).toHaveTextContent("Guarda máximo 1 cambios a la vez. Tienes 2.");
  expect(servidor.contar("PUT", rutaTarifas())).toBe(0);
});

it("el máximo es el del contrato", async () => {
  const original = await vi.importActual<Record<string, unknown>>("@/lib/api/admin-plataforma-tarifas-soat");
  expect(original.MAX_CAMBIOS_TARIFAS_SOAT).toBe(500);
});
