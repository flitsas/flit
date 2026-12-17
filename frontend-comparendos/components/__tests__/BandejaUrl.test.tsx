import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, render, screen } from "@testing-library/react";
import Bandeja from "@/app/(app)/bandeja/page";
import { ToastProvider } from "@/components/Toast";

// rex-review S1 🟡3: la bandeja se rearma cuando su URL cambia por otra vía (dock, Inicio) y no con su propio eco.
// La API está simulada: nada sale a la red.
let qs = "";
const replace = vi.fn();
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(qs),
  useRouter: () => ({ replace, push: vi.fn() }),
}));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.bandeja.ver"], empresa: { id: "e1", nombre: "Empresa", capacidades: {} } }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
}));

const listas = () => apiFetch.mock.calls.filter(([r]) => r === "/comparendos").length;
const montar = () => render(<ToastProvider><Bandeja /></ToastProvider>);
const navegar = async (nueva: string, vista: ReturnType<typeof montar>) => {
  qs = nueva;
  await act(async () => vista.rerender(<ToastProvider><Bandeja /></ToastProvider>));
};

beforeEach(() => {
  qs = "";
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/comparendos") return Promise.resolve({ items: [], total: 0 });
    if (ruta === "/comparendos/contadores") return Promise.resolve({ estadosLegales: {}, proximosAVencer: 0, sinContraventor: 0, rechazadosOt: 0 });
    return Promise.resolve([]);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  replace.mockReset();
});

describe("bandeja con su estado en la URL", () => {
  it("mientras carga dice «Cargando la bandeja»", async () => {
    apiFetch.mockImplementation(() => new Promise(() => {}));
    await act(async () => { montar(); });
    expect(screen.getByText("Cargando la bandeja")).toBeInTheDocument();
  });

  it("si la bandeja no carga muestra el título, el mensaje y «Reintentar», que la vuelve a pedir con el mismo filtro", async () => {
    qs = "sinRespuestaFueraDePlazo=true";
    let falla = true;
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos") return falla ? Promise.reject(new Error("El servicio de comparendos no respondió. Intenta de nuevo en un momento.")) : Promise.resolve({ items: [], total: 0 });
      if (ruta === "/comparendos/contadores") return Promise.resolve({ estadosLegales: {}, proximosAVencer: 0, sinContraventor: 0, rechazadosOt: 0 });
      return Promise.resolve([]);
    });
    await act(async () => { montar(); });
    expect(await screen.findByText("No se pudo cargar la bandeja")).toBeInTheDocument();
    expect(screen.getByText("El servicio de comparendos no respondió. Intenta de nuevo en un momento.")).toBeInTheDocument();
    falla = false;
    await act(async () => screen.getByRole("button", { name: "Reintentar" }).click());
    expect(screen.queryByText("No se pudo cargar la bandeja")).toBeNull();
    const ultima = apiFetch.mock.calls.filter(([r]) => r === "/comparendos").at(-1)!;
    expect(ultima[1].query).toMatchObject({ sinRespuestaFueraDePlazo: true });
  });

  it("restaura el plazo vencido con búsqueda y página al regresar, lo comparte con contadores y permite quitarlo", async () => {
    qs = "buscar=AAA123&sinRespuestaFueraDePlazo=true&pagina=3";
    let vista!: ReturnType<typeof montar>;
    await act(async () => { vista = montar(); });
    expect(await screen.findByText("Sin respuesta fuera de plazo")).toBeInTheDocument();
    for (const ruta of ["/comparendos", "/comparendos/contadores"]) {
      expect(apiFetch.mock.calls.find(([r]) => r === ruta)?.[1].query).toMatchObject({ buscar: "AAA123", sinRespuestaFueraDePlazo: true });
    }
    expect(apiFetch.mock.calls.find(([r]) => r === "/comparendos")?.[1].query.pagina).toBe(3);
    await navegar("", vista);
    await navegar("buscar=AAA123&sinRespuestaFueraDePlazo=true&pagina=3", vista);
    expect(await screen.findByText("Sin respuesta fuera de plazo")).toBeInTheDocument();
    await act(async () => screen.getByRole("button", { name: "Quitar filtro Sin respuesta fuera de plazo" }).click());
    expect(screen.queryByText("Sin respuesta fuera de plazo")).toBeNull();
    const ultima = apiFetch.mock.calls.filter(([r]) => r === "/comparendos").at(-1)!;
    expect(ultima[1].query).toMatchObject({ buscar: "AAA123", pagina: 1 });
    expect(ultima[1].query.sinRespuestaFueraDePlazo).toBeUndefined();
    expect(replace.mock.calls.at(-1)?.[0]).toBe("/bandeja?buscar=AAA123");
  });

  it("tras filtrar, el dock (/bandeja) la rearma limpia, y un enlace con la query vieja la vuelve a filtrar", async () => {
    qs = "pagado=false";
    let vista!: ReturnType<typeof montar>;
    await act(async () => {
      vista = montar();
    });
    expect(await screen.findByText("Sin pago")).toBeInTheDocument();
    await navegar("", vista);
    expect(screen.queryByText("Sin pago")).toBeNull();
    await navegar("pagado=false", vista);
    expect(await screen.findByText("Sin pago")).toBeInTheDocument();
  });

  it("su propio eco no la rearma ni vuelve a pedir la lista", async () => {
    let vista!: ReturnType<typeof montar>;
    await act(async () => {
      vista = montar();
    });
    const chip = await screen.findByRole("button", { name: "Sin gestión" });
    await act(async () => chip.click());
    expect(replace).toHaveBeenLastCalledWith("/bandeja?sinGestion=true", { scroll: false });
    const antes = listas();
    // Lo que la bandeja escribió vuelve como params: es su eco y no debe rearmarla.
    await navegar("sinGestion=true", vista);
    expect(listas()).toBe(antes);
    expect(screen.getByRole("button", { name: "Sin gestión" })).toHaveAttribute("aria-pressed", "true");
    // Y después el dock lleva a /bandeja sin query: la bandeja se rearma limpia (hallazgo del rex-review).
    await navegar("", vista);
    expect(screen.getByRole("button", { name: "Sin gestión" })).toHaveAttribute("aria-pressed", "false");
  });

  it("HU #14977: abre con los filtros de una cifra de Reportes, los manda a la API y avisa de dónde viene hasta que se cambian", async () => {
    qs = "codigoInfraccion=D02,C35&pagado=false&sinDpFavorable=true&mismoConductorQue=3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11&origen=reportes";
    await act(async () => {
      montar();
    });
    expect(await screen.findByText("Viene filtrada desde Reportes")).toBeInTheDocument();
    const [, opciones] = apiFetch.mock.calls.find(([r]) => r === "/comparendos")!;
    expect(opciones.query).toMatchObject({
      codigoInfraccion: "D02,C35",
      pagado: "false",
      sinDpFavorable: true,
      mismoConductorQue: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11",
    });
    // El origen no es un filtro: no viaja a la API.
    expect(opciones.query).not.toHaveProperty("origen");
    expect(screen.getByText("Mismo conductor")).toBeInTheDocument();
    // Al quitar un filtro el número ya no es el de la cifra: el aviso se va y la URL deja de decir el origen.
    await act(async () => screen.getByRole("button", { name: "Quitar filtro Infracción D02, C35" }).click());
    expect(screen.queryByText("Viene filtrada desde Reportes")).toBeNull();
    expect(replace.mock.calls.at(-1)?.[0]).not.toContain("origen=");
    const ultima = apiFetch.mock.calls.filter(([r]) => r === "/comparendos").at(-1)!;
    expect(ultima[1].query.codigoInfraccion).toBeUndefined();
    expect(ultima[1].query.sinDpFavorable).toBe(true);
  });
});
