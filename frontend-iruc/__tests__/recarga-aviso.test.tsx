import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { RecargaHabilitacion } from "@/components/habilitaciones/RecargaHabilitacion";
import { ApiError } from "@/lib/api";
import { habilitaciones, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import type { DestinatarioAviso, Habilitacion } from "@/lib/habilitaciones/tipos";

const OPERACIONES = "operaciones@alba.test";
const FINANZAS = "finanzas@alba.test";

const HABILITACION: Habilitacion = {
  id: "h1",
  tenantId: "t1",
  cliente: "Flota del Alba",
  servicioCodigo: "srv-001",
  servicioNombre: "Consulta de ficha local",
  precio: 900,
  moneda: "COP",
  cupoTotal: 10,
  consumido: 2,
  restante: 8,
  porcentaje: 20,
  estado: "Activa",
  saldoAFavor: 0,
  inicio: "2026-01-01",
  fin: null,
  campoConsulta: "Placa",
  claveConsulta: "placa",
  camposRespuesta: [],
};

function repoCon(sugeridos: DestinatarioAviso[] = [OPERACIONES, FINANZAS].map((correo) => ({ correo, marcado: true }))) {
  return {
    listar: vi.fn(async () => [HABILITACION]),
    listarPropias: async () => [],
    clientes: async () => [],
    servicios: async () => [],
    crear: async () => HABILITACION,
    agregarEcontrato: async () => HABILITACION,
    descargarEcontrato: async () => new ArrayBuffer(0),
    recargar: vi.fn(async () => ({
      valorPagado: 9000,
      precioUnitario: 900,
      cuposSumados: 10,
      cupoTotal: 20,
      saldoAFavor: 0,
      cliente: "Flota del Alba",
      mensaje: "Se avisó la recarga de Flota del Alba",
    })),
    destinatarios: vi.fn(async () => sugeridos),
    cambiarEstado: async () => undefined,
    preciosDe: async () => ({ pactado: null, costoBase: null }),
  } satisfies HabilitacionesRepositorio;
}

async function abrir(repo: HabilitacionesRepositorio) {
  render(<RecargaHabilitacion habilitacionId="h1" repo={repo} />);
  fireEvent.change(await screen.findByLabelText("¿Cuánto pagó el cliente?"), { target: { value: "9000" } });
  await waitFor(() => expect(screen.queryByText("Buscando destinatarios…")).not.toBeInTheDocument());
}

const guardar = () => fireEvent.click(screen.getByRole("button", { name: "Aplicar recarga al cupo" }));
const casilla = (correo: string) => screen.getByRole("checkbox", { name: correo });

function agregar(correo: string) {
  fireEvent.change(screen.getByLabelText("Otro correo"), { target: { value: correo } });
  fireEvent.click(screen.getByRole("button", { name: "Agregar" }));
}

describe("Recargar cupo: destinatarios del aviso (HU #15187)", () => {
  it("por defecto muestra los sugeridos marcados y cuántos se avisan", async () => {
    await abrir(repoCon());
    expect(screen.getByRole("heading", { name: "¿A quién avisamos de esta recarga?" })).toBeInTheDocument();
    expect(casilla(OPERACIONES)).toBeChecked();
    expect(casilla(FINANZAS)).toBeChecked();
    expect(within(screen.getByRole("complementary", { name: "Así quedará" })).getByText("Aviso a 2 destinatarios")).toBeInTheDocument();
    expect(screen.getByText(/aparte del aviso de cupo al 80 % y al 100 %/)).toBeInTheDocument();
  });

  it("sin destinatario informa y no hace la recarga", async () => {
    const repo = repoCon();
    await abrir(repo);
    fireEvent.click(casilla(OPERACIONES));
    fireEvent.click(casilla(FINANZAS));
    guardar();
    expect(screen.getByRole("alert")).toHaveTextContent("Elija al menos un destinatario.");
    expect(repo.recargar).not.toHaveBeenCalled();
  });

  it("con un destinatario marcado envía solo ese e informa que se avisó", async () => {
    const repo = repoCon();
    await abrir(repo);
    fireEvent.click(casilla(FINANZAS));
    expect(screen.getByText("Aviso a 1 destinatario")).toBeInTheDocument();
    guardar();
    expect(await screen.findByText("Se avisó la recarga de Flota del Alba")).toBeInTheDocument();
    expect(repo.recargar).toHaveBeenCalledWith("h1", 9000, [OPERACIONES]);
  });

  it("un correo válido agregado a mano queda como ficha marcada y se envía", async () => {
    const repo = repoCon([]);
    await abrir(repo);
    expect(screen.getByText(/No hay correos sugeridos/)).toBeInTheDocument();
    agregar("  Gerencia@Alba.test ");
    expect(casilla("gerencia@alba.test")).toBeChecked();
    expect(screen.getByLabelText("Otro correo")).toHaveValue("");
    guardar();
    await waitFor(() => expect(repo.recargar).toHaveBeenCalledWith("h1", 9000, ["gerencia@alba.test"]));
  });

  it("rechaza un correo mal formado con un mensaje claro", async () => {
    await abrir(repoCon());
    agregar("gerencia@alba");
    expect(screen.getByRole("alert")).toHaveTextContent("Escriba un correo válido");
    expect(screen.getAllByRole("checkbox")).toHaveLength(2);
    expect(screen.getByLabelText("Otro correo")).toHaveAttribute("aria-invalid", "true");
  });

  it("si fallan los sugeridos deja reintentar", async () => {
    const repo = repoCon();
    repo.destinatarios.mockRejectedValueOnce(new Error("red"));
    await abrir(repo);
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("checkbox", { name: OPERACIONES })).toBeChecked();
  });

  it("no deja pasar de 10 destinatarios", async () => {
    const repo = repoCon(Array.from({ length: 10 }, (_, i) => ({ correo: `c${i}@alba.test`, marcado: true })));
    await abrir(repo);
    agregar("once@alba.test");
    guardar();
    expect(screen.getByRole("alert")).toHaveTextContent("Máximo 10 destinatarios.");
    expect(repo.recargar).not.toHaveBeenCalled();
  });

  it("muestra el error de destinatarios que devuelve el backend", async () => {
    const repo = repoCon();
    repo.recargar.mockRejectedValueOnce(
      new ApiError(400, "Validación", undefined, { destinatarios: ["El destinatario 2 no es un correo válido."] }),
    );
    await abrir(repo);
    guardar();
    expect(await screen.findByRole("alert")).toHaveTextContent("El destinatario 2 no es un correo válido.");
  });

  it("consume los endpoints de la habilitación con el contrato de #15185 y #15186", async () => {
    const fetchFalso = vi.fn(async () => new Response(JSON.stringify({ destinatarios: [] }), { status: 200 }));
    vi.stubGlobal("fetch", fetchFalso);
    await habilitaciones.destinatarios("h1");
    await habilitaciones.recargar("h1", 9000, [OPERACIONES]);
    expect(fetchFalso).toHaveBeenNthCalledWith(1, "/api/v1/iruc/habilitaciones/h1/recargas/destinatarios", expect.objectContaining({ method: "GET" }));
    expect(fetchFalso).toHaveBeenNthCalledWith(
      2,
      "/api/v1/iruc/habilitaciones/h1/recargas",
      expect.objectContaining({ method: "POST", body: JSON.stringify({ valor: 9000, destinatarios: [OPERACIONES] }) }),
    );
    vi.unstubAllGlobals();
  });
});
