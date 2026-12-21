import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { GrillaLote } from "@/components/tablero/GrillaLote";
import { GrillaBackoffice } from "@/components/backoffice/GrillaBackoffice";
import { VistaDetalleCelda } from "@/components/tablero/DetalleCelda";
import { RespuestaFuente } from "@/components/tablero/RespuestaFuente";
import { LiquidacionesImpuesto } from "@/components/tablero/vistasDetalle/LiquidacionesImpuesto";
import { SeccionesDeuda } from "@/components/saneamiento/SeccionesDeuda";
import { celda, grilla, ID, vehiculo } from "@/lib/tablero/__tests__/datos";
import { EMPRESA_A, LOTE, celdaBo, grillaBo, simularApi as simularApiBo, vehiculoBo } from "@/lib/backoffice/__tests__/datos";
import { deudaCompleta } from "@/components/saneamiento/__tests__/datosDeuda";
import { sesion } from "@/__tests__/configuracion/datos";
import type { DetalleCelda, ResultadoSimitDetalle } from "@/lib/tablero/detalle";
import type { FuenteDeudaSimit } from "@/lib/saneamiento/api";

// Uso de ejemplo (HU #14807): cada tabla de Diagnóstico que mostraba todas sus filas las pagina en el cliente con
// usePaginacionLocal + PaginadorLocal (kit: PageNav y «Filas por página» 10/20/30/50, resumen «Pág. X de Y»).
// Con más de 10 filas: 10 visibles, «Pág. 1 de N», y «Página siguiente» cambia las filas sin navegar ni volver a pedir datos.
// Datos sintéticos (placas TST, documentos inventados).

const h = vi.hoisted(() => ({ push: vi.fn(), replace: vi.fn(), refresh: vi.fn() }));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: h.push, replace: h.replace, refresh: h.refresh }),
  usePathname: () => "/diagnosticos",
  useSearchParams: () => new URLSearchParams(),
}));
vi.mock("@/components/DiagnosticoShell", () => ({
  useSesion: () => ({ sesion: sesion({ backoffice: true, backofficeOperacion: true, llenarConsultas: true }), cargando: false, error: null, recargar: () => {} }),
}));

beforeEach(() => {
  h.push.mockReset();
  h.replace.mockReset();
  h.refresh.mockReset();
});
afterEach(() => vi.unstubAllGlobals());

const cuerpo = (tabla: HTMLElement) => Array.from(tabla.querySelectorAll(":scope > tbody > tr"));
const nav = (nombre: string) => screen.getByRole("navigation", { name: `Paginación de ${nombre}` });
const siguiente = (nombre: string) => fireEvent.click(within(nav(nombre)).getByRole("button", { name: "Página siguiente" }));
const sinNavegar = () => {
  expect(h.push).not.toHaveBeenCalled();
  expect(h.replace).not.toHaveBeenCalled();
  expect(h.refresh).not.toHaveBeenCalled();
};

describe("HU #14807 — tablero: grilla de semáforos (GrillaLote)", () => {
  const vehiculos = Array.from({ length: 12 }, (_, i) => vehiculo(i + 1, [celda(i + 1, "RUNT", "COMPLETADO")]));

  it("con 12 vehículos muestra 10, «Pág. 1 de 2», y siguiente pasa a TST011–TST012 sin navegar", () => {
    render(
      <GrillaLote
        grilla={grilla({ estado: "COMPLETADO", vehiculos })}
        filtro={null}
        puedeReprocesar={false}
        onReprocesada={vi.fn()}
        onErrorReproceso={vi.fn()}
        tituloAccionVehiculo="Reporte"
      />,
    );
    const tabla = screen.getByRole("table", { name: /semáforo de consultas/i });
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(nav("Semáforo de consultas del lote")).getByText("Pág. 1 de 2")).toBeInTheDocument();
    siguiente("Semáforo de consultas del lote");
    expect(cuerpo(tabla).map((tr) => tr.getAttribute("data-vehiculo"))).toEqual(["vehiculo-11", "vehiculo-12"]);
    expect(within(nav("Semáforo de consultas del lote")).getByText("Pág. 2 de 2")).toBeInTheDocument();
    sinNavegar();
  });
});

describe("HU #14807 — backoffice: grilla del lote (GrillaBackoffice)", () => {
  it("con 12 vehículos muestra 10 y siguiente cambia las filas sin volver a pedir la grilla", async () => {
    const vehiculos = Array.from({ length: 12 }, (_, i) => vehiculoBo(i + 1, [celdaBo(i + 1, "RUNT", "COMPLETADO")]));
    const g = grillaBo({ vehiculos, avance: { vehiculos: 12, terminados: 12 } });
    const fetchMock = simularApiBo({ [`GET /backoffice/diagnosticos/${LOTE}/grilla`]: () => Response.json(g) });
    render(<GrillaBackoffice diagnosticoId={LOTE} empresa={EMPRESA_A} />);
    const tabla = await screen.findByRole("table", { name: /semáforo de consultas/i });
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(nav("Semáforo de consultas del lote")).getByText("Pág. 1 de 2")).toBeInTheDocument();
    const pedidas = fetchMock.mock.calls.length;
    siguiente("Semáforo de consultas del lote");
    expect(cuerpo(tabla).map((tr) => tr.getAttribute("data-vehiculo"))).toEqual(["vehiculo-11", "vehiculo-12"]);
    expect(fetchMock.mock.calls.length).toBe(pedidas);
    sinNavegar();
  });
});

describe("HU #14807 — detalle de celda: resoluciones SIMIT (DetalleCelda)", () => {
  it("con 12 resoluciones muestra 10, «Pág. 1 de 2», y siguiente pasa a R-11 y R-12", () => {
    const resultado: ResultadoSimitDetalle = {
      semaforo: null,
      cantidad_comparendos: 0,
      comparendos: [],
      comparendos_truncados: false,
      resoluciones: Array.from({ length: 12 }, (_, i) => ({ numero: `R-${i + 1}`, fecha: "2026-02-03", estado: "ACTIVA", valor: "100000", organismo: "Org B" })),
      cantidad_resoluciones: 12,
    };
    const detalle: DetalleCelda = {
      id: "celda-1",
      vehiculo_id: "vehiculo-1",
      identificador: "TST001",
      nombre_diagnostico: "Lote de prueba",
      fuente: "SIMIT_VEHICULO",
      estado: "COMPLETADO",
      motivo_na: null,
      tipo_error: null,
      dato_obtenido_en: "2026-11-01T15:00:00Z",
      reutilizada: false,
      resultado,
      personas: null,
      respuesta_fuente: null,
    };
    render(<VistaDetalleCelda detalle={detalle} />);
    // La respuesta de la fuente también lista las resoluciones: se mira la del «Resumen SIMIT».
    const resumen = screen.getByRole("region", { name: "Resumen SIMIT" });
    const tabla = within(resumen).getByRole("table", { name: "Resoluciones" });
    const navegacion = within(resumen).getByRole("navigation", { name: "Paginación de Resoluciones" });
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(navegacion).getByText("Pág. 1 de 2")).toBeInTheDocument();
    fireEvent.click(within(navegacion).getByRole("button", { name: "Página siguiente" }));
    expect(cuerpo(tabla).map((tr) => tr.querySelector("td")?.textContent)).toEqual(["R-11", "R-12"]);
    sinNavegar();
  });
});

describe("HU #14807 — detalle de celda: listas de la respuesta de la fuente (RespuestaFuente)", () => {
  it("un arreglo de 12 objetos se pinta en tabla de 10 filas con «Pág. 1 de 2» y siguiente pasa a las dos últimas", () => {
    const registros = Array.from({ length: 12 }, (_, i) => ({ numero: `N-${String(i + 1).padStart(2, "0")}`, detalle: `Detalle ${i + 1}` }));
    render(<RespuestaFuente datos={{ placa: "TST001", registros }} etiqueta="Respuesta de la fuente" />);
    const navegacion = screen.getByRole("navigation", { name: /^Paginación de / });
    const nombre = (navegacion.getAttribute("aria-label") ?? "").replace("Paginación de ", "");
    const tabla = screen.getByRole("table", { name: nombre });
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(navegacion).getByText("Pág. 1 de 2")).toBeInTheDocument();
    siguiente(nombre);
    expect(cuerpo(tabla).map((tr) => tr.querySelector("td")?.textContent)).toEqual(["N-11", "N-12"]);
    sinNavegar();
  });
});

describe("HU #14807 — detalle de impuesto: vigencias pendientes (LiquidacionesImpuesto)", () => {
  it("con 12 vigencias pendientes muestra 10, «Pág. 1 de 2», y siguiente pasa a las dos últimas", () => {
    const vigencias = Array.from({ length: 12 }, (_, i) => ({ anio: 2010 + i, valor: 100000, pagada: false, tiene_liquidacion: false }));
    render(
      <LiquidacionesImpuesto
        diagnosticoId={ID}
        vehiculoId="vehiculo-1"
        identificador="TST001"
        resultado={{ tiene_deuda: true, monto_total: 1200000, vigencias }}
        puedeDescargar={false}
      />,
    );
    const tabla = screen.getByRole("table", { name: "Vigencias pendientes" });
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(nav("Vigencias pendientes")).getByText("Pág. 1 de 2")).toBeInTheDocument();
    siguiente("Vigencias pendientes");
    expect(cuerpo(tabla).map((tr) => tr.querySelector("td")?.textContent)).toEqual(["2020", "2021"]);
    sinNavegar();
  });
});

describe("HU #14807 — saneamiento: comparendos de la deuda (SeccionesDeuda)", () => {
  it("con 12 comparendos muestra 10, «Pág. 1 de 2», y siguiente pasa a C-0011 y C-0012", () => {
    const deuda = deudaCompleta();
    const simit = deuda.fuentes.find((f) => f.fuente === "SIMIT_PROPIETARIO") as FuenteDeudaSimit;
    simit.comparendos = Array.from({ length: 12 }, (_, i) => ({ numero: `C-${String(i + 1).padStart(4, "0")}`, fecha: "2026-01-15", valor: "1000", estado: "Pendiente" }));
    simit.comparendos_truncados = false;
    render(<SeccionesDeuda deuda={deuda} />);
    const tabla = screen.getByRole("table", { name: /^Comparendos de/ });
    const nombre = tabla.getAttribute("aria-label") ?? "";
    expect(cuerpo(tabla)).toHaveLength(10);
    expect(within(nav(nombre)).getByText("Pág. 1 de 2")).toBeInTheDocument();
    siguiente(nombre);
    expect(cuerpo(tabla).map((tr) => tr.querySelector("td")?.textContent)).toEqual(["C-0011", "C-0012"]);
    sinNavegar();
  });
});
