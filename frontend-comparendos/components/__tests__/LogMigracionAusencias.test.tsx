import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import LogMigracionPage from "@/app/(app)/admin/log-migracion/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError, apiFetch } from "@/lib/api";
import type { LogMigracion } from "@/lib/tipos";

vi.mock("@/lib/api", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/api")>()),
  apiFetch: vi.fn(),
}));
vi.mock("next/navigation", () => {
  const params = new URLSearchParams();
  return { useSearchParams: () => params };
});
vi.mock("@/components/Pantalla", () => ({
  Requiere: ({ children }: { children: React.ReactNode }) => children,
  Encabezado: ({ titulo }: { titulo: string }) => <h1>{titulo}</h1>,
}));

const base: LogMigracion = {
  id: "log-1",
  cicloId: "c1",
  empresaId: "e1",
  empresa: "Empresa de prueba",
  canal: "SimitNit",
  clave: "900000000",
  municipio: null,
  inicioEn: "2026-12-16T10:00:00Z",
  obtenidas: 0,
  nuevas: 0,
  actualizadas: 0,
  sinCambios: 0,
  duplicadasOtraFuente: 0,
  inactivadas: 0,
  reactivadas: 0,
  dpFavorableAutomatico: 0,
  resultado: "Exitoso",
  mensajeError: null,
  desaparicionMasivaPendiente: false,
  revisionAusenciasAbierta: false,
  ausenciasMasivasAceptadas: false,
};
const enRevision: LogMigracion = { ...base, desaparicionMasivaPendiente: true, revisionAusenciasAbierta: true };
const aceptada: LogMigracion = { ...enRevision, ausenciasMasivasAceptadas: true };
const ruta = "/admin/log-migracion/log-1/aceptar-ausencias";

function abrir(fila: LogMigracion, error?: ApiError) {
  let actual = fila;
  vi.mocked(apiFetch).mockImplementation(async (path, options) => {
    if (path === "/admin/log-migracion" && !options?.method) return { items: [actual], total: 1 };
    if (path === ruta && options?.method === "POST") {
      if (error) throw error;
      actual = aceptada;
      return undefined;
    }
    throw new Error(`Solicitud no simulada: ${options?.method} ${path}`);
  });
  render(
    <ToastProvider>
      <LogMigracionPage />
    </ToastProvider>,
  );
}

const posts = () => vi.mocked(apiFetch).mock.calls.filter(([, o]) => o?.method === "POST");
const boton = () => screen.queryAllByRole("button", { name: "Aceptar ausencias" });
async function abrirConfirmacion() {
  fireEvent.click((await screen.findAllByRole("button", { name: "Aceptar ausencias" }))[0]);
  return within(await screen.findByRole("dialog"));
}

describe("Log de migración: revisión de ausencias masivas", () => {
  beforeEach(() => {
    vi.mocked(apiFetch).mockReset();
  });

  it("en revisión muestra chip y botón", async () => {
    abrir(enRevision);
    expect((await screen.findAllByText("En revisión")).length).toBeGreaterThan(0);
    expect(boton().length).toBeGreaterThan(0);
  });

  it.each([
    ["sin flags", base],
    ["revisión cerrada con pendiente histórico", { ...base, desaparicionMasivaPendiente: true }],
    ["ya aceptada", aceptada],
  ])("%s no ofrece el botón", async (_, fila) => {
    abrir(fila);
    await screen.findAllByText("Empresa de prueba");
    expect(boton()).toHaveLength(0);
    expect(screen.queryByText("En revisión")).not.toBeInTheDocument();
  });

  it("cancelar no llama al servidor", async () => {
    abrir(enRevision);
    const dialogo = await abrirConfirmacion();
    fireEvent.click(dialogo.getByRole("button", { name: "Cancelar" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(posts()).toHaveLength(0);
  });

  it("confirma, hace POST y tras recargar muestra Aceptadas sin botón", async () => {
    abrir(enRevision);
    const dialogo = await abrirConfirmacion();
    expect(dialogo.getByText(/No se aplica ahora/)).toBeInTheDocument();
    expect(posts()).toHaveLength(0);
    fireEvent.click(dialogo.getByRole("button", { name: "Sí, aceptar" }));

    expect((await screen.findAllByText("Aceptadas")).length).toBeGreaterThan(0);
    expect(posts()).toEqual([[ruta, { method: "POST" }]]);
    expect(boton()).toHaveLength(0);
    expect(screen.getByText("Ausencias aceptadas. Se aplicarán en la próxima consulta completa.")).toBeInTheDocument();
  });

  it("si el servidor rechaza muestra su mensaje y conserva la revisión", async () => {
    const error = Object.assign(Object.create(ApiError.prototype), { message: "La revisión ya fue cerrada." });
    abrir(enRevision, error);
    const dialogo = await abrirConfirmacion();
    fireEvent.click(dialogo.getByRole("button", { name: "Sí, aceptar" }));

    expect(await screen.findByText("La revisión ya fue cerrada.")).toBeInTheDocument();
    expect(boton().length).toBeGreaterThan(0);
  });
});
