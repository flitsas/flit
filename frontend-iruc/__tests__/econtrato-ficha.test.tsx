import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ListadoHabilitaciones } from "@/components/habilitaciones/ListadoHabilitaciones";
import { InicioIruc } from "@/components/InicioIruc";
import { ApiError } from "@/lib/api";
import { descargarArchivo } from "@/lib/exportar/descarga";
import { habilitaciones, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";
import type { DatosInicio } from "@/lib/inicio/api";

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));
vi.mock("@/lib/exportar/descarga", () => ({ descargarArchivo: vi.fn() }));

afterEach(() => {
  vi.mocked(descargarArchivo).mockClear();
  vi.unstubAllGlobals();
});

const BASE: Habilitacion = {
  id: "hab-1",
  tenantId: "11111111-1111-4111-8111-111111111111",
  cliente: "Transportes Alba",
  servicioCodigo: "srv-001",
  servicioNombre: "Consulta de ficha local",
  precio: 900,
  moneda: "COP",
  cupoTotal: 100,
  consumido: 1,
  restante: 99,
  porcentaje: 1,
  estado: "Activa",
  saldoAFavor: 0,
  inicio: "2026-12-01",
  fin: null,
  campoConsulta: "Placa",
  claveConsulta: "placa",
  camposRespuesta: [],
  tieneEcontrato: false,
  econtratoNombre: null,
};
const CON: Habilitacion = { ...BASE, tieneEcontrato: true, econtratoNombre: "econtrato-alba.pdf" };

function pdf(nombre = "econtrato-alba.pdf"): File {
  return new File([new Uint8Array(2048)], nombre, { type: "application/pdf" });
}

function repoCon(fila: Habilitacion, extra: Partial<HabilitacionesRepositorio> = {}): HabilitacionesRepositorio {
  return {
    ...habilitaciones,
    listar: async () => [fila],
    agregarEcontrato: vi.fn(async () => ({ ...CON, mensaje: "Econtrato cargado." })),
    descargarEcontrato: vi.fn(async () => new Uint8Array([37, 80, 68, 70]).buffer),
    ...extra,
  };
}

async function abrirAcciones(nombre = "Acciones para Transportes Alba · Consulta de ficha local") {
  fireEvent.click(await screen.findByRole("button", { name: nombre }));
}

async function elegirYCargar(archivo = pdf()) {
  await abrirAcciones();
  fireEvent.click(screen.getByRole("menuitem", { name: "Agregar econtrato" }));
  const modal = screen.getByRole("dialog", { name: "Agregar econtrato" });
  fireEvent.drop(within(modal).getByTestId("zona-arrastre"), { dataTransfer: { files: [archivo] } });
  fireEvent.click(within(modal).getByRole("button", { name: "Cargar econtrato" }));
}

describe("econtrato desde la ficha del cliente habilitado (HU #15182)", () => {
  it("agregar después: avisa «Econtrato cargado.» y la fila pasa a «Con econtrato»", async () => {
    const repo = repoCon(BASE);
    render(<ListadoHabilitaciones repo={repo} />);
    expect(await screen.findByRole("status", { name: "Estado: Sin econtrato" })).toBeInTheDocument();
    const archivo = pdf();
    await elegirYCargar(archivo);
    expect(await screen.findByText("Econtrato cargado.")).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Estado: Con econtrato" })).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(repo.agregarEcontrato).toHaveBeenCalledWith("hab-1", archivo);
  });

  it("descargar: baja el PDF con su nombre", async () => {
    const repo = repoCon(CON);
    render(<ListadoHabilitaciones repo={repo} />);
    await abrirAcciones();
    fireEvent.click(screen.getByRole("menuitem", { name: "Descargar econtrato" }));
    await waitFor(() => expect(descargarArchivo).toHaveBeenCalledWith("econtrato-alba.pdf", expect.any(Uint8Array), "application/pdf"));
    expect(repo.descargarEcontrato).toHaveBeenCalledWith("hab-1");
    await abrirAcciones();
    expect(screen.getByRole("menuitem", { name: "Reemplazar econtrato" })).toBeInTheDocument();
  });

  it("sin econtrato no aparece «Descargar econtrato» en «Acciones»", async () => {
    render(<ListadoHabilitaciones repo={repoCon(BASE)} />);
    await abrirAcciones();
    expect(screen.getByRole("menuitem", { name: "Agregar econtrato" })).toBeInTheDocument();
    expect(screen.queryByRole("menuitem", { name: "Descargar econtrato" })).not.toBeInTheDocument();
  });

  it("si el almacén no responde, lo explica y la fila sigue sin econtrato", async () => {
    const repo = repoCon(BASE, {
      agregarEcontrato: vi.fn(async () => {
        throw new ApiError(503, "Problema técnico");
      }),
    });
    render(<ListadoHabilitaciones repo={repo} />);
    await elegirYCargar();
    expect(await screen.findByText(/almacén de archivos no responde/)).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("no envía nada sin archivo y muestra el cargador de FLIT mientras sube", async () => {
    const repo = repoCon(BASE, { agregarEcontrato: vi.fn(() => new Promise<Habilitacion>(() => {})) });
    render(<ListadoHabilitaciones repo={repo} />);
    await abrirAcciones();
    fireEvent.click(screen.getByRole("menuitem", { name: "Agregar econtrato" }));
    fireEvent.click(screen.getByRole("button", { name: "Cargar econtrato" }));
    expect(await screen.findByText("Elige el PDF del econtrato.")).toBeInTheDocument();
    expect(repo.agregarEcontrato).not.toHaveBeenCalled();
    fireEvent.drop(screen.getByTestId("zona-arrastre"), { dataTransfer: { files: [pdf()] } });
    fireEvent.click(screen.getByRole("button", { name: "Cargar econtrato" }));
    expect(await screen.findByRole("status", { name: "Subiendo el econtrato…" })).toBeInTheDocument();
  });

  it("si la descarga falla (403), lo avisa en lenguaje claro", async () => {
    const repo = repoCon(CON, {
      descargarEcontrato: async () => {
        throw new ApiError(403, "Forbidden");
      },
    });
    render(<ListadoHabilitaciones repo={repo} />);
    await abrirAcciones();
    fireEvent.click(screen.getByRole("menuitem", { name: "Descargar econtrato" }));
    expect(await screen.findByText("No tienes permiso para esta acción con el econtrato.")).toBeInTheDocument();
    expect(descargarArchivo).not.toHaveBeenCalled();
  });

  it("pide el archivo por fetch a la ruta del contrato y sube multipart en el campo «econtrato»", async () => {
    const fetchFalso = vi.fn<typeof fetch>(async (_url, opciones) =>
      opciones?.method === "POST" ? new Response("{}", { status: 200 }) : new Response(new Uint8Array([37, 80]), { status: 200 }),
    );
    vi.stubGlobal("fetch", fetchFalso);
    expect((await habilitaciones.descargarEcontrato("hab-1")).byteLength).toBe(2);
    await habilitaciones.agregarEcontrato("hab-1", pdf());
    expect(fetchFalso.mock.calls.map((c) => c[0])).toEqual([
      "/api/v1/iruc/habilitaciones/hab-1/econtrato",
      "/api/v1/iruc/habilitaciones/hab-1/econtrato",
    ]);
    expect((fetchFalso.mock.calls[1][1]!.body as FormData).get("econtrato")).toBeInstanceOf(File);
  });
});

describe("descarga del econtrato para el Admin de la compañía (HU #15182)", () => {
  const DATOS: DatosInicio = {
    hoy: "2026-12-21",
    habilitaciones: [{ id: "srv-001", nombre: "Consulta de ficha local", total: 10, usado: 1, econtrato: { habilitacionId: "hab-1", nombre: "econtrato-alba.pdf" } }],
    consultasDelMes: [],
    consultasHoy: 0,
    fallidasDelMes: 0,
    gastoDelMes: 0,
  };

  it("lo baja desde «Acciones» del servicio", async () => {
    const repo = repoCon(CON);
    render(<InicioIruc puedeDescargarEcontrato repo={repo} cargar={() => Promise.resolve(DATOS)} />);
    await abrirAcciones("Acciones para Consulta de ficha local");
    fireEvent.click(screen.getByRole("menuitem", { name: "Descargar econtrato" }));
    await waitFor(() => expect(descargarArchivo).toHaveBeenCalledWith("econtrato-alba.pdf", expect.any(Uint8Array), "application/pdf"));
  });

  it("un usuario sin ese rol no ve la opción", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(DATOS)} />);
    expect(await screen.findByText("Servicios disponibles")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Acciones para Consulta de ficha local" })).not.toBeInTheDocument();
  });
});
