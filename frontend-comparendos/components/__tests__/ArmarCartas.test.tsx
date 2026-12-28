import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ArmarCartas } from "@/components/cartas/ArmarCartas";
import { ApiError } from "@/lib/api";
import type { PreparacionCartas } from "@/lib/cartasDp";
import { P } from "@/lib/nav";
import { carta, renglon } from "@/lib/__tests__/cartas-ejemplo";

const apiFetch = vi.fn();
const apiPostBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiPostBlob: (...a: unknown[]) => apiPostBlob(...a),
}));
let permisos: string[] = [];
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", email: "g@ejemplo.test", esSuperAdmin: false }, permisos, empresa: null }, cargando: false, error: null }),
}));
URL.createObjectURL = () => "blob:carta";
URL.revokeObjectURL = () => {};

const A = carta("a", { comparendos: [renglon(1), renglon(2)] });
const B = carta("b", { canal: "Portal", correosDestino: [], comparendos: [renglon(3)] });
const bloqueo = { codigo: "SIN_TEXTO_APROBADO", mensaje: "No hay un texto aprobado para los derechos de petición." };

let envio: (body: { claveSolicitud: string; claves: string[]; comparendoIds: string[] }) => Promise<unknown>;
function simular(p: Partial<PreparacionCartas>) {
  apiFetch.mockImplementation((ruta: string, o: { body: never }) => {
    if (ruta === "/cartas-dp/preparar") return Promise.resolve({ cartas: [], fuera: [], ...p });
    if (ruta === "/cartas-dp/vista-previa-correo") return Promise.resolve({ asunto: "Derecho de petición", html: "<script>1</script><p>Hola</p>" });
    if (ruta === "/cartas-dp") return envio(o.body);
    throw new Error(`ruta sin simular: ${ruta}`);
  });
}
const pedidos = () => apiFetch.mock.calls.filter(([r]) => r === "/cartas-dp").map(([, o]) => o.body);
const montar = (ids = ["c1", "c2", "c3"], onCerrar = vi.fn()) => {
  render(<ArmarCartas comparendoIds={ids} onCerrar={onCerrar} />);
  return onCerrar;
};
const boton = (name: string | RegExp) => screen.getByRole("button", { name });

describe("ArmarCartas (S4.1)", () => {
  beforeEach(() => {
    permisos = [P.dpGenerar, P.dpEnviar, P.dpEnviarMasivo];
    apiFetch.mockReset();
    apiPostBlob.mockReset().mockResolvedValue(new Blob(["%PDF"]));
    envio = async (b) => ({ cartas: b.claves.map((c, i) => ({ id: `id-${c}`, radicado: `DP-${i + 1}`, estado: "EnPreparacion", total: 1 })), fuera: [] });
  });

  it("muestra cada carta con su canal y quién queda por fuera con su motivo", async () => {
    simular({ cartas: [A, B], fuera: [{ comparendoId: "c9", numero: "999", placa: null, codigo: "COMPARENDO_PAGADO", motivo: "El comparendo está marcado como pagado." }] });
    montar();
    await screen.findByRole("heading", { name: "Movilidad a" });
    expect(screen.getByText("peticiones-a@ejemplo.test")).toBeInTheDocument();
    expect(screen.getByText("Portal del organismo")).toBeInTheDocument();
    expect(screen.getByText("El comparendo está marcado como pagado.")).toBeInTheDocument();
    expect(boton("Enviar 1 y generar 1")).toBeEnabled();
  });

  it("solo viajan los comparendos y las claves de las cartas elegidas", async () => {
    simular({ cartas: [A, B] });
    const onCerrar = montar();
    fireEvent.click(await screen.findByRole("checkbox", { name: "Incluir la carta a Movilidad b" }));
    fireEvent.click(boton("Enviar 1 carta"));
    const dialogo = screen.getByRole("dialog", { name: "¿Enviar 1 carta?" });
    expect(within(dialogo).getByText("peticiones-a@ejemplo.test")).toBeInTheDocument();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Enviar 1 carta" }));
    await screen.findByText("La carta quedó creada");
    expect(pedidos()).toHaveLength(1);
    expect(pedidos()[0]).toMatchObject({ claves: ["a"], comparendoIds: ["c1", "c2"], tipologiaId: null });
    fireEvent.click(boton("Listo"));
    expect(onCerrar).toHaveBeenCalledWith(true);
  });

  it("una carta con bloqueo no se puede elegir ni enviar", async () => {
    simular({ cartas: [A, { ...B, bloqueos: [{ codigo: "SIN_REPRESENTANTE_LEGAL", mensaje: "No hay representante." }] }] });
    montar();
    expect(await screen.findByRole("checkbox", { name: "Incluir la carta a Movilidad b" })).toBeDisabled();
    expect(boton("Enviar 1 carta")).toBeEnabled();
  });

  it("un escrito a mano, sin argumentos, no dice que alega nada ni promete revisar qué alegar", async () => {
    simular({ cartas: [carta("a", { comparendos: [renglon(1, { argumentos: [], valor: null })] })] });
    render(<ArmarCartas comparendoIds={["c1"]} tipologia={{ id: "t1", nombre: "Solicitud de audiencia" }} onCerrar={vi.fn()} />);
    expect(screen.getByText("Revisando el comparendo…")).toBeInTheDocument();
    await screen.findByRole("heading", { name: "Movilidad a" });
    expect(screen.queryByText(/Alega/)).toBeNull();
    expect(screen.queryByText(/\$\s*0/)).toBeNull();
  });

  it("lo que frena a todas se dice una sola vez, con el enlace para resolverlo", async () => {
    simular({ cartas: [{ ...A, bloqueos: [bloqueo] }, { ...B, bloqueos: [bloqueo] }] });
    montar();
    expect(await screen.findAllByText(new RegExp(bloqueo.mensaje))).toHaveLength(1);
    expect(screen.getByRole("link", { name: "Ir al texto de los derechos de petición" })).toHaveAttribute("href", "/configuracion/textos-dp");
    expect(boton("Enviar")).toBeDisabled();
  });

  it("si se corta la red lo explica y el reintento lleva la misma clave", async () => {
    simular({ cartas: [A] });
    const bueno = envio;
    envio = () => Promise.reject(new TypeError("Failed to fetch"));
    montar(["c1", "c2"]);
    fireEvent.click(await screen.findByRole("button", { name: "Enviar 1 carta" }));
    const dialogo = screen.getByRole("dialog", { name: "¿Enviar 1 carta?" });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Enviar 1 carta" }));
    await within(dialogo).findByText(/no se envían dos veces/);
    envio = bueno;
    fireEvent.click(within(dialogo).getByRole("button", { name: "Enviar 1 carta" }));
    await screen.findByText("La carta quedó creada");
    const [uno, dos] = pedidos();
    expect(uno.claveSolicitud).toBeTruthy();
    expect(dos.claveSolicitud).toBe(uno.claveSolicitud);
  });

  it("si las cartas cambiaron (409) ofrece revisar de nuevo", async () => {
    simular({ cartas: [A] });
    envio = () => Promise.reject(new ApiError(409, "Los comparendos de esta carta cambiaron."));
    montar(["c1", "c2"]);
    fireEvent.click(await screen.findByRole("button", { name: "Enviar 1 carta" }));
    const dialogo = screen.getByRole("dialog", { name: "¿Enviar 1 carta?" });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Enviar 1 carta" }));
    fireEvent.click(await within(dialogo).findByRole("button", { name: "Revisar de nuevo" }));
    await waitFor(() => expect(apiFetch.mock.calls.filter(([r]) => r === "/cartas-dp/preparar")).toHaveLength(2));
  });

  it("si el servidor falla al enviar lo dice, no finge que salió y deja volver a intentarlo", async () => {
    simular({ cartas: [A] });
    envio = () => Promise.reject(new ApiError(500, "El servicio de comparendos no respondió."));
    const onCerrar = montar(["c1", "c2"]);
    fireEvent.click(await screen.findByRole("button", { name: "Enviar 1 carta" }));
    const dialogo = screen.getByRole("dialog", { name: "¿Enviar 1 carta?" });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Enviar 1 carta" }));
    await within(dialogo).findByText("El servicio de comparendos no respondió.");
    expect(within(dialogo).getByRole("button", { name: "Enviar 1 carta" })).toBeEnabled();
    expect(screen.queryByText(/quedó creada/)).toBeNull();
    fireEvent.click(within(dialogo).getByRole("button", { name: "Volver" }));
    fireEvent.click(boton("Cancelar"));
    expect(onCerrar).toHaveBeenCalledWith(false);
  });

  it("sin el permiso de envío masivo se revisan varios comparendos, pero no se envían", async () => {
    permisos = [P.dpGenerar, P.dpEnviar];
    simular({ cartas: [A] });
    montar(["c1", "c2"]);
    await screen.findByText(/Tu rol puede revisarlas, pero no enviarlas/);
    expect(screen.queryByRole("button", { name: /^Enviar/ })).toBeNull();
    expect(boton("Ver cómo llegaría")).toBeEnabled();
  });

  it("la vista previa pide el PDF y el correo de esa carta; el correo va aislado", async () => {
    simular({ cartas: [A, B] });
    montar();
    fireEvent.click((await screen.findAllByRole("button", { name: "Ver cómo llegaría" }))[0]);
    const correo = (await screen.findByTitle("Vista previa del correo")) as HTMLIFrameElement;
    expect(correo.getAttribute("sandbox")).toBe("");
    await screen.findByTitle("Vista previa del documento");
    expect(apiPostBlob).toHaveBeenCalledWith("/cartas-dp/vista-previa.pdf", { comparendoIds: ["c1", "c2"], clave: "a", tipologiaId: null }, expect.anything());
    expect(pedidos()).toHaveLength(0);
  });

  it("más de 1.000 comparendos: lo dice y no pide nada", () => {
    simular({});
    montar(Array.from({ length: 1001 }, (_, i) => `c${i}`));
    expect(screen.getByText(/Se pueden armar hasta 1.000 a la vez/)).toBeInTheDocument();
    expect(apiFetch).not.toHaveBeenCalled();
  });
});
