// HU #14948 — la zona de arrastre en la modal de aprobar y el mensaje del backend para `invalid_mime`.
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor, within, fireEvent } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ApiError } from "@/lib/api/types";
import type { OtClientProcedure } from "@/lib/api/types-ot";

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
  tramitesClient: { listPublishedProcedureTypes: vi.fn().mockResolvedValue([]), analyzeDocument: vi.fn().mockResolvedValue(null) },
}));
vi.mock("@/lib/api/admin-plate-ranges", () => ({
  assignPlateToProcedure: vi.fn(),
  releaseProcedurePlate: vi.fn(),
  updateProcedurePlate: vi.fn(),
}));
vi.mock("@/lib/api/ui-preferences", () => ({
  uiPreferencesClient: { get: vi.fn(), put: vi.fn().mockResolvedValue({ scope: "x", value: { visible: [] } }) },
}));

import {
  adjuntarOtLicenciaTransito,
  approveOtClientProcedure,
  fetchOtBandejaFilterFields,
  fetchOtBandejaHealth,
  fetchOtProfile,
  searchOtBandejaCounters,
  searchOtClientProcedures,
} from "@/lib/api/admin-ot";
import { ClientProceduresSection } from "../ClientProceduresSection";

const OT_ID = "aaaaaaaa-0001-4000-8000-000000000001";
const fila = {
  id: "proc-1",
  clientTenantId: "t",
  procedureTypeId: "tp",
  procedureTypeName: "Matrícula inicial",
  referenceNumber: "RAD-1",
  status: "entregado",
  createdAt: "2026-08-01T00:00:00Z",
} as OtClientProcedure;

beforeEach(() => {
  vi.clearAllMocks();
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
  vi.mocked(searchOtClientProcedures).mockResolvedValue({ data: [fila], totalCount: 1, page: 1, pageSize: 20 });
  vi.mocked(approveOtClientProcedure).mockResolvedValue({ ...fila, status: "aprobado" } as never);
});

async function abrirAprobar() {
  const user = userEvent.setup();
  render(
    <ToastProvider>
      <ClientProceduresSection transitOfficeId={OT_ID} />
    </ToastProvider>,
  );
  await user.click(await screen.findByRole("button", { name: /Acciones del trámite/i }));
  await user.click(await screen.findByRole("menuitem", { name: /^Aprobar$/i }));
  return { user, dialog: screen.getByRole("dialog", { name: /Confirmar aprobación/i }) };
}

describe("HU #14948 — modal «¿Aprobar este trámite?»", () => {
  it("AC1 — reemplaza el input suelto por la zona de arrastre solo PDF; la LT sigue opcional", async () => {
    const { dialog } = await abrirAprobar();
    expect(within(dialog).getByTestId("lt-dropzone")).toBeInTheDocument();
    expect(within(dialog).getByText(/opcional/i)).toBeInTheDocument();
    expect((within(dialog).getByLabelText(/Licencia de Tránsito \(LT\)/i) as HTMLInputElement).accept).toBe(
      "application/pdf,.pdf",
    );
    // Se puede aprobar sin adjuntar.
    expect(within(dialog).getByRole("button", { name: /Confirmar$/i })).toBeEnabled();
  });

  it("AC2 — soltar un PDF lo deja listo y se adjunta tras aprobar", async () => {
    const { user, dialog } = await abrirAprobar();
    vi.mocked(adjuntarOtLicenciaTransito).mockResolvedValue({ ocr: null, attachment: {} } as never);
    const f = new File(["%PDF-1"], "LT-777.pdf", { type: "application/pdf" });
    fireEvent.drop(within(dialog).getByTestId("lt-dropzone").firstElementChild!, { dataTransfer: { files: [f] } });
    expect(within(dialog).getByTestId("lt-dropzone-nombre")).toHaveTextContent("LT-777.pdf");
    await waitFor(() => expect(within(dialog).getByRole("button", { name: /Confirmar$/i })).toBeEnabled());
    await user.click(within(dialog).getByRole("button", { name: /Confirmar$/i }));
    await waitFor(() => expect(adjuntarOtLicenciaTransito).toHaveBeenCalledWith("proc-1", f, { transitOfficeId: OT_ID }, null));
  });

  it("AC3 — un no-PDF muestra el error y no se adjunta", async () => {
    const { user, dialog } = await abrirAprobar();
    const img = new File(["x"], "foto.png", { type: "image/png" });
    fireEvent.drop(within(dialog).getByTestId("lt-dropzone").firstElementChild!, { dataTransfer: { files: [img] } });
    expect(within(dialog).getByText("Este archivo no es un PDF.")).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: /Confirmar$/i }));
    await waitFor(() => expect(approveOtClientProcedure).toHaveBeenCalled());
    expect(adjuntarOtLicenciaTransito).not.toHaveBeenCalled();
  });

  it("AC4 — si el backend responde invalid_mime, el aviso trae su mensaje y la aprobación queda firme", async () => {
    const { user, dialog } = await abrirAprobar();
    vi.mocked(adjuntarOtLicenciaTransito).mockRejectedValue(
      new ApiError(400, "x", { error: "invalid_mime", message: "La Licencia de Tránsito debe ser un archivo PDF." }),
    );
    const f = new File(["%PDF-1"], "LT.pdf", { type: "application/pdf" });
    fireEvent.drop(within(dialog).getByTestId("lt-dropzone").firstElementChild!, { dataTransfer: { files: [f] } });
    await waitFor(() => expect(within(dialog).getByRole("button", { name: /Confirmar$/i })).toBeEnabled());
    await user.click(within(dialog).getByRole("button", { name: /Confirmar$/i }));
    expect(await screen.findByText(/La Licencia de Tránsito debe ser un archivo PDF\./)).toBeInTheDocument();
    expect(screen.getByText(/Trámite aprobado, pero no se adjuntó/)).toBeInTheDocument();
  });
});
