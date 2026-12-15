// HU #14958 (Feature #14944) — campo «Nombre del rol» en el cuadro de edición de rol del Panel SA.
// El nombre y los permisos viajan en UNA sola llamada; vacío no envía nada.
// Bug #15093: el nombre de un rol de sistema también se puede corregir; el código no cambia.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { RbacAdmin } from "../RbacAdmin";
import { chooseRowAction } from "@/components/atom/__tests__/rowActionsMenu.helpers";

const getRole = vi.fn();
const setRolePermissions = vi.fn();

vi.mock("@/lib/api/superadmin-client", async () => {
  class SuperadminApiError extends Error {
    constructor(readonly status: number, readonly body: unknown, mensaje: string) {
      super(mensaje);
    }
  }
  return {
    SuperadminApiError,
    superadminClient: {
      listModules: vi.fn().mockResolvedValue([]),
      listCompanies: vi.fn().mockResolvedValue({ data: [] }),
      listRoles: vi.fn((type: string) =>
        Promise.resolve(
          type === "COMPANY"
            ? [
                { id: "role-1", targetEntityType: "COMPANY", code: "VIS", name: "Visualisar", description: "", isSystem: false, isActive: true, permissionCount: 2, createdAt: "2026-01-01T00:00:00Z" },
                { id: "role-sys", targetEntityType: "COMPANY", code: "ADM", name: "Administrador", description: "", isSystem: true, isActive: true, permissionCount: 2, createdAt: "2026-01-01T00:00:00Z" },
              ]
            : [],
        ),
      ),
      getRole: (...a: unknown[]) => getRole(...a),
      setRolePermissions: (...a: unknown[]) => setRolePermissions(...a),
    },
  };
});

vi.mock("@/lib/api/security", () => ({
  getAccessibleModules: vi.fn().mockResolvedValue([
    { id: "md", code: "dashboard", name: "Inicio", sortOrder: 0, actions: [{ id: "ini-r", slug: "dashboard.read", name: "Ver inicio" }] },
  ]),
}));

async function openEditor(roleName: string) {
  const user = userEvent.setup();
  render(<RbacAdmin />);
  await user.click(await screen.findByRole("button", { name: /roles del sistema/i }));
  await chooseRowAction(user, roleName, new RegExp(`editar permisos de ${roleName}`, "i"));
  const dialog = await screen.findByRole("dialog");
  await within(dialog).findByRole("checkbox", { name: "Ver inicio" });
  return { user, dialog };
}

beforeEach(() => {
  vi.clearAllMocks();
  getRole.mockResolvedValue({ permissions: [{ id: "ini-r" }] });
  setRolePermissions.mockResolvedValue({ permissions: [{ id: "ini-r" }] });
});

describe("RbacAdmin — nombre del rol en el cuadro de edición (HU #14958)", () => {
  it("renombra «Visualisar» → «Visualizar» conservando los permisos, en una sola llamada", async () => {
    const { user, dialog } = await openEditor("Visualisar");
    expect(within(dialog).getByText("Editar rol")).toBeInTheDocument();
    const nombre = within(dialog).getByLabelText("Nombre del rol");
    expect(nombre).toHaveValue("Visualisar");
    expect(nombre).toHaveAttribute("maxlength", "100");

    await user.clear(nombre);
    await user.type(nombre, "Visualizar");
    await user.click(within(dialog).getByRole("button", { name: /guardar permisos/i }));

    await waitFor(() => expect(setRolePermissions).toHaveBeenCalledTimes(1));
    expect(setRolePermissions).toHaveBeenCalledWith("role-1", ["ini-r"], { name: "Visualizar" });
  });

  it("nombre vacío o solo espacios: muestra el mensaje bajo el campo y no envía nada", async () => {
    const { user, dialog } = await openEditor("Visualisar");
    const nombre = within(dialog).getByLabelText("Nombre del rol");
    await user.clear(nombre);
    await user.type(nombre, "   ");
    // Aunque no quede ningún permiso, gana el mensaje del nombre.
    await user.click(within(dialog).getByRole("checkbox", { name: "Ver inicio" }));
    await user.click(within(dialog).getByRole("button", { name: /guardar permisos/i }));

    expect(await within(dialog).findByText("El nombre no puede quedar vacío.")).toBeInTheDocument();
    expect(nombre).toHaveAttribute("aria-invalid", "true");
    expect(setRolePermissions).not.toHaveBeenCalled();
  });

  it("rol de sistema: el nombre se puede corregir y viaja en la misma llamada", async () => {
    const { user, dialog } = await openEditor("Administrador");
    const nombre = within(dialog).getByLabelText("Nombre del rol");
    expect(nombre).not.toHaveAttribute("readonly");
    expect(nombre).toHaveValue("Administrador");

    await user.clear(nombre);
    await user.type(nombre, "Administrador general");
    await user.click(within(dialog).getByRole("button", { name: /guardar permisos/i }));
    await waitFor(() =>
      expect(setRolePermissions).toHaveBeenCalledWith("role-sys", ["ini-r"], { name: "Administrador general" }),
    );
  });

  it("mapea el 422 ROLE_NAME_TOO_LONG a un mensaje bajo el campo", async () => {
    setRolePermissions.mockRejectedValue(Object.assign(new Error("422"), { status: 422, body: { code: "ROLE_NAME_TOO_LONG" } }));
    const { user, dialog } = await openEditor("Visualisar");
    await user.type(within(dialog).getByLabelText("Nombre del rol"), "x");
    await user.click(within(dialog).getByRole("button", { name: /guardar permisos/i }));
    expect(await within(dialog).findByText("El nombre no puede superar 100 caracteres.")).toBeInTheDocument();
  });
});
