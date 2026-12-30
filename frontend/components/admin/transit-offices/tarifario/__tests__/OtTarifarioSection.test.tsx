// HU #15295 AC1 — flujo completo de la pestaña Tarifario contra un servidor simulado (spec §5 a §8).
// Uso de ejemplo: <ToastProvider><OtTarifarioSection transitOfficeId="ot-1" /></ToastProvider>
import { configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { downloadFile } from "@/lib/api/download";
import { OtTarifarioSection } from "../OtTarifarioSection";
import { crearServidor, fila, json, lote, OT, RUTA_ANIOS, rutaTarifas } from "./servidor-tarifario";

// Flujos completos sobre una tabla ancha: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });
configure({ asyncUtilTimeout: 5_000 });

const nav = vi.hoisted(() => ({ search: "", router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({
  useRouter: () => nav.router,
  useSearchParams: () => new URLSearchParams(nav.search),
}));
vi.mock("@/lib/api/download", () => ({ downloadFile: vi.fn() }));

const PREVIEW = `POST ${rutaTarifas(2026, "/imports/preview")}`;
const CONFIRMAR = `POST ${rutaTarifas(2026, "/imports/l1/confirm")}`;
const OBSOLETO = "El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.";

let servidor: ReturnType<typeof crearServidor>;
const user = userEvent.setup({ applyAccept: false, delay: null, pointerEventsCheck: 0 });

beforeEach(() => {
  servidor = crearServidor();
  nav.search = "";
  nav.router.replace.mockReset();
  vi.mocked(downloadFile).mockReset().mockResolvedValue(undefined);
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const montar = () =>
  render(
    <ToastProvider>
      <OtTarifarioSection transitOfficeId={OT} />
    </ToastProvider>,
  );
const selector = () => screen.findByLabelText<HTMLSelectElement>("Año tarifario");
const boton = (name: string | RegExp) => screen.getByRole("button", { name });
const plegable = () => boton("Cargar tarifario desde Excel");
const xlsx = (nombre = "tarifas.xlsx") => new File(["contenido"], nombre);
const elegir = (f: File) => user.upload(screen.getByLabelText("Archivo Excel del tarifario"), f);
/** Por selector y no por rol: con 22 columnas y sus filtros, buscar por rol y nombre domina el tiempo de la prueba. */
const filasListas = () =>
  waitFor(() => {
    const t = document.querySelector<HTMLTableElement>('table[aria-label="Filas del tarifario 2026"]');
    expect(t).not.toBeNull();
    return t!;
  });
const previsualizar = async () => {
  await elegir(xlsx());
  await user.click(boton("Previsualizar carga"));
};
/** Abre la pantalla con filas, despliega la carga y previsualiza. */
const hastaPreview = async (l = lote()) => {
  servidor.fijas.set(PREVIEW, () => json(200, l));
  montar();
  await filasListas();
  await user.click(plegable());
  await previsualizar();
  return screen.findByRole("region", { name: "Vista previa" });
};
const cifra = (region: HTMLElement, etiqueta: string) =>
  within(region).getByText(etiqueta).nextElementSibling?.textContent;

describe("§5 — año tarifario", () => {
  it.each([
    ["?year= si existe en la lista", "year=2025", 2026, "2025"],
    ["currentYear si ?year= no existe", "year=1999", 2025, "2025"],
    ["el más reciente si currentYear no está", "", 2030, "2026"],
  ])("A-3: elige %s", async (_, search, currentYear, esperado) => {
    nav.search = search;
    servidor.estado.anios.currentYear = currentYear;
    montar();
    const s = await selector();
    expect(s).toHaveValue(esperado);
    expect(within(s).getAllByRole("option").map((o) => o.textContent)).toEqual(["2026", "2025"]);
  });

  it("A-3, A-19: cambiar de año lo guarda en la URL, descarta archivo y vista previa y pide los datos del otro año", async () => {
    await hastaPreview();
    await user.selectOptions(await selector(), "2025");
    expect(nav.router.replace).toHaveBeenCalledWith("/?year=2025", { scroll: false });
    expect(await screen.findByText(/Este año aún no tiene tarifario/)).toBeInTheDocument();
    expect(screen.queryByText("tarifas.xlsx")).not.toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Vista previa" })).not.toBeInTheDocument();
    expect(screen.queryByRole("table", { name: /Filas del tarifario/ })).not.toBeInTheDocument();
  });

  it("A-19: una respuesta tardía del año anterior no se pinta en el año nuevo", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`GET ${rutaTarifas(2026)}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await user.selectOptions(await selector(), "2025");
    await screen.findByText(/Este año aún no tiene tarifario/);
    soltar(json(200, { items: [fila({ templateProcedureCode: "DEL_2026" })] }));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByText("DEL_2026")).not.toBeInTheDocument();
  });

  it("A-4: Nuevo año propone el siguiente, lo crea, lo elige y lo muestra vacío", async () => {
    servidor.fijas.set(`POST ${RUTA_ANIOS}`, () => json(201, { id: "a2027", year: 2027, createdAt: "" }));
    montar();
    await selector();
    await user.click(boton("Nuevo año"));
    const modal = screen.getByRole("dialog", { name: "Nuevo año tarifario" });
    expect(within(modal).getByLabelText("Año")).toHaveValue("2027");
    expect(modal).toHaveTextContent("El año se crea vacío y queda disponible para todos los organismos. No copia tarifas de otro año.");
    await user.click(within(modal).getByRole("button", { name: "Crear año" }));
    expect(await screen.findByText("Año 2027 creado.")).toBeInTheDocument();
    expect(await selector()).toHaveValue("2027");
    expect(await selector()).toHaveFocus();
    expect(await screen.findByText(/Este año aún no tiene tarifario/)).toBeInTheDocument();
    expect(nav.router.replace).toHaveBeenCalledWith("/?year=2027", { scroll: false });
  });

  it("A-4: vacío, fuera de rango y repetido se explican dentro del modal, asociados al campo", async () => {
    servidor.fijas.set(`POST ${RUTA_ANIOS}`, () => json(409, { error: "anio_duplicado" }));
    montar();
    await selector();
    await user.click(boton("Nuevo año"));
    const modal = screen.getByRole("dialog");
    const campo = within(modal).getByLabelText("Año");
    const crear = within(modal).getByRole("button", { name: "Crear año" });
    await user.clear(campo);
    await user.click(crear);
    expect(campo).toHaveAccessibleDescription(/Escribe el año\./);
    expect(campo).toBeInvalid();
    await user.type(campo, "2019");
    await user.click(crear);
    expect(campo).toHaveAccessibleDescription(/El año debe estar entre 2020 y 2100\./);
    expect(servidor.contar("POST", RUTA_ANIOS)).toBe(0);
    await user.clear(campo);
    await user.type(campo, "2026");
    await user.click(crear);
    expect(await within(modal).findByText("Ese año ya existe. Elígelo en la lista.")).toBeInTheDocument();
    await user.click(within(modal).getByRole("button", { name: "Cancelar" }));
    expect(boton("Nuevo año")).toHaveFocus();
  });

  it("CR-1, CR-4: con anio_duplicado se refrescan los años sin cambiar el visible ni perder el archivo", async () => {
    servidor.estado.anios.items = [{ id: "a2025", year: 2025, createdAt: "" }];
    montar();
    expect(await selector()).toHaveValue("2025");
    await screen.findByText(/Este año aún no tiene tarifario/);
    await elegir(xlsx());
    // Otra persona crea 2026, que es además el año en curso.
    servidor.estado.anios.items = [2025, 2026].map((year) => ({ id: `a${year}`, year, createdAt: "" }));
    servidor.fijas.set(`POST ${RUTA_ANIOS}`, () => json(409, { error: "anio_duplicado" }));
    await user.click(boton("Nuevo año"));
    await user.click(boton("Crear año"));
    expect(await screen.findByRole("option", { name: "2026", hidden: true })).toBeInTheDocument();
    expect(servidor.contar("GET", RUTA_ANIOS)).toBe(2);
    expect(await selector()).toHaveValue("2025");
    expect(screen.getByText("tarifas.xlsx")).toBeInTheDocument();
    expect(screen.getByText("Ese año ya existe. Elígelo en la lista.")).toBeInTheDocument();
  });

  it("A-4: otro fallo al crear da su texto", async () => {
    servidor.fijas.set(`POST ${RUTA_ANIOS}`, () => json(500));
    montar();
    await selector();
    await user.click(boton("Nuevo año"));
    await user.click(boton("Crear año"));
    expect(await screen.findByText("No se pudo crear el año. Inténtalo de nuevo.")).toBeInTheDocument();
  });

  it("A-18: sin años, solo ofrece crear el primero y propone el año en curso", async () => {
    servidor.estado.anios.items = [];
    montar();
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("Aún no hay años tarifarios. Crea el primero para cargar el tarifario.")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Filas del tarifario" })).not.toBeInTheDocument();
    await user.click(boton("Nuevo año"));
    expect(screen.getByLabelText("Año")).toHaveValue("2026");
  });

  it("A-18: el fallo de los años se puede reintentar", async () => {
    servidor.fijas.set(`GET ${RUTA_ANIOS}`, () => json(500));
    montar();
    expect(await screen.findByText("No se pudieron cargar los años tarifarios.")).toBeInTheDocument();
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    expect(await selector()).toHaveValue("2026");
  });
});

describe("§6 — carga del Excel", () => {
  it("abre plegada si el año ya tiene filas y abierta si no", async () => {
    montar();
    await filasListas();
    expect(plegable()).toHaveAttribute("aria-expanded", "false");
    await user.selectOptions(await selector(), "2025");
    await screen.findByText(/Este año aún no tiene tarifario/);
    expect(plegable()).toHaveAttribute("aria-expanded", "true");
  });

  it("A-5: descarga la plantilla; si falla, lo dice", async () => {
    nav.search = "year=2025";
    montar();
    await screen.findByText(/Este año aún no tiene tarifario/);
    await user.click(boton("Descargar plantilla"));
    expect(downloadFile).toHaveBeenCalledWith("/api/v1/admin/plataforma/ot-tariff-template", {
      fallbackFilename: "plantilla-tarifas-ot.xlsx",
    });
    vi.mocked(downloadFile).mockRejectedValue(new Error("x"));
    await user.click(boton("Descargar plantilla"));
    expect(await screen.findByText("No se pudo descargar la plantilla. Inténtalo de nuevo.")).toBeInTheDocument();
  });

  it("A-6: un .pdf o un .xlsx de más de 5 MiB no llegan al servidor", async () => {
    montar();
    await filasListas();
    await user.click(plegable());
    await elegir(new File(["x"], "tarifas.pdf"));
    expect(screen.getByText(/Formato no admitido/)).toBeInTheDocument();
    const grande = xlsx("grande.xlsx");
    Object.defineProperty(grande, "size", { value: 5 * 1024 * 1024 + 1 });
    await elegir(grande);
    expect(screen.getByText(/supera el tamaño máximo de 5 MB/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Previsualizar carga" })).not.toBeInTheDocument();
    expect(servidor.llamadas.every((l) => l.metodo === "GET")).toBe(true);
  });

  it("A-7: elegir el archivo no lo envía; Previsualizar carga sí, y mientras viaja bloquea año y zona", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PREVIEW, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await filasListas();
    await user.click(plegable());
    await elegir(xlsx());
    expect(servidor.contar("POST", rutaTarifas(2026, "/imports/preview"))).toBe(0);
    await user.click(boton("Previsualizar carga"));
    expect(boton("Leyendo el archivo…")).toHaveAttribute("aria-busy", "true");
    expect(await selector()).toBeDisabled();
    expect(boton("Nuevo año")).toBeDisabled();
    expect(boton(/Elegir archivo/)).toBeDisabled();
    fireEvent.drop(screen.getByTestId("zona-arrastre"), { dataTransfer: { files: [xlsx("otro.xlsx")] } });
    expect(screen.queryByText("otro.xlsx")).not.toBeInTheDocument();
    const envio = servidor.llamadas.find((l) => l.metodo === "POST")!;
    expect(((envio.cuerpo as FormData).get("file") as File).name).toBe("tarifas.xlsx");
    soltar(json(200, lote()));
    expect(await screen.findByRole("region", { name: "Vista previa" })).toBeInTheDocument();
    expect(await selector()).toBeEnabled();
  });

  it("los pasos siguen el avance", async () => {
    const actual = () => screen.getByRole("list", { name: "Pasos para cargar el tarifario" }).querySelector('[aria-current="step"]')?.textContent;
    servidor.fijas.set(PREVIEW, () => json(200, lote()));
    montar();
    await filasListas();
    await user.click(plegable());
    expect(actual()).toContain("Descargar plantilla");
    await elegir(xlsx());
    expect(actual()).toContain("Subir Excel");
    await user.click(boton("Previsualizar carga"));
    await screen.findByRole("region", { name: "Vista previa" });
    expect(actual()).toContain("Revisar vista previa");
    await user.click(boton("Confirmar carga"));
    expect(document.querySelector('[aria-current="step"]')?.textContent).toContain("Confirmar");
  });

  it("A-8, A-9: un 422 con details muestra el texto del código, la tabla de celdas y toma el foco", async () => {
    servidor.fijas.set(PREVIEW, () =>
      json(422, {
        error: "celda_invalida",
        details: [
          { sheet: "Tarifas", row: 12, column: "G", reason: "con_centavos" },
          { sheet: "Cobros adicionales", row: 3, column: "G", reason: "algo_nuevo" },
          { sheet: "Tarifas", row: 5, column: "C", reason: "fuera_de_rango" },
          { sheet: "", row: null, column: "", reason: "desconocido" },
        ],
      }),
    );
    montar();
    await filasListas();
    await user.click(plegable());
    await previsualizar();
    const error = await screen.findByRole("group", { name: /Hay celdas que no se pueden leer/ });
    expect(error).toHaveFocus();
    const textos = within(screen.getByRole("table", { name: "Celdas con error" }))
      .getAllByRole("row")
      .slice(1)
      .map((r) => within(r).getAllByRole("cell").map((c) => c.textContent));
    expect(textos).toEqual([
      ["Tarifas", "12", "G · DERECHOS DEL ORGANISMO", "Tiene centavos. Escribe pesos enteros."],
      ["Cobros adicionales", "3", "G", "Revisa esta celda."],
      ["Tarifas", "5", "C · VARIANTE", "El valor supera el máximo permitido."],
      ["—", "—", "—", "FLIT no reconoce este valor."],
    ]);
    expect(screen.queryByText(/celda_invalida|con_centavos|algo_nuevo/)).not.toBeInTheDocument();
    expect(screen.getByText("tarifas.xlsx")).toBeInTheDocument();
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(2);
  });

  it.each([
    ["archivo_sin_filas", 422, "El archivo no trae filas de tarifas."],
    ["limite_filas", 422, "El archivo supera las 2.000 filas."],
    ["actor_requerido", 401, "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
    ["otro_codigo", 500, "No se pudo completar la carga. Inténtalo de nuevo."],
  ])("A-8, A-9: %s sin details no pinta tabla; quitar el archivo borra el error", async (error, status, texto) => {
    servidor.fijas.set(PREVIEW, () => json(status, { error }));
    montar();
    await filasListas();
    await user.click(plegable());
    await previsualizar();
    expect(await screen.findByText(texto)).toBeInTheDocument();
    expect(screen.queryByRole("table", { name: "Celdas con error" })).not.toBeInTheDocument();
    await user.click(boton("Quitar archivo"));
    expect(screen.queryByText(texto)).not.toBeInTheDocument();
  });

  it("con 50 celdas avisa que puede haber más", async () => {
    servidor.fijas.set(PREVIEW, () =>
      json(422, { error: "celda_invalida", details: Array.from({ length: 50 }, (_, i) => ({ sheet: "Tarifas", row: i + 5, column: "Q", reason: "no_numerico" })) }),
    );
    montar();
    await filasListas();
    await user.click(plegable());
    await previsualizar();
    expect(await screen.findByText("Se muestran los primeros 50 errores. Puede haber más.")).toBeInTheDocument();
  });
});

describe("§6.5 — vista previa", () => {
  it("A-10, A-11: pinta las cifras de la API, toma el foco y no deja huecos por los campos que aún no llegan", async () => {
    const region = await hastaPreview();
    expect(within(region).getByRole("heading", { level: 3, name: "Vista previa" })).toHaveFocus();
    expect(cifra(region, "Filas")).toBe("40");
    expect(cifra(region, "Altas")).toBe("12");
    expect(cifra(region, "Actualizaciones")).toBe("21");
    expect(cifra(region, "Retiros")).toBe("3");
    expect(cifra(region, "CONTROL distinto de OK")).toBe("38");
    expect(cifra(region, "SIN TIPO ACTIVO")).toBe("9");
    expect(cifra(region, "VARIANTE")).toBe("7");
    expect(region).toHaveTextContent("29/12/2026 10:00");
    expect(region).toHaveTextContent("Tarifas Funza 2026 (código 25286)");
    expect(region.textContent).not.toMatch(/undefined|NaN|null/);
    expect(within(region).queryByText("Tipo no reconocido")).not.toBeInTheDocument();
    expect(within(region).queryByText(/^CONTROL:/)).not.toBeInTheDocument();
    expect(within(region).queryByText(/FLIT no reconoce/)).not.toBeInTheDocument();
  });

  it("A-11: sin controlNoOkCount la cifra no se pinta; con 0 se pinta 0", async () => {
    const region = await hastaPreview(lote({ controlNoOkCount: undefined, varianteCount: 0 }));
    expect(within(region).queryByText("CONTROL distinto de OK")).not.toBeInTheDocument();
    expect(cifra(region, "VARIANTE")).toBe("0");
  });

  it("A-12: controlCounts, tipoNoReconocidoCount y unrecognizedTypes se pintan cuando llegan", async () => {
    const region = await hastaPreview(
      lote({
        controlCounts: { ok: 2, sinDesglose: 30, totalEnCero: 4, faltaTotal: 3, revisar: 1 },
        tipoNoReconocidoCount: 3,
        unrecognizedTypes: [{ value: "TRASPASO_X", rowCount: 2 }, { value: "OTRO", rowCount: 1 }],
      }),
    );
    expect(cifra(region, "Tipo no reconocido")).toBe("3");
    expect(region).toHaveTextContent("CONTROL: 2 OK · 30 SIN DESGLOSE · 4 TOTAL EN CERO · 3 FALTA TOTAL · 1 REVISAR");
    expect(region).toHaveTextContent("FLIT no reconoce estos valores de TIPO EN FLIT. Las filas se cargan, pero no se cotizan:");
    expect(within(region).getAllByRole("listitem").map((l) => l.textContent)).toEqual(["TRASPASO_X · 2 filas", "OTRO · 1 fila"]);
  });

  it("con unrecognizedTypesTruncated avisa que puede haber más valores; sin él, no", async () => {
    const aviso = "Se muestran los primeros 50 valores. Puede haber más.";
    const tipos = { unrecognizedTypes: [{ value: "TRASPASO_X", rowCount: 2 }] };
    const region = await hastaPreview(lote({ ...tipos, unrecognizedTypesTruncated: true }));
    expect(within(region).getByText(aviso)).toBeInTheDocument();
    servidor.fijas.set(PREVIEW, () => json(200, lote({ ...tipos, unrecognizedTypesTruncated: false })));
    await user.click(boton("Previsualizar carga"));
    expect(await screen.findByRole("region", { name: "Vista previa" })).toHaveTextContent("TRASPASO_X");
    expect(screen.queryByText(aviso)).not.toBeInTheDocument();
  });

  it("A-13: con rowCount 0 no existe Confirmar carga", async () => {
    const region = await hastaPreview(lote({ rowCount: 0 }));
    expect(region).toHaveTextContent("El archivo no trae filas de tarifas. No se puede confirmar.");
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
  });

  it("Descartar vista previa solo limpia la pantalla", async () => {
    await hastaPreview();
    const antes = servidor.llamadas.length;
    await user.click(boton("Descartar vista previa"));
    expect(screen.queryByRole("region", { name: "Vista previa" })).not.toBeInTheDocument();
    expect(servidor.llamadas).toHaveLength(antes);
    expect(boton(/Elegir archivo/)).toHaveFocus();
  });
});

describe("§6.6 — confirmar", () => {
  it("A-14, A-15: pasa por el modal, advierte el reemplazo y, al confirmar, muestra las filas cargadas", async () => {
    await hastaPreview();
    await user.click(boton("Confirmar carga"));
    const modal = screen.getByRole("dialog", { name: "Confirmar carga del tarifario" });
    expect(modal).toHaveTextContent("Se publicarán 40 filas como tarifario 2026 de este organismo: 12 altas, 21 actualizaciones y 3 retiros.");
    expect(modal).toHaveTextContent("El archivo reemplaza todo el tarifario vigente de 2026, también los valores corregidos a mano.");
    expect(servidor.contar("POST", rutaTarifas(2026, "/imports/l1/confirm"))).toBe(0);

    servidor.fijas.set(CONFIRMAR, () => {
      servidor.estado.filas[2026] = [fila({ templateProcedureCode: "CARGADA", controlStatus: "SIN DESGLOSE" })];
      servidor.estado.lotes[2026] = [lote({ status: "confirmed", confirmedAt: "2026-12-29T15:05:00Z" })];
      return json(200, lote({ status: "confirmed" }));
    });
    await user.click(within(modal).getByRole("button", { name: "Confirmar carga" }));
    expect(await screen.findByText("Tarifario cargado.")).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await screen.findByText("CARGADA")).toBeInTheDocument();
    const tabla = await filasListas();
    expect(within(tabla).getAllByRole("columnheader")).toHaveLength(22);
    expect(within(tabla).getAllByRole("columnheader")[18]).toHaveTextContent("CONTROL");
    expect(tabla).toHaveTextContent("SIN DESGLOSE");
    expect(await screen.findByText("Confirmada")).toBeInTheDocument();
    expect(plegable()).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("Quitar archivo")).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 2, name: "Filas del tarifario" })).toHaveFocus();
  });

  it("A-14: solo altas no lleva aviso y usa el singular; cancelar devuelve el foco sin confirmar", async () => {
    await hastaPreview(lote({ rowCount: 1, insertedCount: 1, updatedCount: 0, retiredCount: 0 }));
    await user.click(boton("Confirmar carga"));
    const modal = screen.getByRole("dialog");
    expect(modal).toHaveTextContent("Se publicará 1 fila como tarifario 2026 de este organismo: 1 alta, 0 actualizaciones y 0 retiros.");
    expect(modal).not.toHaveTextContent("El archivo reemplaza");
    await user.click(within(modal).getByRole("button", { name: "Cancelar" }));
    expect(boton("Confirmar carga")).toHaveFocus();
    expect(servidor.contar("POST", rutaTarifas(2026, "/imports/l1/confirm"))).toBe(0);
  });

  it.each([
    ["lote_obsoleto", 409, OBSOLETO],
    ["conflicto_concurrencia", 409, "Otra persona cambió este tarifario al mismo tiempo. Vuelve a previsualizar el archivo."],
    ["importacion_no_pendiente", 422, "Esta vista previa ya no se puede confirmar."],
    ["importacion_no_encontrada", 404, "No se encontró esa carga."],
  ])("%s queda dentro del modal, sin Confirmar carga, bloquea la vista previa y recarga los datos", async (error, status, texto) => {
    await hastaPreview();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(2));
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
    servidor.fijas.set(CONFIRMAR, () => json(status, { error }));
    await user.click(boton("Confirmar carga"));
    const modal = screen.getByRole("dialog");
    await user.click(within(modal).getByRole("button", { name: "Confirmar carga" }));
    expect(await within(modal).findByText(texto)).toBeInTheDocument();
    expect(modal.contains(document.activeElement)).toBe(true);
    expect(within(modal).queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    await user.click(within(modal).getByRole("button", { name: "Cancelar" }));
    expect(screen.getByRole("region", { name: "Vista previa" })).toHaveTextContent(texto);
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 3, name: "Vista previa" })).toHaveFocus();
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2);
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(3);
  });

  it("CR-2: si la vista previa queda desactualizada con el modal abierto, el modal lo dice y ya no confirma", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PREVIEW, () => {
      servidor.fijas.set(`GET ${rutaTarifas(2026, "/imports")}`, () => new Promise<Response>((r) => (soltar = r)));
      return json(200, lote());
    });
    montar();
    await filasListas();
    await user.click(plegable());
    await previsualizar();
    await user.click(await screen.findByRole("button", { name: "Confirmar carga" }));
    const modal = screen.getByRole("dialog");
    expect(within(modal).getByRole("button", { name: "Confirmar carga" })).toBeInTheDocument();
    soltar(json(200, { items: [lote({ id: "otra", status: "confirmed", confirmedAt: "2026-12-29T18:00:00Z" })] }));
    expect(await within(modal).findByText(OBSOLETO)).toBeInTheDocument();
    expect(within(modal).queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    expect(modal.contains(document.activeElement)).toBe(true);
    await user.click(within(modal).getByRole("button", { name: "Cancelar" }));
    expect(screen.getByRole("heading", { level: 3, name: "Vista previa" })).toHaveFocus();
  });

  it("CR-4: doble clic en Confirmar carga envía una sola confirmación", async () => {
    await hastaPreview();
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(CONFIRMAR, () => new Promise<Response>((r) => (soltar = r)));
    await user.click(boton("Confirmar carga"));
    await user.dblClick(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirmar carga" }));
    expect(servidor.contar("POST", rutaTarifas(2026, "/imports/l1/confirm"))).toBe(1);
    soltar(json(200, lote({ status: "confirmed" })));
    expect(await screen.findByText("Tarifario cargado.")).toBeInTheDocument();
  });

  it("un 500 al confirmar se puede reintentar", async () => {
    await hastaPreview();
    servidor.fijas.set(CONFIRMAR, () => json(500));
    await user.click(boton("Confirmar carga"));
    const modal = screen.getByRole("dialog");
    await user.click(within(modal).getByRole("button", { name: "Confirmar carga" }));
    expect(await within(modal).findByText("No se pudo confirmar la carga. Inténtalo de nuevo.")).toBeInTheDocument();
    servidor.fijas.set(CONFIRMAR, () => json(200, lote({ status: "confirmed" })));
    await user.click(within(modal).getByRole("button", { name: "Confirmar carga" }));
    expect(await screen.findByText("Tarifario cargado.")).toBeInTheDocument();
  });
});

describe("§7 — filas: cuatro estados", () => {
  it("A-18: vacío ofrece Subir Excel, que abre la carga y enfoca Elegir archivo", async () => {
    nav.search = "year=2025";
    montar();
    await user.click(await screen.findByRole("button", { name: "Subir Excel" }));
    expect(plegable()).toHaveAttribute("aria-expanded", "true");
    expect(boton(/Elegir archivo/)).toHaveFocus();
    // Plegada a mano, también la vuelve a abrir.
    await user.click(plegable());
    await user.click(boton("Subir Excel"));
    expect(boton(/Elegir archivo/)).toHaveFocus();
  });

  it("A-18: el fallo de las filas no borra el historial ni la carga, y se reintenta", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${rutaTarifas(2026)}`, () => json(500));
    montar();
    expect(await screen.findByText("No se pudieron cargar las filas del tarifario.")).toBeInTheDocument();
    expect(await screen.findByRole("table", { name: "Historial de cargas 2026" })).toBeInTheDocument();
    await user.click(plegable());
    expect(boton(/Elegir archivo/)).toBeEnabled();
    servidor.fijas.clear();
    await user.click(within(screen.getByRole("region", { name: "Filas del tarifario" })).getByRole("button", { name: "Reintentar" }));
    expect(await filasListas()).toBeInTheDocument();
    expect(screen.getByText(/^1 fila vigente/)).toBeInTheDocument();
  });

  it("no anuncia funciones de otras historias", async () => {
    montar();
    await filasListas();
    expect(screen.queryByText(/fila manual|nueva fila|retirar fila/i)).not.toBeInTheDocument();
  });
});

describe("§8 — historial", () => {
  const historial = () => screen.findByRole("table", { name: "Historial de cargas 2026" });
  const filaDe = async (archivo: string) => within(await historial()).getByText(archivo).closest("tr")!;

  it("A-18: vacío y error con reintento, sin afectar las filas", async () => {
    servidor.fijas.set(`GET ${rutaTarifas(2026, "/imports")}`, () => json(500));
    montar();
    expect(await screen.findByText("No se pudo cargar el historial de cargas.")).toBeInTheDocument();
    expect(await filasListas()).toBeInTheDocument();
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    expect(await screen.findByText("Aún no hay cargas para este año.")).toBeInTheDocument();
  });

  it("A-17: Retomar abre la vista previa del lote y permite confirmarlo", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(CONFIRMAR, () => json(200, lote({ status: "confirmed" })));
    montar();
    expect(await filaDe("tarifas.xlsx")).toHaveTextContent("Sin confirmar");
    await user.click(boton("Retomar carga de tarifas.xlsx, 29/12/2026 10:00"));
    expect(screen.getByRole("heading", { level: 3, name: "Vista previa" })).toHaveFocus();
    expect(plegable()).toHaveAttribute("aria-expanded", "true");
    await user.click(boton("Confirmar carga"));
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirmar carga" }));
    expect(await screen.findByText("Tarifario cargado.")).toBeInTheDocument();
  });

  it("CR-4: con dos lotes sin confirmar, Retomar confirma el elegido", async () => {
    servidor.estado.lotes[2026] = [lote(), lote({ id: "l2", importId: "l2", sourceFilename: "segundo.xlsx" })];
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/l2/confirm")}`, () => json(200, lote({ id: "l2", status: "confirmed" })));
    montar();
    await user.click(await screen.findByRole("button", { name: /Retomar carga de segundo\.xlsx/ }));
    expect(screen.getByRole("region", { name: "Vista previa" })).toHaveTextContent("segundo.xlsx");
    await user.click(boton("Confirmar carga"));
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirmar carga" }));
    expect(await screen.findByText("Tarifario cargado.")).toBeInTheDocument();
    expect(servidor.llamadas.filter((l) => l.metodo === "POST").map((l) => l.ruta)).toEqual([rutaTarifas(2026, "/imports/l2/confirm")]);
  });

  it("CR-4: Retomar queda deshabilitado mientras se lee un archivo", async () => {
    servidor.estado.lotes[2026] = [lote()];
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PREVIEW, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    expect(await screen.findByRole("button", { name: /Retomar carga/ })).toBeEnabled();
    await filasListas();
    await user.click(plegable());
    await previsualizar();
    expect(boton(/Retomar carga/)).toBeDisabled();
    soltar(json(200, lote()));
    await screen.findByRole("region", { name: "Vista previa" });
    expect(await screen.findByRole("button", { name: /Retomar carga/ })).toBeEnabled();
  });

  it("A-17: un lote anterior a una confirmación, o con isStale, sale Desactualizada y sin Retomar", async () => {
    servidor.estado.lotes[2026] = [
      lote({ id: "c", sourceFilename: "confirmado.xlsx", status: "confirmed", createdAt: "2026-12-29T14:00:00Z", confirmedAt: "2026-12-29T16:00:00Z" }),
      lote({ id: "v", sourceFilename: "viejo.xlsx" }),
      lote({ id: "n", sourceFilename: "nuevo.xlsx", createdAt: "2026-12-29T17:00:00Z" }),
      lote({ id: "s", sourceFilename: "servidor.xlsx", createdAt: "2026-12-29T17:00:00Z", isStale: true }),
      lote({ id: "f", sourceFilename: "fresco.xlsx", isStale: false }),
    ];
    montar();
    expect(await filaDe("confirmado.xlsx")).toHaveTextContent("Confirmada");
    for (const f of ["viejo.xlsx", "servidor.xlsx"]) {
      expect(await filaDe(f)).toHaveTextContent("Desactualizada");
      expect(within(await filaDe(f)).queryByRole("button")).not.toBeInTheDocument();
    }
    for (const f of ["nuevo.xlsx", "fresco.xlsx"]) {
      expect(within(await filaDe(f)).getByRole("button", { name: /Retomar carga/ })).toBeInTheDocument();
    }
  });

  it("una vista previa abierta se bloquea si el historial trae una confirmación posterior", async () => {
    servidor.estado.lotes[2026] = [lote({ id: "otra", status: "confirmed", confirmedAt: "2026-12-29T18:00:00Z" })];
    const region = await hastaPreview();
    await waitFor(() => expect(region).toHaveTextContent(OBSOLETO));
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
  });

  it("un lote rechazado lleva los conteos como —", async () => {
    servidor.estado.lotes[2026] = [lote({ status: "rejected", rowCount: 0, insertedCount: 0, controlNoOkCount: 0 })];
    montar();
    const celdas = within(await filaDe("tarifas.xlsx")).getAllByRole("cell").map((c) => c.textContent);
    expect(celdas[2]).toBe("Rechazada");
    expect(celdas.slice(3, 10)).toEqual(Array(7).fill("—"));
    expect(celdas[10]).toBe("");
  });

  it("A-11: sin controlNoOkCount en el historial, su columna no se pinta", async () => {
    servidor.estado.lotes[2026] = [lote({ controlNoOkCount: undefined })];
    montar();
    expect(within(await historial()).queryByText("CONTROL distinto de OK")).not.toBeInTheDocument();
    expect((await historial()).textContent).not.toMatch(/undefined|NaN/);
  });
});
