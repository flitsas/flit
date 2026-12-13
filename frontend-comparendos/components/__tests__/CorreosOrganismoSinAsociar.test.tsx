import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import Pagina from "@/app/(app)/admin/correos-organismo/page";
import { ToastProvider } from "@/components/Toast";
import type { CorreoSinAsociar } from "@/lib/buzon";

// Épica #14915 (HU #15044): correos del organismo sin asociar, solo SuperAdmin. La API se simula por ruta.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
const esSuperAdmin = { valor: true };
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { esSuperAdmin: esSuperAdmin.valor }, permisos: [], empresa: null }, cargando: false, error: null }),
}));

const candidato = (n: number) => ({ derechoPeticionId: `dp${n}`, comparendoId: `c${n}`, empresa: `Empresa ${n}`, radicadoDp: `DA-${n}`, placa: `ABC12${n}`, numeroComparendo: `0500100000000${n}` });
const lista: CorreoSinAsociar[] = [
  { id: "m1", remitente: "Alcaldía", asunto: "Respuesta", recibidoEn: "2026-12-08T15:15:00Z", clasificacion: "RespuestaFondo", motivo: null, candidatos: [candidato(1), candidato(2)], adjuntos: [{ archivoId: "a1", nombre: "resp.pdf" }] },
  { id: "m2", remitente: "Secretaría", asunto: "", recibidoEn: "2026-12-07T21:02:00Z", clasificacion: "Otro", motivo: "Sin pistas", candidatos: [], adjuntos: [] },
];

beforeEach(() => {
  esSuperAdmin.valor = true;
  apiFetch.mockImplementation(async (ruta: string, op?: { method?: string }) => {
    if (ruta === "/buzon/sin-asociar") return lista;
    if (op?.method === "POST") return undefined;
    throw new Error(`ruta inesperada ${ruta}`);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});
const montar = () => render(<ToastProvider><Pagina /></ToastProvider>);

describe("Correos del organismo sin asociar", () => {
  it("lista los correos con su motivo; con varios candidatos dice cuántos y ofrece «Elegir»", async () => {
    montar();
    expect(await screen.findByText("Coincide con 2 derechos de petición")).toBeInTheDocument();
    expect(screen.getAllByText("Sin pistas").length).toBeGreaterThan(0);
    expect(screen.getByRole("button", { name: "Elegir" })).toBeInTheDocument();
    expect(screen.getByText("Sin candidatos")).toBeInTheDocument();
  });

  it("asignar: elige un candidato y lo manda a /buzon/correos/{id}/asignar", async () => {
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Elegir" }));
    const dialogo = await screen.findByRole("dialog");
    const asignar = within(dialogo).getByRole("button", { name: "Asignar" });
    expect(asignar).toBeDisabled();
    fireEvent.click(within(dialogo).getByRole("radio", { name: /DA-2/ }));
    fireEvent.click(asignar);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m1/asignar", { method: "POST", body: { derechoPeticionId: "dp2" } }));
  });

  it("descartar pide confirmación y lo manda a /buzon/correos/{id}/descartar", async () => {
    montar();
    await screen.findByText("Secretaría");
    fireEvent.click(screen.getAllByRole("button", { name: "Descartar" })[1]);
    const dialogo = await screen.findByRole("dialog");
    fireEvent.click(within(dialogo).getByRole("button", { name: "Descartar" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m2/descartar", { method: "POST" }));
  });

  it("un usuario de empresa no ve la pantalla ni se piden los correos", async () => {
    esSuperAdmin.valor = false;
    montar();
    expect(await screen.findByText("No tienes acceso")).toBeInTheDocument();
    expect(apiFetch).not.toHaveBeenCalled();
  });
});
