import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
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
  { id: "m1", remitente: "Alcaldía", asunto: "Respuesta", recibidoEn: "2026-12-08T15:15:00Z", clasificacion: "RespuestaFondo", motivo: null, candidatos: [candidato(1), candidato(2)], adjuntos: [{ archivoId: "a1", nombre: "resp.pdf" }], cuerpo: "Señores FLIT:\nAdjuntamos la respuesta." },
  { id: "m2", remitente: "Secretaría", asunto: "", recibidoEn: "2026-12-07T21:02:00Z", clasificacion: "Otro", motivo: "Sin pistas", candidatos: [], adjuntos: [], cuerpo: null },
];

let respuestaBusqueda: () => unknown;
let listaActual: CorreoSinAsociar[] = lista;
beforeEach(() => {
  esSuperAdmin.valor = true;
  respuestaBusqueda = () => [candidato(7), candidato(1)];
  listaActual = lista;
  apiFetch.mockImplementation(async (ruta: string, op?: { method?: string }) => {
    if (ruta === "/buzon/sin-asociar") return listaActual;
    if (ruta === "/buzon/candidatos") return respuestaBusqueda();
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
    expect(screen.getAllByRole("button", { name: "Asignar" })).toHaveLength(1);
  });

  it("asignar: elige un candidato y lo manda a /buzon/correos/{id}/asignar", async () => {
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Elegir" }));
    const dialogo = await screen.findByRole("dialog");
    const asignar = within(dialogo).getByRole("button", { name: "Asignar" });
    expect(asignar).toBeDisabled();
    fireEvent.click(within(dialogo).getByRole("radio", { name: /DA-2/ }));
    fireEvent.click(asignar);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m1/asignar", { method: "POST", body: { derechoPeticionId: "dp2", aprenderDominio: false } }));
  });

  it("el modal muestra el texto del correo", async () => {
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Elegir" }));
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).getByTestId("cuerpo-correo").textContent).toBe("Señores FLIT:\nAdjuntamos la respuesta.");
  });

  it("sin candidatos: busca con espera (no con menos de 3 caracteres), muestra lo encontrado sin repetir y asigna", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      montar();
      await screen.findByText("Secretaría");
      fireEvent.click(screen.getByRole("button", { name: "Asignar" }));
      const dialogo = await screen.findByRole("dialog");
      const campo = within(dialogo).getByRole("searchbox");
      fireEvent.change(campo, { target: { value: "AB" } });
      await act(async () => vi.advanceTimersByTime(500));
      expect(within(dialogo).getByText("Escribe al menos 3 caracteres.")).toBeInTheDocument();
      expect(apiFetch.mock.calls.some(([r]) => r === "/buzon/candidatos")).toBe(false);
      fireEvent.change(campo, { target: { value: "ABC" } });
      fireEvent.change(campo, { target: { value: " ABC-12 " } });
      await act(async () => vi.advanceTimersByTime(500));
      await within(dialogo).findByText("DA-7");
      const busquedas = apiFetch.mock.calls.filter(([r]) => r === "/buzon/candidatos");
      expect(busquedas).toHaveLength(1);
      expect(busquedas[0][1]).toMatchObject({ query: { buscar: "ABC-12" } });
      fireEvent.click(within(dialogo).getByRole("radio", { name: /DA-7/ }));
      fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
      await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m2/asignar", { method: "POST", body: { derechoPeticionId: "dp7", aprenderDominio: false } }));
    } finally {
      vi.useRealTimers();
    }
  });

  it("con candidatos, lo encontrado que ya es candidato no se repite", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      montar();
      fireEvent.click(await screen.findByRole("button", { name: "Elegir" }));
      const dialogo = await screen.findByRole("dialog");
      fireEvent.change(within(dialogo).getByRole("searchbox"), { target: { value: "ABC" } });
      await act(async () => vi.advanceTimersByTime(500));
      await within(dialogo).findByText("DA-7");
      expect(within(dialogo).getAllByText("DA-1")).toHaveLength(1);
    } finally {
      vi.useRealTimers();
    }
  });

  async function buscarEnSinCandidatos(texto: string) {
    montar();
    await screen.findByText("Secretaría");
    fireEvent.click(screen.getByRole("button", { name: "Asignar" }));
    const dialogo = await screen.findByRole("dialog");
    fireEvent.change(within(dialogo).getByRole("searchbox"), { target: { value: texto } });
    await act(async () => vi.advanceTimersByTime(500));
    return dialogo;
  }

  it("correo sin texto: lo dice y no muestra la caja", async () => {
    montar();
    await screen.findByText("Secretaría");
    fireEvent.click(screen.getByRole("button", { name: "Asignar" }));
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).getByText("El correo no trae texto.")).toBeInTheDocument();
    expect(within(dialogo).queryByTestId("cuerpo-correo")).toBeNull();
  });

  it("búsqueda sin resultados y búsqueda con error se dicen en el modal", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      respuestaBusqueda = () => [];
      let dialogo = await buscarEnSinCandidatos("ZZZ999");
      expect(await within(dialogo).findByText("Ningún derecho de petición enviado coincide con «ZZZ999».")).toBeInTheDocument();
      cleanup();
      respuestaBusqueda = () => {
        throw new Error("Escribe entre 3 y 60 caracteres: placa, número de comparendo o radicado.");
      };
      dialogo = await buscarEnSinCandidatos("XYZ");
      expect(await within(dialogo).findByText("Escribe entre 3 y 60 caracteres: placa, número de comparendo o radicado.")).toBeInTheDocument();
    } finally {
      vi.useRealTimers();
    }
  });

  it("si la búsqueda cambia y lo elegido ya no se ve, «Asignar» se deshabilita", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      const dialogo = await buscarEnSinCandidatos("ABC");
      fireEvent.click(await within(dialogo).findByRole("radio", { name: /DA-7/ }));
      expect(within(dialogo).getByRole("button", { name: "Asignar" })).toBeEnabled();
      respuestaBusqueda = () => [candidato(3)];
      fireEvent.change(within(dialogo).getByRole("searchbox"), { target: { value: "OTRA" } });
      await act(async () => vi.advanceTimersByTime(500));
      await within(dialogo).findByText("DA-3");
      expect(within(dialogo).getByRole("button", { name: "Asignar" })).toBeDisabled();
    } finally {
      vi.useRealTimers();
    }
  });

  const conRemitente = (remitente: string) => [{ ...lista[0], id: "m9", remitente, candidatos: [candidato(1)] }];
  async function asignarConCasilla(remitente: string, marcar: boolean) {
    listaActual = conRemitente(remitente);
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Asignar" }));
    const dialogo = await screen.findByRole("dialog");
    if (marcar) fireEvent.click(within(dialogo).getByRole("checkbox", { name: /Confiar en este dominio/ }));
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    return dialogo;
  }

  it("«Confiar en este dominio» muestra el dominio del remitente, viene apagada y viaja en false", async () => {
    const dialogo = await asignarConCasilla("Movilidad <respuestas@sede.movilidad-ejemplo.com.co>", false);
    expect(within(dialogo).getByRole("checkbox", { name: /Confiar en este dominio/ })).not.toBeChecked();
    expect(within(dialogo).getByText("movilidad-ejemplo.com.co")).toBeInTheDocument();
    expect(within(dialogo).getByText("Los próximos correos de este dominio se asociarán solos a este organismo.")).toBeInTheDocument();
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: false } }));
  });

  it("marcada, viaja en true", async () => {
    await asignarConCasilla("respuestas@movilidad-ejemplo.com.co", true);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: true } }));
  });

  it("dominio oficial (.gov.co): sin casilla, avisa que se aprende siempre; proveedor genérico: no ofrece nada", async () => {
    listaActual = conRemitente("notificaciones@sede.medellin.gov.co");
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Asignar" }));
    let dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).queryByRole("checkbox")).toBeNull();
    expect(within(dialogo).getByText("medellin.gov.co")).toBeInTheDocument();
    expect(within(dialogo).getByText(/es un dominio oficial/)).toBeInTheDocument();
    cleanup();
    listaActual = conRemitente("alguien@gmail.com");
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Asignar" }));
    dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).queryByRole("checkbox")).toBeNull();
    expect(within(dialogo).queryByText(/próximos correos/)).toBeNull();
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
