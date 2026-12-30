// HU #15296 — filtros por columna, corregir TOTAL y marca de impuesto, contra un servidor simulado (spec §4 a §8).
// Uso de ejemplo: <ToastProvider><OtTarifarioSection transitOfficeId="ot-1" /></ToastProvider>
import { act, configure, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { OtTarifarioSection } from "../OtTarifarioSection";
import { COLUMNAS_TARIFARIO } from "../columnas-tarifario";
import { crearServidor, fila, json, lote, OT, rutaTarifas } from "./servidor-tarifario";

// Flujos completos sobre una tabla ancha: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });
configure({ asyncUtilTimeout: 5_000 });

const nav = vi.hoisted(() => ({ search: "", router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({
  useRouter: () => nav.router,
  useSearchParams: () => new URLSearchParams(nav.search),
}));

const GET_FILAS = `GET ${rutaTarifas(2026)}`;
const PATCH = `PATCH ${rutaTarifas(2026, "/rows/f1")}`;
const PUT = `PUT ${rutaTarifas(2026, "/settings")}`;
const SIN_PERMISO = "No tienes permiso para administrar el tarifario de este organismo.";
const LAPIZ = "Editar TRASPASO · Fila base · CARRO";
const MARCA = "Este organismo cobra impuesto o semaforización en 2026";

let servidor: ReturnType<typeof crearServidor>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  servidor = crearServidor();
  user = userEvent.setup({ applyAccept: false, delay: null, pointerEventsCheck: 0 });
  nav.search = "";
  nav.router.replace.mockReset();
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const montar = () =>
  render(
    <ToastProvider>
      <OtTarifarioSection transitOfficeId={OT} />
    </ToastProvider>,
  );
/** Tabla de filas. Por selector y no por rol: con 22 columnas la búsqueda por rol y nombre domina el tiempo de la prueba. */
const tabla = () =>
  waitFor(() => {
    const t = document.querySelector<HTMLTableElement>('table[aria-label="Filas del tarifario 2026"]');
    expect(t).not.toBeNull();
    return t!;
  });
const boton = (name: string | RegExp) => screen.getByRole("button", { name });
const bloque = (name: string) => screen.findByRole("region", { name });
/** Códigos visibles, en orden. */
const codigos = async () =>
  [...(await tabla()).tBodies[0].rows].map((r) => r.cells[0].textContent);
const celdaDe = async (letra: string, i = 0) =>
  (await tabla()).tBodies[0].rows[i].cells[letra.charCodeAt(0) - 65];
const abrirFiltro = async (columna: string) => {
  await user.click(screen.getByLabelText(`Filtrar por ${columna}`));
  return screen.getByLabelText(`Filtro de ${columna}`);
};
const filtrarTexto = async (columna: string, texto: string) => {
  const panel = await abrirFiltro(columna);
  await user.type(within(panel).getByRole("textbox"), texto);
  await user.click(within(panel).getByRole("button", { name: "Aplicar" }));
};
const filtrarOpcion = async (columna: string, opcion: string) => {
  const panel = await abrirFiltro(columna);
  await user.click(within(panel).getByRole("checkbox", { name: opcion }));
  await user.click(within(panel).getByRole("button", { name: "Aplicar" }));
};
const abrirModal = async (nombre = LAPIZ) => {
  await tabla();
  await user.click(screen.getByLabelText(nombre));
  return screen.getByRole("dialog", { name: "Editar TOTAL" });
};
const campoTotal = () => screen.getByLabelText<HTMLInputElement>("TOTAL (pesos)");
const escribirTotal = async (valor: string) => {
  await user.clear(campoTotal());
  if (valor) await user.type(campoTotal(), valor);
};
/** El diálogo abierto. Acotar la búsqueda evita recorrer las 22 columnas de la tabla en cada paso. */
const enDialogo = () => within(document.querySelector<HTMLElement>('[role="dialog"]')!);
const guardar = () => user.click(enDialogo().getByRole("button", { name: "Guardar" }));
const cuerpos = (metodo: string) =>
  servidor.llamadas.filter((l) => l.metodo === metodo).map((l) => JSON.parse(String(l.cuerpo)) as Record<string, unknown>);

/** Doce filas: una página de diez y dos en la segunda. */
const doceFilas = () =>
  Array.from({ length: 12 }, (_, i) => fila({ id: `f${i + 1}`, templateProcedureCode: `COD${i + 1}` }));

describe("§4 — filtros por columna", () => {
  it("A-1: las 21 columnas tienen filtro; Acciones, la última, no", async () => {
    montar();
    const encabezados = within(await tabla()).getAllByRole("columnheader");
    expect(encabezados).toHaveLength(22);
    COLUMNAS_TARIFARIO.forEach((c, i) => {
      expect(within(encabezados[i]).getByRole("button", { name: `Filtrar por ${c.encabezado}` })).toBeInTheDocument();
    });
    expect(encabezados[21]).toHaveTextContent("Acciones");
    expect(within(encabezados[21]).queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByRole("searchbox")).not.toBeInTheDocument();
  });

  it("A-2: filtrar CONTROL deja solo esas filas y vuelve a la página 1; el recuento sigue contando todas", async () => {
    servidor.estado.filas[2026] = doceFilas().map((f, i) => (i === 0 || i === 11 ? { ...f, controlStatus: "SIN DESGLOSE" } : f));
    montar();
    await tabla();
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    expect(await codigos()).toEqual(["COD11", "COD12"]);
    await filtrarOpcion("CONTROL", "SIN DESGLOSE");
    expect(await codigos()).toEqual(["COD1", "COD12"]);
    expect(screen.getByText(/^12 filas vigentes/)).toBeInTheDocument();
    expect(screen.getByText("Se muestran 2 de 12.")).toBeInTheDocument();
    await user.click(screen.getByText("Limpiar filtros"));
    expect((await codigos())[0]).toBe("COD1");
    expect(await codigos()).toHaveLength(10);
    expect(screen.queryByText(/Se muestran \d/)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Limpiar filtros" })).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  });

  it("A-2: aplicar un filtro que conserva dos páginas también vuelve a la primera", async () => {
    servidor.estado.filas[2026] = doceFilas();
    montar();
    await tabla();
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    await filtrarTexto("CÓDIGO TRÁMITE", "cod");
    expect((await codigos())[0]).toBe("COD1");
  });

  it.each([
    ["279000"], ["279.000"], ["$ 279.000"],
  ])("A-3: buscar %s en TOTAL encuentra $ 279.000", async (texto) => {
    servidor.estado.filas[2026] = [fila({ totalCop: 279000 }), fila({ id: "f2", templateProcedureCode: "OTRA" })];
    montar();
    await tabla();
    await filtrarTexto("TOTAL", texto);
    expect(await codigos()).toEqual(["TRASPASO"]);
    expect((await celdaDe("Q")).textContent?.replace(/\s/g, " ")).toContain("$ 279.000");
  });

  it("NO APLICA se busca como texto y Fila base es una opción de VARIANTE", async () => {
    servidor.estado.filas[2026] = [fila({ cuplCop: 5 }), fila({ id: "f2", templateProcedureCode: "OTRA", variant: "Bloque 2" })];
    montar();
    await tabla();
    await filtrarTexto("CUPL (MINISTERIO + RUNT EN UN COBRO)", "no aplica");
    expect(await codigos()).toEqual(["OTRA"]);
    await user.click(screen.getByText("Limpiar filtros"));
    const panel = await abrirFiltro("VARIANTE");
    expect(within(panel).getAllByRole("checkbox")).toHaveLength(2);
    await user.click(within(panel).getByRole("checkbox", { name: "Fila base" }));
    await user.click(within(panel).getByRole("button", { name: "Aplicar" }));
    expect(await codigos()).toEqual(["TRASPASO"]);
  });

  it("A-4: sin coincidencias se ve el vacío de filtros con la cabecera, no el texto de año vacío", async () => {
    montar();
    await tabla();
    await filtrarTexto("OBSERVACIÓN", "no existe");
    const t = await tabla();
    expect(within(t).getByText("Ningún registro coincide con los filtros")).toBeInTheDocument();
    expect(within(t).getAllByRole("columnheader")).toHaveLength(22);
    expect(screen.queryByText(/Este año aún no tiene tarifario/)).not.toBeInTheDocument();
    expect(screen.getByText("Se muestran 0 de 1.")).toBeInTheDocument();
    await user.click(within(t).getByRole("button", { name: "Limpiar filtros" }));
    expect(await codigos()).toEqual(["TRASPASO"]);
  });

  it("A-5: variantes, bloques del PDF y SIN TIPO ACTIVO se ven sin aplicar nada", async () => {
    servidor.estado.filas[2026] = [
      fila(),
      fila({ id: "f2", templateProcedureCode: "B", variant: "Bloque 2 PDF", flitTypeRaw: "VARIANTE", procedureTypeId: null }),
      fila({ id: "f3", templateProcedureCode: "C", flitTypeRaw: "SIN TIPO ACTIVO", procedureTypeId: null }),
    ];
    montar();
    expect(await codigos()).toEqual(["TRASPASO", "B", "C"]);
  });

  it("A-15: cambiar de año limpia los filtros y un año nuevo se ve vacío hasta la primera carga", async () => {
    servidor.estado.filas[2025] = [fila({ year: 2025, templateProcedureCode: "DE_2025" })];
    servidor.estado.anios.items.push({ id: "a2027", year: 2027, createdAt: "" });
    montar();
    await tabla();
    await filtrarTexto("CÓDIGO TRÁMITE", "nada");
    await user.selectOptions(screen.getByLabelText("Año tarifario"), "2025");
    expect(await screen.findByText("DE_2025")).toBeInTheDocument();
    expect(screen.queryByText(/Se muestran \d/)).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Año tarifario"), "2027");
    expect(await screen.findByText(/Este año aún no tiene tarifario/)).toBeInTheDocument();
  });

  it("A-19: el filtro se abre, aplica y cierra con teclado, y anuncia que está activo", async () => {
    montar();
    await tabla();
    boton("Filtrar por CLASE").focus();
    await user.keyboard("{Enter}");
    await waitFor(() => expect(screen.getByRole("checkbox", { name: "CARRO" })).toHaveFocus());
    await user.keyboard(" {Enter}");
    expect(boton("Filtrar por CLASE (CLASE: filtro activo)")).toHaveFocus();
  });
});

describe("§5 — marca de impuesto", () => {
  const interruptor = () => screen.findByRole("switch", { name: MARCA });

  it("A-6: muestra el valor del servidor con texto, también en un año sin filas", async () => {
    servidor.estado.filas[2026] = [];
    servidor.estado.cobra[2026] = true;
    montar();
    expect(await interruptor()).toBeChecked();
    const region = await bloque("Impuesto o semaforización");
    expect(within(region).getByRole("heading", { level: 2 })).toHaveTextContent("Impuesto o semaforización");
    expect(region).toHaveTextContent("Sí cobra");
    expect(await interruptor()).toHaveAccessibleDescription("La cotización lo mostrará como aviso. No se suma al total.");
  });

  it("va entre el año y la carga del Excel", async () => {
    montar();
    const s = await interruptor();
    const sigue = Node.DOCUMENT_POSITION_FOLLOWING;
    expect(screen.getByLabelText("Año tarifario").compareDocumentPosition(s) & sigue).toBeTruthy();
    expect(s.compareDocumentPosition(boton("Cargar tarifario desde Excel")) & sigue).toBeTruthy();
  });

  it("A-7: al pulsar hace un PUT; mientras viaja se bloquea y el valor final es el de la respuesta", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PUT, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    const s = await interruptor();
    await user.click(s);
    expect(s).toBeDisabled();
    expect(s).toHaveAttribute("aria-busy", "true");
    expect(await bloque("Impuesto o semaforización")).toHaveTextContent("Guardando…");
    expect(cuerpos("PUT")).toEqual([{ chargesTaxOrSemaforizacion: true }]);
    // Un control deshabilitado pierde el foco en el navegador; al terminar lo recupera.
    act(() => (document.activeElement as HTMLElement).blur());
    // La respuesta manda, aunque no sea lo pedido.
    soltar(json(200, { chargesTaxOrSemaforizacion: false }));
    expect(await screen.findByText("Marca de impuesto actualizada.")).toBeInTheDocument();
    expect(s).not.toBeChecked();
    expect(s).toBeEnabled();
    expect(s).toHaveFocus();
    expect(await bloque("Impuesto o semaforización")).toHaveTextContent("No cobra");
  });

  it("A-7: el cambio persiste al volver a entrar", async () => {
    const { unmount } = montar();
    await user.click(await interruptor());
    await waitFor(async () => expect(await interruptor()).toBeChecked());
    unmount();
    montar();
    expect(await interruptor()).toBeChecked();
  });

  it.each([
    [500, undefined, "No se pudo guardar la marca de impuesto. Inténtalo de nuevo."],
    [422, { error: "flag_obligatorio" }, "No se pudo guardar la marca de impuesto. Inténtalo de nuevo."],
    [404, { error: "anio_no_encontrado" }, "Ese año tarifario ya no existe. Elige otro."],
    [404, { error: "organismo_no_encontrado" }, "No se encontró el organismo."],
    [403, undefined, SIN_PERMISO],
    [401, { error: "actor_requerido" }, "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
  ])("A-7, A-17: un %i (%o) vuelve al valor anterior y lo explica en el bloque", async (estado, cuerpo, texto) => {
    servidor.estado.cobra[2026] = true;
    servidor.fijas.set(PUT, () => json(estado, cuerpo));
    montar();
    await user.click(await interruptor());
    const region = await bloque("Impuesto o semaforización");
    expect(await within(region).findByRole("alert")).toHaveTextContent(texto);
    expect(await interruptor()).toBeChecked();
    expect(region).toHaveTextContent("Sí cobra");
    servidor.fijas.clear();
    await user.click(await interruptor());
    await waitFor(() => expect(within(region).queryByRole("alert")).not.toBeInTheDocument());
  });

  it("CR-1: un 409 lo explica, vuelve a leer las filas y el aviso sigue visible con el valor actual", async () => {
    servidor.fijas.set(PUT, () => {
      servidor.estado.cobra[2026] = true;
      return json(409, { error: "conflicto_concurrencia" });
    });
    montar();
    await user.click(await interruptor());
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2));
    await waitFor(async () => expect(await interruptor()).toBeChecked());
    expect(within(await bloque("Impuesto o semaforización")).getByRole("alert")).toHaveTextContent(
      "Otra persona cambió este tarifario al mismo tiempo. Revisa el valor actual e inténtalo de nuevo.",
    );
    expect(await interruptor()).toBeEnabled();
  });

  it("CR-1: tras el 409 el foco vuelve al interruptor cuando reaparece", async () => {
    servidor.fijas.set(PUT, () => json(409, { error: "conflicto_concurrencia" }));
    montar();
    await user.click(await interruptor());
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2));
    await waitFor(async () => expect(await interruptor()).toHaveFocus());
  });

  it("CR-2: mientras se guarda no se cambia de año, no se crea otro, no se confirma una carga ni se edita una fila", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PUT, () => new Promise<Response>((r) => (soltar = r)));
    servidor.estado.lotes[2026] = [lote()];
    montar();
    await tabla();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    const controles = () => [
      screen.getByLabelText("Año tarifario"), boton("Nuevo año"), boton("Confirmar carga"), screen.getByLabelText(LAPIZ),
    ];
    controles().forEach((c) => expect(c).toBeEnabled());
    await user.click(await interruptor());
    controles().forEach((c) => expect(c).toBeDisabled());
    // No es la lectura del archivo: la zona de carga no se da por ocupada.
    expect(screen.queryByText("Leyendo el archivo…")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Elegir archivo/ })).toBeEnabled();
    soltar(json(200, { chargesTaxOrSemaforizacion: true }));
    await screen.findByText("Marca de impuesto actualizada.");
    await waitFor(() => controles().forEach((c) => expect(c).toBeEnabled()));
  });

  it("CR-3: mientras se lee el archivo, el lápiz y el interruptor están deshabilitados", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/preview")}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await tabla();
    await user.click(boton("Cargar tarifario desde Excel"));
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "elegido.xlsx"));
    await user.click(boton("Previsualizar carga"));
    expect(screen.getByLabelText(LAPIZ)).toBeDisabled();
    expect(await interruptor()).toBeDisabled();
    expect(await interruptor()).not.toHaveAttribute("aria-busy", "true");
    soltar(json(200, lote()));
    await waitFor(async () => expect(await interruptor()).toBeEnabled());
    expect(screen.getByLabelText(LAPIZ)).toBeEnabled();
  });

  it("A-8: cargando o con el GET fallido no hay interruptor; Reintentar repite el GET de filas", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(GET_FILAS, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    expect(await screen.findByText("Cargando la marca de impuesto…")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    soltar(json(500));
    expect(await screen.findByText("No se pudo cargar la marca de impuesto.")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    expect(screen.queryByText(/^(Sí|No) cobra$/)).not.toBeInTheDocument();
    servidor.fijas.clear();
    servidor.estado.cobra[2026] = true;
    const region = await bloque("Impuesto o semaforización");
    await user.click(within(region).getByRole("button", { name: "Reintentar" }));
    expect(await interruptor()).toBeChecked();
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2);
  });

  it("sin años no se monta", async () => {
    servidor.estado.anios.items = [];
    montar();
    await screen.findByText(/Aún no hay años tarifarios/);
    expect(screen.queryByText("Impuesto o semaforización")).not.toBeInTheDocument();
  });

  it("tras confirmar una carga se vuelve a leer", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/l1/confirm")}`, () => {
      servidor.estado.cobra[2026] = true;
      return json(200, lote({ status: "confirmed" }));
    });
    montar();
    expect(await interruptor()).not.toBeChecked();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    await user.click(boton("Confirmar carga"));
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirmar carga" }));
    await waitFor(async () => expect(await interruptor()).toBeChecked());
  });
});

describe("§6 — modal Editar TOTAL", () => {
  it("A-9: cuatro secciones, las 21 columnas y un solo campo editable, con el foco puesto", async () => {
    montar();
    const modal = await abrirModal();
    expect(modal).toHaveTextContent("TRASPASO · Fila base · CARRO");
    expect(within(modal).getAllByRole("heading", { level: 3 }).map((h) => h.textContent)).toEqual([
      "Identificación", "Conceptos", "Total y control", "Documento",
    ]);
    const terminos = [...modal.querySelectorAll("dt")].map((d) => d.textContent);
    expect([...terminos, "TOTAL"].sort()).toEqual(COLUMNAS_TARIFARIO.map((c) => c.encabezado).sort());
    expect(modal.querySelectorAll("input, select, textarea, [role=switch], [role=combobox]")).toHaveLength(1);
    expect(campoTotal()).toHaveFocus();
    expect(campoTotal()).toBeRequired();
    expect(campoTotal()).toHaveValue("155000");
    expect(campoTotal()).toHaveAttribute("inputmode", "numeric");
    expect(campoTotal()).toHaveAccessibleDescription("Pesos enteros, sin centavos. Con 0 la tarifa queda No disponible.");
    const total = within(modal).getByRole("region", { name: "Total y control" });
    expect(total.textContent?.replace(/\s/g, " ")).toContain("SUMA DE CONCEPTOS$ 155.000");
    expect(total).toHaveTextContent("CONTROLOK");
    expect(total).toHaveTextContent("El servidor los calcula al guardar.");
    expect(within(modal).getByRole("region", { name: "Conceptos" })).toHaveTextContent("NO APLICA");
  });

  it.each([[null, ""], [0, "0"], [279000, "279000"]])("TOTAL %s abre el campo con «%s»", async (totalCop, valor) => {
    servidor.estado.filas[2026] = [fila({ totalCop })];
    montar();
    await abrirModal();
    expect(campoTotal()).toHaveValue(valor);
  });

  it("U-1: con el foco se ve lo escrito; al salir agrupa miles, y al volver se puede editar", async () => {
    montar();
    await abrirModal();
    await escribirTotal("$ 1234567,00");
    expect(campoTotal()).toHaveValue("$ 1234567,00");
    await user.tab();
    expect(campoTotal()).toHaveValue("1.234.567");
    await user.click(campoTotal());
    expect(campoTotal()).toHaveValue("1234567");
  });

  it.each([
    ["279000,50", "Tiene centavos. Escribe pesos enteros."],
    ["-5", "No se reconoce el valor. Escribe solo pesos enteros, por ejemplo 279.000."],
    ["1234567890123", "El valor máximo es 999.999.999.999."],
  ])("U-1: «%s» conserva el texto, se explica al salir y con Enter, y no se envía", async (texto, mensaje) => {
    montar();
    await abrirModal();
    await escribirTotal(texto);
    // Enter sin salir del campo también valida.
    await user.keyboard("{Enter}");
    expect(campoTotal()).toHaveAccessibleDescription(new RegExp(mensaje.replace(/\./g, "\\.")));
    expect(campoTotal()).toBeInvalid();
    expect(campoTotal()).toHaveValue(texto);
    // Al corregir, el error se va; al salir con el mismo texto malo, vuelve.
    await user.type(campoTotal(), "x");
    expect(campoTotal()).toBeValid();
    await user.keyboard("{Backspace}");
    await user.tab();
    expect(campoTotal()).toBeInvalid();
    expect(campoTotal()).toHaveValue(texto);
    expect(cuerpos("PATCH")).toHaveLength(0);
  });

  it("U-1: «Sin cambios» compara el valor, no el texto, y Enter envía el importe interpretado", async () => {
    montar();
    await abrirModal();
    await escribirTotal("155.000,00");
    await user.keyboard("{Enter}");
    expect(campoTotal()).toHaveAccessibleDescription(/No hay cambios por guardar\./);
    await escribirTotal("279.000,00");
    await user.keyboard("{Enter}");
    await waitFor(() => expect(cuerpos("PATCH")).toEqual([{ totalCop: 279000, rowVersion: 1 }]));
  });

  it("U-1: pegar varias celdas se rechaza sin tocar el campo; una celda con su salto final se admite", async () => {
    montar();
    await abrirModal();
    for (const pegado of ["279.000\n155.000", "279.000\t155.000", "279.000\r\n155.000"]) {
      await user.clear(campoTotal());
      await user.type(campoTotal(), "7");
      await user.paste(pegado);
      expect(campoTotal()).toHaveValue("7");
      expect(campoTotal()).toHaveAccessibleDescription(/No se reconoce el valor\./);
    }
    await user.clear(campoTotal());
    await user.paste("279.000\r\n");
    expect(campoTotal()).toBeValid();
    await guardar();
    await waitFor(() => expect(cuerpos("PATCH")).toEqual([{ totalCop: 279000, rowVersion: 1 }]));
  });

  it("A-10, A-13: de 0 a un valor envía solo totalCop y rowVersion, pinta la respuesta y conserva filtros y página", async () => {
    servidor.estado.filas[2026] = doceFilas().map((f) => ({ ...f, totalCop: 0, controlStatus: "TOTAL EN CERO" }));
    servidor.fijas.set(`PATCH ${rutaTarifas(2026, "/rows/f12")}`, () =>
      json(200, fila({ id: "f12", templateProcedureCode: "COD12", totalCop: 279000, controlStatus: "REVISAR", rowVersion: 2 })),
    );
    montar();
    await tabla();
    await filtrarTexto("CÓDIGO TRÁMITE", "cod");
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    const nombre = "Editar COD12 · Fila base · CARRO";
    await abrirModal(nombre);
    await escribirTotal("279000");
    await guardar();
    expect(await screen.findByText("TOTAL actualizado. La fila ya se puede usar al cotizar.")).toBeInTheDocument();
    expect(cuerpos("PATCH")).toEqual([{ totalCop: 279000, rowVersion: 1 }]);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await codigos()).toEqual(["COD11", "COD12"]);
    expect(await celdaDe("Q", 1)).toHaveTextContent(/279\.000/);
    expect(await celdaDe("S", 1)).toHaveTextContent("REVISAR");
    expect(screen.getByText("Se muestran 12 de 12.")).toBeInTheDocument();
    expect(boton(nombre)).toHaveFocus();
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
  });

  it("dos correcciones seguidas: la segunda envía el rowVersion de la respuesta", async () => {
    montar();
    await abrirModal();
    await escribirTotal("200000");
    await guardar();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await abrirModal();
    expect(campoTotal()).toHaveValue("200000");
    await escribirTotal("210000");
    await user.keyboard("{Enter}");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(cuerpos("PATCH")).toEqual([{ totalCop: 200000, rowVersion: 1 }, { totalCop: 210000, rowVersion: 2 }]);
    expect(await celdaDe("Q")).toHaveTextContent(/210\.000/);
    expect((await screen.findAllByText("TOTAL actualizado.")).length).toBeGreaterThan(0);
  });

  it("A-11: el TOTAL vacío no se envía", async () => {
    montar();
    const modal = await abrirModal();
    await escribirTotal("");
    await guardar();
    expect(within(modal).getByRole("alert")).toHaveTextContent("Escribe el TOTAL en pesos.");
    expect(campoTotal()).toBeInvalid();
    expect(campoTotal()).toHaveAccessibleDescription(/Escribe el TOTAL en pesos\./);
    expect(campoTotal()).toHaveFocus();
    expect(cuerpos("PATCH")).toHaveLength(0);
  });

  it("A-11: sin cambios no se llama a la API; con 0, sí", async () => {
    montar();
    const modal = await abrirModal();
    await guardar();
    expect(within(modal).getByRole("alert")).toHaveTextContent("No hay cambios por guardar.");
    expect(cuerpos("PATCH")).toHaveLength(0);
    await escribirTotal("0");
    await guardar();
    expect(await screen.findByText("TOTAL actualizado.")).toBeInTheDocument();
    expect(cuerpos("PATCH")).toEqual([{ totalCop: 0, rowVersion: 1 }]);
  });

  it("A-11: una fila sin TOTAL admite 0, porque vacío y 0 son distintos", async () => {
    servidor.estado.filas[2026] = [fila({ totalCop: null })];
    montar();
    await abrirModal();
    await escribirTotal("0");
    await guardar();
    await waitFor(() => expect(cuerpos("PATCH")).toEqual([{ totalCop: 0, rowVersion: 1 }]));
  });

  it.each([
    ["total_obligatorio", "Escribe el TOTAL en pesos."],
    ["total_invalido", "El TOTAL debe ser un número entero de 0 en adelante."],
  ])("el 422 %s se muestra junto al campo", async (error, texto) => {
    servidor.fijas.set(PATCH, () => json(422, { error }));
    montar();
    await abrirModal();
    await escribirTotal("5");
    await guardar();
    await waitFor(() => expect(campoTotal()).toHaveAccessibleDescription(new RegExp(texto)));
    expect(campoTotal()).toBeInvalid();
  });

  it.each([
    ["500", () => json(500), "No se pudo actualizar el TOTAL. Inténtalo de nuevo."],
    ["row_version_obligatorio", () => json(422, { error: "row_version_obligatorio" }), "No se pudo actualizar el TOTAL. Inténtalo de nuevo."],
    ["red", () => Promise.reject(new TypeError("Failed to fetch")), "No se pudo actualizar el TOTAL. Inténtalo de nuevo."],
    ["403", () => json(403), SIN_PERMISO],
  ])("A-17: un fallo %s se explica en el modal, conserva lo escrito y se puede reintentar", async (_, respuesta, texto) => {
    servidor.fijas.set(PATCH, respuesta);
    montar();
    const modal = await abrirModal();
    await escribirTotal("279000");
    await guardar();
    const aviso = await within(modal).findByRole("alert");
    expect(aviso).toHaveTextContent(texto);
    // U-2: va en el pie, junto a los botones, y no en el cuerpo, que se desplaza.
    expect(aviso.closest("form")).toBeNull();
    expect(aviso.parentElement).toContainElement(boton("Guardar"));
    expect(campoTotal()).toHaveValue("279.000");
    servidor.fijas.clear();
    await guardar();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  it("guardando: el modal no se cierra y un doble clic envía una sola corrección", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(PATCH, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    const modal = await abrirModal();
    await escribirTotal("279000");
    await user.dblClick(enDialogo().getByRole("button", { name: "Guardar" }));
    expect(enDialogo().getByRole("button", { name: "Guardar" })).toHaveAttribute("aria-busy", "true");
    expect(campoTotal()).toHaveAttribute("readonly");
    await user.keyboard("{Escape}");
    expect(modal).toBeInTheDocument();
    expect(cuerpos("PATCH")).toHaveLength(1);
    soltar(json(200, fila({ totalCop: 279000, rowVersion: 2 })));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  it.each([
    [409, "conflicto_concurrencia", "Otra persona cambió esta fila. Recarga para ver los datos actuales."],
    [404, "fila_no_encontrada", "Esta fila ya no está en el tarifario vigente."],
  ])("A-12: un %i deja el modal abierto con su texto y solo permite recargar", async (estado, error, texto) => {
    servidor.fijas.set(PATCH, () => {
      servidor.estado.filas[2026] = [fila({ totalCop: 999000, rowVersion: 7 })];
      return json(estado, { error });
    });
    montar();
    const modal = await abrirModal();
    await escribirTotal("279000");
    await guardar();
    expect(await within(modal).findByRole("alert")).toHaveTextContent(texto);
    expect(within(modal).queryByRole("button", { name: "Guardar" })).not.toBeInTheDocument();
    // Enter en el campo tampoco reenvía.
    await user.type(campoTotal(), "{Enter}");
    expect(cuerpos("PATCH")).toHaveLength(1);
    await user.click(within(modal).getByRole("button", { name: "Cerrar y recargar" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await screen.findByText(/999\.000/)).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  });

  it.each([
    ["una variante", { variant: "Bloque 2" }, "Editar TRASPASO · Bloque 2 · CARRO"],
    ["una fila sin tipo activo", { flitTypeRaw: "SIN TIPO ACTIVO", procedureTypeId: null }, LAPIZ],
  ])("A-14: en %s el modal avisa que no se usa al cotizar", async (_, over, nombre) => {
    servidor.estado.filas[2026] = [fila({ ...over, totalCop: 0 })];
    montar();
    const modal = await abrirModal(nombre);
    expect(within(modal).getByRole("region", { name: "Total y control" })).toHaveTextContent(
      "Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.",
    );
    await escribirTotal("5000");
    await guardar();
    expect(await screen.findByText("TOTAL actualizado.")).toBeInTheDocument();
  });

  it("A-14: en una fila base con TOTAL en cero no hay aviso", async () => {
    servidor.estado.filas[2026] = [fila({ totalCop: 0 })];
    montar();
    expect(await abrirModal()).not.toHaveTextContent("no se usa al cotizar");
  });

  it("A-18: con isQuotable del servidor, manda ese valor", async () => {
    servidor.estado.filas[2026] = [fila({ totalCop: 0, isQuotable: false })];
    servidor.fijas.set(PATCH, () => json(200, fila({ totalCop: 5000, rowVersion: 2, isQuotable: false })));
    montar();
    await abrirModal();
    await escribirTotal("5000");
    await guardar();
    expect(await screen.findByText("TOTAL actualizado.")).toBeInTheDocument();
  });

  it("si la fila guardada deja de cumplir el filtro, desaparece y el foco pasa al título", async () => {
    servidor.estado.filas[2026] = [
      fila({ totalCop: 0, controlStatus: "TOTAL EN CERO" }),
      fila({ id: "f2", templateProcedureCode: "OTRA", totalCop: 0, controlStatus: "TOTAL EN CERO" }),
    ];
    montar();
    await tabla();
    await filtrarOpcion("CONTROL", "TOTAL EN CERO");
    await abrirModal();
    await escribirTotal("279000");
    await guardar();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(await codigos()).toEqual(["OTRA"]);
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  });

  it("A-19: Escape cierra sin guardar y devuelve el foco al lápiz", async () => {
    montar();
    await abrirModal();
    await escribirTotal("279000");
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(boton(LAPIZ)).toHaveFocus();
    expect(cuerpos("PATCH")).toHaveLength(0);
  });
});

describe("la carga en curso no se pierde", () => {
  it("corregir un TOTAL, recargar tras un 409 y cambiar la marca conservan el archivo elegido", async () => {
    montar();
    await tabla();
    await user.click(boton("Cargar tarifario desde Excel"));
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "elegido.xlsx"));
    await user.click(screen.getByRole("switch"));
    await screen.findByText("Marca de impuesto actualizada.");
    await abrirModal();
    await escribirTotal("279000");
    await guardar();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    servidor.fijas.set(PATCH, () => json(409, { error: "conflicto_concurrencia" }));
    await abrirModal();
    await escribirTotal("1");
    await guardar();
    await user.click(await screen.findByRole("button", { name: "Cerrar y recargar" }));
    await tabla();
    expect(screen.getByText("elegido.xlsx")).toBeInTheDocument();
    expect(boton("Previsualizar carga")).toBeEnabled();
  });

  // HU #15319 (A.6): una fila guardada la bloquea al momento; la marca, cuando el servidor lo dice.
  describe("CR-4: guardar relee el historial y la vista previa que quedó atrás se bloquea", () => {
    const VIEJA = "El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.";
    const LOTES = rutaTarifas(2026, "/imports");
    const corregir = async () => {
      await abrirModal();
      await escribirTotal("279000");
      await guardar();
      await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    };
    const marcar = async () => {
      await user.click(screen.getByRole("switch"));
      await screen.findByText("Marca de impuesto actualizada.");
    };

    it.each([
      ["una fila", corregir, true, true], ["una fila", corregir, undefined, true],
      ["la marca", marcar, true, true], ["la marca", marcar, undefined, false],
    ])("al guardar %s (caso %#)", async (_, cambiar, isStale, bloquea) => {
      servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/preview")}`, () => {
        servidor.estado.lotes[2026] = [lote()];
        return json(200, lote());
      });
      montar();
      await tabla();
      await user.click(boton("Cargar tarifario desde Excel"));
      await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "elegido.xlsx"));
      await user.click(boton("Previsualizar carga"));
      expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
      const lecturas = servidor.contar("GET", LOTES);
      servidor.estado.lotes[2026] = [lote({ isStale })];
      await cambiar();
      await waitFor(() => expect(servidor.contar("GET", LOTES)).toBe(lecturas + 1));
      const vista = screen.getByRole("region", { name: "Vista previa" });
      if (bloquea) {
        expect(await within(vista).findByText(VIEJA)).toBeInTheDocument();
        expect(within(vista).queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
      } else {
        await screen.findByRole("table", { name: "Historial de cargas 2026" });
        expect(within(vista).queryByText(VIEJA)).not.toBeInTheDocument();
        expect(within(vista).getByRole("button", { name: "Confirmar carga" })).toBeEnabled();
      }
      expect(screen.getByText("elegido.xlsx")).toBeInTheDocument();
    });
  });
});
