// HU #14956 (Feature #14944) — «Corregir rol» en invitaciones pendientes (módulo Usuarios).
// AC1: la acción aparece SOLO en filas Pendiente, junto a Reenviar y Cancelar invitación.
// AC2: guardar mantiene la invitación Pendiente, confirma y refresca la fila con el nuevo rol.
// AC3: un error conserva el rol anterior; 409 INVITATION_NOT_PENDING avisa y refresca.
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { chooseRowAction, rowActionNames } from "@/components/atom/__tests__/rowActionsMenu.helpers";
import { Usuarios } from "../Usuarios";
import { getUsers, getRoles, updateInvitationRoles } from "@/lib/api/security";
import { ApiError } from "@/lib/api/types";
import type { TenantRole, TenantUser } from "@/lib/api/security";

vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => ({
    isSuperAdmin: false,
    isAdminCompany: true,
    isOtAdmin: false,
    permissions: [],
    tenantId: "tenant-1",
    userId: "user-self",
    roleId: "role-admin",
    roleCode: "AdminCompany",
  }),
}));

vi.mock("@/lib/api/security", () => ({
  getUsers: vi.fn(),
  getRoles: vi.fn(),
  createInvitation: vi.fn(),
  assignRole: vi.fn(),
  blockUser: vi.fn(),
  unblockUser: vi.fn(),
  updateUser: vi.fn(),
  deleteUser: vi.fn(),
  restoreUser: vi.fn(),
  resendInvitation: vi.fn(),
  cancelInvitation: vi.fn(),
  updateInvitationRoles: vi.fn(),
}));

vi.mock("@/lib/api/admin-companies", () => ({
  fetchAllCompanies: vi.fn().mockResolvedValue([]),
}));

vi.mock("@/lib/api/admin-transit-office-tenants", () => ({
  fetchAllTransitOfficeTenants: vi.fn().mockResolvedValue([]),
}));

function role(id: string, name: string): TenantRole {
  return { id, code: name.toLowerCase(), name, description: null, isSystem: false, permissionCount: 0, createdAt: "2026-01-01T00:00:00Z" };
}

const ROLES = [role("role-radicador", "Radicador"), role("role-gestor", "Gestor")];

const pendingUser: TenantUser = {
  id: "invitation-1",
  fullName: "Carlos Ruiz",
  email: "carlos@flit.local",
  role: "Radicador",
  roleCode: "radicador",
  roleId: "role-radicador",
  status: "pending",
  createdAt: "2026-07-01T00:00:00Z",
  isSuspended: false,
  rowVersion: 1,
};

const activeUser: TenantUser = {
  id: "user-active",
  fullName: "Ana Torres",
  email: "ana@flit.local",
  role: "Supervisor",
  roleCode: "SUPERVISOR",
  roleId: "role-supervisor",
  status: "active",
  createdAt: "2026-06-01T00:00:00Z",
  isSuspended: false,
  rowVersion: 2,
};

async function openModal(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByText("Carlos Ruiz");
  await chooseRowAction(user, "Carlos Ruiz", /corregir rol de carlos ruiz/i);
  return screen.findByRole("dialog");
}

describe("Usuarios — Corregir rol de invitación pendiente (#14956)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(getRoles).mockResolvedValue(ROLES);
  });

  it("AC1: la fila Pendiente ofrece Corregir rol y Cancelar invitación, más Reenviar fuera del menú", async () => {
    vi.mocked(getUsers).mockResolvedValue([pendingUser]);
    const user = userEvent.setup();
    render(<Usuarios />);

    await screen.findByText("Carlos Ruiz");
    const names = await rowActionNames(user, "Carlos Ruiz");
    expect(names).toContainEqual(expect.stringMatching(/corregir rol de carlos ruiz/i));
    expect(names).toContainEqual(expect.stringMatching(/cancelar invitación a carlos ruiz/i));
    expect(screen.getByRole("button", { name: /reenviar invitación/i })).toBeInTheDocument();
  });

  it("AC1: una fila que no es Pendiente no ofrece Corregir rol", async () => {
    vi.mocked(getUsers).mockResolvedValue([activeUser]);
    const user = userEvent.setup();
    render(<Usuarios />);

    await screen.findByText("Ana Torres");
    expect(await rowActionNames(user, "Ana Torres")).not.toContainEqual(expect.stringMatching(/corregir rol/i));
  });

  it("AC2: el modal muestra persona, nota y rol actual preseleccionado", async () => {
    vi.mocked(getUsers).mockResolvedValue([pendingUser]);
    const user = userEvent.setup();
    render(<Usuarios />);

    const dialog = await openModal(user);
    expect(dialog).toHaveTextContent("Corregir rol de la invitación");
    expect(dialog).toHaveTextContent("Carlos Ruiz");
    expect(dialog).toHaveTextContent("carlos@flit.local");
    expect(dialog).toHaveTextContent("El correo ya enviado sigue sirviendo: no hace falta reenviarlo.");
    expect(await screen.findByRole("radio", { name: "Radicador" })).toBeChecked();
    expect(screen.getByRole("radio", { name: "Gestor" })).not.toBeChecked();
  });

  it("AC2: guardar envía el rol, confirma y la fila sigue Pendiente con el nuevo rol", async () => {
    vi.mocked(getUsers)
      .mockResolvedValueOnce([pendingUser])
      .mockResolvedValueOnce([{ ...pendingUser, role: "Gestor", roleCode: "gestor", roleId: "role-gestor" }]);
    vi.mocked(updateInvitationRoles).mockResolvedValue({ invitationId: "invitation-1", roleIds: ["role-gestor"] });
    const user = userEvent.setup();
    render(<Usuarios />);

    await openModal(user);
    await user.click(await screen.findByRole("radio", { name: "Gestor" }));
    await user.click(screen.getByRole("button", { name: /guardar rol/i }));

    await waitFor(() => expect(updateInvitationRoles).toHaveBeenCalledWith("invitation-1", ["role-gestor"]));
    expect(await screen.findByText("Rol actualizado. Carlos Ruiz sigue pendiente.")).toBeInTheDocument();
    await waitFor(() => expect(getUsers).toHaveBeenCalledTimes(2));
    expect(await screen.findAllByText(/pendiente/i)).not.toHaveLength(0);
  });

  it("AC3: un error de política muestra el mensaje, conserva el rol anterior y deja el modal abierto", async () => {
    vi.mocked(getUsers).mockResolvedValue([pendingUser]);
    vi.mocked(updateInvitationRoles).mockRejectedValue(
      new ApiError(422, "Unprocessable", { error: "x", code: "ADMIN_ROLE_NOT_ASSIGNABLE", message: "x" }),
    );
    const user = userEvent.setup();
    render(<Usuarios />);

    await openModal(user);
    await user.click(await screen.findByRole("radio", { name: "Gestor" }));
    await user.click(screen.getByRole("button", { name: /guardar rol/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/rol de administrador/i);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    // La fila no cambió: sigue con el rol anterior y no se recargó el listado.
    expect(getUsers).toHaveBeenCalledTimes(1);
    expect(screen.queryByText(/sigue pendiente/i)).not.toBeInTheDocument();
  });

  it("AC3: 409 INVITATION_NOT_PENDING avisa «La invitación ya no está pendiente.» y refresca", async () => {
    vi.mocked(getUsers).mockResolvedValueOnce([pendingUser]).mockResolvedValueOnce([]);
    vi.mocked(updateInvitationRoles).mockRejectedValue(
      new ApiError(409, "Conflict", { error: "x", code: "INVITATION_NOT_PENDING", message: "x" }),
    );
    const user = userEvent.setup();
    render(<Usuarios />);

    await openModal(user);
    await user.click(await screen.findByRole("radio", { name: "Gestor" }));
    await user.click(screen.getByRole("button", { name: /guardar rol/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent("La invitación ya no está pendiente.");
    await waitFor(() => expect(getUsers).toHaveBeenCalledTimes(2));
  });
});
