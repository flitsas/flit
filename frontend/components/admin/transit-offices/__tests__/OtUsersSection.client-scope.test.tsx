// Alcance de clientes por usuario del OT: Admin OT y Super Admin eligen «Todos los clientes» o «Clientes
// específicos» al editar e invitar; el Gestor OT no ve la sección y nadie edita su propio alcance.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { OtUsersSection } from "../OtUsersSection";
import {
  fetchOtClientCompanies,
  fetchOtUserClientScope,
  fetchOtUsers,
  inviteOtUser,
  setOtUserClientScope,
  updateOtUser,
} from "@/lib/api/admin-ot-security";
import type { OtUserItem } from "@/lib/api/admin-ot-security";
import { ApiError } from "@/lib/api/types";
import { getRoles } from "@/lib/api/security";
import { chooseRowAction } from "@/components/atom/__tests__/rowActionsMenu.helpers";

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
  fetchOtClientCompanies: vi.fn(),
  fetchOtUserClientScope: vi.fn(),
  setOtUserClientScope: vi.fn(),
}));
vi.mock("@/lib/api/security", () => ({
  restoreUser: vi.fn(),
  assignRole: vi.fn(),
  getRoles: vi.fn(),
}));
vi.mock("@/lib/api/superadmin-client", () => ({
  superadminClient: { getRole: vi.fn(), listRoles: vi.fn() },
}));
vi.mock("@/lib/api/permission-overrides", () => ({
  countUserOverrides: vi.fn().mockResolvedValue({ count: 0 }),
}));

const session = vi.hoisted(() => ({ isOtAdmin: true }));
vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => ({
    isSuperAdmin: false,
    isAdminCompany: false,
    isOtAdmin: session.isOtAdmin,
    permissions: [],
    tenantId: "ot-tenant-1",
    userId: "u-self",
    roleId: "r-adm",
    roleCode: session.isOtAdmin ? "ot_admin" : "gestor_tramites_ot",
  }),
}));

const mk = (over: Partial<OtUserItem>): OtUserItem => ({
  id: "u-1",
  fullName: "Gina Gestora",
  email: "gina@transito.gov.co",
  role: "Gestor OT",
  roleCode: "gestor_tramites_ot",
  roleId: "r-gestor",
  status: "active",
  createdAt: "2026-10-01T00:00:00Z",
  isSuspended: false,
  rowVersion: 3,
  ...over,
});
const gina = mk({});
const hugo = mk({
  id: "u-3",
  fullName: "Hugo Limitado",
  email: "hugo@transito.gov.co",
  clientScope: { mode: "especificos", clientCount: 2 },
});
const yo = mk({
  id: "u-self",
  fullName: "Yo Mismo",
  email: "yo@transito.gov.co",
  role: "Administrador OT",
  roleCode: "ot_admin",
  roleId: "r-adm",
});

const roles = [
  {
    id: "r-adm",
    code: "ot_admin",
    name: "Administrador OT",
    description: null,
    isSystem: true,
    permissionCount: 8,
    createdAt: "",
    productCode: "tramites",
  },
  {
    id: "r-gestor",
    code: "gestor_tramites_ot",
    name: "Gestor OT",
    description: null,
    isSystem: true,
    permissionCount: 2,
    createdAt: "",
    productCode: "tramites",
  },
];

const companies = [
  { tenantId: "c-1", name: "Transportes Alfa", nit: "900123456" },
  { tenantId: "c-2", name: "Logística Beta", nit: "800765432" },
  { tenantId: "c-3", name: "Carga Gamma", nit: null },
];

const renderSection = () =>
  render(
    <ToastProvider>
      <OtUsersSection transitOfficeId="ot-1" />
    </ToastProvider>,
  );

async function openEdit(name: string) {
  const user = userEvent.setup();
  renderSection();
  await screen.findByText(name);
  await chooseRowAction(user, name, `Editar usuario ${name}`);
  const dialog = await screen.findByRole("dialog");
  return { user, dialog };
}

beforeEach(() => {
  vi.clearAllMocks();
  session.isOtAdmin = true;
  vi.mocked(fetchOtUsers).mockResolvedValue({ data: [gina, hugo, yo] });
  vi.mocked(getRoles).mockResolvedValue(roles);
  vi.mocked(fetchOtClientCompanies).mockResolvedValue({ items: companies });
  vi.mocked(fetchOtUserClientScope).mockResolvedValue({ mode: "todos", clients: [] });
  vi.mocked(setOtUserClientScope).mockResolvedValue(undefined);
  vi.mocked(updateOtUser).mockResolvedValue(undefined);
  vi.mocked(inviteOtUser).mockResolvedValue({
    invitationId: "i-1",
    email: "x",
    emailSent: true,
  } as never);
});

describe("OtUsersSection — alcance de clientes", () => {
  it("la tabla muestra «Todos los clientes» o «N clientes» junto al rol", async () => {
    renderSection();
    await screen.findByText("Hugo Limitado");
    const etiquetas = screen.getAllByTestId("user-client-scope").map((e) => e.textContent);
    expect(etiquetas).toContain("2 clientes");
    expect(etiquetas).toContain("Todos los clientes");
  });

  it("editar: por defecto queda «Todos los clientes» y guardar no llama al PUT de alcance", async () => {
    const { user, dialog } = await openEdit("Gina Gestora");
    expect(await within(dialog).findByRole("radio", { name: "Todos los clientes" })).toBeChecked();
    expect(within(dialog).queryByTestId("ot-clientes")).not.toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    await waitFor(() => expect(updateOtUser).toHaveBeenCalled());
    expect(setOtUserClientScope).not.toHaveBeenCalled();
  });

  it("editar: cambiar a clientes específicos y guardar llama al PUT con los ids", async () => {
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));
    await user.click(await within(dialog).findByRole("checkbox", { name: /Transportes Alfa/ }));
    await user.click(within(dialog).getByRole("checkbox", { name: /Logística Beta/ }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));

    await waitFor(() =>
      expect(setOtUserClientScope).toHaveBeenCalledWith(
        "u-1",
        { mode: "especificos", clientTenantIds: ["c-1", "c-2"] },
        { transitOfficeId: "ot-1" },
      ),
    );
    await waitFor(() => expect(updateOtUser).toHaveBeenCalled());
  });

  it("editar: precarga el alcance vigente del usuario", async () => {
    vi.mocked(fetchOtUserClientScope).mockResolvedValue({
      mode: "especificos",
      clients: [{ tenantId: "c-3", name: "Carga Gamma" }],
    });
    const { dialog } = await openEdit("Hugo Limitado");
    expect(
      await within(dialog).findByRole("radio", { name: "Clientes específicos" }),
    ).toBeChecked();
    expect(within(dialog).getByRole("button", { name: "Quitar Carga Gamma" })).toBeInTheDocument();
  });

  it("editar: con «específicos» y sin clientes muestra la validación y no deja guardar", async () => {
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));

    expect(await within(dialog).findByText(/elige al menos un cliente/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Guardar cambios" })).toBeDisabled();
    expect(setOtUserClientScope).not.toHaveBeenCalled();
  });

  it("editar: un error del servidor (CLIENT_SCOPE_INVALID_CLIENT) se muestra claro y no guarda el usuario", async () => {
    vi.mocked(setOtUserClientScope).mockRejectedValue(
      new ApiError(400, "Bad Request", { error: "CLIENT_SCOPE_INVALID_CLIENT" }),
    );
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));
    await user.click(await within(dialog).findByRole("checkbox", { name: /Transportes Alfa/ }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));

    expect(
      await within(dialog).findByText(/ya no pertenece a este organismo/i),
    ).toBeInTheDocument();
    expect(updateOtUser).not.toHaveBeenCalled();
  });

  it("editar: error al cargar el alcance ofrece reintentar", async () => {
    vi.mocked(fetchOtUserClientScope).mockRejectedValueOnce(new Error("red"));
    const { user, dialog } = await openEdit("Gina Gestora");
    expect(await within(dialog).findByText(/no se pudo cargar el alcance/i)).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Reintentar" }));
    expect(await within(dialog).findByRole("radio", { name: "Todos los clientes" })).toBeChecked();
  });

  it("nadie edita su propio alcance: en su fila se explica y no hay selector ni consulta", async () => {
    const { dialog } = await openEdit("Yo Mismo");
    expect(await within(dialog).findByTestId("client-scope-self")).toHaveTextContent(
      /no puedes cambiar tu propio alcance/i,
    );
    expect(
      within(dialog).queryByRole("radio", { name: "Clientes específicos" }),
    ).not.toBeInTheDocument();
    expect(fetchOtUserClientScope).not.toHaveBeenCalled();
  });

  it("el Gestor OT con Usuarios delegado no ve la sección ni al editar ni al invitar", async () => {
    session.isOtAdmin = false;
    const { user, dialog } = await openEdit("Gina Gestora");
    expect(within(dialog).queryByTestId("edit-user-client-scope")).not.toBeInTheDocument();
    expect(fetchOtUserClientScope).not.toHaveBeenCalled();
    await user.click(within(dialog).getByRole("button", { name: "Cancelar" }));

    await user.click(screen.getByRole("button", { name: /invitar/i }));
    const invite = await screen.findByRole("dialog");
    await user.type(within(invite).getByLabelText("Nombre completo"), "Nuevo");
    await user.type(within(invite).getByLabelText("Correo electrónico"), "nuevo@transito.gov.co");
    await user.click(await within(invite).findByRole("radio", { name: "Gestor OT" }));
    expect(within(invite).queryByText("Clientes que gestiona")).not.toBeInTheDocument();
    await user.click(within(invite).getByRole("button", { name: "Enviar invitación" }));
    await waitFor(() => expect(inviteOtUser).toHaveBeenCalled());
    expect(vi.mocked(inviteOtUser).mock.calls[0][0]).not.toHaveProperty("clientScope");
  });

  it("invitar: preselecciona «Todos» y envía clientScope; con específicos envía los ids", async () => {
    const user = userEvent.setup();
    renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    const dialog = await screen.findByRole("dialog");
    await user.type(within(dialog).getByLabelText("Nombre completo"), "Nuevo");
    await user.type(within(dialog).getByLabelText("Correo electrónico"), "nuevo@transito.gov.co");
    await user.click(await within(dialog).findByRole("radio", { name: "Gestor OT" }));
    expect(within(dialog).getByRole("radio", { name: "Todos los clientes" })).toBeChecked();

    await user.click(within(dialog).getByRole("radio", { name: "Clientes específicos" }));
    expect(within(dialog).getByRole("button", { name: "Enviar invitación" })).toBeDisabled();
    await user.click(await within(dialog).findByRole("checkbox", { name: /Carga Gamma/ }));
    await user.click(within(dialog).getByRole("button", { name: "Enviar invitación" }));

    await waitFor(() =>
      expect(inviteOtUser).toHaveBeenCalledWith(
        expect.objectContaining({ clientScope: { mode: "especificos", clientTenantIds: ["c-3"] } }),
        { transitOfficeId: "ot-1" },
      ),
    );
  });
});

describe("OtUsersSection — actor restringido", () => {
  it("invitar: con actorRestricted «Todos» queda deshabilitado, hay nota y el defecto es «específicos»", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: companies.slice(0, 2),
      actorRestricted: true,
    });
    const user = userEvent.setup();
    renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    const dialog = await screen.findByRole("dialog");
    const todos = await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    expect(todos).toBeDisabled();
    await waitFor(() =>
      expect(within(dialog).getByRole("radio", { name: "Clientes específicos" })).toBeChecked(),
    );
    expect(
      within(dialog).getByText(/solo puedes asignar los clientes que tú gestionas/i),
    ).toBeInTheDocument();
    expect(todos).toHaveAccessibleDescription(/solo puedes asignar/i);
  });

  async function openInvite() {
    const user = userEvent.setup();
    renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    const dialog = await screen.findByRole("dialog");
    return { user, dialog };
  }

  it("invitar restringido: sin interacción no hay error rojo, hay ayuda neutra y el botón sigue deshabilitado", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: companies,
      actorRestricted: true,
    });
    const { user, dialog } = await openInvite();
    await waitFor(() =>
      expect(within(dialog).getByRole("radio", { name: "Clientes específicos" })).toBeChecked(),
    );
    expect(await within(dialog).findByTestId("client-scope-empty-hint")).toBeInTheDocument();
    expect(within(dialog).queryByRole("alert")).not.toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Enviar invitación" })).toBeDisabled();

    await user.click(await within(dialog).findByRole("checkbox", { name: /Carga Gamma/ }));
    await user.click(within(dialog).getByRole("button", { name: "Quitar Carga Gamma" }));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      /^Elige al menos un cliente\.$/,
    );
  });

  it("invitar restringido con 1 sola compañía: queda preseleccionada y se puede quitar", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: [companies[0]],
      actorRestricted: true,
    });
    const { user, dialog } = await openInvite();
    const quitar = await within(dialog).findByRole("button", { name: "Quitar Transportes Alfa" });
    expect(within(dialog).queryByRole("alert")).not.toBeInTheDocument();
    await user.click(quitar);
    expect(
      within(dialog).queryByRole("button", { name: "Quitar Transportes Alfa" }),
    ).not.toBeInTheDocument();
  });

  it("editar restringido con 1 compañía: no toca la selección guardada del usuario", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: [companies[0]],
      actorRestricted: true,
    });
    const { dialog } = await openEdit("Gina Gestora");
    await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    expect(within(dialog).getByRole("radio", { name: "Todos los clientes" })).toBeChecked();
    expect(within(dialog).queryByRole("button", { name: /^Quitar/ })).not.toBeInTheDocument();
  });

  it("editar: usuario en «Todos» y actor restringido muestra «Todos» marcado pero bloqueado; cambiar a específicos guarda", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: companies,
      actorRestricted: true,
    });
    const { user, dialog } = await openEdit("Gina Gestora");
    const todos = await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    await waitFor(() => expect(todos).toBeDisabled());
    expect(todos).toBeChecked();
    expect(within(dialog).getByTestId("client-scope-restricted-note")).toBeInTheDocument();
    await user.click(within(dialog).getByRole("radio", { name: "Clientes específicos" }));
    await user.click(await within(dialog).findByRole("checkbox", { name: /Carga Gamma/ }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    await waitFor(() =>
      expect(setOtUserClientScope).toHaveBeenCalledWith(
        "u-1",
        { mode: "especificos", clientTenantIds: ["c-3"] },
        { transitOfficeId: "ot-1" },
      ),
    );
  });

  it("sin actorRestricted (o false) «Todos» sigue habilitado y sin nota", async () => {
    const { dialog } = await openEdit("Gina Gestora");
    expect(await within(dialog).findByRole("radio", { name: "Todos los clientes" })).toBeEnabled();
    expect(within(dialog).queryByTestId("client-scope-restricted-note")).not.toBeInTheDocument();
  });

  it("CLIENT_SCOPE_EXCEEDS_ACTOR se muestra con un mensaje claro y no guarda el usuario", async () => {
    vi.mocked(setOtUserClientScope).mockRejectedValue(
      new ApiError(403, "Forbidden", { error: "CLIENT_SCOPE_EXCEEDS_ACTOR" }),
    );
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));
    await user.click(await within(dialog).findByRole("checkbox", { name: /Transportes Alfa/ }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    expect(await within(dialog).findByText(/dentro de los que tú gestionas/i)).toBeInTheDocument();
    expect(updateOtUser).not.toHaveBeenCalled();
  });

  it("Gestor OT restringido (su fila trae «específicos») ve la nota al invitar; sin restricción no", async () => {
    session.isOtAdmin = false;
    vi.mocked(fetchOtUsers).mockResolvedValue({
      data: [
        gina,
        {
          ...yo,
          roleCode: "gestor_tramites_ot",
          clientScope: { mode: "especificos", clientCount: 1 },
        },
      ],
    });
    const user = userEvent.setup();
    const { unmount } = renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    expect(await screen.findByTestId("invite-inherits-scope-note")).toHaveTextContent(
      /mismos clientes/i,
    );
    unmount();

    vi.mocked(fetchOtUsers).mockResolvedValue({ data: [gina, yo] });
    renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    await screen.findByRole("dialog");
    expect(screen.queryByTestId("invite-inherits-scope-note")).not.toBeInTheDocument();
  });
});

// HU #14967 (Épica #14724): tercer modo «Todos excepto reservados» y marca «Reservado por …».
describe("OtUsersSection — Todos excepto reservados (HU #14967)", () => {
  const reservedCompanies = [
    {
      tenantId: "c-1",
      name: "Transportes Alfa",
      nit: "900123456",
      reservedBy: [{ userId: "u-9", name: "Ana Gómez" }],
    },
    {
      tenantId: "c-2",
      name: "Logística Beta",
      nit: "800765432",
      reservedBy: [
        { userId: "u-9", name: "Ana Gómez" },
        { userId: "u-8", name: "Luis Pérez" },
        { userId: "u-7", name: "Eva Ríos" },
      ],
    },
    { tenantId: "c-3", name: "Carga Gamma", nit: null, reservedBy: [{ userId: "u-6", name: "" }] },
    { tenantId: "c-4", name: "Delta Ltda", nit: "700111222", reservedBy: [] },
  ];

  async function openInviteDialog() {
    const user = userEvent.setup();
    renderSection();
    await screen.findByText("Gina Gestora");
    await user.click(screen.getByRole("button", { name: /invitar/i }));
    const dialog = await screen.findByRole("dialog");
    return { user, dialog };
  }

  it("AC1: tres radios en orden, «Todos» marcado al invitar y la ayuda cambia con el radio", async () => {
    const { user, dialog } = await openInviteDialog();
    await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    const radios = within(dialog)
      .getAllByRole("radio")
      .filter((r) => /clientes|reservados/i.test(r.closest("label")?.textContent ?? ""));
    expect(radios.map((r) => r.closest("label")?.textContent)).toEqual([
      "Todos los clientes",
      "Todos excepto reservados",
      "Clientes específicos",
    ]);
    const help = within(dialog).getByTestId("client-scope-help");
    expect(help).toHaveTextContent(
      "Verá todos los clientes del organismo, también los reservados y los que se agreguen después.",
    );
    expect(help).toHaveAttribute("aria-live", "polite");
    await user.click(within(dialog).getByRole("radio", { name: "Todos excepto reservados" }));
    expect(help).toHaveTextContent(
      "Verá los clientes que nadie tiene reservados, incluidos los que se agreguen después.",
    );
    await user.click(within(dialog).getByRole("radio", { name: "Clientes específicos" }));
    expect(help).toHaveTextContent(
      "Solo verá y gestionará los clientes elegidos: en bandeja, tablero, reportes y demás.",
    );
    expect(within(dialog).getByRole("group", { name: "Clientes que gestiona" })).toHaveAccessibleDescription(
      /solo verá y gestionará/i,
    );
  });

  it("AC2: excepto reservados no muestra selector y envía el modo sin clientes", async () => {
    const { user, dialog } = await openInviteDialog();
    await user.type(within(dialog).getByLabelText("Nombre completo"), "Nuevo");
    await user.type(within(dialog).getByLabelText("Correo electrónico"), "nuevo@transito.gov.co");
    await user.click(await within(dialog).findByRole("radio", { name: "Gestor OT" }));
    await user.click(within(dialog).getByRole("radio", { name: "Todos excepto reservados" }));
    expect(within(dialog).queryByTestId("ot-invite-scope-clientes")).not.toBeInTheDocument();
    const enviar = within(dialog).getByRole("button", { name: "Enviar invitación" });
    expect(enviar).toBeEnabled();
    await user.click(enviar);
    await waitFor(() =>
      expect(inviteOtUser).toHaveBeenCalledWith(
        expect.objectContaining({ clientScope: { mode: "excepto_reservados" } }),
        { transitOfficeId: "ot-1" },
      ),
    );
  });

  it("AC2: editar a excepto reservados guarda el PUT sin ids y muestra el toast de asignación", async () => {
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Todos excepto reservados" }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    await waitFor(() =>
      expect(setOtUserClientScope).toHaveBeenCalledWith(
        "u-1",
        { mode: "excepto_reservados" },
        { transitOfficeId: "ot-1" },
      ),
    );
    // Validación en vivo (2026-12-11): se enviaba `clientTenantIds: []`; el AC2 pide omitir el campo.
    expect(vi.mocked(setOtUserClientScope).mock.calls.at(-1)?.[1]).not.toHaveProperty("clientTenantIds");
    expect(await screen.findByText("Asignación de clientes guardada.")).toBeInTheDocument();
    expect(screen.queryByText("Usuario actualizado correctamente.")).not.toBeInTheDocument();
  });

  it("AC7: si también se editaron datos hay un único toast, el de la edición", async () => {
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Todos excepto reservados" }));
    const nombre = within(dialog).getByLabelText(/nombre/i);
    await user.clear(nombre);
    await user.type(nombre, "Gina Renombrada");
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    expect(await screen.findByText("Usuario actualizado correctamente.")).toBeInTheDocument();
    expect(screen.queryByText("Asignación de clientes guardada.")).not.toBeInTheDocument();
  });

  it("AC7: un 403 CLIENT_SCOPE_EXCEEDS_ACTOR no cierra el modal ni guarda datos", async () => {
    vi.mocked(setOtUserClientScope).mockRejectedValue(
      new ApiError(403, "Forbidden", { error: "CLIENT_SCOPE_EXCEEDS_ACTOR" }),
    );
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Todos excepto reservados" }));
    await user.click(within(dialog).getByRole("button", { name: "Guardar cambios" }));
    expect(await within(dialog).findByText(/dentro de los que tú gestionas/i)).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(updateOtUser).not.toHaveBeenCalled();
    expect(screen.queryByText("Asignación de clientes guardada.")).not.toBeInTheDocument();
  });

  it("AC3: «Reservado por …» en la opción, con «y N más», en el nombre accesible, y se puede elegir", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({ items: reservedCompanies });
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));
    const alfa = await within(dialog).findByRole("checkbox", {
      name: "Transportes Alfa (NIT 900123456), reservado por Ana Gómez",
    });
    expect(within(dialog).getByText("Reservado por Ana Gómez")).toBeInTheDocument();
    expect(within(dialog).getByText("Reservado por Ana Gómez y 2 más")).toBeInTheDocument();
    expect(
      within(dialog).getByRole("checkbox", {
        name: "Logística Beta (NIT 800765432), reservado por Ana Gómez, Luis Pérez, Eva Ríos",
      }),
    ).toHaveAttribute("aria-label");
    // Sin nombre identificable.
    expect(within(dialog).getByText("Reservado por otro usuario")).toBeInTheDocument();
    // Cliente libre: sin marca.
    expect(within(dialog).getByRole("checkbox", { name: "Delta Ltda (NIT 700111222)" })).toBeInTheDocument();
    expect(alfa).toBeEnabled();
    await user.click(alfa);
    expect(alfa).toBeChecked();
    // La marca es texto largo acotado: no desborda en 375 px.
    expect(within(dialog).getByText("Reservado por Ana Gómez")).toHaveClass("line-clamp-2");
  });

  it("AC4: al editar se pide excludeUserId y no se nombra al propio usuario como reservante", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: [
        {
          tenantId: "c-1",
          name: "Transportes Alfa",
          nit: "900123456",
          reservedBy: [{ userId: "u-1", name: "Gina Gestora" }],
        },
      ],
    });
    const { user, dialog } = await openEdit("Gina Gestora");
    await user.click(await within(dialog).findByRole("radio", { name: "Clientes específicos" }));
    await within(dialog).findByRole("checkbox", { name: "Transportes Alfa (NIT 900123456)" });
    expect(within(dialog).queryByText(/Reservado por/)).not.toBeInTheDocument();
    expect(fetchOtClientCompanies).toHaveBeenCalledWith(
      { transitOfficeId: "ot-1" },
      expect.anything(),
      "u-1",
    );
  });

  it("AC5: actor con lista no entrega «Todos» ni «Todos excepto reservados»", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({ items: companies, actorRestricted: true });
    const { dialog } = await openInviteDialog();
    const todos = await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    const excepto = within(dialog).getByRole("radio", { name: "Todos excepto reservados" });
    await waitFor(() => expect(todos).toBeDisabled());
    expect(excepto).toBeDisabled();
    expect(excepto).toHaveAccessibleDescription(/solo puedes asignar/i);
    expect(within(dialog).getByRole("radio", { name: "Clientes específicos" })).toBeEnabled();
  });

  it("AC5: actor «excepto reservados» solo pierde «Todos»; invitar hereda «excepto reservados» por defecto", async () => {
    vi.mocked(fetchOtClientCompanies).mockResolvedValue({
      items: companies,
      actorRestricted: true,
      actorScopeMode: "excepto_reservados",
    });
    const { dialog } = await openInviteDialog();
    const todos = await within(dialog).findByRole("radio", { name: "Todos los clientes" });
    await waitFor(() => expect(todos).toBeDisabled());
    expect(within(dialog).getByRole("radio", { name: "Todos excepto reservados" })).toBeEnabled();
    expect(within(dialog).getByRole("radio", { name: "Clientes específicos" })).toBeEnabled();
    await waitFor(() =>
      expect(within(dialog).getByRole("radio", { name: "Todos excepto reservados" })).toBeChecked(),
    );
    expect(within(dialog).getByRole("button", { name: "Enviar invitación" })).toBeDisabled(); // falta rol
  });

  it("AC6: en la fila propia no hay radios", async () => {
    const { dialog } = await openEdit("Yo Mismo");
    await within(dialog).findByTestId("client-scope-self");
    expect(within(dialog).queryByRole("radio", { name: "Todos excepto reservados" })).not.toBeInTheDocument();
  });

  it("AC8: el listado muestra «Todos excepto reservados»", async () => {
    vi.mocked(fetchOtUsers).mockResolvedValue({
      data: [gina, { ...hugo, clientScope: { mode: "excepto_reservados", clientCount: 0 } }, yo],
    });
    renderSection();
    await screen.findByText("Hugo Limitado");
    expect(screen.getAllByTestId("user-client-scope").map((e) => e.textContent)).toContain(
      "Todos excepto reservados",
    );
  });

  it("AC9: un modo desconocido del listado no se muestra como «Todos los clientes»", async () => {
    vi.mocked(fetchOtUsers).mockResolvedValue({
      data: [{ ...hugo, clientScope: { mode: "futuro", clientCount: 0 } }],
    });
    renderSection();
    await screen.findByText("Hugo Limitado");
    expect(screen.getAllByTestId("user-client-scope").map((e) => e.textContent)).toEqual([
      "Alcance no reconocido",
    ]);
  });

  it("AC9: un modo desconocido al cargar el alcance muestra error, no radios ni guardado", async () => {
    vi.mocked(fetchOtUserClientScope).mockResolvedValue({ mode: "futuro", clients: [] } as never);
    const { dialog } = await openEdit("Gina Gestora");
    expect(await within(dialog).findByText(/no se pudo cargar el alcance/i)).toBeInTheDocument();
    expect(within(dialog).queryByRole("radio", { name: "Todos los clientes" })).not.toBeInTheDocument();
    expect(setOtUserClientScope).not.toHaveBeenCalled();
  });

  it("AC10: los radios van en columna con área táctil de 44 px en celular", async () => {
    const { dialog } = await openInviteDialog();
    const radio = await within(dialog).findByRole("radio", { name: "Todos excepto reservados" });
    const label = radio.closest("label")!;
    expect(label).toHaveClass("min-h-11");
    expect(label.parentElement).toHaveClass("flex-col");
  });
});
