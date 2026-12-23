import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { Gerencial } from "@/components/gerencial/Gerencial";
import type { EstadoSesion } from "@/components/ImpuestosShell";
import { BanderasProvider } from "@/lib/banderas";
import { destinoGerencialViejo } from "@/lib/flota/rutas";
import type { SesionImpuestos } from "@/lib/sesion";

// Uso de ejemplo: /reportes/gerencial (D13). Guarda con impuestos.gerencial.ver; SA sin compañía = «Todas las compañías».
// Estructura del diseño entregado (dashboard_impuestos_flota.html, HU #14960): por vista, historia con cifras dinámicas,
// tarjetas-pregunta, gráficos con «Ver datos» y «Lectura clave». Vistas: Resumen y presupuesto (F7), Descuento informado y
// vencimientos (F8, D6=b), Composición de flota (F9), Auditoría por placa (F10), Proyección 2027 con simulador (G3).
// Filtros compartidos en la URL (F11). Contrato impuestos.v1.yaml 1.5.0. Montos de prueba sin datos reales.

const push = vi.fn();
const replace = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/reportes/gerencial",
  useRouter: () => ({ replace, push, refresh: vi.fn() }),
  useSearchParams: () => busqueda,
}));

let estadoSesion: EstadoSesion;
vi.mock("@/components/ImpuestosShell", () => ({ useSesion: () => estadoSesion }));

function conSesion(permisos: string[], esSuperAdmin = false) {
  const s: SesionImpuestos = {
    usuario: { id: "u-1", nombre: "Persona Demo" },
    empresa: { id: "e-1", nombre: "Compañía Demo" },
    roles: [],
    permisos,
    esSuperAdmin,
    aprovisionamiento: { estado: "LISTO", firmaConfirmada: true },
  };
  estadoSesion = { sesion: s, cargando: false, error: null, recargar: vi.fn() };
}

const ADMIN = ["impuestos.reportes.ver", "impuestos.reportes.exportar", "impuestos.gerencial.ver", "impuestos.gerencial.presupuesto.editar"];
const M = 1_000_000;

let presupuesto: number | null;
let llamadas: URL[];
const puts: Array<{ ruta: string; cuerpo: unknown }> = [];
let proyeccion: () => Response | Promise<Response>;
let kpisCrudos: () => Record<string, unknown>;
let recibos: Array<Record<string, unknown>>;
let auditoriaItems: Array<Record<string, unknown>>;
let auditoriaTotal: number;

const FILA_ABC = {
  id: "o1",
  placa: "ABC123",
  vigencia: 2025,
  departamento: { codigo: "05", nombre: "Antioquia" },
  estado: "PAGADA",
  fuentePago: "INFERIDO",
  reglaCierre: "PAZ_Y_SALVO",
  aperturaEn: "2026-03-01T15:00:00Z",
  cierreEn: "2026-04-20T15:00:00Z",
  aperturaItemId: "E8",
  cierreItemId: "E9",
  totalInicial: 900000,
  totalUltimo: 0,
  valorPagado: 880000,
  impuestoPleno: 1000000,
  avaluo: 50_000_000,
  servicio: "PARTICULAR",
  energia: "HIBRIDO",
  antiguedad: "3",
  diferencia: 120000,
  tipoDiferencia: "AHORRO",
};

function kpis15(): Record<string, unknown> {
  const ejecucion =
    presupuesto === null ? null : { presupuesto, comprometido: 80 * M, porcentaje: (80 * M * 100) / presupuesto, holgura: presupuesto - 80 * M };
  return {
    anio: 2026,
    fechaCorte: "2026-12-10T17:00:00Z",
    totalPlacas: 120,
    sinPresupuesto: presupuesto === null,
    cascada: {
      presupuesto,
      liquidadoPleno: 90 * M,
      liquidado: 80 * M,
      descuentoInformado: 5 * M,
      descuentoCapturado: 4 * M,
      descuentoDisponible: 3 * M,
      pagado: 60 * M,
      pendiente: 20 * M,
      moraRealizada: 2 * M,
      moraEnCurso: 1 * M,
      presupuestoProrrateado: false,
      companiasSinPresupuesto: 0,
    },
    conteoPorEstado: [
      { estado: "PAGADA_CON_DESCUENTO", placas: 50 },
      { estado: "PAGADA", placas: 8 },
      { estado: "PAGADA_CON_MORA", placas: 2 },
      { estado: "PENDIENTE_EN_VENTANA", placas: 12 },
      { estado: "PENDIENTE", placas: 20 },
      { estado: "SIN_OBLIGACION", placas: 5 },
      { estado: "SIN_LIQUIDAR", placas: 20 },
      { estado: "DEUDA_SIN_CUANTIFICAR", placas: 3 },
      { estado: "INDETERMINADA", placas: 0 },
    ],
    deudaSinCuantificar: { vigencias: 4, placas: 3 },
    porDepartamento: [
      { departamento: { codigo: "05", nombre: "Antioquia" }, placas: 40, liquidadoPleno: 30 * M, liquidado: 28 * M, pagado: 20 * M, descuentoCapturado: 2 * M, pendiente: 8 * M },
      { departamento: { codigo: "11", nombre: "Bogotá D.C." }, placas: 80, liquidadoPleno: 60 * M, liquidado: 52 * M, pagado: 40 * M, descuentoCapturado: 2 * M, pendiente: 12 * M },
    ],
    serieMensual: [
      { mes: "2026-01", liquidadoPlenoAcum: 10 * M, pagadoAcum: 4 * M, pagadoInformadoAcum: 3 * M, pagadoInferidoAcum: 1 * M },
      { mes: "2026-02", liquidadoPlenoAcum: 20 * M, pagadoAcum: 12 * M, pagadoInformadoAcum: 9 * M, pagadoInferidoAcum: 3 * M },
    ],
    riesgoInminente: { placas: 12, total: 14_200_000, descuento: 1 * M },
    cobertura: { cubiertas: 63, activas: 120, porcentaje: 52.5 },
    ejecucion,
    costoPromedioPorEnergia: [{ grupo: "COMBUSTION", placas: 100, promedio: 3_150_000 }],
    costoPromedioPorAntiguedad: [{ grupo: "0-2", placas: 30, promedio: 3_400_000 }],
    costoPromedio: 2_900_000,
    kpis: [
      { codigo: "EJECUCION_PRESUPUESTAL", valor: 80, unidad: "PORCENTAJE", mezcla: { porcentajeInformadoORegistrado: 70, porcentajeInferido: 30, vigenciasSinDato: 2 } },
      { codigo: "COSTO_PROMEDIO_VEHICULO", valor: 2_900_000, unidad: "PESOS", mezcla: { porcentajeInformadoORegistrado: 100, porcentajeInferido: 0, vigenciasSinDato: 0 } },
    ],
  };
}

function api() {
  return vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(u), "http://app");
    llamadas.push(url);
    const ruta = url.pathname.replace("/api/v1/impuestos", "");
    if (init?.method === "PUT") {
      const cuerpo = JSON.parse(String(init.body));
      puts.push({ ruta, cuerpo });
      presupuesto = (cuerpo as { monto: number }).monto;
      return Response.json({});
    }
    if (/\/(excel|pdf)$/.test(ruta)) return new Response(new Blob(["x"]), { headers: { "Content-Disposition": 'attachment; filename="exp-9.zip"' } });
    if (ruta === "/gerencial/kpis") return Response.json(kpisCrudos());
    if (ruta === "/gerencial/descuentos")
      return Response.json({
        anio: 2026,
        fechaCorte: "2026-12-10",
        totalPlacas: 120,
        ventanaDias: 20,
        porDepartamento: [
          { departamento: { codigo: "05", nombre: "Antioquia" }, descuentoInformado: 3 * M, sinDatoDescuento: false, sinFechaLimite: false },
          { departamento: { codigo: "11", nombre: "Bogotá D.C." }, descuentoInformado: null, sinDatoDescuento: true, sinFechaLimite: false },
          { departamento: { codigo: "50", nombre: "Meta" }, descuentoInformado: 1 * M, sinDatoDescuento: false, sinFechaLimite: true },
        ],
        recibosPorVencer: recibos,
      });
    if (ruta === "/gerencial/composicion")
      return Response.json({
        atributosDisponibles: true,
        fechaCorte: "2026-12-10",
        totalPlacas: 10,
        porDepartamento: [{ clave: "05", etiqueta: "Antioquia", placas: 10, total: 5 * M }],
        porServicio: [
          { clave: "PARTICULAR", etiqueta: "Particular", placas: 8, total: 4 * M, placasGravadas: 7, promedioPorVehiculo: 571_000 },
          { clave: "EXENTO_SIN_OBLIGACION", etiqueta: "Exento / Sin obligación", placas: 2, total: null, placasGravadas: 0, promedioPorVehiculo: null },
        ],
        porEnergia: [
          { clave: "COMBUSTION", etiqueta: "Combustión", placas: 6, total: 3.6 * M, placasGravadas: 6, promedioPorVehiculo: 600_000 },
          { clave: "ELECTRICO", etiqueta: "Eléctrico", placas: 2, total: 0.4 * M, placasGravadas: 1, promedioPorVehiculo: 400_000 },
        ],
        porAntiguedad: [{ clave: "0-2", etiqueta: "0 a 2 años", placas: 4, total: 2 * M, placasGravadas: 4, promedioPorVehiculo: 500_000 }],
        matrizServicioEnergia: [{ servicio: "PARTICULAR", energia: "ELECTRICO", placas: 2, avaluoPromedio: 90 * M, impuestoPromedio: 400_000, total: 0.8 * M }],
      });
    if (ruta === "/gerencial/auditoria") return Response.json({ items: auditoriaItems, total: auditoriaTotal, page: Number(url.searchParams.get("page") ?? 1), pageSize: 20 });
    if (ruta === "/gerencial/proyeccion") return proyeccion();
    if (ruta === "/catalogos/reportes") return Response.json({ departamentos: [{ codigo: "05", nombre: "Antioquia", activa: true }], usuarios: [] });
    if (ruta.startsWith("/backoffice/empresas")) return Response.json({ items: [{ id: "e-2", nombre: "Transportes X" }], total: 1 });
    return Response.json({});
  });
}

function montar(atributosFlota = true) {
  render(
    <BanderasProvider value={{ visorRunt: false, atributosFlota }}>
      <Gerencial />
    </BanderasProvider>,
  );
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-12-10T15:00:00Z"));
  push.mockReset();
  replace.mockReset();
  busqueda = new URLSearchParams();
  presupuesto = 100 * M;
  llamadas = [];
  puts.length = 0;
  kpisCrudos = kpis15;
  recibos = [
    { placa: "AAA111", departamento: { codigo: "05", nombre: "Antioquia" }, fechaLimite: "2026-12-28", dias: 18, total: 9_200_000, descuentoInformado: 600_000 },
    { placa: "BBB222", departamento: { codigo: "68", nombre: "Santander" }, fechaLimite: "2026-12-16", dias: 6, total: 5_000_000, descuentoInformado: 400_000 },
    { placa: "CCC333", departamento: { codigo: "50", nombre: "Meta" }, fechaLimite: "2026-12-20", dias: 10, total: 1_000_000, descuentoInformado: null },
  ];
  auditoriaItems = [FILA_ABC];
  auditoriaTotal = 1;
  proyeccion = () =>
    Response.json({
      anio: 2027,
      fechaCorte: "2026-12-10",
      totalPlacas: 120,
      cierreActual: 100 * M,
      escenarios: [
        { escenario: "OPTIMISTA", nombre: "IPC 3,0 %", total: 104 * M, variacionVsCierre: 4 },
        { escenario: "BASE", nombre: "IPC 4,5 %", total: 110 * M, variacionVsCierre: 10 },
        { escenario: "CONSERVADOR", nombre: "IPC 7,0 %", total: 118 * M, variacionVsCierre: 18 },
      ],
      porEnergia: [
        { energia: "COMBUSTION", actual: 80 * M, proyectado: 88 * M },
        { energia: "ELECTRICO", actual: 5 * M, proyectado: 7 * M },
      ],
      vehiculosAcantiladoEco: [{ placa: "ECO123", energia: "HIBRIDO" }],
      ahorroBeneficios: 3 * M,
    });
  vi.stubGlobal("fetch", api());
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const pedidos = (ruta: string) => llamadas.filter((u) => u.pathname.endsWith(ruta));
const kpisPedidos = () => pedidos("/gerencial/kpis");
const filas = (tabla: HTMLElement) => within(tabla).getAllByRole("row").map((r) => [...r.querySelectorAll("th, td")].map((c) => c.textContent));

function verDatos(titulo: string) {
  const figura = screen.getByRole("figure", { name: titulo });
  fireEvent.click(within(figura).getByText("Ver datos"));
  return within(figura).getByRole("table");
}

async function abrir(pestana: string) {
  fireEvent.click(await screen.findByRole("tab", { name: pestana }));
}

describe("F2 — pestaña Gerencial", () => {
  it("un gestor sin impuestos.gerencial.ver: «No tienes permiso» y no se pide nada", () => {
    conSesion(["impuestos.reportes.ver"]);
    montar();
    expect(screen.getByText("No tienes permiso")).toBeInTheDocument();
    expect(kpisPedidos()).toHaveLength(0);
  });

  it("un admin de compañía ve los datos de su compañía", async () => {
    conSesion(ADMIN);
    montar();
    expect(await screen.findByText("Compañía Demo")).toBeInTheDocument();
    expect(screen.queryByText("Todas las compañías")).toBeNull();
    await waitFor(() => expect(kpisPedidos()).toHaveLength(1));
    expect(kpisPedidos()[0].searchParams.has("empresa")).toBe(false);
  });

  it("Super Admin sin compañía: «Todas las compañías»; con ?empresa los indicadores son de esa compañía", async () => {
    conSesion([], true);
    const { unmount } = render(<Gerencial />);
    expect(await screen.findByText("Todas las compañías")).toBeInTheDocument();
    await waitFor(() => expect(kpisPedidos()).toHaveLength(1));
    expect(kpisPedidos()[0].searchParams.has("empresa")).toBe(false);
    unmount();

    busqueda = new URLSearchParams("empresa=e-2");
    render(<Gerencial />);
    await waitFor(() => expect(kpisPedidos().at(-1)?.searchParams.get("empresa")).toBe("e-2"));
  });

  it("la ruta vieja /gerencial lleva a Reportes › Gerencial", () => {
    expect(destinoGerencialViejo(new URLSearchParams())).toBe("/reportes/gerencial");
    expect(destinoGerencialViejo(new URLSearchParams("empresa=e-2"))).toBe("/reportes/gerencial?empresa=e-2");
  });

  it("D-16: las cinco vistas con los nombres del diseño (salvo D6)", async () => {
    conSesion(ADMIN);
    montar();
    const vistas = await screen.findByRole("tablist", { name: "Vistas gerenciales" });
    expect(within(vistas).getAllByRole("tab").map((t) => t.textContent)).toEqual([
      "Resumen y presupuesto",
      "Descuento informado y vencimientos",
      "Composición de flota",
      "Auditoría por placa",
      "Proyección 2027",
    ]);
  });
});

describe("F7 — Resumen y presupuesto", () => {
  it("historia con cifras dinámicas y cabecera «Corte al …» con vehículos y departamentos", async () => {
    conSesion(ADMIN);
    montar();
    expect(await screen.findByRole("heading", { name: "¿Cómo vamos frente al presupuesto de impuestos vehiculares 2026?" })).toBeInTheDocument();
    expect(screen.getByText("Corte al 10/12/2026 · 120 vehículos · 2 departamentos")).toBeInTheDocument();
    const historia = screen.getByTestId("historia-resumen");
    expect(historia).toHaveTextContent("Estás analizando 120 vehículos");
    expect(historia).toHaveTextContent("52,5 %");
    expect(historia).toHaveTextContent("$60,0 M");
    expect(historia).toHaveTextContent("$4,0 M");
    expect(historia).toHaveTextContent("$2,0 M");
  });

  it("tarjeta «¿Cuánto hemos pagado vs lo presupuestado?»: En meta, barra de ejecución, holgura y mezcla de fuentes", async () => {
    conSesion(ADMIN);
    montar();
    const tarjeta = await screen.findByRole("region", { name: "¿Cuánto hemos pagado vs lo presupuestado?" });
    expect(within(tarjeta).getByText("$60,0 M")).toBeInTheDocument();
    expect(within(tarjeta).getByText("En meta")).toBeInTheDocument();
    expect(within(tarjeta).getByRole("progressbar")).toHaveAttribute("aria-valuenow", "80");
    expect(tarjeta).toHaveTextContent("holgura de $20,0 M");
    expect(within(tarjeta).getByText("70,0 % informado o registrado · 30,0 % inferido")).toBeInTheDocument();
  });

  it("sobregiro: badge «Sobregiro» y exceso; presupuesto prorrateado con su nota", async () => {
    presupuesto = 70 * M;
    kpisCrudos = () => {
      const k = kpis15();
      (k.cascada as Record<string, unknown>).presupuestoProrrateado = true;
      return k;
    };
    conSesion(ADMIN);
    montar();
    const tarjeta = await screen.findByRole("region", { name: "¿Cuánto hemos pagado vs lo presupuestado?" });
    expect(within(tarjeta).getByText("Sobregiro")).toBeInTheDocument();
    expect(tarjeta).toHaveTextContent("exceso de $10,0 M");
    expect(tarjeta).toHaveTextContent("Presupuesto prorrateado por los vehículos del filtro.");
  });

  it("tarjetas de descuento, paz y salvo («N de M» con barra), mora, recibos por vencer, costo promedio y deuda sin cuantificar", async () => {
    conSesion(ADMIN);
    montar();
    const descuento = await screen.findByRole("region", { name: "¿Cuánto descuento hemos capturado?" });
    expect(within(descuento).getByText("$4,0 M")).toBeInTheDocument();
    expect(descuento).toHaveTextContent("$3,0 M disponibles");
    const paz = screen.getByRole("region", { name: "¿Qué parte de la flota está a paz y salvo?" });
    expect(paz).toHaveTextContent("63 de 120");
    expect(within(paz).getByText("52,5 %")).toBeInTheDocument();
    expect(within(paz).getByRole("progressbar")).toHaveAttribute("aria-valuenow", "63");
    const mora = screen.getByRole("region", { name: "¿Cuánto hemos pagado por mora?" });
    expect(within(mora).getByText("$2,0 M")).toBeInTheDocument();
    expect(mora).toHaveTextContent("$1,0 M de mora en curso");
    const recibosKpi = screen.getByRole("region", { name: "¿Qué recibos están por vencer?" });
    expect(recibosKpi).toHaveTextContent("12 vehículos");
    expect(recibosKpi).toHaveTextContent("$14,2 M");
    expect(screen.getByRole("region", { name: "¿Cuánto cuesta en promedio cada vehículo?" })).toHaveTextContent("$2,9 M");
    expect(screen.getByRole("region", { name: "¿Cuánta deuda no se puede cuantificar?" })).toHaveTextContent("4 vigencias");
  });

  it("puente financiero, línea acumulada y donut de estados, cada uno con «Ver datos» y lectura clave", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("figure", { name: "Del presupuesto al pago real (puente financiero)" });
    expect(filas(verDatos("Del presupuesto al pago real (puente financiero)"))).toEqual([
      ["Categoría", "Millones COP"],
      ["Presupuesto", "$100,0 M"],
      ["Liquidado pleno", "$90,0 M"],
      ["Liquidado con descuento informado", "$80,0 M"],
      ["Pagado", "$60,0 M"],
      ["Pendiente", "$20,0 M"],
    ]);
    expect(filas(verDatos("Liquidado pleno vs pagado real (acumulado)"))[2]).toEqual(["Feb 2026", "$20,0 M", "$12,0 M"]);
    const donut = verDatos("Estado actual de cumplimiento de la flota");
    expect(within(donut).getByText("Pagada con descuento")).toBeInTheDocument();
    expect(screen.getAllByText("Lectura clave:").length).toBeGreaterThanOrEqual(2);
  });

  it("tabla «Resumen por departamento» ordenada por monto, con montos completos", async () => {
    conSesion(ADMIN);
    montar();
    const tabla = await screen.findByRole("table", { name: "Resumen por departamento" });
    const f = filas(tabla);
    expect(f[0]).toEqual(["Departamento", "Vehículos", "Liquidado pleno", "Pagado", "Descuento capturado", "Pendiente"]);
    expect(f[1][0]).toBe("Bogotá D.C.");
    expect(f[2][0]).toBe("Antioquia");
    expect(f[1][2]).toMatch(/60\.000\.000/);
  });

  it("editar presupuesto: $120 M recalcula el puente", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("figure", { name: "Del presupuesto al pago real (puente financiero)" });
    fireEvent.click(screen.getByRole("button", { name: "Editar presupuesto" }));
    fireEvent.change(screen.getByLabelText("Presupuesto 2026"), { target: { value: "120000000" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar presupuesto" }));
    await waitFor(() => expect(puts).toEqual([{ ruta: "/gerencial/presupuestos/2026", cuerpo: { monto: 120000000 } }]));
    await waitFor(() => expect(filas(verDatos("Del presupuesto al pago real (puente financiero)"))[1]).toEqual(["Presupuesto", "$120,0 M"]));
  });

  it("sin presupuesto: el aviso, el puente empieza en Liquidado pleno y la tarjeta dice «Sin presupuesto»", async () => {
    presupuesto = null;
    conSesion(ADMIN);
    montar();
    expect(await screen.findByText("Define el presupuesto 2026 para ver la ejecución")).toBeInTheDocument();
    expect(filas(verDatos("Del presupuesto al pago real (puente financiero)"))[1][0]).toBe("Liquidado pleno");
    expect(screen.getByRole("region", { name: "¿Cuánto hemos pagado vs lo presupuestado?" })).toHaveTextContent("Sin presupuesto");
  });

  it("campos 1.5.0 que no llegaron: «Sin dato», nunca $0", async () => {
    kpisCrudos = () => ({ anio: 2026, sinPresupuesto: false, cascada: { presupuesto: 100 * M, liquidado: 80 * M, descuentoInformado: 5 * M, pagado: 60 * M, pendiente: 20 * M }, kpis: [] });
    conSesion(ADMIN);
    montar();
    const descuento = await screen.findByRole("region", { name: "¿Cuánto descuento hemos capturado?" });
    expect(within(descuento).getAllByText("Sin dato").length).toBeGreaterThan(0);
    expect(descuento).not.toHaveTextContent("$0");
  });

  it("estado vacío: sin vehículos en el filtro", async () => {
    kpisCrudos = () => ({ ...kpis15(), totalPlacas: 0, conteoPorEstado: [], porDepartamento: [], serieMensual: [] });
    conSesion(ADMIN);
    montar();
    expect(await screen.findByText("Sin vehículos para estos filtros")).toBeInTheDocument();
  });
});

describe("F8 — Descuento informado y vencimientos", () => {
  it("historia y banner «Prioridad inmediata» con los vehículos en riesgo y la ventana real", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Descuento informado y vencimientos");
    expect(await screen.findByRole("heading", { name: "¿Cuánto descuento informa el portal y qué está por vencer?" })).toBeInTheDocument();
    const banner = screen.getByTestId("prioridad-inmediata");
    expect(banner).toHaveTextContent("Prioridad inmediata (próximos 20 días)");
    expect(banner).toHaveTextContent("12 vehículos");
    expect(banner).toHaveTextContent("$14,2 M");
    expect(screen.getByTestId("historia-descuentos")).toHaveTextContent("$4,0 M");
  });

  it("barras por departamento: capturado y disponible; Bogotá sin dato; sin porcentajes (D3=c)", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Descuento informado y vencimientos");
    await screen.findByRole("figure", { name: "Descuento informado por departamento" });
    const tabla = verDatos("Descuento informado por departamento");
    expect(filas(tabla)[0]).toEqual(["Departamento", "Descuento capturado", "Descuento disponible"]);
    const antioquia = filas(tabla).find((f) => f[0] === "Antioquia")!;
    expect(antioquia).toEqual(["Antioquia", "$2,0 M", "$0,6 M"]);
    expect(filas(tabla).find((f) => f[0] === "Bogotá D.C.")![2]).toBe("Sin dato");
    expect(within(tabla).queryByText(/%/)).toBeNull();
  });

  it("agenda de tesorería ordenada por urgencia, con badge de días; Meta (sin fecha límite) fuera y avisada", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Descuento informado y vencimientos");
    const agenda = await screen.findByRole("table", { name: "Agenda prioritaria para tesorería" });
    const f = filas(agenda);
    expect(f[0]).toEqual(["Departamento", "Fecha límite", "Placas", "A desembolsar", "Descuento informado"]);
    expect(f[1][0]).toBe("Santander");
    expect(f[1][1]).toBe("16/12/2026 · 6 días");
    expect(f[2][0]).toBe("Antioquia");
    expect(within(agenda).queryByText("Meta")).toBeNull();
    expect(screen.getByText(/El portal no informa fecha límite: Meta/)).toBeInTheDocument();
  });

  it("sin recibos por vencer: estado vacío en la agenda", async () => {
    recibos = [];
    conSesion(ADMIN);
    montar();
    await abrir("Descuento informado y vencimientos");
    expect(await screen.findByText("No hay recibos por vencer")).toBeInTheDocument();
  });
});

describe("F9 — Composición de flota", () => {
  it("historia, barras con línea de promedio por energía, antigüedad y servicio, y tabla por segmento", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Composición de flota");
    expect(await screen.findByRole("heading", { name: "¿Cómo se comportan los impuestos según tipología, energía y antigüedad?" })).toBeInTheDocument();
    expect(screen.getByTestId("historia-composicion")).toHaveTextContent("De los 10 vehículos analizados, 7 generan impuesto");
    expect(filas(verDatos("Combustión vs híbridos vs eléctricos"))[1]).toEqual(["Combustión", "$3,6 M", "$0,6 M"]);
    expect(filas(verDatos("Comportamiento por antigüedad del vehículo"))[1][0]).toBe("0 a 2 años");
    expect(filas(verDatos("Distribución por tipo de servicio"))[2]).toEqual(["Exento / Sin obligación", "Sin dato", "Sin dato"]);
    const segmentos = screen.getByRole("table", { name: "Costo tributario promedio por segmento" });
    expect(filas(segmentos)[1][0]).toBe("Particular · Eléctrico");
  });

  it("atributos no disponibles (QA o PDN con G-12 sin resolver): «No disponible en este ambiente»", async () => {
    conSesion(ADMIN);
    montar(false);
    await abrir("Composición de flota");
    expect(await screen.findAllByText("No disponible en este ambiente")).toHaveLength(3);
  });
});

describe("F10 — Auditoría por placa", () => {
  it("listado completo al entrar, «Mostrando X de N», columnas del diseño y drill-down con regla y fechas", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Auditoría por placa");
    const tabla = await screen.findByRole("table", { name: "Detalle auditable de obligaciones" });
    expect(pedidos("/gerencial/auditoria")[0].searchParams.has("q")).toBe(false);
    expect(screen.getByText("Mostrando 1 de 1 obligaciones")).toBeInTheDocument();
    expect(filas(tabla)[0]).toEqual(["Placa", "Departamento", "Servicio · energía", "Edad", "Avalúo", "Impuesto pleno", "Pagado real", "Diferencia", "Estado", "Trazabilidad"]);
    const fila = within(tabla).getAllByRole("row")[1];
    expect(within(fila).getByText("ABC123")).toBeInTheDocument();
    expect(fila).toHaveTextContent("Particular · Híbrido");
    expect(fila).toHaveTextContent("3 años");
    expect(within(fila).getByText(/Ahorro/)).toHaveTextContent("120.000");
    expect(within(fila).getByText("Pagada")).toBeInTheDocument();
    const enlace = within(fila).getByRole("link", { name: "Ver detalle de ABC123, vigencia 2025" });
    expect(enlace).toHaveAttribute("href", "/liquidaciones/placas/ABC123?ejecucion=E9");
    expect(within(fila).getByText(/Paz y salvo/)).toBeInTheDocument();
    expect(within(fila).getByText(/01\/03\/2026/)).toBeInTheDocument();
    expect(within(fila).getByText(/20\/04\/2026/)).toBeInTheDocument();
  });

  it("buscador instantáneo (placa, departamento o servicio) con espera corta; sin coincidencias, «Sin resultados»", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Auditoría por placa");
    await screen.findByRole("table", { name: "Detalle auditable de obligaciones" });
    auditoriaItems = [];
    auditoriaTotal = 0;
    fireEvent.change(screen.getByLabelText("Buscar por placa, departamento o servicio"), { target: { value: "zzz999" } });
    await waitFor(() => expect(pedidos("/gerencial/auditoria").at(-1)?.searchParams.get("q")).toBe("zzz999"));
    expect(await screen.findByText("Sin resultados")).toBeInTheDocument();
  });

  it("paginación del kit: la página 2 pide page=2", async () => {
    auditoriaTotal = 45;
    conSesion(ADMIN);
    montar();
    await abrir("Auditoría por placa");
    await screen.findByRole("table", { name: "Detalle auditable de obligaciones" });
    fireEvent.click(screen.getByRole("button", { name: /página 2/i }));
    await waitFor(() => expect(pedidos("/gerencial/auditoria").at(-1)?.searchParams.get("page")).toBe("2"));
  });

  it("exportar siempre visible, con los mismos filtros y la búsqueda; el PDF de más de 1.000 filas avisa", async () => {
    auditoriaTotal = 60000;
    busqueda = new URLSearchParams("servicio=PARTICULAR");
    conSesion(ADMIN);
    const nombres: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      nombres.push(this.download);
    });
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: () => "blob:x", revokeObjectURL: () => {} }));
    montar();
    await abrir("Auditoría por placa");
    await screen.findByRole("table", { name: "Detalle auditable de obligaciones" });
    fireEvent.change(screen.getByLabelText("Buscar por placa, departamento o servicio"), { target: { value: "abc" } });
    await waitFor(() => expect(pedidos("/gerencial/auditoria").at(-1)?.searchParams.get("q")).toBe("abc"));
    expect(screen.getByText("El PDF admite hasta 1.000 filas. Usa Excel.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Exportar Excel/ }));
    await waitFor(() => expect(nombres).toEqual(["exp-9.zip"]));
    const exportacion = pedidos("/gerencial/auditoria/excel")[0].searchParams;
    expect([exportacion.get("q"), exportacion.get("servicio")]).toEqual(["abc", "PARTICULAR"]);
  });
});

describe("G3 — Proyección 2027 con simulador", () => {
  it("historia, estimación, tres tarjetas con variación vs cierre, escenarios, tecnología y acantilado eco", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Proyección 2027");
    expect(await screen.findByRole("heading", { name: "¿Cuánto presupuesto necesitaremos para impuestos en 2027?" })).toBeInTheDocument();
    expect(screen.getByText("Estimación, no es una liquidación")).toBeInTheDocument();
    const base = screen.getByRole("region", { name: "Escenario IPC 4,5 %" });
    expect(base).toHaveTextContent("$110,0 M");
    expect(base).toHaveTextContent("+10,0 % vs cierre 2026");
    expect(filas(verDatos("Cierre estimado 2026 vs escenarios 2027"))[1]).toEqual(["Cierre estimado 2026", "$100,0 M"]);
    expect(filas(verDatos("Impacto 2027 por tecnología"))[0]).toEqual(["Tecnología", "Actual 2026", "Proyectado 2027"]);
    expect(screen.getByRole("list", { name: "Vehículos eco que cumplen 5 años" })).toHaveTextContent("ECO123");
    expect(screen.getByTestId("historia-proyeccion")).toHaveTextContent("1 vehículo");
  });

  it("simulador: parámetros base al entrar; mover IPC pide de nuevo; «Restaurar escenario base» vuelve a 4,5", async () => {
    conSesion(ADMIN);
    montar();
    await abrir("Proyección 2027");
    await waitFor(() => expect(pedidos("/gerencial/proyeccion")).toHaveLength(1));
    const q = pedidos("/gerencial/proyeccion")[0].searchParams;
    expect([q.get("anio"), q.get("ipc"), q.get("vehiculosNuevos"), q.get("porcentajeElectricos")]).toEqual(["2027", "4.5", "25", "40"]);
    const ipc = await screen.findByLabelText("Ajuste IPC / tablas de avalúo");
    expect(ipc).toHaveAttribute("min", "-4");
    expect(ipc).toHaveAttribute("max", "12");
    fireEvent.change(ipc, { target: { value: "6" } });
    await waitFor(() => expect(pedidos("/gerencial/proyeccion").at(-1)?.searchParams.get("ipc")).toBe("6"));
    fireEvent.click(screen.getByRole("button", { name: "Restaurar escenario base" }));
    await waitFor(() => expect(pedidos("/gerencial/proyeccion").at(-1)?.searchParams.get("ipc")).toBe("4.5"));
    expect(screen.getByLabelText("Vehículos nuevos en 2027")).toHaveAttribute("max", "100");
    expect(screen.getByLabelText("% de compras eléctricas")).toHaveAttribute("max", "100");
  });

  it("con el simulador llega SIMULADO: reemplaza al base del catálogo en tarjetas y escenarios", async () => {
    const original = proyeccion;
    proyeccion = async () => {
      const r = (await (await original()).json()) as { escenarios: unknown[] };
      r.escenarios.push({ escenario: "SIMULADO", nombre: "IPC 6,0 % simulado", ipc: 6, total: 112 * M, variacionVsCierre: 12 });
      return Response.json(r);
    };
    conSesion(ADMIN);
    montar();
    await abrir("Proyección 2027");
    expect(await screen.findByRole("region", { name: "Escenario IPC 6,0 % simulado" })).toHaveTextContent("+12,0 % vs cierre 2026");
    expect(screen.queryByRole("region", { name: "Escenario IPC 4,5 %" })).toBeNull();
    expect(filas(verDatos("Cierre estimado 2026 vs escenarios 2027")).map((f) => f[0])).toEqual([
      "Categoría",
      "Cierre estimado 2026",
      "2027 · IPC 3,0 %",
      "2027 · IPC 6,0 % simulado",
      "2027 · IPC 7,0 %",
    ]);
  });

  it("catálogo sin validar: el aviso", async () => {
    proyeccion = () => Response.json({ code: "CATALOGO_NO_VALIDADO" }, { status: 409 });
    conSesion(ADMIN);
    montar();
    await abrir("Proyección 2027");
    expect(await screen.findByText("La proyección estará disponible cuando se valide el catálogo 2027")).toBeInTheDocument();
  });

  it("sin escenarios: estado vacío", async () => {
    proyeccion = () => Response.json({ anio: 2027, escenarios: [] });
    conSesion(ADMIN);
    montar();
    await abrir("Proyección 2027");
    expect(await screen.findByText("Sin escenarios para estos filtros")).toBeInTheDocument();
  });
});

describe("F11 — filtros globales", () => {
  it("los filtros de Resumen se aplican en Composición", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("figure", { name: "Del presupuesto al pago real (puente financiero)" });
    fireEvent.change(await screen.findByLabelText("Departamento"), { target: { value: "05" } });
    fireEvent.change(screen.getByLabelText("Tecnología / energía"), { target: { value: "ELECTRICO" } });
    await abrir("Composición de flota");
    await waitFor(() => {
      const ultima = pedidos("/gerencial/composicion").at(-1);
      expect(ultima?.searchParams.get("departamento")).toBe("05");
      expect(ultima?.searchParams.get("energia")).toBe("ELECTRICO");
    });
  });

  it("servicio y antigüedad (0-2/3/4/5+) van a todas las vistas; el estado de pago solo a la auditoría (contrato 1.5.0); todo queda en la URL y «Limpiar filtros» lo quita", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("figure", { name: "Del presupuesto al pago real (puente financiero)" });
    const antiguedad = screen.getByLabelText("Antigüedad");
    expect(within(antiguedad).getAllByRole("option").map((o) => (o as HTMLOptionElement).value)).toEqual(["", "0-2", "3", "4", "5+"]);
    fireEvent.change(screen.getByLabelText("Tipo de servicio"), { target: { value: "PUBLICO" } });
    fireEvent.change(screen.getByLabelText("Antigüedad"), { target: { value: "5+" } });
    fireEvent.change(screen.getByLabelText("Estado de pago"), { target: { value: "ABIERTA" } });
    expect(screen.getByLabelText("Estado de pago")).toHaveAccessibleDescription("Aplica a la auditoría por placa.");
    await waitFor(() => {
      const p = kpisPedidos().at(-1)!.searchParams;
      expect([p.get("servicio"), p.get("antiguedad"), p.has("estado")]).toEqual(["PUBLICO", "5+", false]);
    });
    expect(replace).toHaveBeenLastCalledWith("/reportes/gerencial?servicio=PUBLICO&antiguedad=5%2B&estado=ABIERTA", { scroll: false });
    await abrir("Auditoría por placa");
    await waitFor(() => expect(pedidos("/gerencial/auditoria").at(-1)?.searchParams.get("estado")).toBe("ABIERTA"));
    fireEvent.click(screen.getByRole("button", { name: "Limpiar filtros" }));
    expect(replace).toHaveBeenLastCalledWith("/reportes/gerencial?vista=auditoria", { scroll: false });
    await waitFor(() => expect(pedidos("/gerencial/auditoria").at(-1)!.searchParams.has("servicio")).toBe(false));
  });

  it("los filtros de la URL se leen al entrar y la Proyección los recibe", async () => {
    busqueda = new URLSearchParams("departamento=05&antiguedad=3&vista=proyeccion");
    conSesion(ADMIN);
    montar();
    await waitFor(() => expect(pedidos("/gerencial/proyeccion")).toHaveLength(1));
    const q = pedidos("/gerencial/proyeccion")[0].searchParams;
    expect([q.get("departamento"), q.get("antiguedad")]).toEqual(["05", "3"]);
  });
});
