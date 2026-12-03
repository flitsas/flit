import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { AuditoriaDictamen, PanelAuditoriaDictamen } from "@/components/backoffice/AuditoriaDictamen";
import type { VersionDictamen } from "@/lib/backoffice/api";
import { EMPRESA_A, LOTE, llamadas, simularApi } from "@/lib/backoffice/__tests__/datos";

// Uso de ejemplo: <AuditoriaDictamen diagnosticoId={id} vehiculoId={vid} empresa={empresa} /> (solo backoffice, D6) pide
// GET /backoffice/diagnosticos/{id}/vehiculos/{vid}/dictamen/versiones?empresa= y lista las versiones de la más nueva a
// la más vieja con origen, usuario, motivo, fecha, alertamientos agregados/editados y eliminados, y la marca «Superado por
// recálculo» (D7). Cuatro estados: cargando, error con Reintentar, vacío y lleno.

const VEHICULO = "vehiculo-1";
const PATH = `/backoffice/diagnosticos/${LOTE}/vehiculos/${VEHICULO}/dictamen/versiones`;
const RUTA = `GET ${PATH}`;

const automatica: VersionDictamen = {
  version: 3,
  veredicto: "BLOQUEADO",
  origen: "AUTOMATICO",
  usuario: null,
  motivo: null,
  en: "2026-11-10T14:00:00+00:00",
  superado_por_recalculo: false,
  alertamientos: [{ codigo: "SOAT_NO_VIGENTE", texto: "El SOAT no está vigente.", efecto: "BLOQUEA", fuente: "RUNT", ajuste: null }],
  eliminados: [],
};
const ajuste: VersionDictamen = {
  version: 4,
  veredicto: "VIABLE",
  origen: "AJUSTE_FLIT",
  usuario: { id: "00000000-0000-7000-8000-0000000000f5", nombre: "Soporte de prueba" },
  motivo: "Soporte verificó el SOAT con la aseguradora",
  en: "2026-11-11T09:30:00+00:00",
  superado_por_recalculo: true,
  alertamientos: [{ codigo: "AJUSTE_FLIT", texto: "SOAT renovado, pendiente de reflejarse en RUNT.", efecto: "ADVIERTE", fuente: "RUNT", ajuste: "AGREGADO" }],
  eliminados: [{ codigo: "SOAT_NO_VIGENTE", texto: "El SOAT no está vigente.", efecto: "BLOQUEA", fuente: "RUNT" }],
};

const montar = () => render(<AuditoriaDictamen diagnosticoId={LOTE} vehiculoId={VEHICULO} empresa={EMPRESA_A} />);

describe("HU14562 AC47 auditoría de versiones del dictamen (solo backoffice)", () => {
  it("pide las versiones con ?empresa= y las muestra en orden descendente con origen, usuario, motivo y fecha", async () => {
    const api = simularApi({ [RUTA]: () => Response.json({ versiones: [automatica, ajuste] }) });
    montar();
    const lista = await screen.findByRole("list", { name: "Versiones del dictamen" });
    const items = within(lista).getAllByRole("listitem", { name: /^Versión/ });
    expect(items.map((i) => i.getAttribute("aria-label"))).toEqual(["Versión 4", "Versión 3"]);
    expect(items[0]).toHaveTextContent("Ajuste FLIT");
    expect(items[0]).toHaveTextContent("Soporte de prueba");
    expect(items[0]).toHaveTextContent("Soporte verificó el SOAT con la aseguradora");
    expect(items[0]).toHaveTextContent("11/11/2026");
    expect(items[1]).toHaveTextContent("Automático");
    expect(new URL(String(llamadas(api, "GET", PATH)[0][0]), "http://localhost").searchParams.get("empresa")).toBe(EMPRESA_A);
  });

  it("muestra los alertamientos agregados o editados y los eliminados, y «Superado por recálculo»", async () => {
    simularApi({ [RUTA]: () => Response.json({ versiones: [ajuste, automatica] }) });
    montar();
    const v4 = await screen.findByRole("listitem", { name: "Versión 4" });
    expect(within(v4).getByText("Superado por recálculo")).toBeInTheDocument();
    expect(within(v4).getByRole("list", { name: "Alertamientos de la versión 4" })).toHaveTextContent("Agregado");
    expect(within(v4).getByRole("list", { name: "Eliminados en la versión 4" })).toHaveTextContent("El SOAT no está vigente.");
  });

  it("vacío: sin versiones", async () => {
    simularApi({ [RUTA]: () => Response.json({ versiones: [] }) });
    montar();
    expect(await screen.findByText("Este vehículo aún no tiene dictamen.")).toBeInTheDocument();
  });

  it("error con Reintentar que vuelve a pedir", async () => {
    let n = 0;
    const api = simularApi({ [RUTA]: () => (n++ === 0 ? new Response(null, { status: 503 }) : Response.json({ versiones: [automatica] })) });
    montar();
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("listitem", { name: "Versión 3" })).toBeInTheDocument();
    expect(llamadas(api, "GET", PATH)).toHaveLength(2);
  });

  it("cargando: anuncia la carga", () => {
    simularApi({ [RUTA]: () => new Promise<Response>(() => {}) });
    montar();
    expect(screen.getByRole("status", { name: /cargando/i })).toBeInTheDocument();
  });
});

// AP-8 (security-fase3 SF-6): el aviso de error no muestra el mensaje del servidor.
const SECRETO_AP8 = "Npgsql detalle interno 23514 en diagnostico.consultas";

describe("AuditoriaDictamen — AP-8: texto fijo en el error", () => {
  it("400 con mensaje del servidor: aviso con texto fijo y Reintentar", async () => {
    simularApi({ [RUTA]: () => Response.json({ code: "OTRO_ERROR", error: SECRETO_AP8 }, { status: 400 }) });
    montar();
    const aviso = await screen.findByRole("alert");
    expect(aviso).toHaveTextContent("Intenta de nuevo en un momento.");
    expect(aviso).not.toHaveTextContent(SECRETO_AP8);
    expect(within(aviso).getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });
});

const montarPanel = () =>
  render(<PanelAuditoriaDictamen titulo="Auditoría del dictamen · TST001" onCerrar={() => {}} diagnosticoId={LOTE} vehiculoId={VEHICULO} empresa={EMPRESA_A} />);

describe("Auditoría del dictamen — PDF de las versiones (Feature B, oleada 5)", () => {
  // Como en PanelDeudaSaneamiento: jsdom no sabe crear un objectURL del Blob de la respuesta; se simula la descarga.
  beforeEach(() => {
    Object.defineProperty(URL, "createObjectURL", { value: vi.fn(() => "blob:prueba"), configurable: true });
    Object.defineProperty(URL, "revokeObjectURL", { value: vi.fn(), configurable: true });
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
  });

  it("con versiones, el botón va sobre la lista y pide el PDF con ?empresa=", async () => {
    const api = simularApi({
      [RUTA]: () => Response.json({ versiones: [ajuste, automatica] }),
      [`${RUTA}/pdf`]: () => new Response("%PDF", { headers: { "Content-Disposition": 'attachment; filename="versiones-dictamen-ABC123.pdf"' } }),
    });
    montarPanel();
    const lista = await screen.findByRole("list", { name: "Versiones del dictamen" });
    const b = screen.getByRole("button", { name: "Descargar PDF de las versiones del dictamen" });
    // MENOR 8w: en el pie del panel, no en una fila sobre la lista.
    expect(lista.parentElement).not.toContainElement(b);
    fireEvent.click(b);
    expect(await screen.findByText("Descarga iniciada: versiones-dictamen-ABC123.pdf")).toBeInTheDocument();
    expect(new URL(String(llamadas(api, "GET", `${PATH}/pdf`)[0][0]), "http://localhost").searchParams.get("empresa")).toBe(EMPRESA_A);
  });

  it("sin versiones no hay botón; un 403 con solo código dice que falta permiso", async () => {
    simularApi({ [RUTA]: () => Response.json({ versiones: [] }) });
    const { unmount } = montarPanel();
    await screen.findByText("Este vehículo aún no tiene dictamen.");
    expect(screen.queryByRole("button", { name: /descargar pdf/i })).toBeNull();
    unmount();
    simularApi({ [RUTA]: () => Response.json({ versiones: [automatica] }), [`${RUTA}/pdf`]: () => Response.json({ code: "SIN_PERMISO", error: "SIN_PERMISO" }, { status: 403 }) });
    montarPanel();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No tienes permiso para descargar este PDF.");
  });
});

describe("Auditoría del dictamen — 5xx del PDF (REX)", () => {
  beforeEach(() => {
    Object.defineProperty(URL, "createObjectURL", { value: vi.fn(() => "blob:prueba"), configurable: true });
  });
  it("un 502 con title en inglés no se muestra: sale el texto del botón en español", async () => {
    simularApi({ [RUTA]: () => Response.json({ versiones: [automatica] }), [`${RUTA}/pdf`]: () => Response.json({ title: "Bad Gateway" }, { status: 502 }) });
    montarPanel();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    const alerta = await screen.findByRole("alert");
    expect(alerta).not.toHaveTextContent(/Bad Gateway/);
    expect(alerta).toHaveTextContent("No se pudo generar el PDF de las versiones del dictamen: fallo al armar el archivo.");
  });
});
