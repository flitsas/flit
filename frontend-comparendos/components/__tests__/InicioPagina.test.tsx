import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import Inicio from "@/app/(app)/page";
import { P } from "@/lib/nav";

// Rediseño de Comparendos (S2): Inicio con «Para hoy» y la lente de dinero. API y sesión simuladas.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
let sesion: unknown = null;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion, cargando: false, error: null }) }));
const replace = vi.fn();
const push = vi.fn();
let busqueda = "";
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(busqueda), useRouter: () => ({ replace, push }) }));
// recharts necesita medir el contenedor: en jsdom basta con no pintar el SVG (la lectura accesible va en listas ocultas).
vi.mock("recharts", async (original) => {
  const r = await original<typeof import("recharts")>();
  return { ...r, ResponsiveContainer: () => null };
});

const capacidades = (reportes: boolean) => ({ derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes });
const gestora = (reportes: boolean, permisos = [P.bandejaVer, P.reportesVer]) => ({
  usuario: { id: "u1", email: "g@x.test", esSuperAdmin: false },
  permisos,
  empresa: { id: "e1", nombre: "Gestora Uno", capacidades: capacidades(reportes) },
});

const contadores = { total: 40, proximosAVencer: 3, sinContraventor: 0, rechazadosOt: 1, estadosLegales: { SinNotificar: 0, EnTiempo: 30, Vencido: 10, Caducado: 0, Prescrito: 0 } };
const m = (cantidad: number, valor: number) => ({ cantidad, valor });
const dinero = {
  alcance: { empresa: null, nit: null, desde: "2026-11-01", hasta: "2026-11-19" },
  dinero: {
    hoy: "2026-11-19",
    estados: [
      { estado: "SinNotificar", ...m(0, 0) },
      { estado: "EnTiempo", ...m(30, 126_200_000) },
      { estado: "Vencido", ...m(10, 3_800_000) },
      { estado: "Caducado", ...m(2, 900_000) },
      { estado: "Prescrito", ...m(0, 0) },
    ],
    exigible: m(40, 130_000_000),
    noExigible: m(2, 900_000),
    cobroCoactivo: m(3, 2_500_000),
    descuento: { d50: { ...m(5, 2_000_000), ahorroEstimado: 1_000_000 }, d25: { ...m(0, 0), ahorroEstimado: 0 } },
    organismos: [{ organismoId: "o1", nombre: "Secretaría de Movilidad de Bogotá", cantidad: 42, valor: 130_900_000, exigible: 130_000_000 }],
    pagado: { cantidad: 2, total: 1_208_200, cc: 0, pc: 604_100, bc: 604_100 },
    frentes: {
      proximosAVencer: m(3, 1_812_300),
      sinContraventor: m(0, 0),
      rechazadosOt: m(1, 604_100),
      sinGestion: m(12, 7_249_200),
      caducidadInmediata: m(2, 900_000),
    },
    ahorroLogrado: 604_100,
    mensual: Array.from({ length: 12 }, (_, i) => ({ periodo: `2026-${String(i + 1).padStart(2, "0")}`, valorIngresado: 1000 * i, pagado: 0 })),
  },
};

/** /comparendos/operacion; `conValores` en false = gestora sin el módulo de reportes (pesos en null). */
const operacion = (conValores: boolean) => {
  const v = (x: number) => (conValores ? x : null);
  return {
    empresa: "e1",
    operacion: {
      hoy: "2026-11-19",
      conValores,
      resumen: { pendientes: 42, valorPendiente: v(130_900_000), vehiculos: 30, nuevos30: 7, resueltos30: 3 },
      gestion: {
        pasos: [
          { estadoProceso: "SinProcesar", cantidad: 20 },
          { estadoProceso: "DerechoPeticion", cantidad: 15 },
          { estadoProceso: "RespuestaDesfavorable", cantidad: 3 },
          { estadoProceso: "RespuestaFavorable", cantidad: 1 },
          { estadoProceso: "RespuestaPorConfirmar", cantidad: 1 },
        ],
        tasaExito: 0.25,
      },
      vehiculos: { conTresOMas: 2, concentracionDiezPorCiento: 0.3, top: [{ placa: "AAA111", cantidad: 5, organismos: 2, valor: v(3_020_500) }] },
      infracciones: [{ codigo: "C29", descripcion: "Exceso de velocidad", cantidad: 30, valor: v(90_000_000) }],
      evitables: { soat: { cantidad: 4, valor: v(5_000_000) }, tecnicoMecanica: { cantidad: 2, valor: v(1_000_000) } },
      calendario: ["2026-11", "2026-12", "2027-01", "2027-02", "2027-03", "2027-04"].map((periodo, i) => ({ periodo, caducan: i, prescriben: 0 })),
      antiguedad: [
        { tramo: "Menos de 30 días", cantidad: 7, valor: v(1_000_000), desde: "2026-10-20", hasta: null },
        { tramo: "De 1 a 6 meses", cantidad: 0, valor: v(0), desde: "2026-05-19", hasta: "2026-10-19" },
        { tramo: "Sin fecha de imposición", cantidad: 2, valor: v(500_000), desde: null, hasta: null },
      ],
      dpPorOrganismo: [{ organismoId: "o1", nombre: "Secretaría de Movilidad de Bogotá", enviados: 4, favorables: 1, respondidos: 4, diasPromedio: 12.5, cartas: 2 }],
    },
  };
};

const impacto = {
  anio: 2026,
  desde: "2026-01-01",
  hasta: "2026-11-19",
  ahorroLogrado: 26_300_000,
  dp: { enviados: 971, favorables: 45, tasa: 0.046 },
  comparendosGestionados: 1200,
  avisosEnviados: 340,
  cambiosContraventor: { solicitados: 12, aceptados: 9 },
  topEmpresas: [
    { empresaId: "e1", nombre: "Bancolombia", ahorro: 26_000_000, dpFavorables: 44 },
    { empresaId: "e2", nombre: "Renting", ahorro: 300_000, dpFavorables: 1 },
  ],
};

const resumen = {
  hoy: "2026-11-19",
  empresas: { total: 4, activas: 3, pendientes: 1, inactivas: 0 },
  ingesta24h: { consultas: 120, conError: 0, empresasConError: 0 },
  correosFallidos7d: 2,
  correosDesde: "2026-11-12",
  necesitanAlgo: [{ empresaId: "e2", nombre: "Renting", motivos: ["Sin representante legal", "Sin correo para respuestas"] }],
};

/** /cartas-dp/resumen (DP 2.0). */
const SIN_CARTAS = { porRadicar: 0, envioFallido: 0, vencidas: 0, porInsistir: 0, enCurso: 0, porConfirmar: 0 };
let cartas = SIN_CARTAS;

describe("Inicio de Comparendos", () => {
  beforeEach(() => {
    apiFetch.mockReset();
    apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
      if (ruta === "/reportes/dinero") return dinero;
      if (ruta === "/comparendos/operacion") return operacion(!!(sesion as { empresa?: { capacidades?: { reportes?: boolean } } })?.empresa?.capacidades?.reportes);
      if (ruta === "/admin/resumen") return op?.query?.partes === "impacto" ? impacto : resumen;
      if (ruta === "/admin/empresas") return [];
      if (ruta === "/cartas-dp/resumen") return cartas;
      if (ruta === "/comparendos/contadores") return op?.query?.sinGestion ? { ...contadores, total: 12 } : op?.query?.juridico ? { ...contadores, total: 2 } : contadores;
      throw new Error(`ruta sin simular: ${ruta}`);
    });
  });
  afterEach(() => {
    cleanup();
    cartas = SIN_CARTAS;
    busqueda = "";
  });

  it("sin el módulo de reportes usa solo los contadores de la bandeja: sin pesos y sin pedir reportes", async () => {
    sesion = gestora(false);
    render(<Inicio />);
    await waitFor(() => expect(screen.getByTestId("frente-proximosAVencer").getAttribute("href")).toBe("/bandeja?rapido=ProximosAVencer&origen=inicio"));
    expect(await within(screen.getByTestId("frente-sinGestion")).findByText("12")).toBeTruthy();
    expect(within(screen.getByTestId("frente-caducidadInmediata")).getByText("2")).toBeTruthy();
    expect(apiFetch.mock.calls.some(([ruta]) => String(ruta).startsWith("/reportes"))).toBe(false);
    expect(screen.queryByTestId("kpis-dinero")).toBeNull();
    // R2: la operación también se ve sin el módulo (pide BandejaVer), y sin pesos.
    const vehiculos = await screen.findByTestId("vehiculos");
    expect(within(vehiculos).getByRole("link", { name: /^AAA111: 5 comparendos ante 2 organismos\. Ver en la bandeja$/ }).getAttribute("href")).toBe("/bandeja?placas=AAA111&pagado=false&origen=inicio");
    // El tramo sin fecha de imposición no tiene filtro en la bandeja: sin enlace.
    expect(within(screen.getByTestId("antiguedad")).queryByRole("link", { name: /^Sin fecha de imposición/ })).toBeNull();
    expect(within(screen.getByTestId("antiguedad")).getByText("Sin fecha de imposición")).toBeTruthy();
    expect(within(screen.getByTestId("antiguedad")).getByRole("link", { name: /^Menos de 30 días: 7 comparendos\. Ver en la bandeja$/ }).getAttribute("href")).toBe(
      "/bandeja?pagado=false&imposicionDesde=2026-10-20&origen=inicio",
    );
    expect(screen.getByRole("button", { name: /^Sin procesar: 20 comparendos\. Ver en la bandeja$/ })).toBeTruthy();
    // Frente 2: el quinto paso; abre la bandeja con activos e inactivos (los por confirmar desaparecieron de la fuente).
    push.mockClear();
    fireEvent.click(screen.getByRole("button", { name: /^Favorable por confirmar: 1 comparendo\. Ver en la bandeja$/ }));
    expect(push).toHaveBeenCalledWith("/bandeja?estadoProceso=RespuestaPorConfirmar&activos=todos&origen=inicio");
    fireEvent.click(screen.getByRole("button", { name: /^Sin procesar: 20 comparendos\. Ver en la bandeja$/ }));
    expect(push).toHaveBeenLastCalledWith("/bandeja?estadoProceso=SinProcesar&origen=inicio");
    expect(screen.getByTestId("dp-organismos").textContent).toMatch(/1 de 4 favorables/);
    expect(screen.queryByText(/\$/)).toBeNull();
    // Un frente en cero no lleva a una bandeja vacía, y sin enlace no lleva aria-label (el contenido se lee solo).
    expect(screen.getByTestId("frente-sinContraventor").getAttribute("href")).toBeNull();
    expect(screen.getByTestId("frente-sinContraventor").getAttribute("aria-label")).toBeNull();
    // Reportes 2.0 (decisión 1): sin el módulo, Gestión no existe para él; conserva el Inicio completo y ningún enlace a Reportes.
    for (const id of ["evitables", "calendario", "antiguedad", "dp-organismos"]) expect(screen.getByTestId(id)).toBeTruthy();
    expect(screen.queryByTestId("ver-en-reportes")).toBeNull();
    expect(screen.queryByTestId("ahora-en-reportes")).toBeNull();
    expect(screen.queryByRole("link", { name: /Reportes/ })).toBeNull();
    expect(screen.getByText(/En los últimos 30 días entraron 7 y 3 dejaron de estar pendientes/)).toBeTruthy();
  });

  it("con el módulo pero sin ReportesVer tampoco hay recorte: no podría abrir Gestión", async () => {
    sesion = gestora(true, [P.bandejaVer]);
    render(<Inicio />);
    expect(await screen.findByTestId("vehiculos")).toBeTruthy();
    for (const id of ["evitables", "antiguedad", "dp-organismos"]) expect(screen.getByTestId(id)).toBeTruthy();
    expect(screen.queryByTestId("ver-en-reportes")).toBeNull();
  });

  it("con el módulo muestra el dinero abreviado, el periodo de lo pagado y el ahorro posible como estimado", async () => {
    sesion = gestora(true);
    render(<Inicio />);
    const kpis = await screen.findByTestId("kpis-dinero");
    expect(within(kpis).getByText("$ 130 M")).toBeTruthy();
    expect(within(kpis).getAllByText(/1 al 19 de noviembre de 2026/).length).toBeGreaterThan(0);
    expect(within(screen.getByTestId("frente-descuento")).getByText(/estimado/)).toBeTruthy();
    // Frente 7: el frente «Vencidos» se retiró (mezclaba el plazo para defenderse con el descuento).
    expect(screen.queryByTestId("frente-vencidos")).toBeNull();
    expect(screen.getByTestId("frente-sinGestion").getAttribute("href")).toBe("/bandeja?sinGestion=true&origen=inicio");
    expect(apiFetch.mock.calls.filter(([ruta]) => ruta === "/comparendos/contadores")).toHaveLength(0);
    expect(document.body.textContent).not.toMatch(/\bAPI\b/);
    // El title no tapa el nombre accesible: cada enlace dice qué frente es (MAIA).
    expect(screen.getByTestId("frente-sinGestion").getAttribute("aria-label")).toMatch(/^Sin gestión: 12 comparendos por un valor de \$\s7\.249\.200\. Nadie ha hecho nada todavía$/);
    // R2: el dinero es una franja de 4 tarjetas; la tendencia, la dona, los organismos y el coactivo están en Reportes.
    expect(kpis.childElementCount).toBe(4);
    // R4: el dinero va segundo, entre «Para hoy» y la gestión.
    const orden = (a: Element, b: Element) => a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING;
    expect(orden(screen.getByTestId("para-hoy"), kpis)).toBeTruthy();
    expect(orden(kpis, await screen.findByTestId("gestion"))).toBeTruthy();
    expect(screen.queryByRole("link", { name: /^En cobro coactivo/ })).toBeNull();
    expect(screen.queryByText(/Tendencia de los últimos 12 meses/)).toBeNull();
    // La operación con el módulo trae pesos, y la frase de arriba los dice; el movimiento de 30 días se fue a Gestión.
    expect(await screen.findByText(/^42 comparendos pendientes por \$\s130,9 M en 30 vehículos\.$/)).toBeTruthy();
    expect(screen.queryByText(/En los últimos 30 días/)).toBeNull();
    // Reportes 2.0 (decisión 1): se quedan el embudo y el calendario; lo analítico se va a Reportes › Gestión.
    expect(screen.getByRole("button", { name: /^Sin procesar: 20 comparendos\. Ver en la bandeja$/ })).toBeTruthy();
    expect(within(screen.getByTestId("calendario")).getAllByText(/caducan/)).toHaveLength(6);
    for (const id of ["vehiculos", "antiguedad", "dp-organismos"]) expect(screen.queryByTestId(id)).toBeNull();
    expect(screen.queryByText("Infracciones más frecuentes")).toBeNull();
    // Epic #14971 (decisión de Samuel, 11-12): el panel «El resto, en Reportes» se reemplaza por las placas que más deben
    // y lo que se pudo evitar; «Ver en Reportes» del embudo se queda igual.
    expect(screen.queryByTestId("ahora-en-reportes")).toBeNull();
    expect(screen.getByTestId("placas-valor")).toBeTruthy();
    expect(screen.getByTestId("evitables")).toBeTruthy();
    expect(screen.getByTestId("ver-en-reportes").getAttribute("href")).toBe("/reportes/gestion");
    expect(screen.getByTestId("ver-todo-en-reportes").getAttribute("href")).toBe("/reportes/vehiculos");
    // Orden: «Para hoy», dinero, embudo y luego calendario con el aviso.
    expect(orden(screen.getByTestId("gestion"), screen.getByTestId("calendario"))).toBeTruthy();
  });

  it("sin bandeja ni reportes explica por qué no hay nada, sin pedir datos", async () => {
    sesion = gestora(false, []);
    render(<Inicio />);
    expect(await screen.findByText("Tu Inicio está vacío por ahora")).toBeTruthy();
    expect(apiFetch).not.toHaveBeenCalled();
  });

  it("el SuperAdmin con una empresa ve su Inicio y, al volver a «Todas», ya no ve la operación de esa empresa", async () => {
    // Regresión (R2): useCarga conserva los datos de la empresa anterior cuando su clave pasa a null.
    sesion = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
    busqueda = "empresa=e1";
    render(<Inicio />);
    expect(await screen.findByTestId("gestion")).toBeTruthy();
    expect(apiFetch.mock.calls.some(([ruta, op]) => ruta === "/comparendos/operacion" && op?.query?.empresa === "e1")).toBe(true);
    // El SuperAdmin ve los reportes: recorte, y «Ver en Reportes» lleva la empresa elegida.
    expect(screen.getByTestId("ver-en-reportes").getAttribute("href")).toBe("/reportes/gestion?empresa=e1");
    fireEvent.click(screen.getByRole("button", { name: "Todas las empresas" }));
    expect(await screen.findByTestId("salud")).toBeTruthy();
    expect(screen.queryByTestId("gestion")).toBeNull();
    expect(screen.queryByTestId("calendario")).toBeNull();
    expect(screen.queryByTestId("para-hoy")).toBeNull();
    expect(replace).toHaveBeenLastCalledWith("/", { scroll: false });
  });

  it("el SuperAdmin que pasa de la empresa A a la B no ve la operación ni los pesos de A mientras carga B", async () => {
    // Regresión (REX R3): useCarga conserva los datos de A mientras la clave de B no tiene respuesta.
    sesion = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
    busqueda = "empresa=e1";
    const base = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
      if (ruta === "/admin/empresas") return [{ id: "e1", nombre: "Empresa A" }, { id: "e2", nombre: "Empresa B" }];
      // B nunca responde en este test: se queda cargando.
      if (op?.query?.empresa === "e2") return new Promise(() => {});
      return base(ruta, op);
    });
    render(<Inicio />);
    expect(await screen.findByTestId("gestion")).toBeTruthy();
    expect(await screen.findByTestId("kpis-dinero")).toBeTruthy();
    expect(screen.getByText(/^42 comparendos pendientes/)).toBeTruthy();
    fireEvent.change(await screen.findByLabelText("Empresa"), { target: { value: "e2" } });
    await waitFor(() => expect(screen.queryByTestId("gestion")).toBeNull());
    expect(screen.queryByTestId("kpis-dinero")).toBeNull();
    expect(screen.queryByText(/^42 comparendos pendientes/)).toBeNull();
    // Los frentes de B todavía no tienen cifra: se ven en «—», no con las de A.
    expect(within(screen.getByTestId("frente-sinGestion")).getByText("—")).toBeTruthy();
    expect(apiFetch.mock.calls.some(([ruta, op]) => ruta === "/reportes/dinero" && op?.query?.partes === "inicio")).toBe(true);
  });

  describe("DP 2.0: las cartas que piden algo", () => {
    const pidioCartas = () => apiFetch.mock.calls.filter(([ruta]) => ruta === "/cartas-dp/resumen");

    it("cada cifra abre la lista con su filtro; la que está en cero no enlaza", async () => {
      sesion = gestora(false);
      cartas = { ...SIN_CARTAS, porRadicar: 1, vencidas: 31, porInsistir: 30, enCurso: 4 };
      render(<Inicio />);
      const panel = await screen.findByTestId("cartas-inicio");
      expect(await within(panel).findByRole("link", { name: "Por radicar: 1 carta. Radicar y registrar el radicado" })).toHaveAttribute("href", "/cartas?estado=PorRadicar");
      expect(within(panel).getByRole("link", { name: "Plazo vencido: 31 cartas. Falta insistir en 30" })).toHaveAttribute("href", "/cartas?vencidas=true");
      expect(within(panel).getByTestId("cartas-envioFallido").closest("a")).toBeNull();
      // «En curso» sale sola: no pide nada.
      expect(within(panel).queryByText("En curso")).toBeNull();
      expect(within(panel).getByRole("link", { name: "Ver todas" })).toHaveAttribute("href", "/cartas");
    });

    it("sin nada pendiente lo dice", async () => {
      sesion = gestora(false);
      cartas = { ...SIN_CARTAS, enCurso: 2 };
      render(<Inicio />);
      expect(await screen.findByText("Ninguna carta pide algo hoy.")).toBeInTheDocument();
    });

    it("la empresa sin derechos de petición no lo ve ni lo pide", async () => {
      const s = gestora(false);
      s.empresa.capacidades.derechosPeticion = false;
      sesion = s;
      render(<Inicio />);
      await screen.findByTestId("gestion");
      expect(screen.queryByTestId("cartas-inicio")).toBeNull();
      expect(pidioCartas()).toHaveLength(0);
    });

    it("si no se pueden contar, el resto del Inicio sigue y se reintenta solo eso", async () => {
      sesion = gestora(false);
      const base = apiFetch.getMockImplementation()!;
      let falla = true;
      apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
        if (ruta === "/cartas-dp/resumen" && falla) throw new Error("Sin conexión");
        return base(ruta, op);
      });
      render(<Inicio />);
      const panel = await screen.findByTestId("cartas-inicio");
      expect(await within(panel).findByText("No se pudieron contar las cartas.")).toBeInTheDocument();
      expect(screen.queryByText("No se pudo cargar el tablero")).toBeNull();
      expect(await screen.findByTestId("gestion")).toBeTruthy();
      falla = false;
      const antes = apiFetch.mock.calls.length;
      fireEvent.click(within(panel).getByRole("button", { name: "Reintentar" }));
      expect(await within(panel).findByText("Ninguna carta pide algo hoy.")).toBeInTheDocument();
      expect(apiFetch.mock.calls.length).toBe(antes + 1);
    });

    it("el SuperAdmin las ve de la empresa elegida, y al cambiarla no quedan las cifras de la anterior", async () => {
      sesion = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
      const [a, b] = ["11111111-1111-4111-8111-111111111111", "22222222-2222-4222-8222-222222222222"];
      busqueda = `empresa=${a}`;
      cartas = { ...SIN_CARTAS, porRadicar: 8 };
      const base = apiFetch.getMockImplementation()!;
      apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
        if (ruta === "/admin/empresas") return [{ id: a, nombre: "Empresa A" }, { id: b, nombre: "Empresa B" }];
        if (op?.query?.empresa === b) return new Promise(() => {});
        return base(ruta, op);
      });
      render(<Inicio />);
      const tarjeta = await screen.findByRole("link", { name: /^Por radicar: 8 cartas/ });
      expect(tarjeta).toHaveAttribute("href", `/cartas?empresa=${a}&estado=PorRadicar`);
      expect(pidioCartas()[0][1].query).toEqual({ empresa: a });
      fireEvent.change(await screen.findByLabelText("Empresa"), { target: { value: b } });
      await waitFor(() => expect(within(screen.getByTestId("cartas-porRadicar")).getByText("—")).toBeInTheDocument());
    });
  });

  it("si el impacto falla, su panel ofrece reintentar y el resto del Inicio del SuperAdmin sigue", async () => {
    sesion = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
    const base = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
      if (ruta === "/admin/resumen" && op?.query?.partes === "impacto") throw new Error("Sin conexión");
      return base(ruta, op);
    });
    render(<Inicio />);
    const panel = await screen.findByTestId("impacto");
    expect(await within(panel).findByText(/Sin conexión/)).toBeTruthy();
    expect(within(panel).getByRole("button", { name: "Reintentar" })).toBeTruthy();
    expect(screen.getByTestId("necesitan-algo")).toBeTruthy();
    expect(screen.getByTestId("salud")).toBeTruthy();
  });

  it("si el dinero falla, la franja no se queda cargando: el aviso general ofrece reintentar", async () => {
    sesion = gestora(true);
    const base = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (ruta: string, op?: { query?: Record<string, unknown> }) => {
      if (ruta === "/reportes/dinero") throw new Error("Sin conexión");
      return base(ruta, op);
    });
    render(<Inicio />);
    expect(await screen.findByText("No se pudo cargar el tablero")).toBeTruthy();
    expect(screen.queryByText("Dinero")).toBeNull();
    expect(await screen.findByTestId("gestion")).toBeTruthy();
  });

  it("el SuperAdmin con «Todas» ve la salud de la plataforma y las empresas que necesitan algo", async () => {
    sesion = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
    render(<Inicio />);
    const salud = await screen.findByTestId("salud");
    expect(within(salud).getByRole("link", { name: /^Correos fallidos o rebotados en 7 días: 2\./ }).getAttribute("href")).toBe("/mensajes?estado=Fallido,Rebotado&desde=2026-11-12");
    expect(within(salud).getByText("3 de 4")).toBeTruthy();
    const necesitan = screen.getByTestId("necesitan-algo");
    expect(within(necesitan).getByRole("link", { name: /^Renting: Sin representante legal, Sin correo para respuestas\. Ir al Parametrizador$/ }).getAttribute("href")).toBe("/admin/empresas");
    // R4: sin OCR por revisar ni DP del mes en la salud (3 tarjetas), y el impacto del año entre la salud y las empresas.
    expect(within(salud).queryByText("OCR por revisar")).toBeNull();
    expect(within(salud).queryByText("Derechos de petición del mes")).toBeNull();
    const impactoPanel = await screen.findByTestId("impacto");
    expect(within(impactoPanel).getByText("Impacto de FLIT en 2026")).toBeTruthy();
    expect(within(impactoPanel).getByText("$ 26,3 M")).toBeTruthy();
    expect(within(impactoPanel).getByText(/^45 favorables \(4,6 % de los respondidos\)$/)).toBeTruthy();
    expect(within(impactoPanel).getByText("Aceptados de 12 solicitados")).toBeTruthy();
    expect(within(impactoPanel).getByText("Bancolombia")).toBeTruthy();
    const despues = (a: Element, b: Element) => a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING;
    expect(despues(salud, impactoPanel)).toBeTruthy();
    expect(despues(impactoPanel, necesitan)).toBeTruthy();
    // Con «Todas» no se pide la operación de ninguna empresa (eso es al elegir una); el impacto va en su propia llamada.
    expect(apiFetch.mock.calls.map(([ruta, op]) => `${ruta}${op?.query?.partes ? `?partes=${op.query.partes}` : ""}`).sort()).toEqual([
      "/admin/empresas",
      "/admin/resumen",
      "/admin/resumen?partes=impacto",
    ]);
  });

  describe("reportería para el gerente en el Inicio (Epic #14971, HU #14978)", () => {
    const ahora = new Date();
    const operacionGerente = () => {
      const r = operacion(true);
      return {
        ...r,
        datosAl: new Date(ahora.getTime() - 60_000).toISOString(),
        operacion: {
          ...r.operacion,
          calendario: r.operacion.calendario.map((c, i) => ({ ...c, caducan: i === 1 ? 36 : 0, prescriben: i === 1 ? 6 : 0, valor: i === 1 ? 26_000_000 : 0 })),
          placasPorValor: [
            { placa: "GZL987", cantidad: 33, organismos: 2, valor: 31_500_000 },
            { placa: "LLX518", cantidad: 23, organismos: 1, valor: 15_500_000 },
          ],
        },
      };
    };
    const conGerente = (sinCoactivo = false) =>
      apiFetch.mockImplementation(async (ruta: string) => {
        if (ruta === "/reportes/dinero") return sinCoactivo ? dinero : { ...dinero, dinero: { ...dinero.dinero, frentes: { ...dinero.dinero.frentes, cobroCoactivo: m(137, 126_000_000) } } };
        if (ruta === "/comparendos/operacion") return operacionGerente();
        throw new Error(`ruta sin simular: ${ruta}`);
      });

    it("AC1: dice a qué hora están actualizados los datos", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      expect(await screen.findByText(/^Actualizado a las \d{1,2}:\d{2}/)).toBeTruthy();
    });

    it("AC1: sin datosAl la franja no aparece", async () => {
      sesion = gestora(true);
      render(<Inicio />);
      await screen.findByTestId("gestion");
      expect(screen.queryByTestId("franja-actualizacion")).toBeNull();
    });

    it("AC2: «En cobro coactivo» está en Para hoy con su valor y abre la bandeja con cobroCoactivo=true", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      await waitFor(() => expect(screen.getByTestId("frente-cobroCoactivo").getAttribute("href")).toBe("/bandeja?cobroCoactivo=true&origen=inicio"));
      const t = screen.getByTestId("frente-cobroCoactivo");
      expect(t.getAttribute("aria-label")).toMatch(/^En cobro coactivo: 137 comparendos por un valor de \$\s126\.000\.000\. Con riesgo de embargo$/);
      // 7 tarjetas: 6 frentes y el descuento.
      expect(screen.getByTestId("para-hoy").querySelectorAll("[data-testid^=frente-]")).toHaveLength(7);
    });

    it("AC2: sin el módulo de reportes no aparece el cobro coactivo (no hay de dónde contarlo)", async () => {
      sesion = gestora(false);
      render(<Inicio />);
      await screen.findByTestId("frente-proximosAVencer");
      expect(screen.queryByTestId("frente-cobroCoactivo")).toBeNull();
    });

    it("AC3: el calendario dice el valor del mes y cada parte abre la bandeja con su rango", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      const cal = await screen.findByTestId("calendario");
      expect(within(cal).getByText(/^42 · \$\s26 M$/)).toBeTruthy();
      expect(within(cal).getByRole("link", { name: "36 caducan en dic 26. Ver en la bandeja" }).getAttribute("href")).toBe(
        "/bandeja?caducidadDesde=2026-12-01&caducidadHasta=2026-12-31&pagado=false&origen=inicio",
      );
      expect(within(cal).getByRole("link", { name: "6 prescriben en dic 26. Ver en la bandeja" }).getAttribute("href")).toBe(
        "/bandeja?prescripcionDesde=2026-12-01&prescripcionHasta=2026-12-31&pagado=false&origen=inicio",
      );
      // Un mes en 0 no lleva enlace.
      expect(within(cal).getAllByRole("link")).toHaveLength(2);
    });

    it("AC3: sin el módulo el calendario sigue solo con cantidades", async () => {
      sesion = gestora(false);
      render(<Inicio />);
      const cal = await screen.findByTestId("calendario");
      expect(within(cal).queryByText(/\$/)).toBeNull();
    });

    it("forma: calendario y placas en la misma fila; lo evitable debajo, a todo el ancho", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      const placas = await screen.findByTestId("placas-valor");
      const cal = screen.getByTestId("calendario");
      expect(placas.parentElement).toBe(cal.parentElement);
      expect(screen.getByTestId("evitables").parentElement).not.toBe(cal.parentElement);
    });

    it("AC4: vuelven las placas por valor y lo evitable, cada cifra abre la bandeja con el mismo número", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      const placas = await screen.findByTestId("placas-valor");
      expect(within(placas).getByRole("link", { name: /^GZL987: 33 comparendos por \$\s31\.500\.000\. Ver en la bandeja$/ }).getAttribute("href")).toBe(
        "/bandeja?placas=GZL987&pagado=false&origen=inicio",
      );
      const evitables = screen.getByTestId("evitables");
      expect(within(evitables).getByRole("link", { name: /^SOAT vencido \(D02\): 4 comparendos/ }).getAttribute("href")).toBe(
        "/bandeja?codigoInfraccion=D02&pagado=false&origen=inicio",
      );
      expect(within(evitables).getByRole("link", { name: /^Técnico-mecánica \(C35\): 2 comparendos/ }).getAttribute("href")).toBe(
        "/bandeja?codigoInfraccion=C35&pagado=false&origen=inicio",
      );
    });

    it("AC5: no se quita ninguna cifra: Para hoy, Dinero y el embudo siguen, y «Ver en Reportes» lleva al mismo lugar", async () => {
      sesion = gestora(true);
      conGerente();
      render(<Inicio />);
      await screen.findByTestId("placas-valor");
      for (const f of ["proximosAVencer", "caducidadInmediata", "sinContraventor", "rechazadosOt", "sinGestion", "descuento"]) expect(screen.getByTestId(`frente-${f}`)).toBeTruthy();
      expect(screen.getByTestId("kpis-dinero").childElementCount).toBe(4);
      expect(screen.getAllByRole("button", { name: /Ver en la bandeja$/ })).toHaveLength(5); // los 5 pasos del embudo (Frente 2: «Favorable por confirmar»)
      expect(screen.getByTestId("ver-en-reportes").getAttribute("href")).toBe("/reportes/gestion");
    });

    it("AC5: si la API aún no manda el cobro coactivo, no aparece una tarjeta vacía", async () => {
      sesion = gestora(true);
      conGerente(true);
      render(<Inicio />);
      await screen.findByTestId("frente-sinGestion");
      expect(screen.queryByTestId("frente-cobroCoactivo")).toBeNull();
    });
  });
});
