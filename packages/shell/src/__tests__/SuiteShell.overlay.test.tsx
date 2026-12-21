import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import { Box } from "lucide-react";
import { SuiteShell } from "../SuiteShell";

// Épica #14791 (HU #14926): las apps de la suite montan DR. FLIT en el `overlay` del Shell. Esta prueba fija que la capa
// se pinta en los dos layouts y, en `app`, fuera del contenedor con scroll (así el botón flotante no se va con el
// contenido) y después del dock (queda encima de él en el orden de pintado).
vi.mock("next/navigation", () => ({ usePathname: () => "/" }));
afterEach(cleanup);

const nav = {
  sections: [{ id: "operacion", label: "Operación", icon: Box, side: "left" as const }],
  items: [{ key: "inicio", label: "Inicio", href: "/", section: "operacion", icon: Box }],
};
const user = { email: "ana@empresa.co", tenantName: "Empresa Uno", permissions: [], isSuperAdmin: false };
const capa = <div data-testid="capa-flotante">asistente</div>;

describe("SuiteShell — overlay", () => {
  it("layout app: pinta la capa dentro del main, fuera del scroll y después del dock", () => {
    render(
      <SuiteShell productCode="comparendos" productName="Comparendos" nav={nav} user={user} layout="app" overlay={capa}>
        contenido
      </SuiteShell>,
    );

    const overlay = screen.getByTestId("capa-flotante");
    const main = screen.getByRole("main");
    expect(main).toContainElement(overlay);
    expect(overlay.closest("[data-shell-scroll]")).toBeNull();
    const dock = screen.getByRole("navigation", { name: "Navegación principal" });
    expect(dock.compareDocumentPosition(overlay) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("layout page: también pinta la capa, fuera del main", () => {
    render(
      <SuiteShell productCode="plataforma" productName="Inicio" nav={nav} user={user} overlay={capa}>
        contenido
      </SuiteShell>,
    );

    const overlay = screen.getByTestId("capa-flotante");
    expect(screen.getByRole("main")).not.toContainElement(overlay);
  });

  it("sin overlay no aparece nada extra", () => {
    render(
      <SuiteShell productCode="iruc" productName="IRUC" nav={nav} user={user} layout="app">
        contenido
      </SuiteShell>,
    );
    expect(screen.queryByTestId("capa-flotante")).toBeNull();
  });
});
