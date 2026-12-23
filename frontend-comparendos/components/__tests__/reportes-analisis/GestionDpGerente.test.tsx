import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import GestionPage from "@/app/(app)/reportes/gestion/page";
import DpPage from "@/app/(app)/reportes/dp/page";
import { picoHoraDia } from "@/components/reportes/gerente/GestionGerente";
import { enTermino, textoEdad } from "@/components/reportes/gerente/DpGerente";
import { P } from "@/lib/nav";

// Epic #14971, HU #14980: Gestión y Derechos de petición del gerente. API, sesión y navegación simuladas.
// Uso de ejemplo: el gerente abre Reportes › Gestión y ve las infracciones más costosas, lo que no tiene notificación y
// cuándo ocurren; en Derechos de petición, el término, las tipologías y la edad al radicar.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
let sesion: unknown = null;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion, cargando: false, error: null }) }));
let busqueda = "";
let ruta = "/reportes/gestion";
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(busqueda), useRouter: () => ({ replace: vi.fn(), push: vi.fn() }), usePathname: () => ruta }));
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: vi.fn() }) }));
vi.mock("recharts", async (original) => ({ ...(await original<typeof import("recharts")>()), ResponsiveContainer: () => null }));

const gestora = {
  usuario: { id: "u1", email: "g@x.test", esSuperAdmin: false },
  permisos: [P.bandejaVer, P.reportesVer],
  empresa: { id: "e1", nombre: "Gestora Uno", capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: true } },
};

const operacion = {
  hoy: "2026-11-24",
  conValores: true,
  resumen: { pendientes: 42, valorPendiente: 130_900_000, vehiculos: 30, nuevos30: 7, resueltos30: 3 },
  gestion: { pasos: [{ estadoProceso: "SinProcesar", cantidad: 20 }], tasaExito: 0.25 },
  vehiculos: { conTresOMas: 2, concentracionDiezPorCiento: 0.253, top: [{ placa: "AAA111", cantidad: 5, organismos: 2, valor: 3_020_500 }] },
  infracciones: [{ codigo: "C29", descripcion: "Exceso de velocidad", cantidad: 30, valor: 90_000_000 }],
  evitables: { soat: { cantidad: 4, valor: 5_000_000 }, tecnicoMecanica: { cantidad: 2, valor: 1_000_000 } },
  calendario: [{ periodo: "2026-12", caducan: 36, prescriben: 6, valor: 26_000_000 }],
  antiguedad: [],
  dpPorOrganismo: [],
};
const gestion = { alcance: { empresa: "e1", nit: null, desde: null, hasta: null }, gestion: { conPeriodo: false, operacion, topOrganismos: [] } };
const celdas = Array.from({ length: 7 }, (_, d) => Array.from({ length: 8 }, (_, f) => (d === 4 && f === 5 ? 90 : d < 5 ? 10 : 2)));
const gerenteOperacion = {
  infraccionesCostosas: [
    { codigo: "C14", descripcion: "Sitios prohibidos", cantidad: 848, valor: 524_900_000 },
    { codigo: "C29", descripcion: "Velocidad", cantidad: 3414, valor: 2_100_000_000 },
    { codigo: "D02", descripcion: "Sin SOAT", cantidad: 434, valor: 542_800_000 },
  ],
  concentracionValor: 0.31,
  sinNotificacion: { cantidad: 891, valor: 656_200_000 },
  horaDia: { celdas, sinHora: 312 },
};
const fila = (clave: string, nombre: string) => ({ clave, nombre, enviados: 14, favorables: 7, desfavorables: 4, sinRespuesta: 3, diasPromedio: 19, tasaExito: 0.64 });
const dp = {
  alcance: { empresa: null, nit: null, desde: "2026-11-01", hasta: "2026-11-24" },
  dp: {
    tasaExito: 0.62, ahorro: 6_100_000, favorables: 18, desfavorables: 11, sinRespuesta: 4, enviados: 29,
    porOrganismo: [fila("o1", "Bogotá D.C."), fila("o2", "Cali")], porInfraccion: [], cruce: [], positivos: [], totalPositivos: 0,
    acumulado: [{ dia: "2026-11-01", enviados: 1, respondidos: 0 }], vencidos: [], totalVencidos: 0, consolidado: null,
  },
};
const gerenteDp = {
  respondidos: 29,
  aTiempo: 12,
  porOrganismo: [{ clave: "o1", respondidos: 11, aTiempo: 5 }],
  tipologias: [{ codigo: "DCI", nombre: "Caducidad", enviados: 12, valor: 7_400_000, favorables: 9, desfavorables: 3, tasaExito: 0.75 }],
  edad: { promedioDias: 335, tramos: [{ tramo: "Menos de 6 meses", cantidad: 4 }, { tramo: "De 6 a 12 meses", cantidad: 10 }] },
};

let respuestas: Record<string, () => unknown>;
beforeEach(() => {
  sesion = gestora;
  busqueda = "";
  respuestas = {
    "/reportes/gestion": () => gestion,
    "/reportes/gerente/operacion": () => gerenteOperacion,
    "/reportes/dp": () => dp,
    "/reportes/gerente/dp": () => gerenteDp,
    "/monitoreo/nits": () => [],
    "/admin/empresas": () => [],
  };
  apiFetch.mockImplementation(async (r: string) => {
    const f = respuestas[r];
    if (!f) throw new Error(`ruta sin simular: ${r}`);
    return f();
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});


/** «Ver como tabla» abre un modal del kit (forma, Samuel): se pulsa el botón del panel y se lee la tabla del diálogo. */
function abrirTabla(panel: HTMLElement, nombre: string): HTMLElement {
  expect(within(panel).queryByRole("table")).toBeNull();
  // Como con el teclado: el botón tiene el foco al abrir (en jsdom un clic no lo enfoca).
  const boton = within(panel).getByRole("button", { name: "Ver como tabla" });
  boton.focus();
  fireEvent.click(boton);
  const dialogo = screen.getByRole("dialog", { name: nombre });
  return within(dialogo).getByRole("table", { name: nombre });
}

/** Pulsa «Descargar Excel» y devuelve el XML del libro (STORE: el zip no está comprimido y se lee como texto). */
async function descargarExcel(): Promise<string> {
  let blob: Blob | null = null;
  let nombre = "";
  const crear = vi.spyOn(URL, "createObjectURL").mockImplementation((b) => {
    blob = b as Blob;
    return "blob:prueba";
  });
  const revocar = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
  const clic = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
    nombre = this.download;
  });
  await waitFor(() => expect((screen.getByTestId("descargar-excel") as HTMLButtonElement).disabled).toBe(false));
  fireEvent.click(screen.getByTestId("descargar-excel"));
  await waitFor(() => expect(nombre).not.toBe(""));
  const bytes = await new Promise<ArrayBuffer>((ok) => {
    const r = new FileReader();
    r.onload = () => ok(r.result as ArrayBuffer);
    r.readAsArrayBuffer(blob!);
  });
  crear.mockRestore();
  revocar.mockRestore();
  clic.mockRestore();
  return new TextDecoder().decode(bytes);
}

describe("Gestión del gerente (Epic #14971, HU #14980)", () => {
  it("HU #14990: el Excel de Gestión trae las hojas nuevas y «Notas» dice su base", async () => {
    ruta = "/reportes/gestion";
    render(<GestionPage />);
    await screen.findByTestId("infracciones-costosas");
    const xml = await descargarExcel();
    // Contenido que solo está en las hojas (los nombres también salen en «Notas»).
    for (const t of ["Pendientes sin fecha de notificación", "Viernes", "15 a 18 h", "Sitios prohibidos", "lo pendiente a hoy."]) expect(xml).toContain(t);
  });

  it("HU #14990: si lo nuevo falló, el Excel sale sin sus hojas y «Notas» lo dice", async () => {
    ruta = "/reportes/gestion";
    respuestas["/reportes/gerente/operacion"] = () => Promise.reject(new Error("Error del servidor."));
    render(<GestionPage />);
    await screen.findByText(/No se pudieron cargar las infracciones más costosas/);
    const xml = await descargarExcel();
    expect(xml).toContain("No se incluyó la hoja «Hora y día»: no cargó en la pantalla.");
    expect(xml).not.toContain("Lunes");
  });

  it("AC1: infracciones más costosas por valor y por cantidad, y cada una abre la bandeja con sus pendientes", async () => {
    ruta = "/reportes/gestion";
    render(<GestionPage />);
    const panel = await screen.findByTestId("infracciones-costosas");
    const codigos = () => within(panel).getAllByRole("link").filter((l) => !l.closest("details")).map((l) => l.textContent?.slice(0, 3));
    expect(codigos()).toEqual(["C29", "D02", "C14"]);
    fireEvent.click(within(panel).getByRole("button", { name: "Ordenar por cantidad" }));
    expect(codigos()).toEqual(["C29", "C14", "D02"]);
    expect(within(panel).getByRole("link", { name: /^C29 Velocidad: 3\.414 comparendos/ }).getAttribute("href")).toBe("/bandeja?codigoInfraccion=C29&pagado=false&origen=reportes");
  });

  it("AC1: con periodo y NIT, los enlaces nuevos llevan el mismo corte", async () => {
    ruta = "/reportes/gestion";
    busqueda = "desde=2026-06-01&hasta=2026-11-24&nit=n1";
    respuestas["/reportes/gestion"] = () => ({ ...gestion, alcance: { empresa: "e1", nit: "n1", desde: "2026-06-01", hasta: "2026-11-24" }, gestion: { ...gestion.gestion, conPeriodo: true } });
    render(<GestionPage />);
    // «Sin fecha de notificación» es ahora una tarjeta de la fila de arriba (forma, Samuel): la tarjeta es el enlace.
    await waitFor(() => expect(screen.getByTestId("sin-notificacion").getAttribute("href")).not.toBeNull());
    expect(screen.getByTestId("gestion-resumen").contains(screen.getByTestId("sin-notificacion"))).toBe(true);
    expect(screen.getByTestId("sin-notificacion").getAttribute("href")).toBe(
      "/bandeja?estadoLegal=SinNotificar&pagado=false&imposicionDesde=2026-06-01&imposicionHasta=2026-11-24&nits=n1&origen=reportes",
    );
    expect(apiFetch.mock.calls.find(([r]) => r === "/reportes/gerente/operacion")![1].query).toMatchObject({ desde: "2026-06-01", hasta: "2026-11-24", nit: "n1" });
  });

  it("AC1: la concentración por valor va al lado de la de cantidad, que no cambia", async () => {
    ruta = "/reportes/gestion";
    render(<GestionPage />);
    await screen.findByTestId("infracciones-costosas");
    expect(screen.getByTestId("vehiculos").textContent).toMatch(/el 10 % de los vehículos suma el 25,3 % de los comparendos y el 31 % de la deuda\./);
  });

  it("AC1: «Cuándo ocurren» nombra el pico, dice cuántos no tienen hora y deja ver todo como tabla", async () => {
    ruta = "/reportes/gestion";
    render(<GestionPage />);
    const panel = await screen.findByTestId("hora-dia");
    expect(within(panel).getByRole("img").getAttribute("aria-label")).toMatch(/viernes de 15 a 18 h \(90\)/);
    expect(within(panel).getByText("312 comparendos sin hora registrada no entran en el mapa.")).toBeTruthy();
    const tabla = abrirTabla(panel, "Infracciones por día y franja de 3 horas");
    expect(within(tabla).getAllByRole("row")).toHaveLength(8);
    expect(picoHoraDia([[0, 0], [0, 0]])).toBeNull();
  });

  it("AC3: el calendario y las infracciones tienen «Ver como tabla» con los mismos datos", async () => {
    ruta = "/reportes/gestion";
    render(<GestionPage />);
    await screen.findByTestId("infracciones-costosas");
    const cal = abrirTabla(screen.getByTestId("calendario"), "Calendario legal");
    expect(within(cal).getAllByRole("cell").map((c) => c.textContent)).toEqual(["dic 26", "36", "6", expect.stringMatching(/26\.000\.000/)]);
    // Escape cierra el modal y el foco vuelve al botón que lo abrió.
    fireEvent.keyDown(document.activeElement ?? document.body, { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(document.activeElement).toBe(within(screen.getByTestId("calendario")).getByRole("button", { name: "Ver como tabla" }));
    const inf = abrirTabla(screen.getByTestId("infracciones-costosas"), "Infracciones más costosas");
    expect(within(inf).getAllByRole("row")).toHaveLength(4);
  });

  it("AC5: si lo nuevo falla, Gestión sigue con todas sus cifras y avisa con Reintentar", async () => {
    ruta = "/reportes/gestion";
    respuestas["/reportes/gerente/operacion"] = () => Promise.reject(new Error("Error del servidor."));
    render(<GestionPage />);
    expect(await screen.findByText(/No se pudieron cargar las infracciones más costosas/)).toBeTruthy();
    for (const id of ["gestion-resumen", "vehiculos", "evitables", "calendario", "top-organismos"]) expect(screen.getByTestId(id)).toBeTruthy();
    expect(screen.getByTestId("vehiculos").textContent).toMatch(/25,3 % de los comparendos\./);
  });
});

describe("Derechos de petición del gerente (Epic #14971, HU #14980)", () => {
  it("HU #14990: el Excel de DP trae tipologías (con la nota del cohorte), edad y «En término» por organismo", async () => {
    ruta = "/reportes/dp";
    render(<DpPage />);
    await screen.findByTestId("dp-tipologias");
    const xml = await descargarExcel();
    for (const t of ["Promedio (días desde la infracción)", "Respondidos en término", "Cohorte: los derechos de petición radicados en el periodo", "Caducidad"]) expect(xml).toContain(t);
  });

  it("AC2: suma «Respondidos en término», «Edad al radicar» y la columna «En término» por organismo", async () => {
    ruta = "/reportes/dp";
    render(<DpPage />);
    const termino = await screen.findByTestId("dp-en-termino");
    expect(termino.textContent).toMatch(/41,4 %/);
    expect(termino.textContent).toMatch(/12 de 29 respondidos/);
    expect(screen.getByTestId("dp-edad-kpi").textContent).toMatch(/11 meses/);
    const tabla = within(screen.getByTestId("dp-por-organismo")).getByRole("table");
    expect(within(tabla).getByRole("columnheader", { name: "En término" })).toBeTruthy();
    const filas = within(tabla).getAllByRole("row").slice(1);
    expect(filas[0].textContent).toMatch(/5 de 11$/);
    expect(filas[1].textContent).toMatch(/—$/);
  });

  it("revisión visual: la tarjeta «Tasa de éxito» usa el plural correcto", async () => {
    ruta = "/reportes/dp";
    respuestas["/reportes/dp"] = () => ({ ...dp, dp: { ...dp.dp, favorables: 1, desfavorables: 0 } });
    render(<DpPage />);
    const kpis = await screen.findByTestId("dp-kpis");
    expect(kpis.textContent).toMatch(/1 favorable de 1 respondido ·/);
  });

  it("DP 2.0: dice en cuántas cartas salieron, solo donde son menos que los enviados", async () => {
    ruta = "/reportes/dp";
    respuestas["/reportes/dp"] = () => ({ ...dp, dp: { ...dp.dp, cartas: 5, porOrganismo: [{ ...fila("o1", "Bogotá D.C."), cartas: 3 }, { ...fila("o2", "Cali"), cartas: 14 }] } });
    render(<DpPage />);
    expect((await screen.findByTestId("dp-kpis")).textContent).toMatch(/Radicados en 5 cartas /);
    expect(within(screen.getByTestId("dp-por-organismo")).getAllByText(/^en \d+ cartas?$/).map((e) => e.textContent)).toEqual(["en 3 cartas"]);
  });

  it("AC2: tipologías con cantidad, valor y tasa, SIN enlace (la bandeja no filtra por fecha de radicación)", async () => {
    ruta = "/reportes/dp";
    render(<DpPage />);
    const t = await screen.findByTestId("dp-tipologias");
    expect(within(t).getByText(/^12 · \$\s7,4 M · 75 %$/)).toBeTruthy();
    expect(within(t).queryAllByRole("link")).toHaveLength(0);
    expect(abrirTabla(t, "Tipologías alegadas")).toBeTruthy();
  });

  it("AC5: si lo nuevo falla, la pestaña sigue con lo de siempre", async () => {
    ruta = "/reportes/dp";
    respuestas["/reportes/gerente/dp"] = () => Promise.reject(new Error("Error del servidor."));
    render(<DpPage />);
    expect(await screen.findByText(/No se pudieron cargar las tipologías/)).toBeTruthy();
    expect(screen.getByTestId("dp-kpis").children).toHaveLength(4);
    expect(within(screen.getByTestId("dp-por-organismo")).queryByRole("columnheader", { name: "En término" })).toBeNull();
  });

  it("textos de edad y término", () => {
    expect(textoEdad(45)).toBe("45 días");
    expect(textoEdad(1)).toBe("1 día");
    expect(textoEdad(335)).toBe("11 meses");
    expect(textoEdad(null)).toBe("—");
    expect(enTermino(5, 11)).toBe("5 de 11");
    expect(enTermino(0, 0)).toBe("—");
  });
});
