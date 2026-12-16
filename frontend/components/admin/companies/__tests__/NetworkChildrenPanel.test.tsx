import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { NetworkChildrenPanel } from "../NetworkChildrenPanel";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock("@/lib/api/admin-companies", () => ({
  fetchCompanyChildren: vi.fn(),
  createChildCompany: vi.fn(),
  inviteChildCompanyUser: vi.fn(),
  setChildCompaniesStatusBulk: vi.fn(),
}));

import { fetchCompanyChildren, setChildCompaniesStatusBulk } from "@/lib/api/admin-companies";

describe("NetworkChildrenPanel (HU #12356)", () => {
  beforeEach(() => {
    vi.mocked(fetchCompanyChildren).mockReset();
  });

  it("muestra estado vacío con CTA de alta", async () => {
    vi.mocked(fetchCompanyChildren).mockResolvedValue([]);

    render(<NetworkChildrenPanel headTenantId="head-1" headTenantType="CONCESION" />);

    expect(await screen.findByText(/aún no tienes clientes en tu red/i)).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: /agregar cliente a la red/i })[0]).toBeInTheDocument();
  });

  it("muestra hijos en estado lleno", async () => {
    vi.mocked(fetchCompanyChildren).mockResolvedValue([
      {
        id: "child-1",
        nit: "900111222-3",
        razonSocial: "Hijo Demo S.A.S.",
        code: "HIJODEMO",
        tenantType: "CONCESIONARIO",
        estadoActivo: true,
        fechaVinculacion: "2026-09-01T00:00:00Z",
        rowVersion: 1,
      },
    ]);

    render(<NetworkChildrenPanel headTenantId="head-1" headTenantType="CONCESION" />);

    await waitFor(() => expect(screen.getByText("Hijo Demo S.A.S.")).toBeInTheDocument());
    expect(screen.queryByText(/vincular cliente existente/i)).not.toBeInTheDocument();
  });

  it("el interruptor de la fila abre la confirmación para desactivar al cliente", async () => {
    vi.mocked(fetchCompanyChildren).mockResolvedValue([
      {
        id: "child-1",
        nit: "900111222-3",
        razonSocial: "Hijo Demo S.A.S.",
        code: "HIJODEMO",
        tenantType: "CONCESIONARIO",
        estadoActivo: true,
        fechaVinculacion: "2026-09-01T00:00:00Z",
        rowVersion: 1,
      },
    ]);

    render(<NetworkChildrenPanel headTenantId="head-1" headTenantType="CONCESION" />);
    const user = userEvent.setup();
    await user.click(await screen.findByRole("switch", { name: "Desactivar Hijo Demo S.A.S." }));
    expect(await screen.findByRole("dialog")).toHaveTextContent(/desactivar a/i);
    expect(screen.getByRole("switch", { name: "Desactivar Hijo Demo S.A.S." })).toBeChecked();
  });

  describe("selección múltiple (HU #14954)", () => {
    const mk = (id: string, razonSocial: string, estadoActivo = true) => ({
      id,
      nit: "900",
      razonSocial,
      code: id,
      tenantType: "CONCESIONARIO",
      estadoActivo,
      fechaVinculacion: "2026-09-01T00:00:00Z",
      rowVersion: 1,
    });

    async function renderar() {
      vi.mocked(fetchCompanyChildren).mockResolvedValue([
        mk("a", "Alfa S.A.S."),
        mk("b", "Beta S.A.S."),
        mk("c", "Gamma S.A.S.", false),
      ]);
      vi.mocked(setChildCompaniesStatusBulk).mockReset();
      render(<NetworkChildrenPanel headTenantId="head-1" headTenantType="CONCESION" />);
      await screen.findByText("Alfa S.A.S.");
    }

    it("sin selección los botones están deshabilitados y la inactiva sí se puede marcar", async () => {
      await renderar();
      expect(screen.getByRole("button", { name: /desactivar seleccionadas/i })).toBeDisabled();
      expect(screen.getByRole("button", { name: /^activar seleccionadas$/i })).toBeDisabled();
      expect(screen.getByRole("checkbox", { name: "Seleccionar Gamma S.A.S." })).toBeEnabled();
    });

    it("confirma nombrando las dos y las deja inactivas", async () => {
      await renderar();
      const user = userEvent.setup();
      vi.mocked(setChildCompaniesStatusBulk).mockResolvedValue([
        { ...mk("a", "Alfa S.A.S."), estadoActivo: false, rowVersion: 2 },
        { ...mk("b", "Beta S.A.S."), estadoActivo: false, rowVersion: 2 },
      ] as never);
      await user.click(screen.getByRole("checkbox", { name: /seleccionar todas las hijas de esta página/i }));
      expect(screen.getByText(/3 hijas seleccionadas/i)).toBeInTheDocument();
      await user.click(screen.getByRole("button", { name: /desactivar seleccionadas/i }));
      const dialog = await screen.findByRole("dialog");
      expect(within(dialog).getByText(/¿Desactivar 2 compañías hijas\?/)).toBeInTheDocument();
      expect(within(dialog).getByText("Alfa S.A.S.")).toBeInTheDocument();
      expect(within(dialog).getByText("Beta S.A.S.")).toBeInTheDocument();
      await user.click(within(dialog).getByRole("button", { name: "Desactivar" }));
      await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
      expect(setChildCompaniesStatusBulk).toHaveBeenCalledWith("head-1", ["a", "b"], false);
      expect(screen.getAllByText("Inactivo")).toHaveLength(3);
      expect(screen.getByText(/0 hijas seleccionadas/i)).toBeInTheDocument();
    });

    it("cancelar no cambia nada", async () => {
      await renderar();
      const user = userEvent.setup();
      await user.click(screen.getByRole("checkbox", { name: "Seleccionar Alfa S.A.S." }));
      await user.click(screen.getByRole("button", { name: /desactivar seleccionadas/i }));
      await user.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Cancelar" }));
      expect(setChildCompaniesStatusBulk).not.toHaveBeenCalled();
      expect(screen.getAllByText("Activo")).toHaveLength(2);
    });

    it("error muestra el mensaje y todas siguen activas", async () => {
      await renderar();
      const user = userEvent.setup();
      vi.mocked(setChildCompaniesStatusBulk).mockRejectedValue(new Error("x"));
      await user.click(screen.getByRole("checkbox", { name: /seleccionar todas las hijas de esta página/i }));
      await user.click(screen.getByRole("button", { name: /desactivar seleccionadas/i }));
      const dialog = await screen.findByRole("dialog");
      await user.click(within(dialog).getByRole("button", { name: "Desactivar" }));
      expect(await within(dialog).findByText("No se pudo cambiar el estado del cliente.")).toBeInTheDocument();
      expect(screen.getAllByText("Activo")).toHaveLength(2);
    });

    it("activar seleccionadas usa el botón de activar y conserva la llamada en lote", async () => {
      await renderar();
      const user = userEvent.setup();
      vi.mocked(setChildCompaniesStatusBulk).mockResolvedValue([
        { ...mk("c", "Gamma S.A.S."), estadoActivo: true, rowVersion: 2 },
      ] as never);
      await user.click(screen.getByRole("checkbox", { name: "Seleccionar Gamma S.A.S." }));
      await user.click(screen.getByRole("button", { name: /^activar seleccionadas$/i }));
      const dialog = await screen.findByRole("dialog");
      expect(within(dialog).getByText(/¿Activar 1 compañía hija\?/)).toBeInTheDocument();
      await user.click(within(dialog).getByRole("button", { name: "Activar" }));
      await waitFor(() => expect(setChildCompaniesStatusBulk).toHaveBeenCalledWith("head-1", ["c"], true));
    });
  });
});
