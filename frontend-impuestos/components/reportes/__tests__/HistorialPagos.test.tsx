import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { DialogoHistorialPagos } from "@/components/reportes/Pagos";
import { adaptarHistorialPagos } from "@/lib/flota/api";

// Uso de ejemplo: <DialogoHistorialPagos abierto obligacionId="o1" placa="ABC123" vigencia={2026} empresa={null}
// puedeAnular onCerrar={...} onAnulado={...} />. D21 (HU #14960): GET /gerencial/obligaciones/{obligacionId}/pagos →
// PagoObligacion[] (más reciente primero, anulaciones incluidas) y POST /gerencial/pagos/{pagoId}/anular sin cuerpo
// (409 PAGO_NO_ANULABLE). Datos con placeholders.

const RUTA_HISTORIAL = "/api/v1/impuestos/gerencial/obligaciones/o1/pagos";

const MANUAL = { id: "p2", obligacionId: "o1", fecha: "2026-04-15", monto: 900000, referencia: null, origen: "MANUAL", anulaId: null, registradoPor: "Persona Demo", registradoEn: "2026-04-15T15:00:00Z" };
const PORTAL = { id: "p1", obligacionId: "o1", fecha: "2026-03-01", monto: 450000, referencia: null, origen: "PORTAL", anulaId: null, registradoPor: null, registradoEn: "2026-03-01T15:00:00Z" };
const IMPORTADO_ANULADO = { id: "p0", obligacionId: "o1", fecha: "2026-02-10", monto: 300000, referencia: null, origen: "IMPORTACION", anulaId: null, registradoPor: "Persona Demo", registradoEn: "2026-02-10T15:00:00Z" };
const ANULACION = { id: "a0", obligacionId: "o1", fecha: "2026-02-11", monto: -300000, referencia: null, origen: "ANULACION", anulaId: "p0", registradoPor: "Otra Persona", registradoEn: "2026-02-11T15:00:00Z" };

let historial: unknown[];
let respuestaGet: () => Response;
let respuestaAnular: () => Response;
const llamadas: Array<{ metodo: string; ruta: string; cuerpo: unknown }> = [];

beforeEach(() => {
  llamadas.length = 0;
  historial = [MANUAL, PORTAL, ANULACION, IMPORTADO_ANULADO];
  respuestaGet = () => Response.json(historial);
  respuestaAnular = () => {
    historial = [{ ...MANUAL, id: "a2", origen: "ANULACION", anulaId: "p2", monto: -900000 }, ...historial];
    return Response.json({ ...MANUAL, id: "a2", origen: "ANULACION", anulaId: "p2" });
  };
  vi.stubGlobal(
    "fetch",
    vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(u), "http://app");
      const metodo = init?.method ?? "GET";
      llamadas.push({ metodo, ruta: url.pathname, cuerpo: init?.body ?? null });
      if (metodo === "GET" && url.pathname === RUTA_HISTORIAL) return respuestaGet();
      if (metodo === "POST" && url.pathname === "/api/v1/impuestos/gerencial/pagos/p2/anular") return respuestaAnular();
      return Response.json({}, { status: 404 });
    }),
  );
});
afterEach(() => vi.unstubAllGlobals());

function montar(props: Partial<{ puedeAnular: boolean; onAnulado: () => void }> = {}) {
  const onAnulado = props.onAnulado ?? vi.fn();
  render(
    <DialogoHistorialPagos abierto obligacionId="o1" placa="ABC123" vigencia={2026} empresa={null} puedeAnular={props.puedeAnular ?? true} onCerrar={vi.fn()} onAnulado={onAnulado} />,
  );
  return { onAnulado };
}

describe("adaptarHistorialPagos — contrato PagoObligacion", () => {
  it("una fila por pago: las anulaciones marcan su pago como anulado y no son filas propias; respeta el orden del servidor", () => {
    const filas = adaptarHistorialPagos([MANUAL, PORTAL, ANULACION, IMPORTADO_ANULADO]);
    expect(filas.map((f) => f.id)).toEqual(["p2", "p1", "p0"]);
    expect(filas.map((f) => f.anulado)).toEqual([false, false, true]);
    expect(filas[0]).toMatchObject({ fecha: "2026-04-15", monto: 900000, origen: "MANUAL", registradoPor: "Persona Demo" });
  });

  it("acepta el campo `anulado` del servidor y tolera una respuesta que no es lista", () => {
    expect(adaptarHistorialPagos([{ ...MANUAL, anulado: true }])[0].anulado).toBe(true);
    expect(adaptarHistorialPagos(null)).toEqual([]);
    expect(adaptarHistorialPagos([{ ...PORTAL, registradoPor: undefined, monto: null }])[0]).toMatchObject({ registradoPor: null, monto: null });
  });
});

describe("D21 — historial de pagos de una obligación", () => {
  it("cargando: anuncia que carga mientras llega el GET", async () => {
    let soltar: (r: Response) => void = () => undefined;
    respuestaGet = () => new Promise<Response>((r) => (soltar = r)) as unknown as Response;
    montar();
    const dialogo = await screen.findByRole("dialog", { name: "Historial de pagos" });
    expect(within(dialogo).getByText("Cargando pagos…")).toHaveAttribute("role", "status");
    soltar(Response.json([]));
    expect(await within(dialogo).findByText("Esta vigencia no tiene pagos registrados.")).toBeInTheDocument();
  });

  it("lleno: una fila por pago con fecha, valor, fuente, quién registró y estado «Anulado»", async () => {
    montar();
    const tabla = await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    const filas = within(tabla).getAllByRole("row").slice(1);
    expect(filas).toHaveLength(3);
    expect(filas[0]).toHaveTextContent("15/04/2026");
    expect(filas[0]).toHaveTextContent(/900\.000/);
    expect(filas[0]).toHaveTextContent("Registrado a mano");
    expect(filas[0]).toHaveTextContent("Persona Demo");
    expect(filas[0]).toHaveTextContent("Vigente");
    expect(filas[1]).toHaveTextContent("Informado por el portal");
    expect(filas[1]).toHaveTextContent("Sin dato");
    expect(filas[2]).toHaveTextContent("Anulado");
    for (const n of ["Fecha de pago", "Valor", "Fuente", "Registrado por", "Estado"]) expect(within(tabla).getByRole("columnheader", { name: n })).toBeInTheDocument();
  });

  it("vacío: texto propio cuando la obligación no tiene pagos", async () => {
    historial = [];
    montar();
    expect(await screen.findByText("Esta vigencia no tiene pagos registrados.")).toBeInTheDocument();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("error: 404 OBLIGACION_NO_ENCONTRADA con su literal; otro error con texto fijo y «Reintentar» vuelve a pedir", async () => {
    respuestaGet = () => Response.json({ code: "OBLIGACION_NO_ENCONTRADA" }, { status: 404 });
    const { unmount } = render(
      <DialogoHistorialPagos abierto obligacionId="o1" placa="ABC123" vigencia={2026} empresa={null} puedeAnular onCerrar={vi.fn()} onAnulado={vi.fn()} />,
    );
    expect(await screen.findByText("La vigencia no existe en el libro.")).toBeInTheDocument();
    unmount();

    respuestaGet = () => Response.json({}, { status: 500 });
    montar();
    expect(await screen.findByText("No se pudo cargar el historial de pagos. Intenta de nuevo.")).toBeInTheDocument();
    respuestaGet = () => Response.json(historial);
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" })).toBeInTheDocument();
    expect(llamadas.filter((l) => l.metodo === "GET")).toHaveLength(3);
  });

  it("«Anular pago» solo en filas no anuladas que no son del portal, y solo con el permiso", async () => {
    montar();
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    const botones = screen.getAllByRole("button", { name: /^Anular pago/ });
    expect(botones).toHaveLength(1);
    expect(botones[0]).toHaveAccessibleName("Anular pago del 15/04/2026");
  });

  it("sin impuestos.gerencial.pagos.registrar no hay «Anular pago»", async () => {
    montar({ puedeAnular: false });
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    expect(screen.queryByRole("button", { name: /^Anular pago/ })).toBeNull();
  });

  it("anular: diálogo de confirmación propio (foco en Cancelar), POST sin cuerpo, recarga el historial y avisa al padre", async () => {
    const confirmar = vi.spyOn(window, "confirm");
    const { onAnulado } = montar();
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    fireEvent.click(screen.getByRole("button", { name: "Anular pago del 15/04/2026" }));
    const confirmacion = await screen.findByRole("dialog", { name: "Anular pago" });
    expect(confirmar).not.toHaveBeenCalled();
    expect(within(confirmacion).getByRole("button", { name: "Cancelar" })).toHaveFocus();
    expect(confirmacion).toHaveTextContent("ABC123");
    fireEvent.click(within(confirmacion).getByRole("button", { name: "Anular pago" }));
    await waitFor(() => expect(onAnulado).toHaveBeenCalledTimes(1));
    const post = llamadas.find((l) => l.metodo === "POST");
    expect(post).toEqual({ metodo: "POST", ruta: "/api/v1/impuestos/gerencial/pagos/p2/anular", cuerpo: null });
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Anular pago" })).toBeNull());
    const tabla = await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    expect(within(tabla).getAllByRole("row")[1]).toHaveTextContent("Anulado");
    expect(llamadas.filter((l) => l.metodo === "GET")).toHaveLength(2);
    const aviso = screen.getByText("Pago anulado.");
    expect(aviso).toHaveFocus();
    expect(aviso.closest("[aria-live]")).toHaveAttribute("aria-atomic", "true");
  });

  it("409 PAGO_NO_ANULABLE: el literal en la confirmación, que no se cierra, y no avisa al padre", async () => {
    respuestaAnular = () => Response.json({ code: "PAGO_NO_ANULABLE" }, { status: 409 });
    const { onAnulado } = montar();
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    fireEvent.click(screen.getByRole("button", { name: "Anular pago del 15/04/2026" }));
    const confirmacion = await screen.findByRole("dialog", { name: "Anular pago" });
    fireEvent.click(within(confirmacion).getByRole("button", { name: "Anular pago" }));
    expect(await within(confirmacion).findByRole("alert")).toHaveTextContent("Este pago no se puede anular.");
    expect(onAnulado).not.toHaveBeenCalled();
  });

  it("Cancelar cierra solo la confirmación y no llama a la API", async () => {
    montar();
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    fireEvent.click(screen.getByRole("button", { name: "Anular pago del 15/04/2026" }));
    const confirmacion = await screen.findByRole("dialog", { name: "Anular pago" });
    fireEvent.click(within(confirmacion).getByRole("button", { name: "Cancelar" }));
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Anular pago" })).toBeNull());
    expect(screen.getByRole("dialog", { name: "Historial de pagos" })).toBeInTheDocument();
    expect(llamadas.some((l) => l.metodo === "POST")).toBe(false);
  });

  it("Escape con la confirmación abierta cierra solo la confirmación", async () => {
    montar();
    await screen.findByRole("table", { name: "Historial de pagos ABC123 2026" });
    fireEvent.click(screen.getByRole("button", { name: "Anular pago del 15/04/2026" }));
    await screen.findByRole("dialog", { name: "Anular pago" });
    fireEvent.keyDown(document.activeElement ?? document.body, { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Anular pago" })).toBeNull());
    expect(screen.getByRole("dialog", { name: "Historial de pagos" })).toBeInTheDocument();
  });
});
