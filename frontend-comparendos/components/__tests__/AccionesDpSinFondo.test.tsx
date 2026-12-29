import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { AccionesDp } from "@/components/detalle/AccionesDp";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { ToastProvider } from "@/components/Toast";
import { apiFetch } from "@/lib/api";

// DP 2.0 (S4.4): el organismo contestó sin resolver lo pedido. API simulada; datos inventados.
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn() }));

const correo = (sentidoSugerido: string | null) => ({
  id: "m1", remitente: "Organismo", asunto: "Respuesta", recibidoEn: "2026-11-20T15:00:00Z", clasificacion: "RespuestaFondo", sentidoSugerido, metodoAsociacion: null, confianza: null, resumen: null,
  adjuntos: [{ archivoId: "a1", nombre: "respuesta.pdf" }], sinRegistrar: true,
});
let correos: unknown[] = [];
const recargar = vi.fn();
const montar = (respuesta: { sentido: string; origen: string } | null) =>
  render(
    <ToastProvider>
      <AccionesDp
        ctx={
          {
            detalle: {
              id: "c1", activo: true, pagado: false, pago: null, fuentes: [],
              dp: { id: "dp1", radicado: "DP-1", estado: "Enviado", fechaRadicacion: "2026-11-04", respuesta: respuesta && { ...respuesta, respuestaRadicadoOt: null, respuestaFecha: "2026-11-10", respuestaArchivoId: null, respuestaRegistradaEn: null } },
            },
            sesion: { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.dp.responder"], empresa: { capacidades: { derechosPeticion: true } } },
            recargar,
          } as unknown as ContextoDetalle
        }
      />
    </ToastProvider>,
  );
const abrir = () => fireEvent.click(screen.getByRole("button", { name: /Registrar respuesta del organismo/ }));

beforeEach(() => {
  correos = [];
  recargar.mockReset();
  vi.mocked(apiFetch).mockReset().mockImplementation((ruta: string) => Promise.resolve(ruta.endsWith("/correos-organismo") ? { correos, buzonActivo: true } : undefined));
});
afterEach(cleanup);

describe("registrar «Sin respuesta de fondo» desde el detalle", () => {
  it("se elige como los otros dos, dice que se sigue esperando y se envía", async () => {
    montar(null);
    abrir();
    const dialogo = screen.getByRole("dialog");
    expect(within(dialogo).getAllByRole("radio")).toHaveLength(3);
    expect(within(dialogo).queryByText(/sigue esperando/)).toBeNull();
    fireEvent.click(within(dialogo).getByRole("radio", { name: "Sin respuesta de fondo" }));
    expect(within(dialogo).getByText(/el comparendo sigue esperando y podrás registrar la siguiente respuesta/)).toBeInTheDocument();
    fireEvent.change(within(dialogo).getByLabelText("Radicado de la respuesta"), { target: { value: "R-9" } });
    fireEvent.change(dialogo.querySelector('input[type="file"]')!, { target: { files: [new File(["%PDF"], "r.pdf", { type: "application/pdf" })] } });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Registrar respuesta" }));
    await waitFor(() => expect(recargar).toHaveBeenCalled());
    const [ruta, op] = vi.mocked(apiFetch).mock.calls.at(-1)! as unknown as [string, { body: FormData }];
    expect(ruta).toBe("/comparendos/c1/dp/respuesta");
    expect(op.body.get("sentido")).toBe("SinFondo");
    expect(await screen.findByText("Respuesta registrada: el comparendo sigue esperando una de fondo.")).toBeInTheDocument();
  });

  it("después de una sin fondo se registra otra, y el diálogo dice cuál reemplaza", () => {
    montar({ sentido: "SinFondo", origen: "Operador" });
    abrir();
    expect(screen.getByRole("dialog")).toHaveTextContent("Reemplaza a la que no era de fondo.");
    expect(screen.getByRole("dialog")).not.toHaveTextContent("no se puede modificar");
  });

  it("la que resuelve sigue avisando que no se puede modificar", () => {
    montar(null);
    abrir();
    expect(screen.getByRole("dialog")).toHaveTextContent("Una vez registrada no se puede modificar.");
  });

  it("si la lectura del correo la sugiere, llega marcada", async () => {
    correos = [correo("SinFondo")];
    montar(null);
    fireEvent.click(await screen.findByRole("button", { name: /Confirmar y registrar/ }));
    expect(within(screen.getByRole("dialog")).getByRole("radio", { name: "Sin respuesta de fondo" })).toBeChecked();
  });
});
