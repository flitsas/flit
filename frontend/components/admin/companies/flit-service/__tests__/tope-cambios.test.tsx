// HU #15299 — la pantalla aplica el máximo de cambios del contrato. Se baja a 1: teclear 201 campos en jsdom tarda minutos.
// Uso de ejemplo: con MAX_CAMBIOS_SERVICIO_FLIT = 1, guardar dos cambios no envía nada.
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { FlitServiceTariffsPanel } from "../FlitServiceTariffsPanel";
import { crearServidorFlit, ruta } from "./servidor-flit";

vi.mock("@/lib/api/admin-company-flit-service", async (importOriginal) => ({ ...(await importOriginal<object>()), MAX_CAMBIOS_SERVICIO_FLIT: 1 }));

let servidor: ReturnType<typeof crearServidorFlit>;
beforeEach(() => {
  servidor = crearServidorFlit();
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

it("con un cambio de más no envía nada y dice cuántos hay", async () => {
  const user = userEvent.setup({ delay: null, pointerEventsCheck: 0 });
  render(
    <ToastProvider>
      <FlitServiceTariffsPanel tenantId="t1" visible />
    </ToastProvider>,
  );
  await user.type(await screen.findByLabelText("Valor de Matrícula inicial, en pesos"), "5");
  await user.type(screen.getByLabelText("Valor de Inscripción de prenda, en pesos"), "5");
  await user.click(screen.getByRole("button", { name: "Guardar" }));
  expect(screen.getByRole("alert")).toHaveTextContent("Guarda máximo 1 cambios a la vez. Tienes 2.");
  expect(servidor.contar("PUT", ruta())).toBe(0);
});

it("el máximo es el del contrato", async () => {
  const original = await vi.importActual<Record<string, unknown>>("@/lib/api/admin-company-flit-service");
  expect(original.MAX_CAMBIOS_SERVICIO_FLIT).toBe(200);
});
