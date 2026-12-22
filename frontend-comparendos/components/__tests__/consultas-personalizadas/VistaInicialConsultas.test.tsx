// HU #15220: con qué abre Reportes › Consultas (columnas y «Activo es Sí») y qué pasa al quitarlo, recargar, compartir o
// empezar de cero. Pasa por la página real y por el cliente real contra el simulador del servidor.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { SesionComparendos } from "@/lib/sesion";

const sesion = vi.hoisted(() => ({ actual: null as SesionComparendos | null }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: sesion.actual, cargando: false, error: null }),
}));
vi.mock("next/navigation", async () => await import("./mockNavegacion"));

import Page from "@/app/(app)/reportes/consultas/page";
import { COMPARENDO_DEFAULT_COLUMNS, COMPARENDO_PRESETS, comparendoColumns } from "@/components/consultas-personalizadas/comparendo-columns";
import { decodeDefinition, encodeDefinition } from "@/components/consultas-personalizadas/link-state";
import type { QueryDefinition } from "@/lib/api/consultas-personalizadas";
import { reiniciarNavegacion } from "./mockNavegacion";
import { fila, instalarServidor, type Peticion } from "./mockServidor";

const ACTIVO = { fieldId: "activo", operator: "es_alguno", values: ["true"] };
const ENCABEZADOS = [
  "No. comparendo", "Placa", "Infracción", "Organismo de tránsito", "Imposición", "Valor total", "Fuente", "Ventana de descuento",
  "Fin del descuento", "Plazo legal", "Etapa en SIMIT", "Estado de gestión", "Estado DP",
];
const BASICA_VIEJA = ["numero", "placa", "codigoInfraccion", "organismoNombre", "fechaImposicion", "valorTotal", "estadoLegal", "estadoGestion", "dpEstado"];
const PLAZOS_VIEJO = ["numero", "placa", "fechaImposicion", "fechaNotificacion", "fechaLimiteGestion", "fechaFinDescuento50", "fechaFinDescuento25", "fechaCaducidad", "fechaPrescripcion", "estadoLegal", "valorTotal"];

const deEmpresa: SesionComparendos = {
  usuario: { id: "u", email: "g@x", esSuperAdmin: false },
  permisos: ["comparendos.reportes.consultas"],
  empresa: { id: "mia", nombre: "Mi empresa", capacidades: { derechosPeticion: true, consultaContraventor: true, cambioContraventor: true, ocr: true, reportes: true } },
};
const superAdmin: SesionComparendos = { usuario: { id: "u", email: "s@x", esSuperAdmin: true }, permisos: [], empresa: null };

const corridas = (p: Peticion[]) => p.filter((x) => x.ruta === "/run").map((x) => x.cuerpo as QueryDefinition);
const encabezados = () => within(screen.getByTestId("cmp-query-tabla")).getAllByRole("columnheader").map((h) => h.textContent);
const q = () => new URLSearchParams(window.location.search).get("q");

/** Abre la página como en una carga nueva: `window.location` se conserva, el estado de React no. */
async function abrir() {
  cleanup();
  reiniciarNavegacion();
  const servidor = instalarServidor();
  render(<Page />);
  await screen.findByTestId("cmp-query-tabla");
  return servidor;
}

beforeEach(() => {
  sesion.actual = deEmpresa;
  window.localStorage.clear();
  window.history.replaceState(null, "", "/reportes/consultas");
});
afterEach(() => {
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("cmp-query · columnas al abrir", () => {
  it("cmp-query: abre con las 13 columnas del contrato, en ese orden y sin «Estado legal»", async () => {
    await abrir();
    expect(encabezados()).toEqual(ENCABEZADOS);
    expect(COMPARENDO_DEFAULT_COLUMNS).toEqual([
      "numero", "placa", "codigoInfraccion", "organismoNombre", "fechaImposicion", "valorTotal", "fuente", "ventanaDescuento",
      "finDescuentoVigente", "plazoLegal", "etapaSimit", "estadoGestion", "dpEstado",
    ]);
  });

  it("cmp-query: «Estado legal» sigue disponible en el selector de columnas y como filtro", async () => {
    await abrir();
    fireEvent.click(screen.getByTestId("cmp-query-column-picker"));
    fireEvent.click(within(screen.getByTestId("cmp-query-column-picker-panel")).getByRole("checkbox", { name: "Estado legal" }));
    expect(encabezados()).toContain("Estado legal");
    fireEvent.click(screen.getByTestId("cmp-query-agregar-filtro"));
    expect(within(screen.getByTestId("cmp-query-campos")).getByRole("button", { name: "Estado legal" })).toBeInTheDocument();
  });

  it("cmp-query: las columnas nuevas se pintan con la insignia de la bandeja; sin plazo legal dice «—»", async () => {
    await abrir();
    const filas = within(screen.getByTestId("cmp-query-tabla")).getAllByRole("row").slice(1);
    const celda = (f: number, titulo: string) => within(filas[f]).getAllByRole("cell")[ENCABEZADOS.indexOf(titulo)];
    const insignia = (f: number, titulo: string) => within(celda(f, titulo)).getByRole("status");
    expect(insignia(0, "Fuente")).toHaveTextContent("Municipal");
    expect(insignia(1, "Fuente")).toHaveTextContent("SIMIT");
    expect(insignia(0, "Ventana de descuento")).toHaveAttribute("data-tono", "success");
    expect(insignia(1, "Ventana de descuento")).toHaveAttribute("data-tono", "danger");
    expect(celda(0, "Fin del descuento")).toHaveTextContent(/05.*nov.*2026/);
    expect(celda(1, "Fin del descuento")).toHaveTextContent("—");
    expect(celda(0, "Plazo legal")).toHaveTextContent(/^—$/);
    // Con el formato de fecha de la bandeja, no el texto que manda el servidor para el Excel.
    expect(insignia(1, "Plazo legal")).toHaveTextContent(/Caducado el 28.*oct.*2026/);
    expect(insignia(1, "Plazo legal")).toHaveAttribute("data-tono", "danger");
    expect(insignia(1, "Etapa en SIMIT")).toHaveTextContent("Cobro coactivo");
  });

  it("cmp-query: sin los campos nuevos del servidor dicen «—» y van vacías al Excel", () => {
    const { fuente: _f, finDescuentoVigente: _d, plazoLegal: _p, ...sinNuevos } = fila({ id: "x", numero: "1" });
    void [_f, _d, _p];
    for (const id of ["fuente", "finDescuentoVigente", "plazoLegal"]) {
      const c = comparendoColumns([], { conEmpresa: false }).find((x) => x.id === id)!;
      expect(c.value(sinNuevos)).toBe("—");
      expect(c.raw!(sinNuevos)).toBeNull();
    }
  });

  it("cmp-query: al Excel van con su valor: etiqueta de la fuente, fecha como fecha y plazo legal", () => {
    const celda = (id: string, f: Parameters<typeof fila>[0]) => comparendoColumns([], { conEmpresa: false }).find((c) => c.id === id)!.raw!(fila(f));
    expect(celda("fuente", { id: "x", numero: "1", fuente: "MigracionV1" })).toBe("V1");
    expect(celda("finDescuentoVigente", { id: "x", numero: "1", finDescuentoVigente: "2026-11-05" })).toEqual({ year: 2026, month: 11, day: 5 });
    const plazo = celda("plazoLegal", { id: "x", numero: "1", estadoLegal: "Prescrito", fechaPrescripcion: "2026-10-28" }) as string;
    expect(plazo).toMatch(/^Prescrito el 28/);
    // Con «Etapa en SIMIT» al lado, un texto más largo que la columna saldría cortado.
    expect(comparendoColumns([], { conEmpresa: false }).find((c) => c.id === "plazoLegal")!.width).toBeGreaterThanOrEqual(plazo.length);
  });

  it("cmp-query: el preset «Plazos» lleva «Plazo legal» en lugar de «Estado legal»", async () => {
    await abrir();
    fireEvent.click(screen.getByRole("button", { name: "Plazos" }));
    // Escrita a mano, en el orden en que se pinta: si el preset perdiera otra columna, también se nota.
    expect(encabezados()).toEqual([
      "No. comparendo", "Placa", "Imposición", "Notificación", "Límite de gestión", "Fin del descuento 50 %", "Fin del descuento 25 %",
      "Caducidad", "Prescripción", "Valor total", "Plazo legal",
    ]);
    expect(screen.getByRole("button", { name: "Plazos" })).toHaveAttribute("aria-pressed", "true");
  });
});

describe("cmp-query · selección de columnas guardada en el navegador", () => {
  const PLAZOS = COMPARENDO_PRESETS.find((p) => p.id === "plazos")!.columns;
  const rotulos = (ids: string[]) => comparendoColumns([], { conEmpresa: true }).filter((c) => ids.includes(c.id)).map((c) => c.label);

  // Con y sin Empresa: cada caso con la sesión que usa esa clave.
  for (const { quien, actual, clave, empresa } of [
    { quien: "empresa", actual: deEmpresa, clave: "flit-cmp-consultas-columnas", empresa: [] as string[] },
    { quien: "«Todas las empresas»", actual: superAdmin, clave: "flit-cmp-consultas-columnas-todas", empresa: ["empresaNombre"] },
  ]) {
    const conGuardadas = async (ids: string[]) => {
      sesion.actual = actual;
      window.localStorage.setItem(clave, JSON.stringify(ids));
      await abrir();
    };

    it(`cmp-query: ${quien} · la «Básica» anterior (en cualquier orden) abre con las columnas nuevas`, async () => {
      await conGuardadas([...BASICA_VIEJA, ...empresa].reverse());
      expect(encabezados()).toEqual(rotulos([...empresa, ...COMPARENDO_DEFAULT_COLUMNS]));
    });

    it(`cmp-query: ${quien} · el «Plazos» anterior abre con el «Plazos» nuevo`, async () => {
      await conGuardadas([...empresa, ...PLAZOS_VIEJO]);
      expect(encabezados()).toEqual(rotulos([...empresa, ...PLAZOS]));
      expect(encabezados()).toContain("Plazo legal");
    });

    // Todas llevan «Estado legal» y se parecen a un preset anterior; con una columna de diferencia ya las eligió la persona.
    it.each([
      ["una columna más", [...BASICA_VIEJA, "titular"]],
      ["una columna menos", BASICA_VIEJA.filter((id) => id !== "placa")],
      ["una columna cambiada por otra", [...BASICA_VIEJA.filter((id) => id !== "placa"), "titular"]],
      ["«Plazos» con una columna cambiada", [...PLAZOS_VIEJO.filter((id) => id !== "placa"), "titular"]],
    ])(`cmp-query: ${quien} · una selección propia se conserva (%s)`, async (_caso, ids) => {
      const propia = [...empresa, ...ids];
      await conGuardadas(propia);
      expect(encabezados()).toEqual(rotulos(propia));
      expect(encabezados()).toContain("Estado legal");
    });
  }
});

describe("cmp-query · abre con «Activo es Sí»", () => {
  it.each([["empresa", deEmpresa], ["«Todas las empresas»", superAdmin]])("cmp-query: %s · pide solo los activos de los últimos 30 días y no ensucia la dirección", async (_quien, actual) => {
    sesion.actual = actual;
    const { peticiones } = await abrir();
    expect(await screen.findByText("Activo es Sí")).toBeInTheDocument();
    // Una sola consulta, y ya con la condición: nunca sale antes una sin filtrar.
    expect(corridas(peticiones)).toEqual([{ fechas: { campo: "imposicion", preset: "ultimos_30" }, condiciones: [ACTIVO], columnas: [] }]);
    expect(q()).toBeNull();
  });

  it("cmp-query: al quitar «Activo» consulta todos, y al recargar sigue quitado", async () => {
    const { peticiones } = await abrir();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro activo" }));
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
    await waitFor(() => expect(corridas(peticiones).at(-1)!.condiciones).toEqual([]));
    expect(decodeDefinition(q()!)!.condiciones).toEqual([]);

    const recargada = await abrir();
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
    expect(corridas(recargada.peticiones).map((d) => d.condiciones)).toEqual([[]]);
  });

  it("cmp-query: el enlace copiado sin «Activo» abre sin «Activo»", async () => {
    const escribir = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", { value: { writeText: escribir }, configurable: true });
    await abrir();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro activo" }));
    fireEvent.click(screen.getByTestId("cmp-query-enlace"));
    await waitFor(() => expect(escribir).toHaveBeenCalled());
    window.history.replaceState(null, "", escribir.mock.calls[0][0] as string);
    const { peticiones } = await abrir();
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
    expect(corridas(peticiones).map((d) => d.condiciones)).toEqual([[]]);
  });

  it("cmp-query: cambiar solo la fecha del rango también sobrevive a recargar", async () => {
    await abrir();
    fireEvent.change(screen.getByTestId("cmp-query-campo-fecha"), { target: { value: "notificacion" } });
    await waitFor(() => expect(q()).not.toBeNull());
    await abrir();
    expect(screen.getByTestId("cmp-query-campo-fecha")).toHaveValue("notificacion");
    expect(await screen.findByText("Activo es Sí")).toBeInTheDocument();
  });

  it("cmp-query: un enlace viejo sin «Activo» sigue mostrando todos", async () => {
    const viejo: QueryDefinition = { fechas: { campo: "imposicion", preset: "ultimos_90" }, condiciones: [], columnas: [] };
    window.history.replaceState(null, "", `/reportes/consultas?q=${encodeURIComponent(encodeDefinition(viejo))}`);
    const { peticiones } = await abrir();
    expect(corridas(peticiones)).toEqual([viejo]);
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
  });

  it("cmp-query: una consulta guardada sin «Activo» se ejecuta tal cual, sin agregárselo", async () => {
    const { peticiones } = await abrir();
    fireEvent.click(await screen.findByTestId("cmp-query-guardada-mia-1"));
    await waitFor(() => expect(corridas(peticiones).at(-1)!.condiciones).toEqual([{ fieldId: "placa", operator: "es_alguno", values: ["ABC123"] }]));
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
  });

  it("cmp-query: una consulta guardada sin ninguna condición también muestra todos", async () => {
    const { peticiones } = await abrir();
    fireEvent.click(await screen.findByTestId("cmp-query-guardada-c0000000-0000-4000-8000-000000000001"));
    await waitFor(() => expect(corridas(peticiones).at(-1)).toMatchObject({ fechas: { campo: "limite_gestion", preset: "proximos_30" }, condiciones: [] }));
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
  });
});

describe("cmp-query · «Empezar de cero»", () => {
  const nueva = () => fireEvent.click(screen.getByTestId("cmp-query-nueva"));
  const confirmacion = () => screen.queryByTestId("cmp-query-limpiar-confirmar");

  it("cmp-query: desde la vista inicial no pide confirmación y se queda con «Activo es Sí»", async () => {
    await abrir();
    nueva();
    expect(confirmacion()).not.toBeInTheDocument();
    expect(await screen.findByText("Activo es Sí")).toBeInTheDocument();
  });

  it("cmp-query: con «Activo» quitado pide confirmación y vuelve con «Activo es Sí»", async () => {
    await abrir();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro activo" }));
    nueva();
    expect(confirmacion()).toBeInTheDocument();
    fireEvent.click(screen.getByTestId("cmp-query-limpiar-confirmar-si"));
    expect(await screen.findByText("Activo es Sí")).toBeInTheDocument();
    await waitFor(() => expect(q()).toBeNull());
  });

  it("cmp-query: volver de «Personalizado» a «Últimos 30 días» es estar otra vez en la vista inicial", async () => {
    await abrir();
    const periodo = screen.getByTestId("cmp-query-preset");
    fireEvent.change(periodo, { target: { value: "personalizado" } });
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-10-01" } });
    fireEvent.change(periodo, { target: { value: "ultimos_30" } });
    await waitFor(() => expect(q()).toBeNull());
    nueva();
    expect(confirmacion()).not.toBeInTheDocument();
  });
});

describe("cmp-query · la etiqueta antes de que llegue el catálogo", () => {
  it("cmp-query: dice «Activo es Sí», no el identificador, y tocarla no rompe la pantalla ni abre el editor después", async () => {
    const { fetchMock } = instalarServidor();
    const original = fetchMock.getMockImplementation()!;
    let llegaElCatalogo = () => {};
    const catalogo = new Promise<void>((resolver) => (llegaElCatalogo = resolver));
    fetchMock.mockImplementation((entrada, init) => (String(entrada).includes("/fields") ? catalogo.then(() => original(entrada, init)) : original(entrada, init)));
    render(<Page />);
    const ficha = screen.getByTestId("cmp-query-chip-activo");
    expect(ficha).toHaveTextContent("Activo es Sí");
    fireEvent.click(ficha);
    expect(screen.queryByTestId("cmp-query-editor-activo")).not.toBeInTheDocument();
    llegaElCatalogo();
    // El catálogo ya está: «Estado de gestión» usa sus etiquetas. El editor no salió solo, y ahora sí se abre.
    expect(await screen.findByText("Todavía sin gestión")).toBeInTheDocument();
    expect(screen.queryByTestId("cmp-query-editor-activo")).not.toBeInTheDocument();
    fireEvent.click(ficha);
    expect(screen.getByTestId("cmp-query-editor-activo")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro activo" }));
    expect(screen.queryByTestId("cmp-query-chip-activo")).not.toBeInTheDocument();
  });
});
