// Tiempo para anular un cobro de caja (0..max, 15 por defecto) en una franja propia bajo las tarjetas de Cobro → Medios de pago.
import { describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ApiError } from "@/lib/api/types";
import type { CajaAnulacion, CobroApi, CobroPortal } from "@/lib/api/admin-ot-portal-cobro";
import { OtCobroMediosSection } from "../OtCobroMediosSection";
import { CAJA_ANULACION_AYUDA, CAJA_ANULACION_CERO } from "../CajaAnulacionCampo";

function datos(ca?: CajaAnulacion): CobroPortal {
  const medio = (method: "PASARELA" | "PIN") => ({
    method,
    ofrecido: true,
    conceptos: [
      { charge: "TRAMITE" as const, enabled: true, montoCop: 245000, editable: true },
      { charge: "GESTION" as const, enabled: true, montoCop: 30000, editable: false },
    ],
  });
  return {
    medios: [
      { method: "PASARELA", enabled: true },
      { method: "PIN", enabled: true },
    ],
    tipos: [{ tipoTramiteId: "t1", nombre: "Traspaso", medios: [medio("PASARELA"), medio("PIN")] }],
    cajaAnulacion: ca,
  };
}

const POR_DEFECTO: CajaAnulacion = { minutos: 15, porDefecto: true, maxMinutos: 60 };

function api(inicial: CobroPortal, extra?: Partial<CobroApi>): CobroApi {
  return {
    obtener: vi.fn().mockResolvedValue(inicial),
    guardarMedio: vi.fn().mockResolvedValue({}),
    guardarSwitch: vi.fn().mockResolvedValue({}),
    guardarCajaAnulacion: vi.fn().mockResolvedValue({ minutos: 10, porDefecto: false, maxMinutos: 60 }),
    historialCajaAnulacion: vi.fn().mockResolvedValue([]),
    ...extra,
  };
}

function montar(a: CobroApi) {
  render(
    <ToastProvider>
      <OtCobroMediosSection api={a} onIrAPrecios={vi.fn()} />
    </ToastProvider>,
  );
}

const campo = () => screen.findByLabelText(/^Tiempo para anular/);

describe("Tiempo para anular un cobro de caja", () => {
  it("vive en una franja propia, fuera de las tarjetas de medios, con ayuda corta", async () => {
    montar(api(datos(POR_DEFECTO)));
    const input = await campo();
    const franja = screen.getByTestId("caja-anulacion");
    expect(franja).toContainElement(input);
    expect(within(franja).getByText("Anulación de cobros en caja")).toBeInTheDocument();
    const switchPin = screen.getByRole("switch", { name: /^PIN en caja$/ });
    expect(franja).not.toContainElement(switchPin);
    expect(within(franja).getByText(CAJA_ANULACION_AYUDA)).toBeInTheDocument();
  });

  it("Guardar está deshabilitado sin cambios y se habilita al cambiar el valor", async () => {
    montar(api(datos(POR_DEFECTO)));
    const input = await campo();
    const guardar = screen.getByRole("button", { name: "Guardar tiempo para anular" });
    expect(guardar).toBeDisabled();
    await userEvent.clear(input);
    await userEvent.type(input, "20");
    expect(guardar).toBeEnabled();
    await userEvent.clear(input);
    await userEvent.type(input, "15");
    expect(guardar).toBeDisabled();
  });

  it("con «PIN en caja» apagado la franja se ve deshabilitada y explica por qué", async () => {
    const d = datos(POR_DEFECTO);
    d.medios = [
      { method: "PASARELA", enabled: true },
      { method: "PIN", enabled: false },
    ];
    montar(api(d));
    const input = await campo();
    expect(input).toBeDisabled();
    expect(screen.getByRole("button", { name: "Guardar tiempo para anular" })).toBeDisabled();
    expect(screen.getByText(/Activa PIN en caja para usarlo./)).toBeInTheDocument();
  });

  it("muestra el valor actual, la ayuda y «Valor por defecto»", async () => {
    montar(api(datos(POR_DEFECTO)));
    expect(await campo()).toHaveValue(15);
    expect(screen.getByText(CAJA_ANULACION_AYUDA, { exact: false })).toBeInTheDocument();
    expect(screen.getByText(/Valor por defecto/)).toBeInTheDocument();
  });

  it("no muestra «Valor por defecto» cuando el organismo ya lo cambió", async () => {
    montar(api(datos({ minutos: 20, porDefecto: false, maxMinutos: 60 })));
    expect(await campo()).toHaveValue(20);
    expect(screen.queryByText(/Valor por defecto/)).not.toBeInTheDocument();
  });

  it("guarda el valor nuevo y lo refleja", async () => {
    const a = api(datos(POR_DEFECTO));
    montar(a);
    const input = await campo();
    await userEvent.clear(input);
    await userEvent.type(input, "10");
    await userEvent.click(screen.getByRole("button", { name: "Guardar tiempo para anular" }));
    await waitFor(() => expect(a.guardarCajaAnulacion).toHaveBeenCalledWith(10));
    await waitFor(() => expect(screen.queryByText(/Valor por defecto/)).not.toBeInTheDocument());
    expect(input).toHaveValue(10);
  });

  it.each(["61", "-1", "2.5", ""])("rechaza %j sin llamar al servidor", async (valor) => {
    const a = api(datos(POR_DEFECTO));
    montar(a);
    const input = await campo();
    await userEvent.clear(input);
    if (valor) await userEvent.type(input, valor);
    await userEvent.click(screen.getByRole("button", { name: "Guardar tiempo para anular" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("entre 0 y 60");
    expect(a.guardarCajaAnulacion).not.toHaveBeenCalled();
  });

  it("con 0 avisa que el trámite se envía al cobrar y el cobro no se anula", async () => {
    montar(api(datos(POR_DEFECTO)));
    const input = await campo();
    expect(screen.queryByText(CAJA_ANULACION_CERO)).not.toBeInTheDocument();
    await userEvent.clear(input);
    await userEvent.type(input, "0");
    expect(screen.getByText(CAJA_ANULACION_CERO)).toBeInTheDocument();
  });

  it("muestra el mensaje del servidor ante el 400 ventana_anulacion_invalida", async () => {
    const a = api(datos(POR_DEFECTO), {
      guardarCajaAnulacion: vi.fn().mockRejectedValue(
        new ApiError(400, "x", { code: "ventana_anulacion_invalida", message: "El máximo permitido es 45 minutos." }),
      ),
    });
    montar(a);
    const input = await campo();
    await userEvent.clear(input);
    await userEvent.type(input, "50");
    await userEvent.click(screen.getByRole("button", { name: "Guardar tiempo para anular" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("El máximo permitido es 45 minutos.");
  });

  it("«Ver historial» abre un modal con la tabla de cambios", async () => {
    const a = api(datos(POR_DEFECTO), {
      historialCajaAnulacion: vi.fn().mockResolvedValue([
        { minutosAntes: 15, minutosDespues: 10, actorNombre: "Luis Admin", cambiadoEn: "2026-11-10T15:30:00Z" },
      ]),
    });
    montar(a);
    await campo();
    await userEvent.click(screen.getByRole("button", { name: /Ver historial/ }));
    const dlg = await screen.findByRole("dialog");
    expect(await within(dlg).findByText("Luis Admin")).toBeInTheDocument();
    expect(within(dlg).getByText("10/11/2026 10:30")).toBeInTheDocument();
    expect(within(dlg).getByLabelText(/Filas por página/i)).toBeInTheDocument();
  });

  it("historial vacío y con error", async () => {
    const a = api(datos(POR_DEFECTO), { historialCajaAnulacion: vi.fn().mockRejectedValue(new Error("x")) });
    montar(a);
    await campo();
    await userEvent.click(screen.getByRole("button", { name: /Ver historial/ }));
    expect(await screen.findByText("No se pudo cargar el historial.")).toBeInTheDocument();
  });

  it("sin los métodos de anulación (cajero, web de persona) el campo no se ofrece", async () => {
    const a = api(datos(POR_DEFECTO), { guardarCajaAnulacion: undefined, historialCajaAnulacion: undefined });
    montar(a);
    await screen.findByRole("switch", { name: /^PIN en caja$/ });
    expect(screen.queryByLabelText(/^Tiempo para anular/)).not.toBeInTheDocument();
  });

  it("si el servidor no manda cajaAnulacion tampoco se ofrece", async () => {
    montar(api(datos(undefined)));
    await screen.findByRole("switch", { name: /^PIN en caja$/ });
    expect(screen.queryByLabelText(/^Tiempo para anular/)).not.toBeInTheDocument();
  });
});

describe("Historial del tiempo para anular — PDF (Feature B)", () => {
  it("con el historial cargado ofrece el botón junto a «Cerrar» y descarga con el ámbito de la API", async () => {
    const historialCajaAnulacionPdf = vi.fn().mockResolvedValue({ blob: new Blob(["%PDF"]), filename: "historial-anulacion-caja.pdf" });
    montar(api(datos(POR_DEFECTO), { historialCajaAnulacionPdf }));
    await campo();
    await userEvent.click(screen.getByRole("button", { name: /Ver historial/ }));
    const dlg = await screen.findByRole("dialog");
    await userEvent.click(await within(dlg).findByRole("button", { name: /descargar pdf/i }));
    expect(await within(dlg).findByText("Descarga iniciada: historial-anulacion-caja.pdf")).toBeInTheDocument();
    expect(historialCajaAnulacionPdf).toHaveBeenCalledTimes(1);
    expect(within(dlg).getAllByRole("button", { name: "Cerrar" }).length).toBeGreaterThan(0);
  });

  it("sin el método en la API (Plataforma) no hay botón", async () => {
    montar(api(datos(POR_DEFECTO)));
    await campo();
    await userEvent.click(screen.getByRole("button", { name: /Ver historial/ }));
    const dlg = await screen.findByRole("dialog");
    await within(dlg).findByText(/Aún no se ha cambiado este tiempo/);
    expect(within(dlg).queryByRole("button", { name: /descargar pdf/i })).toBeNull();
  });
});

