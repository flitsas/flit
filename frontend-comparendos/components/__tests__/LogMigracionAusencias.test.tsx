import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import LogMigracionPage from "@/app/(app)/admin/log-migracion/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError, apiFetch } from "@/lib/api";
import type { AusenciasDeLog, LogMigracion } from "@/lib/tipos";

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
  ausentes: 0,
};
const enRevision: LogMigracion = { ...base, municipio: "SABANETA", desaparicionMasivaPendiente: true, revisionAusenciasAbierta: true, ausentes: 12 };
const detalle: AusenciasDeLog = {
  total: 12,
  items: Array.from({ length: 12 }, (_, i) => ({ numero: `FH-${i + 1}`, placa: `ABC${100 + i}`, valor: 500000 + i })),
};
const rutaDetalle = "/admin/log-migracion/log-1/ausencias";
const aceptada: LogMigracion = { ...enRevision, ausenciasMasivasAceptadas: true };
const ruta = "/admin/log-migracion/log-1/aceptar-ausencias";

function abrir(fila: LogMigracion, error?: ApiError, lista: () => Promise<AusenciasDeLog> = async () => detalle) {
  let actual = fila;
  vi.mocked(apiFetch).mockImplementation(async (path, options) => {
    if (path === "/admin/log-migracion" && !options?.method) return { items: [actual], total: 1 };
    if (path === rutaDetalle && !options?.method) return lista();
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
const boton = () => screen.queryAllByRole("button", { name: /^Revisar \d+ ausentes$/ });
async function abrirConfirmacion() {
  fireEvent.click((await screen.findAllByRole("button", { name: "Revisar 12 ausentes" }))[0]);
  return within(await screen.findByRole("dialog"));
}

describe("Log de migración: revisión de ausencias masivas", () => {
  beforeEach(() => {
    vi.mocked(apiFetch).mockReset();
  });

  it("en revisión muestra chip y botón", async () => {
    abrir(enRevision);
    expect((await screen.findAllByText("12 ausentes · En revisión")).length).toBeGreaterThan(0);
    expect(boton().length).toBeGreaterThan(0);
  });

  it.each([
    ["sin flags", base],
    ["revisión cerrada con pendiente histórico", { ...base, desaparicionMasivaPendiente: true }],
    ["ya aceptada", aceptada],
    ["aceptada y ya aplicada", { ...aceptada, revisionAusenciasAbierta: false, ausentes: 0 }],
  ])("%s no ofrece el botón", async (_, fila) => {
    abrir(fila);
    await screen.findAllByText("Empresa de prueba");
    expect(boton()).toHaveLength(0);
    expect(screen.queryByText(/En revisión/)).not.toBeInTheDocument();
  });

  it("el modal lista número, placa y valor, con el municipio", async () => {
    abrir(enRevision);
    const dialogo = await abrirConfirmacion();
    const filas = within(await dialogo.findByRole("table", { name: "Comparendos ausentes" })).getAllByRole("row");
    expect(filas).toHaveLength(13);
    expect(filas[1]).toHaveTextContent("FH-1");
    expect(filas[1]).toHaveTextContent("ABC100");
    expect(filas[1]).toHaveTextContent(/500\.000/);
    expect(dialogo.getByText("SABANETA")).toBeInTheDocument();
    expect(dialogo.queryByText(/ más$/)).not.toBeInTheDocument();
  });

  it("con más de 50 dice cuántos faltan y acepta por el total", async () => {
    abrir(enRevision, undefined, async () => ({
      total: 73,
      items: Array.from({ length: 50 }, (_, i) => ({ numero: `FH-${i}`, placa: null, valor: null })),
    }));
    const dialogo = await abrirConfirmacion();
    expect(await dialogo.findByText("y 23 más")).toBeInTheDocument();
    expect(dialogo.getByRole("button", { name: "Aceptar los 73" })).toBeEnabled();
  });

  it("mientras la lista carga no deja aceptar", async () => {
    abrir(enRevision, undefined, () => new Promise(() => {}));
    const dialogo = await abrirConfirmacion();
    expect(dialogo.getByRole("button", { name: "Aceptar los 12" })).toBeDisabled();
  });

  it("si la lista falla no deja aceptar y ofrece reintentar", async () => {
    abrir(enRevision, undefined, () => Promise.reject(new Error("No se pudo cargar.")));
    const dialogo = await abrirConfirmacion();
    expect(await dialogo.findByText("No se pudo cargar.")).toBeInTheDocument();
    expect(dialogo.getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
    expect(dialogo.getByRole("button", { name: "Aceptar los 12" })).toBeDisabled();
  });

  it("con un solo ausente habla en singular", async () => {
    abrir({ ...enRevision, ausentes: 1 }, undefined, async () => ({ total: 1, items: detalle.items.slice(0, 1) }));
    fireEvent.click(await screen.findByRole("button", { name: "Revisar 1 ausente" }));
    expect(screen.getByText("1 ausente · En revisión")).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: "Aceptar 1" })).toBeInTheDocument();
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
    await dialogo.findByRole("table", { name: "Comparendos ausentes" });
    expect(posts()).toHaveLength(0);
    fireEvent.click(dialogo.getByRole("button", { name: "Aceptar los 12" }));

    expect((await screen.findAllByText("12 aceptadas · se aplica en la próxima consulta")).length).toBeGreaterThan(0);
    expect(posts()).toEqual([[ruta, { method: "POST" }]]);
    expect(boton()).toHaveLength(0);
    expect(screen.getByText("Ausencias aceptadas. Se aplicarán en la próxima consulta completa.")).toBeInTheDocument();
  });

  it("si el servidor rechaza muestra su mensaje y conserva la revisión", async () => {
    const error = Object.assign(Object.create(ApiError.prototype), { message: "La revisión ya fue cerrada." });
    abrir(enRevision, error);
    const dialogo = await abrirConfirmacion();
    await dialogo.findByRole("table", { name: "Comparendos ausentes" });
    fireEvent.click(dialogo.getByRole("button", { name: "Aceptar los 12" }));

    expect(await screen.findByText("La revisión ya fue cerrada.")).toBeInTheDocument();
    expect(boton().length).toBeGreaterThan(0);
  });
});
