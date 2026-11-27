// HU #14764 (Feature #14763, Épica #12553) — secciones «Estado de Comparendos» y «Estado de Resoluciones» por NIT.
//
// Uso de ejemplo: NIT con valor 1250000 y 3 comparendos → tarjeta «ALFA S.A.S.», «NIT - 900111222-7», «$ 1.250.000» y 3.
import { describe, it, expect, vi, beforeEach } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";

const mocks = vi.hoisted(() => ({ fetchComparendosMetrics: vi.fn(), listMyApps: vi.fn() }));
vi.mock("@/lib/api/analytics", () => ({ fetchComparendosMetrics: mocks.fetchComparendosMetrics }));
vi.mock("@/lib/api/platform", () => ({ listMyApps: mocks.listMyApps }));

import { EstadoComparendosNit } from "@/components/inicio/EstadoComparendosNit";
import { ApiError } from "@/lib/api/types";

const ALFA = { nitId: "n1", documentType: "NIT", nit: "900111222-7", businessName: "ALFA S.A.S.", comparendosValue: 1250000, comparendosCount: 3, resolutionsValue: 0, resolutionsCount: 0 };
const BETA = { nitId: "n2", documentType: "NIT", nit: "800333444-1", businessName: "BETA LTDA", comparendosValue: 0, comparendosCount: 0, resolutionsValue: 500, resolutionsCount: 1 };

const sinEspacios = (t: string | null | undefined) => (t ?? "").replace(/\s/g, " ");

const APP_COMPARENDOS = { code: "comparendos", name: "Comparendos", icon: "ticket", url: "https://comparendos.flit.test/", current: false };

beforeEach(() => {
  vi.clearAllMocks();
  mocks.listMyApps.mockResolvedValue([APP_COMPARENDOS]);
});

describe("EstadoComparendosNit", () => {
  it("HU14764 AC1 dos NITs: dos secciones con dos tarjetas cada una", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA, BETA] });
    render(<EstadoComparendosNit />);

    const comp = await screen.findByTestId("panel-estado-comparendos");
    const res = screen.getByTestId("panel-estado-resoluciones");
    expect(within(comp).getAllByRole("listitem")).toHaveLength(2);
    expect(within(res).getAllByRole("listitem")).toHaveLength(2);
  });

  it("HU14764 AC2 la tarjeta muestra razón social, «NIT - número», valor en COP sin decimales y total", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const tarjeta = await screen.findByTestId("tarjeta-nit-n1");
    expect(within(tarjeta).getByText("ALFA S.A.S.")).toBeInTheDocument();
    expect(within(tarjeta).getByText("NIT - 900111222-7")).toBeInTheDocument();
    expect(sinEspacios(within(tarjeta).getByText("Valor comparendos:").nextSibling?.textContent)).toBe("$ 1.250.000");
    expect(within(tarjeta).getByText("Total comparendos:").nextSibling).toHaveTextContent("3");
    // La de resoluciones usa sus propias cifras (0 si no hay).
    const tarjetaRes = screen.getByTestId("tarjeta-res-nit-n1");
    expect(within(tarjetaRes).getByText("Total resoluciones:").nextSibling).toHaveTextContent("0");
  });

  it("HU14764 AC3 módulo inactivo: no se renderiza nada, ni títulos", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: false, items: [] });
    const { container } = render(<EstadoComparendosNit />);

    await waitFor(() => expect(mocks.fetchComparendosMetrics).toHaveBeenCalled());
    await waitFor(() => expect(container).toBeEmptyDOMElement());
    expect(screen.queryByText("Estado de Comparendos")).not.toBeInTheDocument();
  });

  it("HU14764 AC4 cargando: muestra el estado de carga sin títulos", async () => {
    mocks.fetchComparendosMetrics.mockReturnValue(new Promise(() => {}));
    render(<EstadoComparendosNit />);

    expect(await screen.findByTestId("ui-loading")).toBeInTheDocument();
    expect(screen.queryByText("Estado de Comparendos")).not.toBeInTheDocument();
  });

  it("HU14764 AC4 error 503: las dos secciones muestran el error y «Reintentar» vuelve a pedir", async () => {
    mocks.fetchComparendosMetrics.mockRejectedValueOnce(new ApiError(503, "Comparendos no disponible"));
    mocks.fetchComparendosMetrics.mockResolvedValueOnce({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const comp = await screen.findByTestId("panel-estado-comparendos");
    expect(within(comp).getByRole("alert")).toHaveTextContent(/Comparendos no está disponible/);
    expect(within(screen.getByTestId("panel-estado-resoluciones")).getByRole("alert")).toBeInTheDocument();

    fireEvent.click(within(comp).getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByTestId("tarjeta-nit-n1")).toBeInTheDocument();
    expect(mocks.fetchComparendosMetrics).toHaveBeenCalledTimes(2);
  });

  it("HU14764 AC4 sin NITs: «No hay información» en cada sección", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [] });
    render(<EstadoComparendosNit />);

    const comp = await screen.findByTestId("panel-estado-comparendos");
    expect(within(comp).getByText("No hay información")).toBeInTheDocument();
    expect(within(screen.getByTestId("panel-estado-resoluciones")).getByText("No hay información")).toBeInTheDocument();
  });

  it("HU14764 AC5 SuperAdmin: pide las métricas de la empresa elegida", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit tenantId="tenant-1" />);

    await screen.findByTestId("panel-estado-comparendos");
    expect(mocks.fetchComparendosMetrics).toHaveBeenCalledWith("tenant-1", expect.anything());
  });
});

describe("EstadoComparendosNit — «Más información» (HU #14765)", () => {
  it("HU14765 AC1 en Comparendos abre la bandeja con ?nit=<nitId>", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const tarjeta = await screen.findByTestId("tarjeta-nit-n1");
    const enlace = await within(tarjeta).findByRole("link", { name: /Más información/ });
    expect(enlace).toHaveAttribute("href", "https://comparendos.flit.test/bandeja?nit=n1");
  });

  it("HU14765 AC2 en Resoluciones abre el listado de resoluciones con ?nit=<nitId>", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const tarjeta = await screen.findByTestId("tarjeta-res-nit-n1");
    const enlace = await within(tarjeta).findByRole("link", { name: /Más información/ });
    expect(enlace).toHaveAttribute("href", "https://comparendos.flit.test/resoluciones?nit=n1");
  });

  it("HU14765 AC1 el SuperAdmin agrega la empresa elegida (?empresa=) al enlace", async () => {
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit tenantId="tenant-1" />);

    const enlace = await within(await screen.findByTestId("tarjeta-nit-n1")).findByRole("link");
    expect(enlace).toHaveAttribute("href", "https://comparendos.flit.test/bandeja?nit=n1&empresa=tenant-1");
  });

  it("HU14765 AC3 con Comparendos «comingSoon» el botón queda deshabilitado con una explicación", async () => {
    mocks.listMyApps.mockResolvedValue([{ ...APP_COMPARENDOS, comingSoon: true }]);
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const tarjeta = await screen.findByTestId("tarjeta-nit-n1");
    const boton = within(tarjeta).getByRole("button", { name: /Más información/ });
    expect(boton).toBeDisabled();
    expect(await within(tarjeta).findByText(/Comparendos aún no está disponible/)).toBeInTheDocument();
    expect(boton).toHaveAccessibleDescription(/aún no está disponible/);
    expect(within(tarjeta).queryByRole("link")).not.toBeInTheDocument();
  });

  it("HU14765 AC3 si me/apps no devuelve Comparendos el botón queda deshabilitado", async () => {
    mocks.listMyApps.mockResolvedValue([{ ...APP_COMPARENDOS, code: "diagnostico" }]);
    mocks.fetchComparendosMetrics.mockResolvedValue({ moduleEnabled: true, items: [ALFA] });
    render(<EstadoComparendosNit />);

    const tarjeta = await screen.findByTestId("tarjeta-res-nit-n1");
    expect(within(tarjeta).getByRole("button", { name: /Más información/ })).toBeDisabled();
    expect(await within(tarjeta).findByText(/aún no está disponible/)).toBeInTheDocument();
  });
});
