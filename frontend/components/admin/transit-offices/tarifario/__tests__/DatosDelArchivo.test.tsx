// HU #15318 AC3 — lo que trae el archivo además de las filas, en la vista previa y al confirmar (spec A.5, B.6 y ajustes 3 a 5).
// Uso de ejemplo: <ToastProvider><OtTarifarioSection transitOfficeId="ot-1" /></ToastProvider>
import { configure, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import type { CambioManual, CobroDelArchivo, OtTariffImport } from "@/lib/api/admin-ot-tarifario";
import { OtTarifarioSection } from "../OtTarifarioSection";
import { cobro, crearServidor, json, lote, OT, rutaTarifas } from "./servidor-tarifario";

// Flujos completos: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });
configure({ asyncUtilTimeout: 5_000 });

const nav = vi.hoisted(() => ({ router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => nav.router, useSearchParams: () => new URLSearchParams() }));

const DETALLE = rutaTarifas(2026, "/imports/l1");
const TITULO = "Qué más trae el archivo";

let servidor: ReturnType<typeof crearServidor>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  servidor = crearServidor();
  user = userEvent.setup({ applyAccept: false, delay: null, pointerEventsCheck: 0 });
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
/** Abre la vista previa desde el historial, con el detalle completo. */
const conPreview = async (over: Partial<OtTariffImport> = {}) => {
  servidor.estado.lotes[2026] = [lote(over)];
  montar();
  await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
  await screen.findByRole("button", { name: "Confirmar carga" });
  return within(screen.getByRole("region", { name: "Vista previa" }));
};
const filasDe = (nombre: string) =>
  [...document.querySelector<HTMLTableElement>(`table[aria-label="${nombre}"]`)!.tBodies[0].rows].map((r) =>
    [...r.cells].map((c) => (c.textContent ?? "").replace(/\s+/g, " ").trim()),
  );
const delArchivo = (over: Partial<CobroDelArchivo> = {}): CobroDelArchivo => {
  const { concept, applies, proceduresText, vehicleClassCode, valueType, amountCop, rate, observation, isNotice } = cobro();
  return { concept, applies, proceduresText, vehicleClassCode, valueType, amountCop, rate, observation, isNotice, ...over };
};

describe("formato y marca de impuesto", () => {
  it.each([["single_sheet", "Excel de una hoja"], ["workbook", "Excel de varias hojas"]] as const)(
    "el formato %s se lee «%s»",
    async (sourceFormat, texto) => {
      const v = await conPreview({ sourceFormat });
      expect(v.getByText("Formato").nextElementSibling).toHaveTextContent(texto);
    },
  );

  it("sin los campos nuevos no se pinta nada de más ni se rompe", async () => {
    const v = await conPreview();
    expect(v.queryByText("Formato")).not.toBeInTheDocument();
    expect(v.queryByText(TITULO)).not.toBeInTheDocument();
    expect(v.queryByText(/registros manuales|a mano/)).not.toBeInTheDocument();
  });

  it.each([
    ["SI", false, true, "Al confirmar, la marca de impuesto o semaforización pasa de No cobra a Sí cobra."],
    ["NO", true, true, "Al confirmar, la marca de impuesto o semaforización pasa de Sí cobra a No cobra."],
  ] as const)("A-12: %s sobre %s lo advierte en la vista previa y al confirmar", async (fileValue, currentValue, willChange, texto) => {
    servidor.estado.cobra[2026] = currentValue;
    const v = await conPreview({ taxFlag: { fileValue, currentValue, willChange } });
    expect(v.getByRole("heading", { level: 4, name: TITULO })).toBeInTheDocument();
    expect(v.getByText(texto)).toBeInTheDocument();
    await user.click(v.getByRole("button", { name: "Confirmar carga" }));
    expect(screen.getByRole("dialog")).toHaveTextContent(texto);
    servidor.fijas.set(`POST ${DETALLE}/confirm`, () => {
      servidor.estado.cobra[2026] = !currentValue;
      servidor.estado.cobros[2026] = [cobro({ concept: "Del archivo" })];
      return json(200, lote({ status: "confirmed" }));
    });
    await user.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Confirmar carga" }));
    await waitFor(() => expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", String(!currentValue)));
    expect(await screen.findByText("Del archivo")).toBeInTheDocument();
  });

  it("si coincide lo dice, y al confirmar no lo repite", async () => {
    const v = await conPreview({ taxFlag: { fileValue: "NO", currentValue: false, willChange: false } });
    expect(v.getByText("La marca de impuesto o semaforización del archivo coincide con la actual.")).toBeInTheDocument();
    await user.click(v.getByRole("button", { name: "Confirmar carga" }));
    expect(screen.getByRole("dialog")).not.toHaveTextContent("marca de impuesto");
  });

  it("A-13: un Excel de una hoja dice que cobros y marca vigentes se conservan", async () => {
    const v = await conPreview({
      sourceFormat: "single_sheet", additionalChargeCount: null, additionalCharges: null,
      taxFlag: { fileValue: null, currentValue: true, willChange: false },
    });
    expect(v.getByText("El archivo no trae cobros adicionales. Los vigentes se conservan.")).toBeInTheDocument();
    expect(v.getByText("El archivo no trae la marca de impuesto o semaforización. La actual se conserva.")).toBeInTheDocument();
    expect(v.queryByText("Cobros que trae el archivo")).not.toBeInTheDocument();
  });
});

describe("cobros y avisos del archivo", () => {
  it("cuenta y lista los cobros que se guardarán, con las reglas de VALOR y sin sumarlos", async () => {
    const v = await conPreview({
      additionalChargeCount: 2,
      additionalCharges: [
        delArchivo({ valueType: "POR_ANIO", amountCop: 38800 }),
        delArchivo({ concept: "Facturación", applies: "POR_CONFIRMAR", amountCop: null, proceduresText: null, vehicleClassCode: "CARRO" }),
      ],
    });
    expect(v.getByText("El archivo trae 2 cobros adicionales. Al confirmar reemplazan los vigentes. No se incluyen en el TOTAL.")).toBeInTheDocument();
    const plegable = v.getByRole("button", { name: "Cobros que trae el archivo" });
    expect(plegable).toHaveAttribute("aria-expanded", "false");
    await user.click(plegable);
    const t = v.getByRole("table", { name: "Cobros que trae el archivo" });
    expect(within(t).getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "CONCEPTO", "¿APLICA?", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN",
    ]);
    expect(filasDe("Cobros que trae el archivo")).toEqual([
      ["Derechos municipales", "Sí", "Todos, menos matrícula inicial", "Todas", "Por año", "$ 38.800 por año", "—"],
      ["Facturación", "Por confirmar", "—", "CARRO", "Fijo", "Valor por confirmar", "—"],
    ]);
  });

  it("un solo cobro va en singular; con 0 habla el aviso", async () => {
    const v = await conPreview({ additionalChargeCount: 1 });
    expect(v.getByText("El archivo trae 1 cobro adicional. Al confirmar reemplaza los vigentes. No se incluye en el TOTAL.")).toBeInTheDocument();
  });

  it("A-14: cada aviso con su texto; uno desconocido no se pinta", async () => {
    const v = await conPreview({
      additionalChargeCount: 0,
      warnings: [
        { code: "CONCEPTO_VACIO", count: 12 }, { code: "OTROS_SERVICIOS_OMITIDOS", count: 24 }, { code: "RETENCION_OMITIDA", count: 1 },
        { code: "COBROS_SIN_HOJA", count: 1 }, { code: "COBRO_SIN_VALOR", count: 1 }, { code: "IMPUESTO_POR_CONFIRMAR", count: 1 },
        { code: "ALGO_NUEVO", count: 3 },
      ],
    });
    expect(within(v.getByRole("list", { name: "Avisos del archivo" })).getAllByRole("listitem").map((l) => l.textContent)).toEqual([
      "12 conceptos vacíos se cargarán como NO APLICA.",
      "24 filas de la hoja Otros servicios no se cargan: FLIT no las cotiza.",
      "La retención en la fuente del archivo no se carga: la calcula la cotización.",
      "La hoja Cobros adicionales no trae datos. Los cobros vigentes se conservan.",
      "1 cobro no trae importe. Se mostrará con «Valor por confirmar».",
      "El archivo dice que el impuesto está por confirmar. La marca actual no cambia.",
    ]);
    expect(document.body.textContent).not.toMatch(/ALGO_NUEVO|El archivo trae 0/);
  });

  it("solo con avisos desconocidos el bloque no se monta", async () => {
    const v = await conPreview({ warnings: [{ code: "ALGO_NUEVO", count: 3 }] });
    expect(v.queryByText(TITULO)).not.toBeInTheDocument();
  });

  it("un archivo con demasiados cobros se rechaza con su texto", async () => {
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/preview")}`, () => json(422, { error: "limite_cobros" }));
    montar();
    await user.click(await screen.findByRole("button", { name: "Cargar tarifario desde Excel" }));
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "a.xlsx"));
    await user.click(screen.getByRole("button", { name: "Previsualizar carga" }));
    expect(await screen.findByText("El archivo supera los 200 cobros adicionales.")).toBeInTheDocument();
  });
});

describe("A.5 — cambios sobre registros hechos a mano", () => {
  const cambios: Partial<OtTariffImport> = {
    manualUpdatedCount: 2,
    manualRetiredCount: 1,
    manualChanges: [
      {
        kind: "row", id: "r1", action: "update", origin: "import_edited", label: "TRASPASO · Fila base · CARRO",
        changedFields: ["totalCop", "organismRightsCop", "campoTecnico"], currentTotalCop: 100, newTotalCop: 120,
      },
      {
        kind: "charge", id: "c1", action: "update", origin: "manual", label: "Derechos · Todas",
        changedFields: ["amountCop", "rate", "vehicleTariffClassId"], currentTotalCop: null, newTotalCop: 5000,
      },
      { kind: "row", id: "r2", action: "retire", origin: "manual", label: "BLINDAJE · X · MOTO", changedFields: [], currentTotalCop: 0, newTotalCop: null },
    ],
  };

  it("lista filas y cobros con su valor actual y el del archivo, y lo repite al confirmar", async () => {
    const v = await conPreview(cambios);
    expect(v.getByText("Este archivo cambia 2 y retira 1 registros creados o editados a mano. Si confirmas, manda el archivo.")).toBeInTheDocument();
    expect(v.getByRole("button", { name: "Cambios sobre registros manuales" })).toHaveAttribute("aria-expanded", "true");
    expect(filasDe("Cambios sobre registros manuales")).toEqual([
      ["TRASPASO · Fila base · CARRO", "Importada y editada", "Cambia", "TOTAL, DERECHOS DEL ORGANISMO", "$ 100", "$ 120"],
      ["Cobro: Derechos · Todas", "Manual", "Cambia", "VALOR, CLASE", "—", "$ 5.000"],
      ["BLINDAJE · X · MOTO", "Manual", "Se retira", "—", "$ 0", "—"],
    ]);
    expect(document.body.textContent).not.toMatch(/campoTecnico|totalCop|amountCop/);
    expect(v.queryByText(/primeros 200/)).not.toBeInTheDocument();
    const orden = v.getByText(/Si confirmas, manda el archivo/).compareDocumentPosition(v.getByRole("button", { name: "Confirmar carga" }));
    expect(orden & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    await user.click(v.getByRole("button", { name: "Confirmar carga" }));
    expect(screen.getByRole("dialog")).toHaveTextContent("Incluye 2 cambios y 1 retiro de registros hechos a mano.");
  });

  it("CR-2: en cobros por porcentaje compara las tasas, y al retirar muestra la vigente", async () => {
    const base: Omit<CambioManual, "id" | "label"> = {
      kind: "charge", action: "update", origin: "manual", changedFields: ["rate"], currentTotalCop: null, newTotalCop: null,
    };
    await conPreview({
      manualUpdatedCount: 3,
      manualRetiredCount: 1,
      manualChanges: [
        { ...base, id: "a", label: "A", currentRate: 0.01, newRate: 0.015 },
        { ...base, id: "b", label: "B", currentTotalCop: 5000, currentRate: null, newRate: 0.01 },
        { ...base, id: "c", label: "C", currentRate: 0, newRate: null },
        { ...base, id: "d", label: "D", action: "retire", changedFields: [], currentRate: 0.02, newRate: null },
      ],
    });
    expect(filasDe("Cambios sobre registros manuales").map((f) => f.slice(4))).toEqual([
      ["1 % del avalúo", "1,5 % del avalúo"],
      ["$ 5.000", "1 % del avalúo"],
      ["0 % del avalúo", "—"],
      ["2 % del avalúo", "—"],
    ]);
  });

  it.each([
    [1, 0, "cambia 1 registro creado o editado a mano.", "Incluye 1 cambio de registros hechos a mano."],
    [3, 0, "cambia 3 registros creados o editados a mano.", "Incluye 3 cambios de registros hechos a mano."],
    [0, 1, "retira 1 registro creado o editado a mano.", "Incluye 1 retiro de registros hechos a mano."],
    [0, 2, "retira 2 registros creados o editados a mano.", "Incluye 2 retiros de registros hechos a mano."],
  ])("D-6: con %i cambios y %i retiros solo se dice lo que hay", async (manualUpdatedCount, manualRetiredCount, aviso, resumen) => {
    const v = await conPreview({ manualUpdatedCount, manualRetiredCount });
    expect(v.getByText(`Este archivo ${aviso} Si confirmas, manda el archivo.`)).toBeInTheDocument();
    await user.click(v.getByRole("button", { name: "Confirmar carga" }));
    expect(within(screen.getByRole("dialog")).getByText(resumen)).toBeInTheDocument();
  });

  it("si están truncados lo dice", async () => {
    const v = await conPreview({ ...cambios, manualChangesTruncated: true });
    expect(v.getByText("Se muestran los primeros 200 cambios.")).toBeInTheDocument();
  });

  it("A-11 de filas: con cero cambios no aparece nada", async () => {
    const v = await conPreview({ manualUpdatedCount: 0, manualRetiredCount: 0, manualChanges: [] });
    expect(v.queryByText(/a mano|registros manuales/)).not.toBeInTheDocument();
    await user.click(v.getByRole("button", { name: "Confirmar carga" }));
    expect(screen.getByRole("dialog")).not.toHaveTextContent("registros hechos a mano");
  });
});

describe("ajuste 5 — Retomar pide el detalle", () => {
  it("el historial trae el resumen y la vista previa, el detalle", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => json(200, lote({ sourceFormat: "workbook" })));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    expect(await screen.findByText("Excel de varias hojas")).toBeInTheDocument();
    expect(servidor.contar("GET", DETALLE)).toBe(1);
    expect(screen.getByRole("heading", { name: "Vista previa" })).toHaveFocus();
  });

  it("si falla, lo dice con Reintentar y no se puede confirmar", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => json(500));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    const v = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(await v.findByRole("alert")).toHaveTextContent("No se pudo cargar la vista previa. Inténtalo de nuevo.");
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    servidor.fijas.clear();
    await user.click(v.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
  });

  it("CR-6: si la carga ya no existe lo dice y no ofrece reintentar", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => json(404, { error: "importacion_no_encontrada" }));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    const v = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(await v.findByRole("alert")).toHaveTextContent("No se encontró esa carga.");
    expect(v.queryByRole("button")).not.toBeInTheDocument();
  });

  it("D-4: un 403 al retomar deja la pestaña en acceso denegado", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => json(403));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    await waitFor(() => expect(screen.queryByRole("button")).not.toBeInTheDocument());
    expect(screen.getByText("No tienes permiso para administrar el tarifario de este organismo.")).toBeInTheDocument();
  });

  it("mientras carga no se puede confirmar, y elegir un archivo la descarta aunque responda tarde", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    expect(screen.getByText("Cargando la vista previa…")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "otro.xlsx"));
    soltar(json(200, lote()));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole("region", { name: "Vista previa" })).not.toBeInTheDocument();
    expect(screen.getByText("otro.xlsx")).toBeInTheDocument();
  });

  it("un lote que ya no está pendiente no se puede confirmar", async () => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`GET ${DETALLE}`, () => json(200, lote({ status: "confirmed" })));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    expect(await screen.findByText("Esta vista previa ya no se puede confirmar.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
  });
});
