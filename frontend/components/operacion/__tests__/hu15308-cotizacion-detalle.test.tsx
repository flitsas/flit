// HU #15308 — la cotización en el detalle del trámite (spec-ui-f5-cotizacion §2). Cliente real sobre un `fetch` simulado.
import { render, screen, waitFor, within } from "@testing-library/react";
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
import type { ProcedureFamily } from "@/lib/api/types/procedure-parametrization";
import type { InstanceSummary } from "@/lib/api/types/procedure-runtime";
import { COPY_SECCION_FUERA_DE_ALCANCE } from "@/lib/tramites/network-scope";
import { DetalleStepper } from "../detalle/DetalleStepper";
import { TramiteDetalleModal, type TramiteDetalleModalProps } from "../TramiteDetalleModal";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));
vi.mock("@/components/tramites/mensajes/TramiteMuroMensajesCard", () => ({ TramiteMuroMensajesCard: () => null }));
vi.setConfig({ testTimeout: 15_000 });

const TRAMITE = "/api/v1/tramites/instances/inst-1";
const RUTA = rutaCotizacion();
let servidor: ReturnType<typeof crearServidorCotizacion>;

const fila = (over: Partial<InstanceSummary> = {}) =>
  ({
    id: "inst-1",
    referenceNumber: "TR-1",
    modalidad: "TRASPASO",
    estado: "borrador",
    placa: null,
    createdAt: "2026-04-18T08:00:00Z",
    tenantId: "ten-1",
    ...over,
  }) as InstanceSummary;

beforeEach(() => {
  servidor = crearServidorCotizacion();
  servidor.fijas.set(`GET ${TRAMITE}`, () =>
    json(200, { id: "inst-1", status: servidor.estado.tramites.get("inst-1"), procedureTypeId: "t1", fieldValues: [], statusHistory: [], actors: [] }),
  );
  servidor.fijas.set(`GET ${TRAMITE}/attachments`, () => json(200, []));
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => {
  entrarCon();
  vi.unstubAllGlobals();
});

const elemento = (extra: Partial<TramiteDetalleModalProps> = {}) => (
  <TramiteDetalleModal open instanceId="inst-1" item={fila()} onClose={() => undefined} {...extra} />
);
const ir = async (nombre: RegExp) => userEvent.click(await screen.findByRole("tab", { name: nombre }));
const abrir = async (extra: Partial<TramiteDetalleModalProps> = {}) => {
  const vista = render(elemento(extra));
  await ir(/Cotización/);
  return vista;
};
const tarjeta = () => screen.getByRole("region", { name: "Cotización" });

describe("La pestaña Cotización", () => {
  it.each<[ProcedureFamily, number]>([
    ["TRASPASO", 6],
    ["MATRICULAS", 5],
    ["OTROS", 5],
  ])("en %s va antes de Expediente y sin marca de hecha (A-28)", async (modalidad, cuantos) => {
    render(elemento({ item: fila({ modalidad, estado: "aprobado" }) }));
    const tabs = await screen.findAllByRole("tab");
    expect(tabs).toHaveLength(cuantos);
    expect(tabs.at(-2)).toHaveAccessibleName(`Paso ${cuantos - 1}: Cotización`);
    expect(tabs.at(-1)).toHaveAccessibleName(/expediente/i);
    const estados = tabs.map((t) => t.closest("[data-estado]")?.getAttribute("data-estado"));
    expect(estados.at(-2)).toBe("pendiente");
    expect(estados.slice(0, -2).every((e) => e === "hecho")).toBe(true);
  });

  it("muestra la cotización con títulos de nivel 5, sin cotizar (A-15)", async () => {
    const matriz = cotizacion().matrix!;
    const rows = matriz.rows.map((r) => ({ ...r, cells: r.cells.map((c) => ({ ...c, used: false })) }));
    servidor.estado.vigentes.set("inst-1", cotizacion({ matrix: { ...matriz, rows } }));
    await abrir();
    expect(await within(tarjeta()).findByRole("heading", { level: 5, name: "Total estimado" })).toBeInTheDocument();
    // Sin celda usada, la fila del trámite sale de su tipo.
    expect(within(tarjeta()).getByRole("button", { name: "Ver los demás trámites (1)" })).toBeInTheDocument();
    expect([servidor.contar("GET", RUTA), servidor.contar("POST", RUTA)]).toEqual([1, 0]);
  });

  it("antes de abrirla no se lee", async () => {
    render(elemento());
    await screen.findAllByRole("tab");
    expect(servidor.contar("GET", RUTA)).toBe(0);
  });

  it("la conciliación vigente se ve junto al rubro del organismo (A-13)", async () => {
    servidor.estado.vigentes.set(
      "inst-1",
      cotizacion({
        lines: cotizacion().lines.map((l) => (l.concept === "organism" ? rubro("organism", { amountCop: 250_000 }) : l)),
        reconciliation: {
          id: "r1",
          isComparable: true,
          invoiceAmountCop: 260_000,
          quotedOrganismAmountCop: 250_000,
          differenceCop: 10_000,
          reconciledAt: "2026-03-06T15:30:00Z",
        },
      }),
    );
    await abrir();
    const renglon = (await within(tarjeta()).findByText("Organismo de tránsito")).closest("li")!;
    expect(renglon.textContent!.replace(/\s/g, " ")).toContain("Factura $ 260.000. Diferencia +$ 10.000.");
  });

  it("la tarjeta conserva su altura y solo el contenedor se estira", async () => {
    await abrir();
    await within(tarjeta()).findByRole("button", { name: "Cotizar" });
    expect(tarjeta().parentElement).toHaveClass("flex", "flex-col", "gap-4");
    expect(tarjeta().parentElement!.parentElement).toHaveAttribute("role", "tabpanel");
    expect(tarjeta()).toHaveClass("h-auto!");
  });
});

describe("Permisos y empresa", () => {
  it("cotiza con la empresa del trámite (A-26)", async () => {
    await abrir({ tenantId: "ten-9" });
    await userEvent.click(await within(tarjeta()).findByRole("button", { name: "Cotizar" }));
    await within(tarjeta()).findByText("Cotización actualizada.");
    const propias = servidor.llamadas.filter((l) => l.ruta === RUTA);
    expect(propias.map((l) => [l.metodo, l.tenant])).toEqual([
      ["GET", "ten-9"],
      ["POST", "ten-9"],
    ]);
  });

  it("no hay botón en solo lectura, fuera de borrador ni con solo «Ver» (A-24)", async () => {
    const sinCotizar = async () => {
      expect(await within(tarjeta()).findByText("Este trámite no tiene cotización.")).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Cotizar" })).toBeNull();
    };
    const lectura = await abrir({ readOnly: true });
    await sinCotizar();
    lectura.unmount();
    entrarCon("traspasos.read");
    const ver = await abrir();
    await sinCotizar();
    ver.unmount();
    entrarCon();
    // La fila quedó vieja: manda el estado del detalle.
    servidor.estado.tramites.set("inst-1", "entregado");
    await abrir();
    await sinCotizar();
  });

  it("en modo consulta no llama a la API (A-25)", async () => {
    await abrir({ consultaMode: true });
    expect(within(tarjeta()).getByRole("status")).toHaveTextContent(COPY_SECCION_FUERA_DE_ALCANCE);
    expect(within(tarjeta()).queryAllByRole("button")).toHaveLength(0);
    expect(servidor.llamadas.filter((l) => l.ruta === RUTA)).toHaveLength(0);
  });
});

describe("Durante la espera", () => {
  it("cambiar de pestaña y cerrar el modal no repite el POST (A-18)", async () => {
    const espera = pendiente<Response>();
    servidor.fijas.set(`POST ${RUTA}`, () => espera.promesa);
    const { rerender } = await abrir();
    await userEvent.click(await within(tarjeta()).findByRole("button", { name: "Cotizar" }));
    await ir(/Documentos/);
    await ir(/Cotización/);
    expect(await within(tarjeta()).findByRole("button", { name: "Cotizando…" })).toBeInTheDocument();
    rerender(elemento({ open: false }));
    rerender(elemento());
    await ir(/Cotización/);
    expect(await within(tarjeta()).findByRole("button", { name: "Cotizando…" })).toBeInTheDocument();
    espera.resolver(json(200, cotizacion()));
    expect(await within(tarjeta()).findByText("Total estimado")).toBeInTheDocument();
    expect(servidor.contar("POST", RUTA)).toBe(1);
  });
});

describe("DetalleStepper", () => {
  const pasos = (n: number) =>
    Array.from({ length: n }, (_, i) => ({ id: `p${i}`, label: `P${i}`, Icon: () => null, completo: true }));
  const stepper = (n: number, activo: string) => <DetalleStepper pasos={pasos(n)} pasoActivoId={activo} onSelect={() => {}} />;

  it("con seis pasos necesita 900 px; con cinco, los de siempre", () => {
    const { rerender } = render(stepper(6, "p0"));
    expect(screen.getByRole("tablist")).toHaveClass("min-w-[900px]");
    rerender(stepper(5, "p0"));
    expect(screen.getByRole("tablist")).toHaveClass("min-w-[760px]");
  });

  it("lleva la pestaña activa a la vista, solo en horizontal", async () => {
    const mover = vi.fn();
    Element.prototype.scrollIntoView = mover;
    const medir = vi.spyOn(Element.prototype, "getBoundingClientRect").mockImplementation(function (this: Element) {
      const [left, right] = this.id === "detalle-tab-p5" ? [750, 900] : this.id === "detalle-tab-p0" ? [-400, -250] : [0, 300];
      return { left, right } as DOMRect;
    });
    const { container, rerender } = render(stepper(6, "p5"));
    const caja = container.firstElementChild!;
    await waitFor(() => expect(caja.scrollLeft).toBe(600));
    rerender(stepper(6, "p0"));
    expect(caja.scrollLeft).toBe(200);
    expect(mover).not.toHaveBeenCalled();
    medir.mockRestore();
    Reflect.deleteProperty(Element.prototype, "scrollIntoView");
  });
});
