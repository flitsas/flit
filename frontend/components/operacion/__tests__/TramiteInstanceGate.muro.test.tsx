// Ola muro-gestor — HU #15076 (A5) y #15081 (B4): el gestor ve la tarjeta «Mensajes del trámite» en
// `/tramites/{id}`, debajo del asistente, dentro de `#tramite-mensajes` (A-2). No aparece mientras se
// resuelve la red ni en la rama de consulta de la cabeza (esa la monta `TramiteDetalleModal`). La página
// lee `?hilo=` y lo pasa como `initialHilo` (A-23).
//
// Uso de ejemplo: <TramiteInstanceGate instanceId={id} initialHilo={searchParams.get("hilo")} />
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";

const h = vi.hoisted(() => ({
  permisos: { isGroupParent: false, isSuperAdmin: false, tenantId: "tenant-propio" as string | null },
  hilo: null as string | null,
  getNetworkInstance: vi.fn(),
  searchNetworkInstances: vi.fn(),
  detalleProps: [] as Array<Record<string, unknown>>,
}));

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  useParams: () => ({ instanceId: "inst-1" }),
  useSearchParams: () => new URLSearchParams(h.hilo ? `hilo=${h.hilo}` : ""),
}));

vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => h.permisos,
}));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: {
    getNetworkInstance: h.getNetworkInstance,
    searchNetworkInstances: h.searchNetworkInstances,
  },
  setActiveTramitesTenant: vi.fn(),
}));

vi.mock("@/components/operacion/TramiteWizard", () => ({
  TramiteWizard: () => <div data-testid="wizard-stub">asistente</div>,
}));

vi.mock("@/components/operacion/TramiteDetalleModal", () => ({
  TramiteDetalleModal: (props: Record<string, unknown>) => {
    h.detalleProps.push(props);
    return <div data-testid="detalle-stub" />;
  },
}));

vi.mock("@/components/tramites/mensajes/TramiteMuroMensajesCard", () => ({
  TramiteMuroMensajesCard: (props: { viewer: string; procedureInstanceId: string; initialHilo?: string | null }) => (
    <div
      data-testid="muro-card-stub"
      data-viewer={props.viewer}
      data-id={props.procedureInstanceId}
      data-hilo={props.initialHilo ?? ""}
    />
  ),
}));

import { TramiteInstanceGate } from "@/components/operacion/TramiteInstanceGate";
import TramiteInstancePage from "@/app/tramites/[instanceId]/page";

beforeEach(() => {
  vi.clearAllMocks();
  h.permisos = { isGroupParent: false, isSuperAdmin: false, tenantId: "tenant-propio" };
  h.hilo = null;
  h.detalleProps = [];
});

describe("TramiteInstanceGate — tarjeta de mensajes del gestor", () => {
  it("A-2: gestor ⇒ tarjeta viewer=gestor justo después del asistente, dentro de #tramite-mensajes", () => {
    const { container } = render(<TramiteInstanceGate instanceId="inst-1" initialHilo="gestor-plataforma" />);

    const wizard = screen.getByTestId("wizard-stub");
    const card = screen.getByTestId("muro-card-stub");
    expect(card).toHaveAttribute("data-viewer", "gestor");
    expect(card).toHaveAttribute("data-id", "inst-1");
    expect(card).toHaveAttribute("data-hilo", "gestor-plataforma");

    const anclaje = container.querySelector("#tramite-mensajes");
    expect(anclaje).not.toBeNull();
    expect(anclaje).toContainElement(card);
    expect(anclaje).not.toContainElement(wizard);
    expect(wizard.compareDocumentPosition(anclaje as Node) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(anclaje?.className).toContain("scroll-mt-24");
  });

  it("SuperAdmin ⇒ asistente sin tarjeta del gestor (R1-R3 responden 403 al SA)", () => {
    h.permisos = { isGroupParent: false, isSuperAdmin: true, tenantId: null };
    render(<TramiteInstanceGate instanceId="inst-1" />);
    expect(screen.getByTestId("wizard-stub")).toBeInTheDocument();
    expect(screen.queryByTestId("muro-card-stub")).toBeNull();
  });

  it("A-2: mientras la cabeza resuelve la red no hay tarjeta", () => {
    h.permisos = { isGroupParent: true, isSuperAdmin: false, tenantId: "tenant-cabeza" };
    h.getNetworkInstance.mockReturnValue(new Promise(() => undefined));
    render(<TramiteInstanceGate instanceId="inst-1" />);
    expect(screen.queryByTestId("muro-card-stub")).toBeNull();
    expect(screen.queryByTestId("wizard-stub")).toBeNull();
  });

  it("B4: cabeza sobre una hija ⇒ consulta en el modal con initialHilo; el gate no monta la tarjeta del gestor", async () => {
    h.permisos = { isGroupParent: true, isSuperAdmin: false, tenantId: "tenant-cabeza" };
    h.getNetworkInstance.mockResolvedValue({
      id: "inst-1",
      referenceNumber: "RAD-0001",
      tenantId: "tenant-hija",
      status: "en_proceso",
      createdAt: "2026-12-14T09:00:00-05:00",
    });
    h.searchNetworkInstances.mockResolvedValue({ items: [] });
    render(<TramiteInstanceGate instanceId="inst-1" initialHilo="gestor-plataforma" />);

    await screen.findByTestId("detalle-stub");
    expect(screen.queryByTestId("muro-card-stub")).toBeNull();
    const ultimo = h.detalleProps.at(-1);
    expect(ultimo).toEqual(expect.objectContaining({ consultaMode: true, initialHilo: "gestor-plataforma" }));
  });
});

describe("/tramites/[instanceId] — lectura de ?hilo= (A-23)", () => {
  it("la página pasa el parámetro hilo a la tarjeta del gestor", () => {
    h.hilo = "gestor-organismo";
    render(<TramiteInstancePage />);
    expect(screen.getByTestId("muro-card-stub")).toHaveAttribute("data-hilo", "gestor-organismo");
  });

  it("sin ?hilo= la tarjeta abre su pestaña por defecto (initialHilo vacío)", () => {
    render(<TramiteInstancePage />);
    expect(screen.getByTestId("muro-card-stub")).toHaveAttribute("data-hilo", "");
  });
});
