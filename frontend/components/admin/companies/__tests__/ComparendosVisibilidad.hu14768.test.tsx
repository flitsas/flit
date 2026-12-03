// HU #14768 AC1 — visibilidad de la pestaña «Comparendos» en la ficha de la compañía: solo el SuperAdmin y solo con el
// producto Comparendos encendido (lo informa la pestaña Productos). Se prueba la página real; los paneles van con doble.
//
// Uso de ejemplo:
//   pnpm exec vitest run components/admin/companies/__tests__/ComparendosVisibilidad.hu14768.test.tsx
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { TenantSettings } from "@/lib/api/types";

const { permisos, companias, platform } = vi.hoisted(() => ({
  permisos: { isSuperAdmin: true, isAdminCompany: false, isGroupParent: false, tenantId: "plataforma" as string | null },
  companias: { fetchCompany: vi.fn(), fetchCompanyChildren: vi.fn(), fetchTenantSettings: vi.fn(), updateTenantSettings: vi.fn() },
  platform: { listTenantProducts: vi.fn(), setTenantProduct: vi.fn() },
}));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantId: "compania-1" }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  useSearchParams: () => ({ get: () => null }),
}));
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => permisos }));
vi.mock("@/lib/api/admin-companies", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/api/admin-companies")>()),
  ...companias,
}));
vi.mock("@/lib/api/platform", () => platform);
vi.mock("@/components/admin/companies/comparendos/ComparendosTab", () => ({
  ComparendosTab: ({ tenantId }: { tenantId: string }) => <div>panel-comparendos-{tenantId}</div>,
}));
vi.mock("@/components/admin/companies/panels/WhitelistPanel", () => ({ WhitelistPanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/panels/OTConfigTablePanel", () => ({ OTConfigTablePanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/panels/AuditLogPanel", () => ({ AuditLogPanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/panels/CompanyUsersPanel", () => ({ CompanyUsersPanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/legal-representatives/RepresentativesAndVaultTab", () => ({ RepresentativesAndVaultTab: () => <div>x</div> }));
vi.mock("@/components/admin/companies/mandate-signers/CompanyMandatariosPanel", () => ({ CompanyMandatariosPanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/external-integrations/ExternalIntegrationsPanel", () => ({ ExternalIntegrationsPanel: () => <div>x</div> }));
vi.mock("@/components/admin/companies/CompanyChildrenSection", () => ({ CompanyChildrenSection: () => <div>x</div> }));
vi.mock("@/components/admin/branding/BrandingConfigurator", () => ({ BrandingConfigurator: () => <div>x</div> }));
vi.mock("@/components/admin/domain/NetworkDomainsSection", () => ({ NetworkDomainsSection: () => <div>x</div> }));

import AdminCompanyDetailPage from "@/app/admin/companies/[tenantId]/page";

const settings: TenantSettings = {
  tenantId: "compania-1",
  switchesMatricula: {
    allowInitialRegistration: true,
    allowMiscNewVehicles: false,
    onlyOwnVehicles: false,
    onlyOwnVehiclesByFamily: { matriculas: false, traspaso: false, otros: false },
    blockProcedureFamily: { matriculas: false, traspaso: false, otros: false },
  },
  baulFirmasActivo: true,
  preasignacionPlacaActiva: false,
  validarSoatConRunt: false,
  enrutamientoSMTP: "FLIT_SMTP",
  notificationTarget: "COMPRADOR",
  metodosRecaudo: [],
};

const producto = (productCode: string, enabled: boolean) => ({
  productCode,
  name: productCode,
  enabled,
  notes: null,
  updatedAt: null,
  updatedBy: null,
  updatedByEmail: null,
  comingSoon: false,
});

beforeEach(() => {
  vi.clearAllMocks();
  Object.assign(permisos, { isSuperAdmin: true, isAdminCompany: false, isGroupParent: false, tenantId: "plataforma" });
  companias.fetchTenantSettings.mockResolvedValue(settings);
  companias.fetchCompanyChildren.mockResolvedValue([]);
  companias.fetchCompany.mockImplementation(async (id: string) => ({
    id,
    razonSocial: "Compañía 1",
    nit: "900000000-1",
    tenantType: "TENANT_B2B",
    estadoActivo: true,
    parentTenantId: null,
  }));
});

describe("HU14768 AC1 visibilidad de la pestaña", () => {
  it("HU14768 AC1: SuperAdmin con el producto Comparendos ve la pestaña y su contenido", async () => {
    const ue = userEvent.setup();
    platform.listTenantProducts.mockResolvedValue([producto("comparendos", true)]);
    render(<AdminCompanyDetailPage />);
    const pestana = await screen.findByRole("tab", { name: "Comparendos" });
    await ue.click(pestana);
    expect(await screen.findByText("panel-comparendos-compania-1")).toBeInTheDocument();
  });

  it("HU14768 AC1: sin el producto (o apagado) la pestaña no aparece", async () => {
    platform.listTenantProducts.mockResolvedValue([producto("comparendos", false), producto("diagnostico", true)]);
    render(<AdminCompanyDetailPage />);
    await screen.findByRole("tab", { name: "Productos" });
    await waitFor(() => expect(platform.listTenantProducts).toHaveBeenCalled());
    await screen.findByText(/cargando productos|diagnostico/i).catch(() => undefined);
    expect(screen.queryByRole("tab", { name: "Comparendos" })).not.toBeInTheDocument();
  });

  it("HU14768 AC1: quien no es SuperAdmin no ve la pestaña", async () => {
    Object.assign(permisos, { isSuperAdmin: false, isAdminCompany: true, tenantId: "compania-1" });
    platform.listTenantProducts.mockResolvedValue([producto("comparendos", true)]);
    render(<AdminCompanyDetailPage />);
    await screen.findByRole("tab", { name: "Representantes legales" });
    expect(screen.queryByRole("tab", { name: "Comparendos" })).not.toBeInTheDocument();
  });
});

describe("Aviso de compañía sin configuración", () => {
  it("no aparece en la pestaña Comparendos y sigue apareciendo en las que dependen de «Guardar todo»", async () => {
    const ue = userEvent.setup();
    companias.fetchTenantSettings.mockResolvedValue(null);
    platform.listTenantProducts.mockResolvedValue([producto("comparendos", true)]);
    render(<AdminCompanyDetailPage />);
    await ue.click(await screen.findByRole("tab", { name: "Comparendos" }));
    expect(await screen.findByText("panel-comparendos-compania-1")).toBeInTheDocument();
    expect(screen.queryByText(/aún no tiene configuración/i)).not.toBeInTheDocument();
    await ue.click(screen.getByRole("tab", { name: "Productos" }));
    expect(await screen.findByText(/aún no tiene configuración/i)).toBeInTheDocument();
  });
});
