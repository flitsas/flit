/**
 * HU #14952 — «Ver proceso» del módulo Identidad (cajón de la persona) muestra las capturas del certificado
 * (rostro, anverso, reverso y firma) en la sesión aprobada. El visor se oculta solo para quien no es Super Admin
 * (lo prueba CapturasIdentidadSuperAdmin.test.tsx); aquí se prueba en qué sesión se monta.
 */
// Uso de ejemplo: <PersonIdentityDetailDrawer documentType="CC" documentNumber="1000000001" onClose={...} />
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";

const mocks = vi.hoisted(() => ({
  listPersonBiometricValidations: vi.fn(),
  listNetworkPersonIdentityValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  getNetworkBiometricAuditByValidation: vi.fn(),
  getNetworkIdentityAudit: vi.fn(),
}));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: mocks,
}));

vi.mock("@/components/atom/modules/CapturasIdentidadSuperAdmin", () => ({
  CapturasIdentidadSuperAdmin: ({ validationId }: { validationId: string }) => (
    <p>capturas-de-{validationId}</p>
  ),
}));

import { PersonIdentityDetailDrawer } from "@/components/atom/modules/PersonIdentityDetailDrawer";
import type { BiometricValidation } from "@/lib/api/types/procedure-runtime";

function validacion(overrides: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: "v-1",
    partyRole: null,
    name: "Persona de prueba",
    documentType: "CC",
    documentNumber: "1000000001",
    email: "prueba@example.com",
    status: "aprobado",
    intentos: 1,
    maxIntentos: 3,
    score: 90,
    expiresAt: "2026-12-30T10:00:00Z",
    validatedAt: "2026-11-26T14:29:00Z",
    expired: false,
    provider: "kyverum",
    captureUrl: null,
    createdAt: "2026-11-26T14:23:00Z",
    ...overrides,
  };
}

function respuesta(validations: BiometricValidation[]) {
  return {
    documentType: "CC",
    documentNumber: "1000000001",
    name: "Persona de prueba",
    validations,
    page: 1,
    pageSize: 50,
    total: validations.length,
    allTerminal: true,
  };
}

beforeEach(() => {
  vi.clearAllMocks();
  const vacio = { validationId: "v-1", events: [], referencedFromOtherProcedure: false };
  mocks.getBiometricAuditByValidation.mockResolvedValue(vacio);
  mocks.getNetworkBiometricAuditByValidation.mockResolvedValue(vacio);
  mocks.getNetworkIdentityAudit.mockResolvedValue(vacio);
});

describe("Cajón de Identidad: capturas del certificado (HU #14952)", () => {
  it("la sesión aprobada monta el visor de capturas con su validación", async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta([validacion({ id: "v-aprobada" })]),
    );
    render(
      <PersonIdentityDetailDrawer
        documentType="CC"
        documentNumber="1000000001"
        onClose={() => {}}
      />,
    );
    expect(await screen.findByText("capturas-de-v-aprobada")).toBeInTheDocument();
  });

  it("una sesión no aprobada (error de envío) no muestra el bloque de capturas", async () => {
    mocks.listPersonBiometricValidations.mockResolvedValue(
      respuesta([validacion({ id: "v-error", status: "error_envio", validatedAt: null })]),
    );
    render(
      <PersonIdentityDetailDrawer
        documentType="CC"
        documentNumber="1000000001"
        onClose={() => {}}
      />,
    );
    expect((await screen.findAllByText('Tracking de la validación')).length).toBeGreaterThan(0);
    expect(screen.queryByText("capturas-de-v-error")).not.toBeInTheDocument();
  });
});
