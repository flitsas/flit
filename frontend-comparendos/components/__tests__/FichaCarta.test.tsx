import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Carta from "@/app/(app)/cartas/[id]/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { CartaDetalle } from "@/lib/cartasDp";
import { detalle, insistencia, renglonCarta } from "@/lib/__tests__/cartas-ejemplo";

// DP 2.0 (S4.2): la ficha de la carta. La API está simulada.
let qs = "";
let superAdmin = false;
let permisos: string[] = [];
const push = vi.fn();
const router = { push };
vi.mock("next/navigation", () => ({ useParams: () => ({ id: "k1" }), useSearchParams: () => new URLSearchParams(qs), useRouter: () => router }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: ["comparendos.bandeja.ver", ...permisos], empresa: null }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
const apiGetBlob = vi.fn();
const guardarBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiGetBlob: (...a: unknown[]) => apiGetBlob(...a),
}));
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: (...a: unknown[]) => guardarBlob(...a) }));

let respuesta: () => Promise<CartaDetalle>;
let reintentar: () => Promise<unknown>;
beforeEach(() => {
  qs = "";
  superAdmin = false;
  permisos = ["comparendos.dp.enviar", "comparendos.dp.enviar_masivo"];
  reintentar = () => Promise.resolve(detalle());
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta.endsWith("/correos-organismo")) return Promise.resolve({ buzonConectado: false, ultimaLecturaBuzon: null, correos: [] });
    return ruta.endsWith("/reintentar") ? reintentar() : respuesta();
  });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  apiFetch.mockReset();
  apiGetBlob.mockReset();
  guardarBlob.mockReset();
  push.mockReset();
  window.history.replaceState(null, "", "/");
});

const abrir = async (d: CartaDetalle) => {
  respuesta = () => Promise.resolve(d);
  window.history.replaceState(null, "", `/cartas/k1${qs ? `?${qs}` : ""}`);
  await act(async () => void render(<ToastProvider><Carta /></ToastProvider>));
};
const reintentos = () => apiFetch.mock.calls.filter(([r]) => String(r).endsWith("/reintentar"));
const filas = () => within(screen.getByRole("table", { name: "Comparendos de la carta" })).getAllByRole("row").slice(1);

describe("ficha de la carta", () => {
  it("con 250 comparendos solo pinta los de la página, y la búsqueda los encuentra a todos", async () => {
    await abrir(detalle({}, { comparendos: Array.from({ length: 250 }, (_, i) => renglonCarta(i + 1)) }));
    expect(filas()).toHaveLength(10);
    fireEvent.change(screen.getByLabelText("Buscar un comparendo de la carta"), { target: { value: "abc249" } });
    expect(filas()).toHaveLength(1);
    expect(screen.getByText("ABC249")).toBeInTheDocument();
  });

  it("al abrir un comparendo recuerda la carta con su filtro, su página y de dónde se venía", async () => {
    qs = `${new URLSearchParams({ volver: "/cartas?vencidas=true", respuesta: "Espera", pagina: "2" })}`;
    await abrir(detalle({}, { comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), ...Array.from({ length: 12 }, (_, i) => renglonCarta(i + 2))] }));
    expect(filas()).toHaveLength(2);
    const enlace = new URL(within(filas()[0]).getByRole("link").getAttribute("href") ?? "", "http://x");
    expect(enlace.pathname).toBe("/comparendos/c12");
    expect(enlace.searchParams.get("seccion")).toBe("dp");
    const carta = new URL(enlace.searchParams.get("volver") ?? "", "http://x");
    expect(carta.pathname).toBe("/cartas/k1");
    expect(Object.fromEntries(carta.searchParams)).toEqual({ volver: "/cartas?vencidas=true", respuesta: "Espera", pagina: "2" });
    expect(screen.getByRole("link", { name: "Cartas a organismos" })).toHaveAttribute("href", "/cartas?vencidas=true");
  });

  it("el filtro elegido queda en la dirección", async () => {
    vi.useFakeTimers();
    await abrir(detalle({}, { comparendos: [renglonCarta(1), renglonCarta(2, { sentido: "SinFondo" })] }));
    fireEvent.click(screen.getByRole("button", { name: "Sin respuesta de fondo (1)" }));
    await act(async () => void vi.advanceTimersByTime(300));
    expect(window.location.search).toBe("?respuesta=SinFondo");
  });

  it("antes de llegar al organismo no habla de respuestas ni de plazos", async () => {
    await abrir(detalle({ estado: "PorRadicar", canal: "Portal", fechaRadicacion: null, fechaLimiteRespuesta: null }, { enlacePortal: "https://ejemplo.test/pqrs" }));
    expect(screen.getByText("Falta radicarla en el organismo")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Abrir el portal" })).toHaveAttribute("href", "https://ejemplo.test/pqrs");
    expect(screen.queryByText("Plazo para responder")).toBeNull();
    expect(screen.queryByRole("columnheader", { name: "Respuesta" })).toBeNull();
  });

  it("sin PDF todavía no ofrece verlo ni descargarlo", async () => {
    await abrir(detalle({ estado: "EnPreparacion" }, { documentoId: null }));
    expect(screen.queryByRole("button", { name: "Ver el PDF" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Descargar PDF de la carta" })).toBeNull();
  });

  it("descarga el PDF con el radicado de nombre; un segundo clic no lo pide dos veces y un fallo se dice", async () => {
    await abrir(detalle());
    const pdf = new Blob(["%PDF"]);
    let soltar = () => {};
    apiGetBlob.mockImplementation(() => new Promise((r) => (soltar = () => r(pdf))));
    const boton = () => screen.getByRole("button", { name: "Descargar PDF de la carta" });
    // Con control por voz se dice lo que se ve: el nombre del botón contiene su texto.
    expect(boton().getAttribute("aria-label")).toContain(boton().textContent);
    fireEvent.click(boton());
    fireEvent.click(boton());
    expect(apiGetBlob).toHaveBeenCalledTimes(1);
    await act(async () => soltar());
    expect(guardarBlob).toHaveBeenCalledWith(pdf, "DP-20261223-0001.pdf");
    apiGetBlob.mockRejectedValue(new ApiError(409, "El documento todavía se está generando."));
    await act(async () => void fireEvent.click(boton()));
    expect(screen.getByText("El documento todavía se está generando.")).toBeInTheDocument();
    expect(guardarBlob).toHaveBeenCalledTimes(1);
  });

  it("mientras sale se refresca sola; si la red falla, conserva la carta y lo avisa", async () => {
    vi.useFakeTimers();
    await abrir(detalle({ estado: "Enviando" }));
    respuesta = () => Promise.reject(new TypeError("Failed to fetch"));
    await act(async () => void vi.advanceTimersByTime(5000));
    expect(screen.getByRole("heading", { name: "DP-20261223-0001" })).toBeInTheDocument();
    expect(screen.getByText(/No se pudo actualizar la carta/)).toBeInTheDocument();
    // Mientras reintenta, el aviso se queda quieto: no aparece y desaparece en cada vuelta.
    let soltar = () => {};
    respuesta = () => new Promise((r) => (soltar = () => r(detalle())));
    await act(async () => void vi.advanceTimersByTime(5000));
    expect(screen.getByText(/No se pudo actualizar la carta/)).toBeInTheDocument();
    await act(async () => soltar());
    expect(screen.queryByText(/No se pudo actualizar la carta/)).toBeNull();
    const despues = apiFetch.mock.calls.length;
    await act(async () => void vi.advanceTimersByTime(15000));
    expect(apiFetch.mock.calls.length).toBe(despues);
  });

  it("un detalle más lento que el refresco alcanza a llegar: el siguiente pedido espera", async () => {
    vi.useFakeTimers();
    await abrir(detalle({ estado: "Enviando" }));
    const antes = apiFetch.mock.calls.length;
    let soltar = () => {};
    respuesta = () => new Promise((r) => (soltar = () => r(detalle())));
    // Por tramos: en uno solo React no alcanza a lanzar el pedido de cada vuelta.
    for (let i = 0; i < 3; i++) await act(async () => void vi.advanceTimersByTime(5000));
    expect(apiFetch.mock.calls.length).toBe(antes + 1);
    await act(async () => soltar());
    expect(screen.getByText("Plazo para responder")).toBeInTheDocument();
  });

  it("con la pestaña oculta no pregunta; al volver a ella, sí", async () => {
    vi.useFakeTimers();
    await abrir(detalle({ estado: "Enviando" }));
    const antes = apiFetch.mock.calls.length;
    const oculta = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    await act(async () => void vi.advanceTimersByTime(20000));
    expect(apiFetch.mock.calls.length).toBe(antes);
    oculta.mockRestore();
    await act(async () => void document.dispatchEvent(new Event("visibilitychange")));
    expect(apiFetch.mock.calls.length).toBe(antes + 1);
  });

  it("una carta que no existe deja volver a la lista", async () => {
    respuesta = () => Promise.reject(new ApiError(404, "La carta no existe."));
    await act(async () => void render(<ToastProvider><Carta /></ToastProvider>));
    expect(screen.getByText(/La carta no existe/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ver todas las cartas" })).toHaveAttribute("href", "/cartas");
  });

  it("dice cuántos comparendos no traen valor, y no muestra $ 0 si no lo trae ninguno", async () => {
    await abrir(detalle({ valorTotal: 1000000, sinValor: 1 }));
    expect(screen.getByText(/1\.000\.000 · 1 sin valor$/)).toBeInTheDocument();
    cleanup();
    await abrir(detalle({ estado: "EnvioFallido", valorTotal: 0, sinValor: 3 }));
    expect(screen.getByText("Sin valor en la fuente")).toBeInTheDocument();
    expect(screen.queryByText(/\$\s*0$/)).toBeNull();
  });

  it("audiencia, notificación y acto no alegan argumentos: ni la línea ni la columna", async () => {
    await abrir(detalle({}, { tipologia: "Solicitud de audiencia", argumentos: [], comparendos: [renglonCarta(1, { argumentos: [] })] }));
    expect(screen.getByText("Solicitud de audiencia")).toBeInTheDocument();
    expect(screen.queryByText(/Alega/)).toBeNull();
  });

  it("sin plazo corriendo dice por qué: nadie espera, o los que esperan ya se pagaron", async () => {
    const conRespuesta = { total: 3, respondidos: 3, favorables: 3, limiteVigente: null };
    await abrir(detalle(conRespuesta));
    expect(screen.getByText("Nada pendiente")).toBeInTheDocument();
    cleanup();
    await abrir(detalle({ ...conRespuesta, respondidos: 1, favorables: 1 }, { comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(2, { sinPlazo: "Pagado" }), renglonCarta(3, { sinPlazo: "Inactivado" })] }));
    expect(screen.getByText("Los que faltan se inactivaron a mano o ya se pagaron")).toBeInTheDocument();
    expect(within(filas()[1]).getByText("Ya se pagó.")).toBeInTheDocument();
    expect(within(filas()[2]).getByText("Se inactivó a mano.")).toBeInTheDocument();
    expect(screen.queryByText("Nada pendiente")).toBeNull();
    expect(screen.queryByText("Vencido")).toBeNull();
  });

  it("del que dejó de aparecer antes de que el organismo recibiera la carta lo dice en su renglón y en el plazo", async () => {
    await abrir(detalle({ total: 2, respondidos: 1, favorables: 1, limiteVigente: null }, { comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(2, { sinPlazo: "DejoDeAparecer" })] }));
    const nota = "Dejó de aparecer antes de que el organismo recibiera la carta.";
    expect(within(filas()[0]).queryByText(nota)).toBeNull();
    expect(within(filas()[1]).getByText(nota)).toBeInTheDocument();
    expect(screen.getByText("El que falta dejó de aparecer")).toBeInTheDocument();
  });

  it("muestra las insistencias con su plazo y los correos con su estado", async () => {
    await abrir(detalle({ insistencias: 1 }, { insistencias: [insistencia(1)], correos: [{ id: "m1", asunto: "Derecho de petición", destinatarios: ["peticiones@ejemplo.test"], estado: "Enviado", enviadoEn: "2026-12-01T15:00:00Z", error: null }] }));
    expect(within(screen.getByRole("region", { name: "Insistencias" })).getByText(/Plazo hasta el 05/)).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Correos enviados al organismo" })).getByText(/peticiones@ejemplo.test/)).toBeInTheDocument();
    // Sin permiso del centro de mensajes no se ofrece un enlace que terminaría en «No tienes acceso».
    expect(screen.queryByRole("link", { name: /Ver el correo/ })).toBeNull();
  });
});

describe("reintentar una insistencia que no salió", () => {
  const abrirDialogo = async (...renglones: Parameters<typeof renglonCarta>[1][]) => {
    const comparendos = renglones.map((r, i) => renglonCarta(i + 1, r));
    const i = insistencia(1, { estado: "EnvioFallido", canal: "Correo", total: comparendos.length, comparendoIds: comparendos.map((c) => c.comparendoId), motivoFallo: "El buzón está lleno", reintentable: true });
    await abrir(detalle({ total: comparendos.length }, { comparendos, insistencias: [i] }));
    fireEvent.click(screen.getByRole("button", { name: "Volver a enviar" }));
    return screen.getByRole("dialog", { name: "¿Volver a enviar?" });
  };

  it("dice con cuántos sale: los que ya no siguen pendientes quedan fuera", async () => {
    expect(await abrirDialogo({}, { sinPlazo: "Inactivado" }, { estado: "Respondido", sentido: "Favorable" })).toHaveTextContent("conserva su radicado y sale solo con el comparendo que sigue pendiente. Los otros 2 quedan fuera.");
    cleanup();
    expect(await abrirDialogo({}, {}, { sinPlazo: "Pagado" })).toHaveTextContent("conserva su radicado y sale con los 2 comparendos que siguen pendientes. El otro queda fuera.");
  });

  it("si todos siguen pendientes, salen todos", async () => {
    expect(await abrirDialogo({}, {})).toHaveTextContent("conserva su radicado y sus 2 comparendos.");
  });
});

describe("reintentar una carta que no salió", () => {
  const fallida = (canal = "Correo") => detalle({ estado: "EnvioFallido", canal }, { motivoFallo: "El buzón está lleno." });

  it("antes de enviar dice a quién sale hoy y a quién salió antes, y no envía hasta confirmar", async () => {
    await abrir(fallida());
    fireEvent.click(screen.getByRole("button", { name: "Volver a enviar" }));
    const dialogo = screen.getByRole("dialog", { name: "¿Volver a enviar?" });
    expect(dialogo).toHaveTextContent("Sale a los correos de peticiones que Movilidad de Prueba tenga registrados hoy en FLIT. La vez anterior se envió a peticiones@ejemplo.test.");
    expect(reintentos()).toHaveLength(0);
    await act(async () => void fireEvent.click(within(dialogo).getByRole("button", { name: "Volver a enviar" })));
    expect(reintentos()).toHaveLength(1);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("si no se sabe si salió, no deja repetir el envío a ciegas", async () => {
    reintentar = () => Promise.reject(new TypeError("Failed to fetch"));
    await abrir(fallida());
    fireEvent.click(screen.getByRole("button", { name: "Volver a enviar" }));
    const dialogo = screen.getByRole("dialog");
    await act(async () => void fireEvent.click(within(dialogo).getByRole("button", { name: "Volver a enviar" })));
    expect(within(dialogo).getByText(/Se perdió la conexión/)).toBeInTheDocument();
    expect(within(dialogo).getByRole("button", { name: "Volver a enviar" })).toBeDisabled();
  });

  it("si hay comparendos que ya no aplican, muestra cuáles y no deja repetir lo que fallaría igual", async () => {
    const mensaje = "Esta carta ya no se puede enviar igual. 05001000000000000002: Está pagado. Descártala y arma otra.";
    reintentar = () => Promise.reject(new ApiError(409, mensaje, "COMPARENDOS_YA_NO_APLICAN"));
    await abrir(fallida());
    fireEvent.click(screen.getByRole("button", { name: "Volver a enviar" }));
    const dialogo = screen.getByRole("dialog");
    await act(async () => void fireEvent.click(within(dialogo).getByRole("button", { name: "Volver a enviar" })));
    expect(within(dialogo).getByText(mensaje)).toBeInTheDocument();
    expect(within(dialogo).getByRole("button", { name: "Volver a enviar" })).toBeDisabled();
  });

  it("si volver a enviarla fallaría igual, no ofrece reintentar", async () => {
    await abrir(detalle({ estado: "EnvioFallido" }, { motivoFallo: "El texto se retiró", reintentable: false }));
    expect(screen.getByText("La carta no salió")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
  });

  it("con varios comparendos pide el permiso de envío masivo; con uno basta el de enviar", async () => {
    permisos = ["comparendos.dp.enviar"];
    await abrir(fallida());
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
    cleanup();
    await abrir(detalle({ estado: "EnvioFallido" }, { comparendos: [renglonCarta(1)] }));
    expect(screen.getByRole("button", { name: "Volver a enviar" })).toBeInTheDocument();
  });

  it("por portal no habla de enviar: vuelve a generar el PDF", async () => {
    await abrir(fallida("Portal"));
    expect(screen.getByRole("button", { name: "Volver a generar el PDF" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
  });

  it("sin permiso de envío, o como SuperAdmin, no se ofrece", async () => {
    permisos = [];
    await abrir(fallida());
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
    cleanup();
    superAdmin = true;
    await abrir(fallida());
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
  });
});

describe("anular una radicación mal registrada", () => {
  const radicada = (extra: Partial<CartaDetalle> = {}) => detalle({ canal: "Portal" }, { puedeAnularRadicacion: true, radicadoOrganismo: "EXT-1", ...extra });
  const anular = () => screen.queryByRole("button", { name: "Anular la radicación" });
  const dialogo = () => within(screen.getByRole("dialog"));
  const confirmar = async (motivo = "La constancia era de otra carta") => {
    fireEvent.change(dialogo().getByLabelText("Motivo"), { target: { value: motivo } });
    await act(async () => void fireEvent.click(dialogo().getByRole("button", { name: "Anular la radicación" })));
  };

  it("solo se ofrece cuando la API dice que se puede, a quien envía, y nunca al SuperAdmin", async () => {
    await abrir(radicada());
    expect(anular()).toBeInTheDocument();
    cleanup();
    await abrir(radicada({ puedeAnularRadicacion: false }));
    expect(anular()).toBeNull();
    cleanup();
    permisos = ["comparendos.dp.responder"];
    await abrir(radicada());
    expect(anular()).toBeNull();
    cleanup();
    permisos = ["comparendos.dp.enviar"];
    superAdmin = true;
    await abrir(radicada());
    expect(anular()).toBeNull();
  });

  it("pide el motivo, y la ficha se vuelve a leer", async () => {
    await abrir(radicada());
    fireEvent.click(anular()!);
    expect((dialogo().getByRole("button", { name: "Anular la radicación" }) as HTMLButtonElement).disabled).toBe(true);
    respuesta = () => Promise.resolve(detalle({ canal: "Portal", estado: "PorRadicar" }));
    await confirmar();
    expect(apiFetch).toHaveBeenCalledWith("/cartas-dp/k1/radicacion/anular", { method: "POST", body: { motivo: "La constancia era de otra carta" } });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(await screen.findByRole("button", { name: "Ya la radiqué" })).toBeInTheDocument();
  });

  it("si un correo del organismo lo impide, lo dice y vuelve a buscar los correos", async () => {
    await abrir(radicada());
    fireEvent.click(anular()!);
    const correos = () => apiFetch.mock.calls.filter(([r]) => String(r).endsWith("/correos-organismo")).length;
    const antes = correos();
    respuesta = () => Promise.resolve(radicada());
    const normal = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation((r: string) => (r.endsWith("/anular") ? Promise.reject(new ApiError(409, "Hay un correo del organismo asociado a esta carta.", "CARTA_CON_RESPUESTA")) : normal(r)));
    await confirmar();
    expect(dialogo().getByText("Hay un correo del organismo asociado a esta carta.")).toBeInTheDocument();
    expect(correos()).toBeGreaterThan(antes);
  });

  it("el motivo de una insistencia descartada se nombra tal cual y no sale como error; el de una que falló sí, y como frase", async () => {
    await abrir(detalle({}, { insistencias: [insistencia(1, { estado: "Descartada", motivoFallo: "ya contestaron" }), insistencia(2, { id: "i2", estado: "EnvioFallido", motivoFallo: "el buzón no existe" })] }));
    expect(screen.getByText("Motivo: ya contestaron")).not.toHaveClass("text-destructive");
    expect(screen.queryByText(/^ya contestaron/i)).toBeNull();
    // También lo dice el aviso de arriba: aquí se mira el de su renglón.
    const enSuRenglon = screen.getAllByText("El buzón no existe.").filter((e) => e.closest("li"));
    expect(enSuRenglon).toHaveLength(1);
    expect(enSuRenglon[0]).toHaveClass("text-destructive");
  });

  it("dice cuáles insistencias envió el sistema", async () => {
    await abrir(detalle({}, { insistencias: [insistencia(1, { id: "i1", envioAutomatico: true }), insistencia(2, { id: "i2" })] }));
    const [sistema, persona] = ["1", "2"].map((n) => screen.getByText(new RegExp(`^Insistencia ${n}`)).closest("li")!);
    expect(sistema).toHaveTextContent("Envío automático");
    expect(persona).not.toHaveTextContent("Envío automático");
  });

  it("la de una insistencia va en su renglón, con su propia ruta", async () => {
    await abrir(detalle({}, { insistencias: [insistencia(1, { id: "i1" }), insistencia(2, { id: "i2", radicado: "IDP-2", puedeAnularRadicacion: true })] }));
    expect(screen.getAllByRole("button", { name: /^Anular la radicación/ })).toHaveLength(1);
    fireEvent.click(screen.getByRole("button", { name: "Anular la radicación de la insistencia 2" }));
    expect(dialogo().getByText("IDP-2")).toBeInTheDocument();
    await confirmar();
    expect(apiFetch).toHaveBeenCalledWith("/cartas-dp/k1/insistencias/i2/radicacion/anular", { method: "POST", body: { motivo: "La constancia era de otra carta" } });
  });
});
