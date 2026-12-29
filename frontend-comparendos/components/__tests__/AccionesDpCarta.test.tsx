import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { AccionesDp } from "@/components/detalle/AccionesDp";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import { ToastProvider } from "@/components/Toast";
import { apiFetch } from "@/lib/api";

// DP 2.0 (S4.4): lo que se hace desde el comparendo y lo que se hace en la ficha de su carta. API simulada; datos inventados.
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn() }));

const TODOS = ["comparendos.dp.responder", "comparendos.dp.enviar", "comparendos.dp.enviar_masivo"];
const arbol = (dp: object, carta: object | null, permisos = TODOS, pagado = false) => (
    <ToastProvider>
      <AccionesDp
        ctx={
          {
            detalle: {
              id: "c1", activo: true, pagado, pago: null, fuentes: [],
              dp: {
                id: "d1", radicado: "DP-1", tipologia: null, estado: "EnvioFallido", fechaRadicacion: "2026-11-04T15:00:00Z", respuesta: null, ...dp,
                carta: carta && { id: "k1", estado: "EnvioFallido", canal: "Correo", total: 12, reintentable: true, limiteVigente: null, argumentos: [], insistencias: 0, ...carta },
              },
            },
            sesion: { usuario: { id: "u1", esSuperAdmin: false }, permisos, empresa: { capacidades: { derechosPeticion: true } } },
            recargar: vi.fn(),
          } as unknown as ContextoDetalle
        }
      />
    </ToastProvider>
);
const montar = (...a: Parameters<typeof arbol>) => render(arbol(...a));
const enlace = () => screen.queryByRole("link");
const reintentarAqui = () => screen.queryByRole("button", { name: "Reintentar envío" });

beforeEach(() => void vi.mocked(apiFetch).mockReset().mockResolvedValue({ correos: [], buzonActivo: true }));
afterEach(cleanup);

describe("el derecho de petición va en una carta", () => {
  it("si falló, se reintenta desde la carta: también la que lleva un solo comparendo", () => {
    montar({}, {});
    expect(enlace()).toHaveTextContent("Reintentar desde la carta");
    expect(enlace()?.getAttribute("href")).toMatch(/^\/cartas\/k1\?volver=/);
    expect(reintentarAqui()).toBeNull();
    cleanup();
    montar({}, { total: 1 }, ["comparendos.dp.enviar"]);
    expect(enlace()).toHaveTextContent("Reintentar desde la carta");
    cleanup();
    montar({ tipologia: { codigo: "DA", nombre: "Audiencia" } }, { total: 2 });
    expect(reintentarAqui()).toBeNull();
  });

  it("si volver a enviarla fallaría igual, lo que queda es descartarla", () => {
    montar({}, { reintentable: false }, ["comparendos.dp.enviar"]);
    expect(enlace()).toHaveTextContent("Descartar la carta y armar otra");
  });

  it("la de portal se radica desde la carta, aunque sea un escrito a mano", () => {
    montar({ estado: "PorRadicar" }, { estado: "PorRadicar", canal: "Portal" });
    expect(enlace()).toHaveTextContent("Radicar la carta");
    cleanup();
    montar({ estado: "PorRadicar", tipologia: { codigo: "DA", nombre: "Audiencia" } }, { estado: "PorRadicar", canal: "Portal", total: 1 });
    expect(enlace()).toHaveTextContent("Radicar la carta");
  });

  it("los de antes, con tipología y su carta de uno, se reintentan aquí", () => {
    montar({ tipologia: { codigo: "DA", nombre: "Audiencia" } }, { total: 1 });
    expect(reintentarAqui()).toBeInTheDocument();
    expect(enlace()).toBeNull();
    cleanup();
    montar({}, null);
    expect(reintentarAqui()).toBeInTheDocument();
  });

  it("con el plazo vencido se insiste desde la carta, también en las de antes", () => {
    vi.useFakeTimers({ now: new Date("2026-12-23T15:00:00Z"), toFake: ["Date"] });
    const enviado = (carta: object, dp: object = {}, permisos?: string[]) => {
      cleanup();
      montar({ estado: "Enviado", ...dp }, { estado: "Enviada", limiteVigente: "2026-12-22", ...carta }, ...(permisos ? [permisos] : []));
      return enlace()?.textContent ?? null;
    };
    const insistir = "Ver la carta vencida";
    expect(enviado({})).toBe(insistir);
    expect(enviado({ total: 1 }, { tipologia: { codigo: "DA", nombre: "Audiencia" } }, ["comparendos.dp.enviar"])).toBe(insistir);
    expect(enviado({}, { respuesta: { sentido: "SinFondo", origen: "Operador" } })).toBe(insistir);
    // El último día todavía es del organismo.
    expect(enviado({ limiteVigente: "2026-12-23" })).toBeNull();
    expect(enviado({ limiteVigente: null })).toBeNull();
    expect(enviado({}, { estado: "Respondido", respuesta: { sentido: "Favorable", origen: "Operador" } })).toBeNull();
    expect(enviado({}, {}, ["comparendos.dp.enviar"])).toBeNull();
    vi.useRealTimers();
  });

  it("por uno pagado no se insiste, aunque su plazo haya vencido", () => {
    const vencida = [{ estado: "Enviado" }, { estado: "Enviada", limiteVigente: "2020-01-01" }] as const;
    montar(...vencida);
    expect(enlace()).toHaveTextContent("Ver la carta vencida");
    cleanup();
    montar(...vencida, TODOS, true);
    expect(enlace()).toBeNull();
    expect(screen.getByRole("button", { name: "Registrar respuesta del organismo" })).toBeInTheDocument();
  });

  it("si ya llegó la respuesta al buzón, se registra antes de insistir", async () => {
    const correo = { id: "m1", remitente: "Organismo", asunto: "Respuesta", recibidoEn: "2026-12-20T15:00:00Z", clasificacion: "RespuestaFondo", metodoAsociacion: "RadicadoDp", confianza: 0.9, sentidoSugerido: null, adjuntos: [{ archivoId: "a1", nombre: "respuesta.pdf" }], cuerpo: "", sinRegistrar: true };
    vi.mocked(apiFetch).mockResolvedValue({ correos: [correo], buzonConectado: true, ultimaLecturaBuzon: null });
    montar({ estado: "Enviado" }, { estado: "Enviada", limiteVigente: "2020-01-01" });
    await screen.findByText(/respuesta\.pdf/);
    expect(screen.queryByRole("link", { name: "Ver la carta vencida" })).toBeNull();
  });

  it("después de registrar un «sin fondo» desde el correo, vuelve a ofrecer la carta vencida y ya no ese correo", async () => {
    const correo = { id: "m1", remitente: "Organismo", asunto: "Respuesta", recibidoEn: "2026-12-20T15:00:00Z", clasificacion: "RespuestaFondo", metodoAsociacion: "RadicadoDp", confianza: 0.9, sentidoSugerido: null, adjuntos: [{ archivoId: "a1", nombre: "respuesta.pdf" }], cuerpo: "" };
    let sinRegistrar = true;
    vi.mocked(apiFetch).mockImplementation(async () => ({ correos: [{ ...correo, sinRegistrar }], buzonConectado: true, ultimaLecturaBuzon: null }));
    const dp = (respuesta: object | null) => arbol({ estado: "Enviado", respuesta }, { estado: "Enviada", limiteVigente: "2020-01-01" });
    const { rerender } = render(dp(null));
    await screen.findByRole("button", { name: /Confirmar y registrar/ });
    sinRegistrar = false;
    rerender(dp({ sentido: "SinFondo", origen: "Operador", respuestaRegistradaEn: "2026-12-21T15:00:00Z", respuestaArchivoId: "a1" }));
    expect(await screen.findByRole("link", { name: "Ver la carta vencida" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Confirmar y registrar/ })).toBeNull();
  });

  it("sin permiso no se ofrece; con varios comparendos reintentar pide el de envío masivo", () => {
    montar({}, {}, ["comparendos.dp.enviar"]);
    expect(enlace()).toBeNull();
    cleanup();
    montar({ estado: "PorRadicar" }, { estado: "PorRadicar" }, []);
    expect(enlace()).toBeNull();
  });
});

describe("registrar la respuesta de un comparendo que va con otros", () => {
  const abrir = () => {
    fireEvent.click(screen.getByRole("button", { name: /Registrar respuesta del organismo/ }));
    return within(screen.getByRole("dialog"));
  };

  it("dice que queda solo en este y lleva a la carta para registrar varios", () => {
    montar({ estado: "Enviado" }, { estado: "Enviada" });
    expect(abrir().getByRole("link", { name: "regístrala desde la carta" })).toHaveAttribute("href", expect.stringMatching(/^\/cartas\/k1/));
    cleanup();
    montar({ estado: "Enviado" }, { estado: "Enviada", total: 1 });
    expect(abrir().queryByRole("link")).toBeNull();
  });

  it("el correo del organismo es de la carta: desde uno de sus comparendos no se quita", async () => {
    vi.mocked(apiFetch).mockResolvedValue({
      buzonConectado: true, ultimaLecturaBuzon: null,
      correos: [{ id: "m1", remitente: "Organismo", asunto: "Respuesta", recibidoEn: "2026-11-20T15:00:00Z", clasificacion: "RespuestaFondo", sentidoSugerido: null, metodoAsociacion: null, confianza: null, cuerpo: "", adjuntos: [] }],
    });
    montar({ estado: "Enviado" }, { estado: "Enviada", total: 1 });
    expect(await screen.findByRole("button", { name: "No es de este comparendo" })).toBeInTheDocument();
    cleanup();
    montar({ estado: "Enviado" }, { estado: "Enviada" });
    await screen.findByTestId("correos-organismo");
    expect(screen.queryByRole("button", { name: "No es de este comparendo" })).toBeNull();
    expect(screen.getByRole("link", { name: "Quitarlo desde la carta" })).toHaveAttribute("href", expect.stringMatching(/^\/cartas\/k1/));
  });

  it("tras insistir acepta una respuesta anterior a la insistencia: se responde desde la carta", () => {
    montar({ estado: "Enviado" }, { estado: "Enviada" });
    expect(abrir().getByLabelText("Fecha de la respuesta")).toHaveAttribute("min", "2026-11-04");
    cleanup();
    montar({ estado: "Enviado" }, { estado: "Enviada", insistencias: 1 });
    expect(abrir().getByLabelText("Fecha de la respuesta")).not.toHaveAttribute("min");
  });
});
