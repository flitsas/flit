import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import { TramiteTrackingModal } from "../TramiteTrackingModal";
import { procedureMessagesApi } from "@/lib/api/procedure-messages";
import type { InstanceSummary } from "@/lib/api/types/procedure-runtime";

const mockUsePermissions = vi.fn();

vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => mockUsePermissions(),
}));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: {
    getStatusHistory: vi.fn().mockResolvedValue({ items: [] }),
    getInstance: vi.fn().mockResolvedValue({ events: [] }),
  },
}));

vi.mock("@/lib/api/procedure-messages", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/lib/api/procedure-messages")>();
  return {
    ...actual,
    procedureMessagesApi: {
      ...actual.procedureMessagesApi,
      listMessages: vi.fn(),
    },
  };
});

const SAMPLE_ITEM: InstanceSummary = {
  id: "inst-14775",
  tenantId: "tenant-1",
  companiaNombre: "Empresa Demo",
  referenceNumber: "FT1-00014775",
  estado: "entregado",
  modalidad: "TRASPASO",
  tipoCodigo: "TRASPASO",
  tipoNombre: "Traspaso",
  placa: "ABC123",
  vin: "9BWZZZ377VT004251",
  vehiculoMarca: "Renault",
  vehiculoLinea: "Logan",
  compradorNombre: "Comprador Demo",
  compradorDocumento: "123456789",
  organismoTransito: "Tránsito Medellín",
  pasoActual: 5,
  totalPasos: 5,
  createdAt: "2026-12-14T09:00:00-05:00",
  updatedAt: "2026-12-14T09:30:00-05:00",
  draftFinalizedAt: "2026-12-14T09:10:00-05:00",
  identityValidationStatus: "aprobado",
  signaturePending: false,
  canSubmit: true,
  prioritario: false,
};

describe("TramiteTrackingModal — visibilidad del muro espejo (Épica #14775, HU 2.4)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("oculta por completo el muro y no llama a la API de mensajes para un gestor (no SuperAdmin)", async () => {
    mockUsePermissions.mockReturnValue({ isSuperAdmin: false });

    render(
      <TramiteTrackingModal open item={SAMPLE_ITEM} onClose={() => undefined} />,
    );

    await waitFor(() => {
      expect(screen.getByText(/Estado del trámite/i)).toBeInTheDocument();
    });

    expect(screen.queryByTestId("tramite-muro-mensajes-card")).not.toBeInTheDocument();
    expect(procedureMessagesApi.listMessages).not.toHaveBeenCalled();
  });

  it("muestra el muro espejo y consulta la API SuperAdmin cuando el usuario es SuperAdmin", async () => {
    mockUsePermissions.mockReturnValue({ isSuperAdmin: true });
    vi.mocked(procedureMessagesApi.listMessages).mockResolvedValueOnce({
      procedureInstanceId: "inst-14775",
      referenceNumber: "FT1-00014775",
      transitOfficeId: "office-med",
      transitOfficeName: "Tránsito Medellín",
      maxCharacters: 1000,
      canPublish: true,
      cannotPublishReason: null,
      counterpartHasRecipients: true,
      counterpartRecipientsCount: 1,
      messages: [],
    });

    render(
      <TramiteTrackingModal open item={SAMPLE_ITEM} onClose={() => undefined} />,
    );

    await screen.findByTestId("tramite-muro-mensajes-card");
    expect(procedureMessagesApi.listMessages).toHaveBeenCalledWith(
      "superadmin",
      "inst-14775",
      undefined,
    );
  });
});
