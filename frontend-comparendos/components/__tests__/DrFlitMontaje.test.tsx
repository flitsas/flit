import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { DrFlitIdentity } from "@flit/dr-flit/contracts";
import { ComparendosShell } from "@/components/ComparendosShell";
import { identidadDrFlit, rolDrFlit } from "@/components/DrFlitMount";

// Épica #14791 (HU #14926): DR. FLIT se monta en el `overlay` del Shell, con la identidad armada desde la sesión del
// layout, solo cuando la sesión del producto ya abrió; y «Salir» pasa por el cierre que borra la conversación.

vi.mock("next/navigation", () => ({ usePathname: () => "/", useRouter: () => ({ replace: vi.fn(), push: vi.fn() }) }));

const signOut = vi.fn();
vi.mock("@flit/auth/client", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@flit/auth/client")>()),
  signOut: () => signOut(),
}));

// El componente real (del paquete) aún no existe: se reemplaza por una marca que expone la identidad que recibiría.
vi.mock("@/components/DrFlitMount", async (importOriginal) => {
  const real = await importOriginal<typeof import("@/components/DrFlitMount")>();
  return {
    ...real,
    DrFlitMount: ({ user }: { user: Parameters<typeof real.identidadDrFlit>[0] }) => (
      <div data-testid="dr-flit-montaje" data-identidad={JSON.stringify(real.identidadDrFlit(user))} />
    ),
  };
});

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

const identidad = () => JSON.parse(screen.getByTestId("dr-flit-montaje").getAttribute("data-identidad")!) as DrFlitIdentity;

function montar() {
  return render(
    <ComparendosShell user={usuario} tramitesUrl="https://tramites.prueba">
      <p>pantalla base</p>
    </ComparendosShell>,
  );
}

beforeEach(() => signOut.mockReset());
afterEach(() => vi.unstubAllGlobals());

describe("ComparendosShell — DR. FLIT", () => {
  it("con la sesión abierta monta DR. FLIT en el overlay con producto comparendos e identidad del layout", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(Response.json(sesion)));
    montar();

    const montaje = await screen.findByTestId("dr-flit-montaje");
    expect(screen.getByRole("main")).toContainElement(montaje);
    expect(montaje.closest("[data-shell-scroll]")).toBeNull();
    expect(identidad()).toEqual({
      product: "comparendos",
      role: "admin_company",
      tenantId: "00000000-0000-7000-8000-0000000000e1",
      tenantName: "Transportes Prueba SAS",
      displayName: null,
      email: "ana@empresa-prueba.co",
    });
  });

  it("mientras carga la sesión del producto, o si falla, no monta DR. FLIT", async () => {
    let soltar: (r: Response) => void = () => {};
    vi.stubGlobal("fetch", vi.fn(() => new Promise<Response>((r) => (soltar = r))));
    montar();
    expect(screen.queryByTestId("dr-flit-montaje")).toBeNull();

    soltar(new Response("x", { status: 500 }));
    await screen.findByText("pantalla base");
    expect(screen.queryByTestId("dr-flit-montaje")).toBeNull();
  });

  it("Salir de la plataforma es un botón que cierra la sesión por /auth/logout (borrando antes la conversación)", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(Response.json(sesion)));
    montar();
    await screen.findByTestId("dr-flit-montaje");

    fireEvent.click(within(screen.getByRole("banner")).getByRole("button", { name: "Menú de usuario" }));
    expect(screen.queryByRole("link", { name: "Salir de la plataforma" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Salir de la plataforma" }));
    expect(signOut).toHaveBeenCalledTimes(1);
  });
});

describe("identidad de DR. FLIT desde la sesión del layout", () => {
  const base = { email: "x@y.co", tenantId: "t-1", tenantName: "Empresa", roles: [] as string[], isSuperAdmin: false };

  it("rol con la precedencia de Trámites: superadmin > ot_admin > admin_company > gestor", () => {
    expect(rolDrFlit({ ...base, isSuperAdmin: true, roles: ["AdminCompany", "ot_admin"] })).toBe("superadmin");
    expect(rolDrFlit({ ...base, roles: ["AdminCompany", "ot_admin"] })).toBe("ot_admin");
    expect(rolDrFlit({ ...base, entityType: "TRANSIT_OFFICE" })).toBe("ot_admin");
    expect(rolDrFlit({ ...base, roles: ["AdminCompany"] })).toBe("admin_company");
    expect(rolDrFlit({ ...base, roles: ["gestor_comparendos"] })).toBe("gestor");
  });

  it("el SuperAdmin va sin compañía: el backend usa la del token", () => {
    const id = identidadDrFlit({ ...base, isSuperAdmin: true });
    expect(id.tenantId).toBeNull();
    expect(id.tenantName).toBeNull();
    expect(id.role).toBe("superadmin");
  });
});
