import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { AccionesDp } from "@/components/detalle/AccionesDp";
import { ToastProvider } from "@/components/Toast";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { BOTON_PRIMARIO_CLS } from "@/components/ui/estilos";
import type { CorreosOrganismo } from "@/lib/buzon";

// Épica #14915 (HU #15043): la respuesta del organismo por correo en el panel del DP. Nada sale a la red.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const sesion = {
  usuario: { id: "u1", esSuperAdmin: false },
  permisos: ["comparendos.dp.responder"],
  empresa: { capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: false } },
};
const respuestaAuto = { sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion", respuestaRadicadoOt: null, respuestaFecha: "2026-11-07", respuestaArchivoId: null, respuestaRegistradaEn: null };
function ctx(respuesta: unknown = respuestaAuto, estado = "Respondido"): ContextoDetalle {
  return {
    detalle: { id: "c1", activo: false, pagado: false, dp: { id: "dp1", radicado: "DA-1", estado, fechaRadicacion: "2026-11-04", respuesta }, pago: null, fuentes: [] },
    sesion,
    recargar: vi.fn(),
  } as unknown as ContextoDetalle;
}
const conCorreo: CorreosOrganismo = {
  ultimaLecturaBuzon: "2026-12-13T15:20:00Z",
  buzonConectado: true,
  correos: [
    {
      id: "m1",
      remitente: "Sede Electrónica · Organismo",
      asunto: "Respuesta radicado 202510317498",
      recibidoEn: "2026-12-08T15:15:00Z",
      clasificacion: "RespuestaFondo",
      metodoAsociacion: "RadicadoOrganismo",
      confianza: 0.92,
      sentidoSugerido: "Desfavorable",
      adjuntos: [{ archivoId: "a1", nombre: "respuesta-organismo.pdf" }],
      cuerpo: "Cordial saludo.\n\nAdjuntamos la respuesta <b>de fondo</b>.",
      sinRegistrar: true,
    },
  ],
};
let correos: unknown;
beforeEach(() => {
  correos = conCorreo;
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/comparendos/c1/correos-organismo") return correos instanceof Error ? Promise.reject(correos) : Promise.resolve(correos);
    return Promise.resolve(undefined);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});
const montar = (c: ContextoDetalle) => render(<ToastProvider><AccionesDp ctx={c} /></ToastProvider>);

describe("Respuesta del organismo por correo", () => {
  it("muestra el correo asociado: lectura, remitente, tipo, pista, adjunto y sugerencia automática", async () => {
    montar(ctx());
    const bloque = await screen.findByTestId("correos-organismo");
    expect(within(bloque).getByRole("heading", { name: "Respuesta del organismo por correo" })).toBeInTheDocument();
    expect(within(bloque).getByText(/^Última lectura del buzón:/)).toBeInTheDocument();
    expect(within(bloque).getByText("Sede Electrónica · Organismo")).toBeInTheDocument();
    expect(within(bloque).getByText("Respuesta de fondo")).toBeInTheDocument();
    expect(within(bloque).getByText("Radicado del organismo · coincidencia alta")).toBeInTheDocument();
    expect(within(bloque).getByRole("button", { name: "respuesta-organismo.pdf" })).toBeInTheDocument();
    expect(within(bloque).getByText("Sugerencia automática")).toBeInTheDocument();
    expect(bloque.textContent).not.toMatch(/\bIA\b|Graph|Microsoft|OCR/);
  });

  it("«Confirmar y registrar» abre el formulario con el PDF del correo y el sentido marcado, y guarda por respuesta-desde-correo", async () => {
    const c = ctx();
    montar(c);
    fireEvent.click(await screen.findByRole("button", { name: /Confirmar y registrar respuesta/ }));
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).getByText("respuesta-organismo.pdf")).toBeInTheDocument();
    expect(within(dialogo).getByRole("radio", { name: "Desfavorable" })).toBeChecked();
    expect(within(dialogo).getByLabelText("Fecha de la respuesta")).toHaveValue("2026-12-08");
    fireEvent.change(within(dialogo).getByLabelText("Radicado de la respuesta"), { target: { value: " RAD-77 " } });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Registrar respuesta" }));
    await waitFor(() =>
      expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/dp/respuesta-desde-correo", {
        method: "POST",
        body: { correoId: "m1", archivoId: "a1", radicadoOt: "RAD-77", fecha: "2026-12-08", sentido: "Desfavorable" },
      }),
    );
    expect(c.recargar).toHaveBeenCalled();
  });

  it("con un correo confirmable, «Registrar respuesta del organismo» deja de ser la acción principal; sin correo, lo es", async () => {
    montar(ctx());
    await screen.findByRole("button", { name: /Confirmar y registrar respuesta/ });
    await waitFor(() => expect(screen.getByRole("button", { name: /Registrar respuesta del organismo/ }).className).not.toBe(BOTON_PRIMARIO_CLS));
    expect(screen.getByRole("button", { name: /Confirmar y registrar respuesta/ }).className).toBe(BOTON_PRIMARIO_CLS);
    cleanup();
    correos = { ultimaLecturaBuzon: null, buzonConectado: true, correos: [] };
    montar(ctx());
    await screen.findByText(/Todavía no ha llegado ningún correo/);
    expect(screen.getByRole("button", { name: /Registrar respuesta del organismo/ }).className).toBe(BOTON_PRIMARIO_CLS);
  });

  it("«Ver correo» muestra el texto del correo en texto plano, con sus saltos de línea y sin interpretar HTML", async () => {
    montar(ctx());
    fireEvent.click(await screen.findByRole("button", { name: /Ver correo/ }));
    const cuerpo = within(await screen.findByRole("dialog")).getByTestId("cuerpo-correo");
    expect(cuerpo.textContent).toBe("Cordial saludo.\n\nAdjuntamos la respuesta <b>de fondo</b>.");
    expect(cuerpo.querySelector("b")).toBeNull();
    expect(cuerpo.className).toContain("whitespace-pre-wrap");
  });

  const unCorreo = (mas: Partial<CorreosOrganismo["correos"][number]>): CorreosOrganismo => ({ ...conCorreo, correos: [{ ...conCorreo.correos[0], ...mas }] });

  it("respuesta de fondo con PDF pero sin sentido sugerido: ofrece confirmar y el formulario abre con el PDF y el sentido sin marcar", async () => {
    correos = unCorreo({ sentidoSugerido: null });
    montar(ctx());
    expect(await screen.findByText(/Al confirmar se abre el formulario de respuesta con el PDF del correo y, si lo hay, el sentido sugerido/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Confirmar y registrar respuesta/ }));
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).getByText("respuesta-organismo.pdf")).toBeInTheDocument();
    expect(within(dialogo).getByRole("radio", { name: "Favorable" })).not.toBeChecked();
    expect(within(dialogo).getByRole("radio", { name: "Desfavorable" })).not.toBeChecked();
    expect(within(dialogo).queryByText(/viene marcado con la sugerencia/)).toBeNull();
  });

  it("acuse de radicación con PDF: sin botón de confirmar ni la nota", async () => {
    correos = unCorreo({ clasificacion: "AcuseRadicacion", sentidoSugerido: "Favorable", sinRegistrar: false });
    montar(ctx());
    await screen.findByTestId("correos-organismo");
    expect(screen.queryByRole("button", { name: /Confirmar y registrar respuesta/ })).toBeNull();
    expect(screen.queryByText(/Al confirmar se abre el formulario/)).toBeNull();
  });

  it("en estudio con PDF: sin botón de confirmar ni la nota", async () => {
    correos = unCorreo({ clasificacion: "EnEstudio", sentidoSugerido: null, sinRegistrar: false });
    montar(ctx());
    await screen.findByText(/la solicitud está en estudio/);
    expect(screen.queryByRole("button", { name: /Confirmar y registrar respuesta/ })).toBeNull();
    expect(screen.queryByText(/Al confirmar se abre el formulario/)).toBeNull();
  });

  it("el formulario no muestra errores al abrirse; los muestra al intentar guardar, sin enviar", async () => {
    correos = unCorreo({ sentidoSugerido: null });
    montar(ctx());
    fireEvent.click(await screen.findByRole("button", { name: /Confirmar y registrar respuesta/ }));
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).queryByText(/Escribe el radicado/)).toBeNull();
    const llamadas = apiFetch.mock.calls.length;
    fireEvent.click(within(dialogo).getByRole("button", { name: "Registrar respuesta" }));
    expect(await within(dialogo).findByText(/Escribe el radicado de la respuesta del organismo.*Elige el sentido de la respuesta/)).toBeInTheDocument();
    expect(apiFetch.mock.calls.length).toBe(llamadas);
    cleanup();
    montar(ctx());
    fireEvent.click(await screen.findByRole("button", { name: /Confirmar y registrar respuesta/ }));
    const otro = await screen.findByRole("dialog");
    // Salir de un campo no muestra el aviso: movía el diálogo a mitad del clic y el sentido elegido no quedaba marcado.
    fireEvent.blur(within(otro).getByLabelText("Radicado de la respuesta"));
    fireEvent.blur(within(otro).getByLabelText("Fecha de la respuesta"));
    expect(within(otro).queryByText(/Escribe el radicado/)).toBeNull();
  });

  it("«No es de este comparendo» pide confirmación y desasocia", async () => {
    montar(ctx());
    fireEvent.click(await screen.findByRole("button", { name: "No es de este comparendo" }));
    const dialogo = await screen.findByRole("dialog");
    fireEvent.click(within(dialogo).getByRole("button", { name: "No es de este comparendo" }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/correos-organismo/m1/desasociar", { method: "POST" }));
  });

  it("con la respuesta registrada por una persona se ve el correo, pero no se ofrece confirmarlo", async () => {
    montar(ctx({ ...respuestaAuto, sentido: "Favorable", origen: "Usuario" }));
    await screen.findByTestId("correos-organismo");
    expect(screen.queryByRole("button", { name: /Confirmar y registrar respuesta/ })).toBeNull();
  });

  it("sin el permiso de responder se ve el correo, pero no se ofrece confirmarlo ni desasociarlo", async () => {
    const c = ctx();
    (c as unknown as { sesion: typeof sesion }).sesion = { ...sesion, permisos: [] };
    montar(c);
    const bloque = await screen.findByTestId("correos-organismo");
    expect(within(bloque).getByRole("button", { name: /Ver correo/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Confirmar y registrar respuesta/ })).toBeNull();
    expect(screen.queryByRole("button", { name: "No es de este comparendo" })).toBeNull();
  });

  it("si los correos no se pudieron leer, el bloque no aparece y el resto del panel sigue", async () => {
    correos = new Error("El servicio no respondió.");
    montar(ctx());
    expect(await screen.findByRole("button", { name: /Registrar respuesta del organismo/ })).toBeInTheDocument();
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith("/comparendos/c1/correos-organismo", expect.anything()));
    expect(screen.queryByTestId("correos-organismo")).toBeNull();
  });

  it("buzón conectado sin correos: lo dice; sin conexión y sin correos: no muestra nada", async () => {
    correos = { ultimaLecturaBuzon: null, buzonConectado: true, correos: [] };
    montar(ctx());
    expect(await screen.findByText(/Todavía no ha llegado ningún correo del organismo/)).toBeInTheDocument();
    cleanup();
    correos = { ultimaLecturaBuzon: null, buzonConectado: false, correos: [] };
    montar(ctx());
    await waitFor(() => expect(apiFetch).toHaveBeenCalledTimes(2));
    expect(screen.queryByTestId("correos-organismo")).toBeNull();
  });
});
