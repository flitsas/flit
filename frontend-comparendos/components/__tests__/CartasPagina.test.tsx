import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import Cartas from "@/app/(app)/cartas/page";
import { fila } from "@/lib/__tests__/cartas-ejemplo";

// DP 2.0 (S4.2): la bandeja de cartas. La API está simulada.
let qs = "";
let superAdmin = false;
const push = vi.fn();
const router = { push, replace: (url: string) => window.history.replaceState(null, "", url) };
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(qs), useRouter: () => router }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: ["comparendos.bandeja.ver"], empresa: null }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const RESUMEN = { porRadicar: 2, envioFallido: 1, vencidas: 4, porInsistir: 3, enCurso: 0, porConfirmar: 1 };
let responder: (q: Record<string, unknown>) => unknown;
const consultas = () => apiFetch.mock.calls.filter(([r]) => r === "/cartas-dp").map(([, o]) => (o as { query: Record<string, unknown> }).query);

beforeEach(() => {
  qs = "";
  superAdmin = false;
  responder = () => ({ items: [fila()], total: 1 });
  apiFetch.mockImplementation((ruta: string, o?: { query?: Record<string, unknown> }) => {
    if (ruta === "/cartas-dp/resumen") return Promise.resolve(RESUMEN);
    if (ruta === "/cartas-dp") return Promise.resolve(responder(o?.query ?? {}));
    if (ruta === "/organismos") return Promise.resolve({ items: [], total: 0 });
    return Promise.resolve([]);
  });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  apiFetch.mockReset();
  push.mockReset();
  window.history.replaceState(null, "", "/");
});

const abrir = async () => {
  window.history.replaceState(null, "", `/cartas${qs ? `?${qs}` : ""}`);
  await act(async () => void render(<Cartas />));
};

describe("bandeja de cartas", () => {
  it("una tarjeta filtra la lista y queda en la URL; volver a tocarla la suelta", async () => {
    await abrir();
    const tarjeta = screen.getByRole("button", { name: "Plazo vencido: 4 cartas" });
    await act(async () => void fireEvent.click(tarjeta));
    expect(consultas().at(-1)).toMatchObject({ vencidas: true, pagina: 1 });
    expect(window.location.search).toBe("?vencidas=true");
    expect(tarjeta).toHaveAttribute("aria-pressed", "true");
    await act(async () => void fireEvent.click(tarjeta));
    expect(consultas().at(-1)?.vencidas).toBeUndefined();
    expect(window.location.search).toBe("");
  });

  it("un correo que no se reconoció se ve en su carta; si ya hay una respuesta por registrar, basta con esa", async () => {
    responder = () => ({ items: [fila({ correoPorLeer: true }), fila({ id: "k2", radicado: "DP-20261223-0002", correoPorLeer: true, porConfirmar: true })], total: 2 });
    await abrir();
    expect(screen.getByRole("button", { name: "Respuesta por revisar: 1 carta" })).toBeInTheDocument();
    expect(await screen.findAllByText("Correo por leer")).toHaveLength(1);
    expect(screen.getAllByText("Respuesta por registrar")).toHaveLength(1);
  });

  it("cada carta abre su ficha y recuerda la lista tal como estaba", async () => {
    qs = "estado=Enviada&pagina=2";
    responder = () => ({ items: [fila()], total: 21 });
    await abrir();
    const enlace = await screen.findByRole("link", { name: "DP-20261223-0001" });
    const volver = new URL(enlace.getAttribute("href") ?? "", "http://x");
    expect(volver.pathname).toBe("/cartas/k1");
    expect(volver.searchParams.get("volver")).toBe("/cartas?estado=Enviada&pagina=2");
    fireEvent.click(screen.getByText("Movilidad de Prueba"));
    expect(push).toHaveBeenCalledWith(enlace.getAttribute("href"));
  });

  it("sin coincidencias ofrece ver todas y limpia también la caja de búsqueda", async () => {
    qs = "buscar=nada&estado=Enviada";
    responder = (q) => (q.buscar ? { items: [], total: 0 } : { items: [fila()], total: 1 });
    await abrir();
    await act(async () => void fireEvent.click(await screen.findByRole("button", { name: "Ver todas las cartas" })));
    expect(await screen.findByRole("link", { name: "DP-20261223-0001" })).toBeInTheDocument();
    expect(screen.getByRole("searchbox", { name: "Buscar" })).toHaveValue("");
    expect(window.location.search).toBe("");
  });

  it("sin ninguna carta dice cómo armar la primera", async () => {
    responder = () => ({ items: [], total: 0 });
    await abrir();
    expect(await screen.findByText("Todavía no hay cartas")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Armar cartas desde la bandeja" })).toHaveAttribute("href", "/bandeja");
  });

  it("la búsqueda espera a que se deje de escribir y no pisa un filtro puesto mientras tanto", async () => {
    vi.useFakeTimers();
    await abrir();
    const antes = consultas().length;
    fireEvent.change(screen.getByRole("searchbox", { name: "Buscar" }), { target: { value: "ABC123" } });
    await act(async () => void fireEvent.change(screen.getByLabelText("Estado"), { target: { value: "PorRadicar" } }));
    expect(consultas().slice(antes).every((q) => q.buscar === undefined)).toBe(true);
    await act(async () => void vi.advanceTimersByTime(400));
    expect(consultas().at(-1)).toMatchObject({ buscar: "ABC123", estado: ["PorRadicar"] });
  });

  it("mientras una carta sale se refresca sola, sin borrar lo que se está leyendo", async () => {
    vi.useFakeTimers();
    responder = () => ({ items: [fila({ estado: "Enviando" })], total: 1 });
    await abrir();
    const antes = consultas().length;
    let soltar = () => {};
    responder = () => new Promise((r) => (soltar = () => r({ items: [fila()], total: 1 })));
    await act(async () => void vi.advanceTimersByTime(6000));
    // Si tarda más que el intervalo, el siguiente pedido espera en vez de cancelarlo.
    for (let i = 0; i < 2; i++) await act(async () => void vi.advanceTimersByTime(6000));
    expect(consultas().length).toBe(antes + 1);
    expect(screen.getByRole("link", { name: "DP-20261223-0001" })).toBeInTheDocument();
    await act(async () => soltar());
    const despues = consultas().length;
    await act(async () => void vi.advanceTimersByTime(12000));
    expect(consultas().length).toBe(despues);
  });

  it("si un refresco falla conserva la lista, lo avisa y sigue intentando", async () => {
    vi.useFakeTimers();
    responder = () => ({ items: [fila({ estado: "Enviando" })], total: 1 });
    await abrir();
    responder = () => Promise.reject(new TypeError("Failed to fetch"));
    await act(async () => void vi.advanceTimersByTime(6000));
    expect(screen.getByRole("link", { name: "DP-20261223-0001" })).toBeInTheDocument();
    expect(screen.getByText(/No se pudo actualizar la lista/)).toBeInTheDocument();
    responder = () => ({ items: [fila()], total: 1 });
    await act(async () => void vi.advanceTimersByTime(6000));
    expect(screen.queryByText(/No se pudo actualizar la lista/)).toBeNull();
    expect(within(screen.getByRole("table", { name: "Cartas a organismos" })).getByText("Enviada")).toBeInTheDocument();
  });

  it("si una búsqueda nueva falla no muestra las cartas de la anterior", async () => {
    await abrir();
    responder = () => Promise.reject(new TypeError("Failed to fetch"));
    await act(async () => void fireEvent.change(screen.getByLabelText("Estado"), { target: { value: "PorRadicar" } }));
    expect(screen.queryByRole("link", { name: "DP-20261223-0001" })).toBeNull();
    expect(screen.queryByText(/No se pudo actualizar la lista/)).toBeNull();
    expect(screen.getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });

  it("una página que ya no existe lleva a la última", async () => {
    qs = "pagina=9";
    responder = (q) => (q.pagina === 2 ? { items: [fila()], total: 21 } : { items: [], total: 21 });
    await abrir();
    await waitFor(() => expect(window.location.search).toBe("?pagina=2"));
    expect(await screen.findByRole("link", { name: "DP-20261223-0001" })).toBeInTheDocument();
  });

  it("el SuperAdmin ve de qué empresa es cada carta y no arma ninguna; a los demás no se les cuela ?empresa=", async () => {
    qs = "empresa=11111111-2222-3333-4444-555555555555";
    await abrir();
    expect(consultas().at(-1)?.empresa).toBeUndefined();
    cleanup();
    qs = "";
    superAdmin = true;
    await abrir();
    const tabla = await screen.findByRole("table", { name: "Cartas a organismos" });
    expect(within(tabla).getByText("Empresa de Prueba")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Armar cartas desde la bandeja" })).toBeNull();
  });
});
