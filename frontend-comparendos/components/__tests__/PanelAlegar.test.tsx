import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { PanelAlegar } from "@/components/detalle/PanelAlegar";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import type { PreparacionCartas } from "@/lib/cartasDp";
import { carta, renglon } from "@/lib/__tests__/cartas-ejemplo";

const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const ctx = (extra: object = {}) =>
  ({
    detalle: { id: "c1", activo: true, pagado: false, situacion: { ventanaDescuento: "SinDescuento" }, infraccion: { codigo: "C35", descripcion: "No portar el SOAT." }, ...extra },
    recargar: () => {},
    sesion: null,
    soloLectura: false,
  }) as unknown as ContextoDetalle;

const conArgumentos: PreparacionCartas = {
  cartas: [carta("a", { comparendos: [renglon(1, { argumentos: [{ letra: "H", nombre: "Sentencia C-321", razon: "C35 impuesta el 2021-05-04, dentro del periodo." }] })] })],
  fuera: [],
};

describe("PanelAlegar con los argumentos de DP 2.0", () => {
  // Con llaves: un beforeEach que devuelve el mock lo vuelve «hook de limpieza» y vitest lo llama sin argumentos.
  beforeEach(() => {
    apiFetch.mockReset();
  });

  it("muestra los mismos argumentos con que se armaría la carta y deja armarla", async () => {
    apiFetch.mockResolvedValue(conArgumentos);
    const onArmar = vi.fn();
    render(<PanelAlegar ctx={ctx()} onArmar={onArmar} />);
    await screen.findByText("Sentencia C-321");
    expect(apiFetch).toHaveBeenCalledWith("/cartas-dp/preparar", expect.objectContaining({ method: "POST", body: { comparendoIds: ["c1"] } }));
    expect(screen.getByText(/C35 \(No portar el SOAT\) impuesta el 04 de may de 2021/)).toBeInTheDocument();
    expect(screen.getByText("Infracción: C35 — No portar el SOAT.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Armar la carta" }));
    expect(onArmar).toHaveBeenCalled();
  });

  it("si no entra a ninguna carta dice por qué y no ofrece armarla", async () => {
    apiFetch.mockResolvedValue({ cartas: [], fuera: [{ comparendoId: "c1", numero: "1", placa: null, codigo: "SIN_ARGUMENTOS", motivo: "Hoy no aplica ninguno de los argumentos." }] });
    render(<PanelAlegar ctx={ctx()} onArmar={vi.fn()} />);
    await screen.findByText("Hoy no aplica ninguno de los argumentos.");
    expect(screen.queryByRole("button", { name: "Armar la carta" })).toBeNull();
  });

  it("con descuento vigente sugiere esperar, sin quitar la opción", async () => {
    apiFetch.mockResolvedValue(conArgumentos);
    render(<PanelAlegar ctx={ctx({ situacion: { ventanaDescuento: "Descuento25" } })} onArmar={vi.fn()} />);
    await screen.findByText("Esperar: se puede trasladar al conductor con descuento");
    expect(screen.getByRole("button", { name: "Armar la carta" })).toBeInTheDocument();
  });

  it("pagado o inactivo: lo explica sin pedir nada a la API", () => {
    render(<PanelAlegar ctx={ctx({ pagado: true })} />);
    expect(screen.getByText("El comparendo ya está pagado")).toBeInTheDocument();
    expect(apiFetch).not.toHaveBeenCalled();
  });

  it("muestra el error de la API", async () => {
    apiFetch.mockRejectedValue(new Error("No tienes permiso."));
    render(<PanelAlegar ctx={ctx()} />);
    await screen.findByText("No tienes permiso.");
  });
});
