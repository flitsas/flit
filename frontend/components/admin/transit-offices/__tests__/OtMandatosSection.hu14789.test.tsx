// HU #14789 (Feature #14787) — lista de Mandatarios del organismo: la etiqueta de identidad sigue al rango tras guardar,
// permisos y origen compañía, y error al guardar.
// Uso de ejemplo: fetchMandateSigners devuelve el mandatario con identityStatus/identityValidUntil y la fila pinta la etiqueta.
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { accionDeshabilitada, hayAccion, pulsarAccion } from "@/lib/test-acciones";
import { beforeEach, afterEach, describe, expect, it, vi } from "vitest";
import { OtMandatosSection } from "@/components/admin/transit-offices/OtMandatosSection";
import { ToastProvider } from "@/components/admin/Toast";
import type { CompanyOtMandateRuleView } from "@/lib/api/admin-plataforma-mandatos";
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";
import { ApiError } from "@/lib/api/types";
import { TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: "none", typ: "JWT" })).toString("base64url");
  return `${header}.${Buffer.from(JSON.stringify(payload)).toString("base64url")}.`;
}
function loginAs(roleCode: string) {
  window.localStorage.setItem(
    TOKEN_STORAGE_KEY,
    makeToken({
      sub: "u-1",
      exp: Math.floor(Date.now() / 1000) + 3600,
      roles: [{ id: "r-1", code: roleCode }],
      role: roleCode,
      entity_type: "TRANSIT_OFFICE",
    }),
  );
}

const fetchMandateOtConfig = vi.fn();
const listCompanyOtMandateRules = vi.fn();
const fetchMandateSigners = vi.fn();
const updateMandateSigner = vi.fn();
const fetchOtAssociableCompanies = vi.fn();

vi.mock("@/lib/api/admin-plataforma-mandatos", () => ({
  fetchMandateOtConfig: (...a: unknown[]) => fetchMandateOtConfig(...a),
  listCompanyOtMandateRules: (...a: unknown[]) => listCompanyOtMandateRules(...a),
  upsertMandateOtConfig: vi.fn(),
  upsertCompanyOtMandateRule: vi.fn(),
  deleteCompanyOtMandateRule: vi.fn(),
  fetchMandateOtPreview: vi.fn(),
  fetchMandatoTemplatePreview: vi.fn(),
  listOtMandatoFormats: vi.fn().mockResolvedValue([
    { code: "generico", name: "Genérico del catálogo", assignmentMode: "signer" },
  ]),
}));
vi.mock("@/lib/api/admin-mandate-signers", () => ({
  fetchMandateSigners: (...a: unknown[]) => fetchMandateSigners(...a),
  updateMandateSigner: (...a: unknown[]) => updateMandateSigner(...a),
  createMandateSigner: vi.fn(),
  fetchMandateSignerSignatureImage: vi.fn(),
  fetchCompanyTransitOffices: vi
    .fn()
    .mockResolvedValue([{ transitOfficeId: "ot-1", code: "11001000", name: "OT Bogotá" }]),
  fetchRepresentedCompanies: vi.fn().mockResolvedValue([]),
  fetchOtAssociableCompanies: (...a: unknown[]) => fetchOtAssociableCompanies(...a),
}));
vi.mock("@/lib/api/admin-signature-vault", () => ({
  fetchSignatureVaultByDocument: vi.fn().mockResolvedValue([]),
  createSignatureVaultEntry: vi.fn(),
}));

const office = {
  officeId: "ot-1",
  code: "11001000",
  name: "OT Bogotá",
  templateCode: "generico",
  configuredTemplateCode: "generico",
  requiresForNaturalPerson: false,
  mandataryFamily: "individuo",
  assignmentMode: "open",
  institutionalMandataryName: null,
  institutionalMandataryNit: null,
  chamberCity: null,
  mandatarySigla: null,
  hasExplicitConfig: true,
  rowVersion: 1,
  customTemplateKind: "none",
  customTemplateFileName: null,
  customTemplateBody: null,
  hasCustomTemplate: false,
  defaultMandateSignerId: null,
  defaultMandateSignerName: null,
  defaultMandateSignerDocumentType: null,
  defaultMandateSignerDocumentNumber: null,
  defaultMandateSignerIntegrityHash: null,
};

function companyRow(overrides: Partial<CompanyOtMandateRuleView> = {}): CompanyOtMandateRuleView {
  return {
    companyTenantId: "cia-1",
    companyName: "Gestora de Prueba S.A.S.",
    assignmentMode: "open",
    mandataryFamily: "individuo",
    institutionalMandataryName: null,
    institutionalMandataryNit: null,
    chamberCity: null,
    mandatarySigla: null,
    hasExplicitRule: false,
    defaultMandateSignerId: null,
    companyTaxId: "900123456",
    companyCode: "CIA-1",
    defaultMandateSignerName: null,
    defaultMandateSignerDocumentType: null,
    defaultMandateSignerDocumentNumber: null,
    defaultMandateSignerIntegrityHash: null,
    rowVersion: null,
    ...overrides,
  };
}

function signer(overrides: Partial<MandateSigner> = {}): MandateSigner {
  return {
    id: "ms-1",
    transitOfficeId: "ot-1",
    fullName: "Hugo Mandatario",
    documentType: "CC",
    documentNumber: "1020304050",
    integrityHash: "h".repeat(64),
    email: "mandatario@ot.test",
    userId: null,
    identityStatus: "valid",
    signatureVaultId: "v-1",
    registeredAt: "2026-01-01T00:00:00Z",
    isActive: true,
    companyTenantIds: [],
    transitOfficeIds: ["ot-1"],
    signerModel: "natural",
    signatureMethod: "biometria",
    validityKind: "fixed",
    validityStatus: "vigente",
    origin: "organismo",
    puedeEditar: true,
    puedeEliminar: true,
    ...overrides,
  };
}

function renderSection() {
  return render(
    <ToastProvider>
      <OtMandatosSection transitOfficeId="ot-1" />
    </ToastProvider>,
  );
}

describe("HU #14789 — etiqueta de identidad en la lista del organismo", () => {
  beforeEach(() => {
    fetchMandateOtConfig.mockReset().mockResolvedValue(office);
    listCompanyOtMandateRules.mockReset().mockResolvedValue([]);
    fetchMandateSigners.mockReset().mockResolvedValue([]);
    updateMandateSigner.mockReset();
    fetchOtAssociableCompanies.mockReset().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10, aplicaSoloASuCompania: false });
    window.localStorage.clear();
    loginAs("ot_admin");
  });
  afterEach(() => {
    window.localStorage.clear();
    vi.restoreAllMocks();
  });

  it("AC7: al guardar el rango la lista recarga y la etiqueta refleja el estado nuevo", async () => {
    const user = userEvent.setup();
    const conRango = { validityKind: "range" as const, validFrom: "2026-01-01", validTo: "2026-12-15" };
    fetchMandateSigners
      .mockResolvedValueOnce([signer({ ...conRango, identityStatus: "valid", identityValidUntil: "2026-12-15T23:59:59-05:00" })])
      .mockResolvedValue([signer({ ...conRango, identityStatus: "identity_expired", identityValidUntil: "2026-11-01T23:59:59-05:00" })]);
    updateMandateSigner.mockResolvedValue({ id: "ms-1", integrityHash: "h" });
    renderSection();
    const tabla = await screen.findByRole("table", { name: "Mandatarios del organismo" });
    expect(await within(tabla).findByText("Válida hasta 15/12/2026")).toBeInTheDocument();
    await pulsarAccion(user, /editar mandatario hugo mandatario/i);
    const dialogo = await screen.findByRole("dialog", { name: /editar mandatario/i });
    await user.click(within(dialogo).getByRole("button", { name: "Guardar" }));
    await waitFor(() => expect(updateMandateSigner).toHaveBeenCalledTimes(1));
    const tablaNueva = await screen.findByRole("table", { name: "Mandatarios del organismo" });
    expect(await within(tablaNueva).findByText("Identidad vencida")).toBeInTheDocument();
    expect(within(tablaNueva).getByText(/Venció el 01\/11\/2026/)).toBeInTheDocument();
    expect(fetchMandateSigners.mock.calls.length).toBeGreaterThanOrEqual(2);
  });

  it("AC8: sin permiso de edición se ve el estado de identidad y no la acción de editar", async () => {
    const user = userEvent.setup();
    fetchMandateSigners.mockResolvedValue([
      signer({ puedeEditar: false, puedeEliminar: false, identityStatus: "identity_expired", validityKind: "range", validTo: "2026-11-01", identityValidUntil: "2026-11-01T23:59:59-05:00" }),
    ]);
    renderSection();
    const tabla = await screen.findByRole("table", { name: "Mandatarios del organismo" });
    const fila = within(tabla).getByText("Hugo Mandatario").closest("tr") as HTMLElement;
    expect(within(fila).getByText("Identidad vencida")).toBeInTheDocument();
    expect(await hayAccion(user, /editar mandatario/i, fila, false)).toBe(false);
  });

  it("AC8: el mandatario de una compañía visto desde el organismo indica que lo gestiona la compañía", async () => {
    fetchMandateSigners.mockResolvedValue([signer({ origin: "compania", puedeEditar: false, puedeEliminar: false })]);
    renderSection();
    const tabla = await screen.findByRole("table", { name: "Mandatarios del organismo" });
    const fila = within(tabla).getByText("Hugo Mandatario").closest("tr") as HTMLElement;
    expect(within(fila).getByText("Este mandatario es de una compañía y lo gestiona la compañía.")).toBeInTheDocument();
  });

  it("AC8: el mandatario del organismo no muestra el texto de compañía", async () => {
    fetchMandateSigners.mockResolvedValue([signer()]);
    renderSection();
    const tabla = await screen.findByRole("table", { name: "Mandatarios del organismo" });
    expect(within(tabla).queryByTestId("mandatario-gestiona-compania")).not.toBeInTheDocument();
  });

  it("AC9: un error al guardar muestra una alerta con el motivo y no cierra el formulario", async () => {
    const user = userEvent.setup();
    fetchMandateSigners.mockResolvedValue([signer()]);
    updateMandateSigner.mockRejectedValue(new ApiError(500, "No pudimos guardar el mandatario."));
    renderSection();
    await pulsarAccion(user, /editar mandatario hugo mandatario/i);
    const dialogo = await screen.findByRole("dialog", { name: /editar mandatario/i });
    await user.click(within(dialogo).getByRole("button", { name: "Guardar" }));
    const alerta = await within(dialogo).findByRole("alert");
    expect(alerta.textContent?.trim()).toBeTruthy();
    expect(screen.getByRole("dialog", { name: /editar mandatario/i })).toBeInTheDocument();
  });
});
