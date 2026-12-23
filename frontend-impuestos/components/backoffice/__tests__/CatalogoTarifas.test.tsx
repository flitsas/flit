import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { CatalogoTarifasBackoffice, PestanasBackoffice } from "@/components/backoffice/CatalogoTarifas";
import type { EstadoSesion } from "@/components/ImpuestosShell";

// Uso de ejemplo: <CatalogoTarifasBackoffice /> en /backoffice/tarifas (solo Super Admin, G1). Selector de año, tabla
// editable de tramos (avaluoDesde, avaluoHasta, tarifaMilaje, fuente) y de beneficios, IPC por escenario y depreciación;
// «Guardar» hace PUT /backoffice/tarifas/{anio} y «Validar» POST …/validar (contrato impuestos.v1.yaml 1.4.0).

const replace = vi.fn();
let ruta = "/backoffice/tarifas";
vi.mock("next/navigation", () => ({
  usePathname: () => ruta,
  useRouter: () => ({ replace, push: vi.fn(), refresh: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

let estadoSesion: EstadoSesion;
vi.mock("@/components/ImpuestosShell", () => ({ useSesion: () => estadoSesion }));

const ANIO = new Date().getFullYear() + 1;

const catalogo = (extra: Record<string, unknown> = {}) => ({
  anio: ANIO,
  validado: false,
  validadoPor: null,
  validadoEn: null,
  tarifas: [
    { avaluoDesde: 0, avaluoHasta: 50000000, tarifaMilaje: 15, fuente: "Ordenanza 1" },
    { avaluoDesde: 50000000, avaluoHasta: null, tarifaMilaje: 25, fuente: "Ordenanza 1" },
  ],
  beneficios: [{ codigo: "ELEC", descripcion: "Vehículo eléctrico", porcentaje: 50, fuente: "Ley 1964" }],
  ipc: { optimista: 0.03, base: 0.04, conservador: 0.06 },
  depreciacion: 0.08,
  ...extra,
});

type Respuesta = Response | (() => Response) | Promise<Response>;
let respuestas: Record<string, Respuesta[]>;
let fetchMock: ReturnType<typeof vi.fn>;
const clave = (url: string, init?: RequestInit) => `${init?.method ?? "GET"} ${url.replace("/api/v1/impuestos", "")}`;

beforeEach(() => {
  replace.mockReset();
  ruta = "/backoffice/tarifas";
  estadoSesion = {
    sesion: {
      usuario: { id: "u-1", email: "nombre@empresa.com", nombre: "Persona Demo" },
      empresa: { id: "e-flit", nombre: "FLIT" },
      roles: [],
      permisos: [],
      esSuperAdmin: true,
      aprovisionamiento: null,
    },
    cargando: false,
    error: null,
    recargar: vi.fn(),
  };
  respuestas = {};
  fetchMock = vi.fn(async (url: string, init?: RequestInit) => {
    const k = clave(url, init);
    const cola = respuestas[k];
    const r = cola && cola.length > 1 ? cola.shift() : cola?.[0];
    if (!r) return Response.json(catalogo({ anio: Number(k.split("/")[3]) }));
    return typeof r === "function" ? r() : r;
  });
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

const llamadas = (metodo: string) =>
  fetchMock.mock.calls.filter(([, init]) => ((init as RequestInit | undefined)?.method ?? "GET") === metodo).map(([url, init]) => ({
    url: String(url),
    body: (init as RequestInit | undefined)?.body ? JSON.parse(String((init as RequestInit).body)) : undefined,
  }));

const error = (status: number, code: string, error: string) => () => Response.json({ code, error }, { status });

async function pintado() {
  render(<CatalogoTarifasBackoffice />);
  return screen.findByRole("table", { name: `Tramos de tarifa ${ANIO}` });
}

describe("Catálogo de tarifas — acceso", () => {
  it("quien no es Super Admin va a la 403 y no se pide el catálogo", async () => {
    estadoSesion = { ...estadoSesion, sesion: { ...estadoSesion.sesion!, esSuperAdmin: false, permisos: ["impuestos.backoffice.ver"] } };
    render(<CatalogoTarifasBackoffice />);
    await waitFor(() => expect(replace).toHaveBeenCalledWith("/403?code=SIN_PERMISO"));
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("Catálogo de tarifas — los cuatro estados", () => {
  it("cargando: muestra el loader mientras llega el GET", async () => {
    respuestas[`GET /backoffice/tarifas/${ANIO}`] = [new Promise<Response>(() => undefined)];
    render(<CatalogoTarifasBackoffice />);
    expect(await screen.findByText("Cargando catálogo de tarifas…")).toBeInTheDocument();
  });

  it("error: alerta con Reintentar, que vuelve a pedir el catálogo", async () => {
    respuestas[`GET /backoffice/tarifas/${ANIO}`] = [error(500, "X", "falla"), Response.json(catalogo())];
    render(<CatalogoTarifasBackoffice />);
    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent("No se pudo cargar el catálogo");
    fireEvent.click(within(alerta).getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("table", { name: `Tramos de tarifa ${ANIO}` })).toBeInTheDocument();
    expect(llamadas("GET")).toHaveLength(2);
  });

  it("vacío: sin tramos muestra el literal CATALOGO_VACIO y «Agregar tramo» abre la primera fila", async () => {
    respuestas[`GET /backoffice/tarifas/${ANIO}`] = [Response.json(catalogo({ tarifas: [], beneficios: [] }))];
    render(<CatalogoTarifasBackoffice />);
    expect(await screen.findByText("El catálogo no tiene tarifas.")).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole("button", { name: "Agregar tramo" })[0]);
    expect(screen.getByRole("table", { name: `Tramos de tarifa ${ANIO}` })).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: "Fuente del tramo 1" })).toHaveValue("");
  });

  it("lleno: tabla de tramos con sus columnas, valores editables y el estado «Sin validar» con texto", async () => {
    const tabla = await pintado();
    expect(within(tabla).getAllByRole("columnheader").map((th) => th.textContent)).toEqual([
      "Avalúo desde",
      "Avalúo hasta",
      "Tarifa por mil",
      "Fuente",
      "Acción",
    ]);
    expect(screen.getByRole("spinbutton", { name: "Avalúo desde del tramo 1" })).toHaveValue(0);
    expect(screen.getByRole("spinbutton", { name: "Avalúo hasta del tramo 2" })).toHaveValue(null);
    expect(screen.getByRole("spinbutton", { name: "Tarifa por mil del tramo 2" })).toHaveValue(25);
    expect(screen.getByText("Sin validar")).toBeInTheDocument();
    expect(screen.getByRole("table", { name: `Beneficios ${ANIO}` })).toBeInTheDocument();
    expect(screen.getByRole("spinbutton", { name: "Depreciación anual del avalúo" })).toHaveValue(0.08);
  });
});

describe("Catálogo de tarifas — selector de año", () => {
  it("cambiar el año pide el catálogo de ese año", async () => {
    await pintado();
    fireEvent.change(screen.getByRole("combobox", { name: "Año" }), { target: { value: String(ANIO + 1) } });
    expect(await screen.findByRole("table", { name: `Tramos de tarifa ${ANIO + 1}` })).toBeInTheDocument();
    expect(llamadas("GET").map((l) => l.url)).toContain(`/api/v1/impuestos/backoffice/tarifas/${ANIO + 1}`);
  });
});

describe("Catálogo de tarifas — edición y guardado (PUT)", () => {
  it("agregar y quitar tramos; Guardar envía CatalogoTarifasEntrada y avisa que queda sin validar", async () => {
    await pintado();
    fireEvent.click(screen.getByRole("button", { name: "Quitar tramo 2" }));
    fireEvent.click(screen.getByRole("button", { name: "Agregar tramo" }));
    fireEvent.change(screen.getByRole("spinbutton", { name: "Avalúo desde del tramo 2" }), { target: { value: "50000000" } });
    fireEvent.change(screen.getByRole("spinbutton", { name: "Tarifa por mil del tramo 2" }), { target: { value: "30" } });
    fireEvent.change(screen.getByRole("textbox", { name: "Fuente del tramo 2" }), { target: { value: "Ordenanza 2" } });
    respuestas[`PUT /backoffice/tarifas/${ANIO}`] = [Response.json(catalogo())];

    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));

    const [put] = llamadas("PUT");
    expect(put.url).toBe(`/api/v1/impuestos/backoffice/tarifas/${ANIO}`);
    expect(Object.keys(put.body).sort()).toEqual(["beneficios", "depreciacion", "ipc", "tarifas"]);
    expect(put.body.tarifas).toEqual([
      { avaluoDesde: 0, avaluoHasta: 50000000, tarifaMilaje: 15, fuente: "Ordenanza 1" },
      { avaluoDesde: 50000000, avaluoHasta: null, tarifaMilaje: 30, fuente: "Ordenanza 2" },
    ]);
    expect(put.body.beneficios).toEqual([{ codigo: "ELEC", descripcion: "Vehículo eléctrico", porcentaje: 50, fuente: "Ley 1964" }]);
    expect(await screen.findByRole("status")).toHaveTextContent(`Catálogo ${ANIO} guardado. Queda sin validar.`);
  });

  it("un tramo sin fuente no se envía: muestra «La fuente es obligatoria» y marca el campo", async () => {
    await pintado();
    fireEvent.change(screen.getByRole("textbox", { name: "Fuente del tramo 1" }), { target: { value: "" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("La fuente es obligatoria");
    expect(screen.getByRole("textbox", { name: "Fuente del tramo 1" })).toHaveAttribute("aria-invalid", "true");
    expect(llamadas("PUT")).toHaveLength(0);
  });

  it("un tramo sin tarifa no se envía: muestra el literal TARIFA_INVALIDA", async () => {
    await pintado();
    fireEvent.change(screen.getByRole("spinbutton", { name: "Tarifa por mil del tramo 1" }), { target: { value: "" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Una tarifa no es válida.");
    expect(llamadas("PUT")).toHaveLength(0);
  });

  it("el 400 del servidor se pinta con su literal (FUENTE_REQUERIDA / TARIFA_INVALIDA)", async () => {
    await pintado();
    respuestas[`PUT /backoffice/tarifas/${ANIO}`] = [error(400, "TARIFA_INVALIDA", "Una tarifa no es válida.")];
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Una tarifa no es válida.");
  });

  it("el 403 del servidor se pinta con el texto de sin permiso", async () => {
    await pintado();
    respuestas[`PUT /backoffice/tarifas/${ANIO}`] = [error(403, "SIN_PERMISO", "x")];
    fireEvent.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No tienes permiso para esta acción.");
  });
});

describe("Catálogo de tarifas — validar (POST …/validar)", () => {
  it("Validar muestra el resultado: «Validado» con quién y cuándo", async () => {
    await pintado();
    respuestas[`POST /backoffice/tarifas/${ANIO}/validar`] = [
      Response.json(catalogo({ validado: true, validadoPor: "Área tributaria", validadoEn: "2026-12-10T15:00:00Z" })),
    ];
    fireEvent.click(screen.getByRole("button", { name: "Validar" }));
    expect(llamadas("POST").map((l) => l.url)).toEqual([`/api/v1/impuestos/backoffice/tarifas/${ANIO}/validar`]);
    const aviso = await screen.findByRole("status");
    expect(aviso).toHaveTextContent(`Catálogo ${ANIO} validado.`);
    expect(screen.getByText("Validado")).toBeInTheDocument();
    expect(screen.getByText(/Área tributaria/)).toBeInTheDocument();
  });

  it("409 CATALOGO_VACIO se pinta con su literal", async () => {
    await pintado();
    respuestas[`POST /backoffice/tarifas/${ANIO}/validar`] = [error(409, "CATALOGO_VACIO", "El catálogo no tiene tarifas.")];
    fireEvent.click(screen.getByRole("button", { name: "Validar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("El catálogo no tiene tarifas.");
  });

  it("con cambios sin guardar, Validar queda deshabilitado y lo explica", async () => {
    await pintado();
    fireEvent.change(screen.getByRole("textbox", { name: "Fuente del tramo 1" }), { target: { value: "Ordenanza 1 bis" } });
    const validar = screen.getByRole("button", { name: "Validar" });
    expect(validar).toBeDisabled();
    expect(screen.getByText("Guarda los cambios antes de validar.")).toBeInTheDocument();
  });
});

describe("Pestañas del backoffice", () => {
  it("enlazan Compañías y Catálogo de tarifas y marcan la actual con aria-current", () => {
    render(<PestanasBackoffice />);
    const nav = screen.getByRole("navigation", { name: "Secciones del backoffice" });
    expect(within(nav).getByRole("link", { name: "Compañías" })).toHaveAttribute("href", "/backoffice/empresas");
    const tarifas = within(nav).getByRole("link", { name: "Catálogo de tarifas" });
    expect(tarifas).toHaveAttribute("href", "/backoffice/tarifas");
    expect(tarifas).toHaveAttribute("aria-current", "page");
  });
});
