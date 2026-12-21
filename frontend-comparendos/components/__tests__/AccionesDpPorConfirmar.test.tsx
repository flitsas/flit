import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { apiFetch } from "@/lib/api";
import { AccionesDp } from "@/components/detalle/AccionesDp";
import { ToastProvider } from "@/components/Toast";
import type { ContextoDetalle } from "@/components/detalle/extensiones";

// Frente 2 (HU #15034): la respuesta del organismo se puede registrar sobre la automática, nunca sobre la de una persona.
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn(() => Promise.resolve(undefined)) }));

const sesion = {
  usuario: { id: "u1", esSuperAdmin: false },
  permisos: ["comparendos.dp.responder"],
  empresa: { capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: false } },
};
function ctx(respuesta: { sentido: string; origen: string } | null, estado = "Respondido", extra: Record<string, unknown> = {}): ContextoDetalle {
  const r = respuesta ? { ...respuesta, respuestaRadicadoOt: null, respuestaFecha: "2026-11-07", respuestaArchivoId: null, respuestaRegistradaEn: null } : null;
  return {
    detalle: { id: "c1", activo: false, pagado: false, dp: { id: "dp1", radicado: "DA-1", estado, fechaRadicacion: "2026-11-04", respuesta: r, ...extra }, pago: null, fuentes: [] },
    sesion,
    recargar: vi.fn(),
  } as unknown as ContextoDetalle;
}
const montar = (c: ContextoDetalle) => render(<ToastProvider><AccionesDp ctx={c} /></ToastProvider>);
const boton = () => screen.queryByRole("button", { name: /Registrar respuesta del organismo/ });

afterEach(cleanup);

describe("AccionesDp · registrar respuesta sobre la automática", () => {
  it("habilitado con un favorable por confirmar", () => {
    montar(ctx({ sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion" }));
    expect(boton()).toBeEnabled();
  });

  it("habilitado con un favorable automático ya confirmado", () => {
    montar(ctx({ sentido: "Favorable", origen: "AutomaticaDesaparicion" }));
    expect(boton()).toBeInTheDocument();
  });

  it("no aparece si la respuesta la registró una persona", () => {
    montar(ctx({ sentido: "Favorable", origen: "Operador" }));
    expect(boton()).toBeNull();
  });

  it("obedece a la API cuando manda puedeRegistrarRespuesta", () => {
    montar(ctx({ sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion" }, "Respondido", { puedeRegistrarRespuesta: false }));
    expect(boton()).toBeNull();
  });

  it("sin el permiso de responder no aparece", () => {
    const c = ctx({ sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion" });
    (c as unknown as { sesion: typeof sesion }).sesion = { ...sesion, permisos: [] };
    montar(c);
    expect(boton()).toBeNull();
  });

  it("«Confirmar favorable» pide el motivo y lo envía a /dp/confirmar", async () => {
    vi.mocked(apiFetch).mockResolvedValue(undefined);
    const c = ctx({ sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion" });
    montar(c);
    fireEvent.click(screen.getByRole("button", { name: /Confirmar favorable/ }));
    const enviar = screen.getAllByRole("button", { name: "Confirmar favorable" }).at(-1)!;
    expect(enviar).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "  El organismo lo archivó  " } });
    fireEvent.click(enviar);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/dp/confirmar", { method: "POST", body: { motivo: "El organismo lo archivó" } }));
    expect(c.recargar).toHaveBeenCalled();
  });

  it("si /dp/confirmar falla, muestra el error y no recarga", async () => {
    vi.mocked(apiFetch).mockRejectedValue(new Error("El derecho de petición ya no está por confirmar."));
    const c = ctx({ sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion" });
    montar(c);
    fireEvent.click(screen.getByRole("button", { name: /Confirmar favorable/ }));
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "Archivado" } });
    fireEvent.click(screen.getAllByRole("button", { name: "Confirmar favorable" }).at(-1)!);
    expect(await screen.findByText("El derecho de petición ya no está por confirmar.")).toBeInTheDocument();
    expect(c.recargar).not.toHaveBeenCalled();
  });

  it("ya confirmado no ofrece «Confirmar favorable»", () => {
    montar(ctx({ sentido: "Favorable", origen: "AutomaticaDesaparicion" }));
    expect(screen.queryByRole("button", { name: /Confirmar favorable/ })).toBeNull();
  });
});

// HU #15207/#15208: anular la respuesta de una persona o la confirmación del favorable (solo administración).
describe("AccionesDp · anular respuesta o confirmación", () => {
  const admin = { ...sesion, permisos: ["comparendos.dp.responder", "comparendos.dp.anular"] };
  const conSesion = (c: ContextoDetalle, s: unknown, soloLectura = false) => {
    Object.assign(c as unknown as Record<string, unknown>, { sesion: s, soloLectura });
    return c;
  };
  const respuestaPersona = () => ctx({ sentido: "Desfavorable", origen: "Operador" }, "Respondido", { puedeAnularRespuesta: true });
  const confirmado = () => ctx({ sentido: "Favorable", origen: "AutomaticaDesaparicion" }, "Respondido", { puedeAnularConfirmacion: true });
  const anularResp = () => screen.queryByRole("button", { name: "Anular respuesta" });
  const anularConf = () => screen.queryByRole("button", { name: "Anular confirmación" });

  it("con el permiso, el administrador ve «Anular respuesta» aunque no pueda registrar ni confirmar", () => {
    montar(conSesion(respuestaPersona(), admin));
    expect(anularResp()).toBeInTheDocument();
    expect(anularConf()).toBeNull();
  });

  it("con el permiso ve «Anular confirmación» sobre un favorable confirmado", () => {
    montar(conSesion(confirmado(), admin));
    expect(anularConf()).toBeInTheDocument();
    expect(anularResp()).toBeNull();
  });

  it("sin el permiso (gestora) no aparece ninguno", () => {
    montar(respuestaPersona());
    expect(anularResp()).toBeNull();
    cleanup();
    montar(confirmado());
    expect(anularConf()).toBeNull();
  });

  it("el SuperAdmin (solo lectura) no los ve aunque tienePermiso le dé todo", () => {
    const superAdmin = { ...sesion, usuario: { id: "u0", esSuperAdmin: true }, permisos: [] };
    montar(conSesion(respuestaPersona(), superAdmin, true));
    expect(anularResp()).toBeNull();
    cleanup();
    montar(conSesion(confirmado(), superAdmin, true));
    expect(anularConf()).toBeNull();
  });

  it("«Cancelar» cierra el diálogo sin llamar a la API", () => {
    vi.mocked(apiFetch).mockClear().mockResolvedValue(undefined);
    montar(conSesion(respuestaPersona(), admin));
    fireEvent.click(anularResp()!);
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "Algo" } });
    fireEvent.click(screen.getByRole("button", { name: "Cancelar" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(vi.mocked(apiFetch).mock.calls.some(([r]) => String(r).includes("/dp/anular"))).toBe(false);
  });

  it("obedece a la API: sin puedeAnularRespuesta no aparece aunque haya permiso", () => {
    montar(conSesion(ctx({ sentido: "Desfavorable", origen: "Operador" }), admin));
    expect(anularResp()).toBeNull();
  });

  it("sin motivo no envía; con motivo lo manda a /dp/anular-respuesta y recarga", async () => {
    vi.mocked(apiFetch).mockClear().mockResolvedValue(undefined);
    const c = conSesion(respuestaPersona(), admin);
    montar(c);
    fireEvent.click(anularResp()!);
    expect(screen.getByRole("dialog")).toHaveTextContent("¿Anular la respuesta del organismo?");
    expect(screen.getByText("El derecho de petición vuelve a esperar respuesta. Las cifras de ahorro y tasa de éxito se recalculan.")).toBeInTheDocument();
    const enviar = screen.getAllByRole("button", { name: "Anular respuesta" }).at(-1)!;
    expect(enviar).toBeDisabled();
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "   " } });
    expect(enviar).toBeDisabled();
    fireEvent.click(enviar);
    expect(vi.mocked(apiFetch).mock.calls.some(([r]) => String(r).includes("/dp/anular"))).toBe(false);
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "  Comparendo equivocado  " } });
    fireEvent.click(enviar);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/dp/anular-respuesta", { method: "POST", body: { motivo: "Comparendo equivocado" } }));
    expect(c.recargar).toHaveBeenCalled();
  });

  it("«Anular confirmación» envía a /dp/anular-confirmacion con su texto", async () => {
    vi.mocked(apiFetch).mockClear().mockResolvedValue(undefined);
    montar(conSesion(confirmado(), admin));
    fireEvent.click(anularConf()!);
    expect(screen.getByRole("dialog")).toHaveTextContent("¿Anular la confirmación del favorable?");
    expect(screen.getByText(/Vuelve a favorable por confirmar y el contador empieza de cero/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "Se pagó" } });
    fireEvent.click(screen.getAllByRole("button", { name: "Anular confirmación" }).at(-1)!);
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/dp/anular-confirmacion", { method: "POST", body: { motivo: "Se pagó" } }));
  });

  it("si el servidor rechaza, muestra el error, conserva el motivo y no recarga", async () => {
    vi.mocked(apiFetch).mockClear().mockRejectedValue(new Error("No hay una respuesta que anular."));
    const c = conSesion(respuestaPersona(), admin);
    montar(c);
    fireEvent.click(anularResp()!);
    fireEvent.change(screen.getByLabelText("Motivo"), { target: { value: "Error" } });
    fireEvent.click(screen.getAllByRole("button", { name: "Anular respuesta" }).at(-1)!);
    expect(await screen.findByText("No hay una respuesta que anular.")).toBeInTheDocument();
    expect(screen.getByLabelText("Motivo")).toHaveValue("Error");
    expect(c.recargar).not.toHaveBeenCalled();
  });
});
