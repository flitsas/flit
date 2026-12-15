// Ola muro-gestor — tarjeta «Mensajes del trámite» en el detalle del listado:
//  - HU #15081 (B4 / A-3): cabeza de red en `consultaMode` ⇒ viewer «gestor-cabeza» (solo lectura, ruta de red).
//  - HU #15082 (B5): SuperAdmin fuera de consulta ⇒ viewer «superadmin».
//  - HU #15076 (A5) + decisión D-2 (arq): gestor sin `consultaMode` ⇒ viewer «gestor» también aquí.
//  - El `initialHilo` del enlace profundo llega a la tarjeta (A-23).
//  - CR-fe1-1: un SuperAdmin nunca monta «gestor-cabeza», aunque el modal llegue en `consultaMode`.
//  - Decisión de producto 2026-12-14: el modal en `readOnly` (p. ej. HistorialPlaca) monta la tarjeta del
//    gestor en solo lectura; también la del SuperAdmin (HU #15082, B5), que sin `readOnly` sigue escribible.
//
// Uso de ejemplo: <TramiteDetalleModal open instanceId={id} item={fila} initialHilo="gestor-plataforma" … />
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import type { InstanceSummary } from "@/lib/api/types/procedure-runtime";

const mocks = vi.hoisted(() => ({
  getInstance: vi.fn(),
  getStatusHistory: vi.fn(),
  getNetworkInstance: vi.fn(),
  getAttachments: vi.fn(),
  getNetworkAttachments: vi.fn(),
  getChecklist: vi.fn(),
  getActors: vi.fn(),
  getCommercial: vi.fn(),
  getPrenda: vi.fn(),
  getPreflight: vi.fn(),
  listBiometricExpediente: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  downloadNetworkAttachment: vi.fn(),
  downloadBiometricCertificado: vi.fn(),
  startSubsanacion: vi.fn(),
  downloadTrackingPdf: vi.fn(),
}));

const permisos = vi.hoisted(() => ({ isSuperAdmin: false }));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: mocks,
  setActiveTramitesTenant: vi.fn(),
  DEV_TENANT_ID: "tenant-dev",
  DEV_USER_ID: "user-dev",
}));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));
vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => ({
    permissions: [],
    isSuperAdmin: permisos.isSuperAdmin,
    isAdminCompany: !permisos.isSuperAdmin,
    isOtAdmin: false,
    isGroupParent: false,
    hasParentTenant: false,
    parentTenantId: null,
    tenantId: "t-1",
    userId: null,
    roleId: null,
    roleCode: null,
  }),
}));
vi.mock("@/components/tramites/mensajes/TramiteMuroMensajesCard", () => ({
  TramiteMuroMensajesCard: (props: {
    viewer: string;
    surface?: string;
    initialHilo?: string | null;
    readOnly?: boolean;
  }) => (
    <div
      data-testid="muro-card-stub"
      data-viewer={props.viewer}
      data-readonly={String(Boolean(props.readOnly))}
      data-surface={props.surface ?? ""}
      data-hilo={props.initialHilo ?? ""}
    />
  ),
}));

import { TramiteDetalleModal } from "@/components/operacion/TramiteDetalleModal";

const item = {
  id: "inst-1", referenceNumber: "FT1-1", modalidad: "TRASPASO", estado: "entregado", placa: "AAA111",
  tenantId: "t-1", pasoActual: 2, totalPasos: 6, createdAt: "2026-06-18T00:00:00Z",
} as unknown as InstanceSummary;

const detalle = {
  id: "inst-1", referenceNumber: "FT1-1", status: "entregado", procedureTypeId: "pt", tenantId: "t-1",
  createdAt: "2026-06-18T00:00:00Z", statusHistory: [], fieldValues: [], actors: [], events: [],
};

const abrir = (props: Record<string, unknown> = {}) =>
  render(<TramiteDetalleModal open instanceId="inst-1" item={item} onClose={() => undefined} {...props} />);

beforeEach(() => {
  vi.clearAllMocks();
  permisos.isSuperAdmin = false;
  mocks.getInstance.mockResolvedValue(detalle);
  mocks.getNetworkInstance.mockResolvedValue({ ...detalle, tenantName: "Empresa de ejemplo" });
  mocks.getAttachments.mockResolvedValue([]);
  mocks.getNetworkAttachments.mockResolvedValue([]);
  mocks.getChecklist.mockResolvedValue({ items: [] });
  mocks.getActors.mockResolvedValue([]);
  mocks.getPrenda.mockResolvedValue([]);
  mocks.listBiometricExpediente.mockResolvedValue({ validations: [], firmaBaulPartes: [], firmaBaulActores: [] });
  mocks.getStatusHistory.mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
});

describe("TramiteDetalleModal — tarjeta de mensajes por viewer", () => {
  it("B4/A-3: cabeza en consultaMode ⇒ viewer gestor-cabeza en su bloque, sin la tarjeta del SA ni la del gestor", async () => {
    abrir({ consultaMode: true, readOnly: true, initialHilo: "gestor-plataforma" });
    const seccion = await screen.findByTestId("cabeza-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "gestor-cabeza");
    expect(card).toHaveAttribute("data-hilo", "gestor-plataforma");
    expect(screen.getAllByTestId("muro-card-stub")).toHaveLength(1);
    expect(screen.queryByTestId("superadmin-muro-mensajes-section")).toBeNull();
    expect(screen.queryByTestId("gestor-muro-mensajes-section")).toBeNull();
  });

  it("B5: SuperAdmin fuera de consulta ⇒ viewer superadmin con el hilo del enlace", async () => {
    permisos.isSuperAdmin = true;
    abrir({ tenantId: "t-9", initialHilo: "gestor-plataforma" });
    const seccion = await screen.findByTestId("superadmin-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "superadmin");
    expect(card).toHaveAttribute("data-hilo", "gestor-plataforma");
    expect(screen.getAllByTestId("muro-card-stub")).toHaveLength(1);
  });

  it("A5 + D-2: gestor sin consultaMode ⇒ viewer gestor también en el modal del listado", async () => {
    abrir({ initialHilo: "gestor-organismo" });
    const seccion = await screen.findByTestId("gestor-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "gestor");
    expect(card).toHaveAttribute("data-hilo", "gestor-organismo");
    expect(screen.getAllByTestId("muro-card-stub")).toHaveLength(1);
    expect(screen.queryByTestId("superadmin-muro-mensajes-section")).toBeNull();
  });

  it("gestor sin enlace ⇒ initialHilo vacío (pestaña por defecto)", async () => {
    abrir();
    const card = await screen.findByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-hilo", "");
  });

  it("CR-fe1-1: SuperAdmin en consultaMode ⇒ viewer superadmin, nunca gestor-cabeza", async () => {
    permisos.isSuperAdmin = true;
    abrir({ consultaMode: true, readOnly: true, initialHilo: "gestor-plataforma" });
    const seccion = await screen.findByTestId("superadmin-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "superadmin");
    expect(card).toHaveAttribute("data-hilo", "gestor-plataforma");
    expect(screen.getAllByTestId("muro-card-stub")).toHaveLength(1);
    expect(screen.queryByTestId("cabeza-muro-mensajes-section")).toBeNull();
    expect(screen.queryByTestId("gestor-muro-mensajes-section")).toBeNull();
  });

  it("decisión 2026-12-14: modal en readOnly (HistorialPlaca) ⇒ tarjeta del gestor en solo lectura", async () => {
    abrir({ readOnly: true });
    const seccion = await screen.findByTestId("gestor-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "gestor");
    expect(card).toHaveAttribute("data-readonly", "true");
  });

  it("B5 + decisión 2026-12-14: SuperAdmin con el modal en readOnly ⇒ su tarjeta en solo lectura", async () => {
    permisos.isSuperAdmin = true;
    abrir({ readOnly: true });
    const seccion = await screen.findByTestId("superadmin-muro-mensajes-section");
    const card = within(seccion).getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "superadmin");
    expect(card).toHaveAttribute("data-readonly", "true");
  });

  it("B5: SuperAdmin sin readOnly ⇒ su tarjeta sigue escribible", async () => {
    permisos.isSuperAdmin = true;
    abrir();
    const seccion = await screen.findByTestId("superadmin-muro-mensajes-section");
    expect(within(seccion).getByTestId("muro-card-stub")).toHaveAttribute("data-readonly", "false");
  });

  it("decisión 2026-12-14: sin readOnly la tarjeta del gestor sigue escribible", async () => {
    abrir();
    const card = await screen.findByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "gestor");
    expect(card).toHaveAttribute("data-readonly", "false");
  });
});
