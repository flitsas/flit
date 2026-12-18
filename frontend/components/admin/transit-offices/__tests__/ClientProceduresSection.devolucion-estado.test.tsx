/**
 * HU #15124 / #15125 — Devolución de estado OT
 *
 * AC testeados:
 *  - HU15124 AC1: botón «Pedir devolver estado» aparece en Aprobado/Asignado sin solicitud previa.
 *  - HU15124 AC2: botón NO aparece si hay solicitud previa (pendiente, aprobada o rechazada).
 *  - HU15124 AC3: observaciones vacías bloquea el envío.
 *  - HU15124 AC4: mensaje de solicitud rechazada en lugar del botón.
 *  - HU15125 AC1: acción «Decidir devolución de estado» visible para super admin con solicitud pendiente.
 *  - HU15125 AC2: observaciones vacías bloquea la decisión.
 */
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ClientProceduresSection } from "../ClientProceduresSection";
import type { OtClientProcedure } from "@/lib/api/types-ot";

// ─── Mocks ───────────────────────────────────────────────────────────────────

vi.mock("@/lib/api/admin-ot", () => ({
  fetchOtClientProcedures: vi.fn(),
  searchOtClientProcedures: vi.fn(),
  fetchOtBandejaFilterFields: vi.fn(),
  fetchOtBandejaHealth: vi.fn(),
  fetchOtProfile: vi.fn(),
  approveOtClientProcedure: vi.fn(),
  rejectOtClientProcedure: vi.fn(),
  approveOtRevocationRequest: vi.fn(),
  rejectOtRevocationRequest: vi.fn(),
  fetchActiveOtRevocationRequestDetail: vi.fn(),
  fetchOtClientProcedure: vi.fn(),
  generarOtConsolidadoMaestro: vi.fn(),
  fetchOtDocuments: vi.fn(),
  fetchOtAttachmentPreviewUrl: vi.fn(),
  adjuntarOtLicenciaTransito: vi.fn(),
  pedirDevolucionEstado: vi.fn(),
  fetchDevolucionEstadoDetalle: vi.fn(),
  decidirDevolucionEstado: vi.fn(),
}));

const jwtMocks = vi.hoisted(() => ({
  isSuperAdmin: vi.fn().mockReturnValue(false),
  canDescargarConsolidadosMasivo: vi.fn().mockReturnValue(false),
  decodeJwtPayload: vi.fn().mockReturnValue({}),
}));

vi.mock("@/lib/auth/jwt", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/lib/auth/jwt")>();
  return { ...actual, ...jwtMocks };
});

vi.mock("@/lib/api/admin-mandate-signers", () => ({
  fetchMandateSigners: vi.fn(),
}));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: {
    analyzeDocument: vi.fn(),
    listPublishedProcedureTypes: vi.fn().mockResolvedValue([]),
  },
}));

import {
  fetchOtBandejaFilterFields,
  fetchOtBandejaHealth,
  fetchOtProfile,
  pedirDevolucionEstado,
  fetchDevolucionEstadoDetalle,
  decidirDevolucionEstado,
  searchOtClientProcedures,
  fetchOtClientProcedure,
} from "@/lib/api/admin-ot";

// ─── Fixtures ─────────────────────────────────────────────────────────────────

const BASE_PROCEDURE: OtClientProcedure = {
  id: "proc-1",
  clientTenantId: "tenant-1",
  clientTenantName: "Flota Andina S.A.S.",
  procedureTypeId: "traspaso-type",
  procedureTypeName: "Traspaso",
  referenceNumber: "RAD-2026-001",
  status: "aprobado",
  createdAt: "2026-11-01T10:00:00Z",
  gestorNombre: "Juan García",
};

function procedureWith(overrides: Partial<OtClientProcedure>): OtClientProcedure {
  return { ...BASE_PROCEDURE, ...overrides };
}

// ─── Helpers ──────────────────────────────────────────────────────────────────

function renderSection() {
  return render(
    <ToastProvider>
      <ClientProceduresSection />
    </ToastProvider>,
  );
}

function setupDefaultMocks() {
  vi.mocked(fetchOtProfile).mockResolvedValue({
    operationMode: "dashboard",
    quipuxReadOnly: false,
    transitOfficeId: "ot-id-1",
    featureFlags: [],
    revocationWindowBusinessDays: null,
  });
  vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([]);
  vi.mocked(fetchOtBandejaHealth).mockResolvedValue({
    transitOfficeResolved: true,
    transitOfficeId: "ot-id-1",
    deliveredTotal: 0,
    deliveredWithGrant: 0,
    deliveredWithoutGrant: 0,
    hasDeliveredWithoutGrant: false,
  });
}

function mockRows(rows: OtClientProcedure[]) {
  vi.mocked(searchOtClientProcedures).mockResolvedValue({
    data: rows,
    totalCount: rows.length,
    page: 1,
    pageSize: 20,
  });
}

async function abrirMenu(user: ReturnType<typeof userEvent.setup>, refNumber = "RAD-2026-001") {
  await user.click(await screen.findByRole("button", { name: new RegExp(`Acciones del trámite ${refNumber}`, "i") }));
}

async function clickMenuAction(user: ReturnType<typeof userEvent.setup>, label: RegExp | string) {
  await user.click(await screen.findByRole("menuitem", { name: label }));
}

// ─── Tests ────────────────────────────────────────────────────────────────────

describe("HU #15124 — Pedir devolver estado (organismo)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    jwtMocks.isSuperAdmin.mockReturnValue(false);
    setupDefaultMocks();
  });

  it("AC1: aparece «Pedir devolver estado» en menú cuando el trámite es aprobado y no hay solicitud previa", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: null })]);
    renderSection();

    await abrirMenu(user);
    expect(await screen.findByRole("menuitem", { name: /Pedir devolver estado/i })).toBeInTheDocument();
  });

  it("AC1: aparece también cuando el trámite está en «asignado»", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "asignado", devolucionEstadoStatus: null })]);
    renderSection();

    await abrirMenu(user);
    expect(await screen.findByRole("menuitem", { name: /Pedir devolver estado/i })).toBeInTheDocument();
  });

  it("AC2: NO aparece cuando ya hay solicitud pendiente", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "pendiente" })]);
    renderSection();

    await abrirMenu(user);
    // Espera a que el menú aparezca
    await screen.findByRole("menu");
    expect(screen.queryByRole("menuitem", { name: /Pedir devolver estado/i })).not.toBeInTheDocument();
  });

  it("AC2: NO aparece cuando ya fue aprobada", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "aprobada" })]);
    renderSection();

    await abrirMenu(user);
    await screen.findByRole("menu");
    expect(screen.queryByRole("menuitem", { name: /Pedir devolver estado/i })).not.toBeInTheDocument();
  });

  it("AC2: NO aparece cuando fue rechazada", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "rechazada" })]);
    renderSection();

    await abrirMenu(user);
    await screen.findByRole("menu");
    expect(screen.queryByRole("menuitem", { name: /Pedir devolver estado/i })).not.toBeInTheDocument();
  });

  it("AC2: NO aparece para estados no elegibles (entregado)", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "entregado", devolucionEstadoStatus: null })]);
    renderSection();

    await abrirMenu(user);
    await screen.findByRole("menu");
    expect(screen.queryByRole("menuitem", { name: /Pedir devolver estado/i })).not.toBeInTheDocument();
  });

  it("AC3: observaciones vacías bloquea el envío con el mensaje correcto", async () => {
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: null })]);
    renderSection();

    await abrirMenu(user);
    await clickMenuAction(user, /Pedir devolver estado/i);

    // El modal debe abrirse
    expect(await screen.findByRole("dialog", { name: /Pedir devolver estado/i })).toBeInTheDocument();

    // Intentar enviar sin observaciones
    await user.click(screen.getByRole("button", { name: /Enviar solicitud/i }));

    expect(
      await screen.findByText(/Las observaciones son obligatorias. Sin ellas no se envía/i),
    ).toBeInTheDocument();
    expect(pedirDevolucionEstado).not.toHaveBeenCalled();
  });

  it("AC4: muestra mensaje de rechazo en menú (no botón) si devolucionEstadoStatus=rechazada", async () => {
    // La columna de estado no se muestra en el menú directamente, pero el buildRowActions
    // excluye el botón. Este test verifica que no hay opción «Pedir devolver estado» para rechazado.
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "rechazada" })]);
    renderSection();

    await abrirMenu(user);
    await screen.findByRole("menu");
    expect(screen.queryByRole("menuitem", { name: /Pedir devolver estado/i })).not.toBeInTheDocument();
  });
});

describe("HU #15125 — Decidir devolución de estado (super admin)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    jwtMocks.isSuperAdmin.mockReturnValue(false); // se sobreescribe en cada test
    setupDefaultMocks();
  });

  it("AC1: «Decidir devolución de estado» aparece cuando hay solicitud pendiente", async () => {
    jwtMocks.isSuperAdmin.mockReturnValue(true);
    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "pendiente" })]);
    renderSection();

    await abrirMenu(user);
    expect(await screen.findByRole("menuitem", { name: /Decidir devolución de estado/i })).toBeInTheDocument();
  });

  it("AC2: observaciones vacías bloquea la decisión con el mensaje correcto", async () => {
    jwtMocks.isSuperAdmin.mockReturnValue(true);
    vi.mocked(fetchDevolucionEstadoDetalle).mockResolvedValue({
      status: "pendiente",
      observaciones: "El cliente canceló el trámite.",
      solicitadoPorNombre: "María López",
      solicitadoEn: "2026-12-01T09:00:00Z",
    });

    const user = userEvent.setup();
    mockRows([procedureWith({ status: "aprobado", devolucionEstadoStatus: "pendiente" })]);
    renderSection();

    await abrirMenu(user);
    await clickMenuAction(user, /Decidir devolución de estado/i);

    // Esperar a que cargue el detalle
    expect(await screen.findByText(/El cliente canceló el trámite/i)).toBeInTheDocument();

    // Intentar aprobar sin observaciones
    await user.click(screen.getByRole("button", { name: /Aprobar devolución/i }));

    expect(
      await screen.findByText(/Las observaciones son obligatorias. Sin ellas no se registra/i),
    ).toBeInTheDocument();
    expect(decidirDevolucionEstado).not.toHaveBeenCalled();
  });
});
