import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ComparendosShell } from "@/components/ComparendosShell";

vi.mock("next/navigation", () => ({ usePathname: () => "/bandeja", useRouter: () => ({ replace: vi.fn(), push: vi.fn() }) }));
// Épica #14791 (HU #14926): DR. FLIT en el overlay. Del paquete se simulan solo el asistente (una marca con lo que
// recibe) y el borrado de la conversación; la visibilidad usa el hook real contra GET /api/v1/dr-flit/ui.
const orden: string[] = [];
vi.mock("@flit/auth/client", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@flit/auth/client")>()),
  signOut: () => orden.push("signOut"),
}));
vi.mock("@flit/dr-flit/session-store", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@flit/dr-flit/session-store")>()),
  clearDrFlitSession: () => orden.push("borrar"),
}));
vi.mock("@flit/dr-flit/assistant", () => ({
  DrFlitAssistant: (p: { identity: unknown; http: { baseUrl: string }; routeScope?: string }) => (
    <div data-testid="dr-flit-montaje" data-identidad={JSON.stringify(p.identity)} data-base={p.http.baseUrl} data-scope={p.routeScope} />
  ),
}));
/** URLs pedidas a la visibilidad de DR. FLIT. */
const pedidasUi = (f: { mock: { calls: unknown[][] } }) => f.mock.calls.map(([u]) => String(u)).filter((u) => u.includes("/dr-flit/ui"));

const usuario = {
  email: "ana@empresa-prueba.co",
  tenantId: "00000000-0000-7000-8000-0000000000e1",
  tenantName: "Transportes Prueba SAS",
  permissions: [],
  roles: ["AdminCompany"],
  isSuperAdmin: false,
};
const sesion = {
  usuario: { id: "u-1", email: "ana@empresa-prueba.co", esSuperAdmin: false },
  permisos: [],
  empresa: { id: "e-1", nombre: "Transportes Prueba SAS", capacidades: { derechosPeticion: false, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: false } },
};

/** GET /comparendos/sesion responde `sesionResp`; la visibilidad responde `uiEnabled` (o 500). */
function api(uiEnabled: boolean | "falla", sesionResp: () => Promise<Response> = async () => Response.json(sesion)) {
  return vi.fn(async (u: RequestInfo | URL) => {
    const url = String(u);
    if (url.includes("/dr-flit/ui")) return uiEnabled === "falla" ? new Response("x", { status: 500 }) : Response.json({ uiEnabled });
    return sesionResp();
  });
}

function montar() {
  return render(
    <ComparendosShell user={usuario} tramitesUrl="https://tramites.prueba">
      <p>pantalla base</p>
    </ComparendosShell>,
  );
}

beforeEach(() => {
  orden.length = 0;
});
afterEach(() => vi.unstubAllGlobals());

describe("ComparendosShell — DR. FLIT", () => {
  it("encendido: con la sesión abierta aparece en el overlay, fuera del scroll, con producto comparendos e identidad del layout", async () => {
    const f = api(true);
    vi.stubGlobal("fetch", f);
    montar();

    const montaje = await screen.findByTestId("dr-flit-montaje");
    expect(pedidasUi(f)).toEqual(["/api/v1/dr-flit/ui?producto=comparendos"]);
    expect(screen.getByRole("main")).toContainElement(montaje);
    expect(montaje.closest("[data-shell-scroll]")).toBeNull();
    expect(montaje).toHaveAttribute("data-base", "/api/v1");
    expect(montaje).toHaveAttribute("data-scope", "/bandeja");
    expect(JSON.parse(montaje.getAttribute("data-identidad")!)).toEqual({
      product: "comparendos",
      role: "admin_company",
      tenantId: "00000000-0000-7000-8000-0000000000e1",
      tenantName: "Transportes Prueba SAS",
      displayName: null,
      email: "ana@empresa-prueba.co",
    });
  });

  it("apagado: no aparece", async () => {
    const f = api(false);
    vi.stubGlobal("fetch", f);
    montar();

    await waitFor(() => expect(pedidasUi(f)).toHaveLength(1));
    await screen.findByText("pantalla base");
    expect(screen.queryByTestId("dr-flit-montaje")).toBeNull();
  });

  it("si la consulta de visibilidad falla, no aparece (apagado ante la duda)", async () => {
    const f = api("falla");
    vi.stubGlobal("fetch", f);
    montar();

    await waitFor(() => expect(pedidasUi(f)).toHaveLength(1));
    await screen.findByText("pantalla base");
    expect(screen.queryByTestId("dr-flit-montaje")).toBeNull();
  });

  it("sin la sesión del producto (cargando o con error) no consulta la visibilidad ni aparece", async () => {
    let soltar: (r: Response) => void = () => {};
    const f = api(true, () => new Promise<Response>((r) => (soltar = r)));
    vi.stubGlobal("fetch", f);
    montar();
    expect(pedidasUi(f)).toHaveLength(0);

    soltar(new Response("x", { status: 500 }));
    await screen.findByText("pantalla base");
    expect(pedidasUi(f)).toHaveLength(0);
    expect(screen.queryByTestId("dr-flit-montaje")).toBeNull();
  });

  it("Salir de la plataforma borra la conversación y después cierra la sesión por /auth/logout", async () => {
    vi.stubGlobal("fetch", api(true));
    montar();
    await screen.findByTestId("dr-flit-montaje");

    fireEvent.click(within(screen.getByRole("banner")).getByRole("button", { name: "Menú de usuario" }));
    expect(screen.queryByRole("link", { name: "Salir de la plataforma" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Salir de la plataforma" }));
    expect(orden).toEqual(["borrar", "signOut"]);
  });
});
