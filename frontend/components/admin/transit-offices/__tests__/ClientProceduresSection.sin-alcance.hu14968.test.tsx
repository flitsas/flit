// HU #14968 (Feature #14961, Épica #14724) — 403 OT_PROCEDURE_OUT_OF_SCOPE en la bandeja del OT.
// Detalle: pantalla «Sin alcance» sin datos del trámite. Acciones: toast con el mismo texto.
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ClientProceduresSection } from "../ClientProceduresSection";
import { ClientProcedureDetailModal } from "../ClientProcedureDetailModal";
import { ApiError } from "@/lib/api/types";
import type { OtClientProcedure } from "@/lib/api/types-ot";

vi.mock("@/lib/api/admin-ot", () => ({
  fetchOtClientProcedures: vi.fn(),
  searchOtClientProcedures: vi.fn(),
  fetchOtBandejaFilterFields: vi.fn(),
  fetchOtBandejaHealth: vi.fn(),
  fetchOtProfile: vi.fn(),
  approveOtClientProcedure: vi.fn(),
  rejectOtClientProcedure: vi.fn(),
  generarOtConsolidadoMaestro: vi.fn(),
  fetchOtClientProcedure: vi.fn(),
  fetchOtDocuments: vi.fn(),
  fetchOtAttachmentPreviewUrl: vi.fn(),
  adjuntarOtLicenciaTransito: vi.fn(),
  descargarOtTrackingPdf: vi.fn(),
}));

const plateMocks = vi.hoisted(() => ({ assignPlateToProcedure: vi.fn() }));
vi.mock("@/lib/api/admin-plate-ranges", () => ({
  assignPlateToProcedure: plateMocks.assignPlateToProcedure,
  releaseProcedurePlate: vi.fn(),
  updateProcedurePlate: vi.fn(),
}));

vi.mock("@/lib/auth/jwt", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/lib/auth/jwt")>();
  return { ...actual, isSuperAdmin: () => false };
});

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: { listPublishedProcedureTypes: vi.fn().mockResolvedValue([]) },
}));

import {
  fetchOtBandejaHealth,
  searchOtClientProcedures,
  fetchOtBandejaFilterFields,
  fetchOtProfile,
  fetchOtClientProcedure,
  fetchOtDocuments,
} from "@/lib/api/admin-ot";

const TEXTO = "No tienes alcance sobre este trámite: el cliente no está en tu asignación.";

const fila: OtClientProcedure = {
  id: "proc-7",
  clientTenantId: "client-tenant-aaaa",
  clientTenantName: "Flota Andina S.A.S.",
  procedureTypeId: "matricula_inicial-type-id",
  procedureTypeName: "Matrícula inicial",
  referenceNumber: "RAD-2026-777",
  status: "preasignacion",
  platePreferredLastDigit: "5",
  placa: "ZZZ999",
  createdAt: "2026-06-23T09:00:00Z",
};

const fueraDeAlcance = () =>
  new ApiError(403, "Forbidden", { error: "OT_PROCEDURE_OUT_OF_SCOPE", message: "x" });

describe("HU #14968 — detalle del trámite fuera de alcance", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchOtDocuments).mockResolvedValue({ data: [] } as never);
  });

  function abrirDetalle(onClose = vi.fn()) {
    render(
      <ToastProvider>
        <ClientProcedureDetailModal open procedure={fila} onClose={onClose} />
      </ToastProvider>,
    );
    return { onClose };
  }

  it("AC1/AC2 — 403 OT_PROCEDURE_OUT_OF_SCOPE: pantalla «Sin alcance», sin datos, alerta y foco en el título", async () => {
    vi.mocked(fetchOtClientProcedure).mockRejectedValue(fueraDeAlcance());
    abrirDetalle();

    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent(TEXTO);
    const titulo = screen.getByRole("heading", { name: "Sin alcance" });
    await waitFor(() => expect(titulo).toHaveFocus());
    expect(screen.getByRole("button", { name: "Volver a la bandeja" })).toBeInTheDocument();
    // Ningún dato del trámite (Habeas Data).
    expect(screen.queryByText(/RAD-2026-777/)).not.toBeInTheDocument();
    expect(screen.queryByText(/ZZZ999/)).not.toBeInTheDocument();
    expect(screen.queryByText(/Flota Andina/)).not.toBeInTheDocument();
    expect(screen.queryByText("Gestión y Aprobación del Trámite")).not.toBeInTheDocument();
  });

  it("AC2 — «Volver a la bandeja» es operable y cierra la pantalla", async () => {
    vi.mocked(fetchOtClientProcedure).mockRejectedValue(fueraDeAlcance());
    const { onClose } = abrirDetalle();
    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: "Volver a la bandeja" }));
    expect(onClose).toHaveBeenCalled();
  });

  it("AC5 — 404, 5xx o red NO son «Sin alcance»: queda el aviso genérico", async () => {
    for (const err of [new ApiError(404, "no existe"), new ApiError(500, "boom"), new Error("network")]) {
      vi.mocked(fetchOtClientProcedure).mockRejectedValue(err);
      const { unmount } = render(
        <ToastProvider>
          <ClientProcedureDetailModal open procedure={fila} onClose={vi.fn()} />
        </ToastProvider>,
      );
      expect(
        await screen.findByText("No se pudo refrescar el detalle; se muestran los datos de la bandeja."),
      ).toBeInTheDocument();
      expect(screen.queryByText("Sin alcance")).not.toBeInTheDocument();
      unmount();
    }
  });

  it("AC6 — un 403 con otro código no es «Sin alcance»", async () => {
    vi.mocked(fetchOtClientProcedure).mockRejectedValue(
      new ApiError(403, "Forbidden", { error: "FORBIDDEN" }),
    );
    abrirDetalle();
    expect(
      await screen.findByText("No se pudo refrescar el detalle; se muestran los datos de la bandeja."),
    ).toBeInTheDocument();
    expect(screen.queryByText("Sin alcance")).not.toBeInTheDocument();
  });

  it("AC7 — el botón ocupa todo el ancho en celular (w-full) y el bloque va centrado", async () => {
    vi.mocked(fetchOtClientProcedure).mockRejectedValue(fueraDeAlcance());
    abrirDetalle();
    const boton = await screen.findByRole("button", { name: "Volver a la bandeja" });
    expect(boton.className).toContain("w-full");
    expect(screen.getByTestId("ot-sin-alcance").className).toContain("text-center");
  });
});

describe("HU #14968 — acción sobre un trámite fuera de alcance", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchOtProfile).mockResolvedValue({
      operationMode: "dashboard",
      quipuxReadOnly: false,
      transitOfficeId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      featureFlags: [],
      revocationWindowBusinessDays: null,
    });
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([]);
    vi.mocked(searchOtClientProcedures).mockResolvedValue({
      data: [fila],
      totalCount: 1,
      page: 1,
      pageSize: 20,
    });
    vi.mocked(fetchOtBandejaHealth).mockResolvedValue({
      transitOfficeResolved: true,
      transitOfficeId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
      deliveredTotal: 1,
      deliveredWithGrant: 1,
      deliveredWithoutGrant: 0,
      hasDeliveredWithoutGrant: false,
    });
  });

  async function asignar(user: ReturnType<typeof userEvent.setup>) {
    await screen.findByText("RAD-2026-777");
    await user.click(await screen.findByRole("button", { name: /Acciones del trámite/i }));
    await user.click(await screen.findByRole("menuitem", { name: /Asignar placa/i }));
    await user.type(await screen.findByLabelText("Placa"), "ABC105");
    await user.click(await screen.findByRole("button", { name: /^Asignar$/i }));
  }

  it("AC3 — 403 OT_PROCEDURE_OUT_OF_SCOPE en una acción: toast de error con el texto de alcance", async () => {
    const user = userEvent.setup();
    plateMocks.assignPlateToProcedure.mockRejectedValue(fueraDeAlcance());
    render(
      <ToastProvider>
        <ClientProceduresSection />
      </ToastProvider>,
    );
    await asignar(user);

    expect(await screen.findByText(TEXTO)).toBeInTheDocument();
    // Sin pantalla «Sin alcance» ni pérdida de contexto: la bandeja sigue visible.
    expect(screen.queryByRole("heading", { name: "Sin alcance" })).not.toBeInTheDocument();
    expect(screen.getAllByText("RAD-2026-777").length).toBeGreaterThan(0);
  });

  it("AC3 — el 403 cierra el modal de la acción: el toast no queda tapado por su fondo", async () => {
    // Hallazgo de la validación en vivo (2026-12-11): el toast (z-100) quedaba detrás del fondo
    // del modal «Asignar placa» (z-1200) y no se leía, con el formulario abierto sin salida útil.
    const user = userEvent.setup();
    plateMocks.assignPlateToProcedure.mockRejectedValue(fueraDeAlcance());
    render(
      <ToastProvider>
        <ClientProceduresSection />
      </ToastProvider>,
    );
    await asignar(user);

    expect(await screen.findByText(TEXTO)).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByLabelText("Placa")).not.toBeInTheDocument());
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("AC6 — un 403 con otro código en una acción usa el mensaje de permisos existente", async () => {
    const user = userEvent.setup();
    plateMocks.assignPlateToProcedure.mockRejectedValue(
      new ApiError(403, "Sin permiso para esta acción", { error: "FORBIDDEN" }),
    );
    render(
      <ToastProvider>
        <ClientProceduresSection />
      </ToastProvider>,
    );
    await asignar(user);

    await screen.findByText("Sin permiso para esta acción");
    expect(screen.queryByText(TEXTO)).not.toBeInTheDocument();
  });
});
