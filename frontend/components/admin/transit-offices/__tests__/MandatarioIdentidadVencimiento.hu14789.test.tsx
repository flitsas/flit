// HU #14789 (Feature #14787) — etiqueta de validación en las listas y vista previa de la firma.
import { render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { MandatarioValidacionEtiqueta } from "@/components/admin/companies/mandate-signers/MandatarioValidacionEtiqueta";
import { MandatarioFirmaPreviewDialog } from "@/components/admin/transit-offices/MandatarioFirmaPreviewDialog";
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";

vi.mock("@/lib/api/admin-mandate-signers", async () => {
  const actual = await vi.importActual<typeof import("@/lib/api/admin-mandate-signers")>(
    "@/lib/api/admin-mandate-signers",
  );
  return { ...actual, fetchMandateSignerSignatureImage: vi.fn() };
});

describe("HU #14789 — etiqueta en las listas", () => {
  it("AC1: Aprobada con caption «Válida hasta»", () => {
    render(
      <MandatarioValidacionEtiqueta
        signer={{ identityStatus: "valid", identityValidUntil: "2026-12-31T23:59:59-05:00" }}
      />,
    );
    expect(screen.getByText("Aprobada")).toBeInTheDocument();
    expect(screen.getByTestId("mandatario-validacion-caption")).toHaveTextContent(
      "Válida hasta 31/12/2026",
    );
  });

  it("AC2: Aprobada con vigencia fija muestra «La persona validó su identidad.» sin fecha de fin", () => {
    render(
      <MandatarioValidacionEtiqueta
        signer={{ identityStatus: "valid", identityValidUntil: null }}
      />,
    );
    expect(screen.getByText("Aprobada")).toBeInTheDocument();
    expect(screen.getByTestId("mandatario-validacion-caption")).toHaveTextContent("La persona validó su identidad.");
    expect(screen.queryByText(/Válida hasta/)).toBeNull();
  });

  it("AC3: Identidad vencida con caption de vencimiento", () => {
    render(
      <MandatarioValidacionEtiqueta
        signer={{
          identityStatus: "identity_expired",
          identityValidUntil: "2026-11-15T23:59:59-05:00",
        }}
      />,
    );
    expect(screen.getByText("Identidad vencida")).toBeInTheDocument();
    expect(screen.getByTestId("mandatario-validacion-caption")).toHaveTextContent(
      "Venció el 15/11/2026.",
    );
  });

  it("AC4: Enlace vencido sin caption de rango", () => {
    render(
      <MandatarioValidacionEtiqueta
        signer={{ identityStatus: "expired", identityValidUntil: null }}
      />,
    );
    expect(screen.getByText("Enlace vencido")).toBeInTheDocument();
    expect(screen.queryByTestId("mandatario-validacion-caption")).toBeNull();
  });
});

describe("HU #14789 — vista previa de la firma", () => {
  it("AC5: «Identidad vigente hasta» muestra solo DD/MM/AAAA, sin hora", () => {
    const signer = {
      id: "m",
      fullName: "Ana",
      documentType: "CC",
      documentNumber: "1",
      signerModel: "natural",
      signatureMethod: "biometria",
      signatureVaultId: null,
      identityStatus: "valid",
      identityValidUntil: "2026-12-31T23:59:59-05:00",
    } as unknown as MandateSigner;
    render(<MandatarioFirmaPreviewDialog signer={signer} officeId="o" onClose={() => {}} />);
    expect(screen.getByText("31/12/2026")).toBeInTheDocument();
  });
});
