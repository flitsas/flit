import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { FormularioHabilitacion } from "@/components/habilitaciones/FormularioHabilitacion";
import { ApiError } from "@/lib/api";
import { habilitaciones, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { Habilitacion } from "@/lib/habilitaciones/tipos";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));

const CLIENTE = "11111111-1111-4111-8111-111111111111";

afterEach(() => {
  push.mockClear();
  vi.unstubAllGlobals();
});

function pdf(nombre = "econtrato-alba.pdf", tamano = 2048): File {
  return new File([new Uint8Array(tamano)], nombre, { type: "application/pdf" });
}

function elegir(label: string, opcion: string) {
  fireEvent.focus(screen.getByRole("combobox", { name: label }));
  fireEvent.click(screen.getByRole("option", { name: opcion }));
}

function soltar(archivo: File) {
  fireEvent.drop(screen.getByTestId("zona-arrastre"), { dataTransfer: { files: [archivo] } });
}

function repoFalso(crear?: HabilitacionesRepositorio["crear"]) {
  return {
    ...habilitaciones,
    listar: async () => [],
    clientes: async () => [{ id: CLIENTE, nombre: "Empresa Demo S.A.S" }],
    servicios: async () => [{ codigo: "srv-001", nombre: "Consulta de ficha local", activo: true }],
    preciosDe: async () => ({ pactado: null, costoBase: null }),
    crear: vi.fn(crear ?? (async () => ({}) as Habilitacion)),
  } satisfies HabilitacionesRepositorio;
}

async function abrir(repo: HabilitacionesRepositorio) {
  render(<FormularioHabilitacion repo={repo} />);
  await screen.findByRole("combobox", { name: "Compañía" });
}

function llenar() {
  elegir("Compañía", "Empresa Demo S.A.S");
  elegir("Servicio", "Consulta de ficha local");
  fireEvent.change(screen.getByLabelText("Consultas que incluye"), { target: { value: "100" } });
  fireEvent.change(screen.getByLabelText("Precio por consulta (pesos)"), { target: { value: "900" } });
}

const guardar = () => fireEvent.click(screen.getByRole("button", { name: "Habilitar al cliente" }));

describe("econtrato al habilitar (HU #15181)", () => {
  it("es el paso 5, opcional, y el resumen dice que va sin econtrato", async () => {
    await abrir(repoFalso());
    expect(screen.getByRole("group", { name: /5.*¿Tiene econtrato\?|¿Tiene econtrato\?/ })).toBeInTheDocument();
    expect(screen.getByText("Puedes agregarlo después en Clientes habilitados > Acciones > Agregar econtrato.")).toBeInTheDocument();
    expect(screen.getByText("PDF · máximo 5 MB")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Elegir archivo/ })).toBeInTheDocument();
    expect(screen.getByText("Sin econtrato")).toBeInTheDocument();
  });

  it("al soltar un PDF válido avisa «Econtrato cargado.» y muestra su nombre con opción de quitarlo", async () => {
    await abrir(repoFalso());
    soltar(pdf());
    expect(await screen.findByText("Econtrato cargado.")).toBeInTheDocument();
    expect(screen.getAllByText("econtrato-alba.pdf")).toHaveLength(2); // zona y «Así quedará»
    expect(screen.getByRole("button", { name: "Quitar archivo" })).toBeInTheDocument();
  });

  it("guarda sin archivo y avisa «Habilitación guardada sin econtrato.»", async () => {
    const repo = repoFalso();
    await abrir(repo);
    llenar();
    guardar();
    expect(await screen.findByText("Habilitación guardada sin econtrato.")).toBeInTheDocument();
    expect(repo.crear.mock.calls[0][0]).not.toHaveProperty("econtrato");
    expect(push).toHaveBeenCalledWith("/habilitaciones");
  });

  it("guarda con archivo y avisa con su nombre", async () => {
    const repo = repoFalso();
    await abrir(repo);
    llenar();
    const archivo = pdf();
    soltar(archivo);
    guardar();
    expect(await screen.findByText("Habilitación guardada. Econtrato: econtrato-alba.pdf")).toBeInTheDocument();
    expect(repo.crear.mock.calls[0][0].econtrato).toBe(archivo);
  });

  it("muestra el cargador de FLIT mientras sube", async () => {
    await abrir(repoFalso(() => new Promise<Habilitacion>(() => {})));
    llenar();
    soltar(pdf());
    guardar();
    expect(await screen.findByRole("status", { name: "Subiendo el econtrato…" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Habilitar al cliente" })).toHaveAttribute("aria-busy", "true");
  });

  it.each([
    ["no es PDF", pdf("contrato.docx"), "Formato no admitido. Usa .pdf."],
    ["pesa más de 5 MB", pdf("grande.pdf", 5 * 1024 * 1024 + 1), "El archivo supera el tamaño máximo de 5 MB."],
    ["está vacío", pdf("vacio.pdf", 0), "El archivo está vacío. Elige otro PDF."],
  ])("rechaza el archivo que %s y no lo carga", async (_caso, archivo, mensaje) => {
    await abrir(repoFalso());
    soltar(archivo);
    expect(await screen.findByText(mensaje)).toBeInTheDocument();
    expect(screen.queryByText("Econtrato cargado.")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Quitar archivo" })).not.toBeInTheDocument();
  });

  it("al quitar el archivo el campo queda vacío y guarda sin econtrato", async () => {
    const repo = repoFalso();
    await abrir(repo);
    llenar();
    soltar(pdf());
    fireEvent.click(screen.getByRole("button", { name: "Quitar archivo" }));
    expect(screen.queryByText("econtrato-alba.pdf")).not.toBeInTheDocument();
    guardar();
    expect(await screen.findByText("Habilitación guardada sin econtrato.")).toBeInTheDocument();
    expect(repo.crear.mock.calls[0][0]).not.toHaveProperty("econtrato");
  });

  it.each([
    [400, { econtrato: ["El archivo no es un PDF válido."] }, "El archivo no es un PDF válido."],
    [403, undefined, /No tienes permiso/],
    [404, undefined, /No encontramos esa habilitación/],
    [409, undefined, /ya tiene habilitado este servicio/],
    [415, undefined, /no aceptó el formato/],
    [503, undefined, /almacén de archivos no responde/],
  ])("explica el error %i del servidor y no sale del formulario", async (status, errores, mensaje) => {
    await abrir(
      repoFalso(async () => {
        throw new ApiError(status, "detalle técnico", undefined, errores);
      }),
    );
    llenar();
    soltar(pdf());
    guardar();
    expect(await screen.findByText(mensaje)).toBeInTheDocument();
    expect(push).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole("button", { name: "Quitar archivo" })).toBeInTheDocument());
  });

  it("con archivo envía multipart con los campos del contrato; sin archivo, JSON", async () => {
    const fetchFalso = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({}), { status: 201 }));
    vi.stubGlobal("fetch", fetchFalso);
    const datos = { tenantId: CLIENTE, nombreCliente: "Empresa Demo", servicio: "srv-001", precio: 900.5, cupo: 100, inicio: "2026-12-21", fin: null, correoAvisos: "" };

    await habilitaciones.crear({ ...datos, econtrato: pdf() });
    const conArchivo = fetchFalso.mock.calls[0][1]!;
    const cuerpo = conArchivo.body as FormData;
    expect(conArchivo.headers).toBeUndefined();
    expect(cuerpo.get("precio")).toBe("900.5");
    expect(cuerpo.has("fin")).toBe(false);
    expect((cuerpo.get("econtrato") as File).name).toBe("econtrato-alba.pdf");

    await habilitaciones.crear(datos);
    expect(fetchFalso.mock.calls[1][1]!.headers).toEqual({ "Content-Type": "application/json" });
    expect(JSON.parse(fetchFalso.mock.calls[1][1]!.body as string)).toEqual(datos);
  });
});
