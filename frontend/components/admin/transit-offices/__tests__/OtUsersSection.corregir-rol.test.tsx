// HU #14956 (Feature #14944) — «Corregir rol» en invitaciones pendientes del hub OT.
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { OtUsersSection } from "../OtUsersSection";
import { fetchOtUsers, updateOtInvitationRoles } from "@/lib/api/admin-ot-security";
import { getRoles } from "@/lib/api/security";
import { ApiError } from "@/lib/api/types";
import type { OtUserItem } from "@/lib/api/admin-ot-security";
import type { TenantRole } from "@/lib/api/security";
import { chooseRowAction, rowActionNames } from "@/components/atom/__tests__/rowActionsMenu.helpers";

vi.mock("@/lib/api/admin-ot-security", () => ({
  fetchOtUsers: vi.fn(),
  inviteOtUser: vi.fn(),
  suspendOtUser: vi.fn(),
  unsuspendOtUser: vi.fn(),
  updateOtUser: vi.fn(),
  deleteOtUser: vi.fn(),
  resendOtInvitation: vi.fn(),
  cancelOtInvitation: vi.fn(),
  reactivateOtInvitation: vi.fn(),
  updateOtInvitationRoles: vi.fn(),
}));

vi.mock("@/lib/api/security", () => ({
  getRoles: vi.fn(),
  assignRole: vi.fn(),
  restoreUser: vi.fn(),
}));

vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => ({
    isSuperAdmin: false,
    isAdminCompany: false,
    isOtAdmin: true,
    permissions: [],
    tenantId: "ot-tenant-1",
    userId: "u-self",
    roleId: "role-1",
    roleCode: "ot_admin",
  }),
}));

function role(id: string, name: string, code: string): TenantRole {
  return { id, code, name, description: null, isSystem: false, permissionCount: 0, createdAt: "2026-01-01T00:00:00Z" };
}

const pendingUser: OtUserItem = {
  id: "invitation-ot-1",
  fullName: "Marta Gómez",
  email: "marta@transito.gov.co",
  role: "Operador OT",
  roleCode: "operador_ot",
  roleId: "role-op",
  status: "pending",
  createdAt: "2026-07-01T00:00:00Z",
  isSuspended: false,
  rowVersion: 1,
};

const activeUser: OtUserItem = {
  id: "u-1",
  fullName: "Laura García",
  email: "laura@transito.gov.co",
  role: "Operador OT",
  roleCode: "operador_ot",
  roleId: "role-op",
  status: "active",
  createdAt: "2026-06-23T10:00:00Z",
  isSuspended: false,
  rowVersion: 7,
};

function renderSection() {
  return render(
    <ToastProvider>
      <OtUsersSection transitOfficeId="ot-1" />
    </ToastProvider>,
  );
}

describe("OtUsersSection — Corregir rol de invitación pendiente (#14956)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(getRoles).mockResolvedValue([
      role("role-op", "Operador OT", "operador_ot"),
      role("role-adm", "Auditor OT", "auditor_ot"),
    ]);
  });

  it("AC1: Corregir rol aparece solo en filas Pendiente", async () => {
    vi.mocked(fetchOtUsers).mockResolvedValue({ data: [pendingUser, activeUser] });
    const user = userEvent.setup();
    renderSection();

    await screen.findByText("Marta Gómez");
    expect(await rowActionNames(user, "Marta Gómez")).toContainEqual(expect.stringMatching(/corregir rol de marta gómez/i));
    expect(await rowActionNames(user, "Laura García")).not.toContainEqual(expect.stringMatching(/corregir rol/i));
  });

  it("AC2: guardar llama al cliente OT con el scope, confirma y refresca el listado", async () => {
    vi.mocked(fetchOtUsers).mockResolvedValue({ data: [pendingUser] });
    vi.mocked(updateOtInvitationRoles).mockResolvedValue({ invitationId: "invitation-ot-1", roleIds: ["role-adm"] });
    const user = userEvent.setup();
    renderSection();

    await screen.findByText("Marta Gómez");
    await chooseRowAction(user, "Marta Gómez", /corregir rol de marta gómez/i);
    expect(await screen.findByRole("radio", { name: "Operador OT" })).toBeChecked();
    await user.click(screen.getByRole("radio", { name: "Auditor OT" }));
    await user.click(screen.getByRole("button", { name: /guardar rol/i }));

    await waitFor(() =>
      expect(updateOtInvitationRoles).toHaveBeenCalledWith("invitation-ot-1", ["role-adm"], { transitOfficeId: "ot-1" }),
    );
    await waitFor(() => expect(fetchOtUsers).toHaveBeenCalledTimes(2));
    expect((await screen.findAllByText(/Rol actualizado\. Marta Gómez sigue pendiente\./)).length).toBeGreaterThan(0);
  });

  it("AC3: un error conserva el rol anterior y muestra el mensaje", async () => {
    vi.mocked(fetchOtUsers).mockResolvedValue({ data: [pendingUser] });
    vi.mocked(updateOtInvitationRoles).mockRejectedValue(
      new ApiError(422, "Unprocessable", { error: "x", code: "ROLE_NOT_FOUND", message: "x" }),
    );
    const user = userEvent.setup();
    renderSection();

    await screen.findByText("Marta Gómez");
    await chooseRowAction(user, "Marta Gómez", /corregir rol de marta gómez/i);
    await user.click(await screen.findByRole("radio", { name: "Auditor OT" }));
    await user.click(screen.getByRole("button", { name: /guardar rol/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/ya no existe/i);
    expect(fetchOtUsers).toHaveBeenCalledTimes(1);
  });
});
