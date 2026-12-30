// HU #15296 — filtros por columna y marca de impuesto, contra un servidor simulado (spec §4, §5 y §8). El TOTAL se corrige en
// «Editar fila»: `OtTarifarioFilasManuales.test.tsx`.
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
const PUT_FILA = `PUT ${rutaTarifas(2026, "/rows/f1")}`;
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
  return screen.getByRole("dialog", { name: "Editar fila" });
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
    servidor.fijas.set(PUT_FILA, () => json(409, { error: "conflicto_concurrencia" }));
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
