import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import Pagina from "@/app/(app)/admin/correos-organismo/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { CorreoSinAsociar } from "@/lib/buzon";

// Épica #14915 (HU #15044): correos del organismo sin asociar, solo SuperAdmin. La API se simula por ruta.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
const esSuperAdmin = { valor: true };
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { esSuperAdmin: esSuperAdmin.valor }, permisos: [], empresa: null }, cargando: false, error: null }),
}));

const candidato = (n: number) => ({ derechoPeticionId: `dp${n}`, comparendoId: `c${n}`, empresa: `Empresa ${n}`, radicadoDp: `DA-${n}`, placa: `ABC12${n}`, numeroComparendo: `0500100000000${n}`, comparendos: n === 2 ? 12 : 1 });
const lista: CorreoSinAsociar[] = [
  { id: "m1", remitente: "Alcaldía", asunto: "Respuesta", recibidoEn: "2026-12-08T15:15:00Z", clasificacion: "RespuestaFondo", motivo: null, candidatos: [candidato(1), candidato(2)], adjuntos: [{ archivoId: "a1", nombre: "resp.pdf" }], cuerpo: "Señores FLIT:\nAdjuntamos la respuesta.", remitenteVerificado: true, dominioRemitente: null, aprendizajeDominio: "no", rebote: false },
  { id: "m2", remitente: "Secretaría", asunto: "", recibidoEn: "2026-12-07T21:02:00Z", clasificacion: "Otro", motivo: "Sin pistas", candidatos: [], adjuntos: [], cuerpo: null, remitenteVerificado: true, dominioRemitente: null, aprendizajeDominio: "no", rebote: false },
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

  it("un aviso de no entrega no se presenta como entrega; los demás del servidor de correo, tampoco", async () => {
    listaActual = [{ ...lista[1], clasificacion: "AcuseEntrega", rebote: true }, { ...lista[1], id: "m3", clasificacion: "AcuseEntrega" }];
    montar();
    expect((await screen.findAllByText("Aviso de no entrega")).length).toBeGreaterThan(0);
    expect(screen.getAllByText("Aviso del servidor de correo").length).toBeGreaterThan(0);
    expect(screen.queryByText(/Acuse de entrega/)).toBeNull();
  });

  it("asignar: elige un candidato y lo manda a /buzon/correos/{id}/asignar", async () => {
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Elegir" }));
    const dialogo = await screen.findByRole("dialog");
    const asignar = within(dialogo).getByRole("button", { name: "Asignar" });
    expect(asignar).toBeDisabled();
    // El segundo es una carta de 12: se asigna la carta entera, no solo el comparendo que se nombra.
    expect(within(dialogo).getByRole("radio", { name: /DA-1/ }).closest("label")).toHaveTextContent(/05001000000001$/);
    expect(within(dialogo).getByRole("radio", { name: /DA-2/ }).closest("label")).toHaveTextContent("05001000000002 y 11 más en la misma carta");
    fireEvent.click(within(dialogo).getByRole("radio", { name: /DA-2/ }));
    fireEvent.click(asignar);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m1/asignar", { method: "POST", body: { derechoPeticionId: "dp2", aprenderDominio: false } }));
  });

  it("un adjunto de nombre largo se corta con «…» y se lee completo al pasar el mouse", async () => {
    montar();
    const boton = await screen.findByRole("button", { name: "resp.pdf" });
    expect(boton.getAttribute("title")).toBe("resp.pdf");
    expect(boton.className).toContain("truncate");
    expect(boton.className).not.toContain("break-all");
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

  const con = (mas: Partial<CorreoSinAsociar>): CorreoSinAsociar[] => [{ ...lista[0], id: "m9", candidatos: [candidato(1)], ...mas }];
  async function abrirAsignar(mas: Partial<CorreoSinAsociar>) {
    listaActual = con(mas);
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Asignar" }));
    return screen.findByRole("dialog");
  }
  const opcional = { remitenteVerificado: true, dominioRemitente: "movilidad-ejemplo.com.co", aprendizajeDominio: "opcional" as const };

  it("«opcional»: casilla apagada con el dominio y la ayuda; apagada viaja en false", async () => {
    const dialogo = await abrirAsignar(opcional);
    expect(within(dialogo).getByRole("checkbox", { name: /Confiar en este dominio/ })).not.toBeChecked();
    expect(within(dialogo).getByText("movilidad-ejemplo.com.co")).toBeInTheDocument();
    expect(within(dialogo).getByText("Los próximos correos de este dominio se asociarán solos a este organismo.")).toBeInTheDocument();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: false } }));
  });

  it("«opcional» marcada viaja en true", async () => {
    const dialogo = await abrirAsignar(opcional);
    fireEvent.click(within(dialogo).getByRole("checkbox", { name: /Confiar en este dominio/ }));
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: true } }));
  });

  it("un rebote se puede confirmar al asignarlo; sin marcar viaja en false", async () => {
    const dialogo = await abrirAsignar({ rebote: true });
    expect(within(dialogo).getByRole("checkbox", { name: /El correo sí rebotó: la carta no le llegó al organismo/ })).not.toBeChecked();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: false, confirmaRebote: false } }));
  });

  it("si confirmarlo no cambia el envío, dice por qué y deja asignarlo sin confirmar", async () => {
    const dialogo = await abrirAsignar({ rebote: true });
    const motivo = "El organismo ya le dio radicado a este envío, así que sí lo recibió. Asigna el correo sin confirmar el rebote.";
    const normal = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (ruta: string, op?: { method?: string; body?: { confirmaRebote?: boolean } }) => {
      if (op?.body?.confirmaRebote) throw new ApiError(409, motivo, "REBOTE_SIN_EFECTO");
      return normal(ruta, op);
    });
    const casilla = within(dialogo).getByRole("checkbox", { name: /El correo sí rebotó/ });
    fireEvent.click(casilla);
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    expect(await within(dialogo).findByText(motivo)).toBeInTheDocument();
    fireEvent.click(casilla);
    expect(within(dialogo).queryByText(motivo)).toBeNull();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("si el correo no es un rebote no se pregunta", async () => {
    const dialogo = await abrirAsignar({});
    expect(within(dialogo).queryByText(/El correo sí rebotó/)).toBeNull();
  });

  it("«automatico»: sin casilla, aviso de dominio oficial y viaja en false", async () => {
    const dialogo = await abrirAsignar({ remitenteVerificado: true, dominioRemitente: "medellin.gov.co", aprendizajeDominio: "automatico" });
    expect(within(dialogo).queryByRole("checkbox")).toBeNull();
    expect(within(dialogo).getByText("medellin.gov.co")).toBeInTheDocument();
    expect(within(dialogo).getByText(/es un dominio oficial/)).toBeInTheDocument();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Asignar" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/buzon/correos/m9/asignar", { method: "POST", body: { derechoPeticionId: "dp1", aprenderDominio: false } }));
  });

  it("«no» sin verificar: solo la línea de remitente sin verificar, aunque sea .gov.co", async () => {
    const dialogo = await abrirAsignar({ remitenteVerificado: false, dominioRemitente: "medellin.gov.co", aprendizajeDominio: "no" });
    expect(within(dialogo).queryByRole("checkbox")).toBeNull();
    expect(within(dialogo).queryByText(/es un dominio oficial/)).toBeNull();
    expect(within(dialogo).getByText("No se pudo verificar el remitente: este correo se asigna, pero su dominio no se aprende.")).toBeInTheDocument();
  });

  it("«no» y verificado (por ejemplo un proveedor genérico): ni casilla ni aviso", async () => {
    const dialogo = await abrirAsignar({ remitenteVerificado: true, dominioRemitente: "gmail.com", aprendizajeDominio: "no" });
    expect(within(dialogo).queryByRole("checkbox")).toBeNull();
    expect(within(dialogo).queryByText(/próximos correos|No se pudo verificar/)).toBeNull();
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
