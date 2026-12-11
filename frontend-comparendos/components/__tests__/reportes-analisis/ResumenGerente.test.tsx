import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import ResumenPage from "@/app/(app)/reportes/page";
import { diaColombia } from "@/lib/format/date";
import { P } from "@/lib/nav";

// Epic #14971, HU #14979: Resumen del gerente. API, sesión y navegación simuladas: nada sale a la red.
// Uso de ejemplo: el gerente abre /reportes y ve «Lo que hay que saber», la cartera y el botón del informe en PDF.
const apiFetch = vi.fn();
const apiDownload = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiDownload: (...a: unknown[]) => apiDownload(...a),
}));
let sesion: unknown = null;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion, cargando: false, error: null }) }));
let busqueda = "desde=2026-11-01&hasta=2026-11-30";
vi.mock("next/navigation", () => ({ useSearchParams: () => new URLSearchParams(busqueda), useRouter: () => ({ replace: vi.fn(), push: vi.fn() }), usePathname: () => "/reportes" }));
const toast = vi.fn();
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: toast }) }));
vi.mock("recharts", async (original) => ({ ...(await original<typeof import("recharts")>()), ResponsiveContainer: () => null }));

const gestora = {
  usuario: { id: "u1", email: "g@x.test", esSuperAdmin: false },
  permisos: [P.bandejaVer, P.reportesVer],
  empresa: { id: "e1", nombre: "Gestora Uno", capacidades: { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: true } },
};
const superAdmin = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };

const dashboard = {
  alcance: { empresa: null, nit: null, desde: "2026-11-01", hasta: "2026-11-30" },
  kpis: { deudaActivaTotal: 4e9, comparendosConDeuda: 5975, dpFavorables: 18, dpDesfavorables: 11, tasaExitoDp: 0.62, dpSinRespuesta: 2, ahorroAcumulado: 9_800_000, radarCantidad: 421, radarValor: 288_100_000, radarHasta: "2026-12-22" },
  mensual: [],
  anual: { actual: [], anterior: [] },
  porNit: [],
};
const bandeja = (query: Record<string, string>) => ({ destino: "bandeja", ruta: "/bandeja", query });
const hallazgos = [
  { tipo: "cobroCoactivo", gravedad: "alerta", cifra: 137, unidad: "cantidad", titulo: "comparendos están en cobro coactivo", detalle: "$ 126 M con riesgo de embargo.", valor: 126e6, enlace: bandeja({ cobroCoactivo: "true" }) },
  { tipo: "concentracion", gravedad: "info", cifra: 31, unidad: "porcentaje", titulo: "de la deuda está en el 10 % de los vehículos", detalle: "258 vehículos tienen tres o más pendientes.", valor: null, enlace: { destino: "reportes", ruta: "/reportes/vehiculos", query: {} } },
  { tipo: "tendencia", gravedad: "alerta", cifra: 24, unidad: "porcentaje", titulo: "más infracciones en noviembre", detalle: "812 frente a un promedio de 655.", valor: null, enlace: null },
];
const parte = (cantidad: number, porcentaje: number, query: Record<string, string>) => ({ cantidad, valor: cantidad * 1_000_000, porcentaje, enlace: bandeja(query) });
const cartera = {
  pendientes: 5975,
  vehiculos: 4542,
  camara: parte(4243, 0.71, { fotomulta: "true", pagado: "false" }),
  evitables: parte(826, 0.138, { codigoInfraccion: "D02,C35", pagado: "false" }),
  // El coactivo cuenta también lo pagado: no es una parte de los pendientes y su porcentaje llega null (REX).
  coactivo: { ...parte(137, 0, { cobroCoactivo: "true" }), porcentaje: null },
  promedioPorVehiculo: 880_000,
  datosAl: new Date(Date.now() - 60_000).toISOString(),
};
const meses = ["2026-08", "2026-09", "2026-10", "2026-11"].map((periodo, i) => ({ periodo, cantidad: [600, 655, 710, 812][i], valor: 1e8 }));

type Resp = Record<string, () => unknown>;
let respuestas: Resp;
beforeEach(() => {
  sesion = gestora;
  busqueda = "desde=2026-11-01&hasta=2026-11-30";
  respuestas = {
    "/reportes/dashboard": () => dashboard,
    "/reportes/dinero": () => new Promise(() => {}),
    "/reportes/gerente/hallazgos": () => ({ hallazgos }),
    "/reportes/gerente/cartera": () => cartera,
    "/reportes/gerente/serie-infraccion": () => ({ meses }),
    "/monitoreo/nits": () => [],
    "/admin/empresas": () => [],
  };
  apiFetch.mockImplementation(async (r: string) => {
    const f = respuestas[r];
    if (!f) throw new Error(`ruta sin simular: ${r}`);
    return f();
  });
  apiDownload.mockResolvedValue({ aceptado: false });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  apiDownload.mockReset();
  toast.mockReset();
});


/** «Ver como tabla» abre un modal del kit (forma, Samuel). */
function abrirTabla(nombre: string): HTMLElement {
  fireEvent.click(screen.getByRole("button", { name: "Ver como tabla" }));
  return within(screen.getByRole("dialog", { name: nombre })).getByRole("table", { name: nombre });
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

describe("Resumen del gerente (Epic #14971, HU #14979)", () => {
  it("HU #14990: el Excel del Resumen trae «Lo que hay que saber» y «Cartera»; la serie sin abrir no sale y «Notas» lo dice", async () => {
    respuestas["/reportes/dinero"] = () => new Promise(() => {});
    render(<ResumenPage />);
    await screen.findByTestId("hallazgos");
    // El dinero sigue cargando: el botón espera (el archivo debe ser el de la pantalla).
    expect((screen.getByTestId("descargar-excel") as HTMLButtonElement).disabled).toBe(true);
  });

  it("HU #14990: con todo cargado, el libro lleva las hojas nuevas", async () => {
    respuestas["/reportes/dinero"] = () => Promise.reject(new Error("Error del servidor."));
    render(<ResumenPage />);
    await screen.findByTestId("hallazgos");
    await screen.findByTestId("cartera");
    const xml = await descargarExcel();
    for (const t of ["Deuda promedio por vehículo con pendientes", "Cobro coactivo", "comparendos están en cobro coactivo", "«Cartera»: a hoy (no depende del periodo).", "No se incluyó la hoja «Serie por fecha de infracción»: no se abrió en la pantalla."]) expect(xml).toContain(t);
  });

  it("AC1: los hallazgos salen en el orden de la API, con su cifra, y abren la bandeja o la pestaña con origen=reportes", async () => {
    render(<ResumenPage />);
    const panel = await screen.findByTestId("hallazgos");
    const tarjetas = within(panel).getAllByRole("listitem");
    expect(tarjetas.map((t) => t.textContent?.slice(0, 6))).toEqual(["137com", "31 %de", "+24 %m"]);
    expect(within(panel).getByRole("link", { name: /^137 comparendos están en cobro coactivo\./ }).getAttribute("href")).toBe("/bandeja?cobroCoactivo=true&origen=reportes");
    expect(within(panel).getByRole("link", { name: /^31 % de la deuda/ }).getAttribute("href")).toBe("/reportes/vehiculos");
    // La tendencia no trae enlace: es texto, no un enlace muerto.
    expect(within(panel).getAllByRole("link")).toHaveLength(2);
    // La alcance de la pantalla viaja: la API recibe el periodo.
    expect(apiFetch.mock.calls.find(([r]) => r === "/reportes/gerente/hallazgos")![1].query).toMatchObject({ desde: "2026-11-01", hasta: "2026-11-30" });
  });

  it("AC1: con un NIT elegido el enlace lo lleva (la query de la API nunca trae empresa ni NIT)", async () => {
    busqueda = "desde=2026-11-01&hasta=2026-11-30&nit=n1";
    render(<ResumenPage />);
    const panel = await screen.findByTestId("hallazgos");
    expect(within(panel).getByRole("link", { name: /^137/ }).getAttribute("href")).toBe("/bandeja?cobroCoactivo=true&nits=n1&origen=reportes");
  });

  it("AC1: sin hallazgos el panel no aparece; si fallan, avisa en su sitio y el resto del Resumen sigue", async () => {
    respuestas["/reportes/gerente/hallazgos"] = () => ({ hallazgos: [] });
    const { unmount } = render(<ResumenPage />);
    await screen.findByTestId("cartera");
    await waitFor(() => expect(apiFetch.mock.calls.some(([r]) => r === "/reportes/gerente/hallazgos")).toBe(true));
    expect(screen.queryByTestId("hallazgos")).toBeNull();
    unmount();
    respuestas["/reportes/gerente/hallazgos"] = () => Promise.reject(new Error("Error del servidor."));
    render(<ResumenPage />);
    expect(await screen.findByText(/No se pudieron cargar los hallazgos/)).toBeTruthy();
    expect(screen.getByTestId("cartera")).toBeTruthy();
    expect(screen.getByText("Radar de vencimientos")).toBeTruthy();
  });

  it("AC2: la cartera dice su base, cada parte con porcentaje y cantidad, y abre la bandeja con el mismo número", async () => {
    render(<ResumenPage />);
    const c = await screen.findByTestId("cartera");
    await within(c).findByText("Sobre 5.975 comparendos pendientes de 4.542 vehículos, a hoy.");
    expect(within(c).getByText("71 % · 4.243")).toBeTruthy();
    expect(within(c).getByText("13,8 % · 826")).toBeTruthy();
    expect(within(c).getByRole("link", { name: /^Detectados por cámara: 71 %/ }).getAttribute("href")).toBe("/bandeja?fotomulta=true&pagado=false&origen=reportes");
    expect(within(c).getByRole("link", { name: /^Evitables/ }).getAttribute("href")).toBe("/bandeja?codigoInfraccion=D02%2CC35&pagado=false&origen=reportes");
    // El coactivo, sin «%»: solo cantidad y valor, también en el nombre accesible.
    const coactivo = within(c).getByRole("link", { name: /^En cobro coactivo/ });
    expect(coactivo.getAttribute("aria-label")).toBe("En cobro coactivo: 137 comparendos por $\u00a0137.000.000. Ver en la bandeja");
    expect(coactivo.textContent).not.toMatch(/%/);
    expect(within(c).getByText("Deuda promedio por vehículo con pendientes")).toBeTruthy();
    expect(within(c).getByText("$ 880.000")).toBeTruthy();
    // La franja dice de cuándo son los datos.
    expect(screen.getByTestId("franja-actualizacion").textContent).toMatch(/^Actualizado a las/);
  });

  it("AC3: «Por fecha de infracción» se pide solo al elegirlo, no quita las series y lee el último mes", async () => {
    render(<ResumenPage />);
    await screen.findByTestId("cartera");
    expect(apiFetch.mock.calls.some(([r]) => r === "/reportes/gerente/serie-infraccion")).toBe(false);
    for (const s of ["Comparendos ingresados", "Valor ingresado", "DPs enviados", "DPs favorables", "Ahorro", "Pagos registrados por tipo"]) expect(screen.getByRole("button", { name: s })).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Por fecha de infracción" }));
    expect(await screen.findByTestId("lectura-tendencia")).toBeTruthy();
    // REX: si llega el hallazgo «tendencia», la pantalla dice su misma frase (la del backend y el PDF).
    expect(screen.getByTestId("lectura-tendencia").textContent).toBe("+24 % más infracciones en noviembre. 812 frente a un promedio de 655.");
    // HU #14980: cada mes abre la bandeja con lo impuesto en él, pagado o no (la serie cuenta todo).
    const tabla = abrirTabla("Infracciones por mes en que ocurrieron");
    expect(within(tabla).getByRole("link", { name: "nov 26: 812 infracciones. Ver en la bandeja" }).getAttribute("href")).toBe(
      "/bandeja?imposicionDesde=2026-11-01&imposicionHasta=2026-11-30&activos=todos&origen=reportes",
    );
    // Volver a una serie de siempre la deja como estaba.
    fireEvent.click(screen.getByRole("button", { name: "Comparendos ingresados" }));
    expect(screen.queryByTestId("serie-infraccion")).toBeNull();
  });

  it("AC3 (REX): sin hallazgo de tendencia, la lectura compara el último mes CERRADO; el mes en curso se ve rotulado «en curso»", async () => {
    // Cinco meses que terminan en el mes de hoy (Colombia): el de hoy va incompleto, con pocas infracciones.
    const hoy = diaColombia();
    const mes = (atras: number) => {
      const d = new Date(Date.UTC(Number(hoy.slice(0, 4)), Number(hoy.slice(5, 7)) - 1 - atras, 1));
      return `${d.getUTCFullYear()}-${String(d.getUTCMonth() + 1).padStart(2, "0")}`;
    };
    const serie = [4, 3, 2, 1, 0].map((atras, i) => ({ periodo: mes(atras), cantidad: [600, 655, 710, 812, 50][i], valor: 1e8 }));
    respuestas["/reportes/gerente/hallazgos"] = () => ({ hallazgos: hallazgos.filter((h) => h.tipo !== "tendencia") });
    respuestas["/reportes/gerente/serie-infraccion"] = () => ({ meses: serie });
    render(<ResumenPage />);
    await screen.findByTestId("hallazgos");
    fireEvent.click(screen.getByRole("button", { name: "Por fecha de infracción" }));
    const lectura = await screen.findByTestId("lectura-tendencia");
    // Compara el mes anterior (812) con los tres de antes (600, 655, 710), no los 50 del mes que va corriendo.
    expect(lectura.textContent).toMatch(/: 812 infracciones, 24 % más que el promedio de los tres meses anteriores \(655\)\.$/);
    const tabla = abrirTabla("Infracciones por mes en que ocurrieron");
    expect(within(tabla).getByText(/\(en curso\)$/)).toBeTruthy();
    expect(within(tabla).getAllByText(/\(en curso\)/)).toHaveLength(1);
  });

  it("AC3 (REX): el nombre accesible de cada mes usa el plural correcto", async () => {
    respuestas["/reportes/gerente/serie-infraccion"] = () => ({ meses: [{ periodo: "2026-05", cantidad: 1, valor: 500_000 }] });
    render(<ResumenPage />);
    await screen.findByTestId("cartera");
    fireEvent.click(screen.getByRole("button", { name: "Por fecha de infracción" }));
    await screen.findByTestId("lectura-tendencia").catch(() => null);
    const tabla = await (async () => {
      await waitFor(() => expect(screen.getByRole("button", { name: "Ver como tabla" })).toBeTruthy());
      return abrirTabla("Infracciones por mes en que ocurrieron");
    })();
    expect(within(tabla).getByRole("link", { name: "may 26: 1 infracción. Ver en la bandeja" })).toBeTruthy();
  });

  it("forma: la franja es sutil (punto y texto gris, sin etiqueta) y con datos viejos lo dice en texto", async () => {
    respuestas["/reportes/gerente/cartera"] = () => ({ ...cartera, datosAl: new Date(Date.now() - 31 * 86_400_000).toISOString() });
    render(<ResumenPage />);
    const franja = await screen.findByTestId("franja-actualizacion");
    expect(franja.textContent).toMatch(/^Datos al .+ · hace 31 días que no se actualizan$/);
    expect(franja.getAttribute("data-viejo")).toBe("true");
    expect(franja.querySelector(".kit-etiqueta")).toBeNull();
  });

  it("AC4: «Informe gerencial (PDF)» descarga con el periodo y el NIT aplicados; si falla, avisa y vuelve a estar disponible", async () => {
    busqueda = "desde=2026-11-01&hasta=2026-11-30&nit=n1";
    render(<ResumenPage />);
    const boton = await screen.findByTestId("informe-pdf");
    expect(boton.textContent).toBe("Informe gerencial (PDF)");
    fireEvent.click(boton);
    await waitFor(() => expect(toast).toHaveBeenCalledWith("Informe gerencial descargado.", "success"));
    expect(apiDownload).toHaveBeenCalledWith("/reportes/informe-gerencial.pdf", "informe-gerencial-2026-11-01-2026-11-30.pdf", { empresa: null, nit: "n1", desde: "2026-11-01", hasta: "2026-11-30" });
    apiDownload.mockRejectedValueOnce(new Error("No se pudo generar el informe gerencial. Intenta de nuevo en unos minutos."));
    fireEvent.click(boton);
    await waitFor(() => expect(toast).toHaveBeenLastCalledWith("No se pudo generar el informe gerencial. Intenta de nuevo en unos minutos.", "error"));
    expect((boton as HTMLButtonElement).disabled).toBe(false);
  });

  it("AC4: el SuperAdmin sin empresa lo ve desactivado y con la razón a la vista", async () => {
    sesion = superAdmin;
    render(<ResumenPage />);
    const boton = await screen.findByTestId("informe-pdf");
    expect((boton as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText("Elige una empresa para descargar su informe")).toBeTruthy();
    expect(boton.getAttribute("aria-describedby")).toBe("ayuda-informe-pdf");
  });
});
