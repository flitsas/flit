// HU #15266 — Mandatario de FLIT en solo lectura (compañía y organismo).
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import type { FlitAsignacionCompania } from "@/lib/api/flit-mandatario-lectura";

const flitCompania = vi.fn();
const flitOrganismo = vi.fn();

vi.mock("@/lib/api/flit-mandatario-lectura", () => ({
  fetchAsignacionFlitDeCompania: (...a: unknown[]) => flitCompania(...a),
  fetchCompaniasFlitDelOrganismo: (...a: unknown[]) => flitOrganismo(...a),
}));
vi.mock("@/lib/api/admin-mandate-signers", async (original) => ({
  ...(await original<typeof import("@/lib/api/admin-mandate-signers")>()),
  fetchCompanyMandateSigners: vi.fn().mockResolvedValue([]),
  fetchCompanyTransitOffices: vi.fn().mockResolvedValue([]),
}));

import { CompanyMandatariosPanel } from "../CompanyMandatariosPanel";
import { OtMandatarioFlitCard } from "@/components/admin/transit-offices/OtMandatarioFlitCard";

const asignacion = (aprobado: boolean): FlitAsignacionCompania => ({
  fullName: "Ana Alba",
  identityStatus: aprobado ? "valid" : "pending",
  identityApproved: aprobado,
  offices: [
    {
      transitOfficeId: "ot-alba",
      transitOfficeName: "Tránsito del Alba",
      assignmentMode: "x",
      signer: { status: "resolved", fullName: aprobado ? "Ana Alba" : "Bruno Sol", isFlit: aprobado },
    },
  ],
});
const panel = () =>
  render(
    <ToastProvider>
      <CompanyMandatariosPanel tenantId="t-1" />
    </ToastProvider>,
  );

beforeEach(() => {
  flitCompania.mockReset();
  flitOrganismo.mockReset();
});

describe("HU #15266 — vista de la compañía", () => {
  it("AC1: fila identificada, con validación y sin acciones", async () => {
    flitCompania.mockResolvedValue(asignacion(true));
    panel();
    const fila = (await screen.findByText("Ana Alba")).closest("tr") as HTMLElement;
    expect(within(fila).getByText("Mandatario de FLIT")).toBeInTheDocument();
    expect(within(fila).getByLabelText(/^Validación:/)).toBeInTheDocument();
    expect(within(fila).getByText("Firma el Mandatario de FLIT.")).toBeInTheDocument();
    expect(within(fila).queryByRole("button")).not.toBeInTheDocument();
  });

  it("AC3: sin validación vigente dice que aún no firma y quién sigue", async () => {
    flitCompania.mockResolvedValue(asignacion(false));
    panel();
    expect(await screen.findByText("Aún no firma. Sigue firmando Bruno Sol.")).toBeInTheDocument();
  });

  it("AC4: sin asignación no hay fila", async () => {
    flitCompania.mockResolvedValue(null);
    panel();
    await screen.findByText("Esta compañía no tiene mandatarios registrados.");
    expect(screen.queryByText("Mandatario de FLIT")).not.toBeInTheDocument();
  });

  it("AC4: error con reintento", async () => {
    flitCompania.mockRejectedValueOnce(new Error("x")).mockResolvedValue(asignacion(true));
    panel();
    await userEvent.setup().click(await screen.findByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText("Ana Alba")).toBeInTheDocument();
  });
});

describe("HU #15266 — vista del organismo", () => {
  const item = {
    companyTenantId: "c-1",
    companyName: "Flota del Alba",
    fullName: "Ana Alba",
    identityStatus: "expired",
    identityApproved: false,
    assignmentMode: "x",
    signer: { status: "none" as const, fullName: null, isFlit: false },
  };

  it("AC2/AC3: compañía, mandatario de FLIT, solo lectura y que aún no firma", async () => {
    flitOrganismo.mockResolvedValue([item]);
    render(<OtMandatarioFlitCard transitOfficeId="ot-alba" />);
    const card = await screen.findByTestId("ot-mandatario-flit");
    expect(within(card).getAllByText("Flota del Alba").length).toBeGreaterThan(0);
    expect(within(card).getAllByText("Aún no firma. Hoy no hay quién firme.").length).toBeGreaterThan(0);
    expect(within(card).getAllByText("Solo lectura").length).toBeGreaterThan(0);
    expect(within(card).queryByRole("button", { name: /Editar|Eliminar|Reenviar/ })).not.toBeInTheDocument();
  });

  it("AC4: error con reintento y vacío sin bloque", async () => {
    flitOrganismo.mockRejectedValueOnce(new Error("x")).mockResolvedValue([]);
    render(<OtMandatarioFlitCard transitOfficeId="ot-alba" />);
    await userEvent.setup().click(await screen.findByRole("button", { name: /Reintentar/ }));
    await vi.waitFor(() => expect(screen.queryByRole("button", { name: /Reintentar/ })).not.toBeInTheDocument());
    expect(screen.queryByTestId("ot-mandatario-flit")).not.toBeInTheDocument();
  });
});
