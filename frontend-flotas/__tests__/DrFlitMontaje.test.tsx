import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { DrFlitIdentity } from "@flit/dr-flit/contracts";
import { FlotasShell } from "@/components/FlotasShell";

// Épica #14791 (HU #14926): DR. FLIT se monta en el `overlay` del Shell con la identidad armada desde la sesión del
// layout, y «Salir» pasa por el cierre que borra la conversación.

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
  roles: ["gestor"],
  isSuperAdmin: false,
};

function montar() {
  return render(
    <FlotasShell user={usuario} tramitesUrl="https://tramites.prueba">
      <p>pantalla base</p>
    </FlotasShell>,
  );
}

beforeEach(() => {
  signOut.mockReset();
  // Lo que la barra pida por su cuenta (p. ej. avisos) responde vacío.
  vi.stubGlobal("fetch", vi.fn(async () => Response.json({ items: [] })));
});
afterEach(() => vi.unstubAllGlobals());

describe("FlotasShell — DR. FLIT", () => {
  it("monta DR. FLIT en el overlay, fuera del scroll, con producto flotas e identidad del layout", () => {
    montar();

    const montaje = screen.getByTestId("dr-flit-montaje");
    expect(screen.getByRole("main")).toContainElement(montaje);
    expect(montaje.closest("[data-shell-scroll]")).toBeNull();
    expect(JSON.parse(montaje.getAttribute("data-identidad")!) as DrFlitIdentity).toEqual({
      product: "flotas",
      role: "gestor",
      tenantId: "00000000-0000-7000-8000-0000000000e1",
      tenantName: "Transportes Prueba SAS",
      displayName: null,
      email: "ana@empresa-prueba.co",
    });
  });

  it("Salir de la plataforma es un botón que cierra la sesión por /auth/logout (borrando antes la conversación)", () => {
    montar();

    fireEvent.click(within(screen.getByRole("banner")).getByRole("button", { name: "Menú de usuario" }));
    expect(screen.queryByRole("link", { name: "Salir de la plataforma" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Salir de la plataforma" }));
    expect(signOut).toHaveBeenCalledTimes(1);
  });
});
