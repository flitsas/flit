import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { DialogoColumnasExcel } from "@/components/reportes/DialogoColumnasExcel";
import { DescargasLote } from "@/components/tablero/DescargasLote";
import type { GrupoColumnasExcel, PreferenciaColumnasExcel } from "@/lib/reportes/columnasExcel";
import type { ColumnasGrilla } from "@/lib/tablero/api";
import { ID, llamadas, simularApi } from "@/lib/tablero/__tests__/datos";

// Uso de ejemplo: «Excel del lote» de <DescargasLote …columnasGrilla={grilla.columnas} /> abre
// <DialogoColumnasExcel diagnosticoId columnasGrilla onCerrar onTerminar />, que lee GET /preferencias/excel-columnas, muestra
// FIJAS, las fuentes del lote y «Otros» con casillas tri-estado, guarda con PUT solo si la selección cambió y baja
// GET /diagnosticos/{id}/excel?columnas=… con las visibles marcadas. HU #14814 (spec-ui F#14804, contrato §2/§3).

const PREF = "/preferencias/excel-columnas";
const EXCEL = `/diagnosticos/${ID}/excel`;

const CATALOGO: GrupoColumnasExcel[] = [
  {
    grupo: "FIJAS",
    titulo: "Datos del vehículo",
    columnas: [
      { codigo: "orden", titulo: "Orden" },
      { codigo: "placa", titulo: "Placa" },
    ],
  },
  {
    grupo: "RUNT",
    titulo: "RUNT vehículo",
    columnas: [
      { codigo: "runt.estado", titulo: "Estado" },
      { codigo: "runt.marca", titulo: "Marca" },
    ],
  },
  {
    grupo: "SIMIT_PROPIETARIO",
    titulo: "SIMIT propietario",
    columnas: [
      { codigo: "simit_propietario.estado", titulo: "Estado" },
      { codigo: "simit_propietario.comparendos", titulo: "Comparendos" },
    ],
  },
  {
    grupo: "AVALUO",
    titulo: "Avalúo comercial",
    columnas: [
      { codigo: "avaluo.estado", titulo: "Estado" },
      { codigo: "avaluo.valor_sugerido", titulo: "Valor sugerido" },
    ],
  },
  { grupo: "SIN_FUENTE", titulo: "Otros", columnas: [{ codigo: "otros.numero_serie", titulo: "Número de serie" }] },
];
const TODAS = CATALOGO.flatMap((g) => g.columnas.map((c) => c.codigo));
const VISIBLES = TODAS.filter((c) => !c.startsWith("avaluo."));
const COLUMNAS_GRILLA: ColumnasGrilla = { por_vehiculo: ["RUNT"], por_propietario: ["SIMIT_PROPIETARIO"], por_locatario: [] };

const preferencia = (cambios: Partial<PreferenciaColumnasExcel> = {}): PreferenciaColumnasExcel => ({
  guardada: false,
  columnas: TODAS,
  actualizada_en: null,
  catalogo: CATALOGO,
  ...cambios,
});

const xlsx = () =>
  new Response(new Blob(["xlsx"]), { headers: { "Content-Disposition": "attachment; filename*=UTF-8''Flota%20norte.xlsx" } });

const cuerpoPut = (api: ReturnType<typeof simularApi>, n = 0) => JSON.parse(String((llamadas(api, "PUT", PREF)[n] as [string, RequestInit])[1].body));
const columnasDescarga = (api: ReturnType<typeof simularApi>) =>
  (llamadas(api, "GET", EXCEL) as [string][]).map(([u]) => new URL(u, "http://localhost").searchParams.get("columnas"));

function pintar(api: Record<string, Parameters<typeof simularApi>[0][string]> = {}) {
  const fetchMock = simularApi({ [`GET ${PREF}`]: () => Response.json(preferencia()), [`GET ${EXCEL}`]: xlsx, ...api });
  const onCerrar = vi.fn();
  const onTerminar = vi.fn();
  render(<DialogoColumnasExcel diagnosticoId={ID} columnasGrilla={COLUMNAS_GRILLA} onCerrar={onCerrar} onTerminar={onTerminar} />);
  return { api: fetchMock, onCerrar, onTerminar };
}

const dialogo = () => screen.getByRole("dialog", { name: "Columnas del Excel" });
const casillaGlobal = () => screen.findByRole("checkbox", { name: "Todas las columnas" });
const grupo = (titulo: string) => screen.getByRole("group", { name: titulo });
const casilla = (titulo: string, nombre: string) => within(grupo(titulo)).getByRole("checkbox", { name: nombre });
const casillaGrupo = (titulo: string) => within(grupo(titulo)).getAllByRole("checkbox")[0];
const descargar = () => within(dialogo()).getByRole("button", { name: "Descargar Excel" });
const contadorVisible = () => within(dialogo()).getByTestId("contador-columnas");

beforeEach(() => {
  Object.defineProperty(URL, "createObjectURL", { value: vi.fn(() => "blob:prueba"), configurable: true });
  Object.defineProperty(URL, "revokeObjectURL", { value: vi.fn(), configurable: true });
  vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
  sessionStorage.clear();
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe("DialogoColumnasExcel — AC1: abre con todas o con la preferencia y se puede quitar y volver a marcar", () => {
  it("sin preferencia (estado vacío): todas las visibles marcadas, «7 de 7 columnas» y la ayuda", async () => {
    pintar();
    expect(await casillaGlobal()).toBeChecked();
    expect(contadorVisible()).toHaveTextContent("7 de 7 columnas");
    expect(dialogo()).toHaveTextContent("Aún no has guardado una selección: vienen todas marcadas.");
    for (const c of within(dialogo()).getAllByRole("checkbox")) expect(c).toBeChecked();
    expect(dialogo()).toHaveTextContent("Elige las columnas de la hoja «Vehículos». Las hojas «Diagnóstico» y «Consultas» salen completas.");
  });

  it("con preferencia (estado lleno): esa selección y «Selección guardada el dd/mm/aaaa hh:mm.»", async () => {
    pintar({
      [`GET ${PREF}`]: () => Response.json(preferencia({ guardada: true, columnas: TODAS.filter((c) => c !== "runt.marca"), actualizada_en: "2026-12-01T14:30:00Z" })),
    });
    await casillaGlobal();
    expect(casilla("RUNT vehículo", "Marca")).not.toBeChecked();
    expect(casilla("RUNT vehículo", "Estado")).toBeChecked();
    expect(contadorVisible()).toHaveTextContent("6 de 7 columnas");
    expect(dialogo()).toHaveTextContent("Selección guardada el 01/12/2026 09:30.");
    expect(dialogo()).not.toHaveTextContent("Aún no has guardado");
  });

  it("quitar una columna y volver a marcarla actualiza la casilla y el contador", async () => {
    pintar();
    await casillaGlobal();
    fireEvent.click(casilla("Datos del vehículo", "Placa"));
    expect(casilla("Datos del vehículo", "Placa")).not.toBeChecked();
    expect(contadorVisible()).toHaveTextContent("6 de 7 columnas");
    fireEvent.click(casilla("Datos del vehículo", "Placa"));
    expect(casilla("Datos del vehículo", "Placa")).toBeChecked();
    expect(contadorVisible()).toHaveTextContent("7 de 7 columnas");
  });

  it("solo se ven «Datos del vehículo», las fuentes del lote y «Otros», en orden de catálogo", async () => {
    pintar();
    await casillaGlobal();
    const nombres = within(dialogo())
      .getAllByRole("group")
      .map((g) => g.getAttribute("aria-labelledby") && document.getElementById(g.getAttribute("aria-labelledby")!)?.textContent);
    expect(nombres).toEqual(["Datos del vehículo", "RUNT vehículo", "SIMIT propietario", "Otros"]);
    expect(within(dialogo()).queryByText("Avalúo comercial")).not.toBeInTheDocument();
  });

  it("la casilla del grupo pasa a mixta al quitar una columna, y también la global; muestra «(1 de 2)»", async () => {
    pintar();
    const global = await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    expect(casillaGrupo("RUNT vehículo")).toBePartiallyChecked();
    expect(global).toBePartiallyChecked();
    expect(grupo("RUNT vehículo")).toHaveTextContent("(1 de 2)");
  });

  it("la casilla del grupo mixta marca todas; llena, las quita", async () => {
    pintar();
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(casillaGrupo("RUNT vehículo"));
    expect(casilla("RUNT vehículo", "Marca")).toBeChecked();
    expect(casillaGrupo("RUNT vehículo")).toBeChecked();
    fireEvent.click(casillaGrupo("RUNT vehículo"));
    expect(casilla("RUNT vehículo", "Marca")).not.toBeChecked();
    expect(casilla("RUNT vehículo", "Estado")).not.toBeChecked();
    expect(contadorVisible()).toHaveTextContent("5 de 7 columnas");
  });
});

describe("DialogoColumnasExcel — AC2: sin ninguna marcada no deja descargar", () => {
  it("quitar todas: aviso literal, «Descargar Excel» aria-disabled descrito por el aviso y sin pedir nada", async () => {
    const { api, onTerminar } = pintar();
    fireEvent.click(await casillaGlobal());
    expect(contadorVisible()).toHaveTextContent("0 de 7 columnas");
    const aviso = within(dialogo()).getByRole("alert");
    expect(aviso).toHaveTextContent("Selecciona al menos una columna para descargar el Excel.");
    const boton = descargar();
    expect(boton).toHaveAttribute("aria-disabled", "true");
    expect(boton).not.toBeDisabled();
    expect(boton.getAttribute("tabindex")).not.toBe("-1");
    expect(boton.getAttribute("aria-describedby")).toBe(aviso.id);
    fireEvent.click(boton);
    await new Promise((r) => setTimeout(r, 20));
    expect(llamadas(api, "PUT", PREF)).toHaveLength(0);
    expect(llamadas(api, "GET", EXCEL)).toHaveLength(0);
    expect(onTerminar).not.toHaveBeenCalled();
  });

  it("al marcar una columna el aviso desaparece y el botón vuelve a estar activo", async () => {
    pintar();
    fireEvent.click(await casillaGlobal());
    fireEvent.click(casilla("Datos del vehículo", "Placa"));
    expect(within(dialogo()).queryByText("Selecciona al menos una columna para descargar el Excel.")).not.toBeInTheDocument();
    expect(descargar()).not.toHaveAttribute("aria-disabled", "true");
    expect(descargar()).not.toHaveAttribute("aria-describedby");
  });
});

describe("DialogoColumnasExcel — AC3: guarda la selección por usuario y descarga con ella", () => {
  it("con cambios: PUT con la selección sobre TODO el catálogo (conserva las ocultas) y Excel con las visibles marcadas", async () => {
    const { api, onTerminar } = pintar({
      [`GET ${PREF}`]: () => Response.json(preferencia({ guardada: true, columnas: TODAS.filter((c) => c !== "avaluo.valor_sugerido"), actualizada_en: "2026-12-01T14:30:00Z" })),
      [`PUT ${PREF}`]: (_u, init) => Response.json(preferencia({ guardada: true, columnas: JSON.parse(String(init?.body)).columnas })),
    });
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    expect(cuerpoPut(api)).toEqual({ columnas: TODAS.filter((c) => c !== "runt.marca" && c !== "avaluo.valor_sugerido") });
    expect(columnasDescarga(api)).toEqual([VISIBLES.filter((c) => c !== "runt.marca").join(",")]);
    expect(onTerminar).toHaveBeenCalledWith({ errorDescarga: null, noGuardada: null });
  });

  it("sin cambios: no hace PUT y descarga con las columnas explícitas", async () => {
    const { api, onTerminar } = pintar();
    await casillaGlobal();
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    expect(llamadas(api, "PUT", PREF)).toHaveLength(0);
    expect(columnasDescarga(api)).toEqual([VISIBLES.join(",")]);
  });

  it("«Restablecer» marca todo el catálogo (también las ocultas) y queda aria-disabled cuando ya está todo marcado", async () => {
    const { api, onTerminar } = pintar({
      [`GET ${PREF}`]: () => Response.json(preferencia({ guardada: true, columnas: ["orden", "runt.estado"], actualizada_en: "2026-12-01T14:30:00Z" })),
      [`PUT ${PREF}`]: (_u, init) => Response.json(preferencia({ guardada: true, columnas: JSON.parse(String(init?.body)).columnas })),
    });
    await casillaGlobal();
    const restablecer = within(dialogo()).getByRole("button", { name: "Restablecer" });
    expect(restablecer).not.toHaveAttribute("aria-disabled", "true");
    fireEvent.click(restablecer);
    expect(contadorVisible()).toHaveTextContent("7 de 7 columnas");
    expect(restablecer).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    expect(cuerpoPut(api)).toEqual({ columnas: TODAS });
  });

  it("mientras guarda y descarga el diálogo queda ocupado: el botón con aria-busy y Esc no cierra", async () => {
    let soltar: (r: Response) => void = () => {};
    const { onCerrar, onTerminar } = pintar({ [`PUT ${PREF}`]: () => new Promise<Response>((r) => (soltar = r)) });
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(descargar());
    await waitFor(() => expect(descargar()).toHaveAttribute("aria-busy", "true"));
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onCerrar).not.toHaveBeenCalled();
    soltar(Response.json(preferencia({ guardada: true })));
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
  });
});

describe("DialogoColumnasExcel — estados de carga y error", () => {
  it("cargando: «Cargando columnas…», sin casillas, «Descargar Excel» aria-disabled y Cancelar activo", async () => {
    const { onCerrar } = pintar({ [`GET ${PREF}`]: () => new Promise<Response>(() => {}) });
    expect(within(dialogo()).getByRole("status", { name: "Cargando columnas…" })).toBeInTheDocument();
    expect(within(dialogo()).queryAllByRole("checkbox")).toHaveLength(0);
    expect(descargar()).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(within(dialogo()).getByRole("button", { name: "Cancelar" }));
    expect(onCerrar).toHaveBeenCalledTimes(1);
  });

  it("error de carga: aviso con Reintentar, que vuelve a leer la preferencia", async () => {
    let n = 0;
    const { api } = pintar({ [`GET ${PREF}`]: () => (n++ === 0 ? Response.json({ error: "x" }, { status: 500 }) : Response.json(preferencia())) });
    const aviso = await within(dialogo()).findByRole("alert");
    expect(aviso).toHaveTextContent("No se cargaron tus columnas");
    expect(aviso).toHaveTextContent("Puedes reintentar o descargar con tu selección guardada.");
    fireEvent.click(within(aviso).getByRole("button", { name: "Reintentar" }));
    expect(await casillaGlobal()).toBeChecked();
    expect(llamadas(api, "GET", PREF)).toHaveLength(2);
  });

  it("error de carga: «Descargar Excel» sigue activo y descarga SIN columnas ni PUT", async () => {
    const { api, onTerminar } = pintar({ [`GET ${PREF}`]: () => Response.json({ error: "x" }, { status: 500 }) });
    await within(dialogo()).findByRole("alert");
    expect(descargar()).not.toHaveAttribute("aria-disabled", "true");
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    expect(llamadas(api, "PUT", PREF)).toHaveLength(0);
    expect(columnasDescarga(api)).toEqual([null]);
  });

  it("PUT en 500: la descarga sigue con la selección y avisa la selección no guardada", async () => {
    const { api, onTerminar } = pintar({ [`PUT ${PREF}`]: () => Response.json({ error: "x" }, { status: 500 }) });
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    const esperada = TODAS.filter((c) => c !== "runt.marca");
    expect(columnasDescarga(api)).toEqual([VISIBLES.filter((c) => c !== "runt.marca").join(",")]);
    expect(onTerminar).toHaveBeenCalledWith({ errorDescarga: null, noGuardada: esperada });
  });

  it("si la descarga falla, lo informa con el texto para el usuario", async () => {
    const { onTerminar } = pintar({ [`GET ${EXCEL}`]: () => Response.json({ code: "LOTE_SIN_LANZAR", error: "x" }, { status: 409 }) });
    await casillaGlobal();
    fireEvent.click(descargar());
    await waitFor(() => expect(onTerminar).toHaveBeenCalledTimes(1));
    expect(onTerminar).toHaveBeenCalledWith({ errorDescarga: "El lote todavía no se ha lanzado: aún no hay nada que descargar.", noGuardada: null });
  });
});

describe("DialogoColumnasExcel — cerrar sin guardar y accesibilidad", () => {
  it("Esc cierra sin PUT ni descarga", async () => {
    const { api, onCerrar } = pintar();
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onCerrar).toHaveBeenCalledTimes(1);
    expect(llamadas(api, "PUT", PREF)).toHaveLength(0);
    expect(llamadas(api, "GET", EXCEL)).toHaveLength(0);
  });

  it("Cancelar cierra sin PUT", async () => {
    const { api, onCerrar } = pintar();
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(within(dialogo()).getByRole("button", { name: "Cancelar" }));
    expect(onCerrar).toHaveBeenCalledTimes(1);
    expect(llamadas(api, "PUT", PREF)).toHaveLength(0);
  });

  it("al terminar de cargar, el foco pasa a «Todas las columnas»", async () => {
    pintar();
    const global = await casillaGlobal();
    await waitFor(() => expect(global).toHaveFocus());
  });

  it("el contador se anuncia en una región polite y atómica, con retardo (no en cada casilla)", async () => {
    pintar();
    await casillaGlobal();
    const region = within(dialogo()).getByTestId("contador-anuncio");
    expect(region).toHaveAttribute("aria-live", "polite");
    expect(region).toHaveAttribute("aria-atomic", "true");
    expect(region).toHaveTextContent("7 de 7 columnas");
    fireEvent.click(casillaGrupo("RUNT vehículo"));
    expect(region).toHaveTextContent("7 de 7 columnas");
    await waitFor(() => expect(region).toHaveTextContent("5 de 7 columnas"));
  });

  it("cada grupo es un fieldset con nombre y las casillas de columna tienen su etiqueta", async () => {
    pintar();
    await casillaGlobal();
    expect(grupo("SIMIT propietario").tagName).toBe("FIELDSET");
    expect(casillaGrupo("SIMIT propietario")).toHaveAccessibleName("SIMIT propietario");
    expect(casilla("Otros", "Número de serie")).toBeInTheDocument();
  });
});

describe("DescargasLote + DialogoColumnasExcel — integración en la barra", () => {
  const pintarBarra = (api: Record<string, Parameters<typeof simularApi>[0][string]> = {}) => {
    const fetchMock = simularApi({ [`GET ${PREF}`]: () => Response.json(preferencia()), [`GET ${EXCEL}`]: xlsx, ...api });
    render(<DescargasLote diagnosticoId={ID} estadoLote="EN_PROCESO" puedeDescargar columnasGrilla={COLUMNAS_GRILLA} />);
    return fetchMock;
  };

  it("PUT en 500: descarga igual, cierra y avisa «No se guardó tu selección de columnas»; «Guardar de nuevo» reenvía el PUT", async () => {
    let n = 0;
    const api = pintarBarra({
      [`PUT ${PREF}`]: (_u, init) => (n++ === 0 ? Response.json({ error: "x" }, { status: 500 }) : Response.json(preferencia({ guardada: true, columnas: JSON.parse(String(init?.body)).columnas }))),
    });
    fireEvent.click(screen.getByRole("button", { name: "Excel del lote" }));
    await casillaGlobal();
    fireEvent.click(casilla("RUNT vehículo", "Marca"));
    fireEvent.click(descargar());
    const aviso = await screen.findByRole("alert");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(aviso).toHaveTextContent("No se guardó tu selección de columnas");
    expect(aviso).toHaveTextContent("El Excel se descargó con las columnas que elegiste. La próxima vez el selector abrirá con la selección anterior.");
    expect(llamadas(api, "GET", EXCEL)).toHaveLength(1);
    fireEvent.click(within(aviso).getByRole("button", { name: "Guardar de nuevo" }));
    await waitFor(() => expect(screen.queryByText("No se guardó tu selección de columnas")).not.toBeInTheDocument());
    expect(cuerpoPut(api, 1)).toEqual(cuerpoPut(api, 0));
  });
});
