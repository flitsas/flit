import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { Gerencial } from "@/components/gerencial/Gerencial";
import type { EstadoSesion } from "@/components/ImpuestosShell";
import { BanderasProvider } from "@/lib/banderas";
import { destinoGerencialViejo } from "@/lib/flota/rutas";
import type { SesionImpuestos } from "@/lib/sesion";

// Uso de ejemplo: /reportes/gerencial (D13). Guarda con impuestos.gerencial.ver; SA sin compañía = «Todas las compañías».
// Vistas: Resumen (cascada y presupuesto, F7), Descuento y vencimientos (F8), Composición (F9), Auditoría con drill-down
// (F10), Proyección 2027 (G3). Filtros compartidos y exportación (F11). Montos de prueba sin datos reales.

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
let proyeccion: () => Response;
let auditoriaTotal = 1;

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
    if (ruta === "/gerencial/kpis")
      return Response.json({
        anio: 2026,
        presupuesto,
        cascada: { liquidado: 80 * M, descuentoInformado: 5 * M, pagado: 60 * M, pendiente: 20 * M },
        kpis: [{ clave: "pagado", nombre: "Pagado", valor: 60 * M, porcentajeInformado: 70, porcentajeInferido: 30, vigenciasSinDato: 2 }],
      });
    if (ruta === "/gerencial/descuentos")
      return Response.json({
        porDepartamento: [
          { codigo: "05", nombre: "Antioquia", descuentoInformado: 3 * M, sinDatoDescuento: false, sinFechaLimite: false },
          { codigo: "11", nombre: "Bogotá D.C.", descuentoInformado: null, sinDatoDescuento: true, sinFechaLimite: false },
          { codigo: "50", nombre: "Meta", descuentoInformado: 1 * M, sinDatoDescuento: false, sinFechaLimite: true },
        ],
        recibosPorVencer: [{ departamento: "Antioquia", placas: 12, fechaLimite: "2026-12-16", totalADesembolsar: 14_200_000 }],
      });
    if (ruta === "/gerencial/composicion")
      return Response.json({
        porDepartamento: [{ etiqueta: "Antioquia", placas: 10, total: 5 * M }],
        porServicio: [
          { etiqueta: "Particular", placas: 8, total: 4 * M },
          { etiqueta: "Exento / Sin obligación", placas: 2, total: null },
        ],
        porEnergia: null,
        porAntiguedad: null,
      });
    if (ruta === "/gerencial/auditoria") {
      const placa = url.searchParams.get("placa");
      const items =
        placa === "ABC123"
          ? [
              {
                obligacionId: "o1",
                placa: "ABC123",
                vigencia: 2025,
                departamento: "Antioquia",
                estado: "PAGADA",
                fuentePago: "INFERIDO",
                reglaCierre: "PAZ_Y_SALVO",
                ejecucionesCierre: [
                  { id: "E8", fecha: "2026-03-01T15:00:00Z" },
                  { id: "E9", fecha: "2026-04-20T15:00:00Z" },
                ],
                ejecucionCierreId: "E9",
                total: 884000,
              },
            ]
          : [];
      return Response.json({ items, total: placa === "ABC123" ? auditoriaTotal : 0, page: 1, pageSize: 20 });
    }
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
  auditoriaTotal = 1;
  proyeccion = () =>
    Response.json({
      anio: 2027,
      escenarios: [
        { clave: "optimista", nombre: "Optimista", total: 90 * M },
        { clave: "base", nombre: "Base", total: 100 * M },
        { clave: "conservador", nombre: "Conservador", total: 115 * M },
      ],
    });
  vi.stubGlobal("fetch", api());
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const kpisPedidos = () => llamadas.filter((u) => u.pathname.endsWith("/gerencial/kpis"));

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
});

describe("F7 — Resumen y presupuesto", () => {
  it("cascada Presupuesto → Liquidado → Descuento informado por el portal → Pagado → Pendiente y la mezcla de fuentes", async () => {
    conSesion(ADMIN);
    montar();
    const cascada = await screen.findByRole("list", { name: "Cascada presupuestal 2026" });
    expect(within(cascada).getAllByRole("listitem").map((li) => li.querySelector("span")?.textContent)).toEqual([
      "Presupuesto",
      "Liquidado",
      "Descuento informado por el portal",
      "Pagado",
      "Pendiente",
    ]);
    expect(screen.getByText("70 % informado o registrado · 30 % inferido")).toBeInTheDocument();
  });

  it("editar presupuesto: $120 M recalcula la cascada", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("list", { name: "Cascada presupuestal 2026" });
    fireEvent.click(screen.getByRole("button", { name: "Editar presupuesto" }));
    fireEvent.change(screen.getByLabelText("Presupuesto 2026"), { target: { value: "120000000" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar presupuesto" }));
    await waitFor(() => expect(puts).toEqual([{ ruta: "/gerencial/presupuestos/2026", cuerpo: { monto: 120000000 } }]));
    const cascada = await screen.findByRole("list", { name: "Cascada presupuestal 2026" });
    await waitFor(() => expect(within(cascada).getAllByRole("listitem")[0]).toHaveTextContent("120.000.000"));
  });

  it("sin presupuesto: el aviso y la cascada empieza en Liquidado", async () => {
    presupuesto = null;
    conSesion(ADMIN);
    montar();
    expect(await screen.findByText("Define el presupuesto 2026 para ver la ejecución")).toBeInTheDocument();
    const cascada = screen.getByRole("list", { name: "Cascada presupuestal 2026" });
    expect(within(cascada).getAllByRole("listitem")[0].querySelector("span")?.textContent).toBe("Liquidado");
  });
});

describe("F8 — Descuento y vencimientos", () => {
  it("descuento informado por departamento sin porcentajes; Meta sin fecha límite y fuera de la tabla de recibos", async () => {
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Descuento y vencimientos" }));
    const descuento = await screen.findByRole("table", { name: "Descuento informado por el portal" });
    expect(within(descuento).queryByText(/%/)).toBeNull();
    const meta = within(descuento).getAllByRole("row").find((r) => within(r).queryByText("Meta"))!;
    expect(within(meta).getByText("El portal no informa fecha límite")).toBeInTheDocument();
    const bogota = within(descuento).getAllByRole("row").find((r) => within(r).queryByText("Bogotá D.C."))!;
    expect(within(bogota).getByText("Sin dato")).toBeInTheDocument();
    const recibos = screen.getByRole("table", { name: "Recibos por vencer" });
    expect(within(recibos).getByText("12")).toBeInTheDocument();
    expect(within(recibos).queryByText("Meta")).toBeNull();
  });
});

describe("F9 — Composición", () => {
  it("por departamento, servicio, energía y antigüedad, con «Exento / Sin obligación»", async () => {
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Composición" }));
    expect(await screen.findByText("Exento / Sin obligación")).toBeInTheDocument();
    for (const t of ["Por departamento", "Por servicio", "Por energía", "Por antigüedad"]) expect(screen.getByRole("heading", { name: t })).toBeInTheDocument();
  });

  it("atributos no disponibles (QA o PDN con G-12 sin resolver): «No disponible en este ambiente»", async () => {
    conSesion(ADMIN);
    montar(false);
    fireEvent.click(await screen.findByRole("tab", { name: "Composición" }));
    expect(await screen.findAllByText("No disponible en este ambiente")).toHaveLength(2);
  });
});

describe("F10 — Auditoría con drill-down", () => {
  it("buscar ABC123: la vigencia 2025 lleva al detalle con la ejecución que la cerró, con la regla y las dos fechas", async () => {
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Auditoría" }));
    fireEvent.change(await screen.findByLabelText("Placa"), { target: { value: "abc123" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    const enlace = await screen.findByRole("link", { name: "2025" });
    expect(enlace).toHaveAttribute("href", "/liquidaciones/placas/ABC123?ejecucion=E9");
    const fila = enlace.closest("tr")!;
    expect(within(fila).getByText(/Paz y salvo/)).toBeInTheDocument();
    expect(within(fila).getByText(/01\/03\/2026/)).toBeInTheDocument();
    expect(within(fila).getByText(/20\/04\/2026/)).toBeInTheDocument();
  });

  it("una placa que no es de mi compañía: «Sin resultados»", async () => {
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Auditoría" }));
    fireEvent.change(await screen.findByLabelText("Placa"), { target: { value: "ZZZ999" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    expect(await screen.findByText("Sin resultados")).toBeInTheDocument();
  });
});

describe("F11 — filtros globales y exportación", () => {
  it("los filtros de Resumen se aplican en Composición", async () => {
    conSesion(ADMIN);
    montar();
    await screen.findByRole("list", { name: "Cascada presupuestal 2026" });
    fireEvent.change(await screen.findByLabelText("Departamento"), { target: { value: "05" } });
    fireEvent.change(screen.getByLabelText("Energía"), { target: { value: "ELECTRICO" } });
    fireEvent.click(screen.getByRole("tab", { name: "Composición" }));
    await waitFor(() => {
      const ultima = llamadas.filter((u) => u.pathname.endsWith("/gerencial/composicion")).at(-1);
      expect(ultima?.searchParams.get("departamento")).toBe("05");
      expect(ultima?.searchParams.get("energia")).toBe("ELECTRICO");
    });
  });

  it("Auditoría: «Exportar Excel» descarga el archivo (o el .zip) y el PDF de más de 1.000 filas avisa", async () => {
    auditoriaTotal = 60000;
    conSesion(ADMIN);
    const nombres: string[] = [];
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      nombres.push(this.download);
    });
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: () => "blob:x", revokeObjectURL: () => {} }));
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Auditoría" }));
    fireEvent.change(await screen.findByLabelText("Placa"), { target: { value: "ABC123" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByRole("link", { name: "2025" });
    expect(screen.getByText("El PDF admite hasta 1.000 filas. Usa Excel.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Exportar Excel/ }));
    await waitFor(() => expect(nombres).toEqual(["exp-9.zip"]));
  });
});

describe("G3 — Proyección 2027", () => {
  it("tres escenarios rotulados como estimación", async () => {
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Proyección 2027" }));
    expect(await screen.findByText("Estimación, no es una liquidación")).toBeInTheDocument();
    for (const e of ["Optimista", "Base", "Conservador"]) expect(screen.getByText(e)).toBeInTheDocument();
  });

  it("catálogo sin validar: el aviso", async () => {
    proyeccion = () => Response.json({ code: "CATALOGO_NO_VALIDADO" }, { status: 409 });
    conSesion(ADMIN);
    montar();
    fireEvent.click(await screen.findByRole("tab", { name: "Proyección 2027" }));
    expect(await screen.findByText("La proyección estará disponible cuando se valide el catálogo 2027")).toBeInTheDocument();
  });
});
