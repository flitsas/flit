// HU #15295 AC2 / A-1, A-2 — la pestaña Tarifario es solo de Super Admin; sin el rol no sale ninguna petición.
// Uso de ejemplo: <OtTarifarioPage /> en /admin/transit-offices/{id}/tarifario
import { configure, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import OtTarifarioPage from "@/app/admin/transit-offices/[id]/tarifario/page";
import { crearServidor, OT, rutaTarifas } from "./servidor-tarifario";

// Con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });
configure({ asyncUtilTimeout: 5_000 });

const router = vi.hoisted(() => ({ replace: vi.fn(), push: vi.fn() }));
vi.mock("next/navigation", () => ({
  useParams: () => ({ id: "ot-1" }),
  useRouter: () => router,
  useSearchParams: () => new URLSearchParams(),
}));

let servidor: ReturnType<typeof crearServidor>;
const entrarComo = (payload: Record<string, unknown>) => {
  const b64 = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64url");
  localStorage.setItem("flit:jwt", `${b64({ alg: "none" })}.${b64({ sub: "u1", ...payload })}.`);
};

beforeEach(() => {
  servidor = crearServidor();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

describe("página del tarifario", () => {
  it("A-1: el Super Admin ve la pestaña Tarifario activa, la última, y la pantalla", async () => {
    entrarComo({ role: "SuperAdmin" });
    render(<OtTarifarioPage />);
    expect(await screen.findByRole("heading", { level: 2, name: "Filas del tarifario" })).toBeInTheDocument();
    const pestanas = screen.getAllByRole("tab");
    expect(pestanas.at(-1)).toHaveTextContent("Tarifario");
    expect(pestanas.at(-1)).toHaveAttribute("aria-selected", "true");
    expect(screen.getByText("Administración OT — Tarifario")).toBeInTheDocument();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1));
  });

  it.each([
    ["quien solo consulta trámites", { role: "Gestor", permissions: ["tramites.read"] }],
    ["el administrador del organismo", { roles: [{ code: "ot_admin" }], entity_type: "TRANSIT_OFFICE", tenant_id: OT }],
  ])("A-2: %s queda sin acceso, sin controles de carga y sin peticiones", (_, payload) => {
    entrarComo(payload);
    render(<OtTarifarioPage />);
    expect(screen.getByText("No tienes permiso para administrar el tarifario de este organismo.")).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    // HU #15296 A-17: tampoco la pestaña ni la marca de impuesto.
    expect(screen.queryByRole("tab", { name: "Tarifario" })).not.toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    expect(servidor.fetch).not.toHaveBeenCalled();
  });
});
