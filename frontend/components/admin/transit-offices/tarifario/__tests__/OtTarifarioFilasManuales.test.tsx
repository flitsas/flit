// HU #15319 — crear, editar y retirar filas del tarifario, contra un servidor simulado (spec Parte A).
// Incluye la corrección del TOTAL de la HU #15296, que ahora se hace en «Editar fila».
// Uso de ejemplo: <ToastProvider><OtTarifarioSection transitOfficeId="ot-1" /></ToastProvider>
import { configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import type { OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { OtTarifarioSection } from "../OtTarifarioSection";
import { crearServidor, fila, json, lote, OPCIONES, OT, RUTA_OPCIONES, rutaTarifas } from "./servidor-tarifario";

// Flujos completos sobre una tabla ancha: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 20_000 });
configure({ asyncUtilTimeout: 5_000 });

const nav = vi.hoisted(() => ({ router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => nav.router, useSearchParams: () => new URLSearchParams() }));

const FILAS = rutaTarifas(2026, "/rows");
const F1 = `${FILAS}/f1`;
const SIN_PERMISO = "No tienes permiso para administrar el tarifario de este organismo.";
const VIEJA = "El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo.";
const NOMBRE = "TRASPASO · Fila base · CARRO";
const importada = (over: Partial<OtTariffRow> = {}) =>
  fila({ origin: "import", isQuotable: true, flitTypeRecognized: true, updatedAt: "2026-12-29T15:00:00Z", ...over });

let servidor: ReturnType<typeof crearServidor>;
let user: ReturnType<typeof userEvent.setup>;
const aLaVista = vi.fn();

beforeEach(() => {
  servidor = crearServidor();
  servidor.estado.filas[2026] = [importada()];
  user = userEvent.setup({ applyAccept: false, delay: null, pointerEventsCheck: 0 });
  sessionStorage.clear();
  aLaVista.mockReset();
  // jsdom no implementa scrollIntoView.
  Element.prototype.scrollIntoView = aLaVista;
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const montar = () =>
  render(
    <ToastProvider>
      <OtTarifarioSection transitOfficeId={OT} />
    </ToastProvider>,
  );
const tabla = (anio = 2026) =>
  waitFor(() => {
    const t = document.querySelector<HTMLTableElement>(`table[aria-label="Filas del tarifario ${anio}"]`);
    expect(t).not.toBeNull();
    return t!;
  });
/** Texto de una fila, sin los rótulos de la tarjeta móvil. */
const celdas = async (i = 0) =>
  [...(await tabla()).tBodies[0].rows[i].cells].map((c) => {
    const copia = c.cloneNode(true) as HTMLElement;
    copia.querySelector(".lg\\:hidden")?.remove();
    return (copia.textContent ?? "").replace(/\s+/g, " ").trim();
  });
const columna = (letra: string) => letra.charCodeAt(0) - 65;
const ORIGEN = 21;
const dialogo = () => within(document.querySelector<HTMLElement>('[role="dialog"]')!);
const sinDialogo = () => waitFor(() => expect(document.querySelector('[role="dialog"]')).toBeNull());
const pulsar = (nombre: string) => user.click(dialogo().getByRole("button", { name: nombre }));
const campo = (nombre: string) => dialogo().getByLabelText<HTMLInputElement>(nombre);
const escribir = async (nombre: string, texto: string) => {
  await user.clear(campo(nombre));
  if (texto) await user.type(campo(nombre), texto);
};
const elegir = async (nombre: string, opcion: string) => {
  await user.click(campo(nombre));
  await user.click(dialogo().getByRole("option", { name: opcion }));
};
const opcionesDe = async (nombre: string) => {
  await user.click(campo(nombre));
  const textos = dialogo().getAllByRole("option").map((o) => o.textContent);
  await user.keyboard("{Escape}");
  return textos;
};
const nueva = async () => {
  await user.click(await screen.findByRole("button", { name: "Nueva fila" }));
  await waitFor(() => expect(dialogo().queryByText("Cargando opciones…")).not.toBeInTheDocument());
};
const editar = async (nombre = NOMBRE) => {
  await tabla();
  await user.click(screen.getByLabelText(`Editar ${nombre}`));
};
const retirar = async (nombre = NOMBRE) => {
  await tabla();
  await user.click(await screen.findByLabelText(`Retirar ${nombre}`));
};
/** Lo mínimo para crear: código, clase y tipo. */
const diligenciar = async () => {
  await elegir("CÓDIGO TRÁMITE", "MATRICULA · Matrícula inicial");
  await elegir("CLASE", "MOTO · Motocicleta");
  await elegir("TIPO EN FLIT", "MATRICULA_INICIAL · Matrícula");
};
/** Como Enter en un campo: envía sin quitarle el foco. jsdom no lo hace porque el botón va en el pie, fuera del `form`. */
const enviarSinSalir = () => fireEvent.submit(document.querySelector('[role="dialog"] form')!);
const cuerpos = (metodo: string) =>
  servidor.llamadas
    .filter((l) => l.metodo === metodo && l.ruta.startsWith(FILAS))
    .map((l) => JSON.parse(String(l.cuerpo)) as Record<string, unknown>);
const filtrarOpcion = async (nombre: string, opcion: string) => {
  await user.click(screen.getByLabelText(`Filtrar por ${nombre}`));
  const panel = within(screen.getByLabelText(`Filtro de ${nombre}`));
  await user.click(panel.getByRole("checkbox", { name: opcion }));
  await user.click(panel.getByRole("button", { name: "Aplicar" }));
};

/** Cuerpo de la fila `f1` tal como está. */
const F1_COMPLETA = {
  templateProcedureCode: "TRASPASO", procedureName: "Traspaso", variant: null, vehicleTariffClassId: "c1",
  documentName: "Traspaso de propiedad", flitTypeRaw: "TRASPASO_STANDARD", organismRightsCop: 100000,
  ministryRightsCop: 20000, runtRightsCop: 30000, cuplCop: null, licenseOrPlateCop: 5000, plateSpeciesCop: null,
  plateIssueCop: null, provisionalPermitCop: null, taxiStickersCop: null, operationCardCop: null, totalCop: 155000,
  sourcePage: "3", observation: null,
};

describe("A.2 — columna Origen", () => {
  it("va antes de Acciones, con filtro, y dice el último cambio solo si se hizo a mano", async () => {
    servidor.estado.filas[2026] = [
      importada(),
      importada({ id: "f2", templateProcedureCode: "B", origin: "manual" }),
      importada({ id: "f3", templateProcedureCode: "C", origin: "import_edited" }),
    ];
    montar();
    const encabezados = within(await tabla()).getAllByRole("columnheader");
    expect(encabezados).toHaveLength(23);
    expect(encabezados[20]).toHaveTextContent("OBSERVACIÓN");
    expect(encabezados[ORIGEN]).toHaveTextContent("Origen");
    expect([(await celdas(0))[ORIGEN], (await celdas(1))[ORIGEN], (await celdas(2))[ORIGEN]]).toEqual([
      "Importada", "ManualÚltimo cambio: 29/12/2026 10:00", "Importada y editadaÚltimo cambio: 29/12/2026 10:00",
    ]);
    expect((await tabla()).tBodies[0].rows[0].cells[ORIGEN].querySelector(".lg\\:hidden")).toHaveTextContent("Origen");
    expect(screen.getByText(/Origen y Acciones no forman parte de la plantilla\.$/)).toBeInTheDocument();
    // O1: por debajo de 1024 px son tarjetas y no hay nada que desplazar.
    expect(screen.getByText("Desplaza la tabla en horizontal para ver todas las columnas.")).toHaveClass("max-lg:hidden");
    await filtrarOpcion("Origen", "Manual");
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
    expect((await celdas())[0]).toBe("B");
  });
});

describe("AC1 — crear", () => {
  it("A-1, A-3, A-4: la fila aparece con Origen Manual y con la suma y el CONTROL del servidor", async () => {
    montar();
    await nueva();
    expect(screen.getByRole("dialog", { name: "Nueva fila" })).toBeInTheDocument();
    // Los selectores abren su lista al recibir el foco: al entrar no debe taparse el formulario.
    expect(dialogo().queryByRole("listbox")).not.toBeInTheDocument();
    expect(dialogo().getByText("Los campos con * son obligatorios.")).toHaveFocus();
    expect(dialogo().getAllByRole("group").map((g) => g.querySelector("legend")?.textContent)).toEqual([
      "Identificación", "Conceptos", "Total y control", "Documento",
    ]);
    // 21 columnas menos las dos que calcula el servidor.
    expect(document.querySelectorAll('[role="dialog"] :is(input, textarea)')).toHaveLength(19);
    expect(dialogo().queryByLabelText(/SUMA DE CONCEPTOS|CONTROL/)).not.toBeInTheDocument();
    expect(dialogo().getByText("Se calculan al guardar.")).toBeInTheDocument();
    await diligenciar();
    await escribir("DERECHOS DEL ORGANISMO", "100.000");
    await escribir("DERECHOS RUNT", "0");
    await escribir("TOTAL (pesos)", "$ 100.000,00");
    await escribir("OBSERVACIÓN", " Nota ");
    // La pantalla no adelanta el cálculo.
    expect(dialogo().getByRole("group", { name: "Total y control" })).not.toHaveTextContent(/100\.000|OK/);
    await pulsar("Crear fila");
    await sinDialogo();
    expect(await screen.findByText("Fila creada.")).toBeInTheDocument();
    expect(cuerpos("POST")).toEqual([
      {
        templateProcedureCode: "MATRICULA", procedureName: null, variant: null, vehicleTariffClassId: "c2",
        documentName: null, flitTypeRaw: "MATRICULA_INICIAL", organismRightsCop: 100000, ministryRightsCop: null,
        runtRightsCop: 0, cuplCop: null, licenseOrPlateCop: null, plateSpeciesCop: null, plateIssueCop: null,
        provisionalPermitCop: null, taxiStickersCop: null, operationCardCop: null, totalCop: 100000,
        sourcePage: null, observation: "Nota",
      },
    ]);
    const nuevaFila = await celdas(1);
    expect(["A", "B", "C", "D", "G", "H", "I", "Q", "R", "S"].map((l) => nuevaFila[columna(l)])).toEqual([
      "MATRICULA", "Matrícula inicial", "Fila base", "MOTO", "$ 100.000", "NO APLICA", "$ 0", "$ 100.000", "$ 100.000", "OK",
    ]);
    expect(nuevaFila[ORIGEN]).toMatch(/^Manual/);
    expect(screen.getByRole("button", { name: "Nueva fila" })).toHaveFocus();
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
  });

  it("en un año sin filas se crea la primera y el foco pasa al título", async () => {
    servidor.estado.filas[2026] = [];
    montar();
    await nueva();
    await diligenciar();
    await pulsar("Crear fila");
    await sinDialogo();
    expect((await celdas())[columna("S")]).toBe("FALTA TOTAL");
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
    expect(screen.getAllByRole("button", { name: "Nueva fila" })).toHaveLength(1);
  });

  it("con varias páginas, la tabla pasa a la de la fila creada", async () => {
    servidor.estado.filas[2026] = Array.from({ length: 12 }, (_, i) => importada({ id: `x${i}`, templateProcedureCode: `COD${i}` }));
    montar();
    await nueva();
    await diligenciar();
    await pulsar("Crear fila");
    await sinDialogo();
    expect((await celdas(2))[0]).toBe("MATRICULA");
  });

  it("si un filtro deja fuera la fila creada, el aviso lo dice", async () => {
    montar();
    await tabla();
    await filtrarOpcion("CLASE", "CARRO");
    await nueva();
    await diligenciar();
    await pulsar("Crear fila");
    expect(await screen.findByText("Fila creada. Los filtros activos la ocultan.")).toBeInTheDocument();
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
  });

  it("A-5: con variante, TIPO EN FLIT queda en VARIANTE; al borrarla vuelve el elegido", async () => {
    montar();
    await nueva();
    await diligenciar();
    expect(await opcionesDe("TIPO EN FLIT")).toEqual([
      "TRASPASO_STANDARD · Traspaso estándar", "MATRICULA_INICIAL · Matrícula", "SIN TIPO ACTIVO",
    ]);
    await escribir("VARIANTE", "Bloque 2");
    expect(campo("TIPO EN FLIT")).toHaveValue("VARIANTE");
    expect(campo("TIPO EN FLIT")).toBeDisabled();
    expect(campo("TIPO EN FLIT")).toHaveAccessibleDescription("Las filas con variante usan siempre VARIANTE.");
    await escribir("VARIANTE", "  ");
    expect(campo("TIPO EN FLIT")).toHaveValue("MATRICULA_INICIAL · Matrícula");
    await escribir("VARIANTE", " Bloque 2 ");
    await pulsar("Crear fila");
    await sinDialogo();
    expect(cuerpos("POST")[0]).toMatchObject({ variant: "Bloque 2", flitTypeRaw: "VARIANTE" });
  });
});

describe("AC1 — editar", () => {
  it("A-2, A-4: abre con todos los datos, envía la fila completa y la siguiente edición usa el nuevo rowVersion", async () => {
    montar();
    await editar();
    expect(screen.getByRole("dialog", { name: "Editar fila" })).toHaveTextContent(NOMBRE);
    expect(campo("CÓDIGO TRÁMITE")).toHaveValue("TRASPASO · Traspaso");
    expect(campo("CLASE")).toHaveValue("CARRO · Automóvil");
    expect(campo("TIPO EN FLIT")).toHaveValue("TRASPASO_STANDARD · Traspaso estándar");
    expect(campo("DERECHOS DEL ORGANISMO")).toHaveValue("100.000");
    expect(campo("CUPL (MINISTERIO + RUNT EN UN COBRO)")).toHaveValue("");
    expect(campo("PÁGINA")).toHaveValue("3");
    expect(dialogo().getByRole("group", { name: "Total y control" })).toHaveTextContent(/SUMA DE CONCEPTOS\$\s155\.000CONTROLOK/);
    await escribir("DERECHOS DEL ORGANISMO", "0");
    await escribir("LICENCIA, TARJETA O LÁMINA", "");
    await pulsar("Guardar");
    expect(await screen.findByText("Fila actualizada.")).toBeInTheDocument();
    await sinDialogo();
    const guardada = await celdas();
    expect(["G", "K", "Q", "R", "S"].map((l) => guardada[columna(l)])).toEqual(["$ 0", "NO APLICA", "$ 155.000", "$ 50.000", "REVISAR"]);
    expect(guardada[ORIGEN]).toMatch(/^Importada y editada/);
    expect(screen.getByLabelText(`Editar ${NOMBRE}`)).toHaveFocus();
    await editar();
    await escribir("TOTAL (pesos)", "50000");
    await pulsar("Guardar");
    await sinDialogo();
    const primera = { ...F1_COMPLETA, organismRightsCop: 0, licenseOrPlateCop: null };
    expect(cuerpos("PUT")).toEqual([{ ...primera, rowVersion: 1 }, { ...primera, totalCop: 50000, rowVersion: 2 }]);
    expect(cuerpos("PATCH")).toHaveLength(0);
  });

  it.each([
    ["Traspaso", "Matrícula inicial"],
    // Escrito a mano: se conserva.
    ["Traspaso especial", "Traspaso especial"],
    ["", null],
  ])("T-1: al cambiar el código, TRÁMITE «%s» se envía como «%s»", async (antes, despues) => {
    montar();
    await editar();
    await escribir("TRÁMITE", antes);
    await elegir("CÓDIGO TRÁMITE", "MATRICULA · Matrícula inicial");
    expect(campo("TRÁMITE")).toHaveValue(despues ?? "");
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ templateProcedureCode: "MATRICULA", procedureName: despues });
  });

  it("T-1: con un código anterior inactivo no se sabe su nombre de catálogo y el texto se conserva", async () => {
    servidor.estado.filas[2026] = [importada({ templateProcedureCode: "VIEJO", procedureName: "Trámite viejo" })];
    montar();
    await editar("VIEJO · Fila base · CARRO");
    await elegir("CÓDIGO TRÁMITE", "TRASPASO · Traspaso");
    expect(campo("TRÁMITE")).toHaveValue("Trámite viejo");
  });

  it.each([
    ["el código", () => elegir("CÓDIGO TRÁMITE", "MATRICULA · Matrícula inicial"), "MATRICULA · Fila base · CARRO"],
    ["la variante", () => escribir("VARIANTE", "Bloque 2"), "TRASPASO · Bloque 2 · CARRO"],
    ["la clase", () => elegir("CLASE", "MOTO · Motocicleta"), "TRASPASO · Fila base · MOTO"],
  ])("al cambiar %s, que forma el nombre de la fila, el foco pasa al título; si no cambia, sigue en el lápiz", async (_dato, cambiar, nombre) => {
    montar();
    await editar();
    await cambiar();
    await pulsar("Guardar");
    await sinDialogo();
    expect(await screen.findByLabelText(`Editar ${nombre}`)).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
    await editar(nombre);
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    await sinDialogo();
    expect(screen.getByLabelText(`Editar ${nombre}`)).toHaveFocus();
  });

  it("A-2: una fila manual sigue siendo Manual", async () => {
    servidor.estado.filas[2026] = [importada({ origin: "manual" })];
    montar();
    await editar();
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    await sinDialogo();
    expect((await celdas())[ORIGEN]).toMatch(/^Manual/);
  });

  it("el TOTAL admite vacío y 0, que son distintos, y avisa cuando la fila ya se puede cotizar", async () => {
    montar();
    for (const [texto, enviado, enTabla] of [["", null, "—"], ["0", 0, "$ 0"], ["279.000", 279000, "$ 279.000"]] as const) {
      await editar();
      await escribir("TOTAL (pesos)", texto);
      await pulsar("Guardar");
      await sinDialogo();
      expect(cuerpos("PUT").at(-1)).toMatchObject({ totalCop: enviado });
      expect((await celdas())[columna("Q")]).toBe(enTabla);
    }
    expect(await screen.findByText("Fila actualizada. La fila ya se puede usar al cotizar.")).toBeInTheDocument();
  });

  it("sin cambios no se llama a la API, aunque el importe se escriba de otra forma", async () => {
    montar();
    await editar();
    await escribir("TOTAL (pesos)", "155.000,00");
    enviarSinSalir();
    const aviso = await dialogo().findByText("No hay cambios por guardar.");
    // No es un fallo: se informa sin interrumpir.
    expect(aviso.closest("[role]")).toHaveAttribute("role", "status");
    expect(dialogo().queryByRole("alert")).not.toBeInTheDocument();
    expect(cuerpos("PUT")).toHaveLength(0);
  });

  it("al borrar la variante de una fila guardada, el tipo queda vacío y hay que elegirlo", async () => {
    servidor.estado.filas[2026] = [importada({ variant: "Bloque 2", flitTypeRaw: "VARIANTE", procedureTypeId: null, isQuotable: false })];
    montar();
    await editar("TRASPASO · Bloque 2 · CARRO");
    expect(campo("TIPO EN FLIT")).toHaveValue("VARIANTE");
    expect(dialogo().getByText("Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.")).toBeInTheDocument();
    await escribir("VARIANTE", "");
    expect(campo("TIPO EN FLIT")).toHaveValue("");
    expect(dialogo().queryByText(/no se usa al cotizar/)).not.toBeInTheDocument();
    await pulsar("Guardar");
    expect(campo("TIPO EN FLIT")).toHaveAccessibleDescription("Elige el tipo en FLIT.");
    expect(cuerpos("PUT")).toHaveLength(0);
  });

  it("un tipo no reconocido se ve como tal, se puede conservar y sigue entre las opciones", async () => {
    servidor.estado.filas[2026] = [importada({ flitTypeRaw: "TRASPASO_X", procedureTypeId: null, flitTypeRecognized: false })];
    montar();
    await editar();
    expect(campo("TIPO EN FLIT")).toHaveValue("TRASPASO_X · No reconocido");
    expect((await opcionesDe("TIPO EN FLIT")).at(-1)).toBe("TRASPASO_X · No reconocido");
    expect(campo("TIPO EN FLIT")).toHaveAccessibleDescription("FLIT no reconoce este tipo. La fila no se usa al cotizar.");
    await escribir("VARIANTE", "Bloque 2");
    expect(campo("TIPO EN FLIT")).toHaveAccessibleDescription("Las filas con variante usan siempre VARIANTE.");
    await escribir("VARIANTE", "");
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ flitTypeRaw: "TRASPASO_X" });
  });

  it("un código o una clase inactivos se ven así y hay que elegir otro para guardar", async () => {
    servidor.estado.filas[2026] = [importada({ templateProcedureCode: "VIEJO", vehicleTariffClassId: "c9", vehicleClassCode: "VIEJA" })];
    montar();
    await editar("VIEJO · Fila base · VIEJA");
    expect(campo("CÓDIGO TRÁMITE")).toHaveValue("VIEJO · Inactivo");
    expect(campo("CLASE")).toHaveValue("VIEJA · Inactivo");
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    expect(campo("CÓDIGO TRÁMITE")).toHaveAccessibleDescription("Ese código de trámite ya no está disponible. Elige otro.");
    expect(campo("CLASE")).toHaveAccessibleDescription("Esa clase ya no está disponible. Elige otra.");
    expect(cuerpos("PUT")).toHaveLength(0);
    await elegir("CÓDIGO TRÁMITE", "TRASPASO · Traspaso");
    await elegir("CLASE", "CARRO · Automóvil");
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ templateProcedureCode: "TRASPASO", vehicleTariffClassId: "c1" });
  });
});

describe("HU #15296 — corregir el TOTAL dentro de «Editar fila»", () => {
  const TOTAL = "TOTAL (pesos)";
  const doce = (over: Partial<OtTariffRow> = {}) =>
    Array.from({ length: 12 }, (_, i) => importada({ id: `f${i + 1}`, templateProcedureCode: `COD${i + 1}`, ...over }));

  it.each([[null, ""], [0, "0"], [279000, "279.000"]])("A-9: un TOTAL %s abre el campo con «%s»", async (totalCop, valor) => {
    servidor.estado.filas[2026] = [importada({ totalCop })];
    montar();
    await editar();
    expect(campo(TOTAL)).toHaveValue(valor);
    expect(campo(TOTAL)).toHaveAttribute("inputmode", "numeric");
  });

  it("U-1: con el foco se ve lo escrito; al salir agrupa miles, y al volver se puede editar", async () => {
    montar();
    await editar();
    await escribir(TOTAL, "$ 1234567,00");
    expect(campo(TOTAL)).toHaveValue("$ 1234567,00");
    await user.tab();
    expect(campo(TOTAL)).toHaveValue("1.234.567");
    await user.click(campo(TOTAL));
    expect(campo(TOTAL)).toHaveValue("1234567");
  });

  it("U-1: Enter sin salir del campo envía el importe interpretado", async () => {
    montar();
    await editar();
    await escribir(TOTAL, "279.000,00");
    enviarSinSalir();
    await sinDialogo();
    expect(cuerpos("PUT")).toEqual([{ ...F1_COMPLETA, totalCop: 279000, rowVersion: 1 }]);
  });

  it("U-1: pegar varias celdas se rechaza sin tocar el campo; una celda con su salto final se admite", async () => {
    montar();
    await editar();
    for (const pegado of ["279.000\n155.000", "279.000\t155.000", "279.000\r\n155.000"]) {
      await escribir(TOTAL, "7");
      await user.paste(pegado);
      expect(campo(TOTAL)).toHaveValue("7");
      expect(campo(TOTAL)).toHaveAccessibleDescription(/No se reconoce el valor\./);
    }
    await user.clear(campo(TOTAL));
    await user.paste("279.000\r\n");
    expect(campo(TOTAL)).toBeValid();
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ totalCop: 279000 });
  });

  it("A-10, A-13: de 0 a un valor pinta la respuesta y conserva filtros, página y foco", async () => {
    servidor.estado.filas[2026] = doce({ totalCop: 0, controlStatus: "TOTAL EN CERO", isQuotable: false });
    servidor.fijas.set(`PUT ${FILAS}/f12`, () =>
      json(200, importada({ id: "f12", templateProcedureCode: "COD12", totalCop: 279000, controlStatus: "REVISAR", rowVersion: 2 })),
    );
    servidor.estado.opciones = {
      ...OPCIONES,
      procedureCodes: [...OPCIONES.procedureCodes, { code: "COD12", name: "Doce" }],
    };
    montar();
    await tabla();
    await filtrarOpcion("CLASE", "CARRO");
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    await editar("COD12 · Fila base · CARRO");
    await escribir(TOTAL, "279000");
    await pulsar("Guardar");
    await sinDialogo();
    expect(await screen.findByText("Fila actualizada. La fila ya se puede usar al cotizar.")).toBeInTheDocument();
    const guardada = await celdas(1);
    expect(["A", "Q", "S"].map((l) => guardada[columna(l)])).toEqual(["COD12", "$ 279.000", "REVISAR"]);
    expect(screen.getByText("Se muestran 12 de 12.")).toBeInTheDocument();
    expect(screen.getByLabelText("Editar COD12 · Fila base · CARRO")).toHaveFocus();
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
  });

  it.each([
    ["500", () => json(500), "No se pudo guardar la fila. Inténtalo de nuevo."],
    ["row_version_obligatorio", () => json(422, { error: "row_version_obligatorio" }), "No se pudo guardar la fila. Inténtalo de nuevo."],
    ["red", () => Promise.reject(new TypeError("Failed to fetch")), "No se pudo guardar la fila. Inténtalo de nuevo."],
    ["403", () => json(403), SIN_PERMISO],
  ])("A-17: un fallo %s se explica, conserva lo escrito y se puede reintentar", async (_, respuesta, texto) => {
    servidor.fijas.set(`PUT ${F1}`, respuesta);
    montar();
    await editar();
    await escribir(TOTAL, "279000");
    await pulsar("Guardar");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(texto);
    expect(campo(TOTAL)).toHaveValue("279.000");
    servidor.fijas.clear();
    await pulsar("Guardar");
    await sinDialogo();
    expect((await celdas())[columna("Q")]).toBe("$ 279.000");
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
  });

  it("A-14: una fila sin tipo activo avisa que no se usa al cotizar; una base con TOTAL en cero, no", async () => {
    servidor.estado.filas[2026] = [
      importada({ flitTypeRaw: "SIN TIPO ACTIVO", procedureTypeId: null, totalCop: 0, isQuotable: false }),
      importada({ id: "f2", templateProcedureCode: "MATRICULA", totalCop: 0, isQuotable: false }),
    ];
    montar();
    await editar("MATRICULA · Fila base · CARRO");
    expect(dialogo().queryByText(/no se usa al cotizar/)).not.toBeInTheDocument();
    await pulsar("Cancelar");
    await sinDialogo();
    await editar();
    expect(dialogo().getByRole("group", { name: "Total y control" })).toHaveTextContent("Puedes corregir el TOTAL, pero esta fila no se usa al cotizar.");
    await escribir(TOTAL, "5000");
    await pulsar("Guardar");
    expect(await screen.findByText("Fila actualizada.")).toBeInTheDocument();
  });

  it("A-18: con isQuotable del servidor, manda ese valor", async () => {
    servidor.estado.filas[2026] = [importada({ totalCop: 0, isQuotable: false })];
    servidor.fijas.set(`PUT ${F1}`, () => json(200, importada({ totalCop: 5000, rowVersion: 2, isQuotable: false })));
    montar();
    await editar();
    await escribir(TOTAL, "5000");
    await pulsar("Guardar");
    expect(await screen.findByText("Fila actualizada.")).toBeInTheDocument();
  });

  it("si la fila guardada deja de cumplir el filtro, desaparece, el aviso lo dice y el foco pasa al título", async () => {
    servidor.estado.filas[2026] = [
      importada({ totalCop: 0, controlStatus: "TOTAL EN CERO" }),
      importada({
        id: "f2",
        templateProcedureCode: "OTRA",
        flitTypeRaw: "SIN TIPO ACTIVO",
        procedureTypeId: null,
        totalCop: 0,
        controlStatus: "TOTAL EN CERO",
      }),
    ];
    montar();
    await tabla();
    await filtrarOpcion("CONTROL", "TOTAL EN CERO");
    await editar();
    await escribir(TOTAL, "155000");
    await pulsar("Guardar");
    await sinDialogo();
    expect(await screen.findByText(/^Fila actualizada\..*Los filtros activos la ocultan\.$/)).toBeInTheDocument();
    expect((await celdas())[0]).toBe("OTRA");
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  });
});

describe("AC4 — datos inválidos y fallos", () => {
  it("los obligatorios vacíos se explican en su campo, sin enviarse", async () => {
    montar();
    await nueva();
    for (const nombre of ["CÓDIGO TRÁMITE", "CLASE", "TIPO EN FLIT"]) expect(campo(nombre)).toBeRequired();
    await pulsar("Crear fila");
    expect(campo("CÓDIGO TRÁMITE")).toHaveAccessibleDescription("Elige el código del trámite.");
    expect(campo("CLASE")).toHaveAccessibleDescription("Elige la clase.");
    expect(campo("TIPO EN FLIT")).toHaveAccessibleDescription("Elige el tipo en FLIT.");
    expect(campo("CLASE")).toBeInvalid();
    expect(aLaVista.mock.contexts[0]).toHaveTextContent("Elige el código del trámite.");
    expect(dialogo().queryByRole("listbox")).not.toBeInTheDocument();
    expect(cuerpos("POST")).toHaveLength(0);
  });

  it.each([
    ["DERECHOS MINISTERIO", "279000,50", "Tiene centavos. Escribe pesos enteros."],
    ["TARJETA DE OPERACIÓN", "-5", "No se reconoce el valor. Escribe solo pesos enteros, por ejemplo 279.000."],
    ["TOTAL (pesos)", "1234567890123", "El valor máximo es 999.999.999.999."],
  ])("%s: «%s» se rechaza sin cambiar lo escrito, también al enviar sin salir del campo", async (nombre, texto, mensaje) => {
    montar();
    await editar();
    await escribir(nombre, texto);
    enviarSinSalir();
    await waitFor(() => expect(campo(nombre).getAttribute("aria-describedby")).toContain("error"));
    expect(dialogo().getByRole("alert")).toHaveTextContent(mensaje);
    expect(campo(nombre)).toHaveValue(texto);
    expect(campo(nombre)).toHaveFocus();
    // Al corregir, el error se va; al salir con el mismo texto malo, vuelve.
    await user.type(campo(nombre), "x");
    expect(campo(nombre)).toBeValid();
    await user.keyboard("{Backspace}");
    await user.tab();
    expect(campo(nombre)).toBeInvalid();
    expect(campo(nombre)).toHaveValue(texto);
    expect(cuerpos("PUT")).toHaveLength(0);
  });

  it("un texto demasiado largo se avisa y no se recorta", async () => {
    montar();
    await editar();
    await user.click(campo("VARIANTE"));
    await user.paste("a".repeat(121));
    await pulsar("Guardar");
    expect(campo("VARIANTE")).toHaveValue("a".repeat(121));
    expect(campo("VARIANTE")).toHaveAccessibleDescription(/Usa hasta 120 caracteres\./);
    expect(cuerpos("PUT")).toHaveLength(0);
  });

  it.each([
    ["codigo_tramite_obligatorio", "CÓDIGO TRÁMITE", "Elige el código del trámite."],
    ["codigo_tramite_desconocido", "CÓDIGO TRÁMITE", "Ese código de trámite ya no está disponible. Elige otro."],
    ["clase_obligatoria", "CLASE", "Elige la clase."],
    ["clase_desconocida", "CLASE", "Esa clase ya no está disponible. Elige otra."],
    ["tipo_flit_obligatorio", "TIPO EN FLIT", "Elige el tipo en FLIT."],
    ["tipo_flit_invalido", "TIPO EN FLIT", "Ese tipo en FLIT no es válido para esta fila."],
    ["total_invalido", "TOTAL (pesos)", "El TOTAL debe ser un número entero de 0 en adelante."],
  ])("el 422 %s se explica en %s", async (error, nombre, texto) => {
    servidor.fijas.set(`PUT ${F1}`, () => json(422, { error }));
    montar();
    await editar();
    await escribir("OBSERVACIÓN", "mía");
    await pulsar("Guardar");
    const aviso = await dialogo().findByRole("alert");
    expect(aviso).toHaveTextContent(texto);
    expect(aviso.closest("form")).not.toBeNull();
    expect(campo(nombre).getAttribute("aria-describedby")).toContain(aviso.id);
    expect(campo("OBSERVACIÓN")).toHaveValue("mía");
    if (nombre.startsWith("TOTAL")) {
      expect(campo(nombre)).toHaveFocus();
      // T-2: el error va debajo del campo; se desplaza hasta verlos juntos.
      expect(aLaVista).toHaveBeenCalledWith({ block: "nearest" });
      expect(aLaVista.mock.contexts[0]).toBe(campo(nombre).parentElement);
    } else expect(aLaVista.mock.contexts[0]).toBe(aviso);
  });

  it.each([
    [422, "concepto_invalido", "Un concepto no es válido. Usa pesos enteros o déjalo vacío."],
    [422, "texto_demasiado_largo", "Un texto supera el largo permitido."],
    [409, "grano_duplicado", "Ya existe una fila vigente con ese trámite, variante y clase."],
    [409, "tipo_flit_duplicado", "Ya hay otra fila base con ese tipo en FLIT y esa clase. Solo una puede dar el precio."],
    [422, "limite_filas", "El tarifario ya tiene 2.000 filas, que es el máximo."],
    [409, "conflicto_concurrencia", "El tarifario cambió mientras guardabas. Inténtalo de nuevo."],
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
    [500, undefined, "No se pudo guardar la fila. Inténtalo de nuevo."],
  ])("A-6: al crear, un %i %s va en el pie, conserva lo escrito, no toca la tabla y se puede reintentar", async (estado, error, texto) => {
    servidor.fijas.set(`POST ${FILAS}`, () => json(estado, error ? { error } : undefined));
    montar();
    await nueva();
    await diligenciar();
    await escribir("TOTAL (pesos)", "500");
    await pulsar("Crear fila");
    const aviso = await dialogo().findByRole("alert");
    expect(aviso).toHaveTextContent(texto);
    expect(aviso.closest("form")).toBeNull();
    expect(aviso.parentElement).toHaveFocus();
    expect(campo("CÓDIGO TRÁMITE")).toHaveValue("MATRICULA · Matrícula inicial");
    expect(campo("TOTAL (pesos)")).toHaveValue("500");
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
    servidor.fijas.clear();
    await pulsar("Crear fila");
    await sinDialogo();
    expect((await tabla()).tBodies[0].rows).toHaveLength(2);
  });

  it.each([
    [409, "conflicto_concurrencia", "Otra persona cambió esta fila. Recarga para ver los datos actuales."],
    [404, "fila_no_encontrada", "Esta fila ya no está en el tarifario vigente."],
  ])("A-7: al editar, un %i no pisa el cambio ajeno y solo permite recargar", async (estado, error, texto) => {
    servidor.fijas.set(`PUT ${F1}`, () => {
      servidor.estado.filas[2026] = [importada({ totalCop: 999000, rowVersion: 7 })];
      return json(estado, { error });
    });
    montar();
    await editar();
    await escribir("TOTAL (pesos)", "1000");
    await pulsar("Guardar");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(texto);
    expect(campo("TOTAL (pesos)")).toHaveValue("1.000");
    expect((await celdas())[columna("Q")]).toBe("$ 155.000");
    expect(dialogo().queryByRole("button", { name: "Guardar" })).not.toBeInTheDocument();
    enviarSinSalir();
    expect(cuerpos("PUT")).toHaveLength(1);
    await pulsar("Cerrar y recargar");
    await sinDialogo();
    await waitFor(async () => expect((await celdas())[columna("Q")]).toBe("$ 999.000"));
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
    servidor.fijas.clear();
    await editar();
    await escribir("TOTAL (pesos)", "1000");
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT").at(-1)).toMatchObject({ totalCop: 1000, rowVersion: 7 });
  });

  it("otra fila base con el mismo tipo y la misma clase: el servidor la rechaza y no se guarda", async () => {
    montar();
    await nueva();
    await elegir("CÓDIGO TRÁMITE", "MATRICULA · Matrícula inicial");
    await elegir("CLASE", "CARRO · Automóvil");
    await elegir("TIPO EN FLIT", "TRASPASO_STANDARD · Traspaso estándar");
    await pulsar("Crear fila");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(
      "Ya hay otra fila base con ese tipo en FLIT y esa clase. Solo una puede dar el precio.",
    );
    expect(servidor.estado.filas[2026]).toHaveLength(1);
  });

  it("un tipo que ya no está activo se rechaza, salvo que la fila ya lo tuviera", async () => {
    const viejo = { code: "TIPO_VIEJO", name: "Tipo viejo" };
    servidor.fijas.set(`GET ${RUTA_OPCIONES}`, () => json(200, { ...OPCIONES, flitTypes: [...OPCIONES.flitTypes, viejo] }));
    montar();
    await editar();
    await elegir("TIPO EN FLIT", "TIPO_VIEJO · Tipo viejo");
    await pulsar("Guardar");
    expect(await dialogo().findByRole("alert")).toHaveTextContent("Ese tipo en FLIT no es válido para esta fila.");
    expect(servidor.estado.filas[2026][0].rowVersion).toBe(1);
    servidor.estado.filas[2026] = [importada({ flitTypeRaw: "TIPO_VIEJO" })];
    await pulsar("Guardar");
    await sinDialogo();
    expect(servidor.estado.filas[2026][0]).toMatchObject({ flitTypeRaw: "TIPO_VIEJO", rowVersion: 2 });
  });

  it("un doble clic envía una sola fila y el modal no se cierra mientras guarda", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`POST ${FILAS}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await nueva();
    await diligenciar();
    await user.dblClick(dialogo().getByRole("button", { name: "Crear fila" }));
    expect(dialogo().getByRole("button", { name: "Crear fila" })).toHaveAttribute("aria-busy", "true");
    expect(campo("TOTAL (pesos)")).toHaveAttribute("readonly");
    await user.keyboard("{Escape}");
    expect(document.querySelector('[role="dialog"]')).not.toBeNull();
    expect(cuerpos("POST")).toHaveLength(1);
    soltar(json(201, importada({ id: "n1", templateProcedureCode: "N" })));
    await sinDialogo();
  });

  it("una respuesta que llega después de cambiar de año no toca las filas del otro año", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.estado.filas[2025] = [importada({ id: "g1", year: 2025, templateProcedureCode: "DE_2025" })];
    servidor.fijas.set(`PUT ${F1}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await editar();
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    fireEvent.change(screen.getByLabelText("Año tarifario"), { target: { value: "2025" } });
    const otro = await tabla(2025);
    soltar(json(200, importada({ templateProcedureCode: "TARDE", rowVersion: 2 })));
    await new Promise((r) => setTimeout(r, 20));
    expect([...otro.tBodies[0].rows].map((r) => r.cells[0].textContent)).toEqual(["DE_2025"]);
    expect(document.querySelector('[role="dialog"]')).toBeNull();
  });
});

describe("salir con cambios", () => {
  it("A-8: pide confirmación en el pie; sin cambios cierra directo", async () => {
    montar();
    await editar();
    await user.keyboard("{Escape}");
    await sinDialogo();
    await editar();
    await escribir("OBSERVACIÓN", "algo");
    await user.keyboard("{Escape}");
    expect(dialogo().getByText("Tienes cambios sin guardar.")).toBeInTheDocument();
    expect(dialogo().getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await pulsar("Seguir editando");
    expect(campo("OBSERVACIÓN")).toHaveFocus();
    expect(campo("OBSERVACIÓN")).toHaveValue("algo");
    await pulsar("Cancelar");
    await pulsar("Descartar cambios");
    await sinDialogo();
    expect(cuerpos("PUT")).toHaveLength(0);
    expect(screen.getByLabelText(`Editar ${NOMBRE}`)).toHaveFocus();
  });

  it("T-7: al seguir editando solo se desplaza si el foco estaba en un campo", async () => {
    montar();
    await editar();
    await escribir("OBSERVACIÓN", "algo");
    const enfocar = vi.spyOn(HTMLElement.prototype, "focus");
    await user.keyboard("{Escape}");
    await pulsar("Seguir editando");
    expect(enfocar).toHaveBeenLastCalledWith({ preventScroll: false });
    await pulsar("Cancelar");
    await pulsar("Seguir editando");
    expect(enfocar).toHaveBeenLastCalledWith({ preventScroll: true });
    expect(dialogo().getByText("Los campos con * son obligatorios.")).toHaveFocus();
    enfocar.mockRestore();
  });

  it("Escape con una lista abierta cierra la lista, no el modal", async () => {
    montar();
    await nueva();
    await user.click(campo("CLASE"));
    expect(dialogo().getByRole("listbox")).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(dialogo().queryByRole("listbox")).not.toBeInTheDocument();
  });
});

describe("opciones del formulario", () => {
  it("mientras cargan lo dice y no deja guardar", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`GET ${RUTA_OPCIONES}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await editar();
    expect(dialogo().getByText("Cargando opciones…")).toHaveAttribute("role", "status");
    expect(dialogo().getByRole("button", { name: "Guardar" })).toBeDisabled();
    enviarSinSalir();
    soltar(json(200, OPCIONES));
    await waitFor(() => expect(dialogo().getByRole("button", { name: "Guardar" })).toBeEnabled());
    expect(dialogo().queryByRole("alert")).not.toBeInTheDocument();
    expect(cuerpos("PUT")).toHaveLength(0);
  });

  it.each([500, 404])("CR-2: si fallan con %i se reintenta sin perder lo escrito", async (estado) => {
    servidor.fijas.set(`GET ${RUTA_OPCIONES}`, () => json(estado));
    montar();
    await editar();
    await escribir("OBSERVACIÓN", "algo");
    expect(dialogo().getByRole("alert")).toHaveTextContent("No se pudieron cargar las opciones del formulario.");
    expect(dialogo().getByRole("button", { name: "Guardar" })).toBeDisabled();
    servidor.fijas.clear();
    await pulsar("Reintentar");
    await waitFor(() => expect(dialogo().getByRole("button", { name: "Guardar" })).toBeEnabled());
    expect(campo("OBSERVACIÓN")).toHaveValue("algo");
  });

  it("T-5: la lista vacía explica por qué lo está", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`GET ${RUTA_OPCIONES}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await user.click(await screen.findByRole("button", { name: "Nueva fila" }));
    const lista = async () => {
      await user.click(campo("CLASE"));
      const texto = dialogo().getByRole("listbox").textContent;
      await user.keyboard("{Escape}");
      return texto;
    };
    expect(await lista()).toBe("Cargando opciones…");
    soltar(json(500));
    await dialogo().findByRole("alert");
    expect(await lista()).toBe("No se pudieron cargar las opciones.");
    servidor.fijas.clear();
    await pulsar("Reintentar");
    await waitFor(() => expect(dialogo().getByRole("button", { name: "Crear fila" })).toBeEnabled());
    await user.click(campo("CLASE"));
    await user.keyboard("zzz");
    expect(dialogo().getByRole("listbox")).toHaveTextContent("Sin coincidencias");
  });

  it.each([["procedureCodes"], ["vehicleClasses"]])("sin %s activos lo explica y no deja guardar", async (lista) => {
    servidor.estado.opciones = { ...OPCIONES, [lista]: [] };
    montar();
    await nueva();
    expect(dialogo().getByText("No hay clases o trámites activos en el catálogo. Revisa Plataforma, Clases de tarifario.")).toBeInTheDocument();
    expect(dialogo().getByRole("button", { name: "Crear fila" })).toBeDisabled();
  });
});

describe("AC2 — retirar", () => {
  it("A-9: dice qué fila es, avisa si daba precio y solo la retira al confirmar", async () => {
    servidor.estado.filas[2026] = [importada({ rowVersion: 3 }), importada({ id: "f2", templateProcedureCode: "OTRA" })];
    montar();
    await retirar();
    expect(screen.getByRole("dialog", { name: "Retirar fila" })).toHaveTextContent(NOMBRE);
    expect(dialogo().getByText(
      "La fila deja de estar vigente y no se usará al cotizar. Para volver a tenerla, créala de nuevo o vuelve a cargar el archivo.",
    )).toBeInTheDocument();
    expect(dialogo().getByText("Esta fila da el precio de su trámite y clase. Sin ella, la tarifa quedará No disponible.")).toBeInTheDocument();
    await pulsar("Cancelar");
    await sinDialogo();
    expect(servidor.contar("DELETE", F1)).toBe(0);
    expect(screen.getByLabelText(`Retirar ${NOMBRE}`)).toHaveFocus();
    await retirar();
    await pulsar("Retirar fila");
    await sinDialogo();
    expect(await screen.findByText("Fila retirada.")).toBeInTheDocument();
    expect(servidor.contar("DELETE", F1)).toBe(1);
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
    expect((await celdas())[0]).toBe("OTRA");
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  });

  it("una fila que no daba precio no lleva ese aviso", async () => {
    servidor.estado.filas[2026] = [importada({ isQuotable: false })];
    montar();
    await retirar();
    expect(dialogo().queryByText(/da el precio/)).not.toBeInTheDocument();
  });

  it("un fallo se explica, la fila sigue y se puede reintentar", async () => {
    servidor.fijas.set(`DELETE ${F1}`, () => json(500));
    montar();
    await retirar();
    await pulsar("Retirar fila");
    expect(await dialogo().findByRole("alert")).toHaveTextContent("No se pudo retirar la fila. Inténtalo de nuevo.");
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
    servidor.fijas.clear();
    await pulsar("Retirar fila");
    await sinDialogo();
    expect(await screen.findByText(/Este año aún no tiene tarifario/)).toBeInTheDocument();
  });

  it.each([
    [409, "conflicto_concurrencia", "Otra persona cambió esta fila. Recarga para ver los datos actuales."],
    [404, "fila_no_encontrada", "Esta fila ya no está en el tarifario vigente."],
  ])("un %i solo permite recargar", async (estado, error, texto) => {
    servidor.fijas.set(`DELETE ${F1}`, () => json(estado, { error }));
    montar();
    await retirar();
    await pulsar("Retirar fila");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(texto);
    expect(dialogo().queryByRole("button", { name: "Retirar fila" })).not.toBeInTheDocument();
    await pulsar("Cerrar y recargar");
    await sinDialogo();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2));
  });
});

describe("AC5 — sin permiso", () => {
  it("un 403 al pedir las opciones deja la pestaña en acceso denegado", async () => {
    servidor.fijas.set(`GET ${RUTA_OPCIONES}`, () => json(403));
    montar();
    expect(await screen.findByText(SIN_PERMISO)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it.each([
    ["crear", `POST ${FILAS}`, async () => { await nueva(); await diligenciar(); }, "Crear fila", true],
    ["editar", `PUT ${F1}`, async () => { await editar(); await escribir("PÁGINA", "9"); }, "Guardar", true],
    ["retirar", `DELETE ${F1}`, () => retirar(), "Retirar fila", false],
  ])("un 403 al %s se lee en el modal y la pestaña pasa a acceso denegado al cerrarlo", async (_, ruta, preparar, accion, conCambios) => {
    servidor.fijas.set(ruta, () => json(403));
    montar();
    await preparar();
    await pulsar(accion);
    expect(await dialogo().findByRole("alert")).toHaveTextContent(SIN_PERMISO);
    expect((await tabla()).tBodies[0].rows).toHaveLength(1);
    await pulsar("Cancelar");
    if (conCambios) await pulsar("Descartar cambios");
    await sinDialogo();
    expect(screen.getByText(SIN_PERMISO)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });
});

describe("AC3, A.6 — vista previa y filas hechas a mano", () => {
  const abrirPreview = async (over: Parameters<typeof lote>[0] = {}) => {
    servidor.estado.lotes[2026] = [lote(over)];
    montar();
    await tabla();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
  };

  const cierres: [string, () => Promise<void>][] = [
    ["Cancelar", () => pulsar("Cancelar")],
    ["Escape", () => user.keyboard("{Escape}")],
    ["la X", () => pulsar("Cerrar")],
  ];
  const bloqueada = () => within(screen.getByRole("region", { name: "Vista previa" })).queryByText(VIEJA) !== null;
  const relee = async () => {
    await sinDialogo();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas(2026))).toBe(2));
    expect(screen.getByRole("heading", { name: "Filas del tarifario" })).toHaveFocus();
  };

  it.each([
    [409, "conflicto_concurrencia", cierres[0], true],
    [409, "conflicto_concurrencia", cierres[1], true],
    [404, "fila_no_encontrada", cierres[2], true],
    [409, "grano_duplicado", cierres[0], false],
    [409, "tipo_flit_duplicado", cierres[1], false],
  ] as const)("CR-3: tras un %i %s al editar, cerrar (caso %#) vuelve a leer las filas", async (estado, error, [, cerrarCon], bloquea) => {
    await abrirPreview();
    servidor.fijas.set(`PUT ${F1}`, () => json(estado, { error }));
    await editar();
    await escribir("PÁGINA", "9");
    await pulsar("Guardar");
    await dialogo().findByRole("alert");
    await cerrarCon();
    // Con un duplicado aún se puede corregir: salir pide confirmarlo.
    if (!bloquea) await pulsar("Descartar cambios");
    await relee();
    expect(bloqueada()).toBe(bloquea);
    // Con un cambio ajeno en el tarifario, el historial también se vuelve a leer.
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(bloquea ? 2 : 1);
  });

  it.each([
    [409, "conflicto_concurrencia"], [404, "fila_no_encontrada"],
  ])("CR-3: tras un %i %s al retirar, Cancelar también vuelve a leer y bloquea la vista previa", async (estado, error) => {
    await abrirPreview();
    servidor.fijas.set(`DELETE ${F1}`, () => json(estado, { error }));
    await retirar();
    await pulsar("Retirar fila");
    await dialogo().findByRole("alert");
    await pulsar("Cancelar");
    await relee();
    expect(bloqueada()).toBe(true);
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(2);
  });

  it("CR-3: si tras un conflicto al crear el reintento se guarda, también se leen las filas ajenas", async () => {
    servidor.fijas.set(`POST ${FILAS}`, () => {
      servidor.estado.filas[2026].push(importada({ id: "x", templateProcedureCode: "AJENA" }));
      return json(409, { error: "conflicto_concurrencia" });
    });
    montar();
    await nueva();
    await diligenciar();
    await pulsar("Crear fila");
    await dialogo().findByRole("alert");
    servidor.fijas.clear();
    await pulsar("Crear fila");
    await relee();
    expect((await celdas(1))[0]).toBe("AJENA");
    expect((await celdas(2))[0]).toBe("MATRICULA");
  });

  it.each([
    ["crear", async () => { await nueva(); await diligenciar(); await pulsar("Crear fila"); }],
    ["editar", async () => { await editar(); await escribir("PÁGINA", "9"); await pulsar("Guardar"); }],
    ["retirar", async () => { await retirar(); await pulsar("Retirar fila"); }],
  ])("A-12: %s una fila bloquea al momento la vista previa abierta, sin esperar isStale", async (_, cambiar) => {
    await abrirPreview();
    const lecturas = servidor.contar("GET", rutaTarifas(2026, "/imports"));
    // El historial no responde: el bloqueo no puede depender de él.
    servidor.fijas.set(`GET ${rutaTarifas(2026, "/imports")}`, () => new Promise<Response>(() => undefined));
    await cambiar();
    await sinDialogo();
    const vista = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(vista.getByText(VIEJA)).toBeInTheDocument();
    expect(vista.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(lecturas + 1);
  });

  it("A-10: antes de confirmar lista las filas a mano que cambian o se retiran, con los dos TOTAL, y dice que manda el archivo", async () => {
    await abrirPreview({
      manualUpdatedCount: 1,
      manualRetiredCount: 1,
      manualChanges: [
        { kind: "row", id: "a", action: "update", origin: "manual", label: NOMBRE, changedFields: ["totalCop"], currentTotalCop: 0, newTotalCop: 155000 },
        { kind: "row", id: "b", action: "retire", origin: "import_edited", label: "OTRA · X · MOTO", changedFields: [], currentTotalCop: null, newTotalCop: null },
      ],
    });
    const cambios = document.querySelector<HTMLTableElement>('table[aria-label="Cambios sobre registros manuales"]')!;
    expect([...cambios.tBodies[0].rows].map((r) => [...r.cells].map((c) => c.textContent?.replace(/\s/g, " ")))).toEqual([
      [NOMBRE, "Manual", "Cambia", "TOTAL", "$ 0", "$ 155.000"],
      ["OTRA · X · MOTO", "Importada y editada", "Se retira", "—", "—", "—"],
    ]);
    expect(screen.getByText("Este archivo cambia 1 y retira 1 registros creados o editados a mano. Si confirmas, manda el archivo.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Confirmar carga" }));
    expect(dialogo().getByText("El archivo reemplaza todo el tarifario vigente de 2026, también los valores corregidos a mano.")).toBeInTheDocument();
    expect(dialogo().getByText(/Incluye 1 cambio y 1 retiro de registros hechos a mano\./)).toBeInTheDocument();
  });
});
