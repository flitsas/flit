import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ListadoDiagnosticos } from "@/components/listado/ListadoDiagnosticos";
import { diagnostico, lista } from "@/lib/diagnosticos/__tests__/datosListado";
import { llamadas, simularApi } from "@/lib/tablero/__tests__/datos";
import { esperarCabecera12px, esperarTablaPorDefecto } from "@/components/comun/__tests__/tablaPorDefecto";
import {
  TABLA_MOVIL_CELL_CLS,
  TABLA_MOVIL_CELL_TITULO_CLS,
  TABLA_MOVIL_ROW_CLS,
  TABLA_MOVIL_TABLE_CLS,
  TABLA_MOVIL_TBODY_CLS,
  TABLA_MOVIL_THEAD_CLS,
} from "@flit/ui/table-styles";

// Uso de ejemplo: <ListadoDiagnosticos /> en el inicio (/). Lee los filtros de la URL (?desde=&hasta=&modo=&estado=&nombre=
// &pagina=), pide GET /diagnosticos con ellos y pinta la tabla; cambiar un filtro reescribe la URL con router.replace y
// vuelve a la página 1. Clic en una fila abre /diagnosticos/{id} (o /diagnosticos/{id}/carga si está sin lanzar).

const h = vi.hoisted(() => ({ replace: vi.fn(), push: vi.fn(), params: new URLSearchParams() }));
vi.mock("next/navigation", () => ({
  usePathname: () => "/diagnosticos",
  useSearchParams: () => h.params,
  useRouter: () => ({ replace: h.replace, push: h.push, refresh: vi.fn() }),
}));

beforeEach(() => {
  h.replace.mockReset();
  h.push.mockReset();
  h.params = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

const consultas = (fetchMock: { mock: { calls: unknown[][] } }) =>
  llamadas(fetchMock, "GET", "/diagnosticos").map(([u]) => Object.fromEntries(new URL(String(u), "http://localhost").searchParams));

const tabla = () => screen.findByRole("table", { name: "Diagnósticos de la compañía" });

describe("ListadoDiagnosticos — AC1: tabla con las columnas y la fila abre el tablero", () => {
  it("pinta ID, nombre, fecha (hora Colombia), tipo, trámite, estado y creador", async () => {
    const d = diagnostico(1);
    simularApi({ "GET /diagnosticos": () => Response.json(lista([d, diagnostico(2, { modo: "SIMPLE", tipo_tramite: null, estado: "COMPLETADO" })])) });
    render(<ListadoDiagnosticos />);

    const t = await tabla();
    const cabeceras = within(t).getAllByRole("columnheader").map((c) => c.textContent);
    expect(cabeceras).toEqual(["ID", "Nombre", "Creado", "Modalidad", "Tipo", "Trámite", "Estado", "Creador"]);
    within(t).getAllByRole("columnheader").forEach((c) => expect(c).toHaveAttribute("scope", "col"));

    const fila = within(t).getByRole("row", { name: /Flota de prueba 001/ });
    expect(within(fila).getByText("0192F0A1")).toBeInTheDocument();
    expect(within(fila).getByText("22/10/2026 09:00")).toBeInTheDocument();
    expect(within(fila).getByText("Con análisis")).toBeInTheDocument();
    expect(within(fila).getByText("TRASPASO")).toBeInTheDocument();
    expect(within(fila).getByText("En proceso")).toBeInTheDocument();
    expect(within(fila).getByText("Ana Prueba")).toBeInTheDocument();

    const simple = within(t).getByRole("row", { name: /Flota de prueba 002/ });
    expect(within(simple).getByText("Diagnóstico Simple")).toBeInTheDocument();
    expect(within(simple).getByText("Completado")).toBeInTheDocument();
    expect(within(simple).getByLabelText("Sin trámite")).toBeInTheDocument();
  });

  it("HU #14087 AC1: la columna «Modalidad» dice Express o Masivo según es_express y «Tipo» se conserva", async () => {
    simularApi({
      "GET /diagnosticos": () =>
        Response.json(lista([diagnostico(1, { es_express: true, nombre: "Express TST001" }), diagnostico(2, { es_express: false, modo: "SIMPLE", tipo_tramite: null })])),
    });
    render(<ListadoDiagnosticos />);
    const t = await tabla();
    const columnas = within(t).getAllByRole("columnheader").map((c) => c.textContent);
    const iModalidad = columnas.indexOf("Modalidad");
    const iTipo = columnas.indexOf("Tipo");
    expect(iModalidad).toBeGreaterThan(-1);
    expect(iTipo).toBeGreaterThan(-1);

    const express = within(t).getByRole("row", { name: /Express TST001/ });
    expect(within(express).getAllByRole("cell")[iModalidad]).toHaveTextContent(/^Express$/);
    expect(within(express).getAllByRole("cell")[iTipo]).toHaveTextContent("Con análisis");
    const masivo = within(t).getByRole("row", { name: /Flota de prueba 002/ });
    expect(within(masivo).getAllByRole("cell")[iModalidad]).toHaveTextContent(/^Masivo$/);
    expect(within(masivo).getAllByRole("cell")[iTipo]).toHaveTextContent("Diagnóstico Simple");
  });

  it("clic en la fila abre su tablero y el nombre es un enlace al tablero (Enter con el teclado)", async () => {
    const d = diagnostico(1);
    simularApi({ "GET /diagnosticos": () => Response.json(lista([d])) });
    render(<ListadoDiagnosticos />);
    const fila = within(await tabla()).getByRole("row", { name: /Flota de prueba 001/ });

    expect(within(fila).getByRole("link", { name: "Flota de prueba 001" })).toHaveAttribute("href", `/diagnosticos/${d.id}`);
    fireEvent.click(within(fila).getByText("Ana Prueba"));
    expect(h.push).toHaveBeenCalledWith(`/diagnosticos/${d.id}`);
  });

  it("HU #14087: con filtros en la URL, el tablero recibe ?desde= con ellos para volver al listado filtrado", async () => {
    h.params = new URLSearchParams("estado=EN_PROCESO&nombre=Flota");
    const d = diagnostico(1);
    simularApi({ "GET /diagnosticos": () => Response.json(lista([d])) });
    render(<ListadoDiagnosticos />);
    const fila = within(await tabla()).getByRole("row", { name: /Flota de prueba 001/ });
    const destino = `/diagnosticos/${d.id}?desde=${encodeURIComponent("estado=EN_PROCESO&nombre=Flota")}`;
    expect(within(fila).getByRole("link", { name: "Flota de prueba 001" })).toHaveAttribute("href", destino);
    fireEvent.click(within(fila).getByText("Ana Prueba"));
    expect(h.push).toHaveBeenCalledWith(destino);
  });

  it("sin filtros en la URL pide la página 1 sin filtros", async () => {
    const fetchMock = simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    expect(consultas(fetchMock)[0]).toEqual({ pagina: "1", tamano: "10" });
  });

  it("mientras carga muestra el loader; si falla, el aviso con Reintentar", async () => {
    let n = 0;
    simularApi({ "GET /diagnosticos": () => (++n === 1 ? Response.json({ error: "x" }, { status: 500 }) : Response.json(lista([diagnostico(1)]))) });
    render(<ListadoDiagnosticos />);
    expect(screen.getByRole("status", { name: "Cargando diagnósticos…" })).toBeInTheDocument();
    expect(await screen.findByText("No pudimos cargar el listado")).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    expect(await tabla()).toBeInTheDocument();
  });
});

describe("ListadoDiagnosticos — AC2: filtros en la URL y vuelta a la página 1", () => {
  it("filtrar por estado Completado y un nombre actualiza la URL, pide la página 1 y muestra solo lo devuelto", async () => {
    h.params = new URLSearchParams("pagina=3");
    const fetchMock = simularApi({
      "GET /diagnosticos": (url) =>
        url.searchParams.get("estado") === "COMPLETADO" && url.searchParams.get("nombre") === "Flota"
          ? Response.json(lista([diagnostico(2, { nombre: "Flota completa", estado: "COMPLETADO" })]))
          : Response.json(lista([diagnostico(1), diagnostico(2, { nombre: "Flota completa", estado: "COMPLETADO" })], { pagina: 3, total: 80 })),
    });
    render(<ListadoDiagnosticos />);
    await tabla();
    expect(consultas(fetchMock)[0]).toMatchObject({ pagina: "3" });

    fireEvent.change(screen.getByLabelText("Estado"), { target: { value: "COMPLETADO" } });
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos?estado=COMPLETADO", { scroll: false });

    const antes = consultas(fetchMock).length;
    fireEvent.change(screen.getByLabelText("Nombre"), { target: { value: "Flota" } });
    // Espera de 300 ms al escribir: no consulta en cada tecla.
    expect(consultas(fetchMock).length).toBe(antes);
    await waitFor(() => expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos?estado=COMPLETADO&nombre=Flota", { scroll: false }), { timeout: 2000 });

    await waitFor(() => expect(within(screen.getByRole("table", { name: "Diagnósticos de la compañía" })).queryByText("Flota de prueba 001")).toBeNull());
    expect(consultas(fetchMock).at(-1)).toEqual({ estado: "COMPLETADO", nombre: "Flota", pagina: "1", tamano: "10" });
    expect(within(screen.getByRole("table", { name: "Diagnósticos de la compañía" })).getByText("Flota completa")).toBeInTheDocument();
  });

  it("con los filtros en la URL consulta de entrada con ellos y los muestra en los controles", async () => {
    h.params = new URLSearchParams("desde=2026-10-01&hasta=2026-10-22&modo=SIMPLE&estado=INCOMPLETO&nombre=TST");
    const fetchMock = simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1, { estado: "INCOMPLETO", modo: "SIMPLE", tipo_tramite: null })])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    expect(consultas(fetchMock)[0]).toEqual({ desde: "2026-10-01", hasta: "2026-10-22", modo: "SIMPLE", estado: "INCOMPLETO", nombre: "TST", pagina: "1", tamano: "10" });
    expect(screen.getByLabelText("Desde")).toHaveValue("2026-10-01");
    expect(screen.getByLabelText("Hasta")).toHaveValue("2026-10-22");
    expect(within(screen.getByRole("radiogroup", { name: "Tipo" })).getByRole("radio", { name: "Simple" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getByLabelText("Estado")).toHaveValue("INCOMPLETO");
    expect(screen.getByLabelText("Nombre")).toHaveValue("TST");
  });

  it("cambiar de página reescribe la URL con la página; la paginación es una navegación con nombre", async () => {
    simularApi({ "GET /diagnosticos": (url) => Response.json(lista([diagnostico(Number(url.searchParams.get("pagina")))], { total: 60, pagina: Number(url.searchParams.get("pagina")) })) });
    render(<ListadoDiagnosticos />);
    await tabla();
    const nav = screen.getByRole("navigation", { name: "Paginación de diagnósticos" });
    fireEvent.click(within(nav).getByRole("button", { name: "Página 2" }));
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos?pagina=2", { scroll: false });
  });

  it("400 con campo marca el filtro: RANGO_INVALIDO deja Hasta inválido con el mensaje junto al campo", async () => {
    h.params = new URLSearchParams("desde=2026-10-22&hasta=2026-10-01");
    simularApi({ "GET /diagnosticos": () => Response.json({ code: "RANGO_INVALIDO", error: "hasta < desde", campo: "hasta" }, { status: 400 }) });
    render(<ListadoDiagnosticos />);
    const hasta = screen.getByLabelText("Hasta");
    await waitFor(() => expect(hasta).toHaveAttribute("aria-invalid", "true"));
    expect(document.getElementById(hasta.getAttribute("aria-describedby")!)).toHaveTextContent(/anterior/i);
    expect(screen.getByLabelText("Desde")).not.toHaveAttribute("aria-invalid", "true");
  });

  it("403 lleva a la página de acceso negado", async () => {
    simularApi({ "GET /diagnosticos": () => new Response(null, { status: 403 }) });
    render(<ListadoDiagnosticos />);
    await waitFor(() => expect(h.replace).toHaveBeenCalledWith("/403?code=SIN_PERMISOS_DIAGNOSTICO"));
  });
});

describe("ListadoDiagnosticos — AC3: lote sin lanzar", () => {
  it("lleva el chip «Sin lanzar» y abre su parametrización", async () => {
    const d = diagnostico(3, { estado: "CREADO", nombre: "Lote por lanzar" });
    simularApi({ "GET /diagnosticos": () => Response.json(lista([d])) });
    render(<ListadoDiagnosticos />);
    const fila = within(await tabla()).getByRole("row", { name: /Lote por lanzar/ });
    expect(within(fila).getByText("Sin lanzar")).toBeInTheDocument();
    expect(within(fila).getByRole("link", { name: "Lote por lanzar" })).toHaveAttribute("href", `/diagnosticos/${d.id}/carga`);
    fireEvent.click(within(fila).getByText("Sin lanzar"));
    expect(h.push).toHaveBeenCalledWith(`/diagnosticos/${d.id}/carga`);
  });

  it("el filtro de estado no ofrece «Sin lanzar» (la API no filtra por CREADO)", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    const opciones = within(screen.getByLabelText("Estado")).getAllByRole("option").map((o) => (o as HTMLOptionElement).value);
    expect(opciones).toEqual(["", "EN_PROCESO", "COMPLETADO", "INCOMPLETO"]);
  });
});

describe("ListadoDiagnosticos — AC4: creador «No disponible»", () => {
  it("la columna muestra «No disponible» y el resto de la fila se ve completo", async () => {
    simularApi({
      "GET /diagnosticos": () => Response.json(lista([diagnostico(1, { usuario_creador: { id: "00000000-0000-7000-8000-0000000000c9", nombre: "No disponible" } })])),
    });
    render(<ListadoDiagnosticos />);
    const fila = within(await tabla()).getByRole("row", { name: /Flota de prueba 001/ });
    const celdas = within(fila).getAllByRole("cell");
    expect(celdas).toHaveLength(8);
    expect(celdas[7]).toHaveTextContent("No disponible");
    for (const texto of ["0192F0A1", "Flota de prueba 001", "22/10/2026 09:00", "Masivo", "Con análisis", "TRASPASO", "En proceso"])
      expect(within(fila).getByText(texto)).toBeInTheDocument();
  });
});

describe("ListadoDiagnosticos — paginación estándar 10/20/30/50 (HU #13916)", () => {
  const opciones = () => Array.from((screen.getByLabelText("Filas por página") as HTMLSelectElement).options).map((o) => o.value);
  const conTamano = (url: URL) => Response.json(lista([diagnostico(1)], { tamano: Number(url.searchParams.get("tamano")), total: 60 }));

  it("un enlace viejo con tamano=25 o tamano=100 cae al estándar 10 y el selector ofrece 10/20/30/50", async () => {
    for (const viejo of ["25", "100"]) {
      h.params = new URLSearchParams(`tamano=${viejo}`);
      const fetchMock = simularApi({ "GET /diagnosticos": conTamano });
      const { unmount } = render(<ListadoDiagnosticos />);
      await tabla();
      expect(consultas(fetchMock)[0]).toEqual({ pagina: "1", tamano: "10" });
      expect(opciones()).toEqual(["10", "20", "30", "50"]);
      expect(screen.getByLabelText("Filas por página")).toHaveValue("10");
      unmount();
      vi.unstubAllGlobals();
    }
  });

  it("tamano=30 en la URL se respeta en la consulta y en el selector", async () => {
    h.params = new URLSearchParams("tamano=30");
    const fetchMock = simularApi({ "GET /diagnosticos": conTamano });
    render(<ListadoDiagnosticos />);
    await tabla();
    expect(consultas(fetchMock)[0]).toEqual({ pagina: "1", tamano: "30" });
    expect(screen.getByLabelText("Filas por página")).toHaveValue("30");
  });
});

describe("ListadoDiagnosticos — AC5 (negativo): sin resultados con filtros vs compañía sin diagnósticos", () => {
  it("con filtros y sin resultados: «No hay diagnósticos con estos filtros» anunciado (role status) con «Limpiar filtros», no el vacío de compañía", async () => {
    h.params = new URLSearchParams("estado=COMPLETADO&nombre=zzz");
    const fetchMock = simularApi({ "GET /diagnosticos": () => Response.json(lista([])) });
    render(<ListadoDiagnosticos />);
    expect(await screen.findByText("No hay diagnósticos con estos filtros")).toBeInTheDocument();
    expect(screen.getByText("No hay diagnósticos con estos filtros").closest('[role="status"]')).not.toBeNull();
    expect(screen.queryByText("Aún no tienes diagnósticos")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Limpiar filtros" }));
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos", { scroll: false });
    await waitFor(() => expect(consultas(fetchMock).at(-1)).toEqual({ pagina: "1", tamano: "10" }));
    expect(screen.getByLabelText("Estado")).toHaveValue("");
    expect(screen.getByLabelText("Nombre")).toHaveValue("");
  });

  it("sin filtros y sin resultados: «Aún no tienes diagnósticos» y sin «Limpiar filtros»", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([])) });
    render(<ListadoDiagnosticos />);
    expect(await screen.findByText("Aún no tienes diagnósticos")).toBeInTheDocument();
    expect(screen.queryByText("No hay diagnósticos con estos filtros")).toBeNull();
    expect(screen.queryByRole("button", { name: "Limpiar filtros" })).toBeNull();
  });
});

describe("ListadoDiagnosticos — Punto 5 AC6: errores en lenguaje de negocio, sin códigos", () => {
  it("un error cuyo mensaje es el código muestra el title/detail de la API, nunca el código", async () => {
    simularApi({
      "GET /diagnosticos": () =>
        Response.json({ code: "FILTRO_INVALIDO", error: "FILTRO_INVALIDO", title: "El filtro pedido no es válido." }, { status: 400 }),
    });
    render(<ListadoDiagnosticos />);
    const aviso = await screen.findByRole("alert");
    expect(aviso).toHaveTextContent("El filtro pedido no es válido.");
    expect(aviso).not.toHaveTextContent("FILTRO_INVALIDO");
  });

  it("un error con solo el código muestra un mensaje genérico de negocio", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json({ code: "ALGO_INTERNO", error: "ALGO_INTERNO" }, { status: 409 }) });
    render(<ListadoDiagnosticos />);
    const aviso = await screen.findByRole("alert");
    expect(aviso).not.toHaveTextContent("ALGO_INTERNO");
    expect(aviso).toHaveTextContent("No se pudo completar la acción.");
  });

  it("el estado del diagnóstico usa estado_etiqueta y un estado desconocido nunca sale como código", async () => {
    const aviso = vi.spyOn(console, "warn").mockImplementation(() => {});
    simularApi({
      "GET /diagnosticos": () =>
        Response.json(
          lista([
            diagnostico(1, { estado: "COMPLETADO", estado_etiqueta: "Terminado" } as never),
            diagnostico(2, { estado: "ESTADO_FUTURO" } as never),
            diagnostico(3, { tipo_tramite: { codigo: "TIPO_SIN_PUBLICAR", nombre: "TIPO_SIN_PUBLICAR" } }),
          ]),
        ),
    });
    render(<ListadoDiagnosticos />);
    const t = await tabla();
    expect(within(t).getByText("Terminado")).toBeInTheDocument();
    expect(t).not.toHaveTextContent("ESTADO_FUTURO");
    expect(t).not.toHaveTextContent("TIPO_SIN_PUBLICAR");
    expect(within(t).getAllByText("Novedad sin clasificar").length).toBeGreaterThanOrEqual(2);
    aviso.mockRestore();
  });
});

describe("ListadoDiagnosticos — AC14 (HU #14562): un estado de URL que el API rechaza no viaja", () => {
  it("?estado=CREADO se descarta: la consulta sale sin estado, el filtro queda en Todos y no hay aviso de error", async () => {
    h.params = new URLSearchParams("estado=CREADO");
    const fetchMock = simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    expect(consultas(fetchMock)[0]).toEqual({ pagina: "1", tamano: "10" });
    expect(screen.getByLabelText("Estado")).toHaveValue("");
    expect(within(screen.getByLabelText("Estado")).queryByRole("option", { name: /Creado|Sin lanzar/ })).toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
  });
});

describe("ListadoDiagnosticos — rediseño del kit 2026 (HU #14562 AC13)", () => {
  it("el tipo es un SelectorSegmentado Todos/Simple/Con análisis que reescribe la URL", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    const tipo = screen.getByRole("radiogroup", { name: "Tipo" });
    expect(within(tipo).getAllByRole("radio").map((r) => r.textContent)).toEqual(["Todos", "Simple", "Con análisis"]);
    expect(within(tipo).getByRole("radio", { name: "Todos" })).toHaveAttribute("aria-checked", "true");
    fireEvent.click(within(tipo).getByRole("radio", { name: "Con análisis" }));
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos?modo=CON_ANALISIS", { scroll: false });
    fireEvent.click(within(tipo).getByRole("radio", { name: "Todos" }));
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos", { scroll: false });
  });

  it("con filtros aplicados, «Limpiar» en la barra de filtros los retira de la URL; sin filtros no aparece", async () => {
    h.params = new URLSearchParams("modo=SIMPLE&nombre=TST");
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    await tabla();
    fireEvent.click(within(screen.getByRole("group", { name: "Filtros del listado" })).getByRole("button", { name: "Limpiar" }));
    expect(h.replace).toHaveBeenLastCalledWith("/diagnosticos", { scroll: false });
    await waitFor(() => expect(screen.queryByRole("button", { name: "Limpiar" })).toBeNull());
  });

  it("AC49: el error de módulo queda dentro de la tarjeta con Reintentar y el mensaje del kit", async () => {
    simularApi({ "GET /diagnosticos": () => Promise.reject(new TypeError("Failed to fetch")) });
    render(<ListadoDiagnosticos />);
    const tarjeta = (await screen.findByRole("heading", { name: "Diagnósticos" })).closest("section") as HTMLElement;
    expect(await within(tarjeta).findByText("No pudimos cargar el listado")).toBeInTheDocument();
    expect(within(tarjeta).getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });
});

// HU #14562 AC56 (auditoría M6): por debajo de 1024 px la tabla pasa a tarjetas con las recetas TABLA_MOVIL_* del repo y cada
// celda dice su columna; la tabla deja de imponer su ancho mínimo, así que no hay scroll horizontal.
describe("ListadoDiagnosticos — HU #14562 AC56: tarjetas por debajo de 1024 px", () => {
  const clases = (el: Element) => (el.getAttribute("class") ?? "").split(/\s+/);

  it("tabla, cabecera, cuerpo y filas llevan las recetas de tarjeta y cada celda su data-label", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1), diagnostico(2)])) });
    render(<ListadoDiagnosticos />);
    const t = await tabla();
    for (const c of TABLA_MOVIL_TABLE_CLS.split(" ")) expect(clases(t)).toContain(c);
    for (const c of TABLA_MOVIL_THEAD_CLS.split(" ")) expect(clases(t.querySelector("thead")!)).toContain(c);
    for (const c of TABLA_MOVIL_TBODY_CLS.split(" ")) expect(clases(t.querySelector("tbody")!)).toContain(c);
    for (const fila of t.querySelectorAll("tbody tr")) {
      for (const c of TABLA_MOVIL_ROW_CLS.split(" ")) expect(clases(fila)).toContain(c);
      const celdas = Array.from(fila.children);
      expect(celdas.map((td) => td.getAttribute("data-label"))).toEqual(["ID", "Nombre", "Creado", "Modalidad", "Tipo", "Trámite", "Estado", "Creador"]);
      for (const td of celdas) for (const c of TABLA_MOVIL_CELL_CLS.split(" ")) expect(clases(td)).toContain(c);
      for (const c of TABLA_MOVIL_CELL_TITULO_CLS.split(" ")) expect(clases(celdas[1])).toContain(c);
    }
  });

  it("la fila anima su fondo con --dx-motion-rapido y queda quieta con menos movimiento", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    const fila = (await tabla()).querySelector("tbody tr")!;
    expect(clases(fila)).toContain("motion-reduce:transition-none");
    expect(clases(fila)).toContain("duration-[var(--dx-motion-rapido)]");
  });
});

// HU #14585 (spec-ui §1, A7.1): el listado principal es el referente de la tabla por defecto (contenedor centralizado y
// cabecera de 12 px). Uso de ejemplo: esperarTablaPorDefecto(await tabla()).
describe("ListadoDiagnosticos — HU #14585: referente de la tabla por defecto", () => {
  it("contenedor CONTENEDOR_TABLA_CLS, cabecera de 12 px y hover de fila", async () => {
    simularApi({ "GET /diagnosticos": () => Response.json(lista([diagnostico(1)])) });
    render(<ListadoDiagnosticos />);
    esperarTablaPorDefecto(await tabla());
    esperarCabecera12px();
  });
});
