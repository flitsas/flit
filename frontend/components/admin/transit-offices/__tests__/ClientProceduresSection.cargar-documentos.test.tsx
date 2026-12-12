// Épica #14676 (HU 15011) — «Cargar documentos» en la bandeja del OT: barra de selección, permiso
// `tramites.create`, ventana con los trámites del OT y refresco de la bandeja al «Volver al listado».
//
// Uso de ejemplo:
//   <ClientProceduresSection transitOfficeId={OT_ID} />   // token con tramites.create
//   → marcar trámites en subsanación → «Cargar documentos» → ventana «Cargar documentos · N trámites».
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import type { OtClientProcedure } from "@/lib/api/types-ot";
import { TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";

const mocks = vi.hoisted(() => ({ volverAlListado: 0 }));

vi.mock("@/components/shared/CargaDocumentosTracker", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/components/shared/CargaDocumentosTracker")>();
  return {
    ...actual,
    useSenalesCargaDocumentos: () => ({ nuevaCarga: 0, volverAlListado: mocks.volverAlListado }),
  };
});

vi.mock("@/lib/api/admin-ot", () => ({
  fetchOtClientProcedures: vi.fn(),
  searchOtClientProcedures: vi.fn(),
  fetchOtBandejaFilterFields: vi.fn(),
  fetchOtBandejaHealth: vi.fn(),
  searchOtBandejaCounters: vi.fn(),
  fetchOtProfile: vi.fn(),
  approveOtClientProcedure: vi.fn(),
  rejectOtClientProcedure: vi.fn(),
  generarOtConsolidadoMaestro: vi.fn(),
  fetchOtDocuments: vi.fn(),
  fetchOtAttachmentPreviewUrl: vi.fn(),
  adjuntarOtLicenciaTransito: vi.fn(),
}));
vi.mock("@/lib/api/admin-mandate-signers", () => ({ fetchMandateSigners: vi.fn() }));
vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: { listPublishedProcedureTypes: vi.fn().mockResolvedValue([]), analyzeDocument: vi.fn() },
}));
vi.mock("@/lib/api/admin-plate-ranges", () => ({
  assignPlateToProcedure: vi.fn(),
  releaseProcedurePlate: vi.fn(),
  updateProcedurePlate: vi.fn(),
}));
vi.mock("@/lib/api/ui-preferences", () => ({
  uiPreferencesClient: {
    get: vi.fn().mockResolvedValue({ scope: "ot.procedures.columns", value: {} }),
    put: vi.fn().mockResolvedValue({ scope: "ot.procedures.columns", value: { visible: [] } }),
  },
}));

import {
  fetchOtBandejaFilterFields,
  fetchOtBandejaHealth,
  fetchOtProfile,
  searchOtBandejaCounters,
  searchOtClientProcedures,
} from "@/lib/api/admin-ot";
import { fuenteSimulada, usarFuenteCargaDocumentos } from "@/lib/tramites/carga-documentos/fuente";
import { ClientProceduresSection } from "../ClientProceduresSection";

const OT_ID = "aaaaaaaa-0001-4000-8000-000000000001";

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: "none", typ: "JWT" })).toString("base64url");
  const body = Buffer.from(JSON.stringify(payload)).toString("base64url");
  return `${header}.${body}.`;
}

const conToken = (payload: Record<string, unknown>) =>
  window.localStorage.setItem(TOKEN_STORAGE_KEY, makeToken(payload));
const otConPermiso = () => conToken({ sub: "u-ot", role_code: "ot_admin", permissions: ["tramites.create"] });

/** Trámites sintéticos, sin PII. */
function tramite(i: number, status: string): OtClientProcedure {
  const num = String(i).padStart(4, "0");
  return {
    id: `proc-${num}`,
    clientTenantId: `ten-${i % 2 === 0 ? "x" : "y"}`,
    clientTenantName: "Compañía de prueba",
    procedureTypeId: "tipo-1",
    procedureTypeName: "Matrícula inicial",
    referenceNumber: `RAD-${num}`,
    status,
    createdAt: "2026-06-18T03:00:00Z",
  } as OtClientProcedure;
}

const renderSection = () =>
  render(
    <ToastProvider>
      <ClientProceduresSection transitOfficeId={OT_ID} />
    </ToastProvider>,
  );

const casillaDe = (radicado: string) => screen.getByRole("checkbox", { name: new RegExp(`trámite ${radicado}`) });
const botonCargar = () => screen.getByRole("button", { name: /^Cargar documentos/ });

beforeEach(() => {
  vi.clearAllMocks();
  mocks.volverAlListado = 0;
  usarFuenteCargaDocumentos(fuenteSimulada);
  vi.mocked(fetchOtProfile).mockResolvedValue({
    operationMode: "dashboard",
    quipuxReadOnly: false,
    transitOfficeId: OT_ID,
    featureFlags: [],
    revocationWindowBusinessDays: null,
  });
  vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([]);
  vi.mocked(fetchOtBandejaHealth).mockResolvedValue({
    transitOfficeResolved: true,
    transitOfficeId: OT_ID,
    deliveredTotal: 0,
    deliveredWithGrant: 0,
    deliveredWithoutGrant: 0,
    hasDeliveredWithoutGrant: false,
  });
  vi.mocked(searchOtBandejaCounters).mockResolvedValue({
    transitOfficeResolved: true,
    preasignacion: 0,
    asignados: 0,
    porDecidir: 0,
    aprobados: 0,
    rechazados: 0,
    revocados: 0,
    solicitudesRevocatoria: 0,
  });
  vi.mocked(searchOtClientProcedures).mockImplementation(async (params) => ({
    data: [
      tramite(1, "subsanacion"),
      tramite(2, "rechazado"),
      tramite(3, "entregado"),
      { ...tramite(4, "rechazado"), subsanacionActiva: true },
      { ...tramite(5, "rechazado"), subsanacionActiva: false },
    ],
    totalCount: 5,
    page: params?.page ?? 1,
    pageSize: params?.pageSize ?? 10,
  }));
});

afterEach(() => {
  window.localStorage.removeItem(TOKEN_STORAGE_KEY);
});

describe("Bandeja OT — «Cargar documentos» (HU 15011)", { timeout: 30_000 }, () => {
  it("con tramites.create y selección editable: el botón aparece habilitado y abre la ventana con los trámites del OT", async () => {
    const user = userEvent.setup();
    otConPermiso();
    renderSection();
    await screen.findByText("RAD-0001");

    await user.click(casillaDe("RAD-0001"));
    await user.click(casillaDe("RAD-0002"));
    expect(botonCargar()).toBeEnabled();
    // Solo «Descargar» con su permiso propio: sin él no hay «Seleccionar todos» en esta barra.
    expect(screen.queryByRole("checkbox", { name: /Seleccionar todos/ })).toBeNull();

    await user.click(botonCargar());
    expect(screen.getByRole("dialog", { name: "Cargar documentos · 2 trámites" })).toBeInTheDocument();
    expect(searchOtClientProcedures).toHaveBeenCalled();
    // El OT no tiene acceso a /tramites/{id}: la ventana no ofrece enlaces allí.
    expect(document.querySelectorAll('a[href^="/tramites/"]')).toHaveLength(0);
  });

  it("selección mezclada: avisa qué queda fuera; solo estados no editables: deshabilitado con su motivo", async () => {
    const user = userEvent.setup();
    otConPermiso();
    renderSection();
    await screen.findByText("RAD-0001");

    await user.click(casillaDe("RAD-0001"));
    await user.click(casillaDe("RAD-0003"));
    await user.click(botonCargar());
    expect(screen.getByRole("dialog", { name: "Cargar documentos · 1 trámite" })).toBeInTheDocument();
    expect(screen.getByText(/1 trámite no admite carga/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Cerrar|Cancelar/ }));

    await user.click(casillaDe("RAD-0001"));
    const boton = botonCargar();
    expect(boton).toBeDisabled();
    expect(boton).toHaveAccessibleDescription(
      "Para cargar documentos, filtra los trámites en subsanación (Rechazado).",
    );
  });

  it("rechazado: subsanacionActiva true entra, false queda fuera y ausente (backend viejo) es candidato", async () => {
    const user = userEvent.setup();
    otConPermiso();
    renderSection();
    await screen.findByText("RAD-0001");

    await user.click(casillaDe("RAD-0005"));
    expect(botonCargar()).toBeDisabled();
    await user.click(casillaDe("RAD-0004"));
    await user.click(casillaDe("RAD-0002"));
    await user.click(botonCargar());
    expect(screen.getByRole("dialog", { name: "Cargar documentos · 2 trámites" })).toBeInTheDocument();
    expect(screen.getByText(/1 trámite no admite carga/)).toBeInTheDocument();
  });

  it("sin tramites.create: no hay casillas ni botón", async () => {
    conToken({ sub: "u-ot", role_code: "ot_admin", permissions: [] });
    renderSection();
    await screen.findByText("RAD-0001");
    expect(screen.queryByRole("checkbox")).toBeNull();
    expect(screen.queryByRole("button", { name: /Cargar documentos/ })).toBeNull();
  });

  it("«Volver al listado» del resultado: limpia la selección y refresca la bandeja", async () => {
    const user = userEvent.setup();
    otConPermiso();
    const { rerender } = renderSection();
    await screen.findByText("RAD-0001");
    await user.click(casillaDe("RAD-0001"));
    expect(casillaDe("RAD-0001")).toBeChecked();
    const llamadas = vi.mocked(searchOtClientProcedures).mock.calls.length;

    mocks.volverAlListado = 1;
    rerender(
      <ToastProvider>
        <ClientProceduresSection transitOfficeId={OT_ID} />
      </ToastProvider>,
    );

    await waitFor(() => expect(vi.mocked(searchOtClientProcedures).mock.calls.length).toBeGreaterThan(llamadas));
    await screen.findByText("RAD-0001");
    await waitFor(() => expect(casillaDe("RAD-0001")).not.toBeChecked());
  });
});
