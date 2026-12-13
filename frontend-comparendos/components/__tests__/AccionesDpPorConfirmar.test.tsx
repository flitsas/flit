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
    montar(ctx({ sentido: "Favorable", origen: "Usuario" }));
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
