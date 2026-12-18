// HU #14950 (Feature #14942) — «Observaciones del FUR» en el detalle del trámite entregado.
import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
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
  putFurObservaciones: vi.fn(),
}));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: mocks,
  setActiveTramitesTenant: vi.fn(),
  DEV_TENANT_ID: "tenant-dev",
  DEV_USER_ID: "user-dev",
}));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramiteDetalleModal } from "@/components/operacion/TramiteDetalleModal";
import { mapEventsToTimelineNodes } from "@/components/operacion/detalle/timeline-mappers";

const mkItem = (modalidad: string, estado = "entregado") =>
  ({
    id: "inst-1",
    referenceNumber: "FT1-1",
    modalidad,
    estado,
    placa: "AAA111",
    tenantId: "t-1",
    pasoActual: 2,
    totalPasos: 6,
    createdAt: "2026-06-18T00:00:00Z",
    fuente: "dashboard",
  }) as unknown as InstanceSummary;

const mkDetalle = (status = "entregado", obs?: string) => ({
  id: "inst-1",
  referenceNumber: "FT1-1",
  status,
  procedureTypeId: "pt",
  tenantId: "t-1",
  createdAt: "2026-06-18T00:00:00Z",
  statusHistory: [],
  actors: [],
  events: [],
  fieldValues:
    obs === undefined ? [] : [{ fieldKey: "fur_observations", valueText: obs, source: "manual" }],
});

const abrir = (item: InstanceSummary, props: Record<string, unknown> = {}) =>
  render(
    <TramiteDetalleModal
      open
      instanceId="inst-1"
      tenantId="t-9"
      item={item}
      onClose={() => undefined}
      {...props}
    />,
  );

beforeEach(() => {
  vi.clearAllMocks();
  mocks.getInstance.mockResolvedValue(mkDetalle());
  mocks.getAttachments.mockResolvedValue([]);
  mocks.getNetworkAttachments.mockResolvedValue([]);
  mocks.getChecklist.mockResolvedValue({ items: [] });
  mocks.getActors.mockResolvedValue([]);
  mocks.getPrenda.mockResolvedValue([]);
  mocks.listBiometricExpediente.mockResolvedValue({
    validations: [],
    firmaBaulPartes: [],
    firmaBaulActores: [],
  });
  mocks.getStatusHistory.mockResolvedValue({
    items: [],
    total: 0,
    page: 1,
    pageSize: 20,
    modificaciones: [],
    modificacionesTotal: 0,
  });
});

describe("Observaciones del FUR en Entregado", () => {
  it.each(["MATRICULAS", "TRASPASO", "OTROS"])(
    "muestra la casilla editable en %s entregado",
    async (modalidad) => {
      abrir(mkItem(modalidad));
      expect(await screen.findByLabelText("Observaciones del FUR")).toBeEnabled();
      expect(screen.getByText("0 / 2.000")).toBeInTheDocument();
      expect(
        screen.getByText("Se imprime en el recuadro de observaciones del FUR. Puede quedar vacía."),
      ).toBeInTheDocument();
      expect(
        screen.getByText(/el FUR se genera de nuevo con esta observación/),
      ).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Guardar observación" })).toBeDisabled();
      expect(screen.getByRole("button", { name: "Cancelar" })).toBeInTheDocument();
    },
  );

  it("no se edita en otros estados", async () => {
    mocks.getInstance.mockResolvedValue(mkDetalle("preparado", "Algo"));
    abrir(mkItem("MATRICULAS", "preparado"));
    expect(await screen.findByTestId("fur-observaciones-lectura")).toHaveTextContent("Algo");
    expect(screen.queryByLabelText("Observaciones del FUR")).toBeNull();
  });

  it("al reabrir lee el valor guardado", async () => {
    mocks.getInstance.mockResolvedValue(mkDetalle("entregado", "Entrega con retraso"));
    abrir(mkItem("MATRICULAS"));
    expect(await screen.findByLabelText("Observaciones del FUR")).toHaveValue(
      "Entrega con retraso",
    );
    expect(screen.getByText("19 / 2.000")).toBeInTheDocument();
  });

  it("guarda, refresca el detalle y confirma", async () => {
    mocks.putFurObservaciones.mockResolvedValue({
      observacion: "Nueva",
      cambio: true,
      furRegenerado: true,
    });
    abrir(mkItem("MATRICULAS"));
    await userEvent.type(await screen.findByLabelText("Observaciones del FUR"), "Nueva");
    await userEvent.click(screen.getByRole("button", { name: "Guardar observación" }));
    expect(mocks.putFurObservaciones).toHaveBeenCalledWith("inst-1", "Nueva", "t-9");
    expect(await screen.findByText("Observación guardada.")).toBeInTheDocument();
    await waitFor(() => expect(mocks.getInstance).toHaveBeenCalledTimes(2));
  });

  it("si el FUR no se regeneró avisa y conserva el texto", async () => {
    mocks.putFurObservaciones.mockResolvedValue({
      observacion: "Nueva",
      cambio: true,
      furRegenerado: false,
      errorRegeneracion: "x",
    });
    abrir(mkItem("MATRICULAS"));
    await userEvent.type(await screen.findByLabelText("Observaciones del FUR"), "Nueva");
    await userEvent.click(screen.getByRole("button", { name: "Guardar observación" }));
    expect(
      await screen.findByText(
        "La observación se guardó, pero el FUR no se pudo regenerar. Intente de nuevo.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByLabelText("Observaciones del FUR")).toHaveValue("Nueva");
  });

  it("ante un error muestra mensaje, conserva lo escrito y permite reintentar", async () => {
    mocks.putFurObservaciones
      .mockRejectedValueOnce(Object.assign(new Error("boom"), { status: 500 }))
      .mockResolvedValueOnce({ observacion: "Texto", cambio: true, furRegenerado: true });
    abrir(mkItem("TRASPASO"));
    await userEvent.type(await screen.findByLabelText("Observaciones del FUR"), "Texto");
    await userEvent.click(screen.getByRole("button", { name: "Guardar observación" }));
    expect(
      await screen.findByText("No se pudo guardar la observación. Intente de nuevo."),
    ).toBeInTheDocument();
    expect(screen.getByLabelText("Observaciones del FUR")).toHaveValue("Texto");
    await userEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Observación guardada.")).toBeInTheDocument();
    expect(mocks.putFurObservaciones).toHaveBeenCalledTimes(2);
  });

  it("en modo consulta no es editable", async () => {
    mocks.getNetworkInstance.mockResolvedValue(mkDetalle("entregado", "Visible"));
    abrir(mkItem("MATRICULAS"), { consultaMode: true, readOnly: true });
    expect(await screen.findByTestId("fur-observaciones-lectura")).toHaveTextContent("Visible");
    expect(screen.queryByRole("button", { name: "Guardar observación" })).toBeNull();
  });
});

describe("Tracking — observacion_fur_actualizada", () => {
  it("se pinta como «Observación del FUR actualizada» con autor y fecha", () => {
    const [nodo] = mapEventsToTimelineNodes([
      {
        tipo: "observacion_fur_actualizada",
        createdAt: "2026-12-10T15:30:00Z",
        createdByName: "Laura Restrepo",
        createdByEmail: "laura@x.co",
        createdByCompania: "Empresa",
        estadoAlMomento: "entregado",
        observacion: "Entregado en sede",
      },
    ]);
    expect(nodo.label).toBe("Observación del FUR actualizada");
    expect(nodo.info.rol).toBe("Actualizada por Laura Restrepo");
    expect(nodo.info.fecha).toBe("10/12/2026 10:30");
    expect(nodo.info.extra).toContain("Observación: Entregado en sede");
  });
});
