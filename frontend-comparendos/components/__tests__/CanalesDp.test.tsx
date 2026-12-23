import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Canales from "@/app/(app)/admin/canales-dp/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { CanalOrganismo } from "@/lib/cartasDp";

// DP 2.0 (S4.3): por dónde recibe peticiones cada organismo. La API está simulada.
let qs = "";
let superAdmin = true;
const router = { replace: (url: string) => window.history.replaceState(null, "", url) };
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(qs), useRouter: () => router }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: [], empresa: null }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const canal = (x: Partial<CanalOrganismo> = {}): CanalOrganismo => ({
  organismoId: "o1", codigo: "05001", organismo: "Movilidad de Prueba", municipio: "Ciudad", departamento: "Departamento", canal: "Correo",
  correos: [{ correo: "peticiones@ejemplo.test", uso: "Peticiones" }, { correo: "comparendos@ejemplo.test", uso: "Comparendos" }],
  enlacePortal: null, instrucciones: null, sitioOficial: null, nombreOficial: null, direccion: null, comprobado: false, comprobadoEn: null, tieneDirectorio: true, ...x,
});
let guardar: () => Promise<unknown>;
const pedidos = () => apiFetch.mock.calls.filter(([r]) => r === "/admin/canales-dp").map(([, o]) => (o as { query: Record<string, unknown> }).query);
const guardados = () => apiFetch.mock.calls.filter(([, o]) => (o as { method?: string })?.method === "PUT");

beforeEach(() => {
  qs = "";
  superAdmin = true;
  guardar = () => Promise.resolve(canal());
  apiFetch.mockImplementation((_: string, o?: { method?: string }) => (o?.method === "PUT" ? guardar() : Promise.resolve({ items: [canal()], total: 1 })));
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  apiFetch.mockReset();
  window.history.replaceState(null, "", "/");
});
const abrir = async () => {
  window.history.replaceState(null, "", `/admin/canales-dp${qs ? `?${qs}` : ""}`);
  await act(async () => void render(<ToastProvider><Canales /></ToastProvider>));
};
const editar = () => {
  fireEvent.click(screen.getByRole("button", { name: "Movilidad de Prueba" }));
  return within(screen.getByRole("dialog"));
};

describe("canal de cada organismo", () => {
  it("solo la abre el SuperAdmin", async () => {
    superAdmin = false;
    await abrir();
    expect(apiFetch).not.toHaveBeenCalled();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("los filtros quedan en la dirección y la búsqueda espera a que se deje de escribir", async () => {
    vi.useFakeTimers();
    await abrir();
    await act(async () => void fireEvent.click(screen.getByRole("switch", { name: "Solo los que faltan por comprobar" })));
    fireEvent.change(screen.getByLabelText("Buscar organismo"), { target: { value: "ciudad" } });
    await act(async () => void vi.advanceTimersByTime(300));
    expect(pedidos().at(-1)).toMatchObject({ sinComprobar: true, buscar: undefined });
    await act(async () => void vi.advanceTimersByTime(100));
    expect(pedidos().at(-1)).toMatchObject({ sinComprobar: true, buscar: "ciudad", pagina: 1 });
    expect(window.location.search).toBe("?buscar=ciudad&sinComprobar=true");
  });

  it("dice a quién le llega la carta mientras se edita, y guarda los datos limpios", async () => {
    await abrir();
    const d = editar();
    expect(d.getByText("peticiones@ejemplo.test", { selector: "span" })).toBeInTheDocument();
    expect(d.getByRole("button", { name: "Guardar" })).toBeDisabled();
    fireEvent.change(d.getByLabelText("Para qué usa el correo 1"), { target: { value: "NotificacionesJudiciales" } });
    expect(d.getByText(/Falta un correo de peticiones/)).toBeInTheDocument();
    fireEvent.change(d.getByLabelText("Para qué usa el correo 2"), { target: { value: "PeticionesTransito" } });
    fireEvent.change(d.getByLabelText("Correo 2"), { target: { value: " Nuevo@Ejemplo.test " } });
    await act(async () => void fireEvent.click(d.getByRole("button", { name: "Guardar" })));
    expect(guardados()[0][0]).toBe("/admin/canales-dp/o1");
    expect((guardados()[0][1] as { body: unknown }).body).toMatchObject({
      canal: "Correo", correos: [{ correo: "peticiones@ejemplo.test", uso: "NotificacionesJudiciales" }, { correo: "nuevo@ejemplo.test", uso: "PeticionesTransito" }], comprobado: false,
    });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(pedidos()).toHaveLength(2);
  });

  it("sin un correo de peticiones avisa que puede no guardarse, y muestra el motivo de la API", async () => {
    await abrir();
    const d = editar();
    fireEvent.change(d.getByLabelText("Para qué usa el correo 1"), { target: { value: "NotificacionesJudiciales" } });
    expect(d.getByRole("status")).toHaveTextContent(/^Falta un correo de peticiones.*no se puede guardar\.$/);
    guardar = () => Promise.reject(new ApiError(422, "Escribe un correo donde el organismo reciba peticiones."));
    await act(async () => void fireEvent.click(d.getByRole("button", { name: "Guardar" })));
    expect(d.getByText("Escribe un correo donde el organismo reciba peticiones.")).toBeInTheDocument();
    expect(d.getByRole("button", { name: "Guardar" })).toBeEnabled();
  });

  it("un portal sin enlace no se guarda; lo que falla se dice sin perder lo escrito", async () => {
    await abrir();
    const d = editar();
    fireEvent.change(d.getByLabelText("Por dónde recibe peticiones"), { target: { value: "Portal" } });
    await act(async () => void fireEvent.click(d.getByRole("button", { name: "Guardar" })));
    expect(guardados()).toHaveLength(0);
    expect(d.getByText(/Escribe el enlace del portal/)).toBeInTheDocument();
    guardar = () => Promise.reject(new ApiError(501, "Esta función todavía no está disponible."));
    fireEvent.change(d.getByLabelText("Enlace del portal"), { target: { value: "https://ejemplo.test/pqrs" } });
    await act(async () => void fireEvent.click(d.getByRole("button", { name: "Guardar" })));
    expect(d.getByText("Esta función todavía no está disponible.")).toBeInTheDocument();
    expect(d.getByLabelText("Enlace del portal")).toHaveValue("https://ejemplo.test/pqrs");
  });
});
