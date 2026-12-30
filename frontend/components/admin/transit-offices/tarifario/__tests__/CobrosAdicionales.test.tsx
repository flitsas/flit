// HU #15318 — cobros adicionales del organismo, contra un servidor simulado (spec Parte B y «Ajustes tras contrastar»).
// Uso de ejemplo: <ToastProvider><OtTarifarioSection transitOfficeId="ot-1" /></ToastProvider>
import { configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { OtTarifarioSection } from "../OtTarifarioSection";
import { cobro, crearServidor, json, lote, OT, RUTA_ANIOS, RUTA_CLASES, rutaTarifas } from "./servidor-tarifario";

// Flujos completos: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });
configure({ asyncUtilTimeout: 5_000 });

const nav = vi.hoisted(() => ({ router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => nav.router, useSearchParams: () => new URLSearchParams() }));

const COBROS = rutaTarifas(2026, "/additional-charges");
const AVISO = "Estos cobros no están incluidos en el TOTAL. Se muestran como aviso y no se suman a la cotización.";
const VACIO = "Este organismo no tiene cobros adicionales registrados para 2026.";
const SIN_PERMISO = "No tienes permiso para administrar el tarifario de este organismo.";
const NOMBRE = "Derechos municipales · Todos, menos matrícula inicial · Todas";

let servidor: ReturnType<typeof crearServidor>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  servidor = crearServidor();
  servidor.estado.cobros[2026] = [cobro()];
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
const seccion = async () => within(await screen.findByRole("region", { name: "Cobros adicionales" }));
const tabla = () =>
  waitFor(() => {
    const t = document.querySelector<HTMLTableElement>('table[aria-label="Cobros adicionales 2026"]');
    expect(t).not.toBeNull();
    return t!;
  });
const limpio = (s: string | null | undefined) => (s ?? "").replace(/\s+/g, " ").trim();
/** Texto de las celdas, sin el rótulo de la tarjeta móvil. */
const celdas = (tr: HTMLTableRowElement) =>
  [...tr.cells].map((c) => {
    const copia = c.cloneNode(true) as HTMLElement;
    copia.querySelector(".lg\\:hidden")?.remove();
    return limpio(copia.textContent);
  });
const filasCobros = async () => [...(await tabla()).tBodies[0].rows].map(celdas);
const dialogo = () => within(document.querySelector<HTMLElement>('[role="dialog"]')!);
const sinDialogo = () => waitFor(() => expect(document.querySelector('[role="dialog"]')).toBeNull());
const pulsar = (nombre: string) => user.click(dialogo().getByRole("button", { name: nombre }));
const nuevo = async () => {
  await user.click((await seccion()).getByRole("button", { name: "Nuevo cobro" }));
  return dialogo();
};
const editar = async (nombre = NOMBRE) => {
  await tabla();
  await user.click(screen.getByLabelText(`Editar cobro ${nombre}`));
  return dialogo();
};
const abrirRetiro = async () => {
  await tabla();
  await user.click(screen.getByLabelText(`Retirar cobro ${NOMBRE}`));
  return dialogo();
};
const campo = (nombre: string | RegExp) => dialogo().getByLabelText(nombre);
const escribir = async (nombre: string | RegExp, texto: string) => {
  await user.clear(campo(nombre));
  if (texto) await user.type(campo(nombre), texto);
};
/** Como Enter en un campo: envía sin quitarle el foco. jsdom no lo hace porque el botón va en el pie, fuera del `form`. */
const enviarSinSalir = () => fireEvent.submit(document.querySelector('[role="dialog"] form')!);
const cuerpos = (metodo: string) =>
  servidor.llamadas
    .filter((l) => l.metodo === metodo && l.ruta.startsWith(COBROS))
    .map((l) => JSON.parse(String(l.cuerpo)) as Record<string, unknown>);

describe("B.3 — bloque y estados", () => {
  it("A-1, A-2: con cobros que son aviso explica que no están en el TOTAL y no suma nada", async () => {
    servidor.estado.cobros[2026] = [cobro(), cobro({ id: "c2", concept: "Sistematización", amountCop: 1400 })];
    montar();
    await tabla();
    const s = await seccion();
    expect(s.getByText(AVISO)).toBeInTheDocument();
    expect(s.queryByText(/subtotal|suma de|total de cobros/i)).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/60\.000/);
    expect((await tabla()).tFoot).toBeNull();
  });

  it("va entre las filas del tarifario y el historial", async () => {
    montar();
    await tabla();
    const h2 = screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);
    expect(h2.slice(-3)).toEqual(["Filas del tarifario", "Cobros adicionales", "Historial de cargas"]);
  });

  it("AC1, A-5: una fila por cobro, con cada dato en su columna", async () => {
    servidor.estado.cobros[2026] = [
      cobro({ vehicleTariffClassId: "k1", vehicleClassCode: "CARRO", observation: "Acuerdo 12", origin: "manual" }),
      cobro({ id: "c2", valueType: "POR_ANIO", amountCop: 38800, applies: "POR_CONFIRMAR", proceduresText: null, origin: "import_edited" }),
      cobro({ id: "c3", valueType: "PORCENTAJE_AVALUO", amountCop: null, rate: 0.01 }),
      cobro({ id: "c4", valueType: "SEGUN_LIQUIDACION", amountCop: null }),
    ];
    montar();
    expect(await filasCobros()).toEqual([
      ["Derechos municipales", "Sí", "Todos, menos matrícula inicial", "CARRO", "Fijo", "$ 58.600", "Acuerdo 12", "ManualÚltimo cambio: 29/12/2026 10:00", ""],
      ["Derechos municipales", "Por confirmar", "—", "Todas", "Por año", "$ 38.800 por año", "—", "Importada y editadaÚltimo cambio: 29/12/2026 10:00", ""],
      ["Derechos municipales", "Sí", "Todos, menos matrícula inicial", "Todas", "Porcentaje del avalúo", "1 % del avalúo", "—", "Importada", ""],
      ["Derechos municipales", "Sí", "Todos, menos matrícula inicial", "Todas", "Según liquidación", "Valor por confirmar", "—", "Importada", ""],
    ]);
  });

  it("A-4: sin importe se lee Valor por confirmar; $ 0 solo si se guardó cero; No aplica no lleva valor", async () => {
    servidor.estado.cobros[2026] = [
      cobro({ amountCop: null }),
      cobro({ id: "c2", valueType: "POR_ANIO", amountCop: null }),
      cobro({ id: "c3", valueType: "PORCENTAJE_AVALUO", amountCop: null, rate: null }),
      cobro({ id: "c4", amountCop: 0 }),
      cobro({ id: "c5", applies: "NO_APLICA", amountCop: null, isNotice: false }),
    ];
    montar();
    expect((await filasCobros()).map((f) => f[5])).toEqual([
      "Valor por confirmar", "Valor por confirmar", "Valor por confirmar", "$ 0", "No aplica",
    ]);
  });

  it("los que son aviso van primero, sin cambiar el orden del servidor dentro de cada grupo", async () => {
    servidor.estado.cobros[2026] = [
      cobro({ id: "a", concept: "A", applies: "NO_APLICA", isNotice: false }), cobro({ id: "b", concept: "B" }),
      cobro({ id: "c", concept: "C", applies: "NO_APLICA", isNotice: false }), cobro({ id: "d", concept: "D" }),
    ];
    montar();
    expect((await filasCobros()).map((f) => f[0])).toEqual(["B", "D", "A", "C"]);
  });

  it("AC4: si ninguno aplica ni está por confirmar no hay aviso, pero se listan", async () => {
    servidor.estado.cobros[2026] = [cobro({ applies: "NO_APLICA", amountCop: null, isNotice: false })];
    montar();
    expect(await filasCobros()).toHaveLength(1);
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
  });

  it("AC4: sin cobros no hay aviso y se puede registrar el primero; el foco queda en el bloque", async () => {
    servidor.estado.cobros[2026] = [];
    montar();
    expect(await screen.findByText(VACIO)).toBeInTheDocument();
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
    await nuevo();
    await escribir("Concepto", "Sistematización");
    await pulsar("Crear cobro");
    expect(await screen.findByText("Cobro adicional creado.")).toBeInTheDocument();
    expect((await filasCobros())[0][0]).toBe("Sistematización");
    expect(screen.getByText(AVISO)).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
  });

  it.each([["500", () => json(500)], ["404 del backend de hoy", () => json(404)]])(
    "AC4, A-15: con un %s hay error y reintento, no ausencia de cobros, y el resto sigue usable",
    async (_, respuesta) => {
      servidor.fijas.set(`GET ${COBROS}`, respuesta);
      montar();
      const s = await seccion();
      expect(await s.findByText("No se pudieron cargar los cobros adicionales.")).toBeInTheDocument();
      expect(screen.queryByText(VACIO)).not.toBeInTheDocument();
      expect(s.queryByRole("button", { name: "Nuevo cobro" })).not.toBeInTheDocument();
      expect(screen.getByLabelText("Editar TRASPASO · Fila base · CARRO")).toBeEnabled();
      expect(screen.getByRole("switch")).toBeEnabled();
      await user.click(screen.getByRole("button", { name: "Cargar tarifario desde Excel" }));
      expect(screen.getByRole("button", { name: /Elegir archivo/ })).toBeEnabled();
      servidor.fijas.clear();
      await user.click(s.getByRole("button", { name: "Reintentar" }));
      expect(await filasCobros()).toHaveLength(1);
    },
  );

  it("filtra por columna, dice cuando no hay coincidencias y limpia", async () => {
    servidor.estado.cobros[2026] = [cobro(), cobro({ id: "c2", concept: "Sistematización", applies: "POR_CONFIRMAR", amountCop: null })];
    montar();
    await tabla();
    const s = await seccion();
    expect(s.getAllByLabelText(/^Filtrar por/).map((b) => b.getAttribute("aria-label")?.slice(12))).toEqual([
      "CONCEPTO", "¿APLICA?", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN", "Origen",
    ]);
    await user.click(screen.getByLabelText("Filtrar por ¿APLICA?"));
    const panel = within(screen.getByLabelText("Filtro de ¿APLICA?"));
    await user.click(panel.getByRole("checkbox", { name: "Por confirmar" }));
    await user.click(panel.getByRole("button", { name: "Aplicar" }));
    expect((await filasCobros()).map((f) => f[0])).toEqual(["Sistematización"]);
    await user.click(screen.getByLabelText("Filtrar por CONCEPTO"));
    await user.type(screen.getByLabelText("CONCEPTO contiene"), "nada{Enter}");
    expect(within(await tabla()).getByText("Ningún registro coincide con los filtros")).toBeInTheDocument();
    expect(screen.queryByText(VACIO)).not.toBeInTheDocument();
    await user.click(within(await tabla()).getByRole("button", { name: "Limpiar filtros" }));
    expect(await filasCobros()).toHaveLength(2);
  });

  it("cada celda con filtro lleva el nombre de su columna en la tarjeta, menos la del título", async () => {
    montar();
    const tr = (await tabla()).tBodies[0].rows[0];
    expect([...tr.cells].map((c) => c.querySelector(".lg\\:hidden")?.textContent)).toEqual([
      undefined, "¿APLICA?", "TRÁMITES", "CLASE", "TIPO DE VALOR", "VALOR", "OBSERVACIÓN", "Origen", undefined,
    ]);
  });

  it("un año distinto pide sus propios cobros", async () => {
    montar();
    await tabla();
    await user.selectOptions(screen.getByLabelText("Año tarifario"), "2025");
    expect(await screen.findByText("Este organismo no tiene cobros adicionales registrados para 2025.")).toBeInTheDocument();
  });
});

describe("AC5 — sin permiso", () => {
  it.each([
    ["los años", RUTA_ANIOS], ["las filas", rutaTarifas(2026)], ["los cobros", COBROS], ["el historial", rutaTarifas(2026, "/imports")],
  ])("un 403 en %s muestra acceso denegado, sin cobros ni acciones de carga", async (_, ruta) => {
    servidor.fijas.set(`GET ${ruta}`, () => json(403));
    montar();
    expect(await screen.findByText(SIN_PERMISO)).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("button")).not.toBeInTheDocument());
    expect(screen.queryByText("Cobros adicionales")).not.toBeInTheDocument();
    expect(screen.queryByText("Derechos municipales")).not.toBeInTheDocument();
  });
});

describe("B.4 — crear y editar", () => {
  it("crear: valores por defecto, foco en Concepto y la lista toma lo que guardó el servidor", async () => {
    servidor.fijas.set(`POST ${COBROS}`, () => json(201, cobro({ id: "c9", concept: "NORMALIZADO", amountCop: 1000, origin: "manual" })));
    montar();
    await tabla();
    const m = await nuevo();
    expect(m.getByText("No se incluye en el TOTAL.")).toBeInTheDocument();
    expect(campo("Concepto")).toHaveFocus();
    expect(m.getByRole("radio", { name: "Sí" })).toBeChecked();
    expect(campo("Tipo de valor")).toHaveValue("FIJO");
    expect(campo("Clase")).toHaveValue("Todas");
    await escribir("Concepto", "  Sistematización ");
    await escribir("Trámites", "Traspasos");
    await escribir("Valor (pesos)", "1.000");
    await escribir("Observación", "Nota");
    await pulsar("Crear cobro");
    await sinDialogo();
    expect(cuerpos("POST")).toEqual([
      {
        concept: "Sistematización", applies: "SI", valueType: "FIJO", proceduresText: "Traspasos", vehicleTariffClassId: null,
        amountCop: 1000, rate: null, observation: "Nota",
      },
    ]);
    expect((await filasCobros()).map((f) => f[0])).toEqual(["Derechos municipales", "NORMALIZADO"]);
    expect((await seccion()).getByRole("button", { name: "Nuevo cobro" })).toHaveFocus();
    expect(servidor.contar("GET", COBROS)).toBe(1);
  });

  it("A-3: crear un cobro no toca las filas del tarifario", async () => {
    montar();
    const filas = () => document.querySelector('table[aria-label="Filas del tarifario 2026"] tbody')!.textContent;
    await tabla();
    const antes = filas();
    await nuevo();
    await escribir("Concepto", "Otro");
    await escribir("Valor (pesos)", "999999");
    await pulsar("Crear cobro");
    await sinDialogo();
    expect(filas()).toBe(antes);
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(1);
  });

  it("A-4: Sí sin importe se guarda como null y se lee Valor por confirmar", async () => {
    servidor.estado.cobros[2026] = [];
    montar();
    await screen.findByText(VACIO);
    await nuevo();
    expect(campo("Valor (pesos)")).toHaveAccessibleDescription("Si no lo conoces, déjalo vacío y se mostrará «Valor por confirmar».");
    await escribir("Concepto", "Facturación");
    await pulsar("Crear cobro");
    await sinDialogo();
    expect(cuerpos("POST")[0]).toMatchObject({ applies: "SI", valueType: "FIJO", amountCop: null, rate: null });
    expect((await filasCobros())[0][5]).toBe("Valor por confirmar");
  });

  it.each([["1", 0.01], ["0,5", 0.005]])("A-6, A-7: %s de porcentaje envía %d y no el importe anterior", async (texto, tasa) => {
    montar();
    await editar();
    expect(campo("Valor (pesos)")).toHaveValue("58.600");
    await user.selectOptions(campo("Tipo de valor"), "Porcentaje del avalúo");
    expect(campo("Tipo de valor")).toHaveFocus();
    expect(dialogo().queryByLabelText("Valor (pesos)")).not.toBeInTheDocument();
    await escribir("Porcentaje del avalúo (%)", texto);
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ valueType: "PORCENTAJE_AVALUO", amountCop: null, rate: tasa, rowVersion: 1 });
  });

  it("A-8: con No aplica o Según liquidación no hay campo de valor y se envía null", async () => {
    montar();
    await editar();
    await user.selectOptions(campo("Tipo de valor"), "Según liquidación");
    expect(dialogo().queryByLabelText(/Valor \(pesos\)|Porcentaje/)).not.toBeInTheDocument();
    await user.selectOptions(campo("Tipo de valor"), "Fijo");
    expect(campo("Valor (pesos)")).toBeInTheDocument();
    await user.click(dialogo().getByRole("radio", { name: "No aplica" }));
    expect(dialogo().queryByLabelText("Valor (pesos)")).not.toBeInTheDocument();
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ applies: "NO_APLICA", amountCop: null, rate: null });
    expect((await filasCobros())[0][5]).toBe("No aplica");
  });

  it("editar: abre con los datos del cobro, envía todos los campos con rowVersion y la siguiente edición usa el nuevo", async () => {
    servidor.estado.cobros[2026] = [
      cobro({ vehicleTariffClassId: "k1", vehicleClassCode: "CARRO", valueType: "PORCENTAJE_AVALUO", amountCop: null, rate: 0.005, observation: "Obs" }),
    ];
    const nombre = "Derechos municipales · Todos, menos matrícula inicial · CARRO";
    montar();
    await editar(nombre);
    expect(campo("Concepto")).toHaveValue("Derechos municipales");
    expect(campo("Porcentaje del avalúo (%)")).toHaveValue("0,5");
    await waitFor(() => expect(campo("Clase")).toHaveValue("CARRO · Automóvil"));
    await escribir("Observación", "");
    await pulsar("Guardar");
    expect(await screen.findByText("Cobro adicional actualizado.")).toBeInTheDocument();
    await sinDialogo();
    expect(screen.getByLabelText(`Editar cobro ${nombre}`)).toHaveFocus();
    await editar(nombre);
    await escribir("Observación", "Otra");
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")).toEqual([
      {
        concept: "Derechos municipales", applies: "SI", valueType: "PORCENTAJE_AVALUO",
        proceduresText: "Todos, menos matrícula inicial", vehicleTariffClassId: "k1", amountCop: null, rate: 0.005,
        observation: null, rowVersion: 1,
      },
      expect.objectContaining({ observation: "Otra", rowVersion: 2 }),
    ]);
    expect((await filasCobros())[0][7]).toMatch(/^Importada y editada/);
  });

  it("la clase se elige entre las activas; Escape en la lista no cierra el modal", async () => {
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "X");
    await user.click(campo("Clase"));
    await waitFor(() => expect(within(dialogo().getByRole("listbox")).getAllByRole("option").map((o) => o.textContent)).toEqual([
      "Todas", "CARRO · Automóvil", "MOTO · Motocicleta",
    ]));
    await user.keyboard("{Escape}");
    expect(dialogo().queryByRole("listbox")).not.toBeInTheDocument();
    expect(dialogo().queryByText("Tienes cambios sin guardar.")).not.toBeInTheDocument();
    await user.click(campo("Clase"));
    await user.click(dialogo().getByRole("option", { name: "MOTO · Motocicleta" }));
    await pulsar("Crear cobro");
    await sinDialogo();
    expect(cuerpos("POST")[0]).toMatchObject({ vehicleTariffClassId: "k2" });
  });

  it("una clase que ya no está activa se ve como Inactivo y hay que elegir otra para guardar", async () => {
    servidor.estado.cobros[2026] = [cobro({ vehicleTariffClassId: "k3", vehicleClassCode: "VIEJA" })];
    montar();
    await editar("Derechos municipales · Todos, menos matrícula inicial · VIEJA");
    await waitFor(() => expect(campo("Clase")).toHaveValue("VIEJA · Inactivo"));
    await pulsar("Guardar");
    expect(dialogo().getByRole("alert")).toHaveTextContent("Esa clase ya no está disponible. Elige otra.");
    expect(cuerpos("PUT")).toHaveLength(0);
    await user.click(campo("Clase"));
    await user.click(dialogo().getByRole("option", { name: "Todas" }));
    expect(dialogo().queryByRole("alert")).not.toBeInTheDocument();
    await pulsar("Guardar");
    await sinDialogo();
    expect(cuerpos("PUT")[0]).toMatchObject({ vehicleTariffClassId: null });
  });

  it("D-7: mientras cargan las clases lo dice", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`GET ${RUTA_CLASES}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await tabla();
    await nuevo();
    expect(dialogo().getByText("Cargando clases…")).toHaveAttribute("role", "status");
    soltar(json(200, []));
    await waitFor(() => expect(dialogo().queryByText("Cargando clases…")).not.toBeInTheDocument());
  });

  it("CR-5: un conflicto al crear se puede reintentar sin perder lo escrito", async () => {
    servidor.fijas.set(`POST ${COBROS}`, () => json(409, { error: "conflicto_concurrencia" }));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "Nuevo");
    await pulsar("Crear cobro");
    expect(await dialogo().findByRole("alert")).toHaveTextContent("El tarifario cambió mientras guardabas. Inténtalo de nuevo.");
    expect(dialogo().queryByRole("button", { name: "Cerrar y recargar" })).not.toBeInTheDocument();
    expect(campo("Concepto")).toHaveValue("Nuevo");
    servidor.fijas.clear();
    await pulsar("Crear cobro");
    await sinDialogo();
    expect((await filasCobros()).map((f) => f[0])).toContain("Nuevo");
  });

  it("CR-4: tras un 403 al guardar conserva lo escrito y la pestaña pasa a acceso denegado al cerrar", async () => {
    servidor.fijas.set(`PUT ${COBROS}/c1`, () => json(403));
    montar();
    await editar();
    await escribir("Observación", "mía");
    await pulsar("Guardar");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(SIN_PERMISO);
    expect(campo("Observación")).toHaveValue("mía");
    expect(await tabla()).toBeInTheDocument();
    await pulsar("Cancelar");
    await pulsar("Descartar cambios");
    await sinDialogo();
    expect(screen.getByText(SIN_PERMISO)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByText("Derechos municipales")).not.toBeInTheDocument();
  });

  it("CR-4: si el reintento tras un 403 se guarda, la pestaña sigue disponible", async () => {
    servidor.fijas.set(`POST ${COBROS}`, () => json(403));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "Nuevo");
    await pulsar("Crear cobro");
    await dialogo().findByRole("alert");
    servidor.fijas.clear();
    await pulsar("Crear cobro");
    await sinDialogo();
    expect(await filasCobros()).toHaveLength(2);
  });

  it("si las clases no cargan se reintenta sin perder lo escrito", async () => {
    servidor.fijas.set(`GET ${RUTA_CLASES}`, () => json(500));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "Escrito");
    expect(await dialogo().findByText("No se pudieron cargar las clases.")).toBeInTheDocument();
    servidor.fijas.clear();
    await pulsar("Reintentar");
    await waitFor(() => expect(dialogo().queryByText("No se pudieron cargar las clases.")).not.toBeInTheDocument());
    expect(campo("Concepto")).toHaveValue("Escrito");
  });

  it.each([
    ["Fijo", "Valor (pesos)", "279000,50", "Tiene centavos. Escribe pesos enteros."],
    ["Fijo", "Valor (pesos)", "1234567890123", "El valor máximo es 999.999.999.999."],
    ["Porcentaje del avalúo", "Porcentaje del avalúo (%)", "0,12345", "Usa hasta 4 decimales."],
    ["Porcentaje del avalúo", "Porcentaje del avalúo (%)", "150", "El porcentaje debe estar entre 0 y 100."],
    ["Porcentaje del avalúo", "Porcentaje del avalúo (%)", "58.600", "No se reconoce el porcentaje. Escribe un número de 0 a 100, por ejemplo 1,5."],
  ])("%s · %s: «%s» se rechaza con su texto, al enviar sin salir del campo y al salir, sin enviarse", async (tipo, etiqueta, texto, mensaje) => {
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "X");
    await user.selectOptions(campo("Tipo de valor"), tipo);
    await escribir(etiqueta, texto);
    enviarSinSalir();
    expect(campo(etiqueta)).toHaveAccessibleDescription(new RegExp(mensaje.replace(/[.()]/g, "\\$&")));
    expect(campo(etiqueta)).toBeInvalid();
    expect(campo(etiqueta)).toHaveValue(texto);
    await user.type(campo(etiqueta), "x{Backspace}");
    await user.tab();
    expect(campo(etiqueta)).toBeInvalid();
    expect(cuerpos("POST")).toHaveLength(0);
  });

  it("Concepto vacío o demasiado largo no se envía ni se recorta", async () => {
    montar();
    await tabla();
    await nuevo();
    await pulsar("Crear cobro");
    expect(campo("Concepto")).toHaveAccessibleDescription(/Escribe el concepto\./);
    expect(campo("Concepto")).toHaveFocus();
    await user.click(campo("Concepto"));
    await user.paste("a".repeat(121));
    await pulsar("Crear cobro");
    expect(campo("Concepto")).toHaveValue("a".repeat(121));
    expect(campo("Concepto")).toHaveAccessibleDescription(/Usa hasta 120 caracteres\./);
    expect(cuerpos("POST")).toHaveLength(0);
  });

  it.each([
    ["concepto_obligatorio", "Concepto", "Escribe el concepto."],
    ["concepto_reservado", "Concepto", "La retención en la fuente no se registra aquí: la calcula la cotización."],
    ["tipo_valor_invalido", "Tipo de valor", "Elige el tipo de valor."],
    ["valor_invalido", "Valor (pesos)", "Escribe un valor válido o déjalo vacío."],
  ])("A-9: %s se explica junto a %s y conserva lo escrito", async (error, etiqueta, texto) => {
    servidor.fijas.set(`POST ${COBROS}`, () => json(422, { error }));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "Retención en la fuente");
    await pulsar("Crear cobro");
    await waitFor(() => expect(campo(etiqueta)).toHaveAccessibleDescription(new RegExp(texto)));
    expect(campo(etiqueta)).toHaveFocus();
    expect(campo("Concepto")).toHaveValue("Retención en la fuente");
  });

  it.each([
    ["aplica_invalido", "Indica si el cobro aplica."],
    ["clase_desconocida", "Esa clase ya no está disponible. Elige otra."],
  ])("%s se explica en el cuerpo del formulario, a la vista", async (error, texto) => {
    const aLaVista = vi.fn();
    // jsdom no implementa scrollIntoView.
    Element.prototype.scrollIntoView = aLaVista;
    servidor.fijas.set(`POST ${COBROS}`, () => json(422, { error }));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "X");
    await pulsar("Crear cobro");
    expect((await dialogo().findByRole("alert")).closest("form")).not.toBeNull();
    expect(dialogo().getByRole("alert")).toHaveTextContent(texto);
    if (error === "clase_desconocida") {
      expect(aLaVista).toHaveBeenCalledTimes(1);
      expect(aLaVista.mock.contexts[0]).toHaveTextContent(texto);
    } else expect(aLaVista).not.toHaveBeenCalled();
    // La lista de clases taparía su error al abrirse con el foco.
    expect(dialogo().queryByRole("listbox")).not.toBeInTheDocument();
    if (error === "aplica_invalido") {
      expect(dialogo().getByRole("radio", { name: "Sí" })).toHaveFocus();
      expect(dialogo().getByRole("radiogroup")).toHaveAccessibleDescription(texto);
    }
  });

  it.each([
    [422, "texto_demasiado_largo", "Un texto supera el largo permitido."],
    [409, "cobro_duplicado", "Ya existe un cobro con ese concepto, trámites y clase."],
    [422, "limite_cobros", "El organismo ya tiene 200 cobros adicionales en este año, que es el máximo."],
    [403, undefined, SIN_PERMISO],
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
    [500, undefined, "No se pudo guardar el cobro. Inténtalo de nuevo."],
  ])("A-10: un %i %s va en el pie, conserva lo escrito y se puede reintentar", async (estado, error, texto) => {
    servidor.fijas.set(`POST ${COBROS}`, () => json(estado, error ? { error } : undefined));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "Repetido");
    await escribir("Valor (pesos)", "500");
    await pulsar("Crear cobro");
    const aviso = await dialogo().findByRole("alert");
    expect(aviso).toHaveTextContent(texto);
    expect(aviso.closest("form")).toBeNull();
    expect(campo("Concepto")).toHaveValue("Repetido");
    expect(campo("Valor (pesos)")).toHaveValue("500");
    servidor.fijas.clear();
    await pulsar("Crear cobro");
    await sinDialogo();
  });

  it.each([
    [409, "conflicto_concurrencia", "Otra persona cambió este cobro. Recarga para ver los datos actuales."],
    [404, "cobro_no_encontrado", "Este cobro ya no está vigente."],
  ])("A-11: un %i deja el modal abierto y solo permite recargar", async (estado, error, texto) => {
    servidor.fijas.set(`PUT ${COBROS}/c1`, () => {
      servidor.estado.cobros[2026] = [cobro({ concept: "Cambio ajeno", rowVersion: 7 })];
      return json(estado, { error });
    });
    montar();
    await editar();
    await escribir("Observación", "mía");
    await pulsar("Guardar");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(texto);
    expect(dialogo().queryByRole("button", { name: "Guardar" })).not.toBeInTheDocument();
    enviarSinSalir();
    expect(cuerpos("PUT")).toHaveLength(1);
    await pulsar("Cerrar y recargar");
    await sinDialogo();
    await waitFor(async () => expect((await filasCobros())[0][0]).toBe("Cambio ajeno"));
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
  });

  it("salir con cambios pide confirmación; sin cambios, no", async () => {
    montar();
    await editar();
    await user.keyboard("{Escape}");
    await sinDialogo();
    await editar();
    await escribir("Observación", "algo");
    await user.keyboard("{Escape}");
    expect(dialogo().getByText("Tienes cambios sin guardar.")).toBeInTheDocument();
    expect(dialogo().getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await pulsar("Seguir editando");
    expect(campo("Observación")).toHaveFocus();
    expect(campo("Observación")).toHaveValue("algo");
    await pulsar("Cancelar");
    await pulsar("Descartar cambios");
    await sinDialogo();
    expect(cuerpos("PUT")).toHaveLength(0);
    expect(screen.getByLabelText(`Editar cobro ${NOMBRE}`)).toHaveFocus();
  });

  it("un doble clic envía un solo cobro y el modal no se cierra mientras guarda", async () => {
    let soltar: (r: Response) => void = () => undefined;
    servidor.fijas.set(`POST ${COBROS}`, () => new Promise<Response>((r) => (soltar = r)));
    montar();
    await tabla();
    await nuevo();
    await escribir("Concepto", "X");
    await user.dblClick(dialogo().getByRole("button", { name: "Crear cobro" }));
    await user.keyboard("{Escape}");
    expect(document.querySelector('[role="dialog"]')).not.toBeNull();
    expect(cuerpos("POST")).toHaveLength(1);
    soltar(json(201, cobro({ id: "c9" })));
    await sinDialogo();
  });
});

describe("B.4 — foco al guardar", () => {
  it.each([
    ["Concepto", "Estampilla", "Estampilla · Todos, menos matrícula inicial · Todas"],
    ["Trámites", "Traspaso", "Derechos municipales · Traspaso · Todas"],
  ])("al cambiar %s, que forma el nombre del cobro, el foco pasa al título; si no cambia, sigue en el lápiz", async (dato, texto, nombre) => {
    montar();
    await editar();
    await escribir(dato, texto);
    await pulsar("Guardar");
    await sinDialogo();
    expect(await screen.findByLabelText(`Editar cobro ${nombre}`)).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
    await editar(nombre);
    await escribir("Observación", "otra");
    await pulsar("Guardar");
    await sinDialogo();
    expect(screen.getByLabelText(`Editar cobro ${nombre}`)).toHaveFocus();
  });

  it("si deja de ser aviso y pasa a otra página, el foco pasa al título", async () => {
    servidor.estado.cobros[2026] = [cobro(), ...Array.from({ length: 30 }, (_, i) => cobro({ id: `x${i}`, concept: `Cobro ${i}` }))];
    montar();
    await editar();
    await user.click(dialogo().getByRole("radio", { name: "No aplica" }));
    await pulsar("Guardar");
    await sinDialogo();
    await waitFor(() => expect(screen.queryByLabelText(`Editar cobro ${NOMBRE}`)).not.toBeInTheDocument());
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
  });
});

describe("B.5 — retirar", () => {
  it("AC2: pide confirmación, identifica el cobro y lo quita de la lista", async () => {
    servidor.estado.cobros[2026] = [cobro(), cobro({ id: "c2", concept: "Otro" })];
    montar();
    const m = await abrirRetiro();
    expect(m.getByRole("heading", { name: "Retirar cobro adicional" })).toBeInTheDocument();
    expect(m.getByText(NOMBRE)).toBeInTheDocument();
    expect(m.getByText("El cobro «Derechos municipales» dejará de mostrarse como aviso. El TOTAL del tarifario no cambia.")).toBeInTheDocument();
    expect(servidor.contar("DELETE", `${COBROS}/c1`)).toBe(0);
    await pulsar("Retirar cobro");
    expect(await screen.findByText("Cobro adicional retirado.")).toBeInTheDocument();
    expect((await filasCobros()).map((f) => f[0])).toEqual(["Otro"]);
    expect(servidor.contar("DELETE", `${COBROS}/c1`)).toBe(1);
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
  });

  it("D-9: si el cobro no es un aviso, no dice que dejará de mostrarse como tal", async () => {
    servidor.estado.cobros[2026] = [cobro({ applies: "NO_APLICA", amountCop: null, isNotice: false })];
    montar();
    const m = await abrirRetiro();
    expect(m.getByText("El cobro «Derechos municipales» se quitará de la lista. El TOTAL del tarifario no cambia.")).toBeInTheDocument();
    expect(m.queryByText(/como aviso/)).not.toBeInTheDocument();
  });

  it("CR-4: tras un 403 al retirar, cerrar deja la pestaña en acceso denegado", async () => {
    servidor.fijas.set(`DELETE ${COBROS}/c1`, () => json(403));
    montar();
    await abrirRetiro();
    await pulsar("Retirar cobro");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(SIN_PERMISO);
    await user.keyboard("{Escape}");
    await sinDialogo();
    expect(screen.getByText(SIN_PERMISO)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("cancelar no retira y devuelve el foco", async () => {
    montar();
    await abrirRetiro();
    await pulsar("Cancelar");
    await sinDialogo();
    expect(screen.getByLabelText(`Retirar cobro ${NOMBRE}`)).toHaveFocus();
    expect(await filasCobros()).toHaveLength(1);
  });

  it.each([
    [500, undefined, "No se pudo retirar el cobro. Inténtalo de nuevo.", "Retirar cobro"],
    [403, undefined, SIN_PERMISO, "Retirar cobro"],
    [409, "conflicto_concurrencia", "Otra persona cambió este cobro. Recarga para ver los datos actuales.", "Cerrar y recargar"],
    [404, "cobro_no_encontrado", "Este cobro ya no está vigente.", "Cerrar y recargar"],
  ])("un %i se explica en el modal y ofrece «%s» %s %s", async (estado, error, texto, accion) => {
    servidor.fijas.set(`DELETE ${COBROS}/c1`, () => json(estado, error ? { error } : undefined));
    montar();
    await abrirRetiro();
    await pulsar("Retirar cobro");
    expect(await dialogo().findByRole("alert")).toHaveTextContent(texto);
    servidor.fijas.clear();
    await pulsar(accion);
    await sinDialogo();
  });
});

describe("la carga en curso", () => {
  const conPreview = async () => {
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/preview")}`, () => {
      servidor.estado.lotes[2026] = [lote()];
      return json(200, lote());
    });
    montar();
    await tabla();
    await user.click(screen.getByRole("button", { name: "Cargar tarifario desde Excel" }));
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "elegido.xlsx"));
    await user.click(screen.getByRole("button", { name: "Previsualizar carga" }));
  };

  it("CR-3: cambiar un cobro bloquea la vista previa al momento, aunque el servidor no informe isStale", async () => {
    await conPreview();
    expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
    servidor.fijas.set(`GET ${rutaTarifas(2026, "/imports")}`, () => new Promise<Response>(() => undefined));
    await abrirRetiro();
    await pulsar("Retirar cobro");
    await sinDialogo();
    const vista = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(vista.getByText(/El tarifario cambió después de esta vista previa/)).toBeInTheDocument();
    expect(vista.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    expect(screen.getByText("elegido.xlsx")).toBeInTheDocument();
  });

  it.each([
    ["crear", async () => { await nuevo(); await escribir("Concepto", "X"); await pulsar("Crear cobro"); }],
    ["editar", async () => { await editar(); await escribir("Observación", "x"); await pulsar("Guardar"); }],
    ["retirar", async () => { await abrirRetiro(); await pulsar("Retirar cobro"); }],
  ])("%s un cobro relee el historial, bloquea la vista previa obsoleta y conserva el archivo", async (_, cambiar) => {
    await conPreview();
    expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
    const lecturas = servidor.contar("GET", rutaTarifas(2026, "/imports"));
    servidor.estado.lotes[2026] = [lote({ isStale: true })];
    await cambiar();
    await sinDialogo();
    const vista = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(await vista.findByText(/El tarifario cambió después de esta vista previa/)).toBeInTheDocument();
    expect(vista.queryByRole("button", { name: "Confirmar carga" })).not.toBeInTheDocument();
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(lecturas + 1);
    expect(screen.getByText("elegido.xlsx")).toBeInTheDocument();
  });

  it("mientras se lee un archivo o se guarda la marca, los cobros no se pueden cambiar", async () => {
    let soltar: (r: Response) => void = () => undefined;
    const pendiente = () => new Promise<Response>((r) => (soltar = r));
    montar();
    await tabla();
    const s = await seccion();
    const acciones = () => [
      s.getByRole("button", { name: "Nuevo cobro" }), screen.getByLabelText(`Editar cobro ${NOMBRE}`), screen.getByLabelText(`Retirar cobro ${NOMBRE}`),
    ];
    acciones().forEach((b) => expect(b).toBeEnabled());
    servidor.fijas.set(`PUT ${rutaTarifas(2026, "/settings")}`, pendiente);
    await user.click(screen.getByRole("switch"));
    acciones().forEach((b) => expect(b).toBeDisabled());
    soltar(json(200, { chargesTaxOrSemaforizacion: true }));
    await waitFor(() => acciones().forEach((b) => expect(b).toBeEnabled()));
    servidor.fijas.set(`POST ${rutaTarifas(2026, "/imports/preview")}`, pendiente);
    await user.click(screen.getByRole("button", { name: "Cargar tarifario desde Excel" }));
    await user.upload(screen.getByLabelText("Archivo Excel del tarifario"), new File(["x"], "elegido.xlsx"));
    await user.click(screen.getByRole("button", { name: "Previsualizar carga" }));
    acciones().forEach((b) => expect(b).toBeDisabled());
    soltar(json(200, lote()));
    await waitFor(() => acciones().forEach((b) => expect(b).toBeEnabled()));
  });

  it.each([
    ["editar", 409, "conflicto_concurrencia", true],
    ["editar", 404, "cobro_no_encontrado", true],
    ["editar", 409, "cobro_duplicado", false],
    ["retirar", 409, "conflicto_concurrencia", true],
  ])("CR-3 de #15319: al %s, tras un %i %s, Cancelar vuelve a leer los cobros", async (accion, estado, error, bloquea) => {
    servidor.estado.lotes[2026] = [lote()];
    servidor.fijas.set(`${accion === "editar" ? "PUT" : "DELETE"} ${COBROS}/c1`, () => json(estado, { error }));
    montar();
    await user.click(await screen.findByRole("button", { name: /^Retomar carga/ }));
    expect(await screen.findByRole("button", { name: "Confirmar carga" })).toBeEnabled();
    if (accion === "editar") {
      await editar();
      await escribir("Observación", "mía");
      await pulsar("Guardar");
    } else {
      await abrirRetiro();
      await pulsar("Retirar cobro");
    }
    await dialogo().findByRole("alert");
    await pulsar("Cancelar");
    if (!bloquea) await pulsar("Descartar cambios");
    await sinDialogo();
    await waitFor(() => expect(servidor.contar("GET", COBROS)).toBe(2));
    expect(screen.getByRole("heading", { name: "Cobros adicionales" })).toHaveFocus();
    const vista = within(screen.getByRole("region", { name: "Vista previa" }));
    expect(vista.queryByText(/El tarifario cambió después de esta vista previa/) !== null).toBe(bloquea);
    // Con un cambio ajeno en el tarifario, el historial también se vuelve a leer.
    expect(servidor.contar("GET", rutaTarifas(2026, "/imports"))).toBe(bloquea ? 2 : 1);
  });
});
