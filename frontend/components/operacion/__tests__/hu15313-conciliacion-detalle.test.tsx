// HU #15313 — conciliar la factura del organismo en el detalle del trámite (spec-ui-f7-conciliacion). Se monta el modal
// completo con el cliente real sobre un `fetch` simulado según contrato-f5-f7 §4.1. Valores ficticios.
// Uso de ejemplo: historial = conItems(item()); await abrir(); await screen.findByText("La factura coincide con lo cotizado.");
import { StrictMode } from "react";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  cotizacion,
  crearServidorCotizacion,
  entrarCon,
  json,
  pendiente,
  rubro,
  rutaCotizacion,
} from "@/components/cotizacion/__tests__/servidor-cotizacion";
import type { ReconciliationHistoryDto, ReconciliationItemDto } from "@/lib/api/tramites-conciliacion";
import type { InstanceSummary } from "@/lib/api/types/procedure-runtime";
import { TramiteDetalleModal, type TramiteDetalleModalProps } from "../TramiteDetalleModal";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));
vi.mock("@/components/tramites/mensajes/TramiteMuroMensajesCard", () => ({ TramiteMuroMensajesCard: () => null }));
vi.setConfig({ testTimeout: 20_000 });

const TRAMITE = "/api/v1/tramites/instances/inst-1";
const COTIZACION = rutaCotizacion();
const RUTA = `${COTIZACION}/reconciliations`;
const GET = `GET ${RUTA}`;
const POST = `POST ${RUTA}`;

const ETIQUETA = "Valor de la factura del organismo";
const SIN_FACTURA = "Aún no se ha registrado la factura del organismo.";
const SOLO_APROBADO = "Solo se puede registrar la factura de un trámite aprobado.";
const SIN_COTIZACION = "Este trámite no tiene cotización. No hay con qué comparar.";
const SIN_ORGANISMO = "No se puede conciliar: la cotización no tiene el valor del organismo.";
const CONFLICTO = "La cotización o la conciliación cambió mientras tanto. Revisa los datos y vuelve a registrar.";
const NO_REGISTRADA = "No recibimos la respuesta. La factura no se registró.";
const SIN_COMPROBAR = "No pudimos comprobar si la factura se registró.";
const ERROR_LECTURA = "No pudimos cargar la conciliación.";
const GENERICO = "No pudimos registrar la factura. Inténtalo de nuevo.";
const ANTERIOR = "La última conciliación corresponde a una cotización anterior.";

let servidor: ReturnType<typeof crearServidorCotizacion>;
let historial: ReconciliationHistoryDto;
let abiertas: (() => void)[];

const item = (over: Partial<ReconciliationItemDto> = {}): ReconciliationItemDto => ({
  id: "r1",
  quoteId: "q1",
  invoiceAmountCop: 260_000,
  quotedOrganismAmountCop: 250_000,
  // A propósito no es la resta: la pantalla no la calcula.
  differenceCop: 12_345,
  isCurrent: true,
  isComparable: true,
  reconciledAt: "2026-03-06T15:30:00Z",
  reconciledByName: "Persona de Prueba",
  ...over,
});
const conItems = (...items: ReconciliationItemDto[]): ReconciliationHistoryDto => ({
  procedureInstanceId: "inst-1",
  canReconcile: true,
  blockedReason: null,
  quote: { id: "q1", quotedAt: "2026-03-05T15:30:00Z", organismAmountCop: 250_000 },
  items,
});
const bloqueado = (blockedReason: string, ...items: ReconciliationItemDto[]): ReconciliationHistoryDto => ({
  ...conItems(...items),
  canReconcile: false,
  blockedReason,
});

const superAdmin = () => {
  document.cookie = `flit_token=h.${btoa(JSON.stringify({ sub: "u1", roles: [{ id: "r", code: "SuperAdmin" }], permissions: [] }))}.s; path=/`;
};

/** Registra como el servidor: la nueva queda vigente y la cotización la muestra junto al rubro. */
function registrar(): Response {
  const { invoiceAmountCop } = servidor.llamadas.at(-1)!.cuerpo as { invoiceAmountCop: number };
  const nueva = item({ id: `r${historial.items.length + 1}`, invoiceAmountCop, differenceCop: 7_000 });
  historial = { ...historial, items: [nueva, ...historial.items.map((i) => ({ ...i, isCurrent: false }))] };
  const vigente = servidor.estado.vigentes.get("inst-1");
  if (vigente) servidor.estado.vigentes.set("inst-1", { ...vigente, reconciliation: nueva });
  return json(201, historial);
}

beforeEach(() => {
  servidor = crearServidorCotizacion();
  abiertas = [];
  historial = conItems();
  servidor.estado.tramites.set("inst-1", "aprobado");
  servidor.estado.vigentes.set(
    "inst-1",
    cotizacion({
      lines: cotizacion().lines.map((l) => (l.concept === "organism" ? rubro("organism", { amountCop: 250_000 }) : l)),
    }),
  );
  servidor.fijas.set(`GET ${TRAMITE}`, () =>
    json(200, { id: "inst-1", status: servidor.estado.tramites.get("inst-1"), procedureTypeId: "t1", fieldValues: [], statusHistory: [], actors: [] }),
  );
  servidor.fijas.set(`GET ${TRAMITE}/attachments`, () => json(200, []));
  servidor.fijas.set(GET, () => json(200, historial));
  servidor.fijas.set(POST, registrar);
  vi.stubGlobal("fetch", servidor.fetch);
  superAdmin();
});
afterEach(async () => {
  await act(async () => abiertas.forEach((cerrar) => cerrar()));
  entrarCon();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const fila = (over: Partial<InstanceSummary> = {}) =>
  ({
    id: "inst-1",
    referenceNumber: "TR-1",
    modalidad: "TRASPASO",
    estado: servidor.estado.tramites.get("inst-1"),
    placa: null,
    createdAt: "2026-04-18T08:00:00Z",
    tenantId: "ten-1",
    ...over,
  }) as InstanceSummary;
const elemento = (extra: Partial<TramiteDetalleModalProps> = {}) => (
  <TramiteDetalleModal open instanceId="inst-1" tenantId="ten-9" item={fila()} onClose={() => undefined} {...extra} />
);
const ir = async (nombre: RegExp) => userEvent.click(await screen.findByRole("tab", { name: nombre }));
const abrir = async (extra: Partial<TramiteDetalleModalProps> = {}) => {
  const vista = render(elemento(extra));
  await ir(/Cotización/);
  return vista;
};

const enEspera = (clave: string) => {
  const espera = pendiente<Response>();
  servidor.fijas.set(clave, () => espera.promesa);
  abiertas.push(() => espera.resolver(json(500)));
  return { responder: (r: Response) => act(async () => espera.resolver(r)) };
};
const falla = (clave: string, status: number, error?: string) =>
  servidor.fijas.set(clave, () => json(status, error ? { error } : undefined));
const leeBien = () => servidor.fijas.set(GET, () => json(200, historial));

const NOMBRE = "Conciliación con el organismo";
const tarjeta = () => screen.getByRole("region", { name: NOMBRE });
const sinTarjeta = () => expect(screen.queryByRole("region", { name: NOMBRE })).toBeNull();
const esperarTarjeta = () => screen.findByRole("region", { name: NOMBRE });
const texto = (de: HTMLElement = tarjeta()) => de.textContent!.replace(/\s/g, " ");
const campo = () => screen.findByRole<HTMLInputElement>("textbox", { name: ETIQUETA });
const sinCampo = () => {
  expect(screen.queryByRole("textbox", { name: ETIQUETA })).toBeNull();
  expect(screen.queryByRole("button", { name: /^Registrar/ })).toBeNull();
};
const boton = (name: string | RegExp) => screen.findByRole("button", { name });
const escribir = async (valor: string) => {
  const c = await campo();
  await userEvent.clear(c);
  await userEvent.type(c, valor);
};
const enviar = async (valor: string) => {
  await escribir(valor);
  await userEvent.click(await boton("Registrar factura"));
};
const posts = () => servidor.contar("POST", RUTA);
const gets = () => servidor.contar("GET", RUTA);
const lecturasCotizacion = () => servidor.contar("GET", COTIZACION);
const comparacion = () => screen.findByRole("heading", { level: 5, name: "Comparación vigente" });
const filas = () => within(within(tarjeta()).getByRole("table")).getAllByRole("row").slice(1);
const focoFuera = () => expect(document.body).not.toHaveFocus();

const OTRO = "/api/v1/tramites/instances/inst-2";
const crearOtro = () => {
  servidor.estado.tramites.set("inst-2", "aprobado");
  servidor.fijas.set(`GET ${OTRO}`, () => json(200, { id: "inst-2", status: "aprobado", procedureTypeId: "t1", fieldValues: [], statusHistory: [], actors: [] }));
  servidor.fijas.set(`GET ${OTRO}/attachments`, () => json(200, []));
  servidor.fijas.set(`GET ${OTRO}/quote/reconciliations`, () => json(200, { ...conItems(), procedureInstanceId: "inst-2" }));
};
const verOtro = async (rerender: (e: ReturnType<typeof elemento>) => void) => {
  rerender(elemento({ instanceId: "inst-2", item: fila({ id: "inst-2" }) }));
  await ir(/Cotización/);
};

describe("Quién la ve (A-1, A-5, A-20)", () => {
  it("sin ser Super Admin no hay tarjeta ni llamadas, y ve la vigente junto al rubro sin autor (A-1, A-20)", async () => {
    entrarCon("traspasos.read");
    const { reconciledByName: _autor, ...vigente } = item({ differenceCop: 10_000 });
    void _autor;
    servidor.estado.vigentes.set("inst-1", { ...servidor.estado.vigentes.get("inst-1")!, reconciliation: vigente });
    await abrir();
    const region = screen.getByRole("region", { name: "Cotización" });
    await within(region).findByText("Total estimado");
    expect(texto(region)).toContain("Factura $ 260.000. Diferencia +$ 10.000.");
    expect(texto(region)).not.toContain("Historial de conciliaciones");
    sinTarjeta();
    expect(servidor.llamadas.filter((l) => l.ruta === RUTA)).toHaveLength(0);
  });

  it("en modo consulta tampoco, aunque sea Super Admin (A-1)", async () => {
    await abrir({ consultaMode: true });
    await act(async () => undefined);
    sinTarjeta();
    expect(servidor.llamadas.filter((l) => l.ruta === RUTA)).toHaveLength(0);
  });

  it("en solo lectura no hay campo, pero sí comparación e historial (A-5)", async () => {
    historial = conItems(item());
    await abrir({ readOnly: true });
    await comparacion();
    sinCampo();
    expect(filas()).toHaveLength(1);
  });
});

describe("Qué se ve en cada caso (A-2 a A-4)", () => {
  it("aprobado con cotización: campo vacío, valor cotizado e historial, con la empresa del trámite (A-2)", async () => {
    historial = conItems(item());
    render(<StrictMode>{elemento()}</StrictMode>);
    await ir(/Cotización/);
    expect(await campo()).toHaveValue("");
    expect(screen.getByRole("heading", { level: 4, name: NOMBRE })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 5, name: "Registro de factura" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 5, name: "Historial de conciliaciones (1)" })).toBeInTheDocument();
    expect(texto()).toContain("Valor cotizado del organismo$ 250.000");
    expect(texto()).toContain("Pesos enteros, sin centavos.");
    expect(texto()).toContain("La conciliación cubre lo que cobra el organismo, no el total.");
    expect(servidor.llamadas.filter((l) => l.ruta === RUTA).every((l) => l.tenant === "ten-9" && l.metodo === "GET")).toBe(true);
  });

  it("sin conciliaciones: vacío con el valor cotizado y sin sección de historial (A-2)", async () => {
    await abrir();
    await campo();
    expect(texto()).toContain(SIN_FACTURA);
    expect(texto()).toContain("Valor cotizado del organismo: $ 250.000");
    expect(texto()).not.toContain("Historial de conciliaciones");
  });

  it.each([
    ["organismo_no_disponible", SIN_ORGANISMO],
    ["cotizacion_ausente", SIN_COTIZACION],
    ["codigo_nuevo", "No se puede registrar la factura en este momento."],
  ])("%s muestra su texto y ningún campo (A-3)", async (motivo, mensaje) => {
    historial = { ...bloqueado(motivo), quote: motivo === "cotizacion_ausente" ? null : bloqueado(motivo).quote };
    await abrir();
    expect(await screen.findByText(mensaje)).toBeInTheDocument();
    sinCampo();
  });

  it("otro estado con historial: comparación e historial con su aviso, sin campo (A-3)", async () => {
    servidor.estado.tramites.set("inst-1", "revocado");
    historial = bloqueado("conciliacion_solo_aprobado", item());
    await abrir();
    expect(await screen.findByText(SOLO_APROBADO)).toBeInTheDocument();
    await comparacion();
    expect(filas()).toHaveLength(1);
    sinCampo();
  });

  it("otro estado sin historial: no hay tarjeta, tampoco mientras carga (A-4)", async () => {
    servidor.estado.tramites.set("inst-1", "borrador");
    historial = bloqueado("conciliacion_solo_aprobado");
    const { responder } = enEspera(GET);
    await abrir();
    await waitFor(() => expect(gets()).toBe(1));
    sinTarjeta();
    await responder(json(200, historial));
    sinTarjeta();
  });

  it("otro estado y falla la lectura: la tarjeta sí aparece y reintentar no la quita de debajo del foco (A-4, A-22)", async () => {
    servidor.estado.tramites.set("inst-1", "borrador");
    falla(GET, 500);
    await abrir();
    expect(await screen.findByText(ERROR_LECTURA)).toBeInTheDocument();
    historial = bloqueado("conciliacion_solo_aprobado");
    leeBien();
    await userEvent.click(within(tarjeta()).getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText(SOLO_APROBADO)).toBeInTheDocument();
    // Lo que recibe el foco tiene nombre (M-4).
    expect(screen.getByRole("group", { name: NOMBRE })).toHaveFocus();
  });

  it("si el estado cambia, vuelve a leer sin quedarse con lo anterior", async () => {
    // La fila quedó vieja: el detalle trae el estado nuevo.
    const { responder } = enEspera(`GET ${TRAMITE}`);
    historial = conItems();
    await abrir({ item: fila({ estado: "entregado" }) });
    await waitFor(() => expect(gets()).toBe(1));
    sinTarjeta();
    await responder(json(200, { id: "inst-1", status: "aprobado", procedureTypeId: "t1", fieldValues: [], statusHistory: [], actors: [] }));
    expect(await campo()).toBeInTheDocument();
    expect(gets()).toBe(2);
  });

  it("cargando en aprobado lo anuncia", async () => {
    const { responder } = enEspera(GET);
    await abrir();
    expect(await screen.findByRole("status", { name: "Cargando la conciliación" })).toBeInTheDocument();
    sinCampo();
    await responder(json(200, historial));
    await campo();
  });

  it("error de lectura: mensaje, sin campo, y Reintentar vuelve a leer (A-16)", async () => {
    falla(GET, 500);
    await abrir();
    expect(within(await esperarTarjeta()).getByRole("alert")).toHaveTextContent(ERROR_LECTURA);
    sinCampo();
    leeBien();
    await userEvent.click(within(tarjeta()).getByRole("button", { name: /Reintentar/ }));
    await campo();
    expect([gets(), posts()]).toEqual([2, 0]);
    focoFuera();
  });

  it("sin permiso para leer lo dice y no ofrece reintentar (A-16)", async () => {
    falla(GET, 403);
    await abrir();
    expect(await screen.findByText("No tienes permiso para conciliar.")).toBeInTheDocument();
    expect(within(tarjeta()).queryByRole("button")).toBeNull();
  });
});

describe("Comparación e historial (A-13 a A-15)", () => {
  it.each([
    [12_345, "+$ 12.345", "La factura cobró más que lo cotizado."],
    [-12_345, "−$ 12.345", "La factura cobró menos que lo cotizado."],
    [0, "$ 0", "La factura coincide con lo cotizado."],
  ])("diferencia %d con signo y frase, tal como llega (A-13)", async (differenceCop, cifra, frase) => {
    historial = conItems(item({ differenceCop }));
    await abrir();
    const dato = (await screen.findByText(frase)).closest("dd")!;
    expect(texto(dato)).toBe(`${cifra}${frase}`);
    expect(texto()).toContain("Factura del organismo$ 260.000");
  });

  it("no comparable: sin diferencia arriba; el historial conserva la suya (A-14)", async () => {
    historial = conItems(item({ isComparable: false, quoteId: "q0" }));
    await abrir();
    const bloque = (await comparacion()).closest("section")!;
    expect(texto(bloque)).toContain("Factura del organismo$ 260.000");
    expect(texto(bloque)).toContain(ANTERIOR);
    expect(texto(bloque)).not.toContain("Diferencia");
    expect(texto(filas()[0])).toContain("+$ 12.345");
    expect(texto(filas()[0])).toContain("De otra cotización");
  });

  it("una sola Vigente, autor sin dato y columnas en orden (A-15)", async () => {
    historial = conItems(item({ id: "r2" }), item({ id: "r1", isCurrent: false, reconciledByName: null, differenceCop: -5 }));
    await abrir();
    await comparacion();
    expect(within(tarjeta()).getAllByRole("columnheader").map((c) => c.textContent)).toEqual([
      "Fecha", "Factura", "Cotizado", "Diferencia", "Registrada por", "Estado",
    ]);
    expect(within(tarjeta()).getAllByText("Vigente")).toHaveLength(1);
    expect(texto(filas()[0])).toMatch(/2026.*\$ 260\.000\$ 250\.000\+\$ 12\.345Persona de PruebaVigente$/);
    expect(texto(filas()[1])).toMatch(/−\$ 5Sin datoAnterior$/);
  });

  it("el estado de cada fila no es una región viva (M-2)", async () => {
    historial = conItems(item({ id: "r2" }), item({ id: "r1", isCurrent: false }));
    await abrir();
    await comparacion();
    expect(filas()).toHaveLength(2);
    expect(within(within(tarjeta()).getByRole("table")).queryAllByRole("status")).toHaveLength(0);
  });

  it("muestra 5 y el resto con su botón; con 100 lo advierte", async () => {
    historial = conItems(...Array.from({ length: 100 }, (_, i) => item({ id: `r${i}`, isCurrent: i === 0 })));
    await abrir();
    await comparacion();
    expect(filas()).toHaveLength(5);
    expect(texto()).toContain("Se muestran las 100 más recientes.");
    await userEvent.click(await boton("Ver todas (100)"));
    expect(filas()).toHaveLength(100);
    await userEvent.click(await boton("Ver menos"));
    expect(filas()).toHaveLength(5);
  });

  it("con 5 o menos no hay botón ni advertencia", async () => {
    historial = conItems(...Array.from({ length: 5 }, (_, i) => item({ id: `r${i}`, isCurrent: i === 0 })));
    await abrir();
    await comparacion();
    expect(screen.queryByRole("button", { name: /^Ver todas/ })).toBeNull();
    expect(texto()).not.toContain("más recientes");
  });
});

describe("Registrar (A-6 a A-11)", () => {
  it.each([
    ["", "Escribe el valor de la factura."],
    ["0", "El valor debe ser mayor que cero."],
    ["1500,50", "Tiene centavos. Escribe pesos enteros."],
    ["12a", "No se reconoce el valor. Escribe solo pesos enteros."],
    ["1000000000000", "El valor máximo es 999.999.999.999."],
  ])("«%s» no se envía, se explica una vez y lo escrito no se altera (A-6, A-22)", async (valor, mensaje) => {
    await abrir();
    const c = await campo();
    if (valor) await userEvent.type(c, valor);
    await userEvent.click(await boton("Registrar factura"));
    // Se ve una vez; solo se anuncia aparte si el foco ya estaba en el campo. Si llega a él, la descripción ya se lee.
    const [alertas, visibles] = [true, false].map((alerta) =>
      within(tarjeta()).getAllByText(mensaje).filter((e) => (e.getAttribute("role") === "alert") === alerta),
    );
    expect([visibles.length, alertas.length]).toEqual([1, valor ? 1 : 0]);
    expect(c).toHaveAccessibleDescription(expect.stringContaining(mensaje));
    expect(c).toHaveFocus();
    expect(c).toHaveValue(valor);
    expect(posts()).toBe(0);
  });

  it("cada envío con el mismo error lo vuelve a anunciar, y salir del campo no (B-1)", async () => {
    await abrir();
    await userEvent.type(await campo(), "0{Enter}");
    const primera = within(tarjeta()).getByRole("alert");
    expect(primera).toHaveTextContent("El valor debe ser mayor que cero.");
    await userEvent.keyboard("{Enter}");
    const segunda = within(tarjeta()).getByRole("alert");
    expect(segunda).toHaveTextContent("El valor debe ser mayor que cero.");
    expect(segunda).not.toBe(primera);
    // Con un error de formato, al salir del campo se vuelve a validar: ya se anunció.
    await escribir("12a");
    await userEvent.keyboard("{Enter}");
    const formato = within(tarjeta()).getByRole("alert");
    await userEvent.tab();
    expect(within(tarjeta()).getByRole("alert")).toBe(formato);
    // Desde el botón, el foco va al campo y su descripción ya lo lee.
    expect(await boton("Registrar factura")).toHaveFocus();
    await userEvent.keyboard("{Enter}");
    expect(await campo()).toHaveFocus();
    expect(within(tarjeta()).queryByRole("alert")).toBeNull();
    expect(posts()).toBe(0);
  });

  it("al corregir se quita el error, y Enter también registra", async () => {
    await abrir();
    await userEvent.click(await boton("Registrar factura"));
    await userEvent.type(await campo(), "1{Enter}");
    await screen.findByText("Factura registrada.");
    expect(screen.queryByText("Escribe el valor de la factura.")).toBeNull();
    expect(posts()).toBe(1);
  });

  it("sin vigente se registra directo, con solo tres datos y la empresa del trámite (A-7, A-9)", async () => {
    await abrir();
    await enviar("279.000");
    await screen.findByText("Factura registrada.");
    const envio = servidor.llamadas.filter((l) => l.metodo === "POST");
    expect(envio).toHaveLength(1);
    expect(envio[0]).toMatchObject({ ruta: RUTA, tenant: "ten-9" });
    expect(envio[0].cuerpo).toEqual({ quoteId: "q1", currentReconciliationId: null, invoiceAmountCop: 279_000 });
  });

  it("con vigente pide confirmación; Cancelar no envía y devuelve el foco al botón (A-7)", async () => {
    historial = conItems(item());
    await abrir();
    await enviar("300000");
    const pregunta = await screen.findByText(/^¿Registrar/);
    expect(texto(pregunta)).toBe("¿Registrar $ 300.000 como la nueva factura? La conciliación anterior quedará en el historial.");
    expect(pregunta).toHaveFocus();
    expect(await campo()).toHaveAttribute("readonly");
    await userEvent.click(await boton("Cancelar"));
    expect(await boton("Registrar factura")).toHaveFocus();
    expect(await campo()).toHaveValue("300.000");
    expect(await campo()).not.toHaveAttribute("readonly");
    expect(posts()).toBe(0);
  });

  it("confirmar reemplaza y envía la vigente que se veía (A-7, A-9)", async () => {
    historial = conItems(item({ id: "r7" }));
    await abrir();
    await enviar("300000");
    await userEvent.click(await boton("Registrar y reemplazar"));
    await screen.findByText("Factura registrada.");
    expect(servidor.llamadas.find((l) => l.metodo === "POST")!.cuerpo).toEqual({
      quoteId: "q1",
      currentReconciliationId: "r7",
      invoiceAmountCop: 300_000,
    });
    expect(filas()).toHaveLength(2);
  });

  it("Escape en la confirmación cancela y no cierra el detalle; después, sí lo cierra (A-8)", async () => {
    historial = conItems(item());
    const onClose = vi.fn();
    await abrir({ onClose });
    await enviar("300000");
    await screen.findByText(/^¿Registrar/);
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByText(/^¿Registrar/)).toBeNull();
    expect(await boton("Registrar factura")).toHaveFocus();
    expect(onClose).not.toHaveBeenCalled();
    // También si el foco salió de la confirmación.
    await userEvent.click(await boton("Registrar factura"));
    (await campo()).focus();
    await userEvent.keyboard("{Escape}");
    expect(onClose).not.toHaveBeenCalled();
    await userEvent.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(posts()).toBe(0);
  });

  it("dos clics seguidos hacen un POST (A-10)", async () => {
    historial = conItems(item());
    const { responder } = enEspera(POST);
    await abrir();
    await enviar("300000");
    const confirmar = await boton("Registrar y reemplazar");
    act(() => {
      confirmar.click();
      confirmar.click();
    });
    const ocupado = await boton("Registrando…");
    fireEvent.click(ocupado);
    fireEvent.submit(ocupado.closest("form")!);
    expect(ocupado).toHaveFocus();
    expect(await campo()).toHaveAttribute("readonly");
    await act(async () => undefined);
    expect(posts()).toBe(1);
    await responder(json(500));
  });

  it("sin vigente, dos clics en el mismo instante hacen un POST (A-10)", async () => {
    const { responder } = enEspera(POST);
    await abrir();
    await escribir("300000");
    const registro = await boton("Registrar factura");
    act(() => {
      registro.click();
      registro.click();
    });
    await boton("Registrando…");
    expect(posts()).toBe(1);
    await responder(json(500));
  });

  it("tras el 201 cambian comparación, historial y rubro; el total no, y no se relee la conciliación (A-11)", async () => {
    await abrir();
    const region = screen.getByRole("region", { name: "Cotización" });
    await within(region).findByText("$ 777.777", { normalizer: (t) => t.replace(/\s/g, " ") });
    const titulo = within(region).getByRole("heading", { name: "Total estimado" });
    await enviar("257000");
    await waitFor(() => expect(texto(region)).toContain("Factura $ 257.000. Diferencia +$ 7.000."));
    expect(screen.getByText("Factura registrada.").closest('[role="status"]')).not.toBeNull();
    expect(await comparacion()).toHaveFocus();
    expect(await campo()).toHaveValue("");
    expect(texto()).toContain("La factura cobró más que lo cotizado.");
    expect(filas()).toHaveLength(1);
    expect(texto(region)).toContain("$ 777.777");
    // No se desmontó: es el mismo título.
    expect(titulo).toBeInTheDocument();
    expect([gets(), posts(), lecturasCotizacion()]).toEqual([1, 1, 2]);
    expect(servidor.contar("POST", COTIZACION)).toBe(0);
  });

  it("si falla la relectura de la cotización, la conciliación sigue registrada (A-12)", async () => {
    await abrir();
    const region = screen.getByRole("region", { name: "Cotización" });
    await within(region).findByText("Total estimado");
    falla(`GET ${COTIZACION}`, 500);
    await enviar("257000");
    expect(await within(region).findByText("No pudimos actualizar la cotización.")).toBeInTheDocument();
    expect(within(region).getByText("Total estimado")).toBeInTheDocument();
    expect(texto()).toContain("Factura registrada.");
    expect(within(tarjeta()).queryByRole("alert")).toBeNull();
    servidor.fijas.delete(`GET ${COTIZACION}`);
    await userEvent.click(within(region).getByRole("button", { name: "Reintentar" }));
    await waitFor(() => expect(texto(region)).toContain("Factura $ 257.000."));
    expect(within(region).queryByText("No pudimos actualizar la cotización.")).toBeNull();
  });

  it("pasados 10 s avisa que sigue en proceso", async () => {
    await abrir();
    await escribir("300000");
    const { responder } = enEspera(POST);
    vi.useFakeTimers();
    fireEvent.click(screen.getByRole("button", { name: "Registrar factura" }));
    await act(async () => vi.advanceTimersByTimeAsync(9_900));
    expect(texto()).not.toContain("Sigue en proceso.");
    await act(async () => vi.advanceTimersByTimeAsync(200));
    expect(screen.getByText("Sigue en proceso.").closest('[role="status"]')).not.toBeNull();
    vi.useRealTimers();
    await responder(json(500));
    expect(texto()).not.toContain("Sigue en proceso.");
  });
});

describe("Errores al registrar (A-16, A-17, A-22)", () => {
  it.each([
    [400, undefined, "No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo."],
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
    [401, undefined, "Tu sesión expiró. Vuelve a iniciar sesión."],
    [404, undefined, GENERICO],
    [409, "otro_conflicto", GENERICO],
    [422, "otra_regla", GENERICO],
    [500, undefined, GENERICO],
  ])("%d %s: se anuncia una vez y conserva lo escrito y el campo", async (status, codigo, mensaje) => {
    await abrir();
    falla(POST, status, codigo);
    await enviar("300000");
    expect(await screen.findByRole("alert")).toHaveTextContent(mensaje);
    expect(screen.getAllByText(mensaje)).toHaveLength(1);
    expect(await campo()).toHaveValue("300000");
    expect([gets(), posts()]).toEqual([1, 1]);
    focoFuera();
  });

  it("403 retira campo e historial y el foco pasa al aviso", async () => {
    historial = conItems(item());
    await abrir();
    falla(POST, 403);
    await enviar("300000");
    await userEvent.click(await boton("Registrar y reemplazar"));
    const aviso = await screen.findByText("No tienes permiso para conciliar.");
    sinCampo();
    expect(texto()).not.toContain("Historial de conciliaciones");
    expect(document.activeElement).toContainElement(aviso);
    expect(tarjeta()).toContainElement(document.activeElement as HTMLElement);
    // El foco ya lo lee: no se anuncia otra vez.
    expect(aviso.closest('[role="alert"]')).toBeNull();
  });

  it("404 del trámite retira el campo", async () => {
    await abrir();
    falla(POST, 404, "tramite_no_encontrado");
    await enviar("300000");
    const aviso = await screen.findByText("No encontramos este trámite.");
    sinCampo();
    expect(document.activeElement).toContainElement(aviso);
  });

  it.each([
    [409, "conciliacion_solo_aprobado", "El trámite ya no está aprobado. No se puede registrar la factura."],
    [422, "cotizacion_ausente", SIN_COTIZACION],
    [422, "organismo_no_disponible", SIN_ORGANISMO],
  ])("%d %s relee, retira el campo y lo dice una vez", async (status, codigo, mensaje) => {
    await abrir();
    servidor.fijas.set(POST, () => {
      historial = bloqueado(codigo);
      return json(status, { error: codigo });
    });
    await enviar("300000");
    const aviso = await screen.findByText(mensaje);
    expect(screen.getAllByText(mensaje)).toHaveLength(1);
    sinCampo();
    expect([gets(), posts()]).toEqual([2, 1]);
    expect(document.activeElement).toContainElement(aviso);
  });

  it("422 monto_invalido es un error del campo", async () => {
    await abrir();
    falla(POST, 422, "monto_invalido");
    await enviar("300000");
    const mensaje = "Revisa el valor. Debe estar entre 1 y 999.999.999.999 pesos.";
    expect(await within(tarjeta()).findByRole("alert")).toHaveTextContent(mensaje);
    const c = await campo();
    expect(c).toHaveAccessibleDescription(expect.stringContaining(mensaje));
    expect(c).toHaveFocus();
    expect(c).toHaveValue("300000");
  });

  it("conflicto: conserva lo escrito, relee las dos tarjetas y no reenvía (A-17)", async () => {
    await abrir();
    servidor.fijas.set(POST, () => {
      historial = conItems(item({ id: "r9", invoiceAmountCop: 111_000 }));
      return json(409, { error: "conflicto_concurrencia" });
    });
    await enviar("300000");
    expect(await screen.findByRole("alert")).toHaveTextContent(CONFLICTO);
    expect(await campo()).toHaveValue("300000");
    expect(texto()).toContain("Factura del organismo$ 111.000");
    await waitFor(() => expect(lecturasCotizacion()).toBe(2));
    expect([gets(), posts()]).toEqual([2, 1]);
    // El siguiente intento reemplaza la que ahora se ve.
    servidor.fijas.set(POST, registrar);
    await userEvent.click(await boton("Registrar factura"));
    await userEvent.click(await boton("Registrar y reemplazar"));
    await screen.findByText("Factura registrada.");
    expect(servidor.llamadas.filter((l) => l.metodo === "POST").at(-1)!.cuerpo).toMatchObject({ currentReconciliationId: "r9" });
    expect(screen.queryByText(CONFLICTO)).toBeNull();
  });

  it("conflicto y falla la relectura: error de lectura sin campo; al reintentar vuelve lo escrito (A-17)", async () => {
    await abrir();
    await campo();
    falla(POST, 409, "conflicto_concurrencia");
    falla(GET, 500);
    await enviar("300000");
    await screen.findByText(ERROR_LECTURA);
    sinCampo();
    focoFuera();
    leeBien();
    await userEvent.click(within(tarjeta()).getByRole("button", { name: /Reintentar/ }));
    expect(await campo()).toHaveValue("300.000");
    expect(posts()).toBe(1);
  });
});

describe("Respuesta perdida (A-18)", () => {
  const perder = {
    "sin red": () => Promise.reject(new TypeError("Failed to fetch")),
    "502": () => json(502),
    "504": () => json(504),
  };

  it.each(Object.keys(perder) as (keyof typeof perder)[])("%s sin cambios: lo dice y deja intentar", async (caso) => {
    await abrir();
    await campo();
    servidor.fijas.set(POST, perder[caso]);
    const { responder } = enEspera(GET);
    await enviar("300000");
    await waitFor(() => expect(gets()).toBe(2));
    // Hasta comprobar, el botón sigue ocupado.
    expect(await boton("Registrando…")).toHaveAttribute("aria-disabled", "true");
    await responder(json(200, historial));
    expect(await screen.findByRole("alert")).toHaveTextContent(NO_REGISTRADA);
    expect(await boton("Registrar factura")).toBeEnabled();
    expect(await campo()).toHaveValue("300000");
    expect(posts()).toBe(1);
  });

  it("si al comprobar ya no se puede registrar, dice las dos cosas (CR-2)", async () => {
    await abrir();
    servidor.fijas.set(POST, () => {
      historial = bloqueado("conciliacion_solo_aprobado");
      return json(504);
    });
    await enviar("300000");
    expect(await screen.findByText(NO_REGISTRADA)).toBeInTheDocument();
    expect(texto()).toContain(SOLO_APROBADO);
    sinCampo();
  });

  it("si quedó la factura enviada es un éxito", async () => {
    await abrir();
    servidor.fijas.set(POST, () => {
      registrar();
      return json(504);
    });
    await enviar("300000");
    await screen.findByText("Factura registrada.");
    expect(await campo()).toHaveValue("");
    await waitFor(() => expect(lecturasCotizacion()).toBe(2));
    expect(screen.queryByRole("alert")).toBeNull();
    expect(posts()).toBe(1);
  });

  it("si quedó otra factura es un conflicto", async () => {
    await abrir();
    servidor.fijas.set(POST, () => {
      historial = conItems(item({ id: "r9" }));
      return json(504);
    });
    await enviar("300000");
    expect(await screen.findByRole("alert")).toHaveTextContent(CONFLICTO);
    expect(await campo()).toHaveValue("300000");
    await waitFor(() => expect(lecturasCotizacion()).toBe(2));
    expect(posts()).toBe(1);
  });

  it("si no se puede comprobar, el registro sigue bloqueado hasta comprobar", async () => {
    await abrir();
    await campo();
    falla(POST, 504);
    falla(GET, 500);
    await enviar("300000");
    expect(await screen.findByRole("alert")).toHaveTextContent(SIN_COMPROBAR);
    const registro = await boton("Registrar factura");
    expect(registro).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(registro);
    fireEvent.submit(registro.closest("form")!);
    expect(await campo()).toHaveAttribute("readonly");
    expect(posts()).toBe(1);
    // Vuelve a fallar: sigue bloqueado, se vuelve a anunciar una vez y el foco no se pierde.
    await userEvent.click(await boton("Comprobar de nuevo"));
    await waitFor(() => expect(gets()).toBe(3));
    expect(await screen.findAllByText(SIN_COMPROBAR)).toHaveLength(1);
    focoFuera();
    leeBien();
    await userEvent.click(await boton("Comprobar de nuevo"));
    expect(await screen.findByText(NO_REGISTRADA)).toBeInTheDocument();
    focoFuera();
    expect(await boton("Registrar factura")).not.toHaveAttribute("aria-disabled");
    expect(posts()).toBe(1);
  });
});

describe("Respuestas tardías y registro en curso (A-19)", () => {
  it("lo de un trámite no se pinta en otro", async () => {
    crearOtro();
    const lectura = enEspera(GET);
    const { rerender } = await abrir();
    await waitFor(() => expect(gets()).toBe(1));
    await verOtro(rerender);
    await campo();
    await lectura.responder(json(200, conItems(item({ invoiceAmountCop: 999_111 }))));
    expect(texto()).toContain(SIN_FACTURA);
    expect(texto()).not.toContain("999.111");
  });

  it("lo de una empresa no se pinta en otra", async () => {
    const lectura = enEspera(GET);
    const { rerender } = await abrir();
    await waitFor(() => expect(gets()).toBe(1));
    leeBien();
    rerender(elemento({ tenantId: "ten-8" }));
    await campo();
    await lectura.responder(json(200, conItems(item({ invoiceAmountCop: 999_111 }))));
    expect(texto()).toContain(SIN_FACTURA);
    expect(texto()).not.toContain("999.111");
  });

  it("un registro que termina con otro trámite a la vista no se pinta ni relee nada allí", async () => {
    crearOtro();
    const { rerender } = await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await verOtro(rerender);
    await campo();
    const lecturas = () => servidor.contar("GET", `${OTRO}/quote`) + lecturasCotizacion();
    const antes = lecturas();
    await responder(json(201, conItems(item({ invoiceAmountCop: 300_000 }))));
    expect(texto()).toContain(SIN_FACTURA);
    expect(texto()).not.toContain("Factura registrada.");
    expect(lecturas()).toBe(antes);
  });

  it("un registro que termina con otra empresa a la vista no se pinta ni relee nada allí", async () => {
    const { rerender } = await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    rerender(elemento({ tenantId: "ten-8" }));
    await waitFor(() => expect(gets()).toBe(2));
    await campo();
    const antes = lecturasCotizacion();
    await responder(json(201, conItems(item({ invoiceAmountCop: 300_000 }))));
    expect(texto()).toContain(SIN_FACTURA);
    expect(texto()).not.toContain("Factura registrada.");
    expect(lecturasCotizacion()).toBe(antes);
  });

  it("cambiar de pestaña no repite el POST y al volver sigue la espera", async () => {
    await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await ir(/Documentos/);
    await ir(/Cotización/);
    expect(await boton("Registrando…")).toBeInTheDocument();
    expect(await campo()).toHaveValue("300.000");
    await responder(json(201, conItems(item({ invoiceAmountCop: 300_000 }))));
    expect(await screen.findByText("Factura registrada.")).toBeInTheDocument();
    expect(posts()).toBe(1);
  });
});

describe("Registro que falla sin la sección a la vista (CR-1)", () => {
  const salir = () => ir(/Documentos/);
  const volver = () => ir(/Cotización/);

  it("al volver avisa una vez, con lo escrito y sin otro POST", async () => {
    await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await salir();
    await responder(json(500));
    await volver();
    expect(await within(await esperarTarjeta()).findByRole("alert")).toHaveTextContent(GENERICO);
    expect(await campo()).toHaveValue("300.000");
    expect([gets(), posts()]).toEqual([2, 1]);
    expect(await boton("Registrar factura")).not.toHaveAttribute("aria-disabled");
    await salir();
    await volver();
    expect(await campo()).toHaveValue("");
    expect(texto()).not.toContain(GENERICO);
  });

  it("si al volver no se puede leer, el aviso espera a la lectura", async () => {
    await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await salir();
    await responder(json(500));
    falla(GET, 500);
    await volver();
    await screen.findByText(ERROR_LECTURA);
    leeBien();
    await userEvent.click(within(tarjeta()).getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText(GENERICO)).toBeInTheDocument();
    expect(await campo()).toHaveValue("300.000");
  });

  it("un conflicto cuya relectura falló también se explica al volver", async () => {
    await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await salir();
    falla(GET, 500);
    await responder(json(409, { error: "conflicto_concurrencia" }));
    leeBien();
    await volver();
    expect(await screen.findByText(CONFLICTO)).toBeInTheDocument();
    expect(await campo()).toHaveValue("300.000");
  });

  it("504 sin poder comprobar: al volver comprueba, y si no puede sigue bloqueado", async () => {
    await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    await salir();
    falla(GET, 500);
    await responder(json(504));
    await volver();
    expect(await screen.findByText(SIN_COMPROBAR)).toBeInTheDocument();
    expect(await boton("Registrar factura")).toHaveAttribute("aria-disabled", "true");
    expect(await campo()).toHaveValue("300.000");
    // La factura sí había quedado.
    historial = conItems(item({ id: "r9", invoiceAmountCop: 300_000 }));
    leeBien();
    await userEvent.click(await boton("Comprobar de nuevo"));
    expect(await screen.findByText("Factura registrada.")).toBeInTheDocument();
    expect(await campo()).toHaveValue("");
    expect(posts()).toBe(1);
  });

  it("solo vuelve en su trámite y su empresa, y no se guarda en el navegador", async () => {
    crearOtro();
    const { rerender } = await abrir();
    const { responder } = enEspera(POST);
    await enviar("300000");
    rerender(elemento({ open: false }));
    await responder(json(500));
    expect(JSON.stringify([{ ...localStorage }, { ...sessionStorage }])).not.toMatch(/300.?000/);

    rerender(elemento({ tenantId: "ten-8" }));
    await volver();
    expect(await campo()).toHaveValue("");
    expect(texto()).not.toContain(GENERICO);
    await verOtro(rerender);
    expect(await campo()).toHaveValue("");
    expect(texto()).not.toContain(GENERICO);

    rerender(elemento());
    await volver();
    expect(await screen.findByText(GENERICO)).toBeInTheDocument();
    expect(await campo()).toHaveValue("300.000");
    expect(posts()).toBe(1);
  });
});

describe("Disposición (A-21, en lo que jsdom permite)", () => {
  it("dos tarjetas hermanas que conservan su altura", async () => {
    await abrir();
    await campo();
    expect(tarjeta().parentElement).toBe(screen.getByRole("region", { name: "Cotización" }).parentElement);
    expect(tarjeta()).toHaveClass("h-auto!");
  });
});
