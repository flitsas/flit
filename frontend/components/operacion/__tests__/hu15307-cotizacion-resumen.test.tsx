// HU #15307 — la cotización en el Resumen del asistente (spec-ui-f5-cotizacion §2). Cliente real sobre un `fetch` simulado.
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import {
  cotizacion,
  crearServidorCotizacion,
  entrarCon,
  json,
  rubro,
  rutaCotizacion,
} from "@/components/cotizacion/__tests__/servidor-cotizacion";
import { setActiveTramitesTenant } from "@/lib/api/tramites-client";
import { FirmaFurStep } from "../FirmaFurStep";
import { TramiteWizard } from "../TramiteWizard";
import { familiaDelTipo } from "../wizardCapabilities";
import { WizardReadOnlyProvider } from "../WizardReadOnlyContext";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  usePathname: () => "/tramites",
  useSearchParams: () => new URLSearchParams(),
}));
vi.setConfig({ testTimeout: 15_000 });

const TRAMITE = "/api/v1/tramites/instances/inst-1";
const RUTA = rutaCotizacion();
let servidor: ReturnType<typeof crearServidorCotizacion>;

const detalle = (status = "borrador") => ({
  id: "inst-1",
  referenceNumber: "TR-1",
  status,
  procedureTypeId: "t2",
  tenantId: "ten-1",
  draftFinalizedAt: null,
  currentStep: "fur",
  fieldValues: [],
  statusHistory: [],
  actors: [],
});

beforeEach(() => {
  servidor = crearServidorCotizacion();
  servidor.fijas.set(`GET ${TRAMITE}`, () => json(200, detalle()));
  for (const lista of ["actors", "prenda", "attachments", "firmas", "participantes"]) {
    servidor.fijas.set(`GET ${TRAMITE}/${lista}`, () => json(200, []));
  }
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => {
  entrarCon();
  setActiveTramitesTenant(undefined);
  vi.unstubAllGlobals();
});

const sinCeldaUsada = () => {
  const matriz = cotizacion().matrix!;
  return { ...matriz, rows: matriz.rows.map((r) => ({ ...r, cells: r.cells.map((c) => ({ ...c, used: false })) })) };
};
const montar = (readOnly = false, estadoInicial?: "borrador") =>
  render(
    <WizardReadOnlyProvider readOnly={readOnly}>
      <FirmaFurStep instanceId="inst-1" modalidad="traspaso" familia="TRASPASO" estadoInicial={estadoInicial} />
    </WizardReadOnlyProvider>,
  );
const bloque = () => screen.findByTestId("cotizacion-tramite-panel");
const antes = (a: Element, b: Element) => Boolean(a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING);

describe("Cotización en el Resumen", () => {
  it("va abierta, tras el expediente y antes de la cronología (A-27)", async () => {
    montar();
    const panel = await bloque();
    const titulo = within(panel).getByRole("heading", { level: 3, name: "Cotización" });
    expect(within(titulo).getByRole("button")).toHaveAttribute("aria-expanded", "true");
    const visor = screen.getByRole("heading", { name: "Documentos cargados" });
    expect(antes(visor, panel)).toBe(true);
    expect(antes(panel, await screen.findByText("Expediente — Trazabilidad cronológica"))).toBe(true);
    // Hermana directa del resumen, no una de sus celdas.
    expect(panel.parentElement).toContainElement(visor);
  });

  it("abrir el Resumen no cotiza (A-15)", async () => {
    montar();
    expect(await within(await bloque()).findByRole("button", { name: "Cotizar" })).toBeEnabled();
    expect([servidor.contar("GET", RUTA), servidor.contar("POST", RUTA)]).toEqual([1, 0]);
  });

  it("cotiza y muestra los títulos en nivel 4 y la fila del tipo de trámite", async () => {
    servidor.estado.proxima = { matrix: sinCeldaUsada() };
    montar();
    const panel = await bloque();
    await userEvent.click(await within(panel).findByRole("button", { name: "Cotizar" }));
    expect(await within(panel).findByRole("heading", { level: 4, name: "Total estimado" })).toHaveFocus();
    expect(within(panel).getByRole("button", { name: "Ver los demás trámites (1)" })).toBeInTheDocument();
  });

  it("plegar y desplegar conserva la cotización sin volver a leer", async () => {
    servidor.estado.vigentes.set("inst-1", cotizacion());
    montar();
    const panel = await bloque();
    await within(panel).findByText("Total estimado");
    await userEvent.click(within(panel).getByRole("button", { name: "Contraer Cotización" }));
    await userEvent.click(within(panel).getByRole("button", { name: "Expandir Cotización" }));
    expect(within(panel).getByText("Total estimado")).toBeVisible();
    expect(servidor.contar("GET", RUTA)).toBe(1);
  });

  it("en solo lectura o fuera de borrador no ofrece cotizar (A-24)", async () => {
    const { unmount } = montar(true);
    await screen.findByText("Este trámite no tiene cotización.");
    expect(screen.queryByRole("button", { name: "Cotizar" })).toBeNull();
    unmount();
    servidor.fijas.set(`GET ${TRAMITE}`, () => json(200, detalle("rechazado")));
    montar();
    await screen.findByText("Este trámite no tiene cotización.");
    expect(screen.queryByRole("button", { name: "Cotizar" })).toBeNull();
  });
});

describe("Mientras no se conoce el detalle", () => {
  it.each<[string, () => Response | Promise<Response>]>([
    ["mientras carga", () => new Promise<Response>(() => {})],
    ["si falla", () => json(500)],
  ])("%s, vale el estado que ya conoce el asistente", async (_n, respuesta) => {
    servidor.fijas.set(`GET ${TRAMITE}`, respuesta);
    montar(false, "borrador");
    expect(await within(await bloque()).findByRole("button", { name: "Cotizar" })).toBeEnabled();
    expect(screen.queryByText("Este trámite no tiene cotización.")).toBeNull();
    expect(servidor.contar("GET", RUTA)).toBe(1);
  });
});

describe("Cotización en el asistente", () => {
  const abrir = (modalidad: string, canSubmit = false) => {
    const paso = (index: number, key: string, label: string) => ({ index, key, label, status: "complete", reasons: [] });
    servidor.fijas.set(`GET ${TRAMITE}/wizard`, () =>
      json(200, {
        modalidad,
        tipologiaCodigo: "TRASPASO_STANDARD",
        totalSteps: 2,
        canSubmit,
        blockers: [],
        status: "borrador",
        allowedTransitions: ["anulado", "preparado"],
        persistedCurrentStep: "fur",
        steps: [paso(0, "consulta", "Consulta"), paso(1, "fur", "FUR")],
      }),
    );
    return render(
      <ToastProvider>
        <TramiteWizard existingInstanceId="inst-1" onExit={() => {}} />
      </ToastProvider>,
    );
  };

  it("el asistente pasa la familia: quien puede crearla ve Cotizar", async () => {
    entrarCon("traspasos.read", "traspasos.create");
    abrir("TRASPASO");
    expect(await within(await bloque()).findByRole("button", { name: "Cotizar" })).toBeEnabled();
  });

  it("GET y POST llevan la empresa activa del asistente (A-26)", async () => {
    setActiveTramitesTenant("ten-1");
    abrir("TRASPASO");
    await userEvent.click(await within(await bloque()).findByRole("button", { name: "Cotizar" }));
    await screen.findByText("Cotización actualizada.");
    const propias = servidor.llamadas.filter((l) => l.ruta === RUTA);
    expect(propias.map((l) => [l.metodo, l.tenant])).toEqual([
      ["GET", "ten-1"],
      ["POST", "ten-1"],
    ]);
  });

  it("el asistente pasa el estado que conoce: Cotizar no espera al detalle", async () => {
    let lecturas = 0;
    // La primera es la del asistente; la segunda, la del Resumen, no llega.
    servidor.fijas.set(`GET ${TRAMITE}`, () =>
      ++lecturas === 1 ? json(200, detalle()) : new Promise<Response>(() => {}),
    );
    abrir("TRASPASO");
    expect(await within(await bloque()).findByRole("button", { name: "Cotizar" })).toBeEnabled();
    expect(lecturas).toBeGreaterThan(1);
  });

  it("y quien solo crea otra familia, no (A-24)", async () => {
    entrarCon("traspasos.read", "matriculas.create");
    abrir("TRASPASO");
    await within(await bloque()).findByText("Este trámite no tiene cotización.");
    expect(screen.queryByRole("button", { name: "Cotizar" })).toBeNull();
  });

  it("los comparendos no cambian los botones de radicar (A-10)", async () => {
    abrir("TRASPASO", true);
    await within(await bloque()).findByRole("button", { name: "Cotizar" });
    const pie = () =>
      screen
        .getAllByRole<HTMLButtonElement>("button")
        .filter((b) => /Radicar|Enviar|Preparar|Guardar|Finalizar/.test(b.textContent ?? ""))
        .map((b) => [b.textContent, b.disabled]);
    const sinCotizar = pie();
    expect(sinCotizar.length).toBeGreaterThan(0);
    servidor.estado.proxima = {
      hasFines: true,
      lines: cotizacion().lines.map((l) => (l.concept === "fines" ? rubro("fines", { amountCop: 500_000 }) : l)),
    };
    await userEvent.click(within(await bloque()).getByRole("button", { name: "Cotizar" }));
    await screen.findByText("Hay comparendos pendientes. El trámite no procede hasta pagarlos.");
    expect(pie()).toEqual(sinCotizar);
    // Cotizar no escribe nada más del trámite, tampoco la venta (A-33).
    expect(servidor.llamadas.filter((l) => l.metodo !== "GET" && /commercial|submit|quote/.test(l.ruta)).map((l) => l.ruta)).toEqual([RUTA]);
  });

  it.each([
    ["TRASPASO", "TRASPASO"],
    ["traspaso", "TRASPASO"],
    ["matricula_inicial", "MATRICULAS"],
    ["MATRICULAS", "MATRICULAS"],
    ["OTROS", "OTROS"],
  ] as const)("la modalidad %s es de la familia %s", (modalidad, familia) => {
    expect(familiaDelTipo(modalidad)).toBe(familia);
  });
});
