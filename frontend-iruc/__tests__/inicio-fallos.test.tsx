import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { InicioIruc } from "@/components/InicioIruc";
import { ApiError } from "@/lib/api";
import type { DatosInicio } from "@/lib/inicio/api";
import { construirPendientes } from "@/lib/inicio/analisis";
import {
  estadoProveedor,
  fallosAltos,
  fuenteInicio,
  porVencer,
  promedioDiarioFallos,
  segundos,
  textoMotivo,
  type FuenteInicio,
  type ProveedorFallos,
  type ReporteFallos,
  type VenceHabilitacion,
} from "@/lib/inicio/fallos";
import type { CupoServicio, MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));
const apiFetch = vi.hoisted(() => vi.fn());
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch }));

beforeEach(() => {
  push.mockClear();
  apiFetch.mockReset();
  olvidarColumnasEnMemoria();
  window.history.replaceState(null, "", "/");
});

const HOY = "2026-12-21";

// ---------- lógica pura ----------

describe("motivo legible", () => {
  it("el texto del servidor manda; sin él se traduce el código; sin motivo, «Sin motivo registrado»", () => {
    expect(textoMotivo("proveedor_sin_respuesta", "Sin respuesta del proveedor")).toBe("Sin respuesta del proveedor");
    expect(textoMotivo("dato_invalido")).toBe("Dato inválido");
    expect(textoMotivo("credencial_rechazada")).toBe("Credencial rechazada");
    expect(textoMotivo("sin_motivo", "algo")).toBe("Sin motivo registrado");
    expect(textoMotivo(null, null)).toBe("Sin motivo registrado");
    expect(textoMotivo("codigo_nuevo")).toBe("Otro motivo");
  });
});

describe("estado de proveedor", () => {
  it("normal desde 95, atención de 90 a menos de 95, degradado por debajo de 90", () => {
    expect(estadoProveedor(100)).toBe("normal");
    expect(estadoProveedor(95)).toBe("normal");
    expect(estadoProveedor(94.9)).toBe("atencion");
    expect(estadoProveedor(90)).toBe("atencion");
    expect(estadoProveedor(89.9)).toBe("degradado");
    expect(estadoProveedor(0)).toBe("degradado");
  });
});

describe("fallos de hoy y lo normal", () => {
  it("promedio diario de los 29 días anteriores; sin consultas antes, sin base", () => {
    expect(promedioDiarioFallos({ consultas: 300, fallidas: 87 }, 0, 10)).toBe(3);
    expect(promedioDiarioFallos({ consultas: 300, fallidas: 90 }, 3, 10)).toBe(3);
    expect(promedioDiarioFallos({ consultas: 10, fallidas: 4 }, 4, 10)).toBeNull();
  });
  it("alerta con 5 o más y el doble de lo normal; sin base, con 5 o más", () => {
    expect(fallosAltos(4, null)).toBe(false);
    expect(fallosAltos(5, null)).toBe(true);
    expect(fallosAltos(11, 3)).toBe(true);
    expect(fallosAltos(6, 3)).toBe(true);
    expect(fallosAltos(7, 4)).toBe(false);
    expect(fallosAltos(5, 0)).toBe(true);
  });
  it("segundos con un decimal", () => {
    expect(segundos(6800)).toBe("6,8 s");
    expect(segundos(null)).toBe("—");
  });
});

const prov = (proveedor: string, consultas: number, tasaExito: number): ProveedorFallos => ({
  proveedor,
  consultas,
  exitosas: 0,
  fallidas: 0,
  tasaExito,
  duracionPromedioMs: 1000,
  duracionP95Ms: 2000,
});
const base = { hoy: HOY, habilitaciones: [], puedeVerCupo: true };

describe("Para atender: fallos, proveedores y vencimientos del SuperAdmin", () => {
  it("fallos altos de hoy, con la frase de lo normal si hay base", () => {
    const [r] = construirPendientes({ ...base, fallosHoy: { hoy: 11, normal: 3 } });
    expect(r).toMatchObject({
      severidad: "peligro",
      titulo: "Hoy fallaron 11 consultas",
      detalle: "Lo normal son 3. Quedan registradas; no se cobran.",
      accion: { destino: "fallos", texto: "Ver fallos" },
    });
  });
  it("sin base no dice «lo normal»; con pocos fallos no avisa", () => {
    const [r] = construirPendientes({ ...base, fallosHoy: { hoy: 5, normal: null } });
    expect(r.detalle).not.toContain("Lo normal");
    expect(construirPendientes({ ...base, fallosHoy: { hoy: 4, normal: null } })).toEqual([]);
    expect(construirPendientes({ ...base, fallosHoy: { hoy: 7, normal: 4 } })).toEqual([]);
  });
  it("el SuperAdmin ve el botón hacia Proveedores", () => {
    const [r] = construirPendientes({ ...base, superAdmin: true, fallosHoy: { hoy: 9, normal: 2 } });
    expect(r.accion).toEqual({ destino: "proveedores", texto: "Ver proveedores" });
  });
  it("proveedor degradado: menos de 90 % con al menos 20 consultas", () => {
    const r = construirPendientes({ ...base, proveedores: [prov("Verifik", 100, 78), prov("RUNT", 100, 97), prov("SIMIT", 10, 50), prov("Otro", 100, 90)] });
    expect(r.map((x) => x.titulo)).toEqual(["Verifik responde mal"]);
    expect(r[0].detalle).toContain("78 %");
  });
  it("vencimiento por compañía a 30 días o menos, ordenado", () => {
    const r = construirPendientes({
      ...base,
      vencenCompania: [
        { id: "a", compania: "Andina", servicio: "RUNT", dias: 12, fin: "2027-01-02T00:00:00Z" },
        { id: "b", compania: "Sur", servicio: "Licencia", dias: 5, fin: "2026-12-26T00:00:00Z" },
        { id: "c", compania: "Norte", servicio: "SIMIT", dias: 45, fin: "2027-02-04T00:00:00Z" },
      ],
    });
    expect(r.map((x) => x.titulo)).toEqual(["Sur: Licencia vence en 5 días", "Andina: RUNT vence en 12 días"]);
    expect(r[0].severidad).toBe("peligro");
    expect(r[1].severidad).toBe("atencion");
  });
  it("orden: peligro antes que aviso y, entre peligros, fallos, proveedor y agotado", () => {
    const r = construirPendientes({
      hoy: HOY,
      habilitaciones: [{ id: "x", nombre: "X", total: 10, usado: 10 }],
      puedeVerCupo: true,
      fallosHoy: { hoy: 9, normal: 1 },
      proveedores: [prov("Verifik", 50, 70)],
      vencenCompania: [{ id: "a", compania: "A", servicio: "S", dias: 20, fin: "2027-01-10T00:00:00Z" }],
    });
    expect(r.map((x) => x.id).slice(0, 3)).toEqual(["fallos-hoy", "proveedor-Verifik", "agotado-x-0"]);
    expect(r.at(-1)?.severidad).toBe("atencion");
  });
});

describe("cupos por vencer", () => {
  const f = (id: string, fin: string | null, dias: number | null, tenantId = "t1"): VenceHabilitacion => ({
    id,
    tenantId,
    cliente: "C",
    servicioNombre: "S",
    estado: "Activo",
    fin,
    diasParaVencer: dias,
  });
  it("del más cercano al más lejano, sin vencidos ni los que no vencen; calcula los días si faltan", () => {
    const r = porVencer([f("a", "2027-02-01T00:00:00Z", 40), f("b", "2026-12-25T00:00:00Z", null), f("c", null, null), f("d", "2026-12-01T00:00:00Z", -20), f("e", "2027-01-01T00:00:00Z", 11)], HOY);
    expect(r.map((x) => [x.id, x.dias])).toEqual([
      ["b", 4],
      ["e", 11],
      ["a", 40],
    ]);
  });
  it("filtra por compañía", () => {
    expect(porVencer([f("a", "2027-01-01T00:00:00Z", 11, "t1"), f("b", "2027-01-01T00:00:00Z", 11, "t2")], HOY, "t2").map((x) => x.id)).toEqual(["b"]);
  });
});

describe("fuente: privacidad y paginación", () => {
  const crudo = {
    global: false,
    totales: { consultas: 1, exitosas: 1, fallidas: 0, tasaExito: 100 },
    porMotivo: [],
    porServicio: [],
    porProveedor: [prov("Verifik", 1, 100)],
    masLenta: { servicio: "s", duracionMs: 1, ocurridoEn: "2026-12-21T00:00:00Z" },
  };
  it("al cliente no se le pasan proveedores ni tiempos aunque el servidor los mande", async () => {
    apiFetch.mockResolvedValue(crudo);
    const r = await fuenteInicio.fallos({ desde: "2026-11-22", hasta: HOY }, false);
    expect(r.porProveedor).toBeNull();
    expect(r.masLenta).toBeNull();
  });
  it("el SuperAdmin sí los recibe", async () => {
    apiFetch.mockResolvedValue(crudo);
    const r = await fuenteInicio.fallos({ desde: "2026-11-22", hasta: HOY }, true);
    expect(r.porProveedor).toHaveLength(1);
    expect(r.masLenta?.duracionMs).toBe(1);
  });
  it("pide los vencimientos de a 50 y avisa si se corta", async () => {
    const pagina = (n: number) => Array.from({ length: n }, (_, i) => ({ id: `${n}-${i}` }));
    apiFetch.mockResolvedValueOnce(pagina(50)).mockResolvedValueOnce(pagina(7));
    const r = await fuenteInicio.vencimientos();
    expect(r.filas).toHaveLength(57);
    expect(r.truncado).toBe(false);
    expect(apiFetch.mock.calls[0][0]).toContain("pagina=1&tamano=50");
    expect(apiFetch.mock.calls[1][0]).toContain("pagina=2&tamano=50");
    apiFetch.mockReset();
    apiFetch.mockResolvedValue(pagina(50));
    const llena = await fuenteInicio.vencimientos();
    expect(llena.truncado).toBe(true);
  });
});

// ---------- pantalla ----------

const datosBase = (over: Partial<DatosInicio> = {}): DatosInicio => ({
  hoy: HOY,
  habilitaciones: [{ id: "ficha", nombre: "Consulta de ficha", total: 100, usado: 10 }],
  consultasDelMes: [
    {
      id: "1",
      fecha: "2026-12-21T15:00:00Z",
      servicioId: "ficha",
      servicio: "Consulta de ficha",
      usuario: "u1",
      nombreUsuario: "Ana Pérez",
      origen: "web",
      resultado: "Fallida",
      motivo: "proveedor_sin_respuesta",
      motivoTexto: "El proveedor no respondió",
    },
    {
      id: "2",
      fecha: "2026-12-20T15:00:00Z",
      servicioId: "ficha",
      servicio: "Consulta de ficha",
      usuario: "u1",
      nombreUsuario: "Ana Pérez",
      origen: "web",
      resultado: "Fallida",
      motivo: "sin_motivo",
      motivoTexto: "Sin motivo registrado",
    },
    { id: "3", fecha: "2026-12-20T16:00:00Z", servicioId: "ficha", servicio: "Consulta de ficha", usuario: "u1", origen: "web", resultado: "Exitosa" },
  ],
  consultasHoy: 1,
  fallidasDelMes: 2,
  gastoDelMes: 1500,
  filasMes: [{ tenantId: "t1", cliente: "Transportes Norte", servicio: "ficha", consultas: 3, exitosas: 1, fallidas: 2, ingreso: 1500, costo: null, margen: null }],
  mesAnterior: { consultas: 10, exitosas: 9, fallidas: 1, ingreso: 9000 },
  ...over,
});

const reporte = (over: Partial<ReporteFallos> = {}): ReporteFallos => ({
  global: false,
  totales: { consultas: 300, exitosas: 280, fallidas: 20, tasaExito: 93.3 },
  porMotivo: [
    { motivo: "proveedor_sin_respuesta", motivoTexto: "El proveedor no respondió", cantidad: 12 },
    { motivo: "sin_motivo", motivoTexto: "Sin motivo registrado", cantidad: 8 },
  ],
  porServicio: [{ servicio: "ficha", consultas: 200, exitosas: 180, fallidas: 20, tasaExito: 90 }],
  porProveedor: null,
  masLenta: null,
  ...over,
});
const fuente = (over: Partial<FuenteInicio> = {}): FuenteInicio => ({
  fallos: vi.fn(async () => reporte()),
  envios: vi.fn(async () => ({ total: 0, activas: 0, enPausa: 0, programaciones: [] })),
  avisos: vi.fn(async () => ({ total: 0, truncado: false, avisos: [] })),
  vencimientos: vi.fn(async () => ({ filas: [], truncado: false })),
  serieSemanal: vi.fn(async () => ({ disponible: false, semanas: [] })),
  recargasRecientes: vi.fn(async () => ({ generadoEn: "", total: 0, truncado: false, totalMes: 0, cantidadMes: 0, recargas: [], disponible: false })),
  enviosFallidos: vi.fn(async () => ({ total: 0, programaciones: [], disponible: false })),
  ...over,
});
const srv = (over: Partial<CupoServicio> = {}): CupoServicio => ({
  habilitacionId: "h1",
  servicioCodigo: "ficha",
  servicioNombre: "Consulta de ficha",
  cuposDisponibles: 90,
  alcanzaDias: 30,
  periodoFin: "2027-06-01T00:00:00Z",
  diasParaVencer: 160,
  ...over,
});
const miCupo = (): MiCupoRepositorio => ({
  cupo: vi.fn(async () => ({ servicios: [srv()] })),
  recargas: vi.fn(async () => ({ total: 0, pagina: 1, tamano: 5, filas: [] })),
});
const usuarios = (truncado = false) => ({
  porUsuario: vi.fn(async () => ({ filas: [{ usuario: "u1", nombreUsuario: "Ana Pérez", consultas: 5, exitosas: 4, fallidas: 1, gasto: 100 }], truncado })),
});
const tabs = () => screen.getAllByRole("tab").map((t) => t.textContent);

describe("Pestaña Fallos del cliente", () => {
  it("tarjetas, motivos legibles, fallos por servicio y fallidas recientes con motivo; sin proveedor ni tiempos", async () => {
    const f = fuente({
      fallos: vi.fn(async () => reporte({ porProveedor: [prov("Verifik", 100, 50)], masLenta: { servicio: "x", duracionMs: 9000, ocurridoEn: "2026-12-21T00:00:00Z" } })),
    });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} vistaInicial="fallos" fuente={f} />);
    expect(await screen.findByText("Fallidas del mes")).toBeInTheDocument();
    expect(screen.getByText("Fallos hoy")).toBeInTheDocument();
    expect(await screen.findByText("Por qué fallan")).toBeInTheDocument();
    expect((await screen.findAllByText("El proveedor no respondió")).length).toBeGreaterThan(0);
    expect(screen.getAllByText("Sin motivo registrado").length).toBeGreaterThan(0);
    const servicios = await screen.findByTestId("barras-fallos-servicio");
    expect(within(servicios).getByText("Consulta de ficha")).toBeInTheDocument();
    const recientes = screen.getByRole("table", { name: "Fallidas recientes" });
    expect(within(recientes).getAllByText("Ana Pérez").length).toBeGreaterThan(0);
    expect(screen.queryByText(/Verifik/)).toBeNull();
    expect(screen.queryByText(/9,0 s|p95|Tiempo promedio/)).toBeNull();
    expect(f.fallos).toHaveBeenCalledWith(expect.anything(), false);
    fireEvent.click(screen.getByRole("button", { name: "Ver historial" }));
    expect(push).toHaveBeenCalledWith("/historial");
  });

  it("«Lo normal son N» solo si hay base", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} vistaInicial="fallos" fuente={fuente()} />);
    expect(await screen.findByText("Lo normal son 1")).toBeInTheDocument();
  });

  it("sin base de consultas anteriores no dice «lo normal»", async () => {
    const f = fuente({ fallos: vi.fn(async () => reporte({ totales: { consultas: 1, exitosas: 0, fallidas: 1, tasaExito: 0 } })) });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} vistaInicial="fallos" fuente={f} />);
    await screen.findByText("Fallos hoy");
    expect(await screen.findByText("Por qué fallan")).toBeInTheDocument();
    expect(screen.queryByText(/Lo normal son/)).toBeNull();
  });

  it("error con reintento en los bloques del servidor; la tabla de recientes sigue", async () => {
    const fallos = vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValue(reporte());
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} vistaInicial="fallos" fuente={fuente({ fallos })} />);
    expect(await screen.findByText("No se pudieron cargar los motivos de los fallos.")).toBeInTheDocument();
    expect(screen.getByRole("table", { name: "Fallidas recientes" })).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole("button", { name: /Reintentar/ })[0]);
    expect(await screen.findByTestId("barras-fallos-servicio")).toBeInTheDocument();
  });

  it("sin fallos, estado vacío", async () => {
    const f = fuente({ fallos: vi.fn(async () => reporte({ porMotivo: [], porServicio: [] })) });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase({ consultasDelMes: [] }))} vistaInicial="fallos" fuente={f} />);
    expect(await screen.findByText("No hubo fallos en los últimos 30 días.")).toBeInTheDocument();
    expect(screen.getByText("No hay consultas fallidas este mes.")).toBeInTheDocument();
  });

  it("403: dice que el rol no puede verlos y no ofrece reintentar", async () => {
    const f = fuente({ fallos: vi.fn(async () => Promise.reject(new ApiError(403, "no"))) });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} vistaInicial="fallos" fuente={f} />);
    expect((await screen.findAllByText("Tu rol no puede ver los fallos.")).length).toBeGreaterThan(0);
    expect(screen.queryByRole("button", { name: /Reintentar/ })).toBeNull();
  });
});

describe("Pestañas por rol", () => {
  it("cliente administrador: Resumen, Consumo, Fallos y Cupo y recargas", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={fuente()} />);
    await screen.findByRole("tablist");
    expect(tabs()).toEqual(["Resumen", "Consumo", "Fallos", "Cupo y recargas"]);
  });
  it("usuario común: sin Cupo y recargas, y sin envíos ni avisos", async () => {
    const f = fuente();
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} fuente={f} />);
    await screen.findByRole("tablist");
    expect(tabs()).toEqual(["Resumen", "Consumo", "Fallos"]);
    expect(f.envios).not.toHaveBeenCalled();
    expect(f.avisos).not.toHaveBeenCalled();
  });
  it("SuperAdmin: Resumen, Compañías, Proveedores y Cupo y recargas", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} fuente={fuente()} />);
    await screen.findByRole("tablist");
    expect(tabs()).toEqual(["Resumen", "Compañías", "Proveedores", "Cupo y recargas"]);
  });
});

describe("Pestaña Proveedores del SuperAdmin", () => {
  const completo = reporte({
    global: true,
    porProveedor: [
      { proveedor: "RUNT", consultas: 200, exitosas: 196, fallidas: 4, tasaExito: 98, duracionPromedioMs: 1400, duracionP95Ms: 2200 },
      { proveedor: "SIMIT", consultas: 100, exitosas: 92, fallidas: 8, tasaExito: 92, duracionPromedioMs: 2000, duracionP95Ms: 3000 },
      { proveedor: "Verifik", consultas: 100, exitosas: 78, fallidas: 22, tasaExito: 78, duracionPromedioMs: 4900, duracionP95Ms: 6800 },
    ],
    masLenta: { servicio: "Placa y documento", duracionMs: 6800, ocurridoEn: "2026-12-21T18:00:00Z" },
  });
  it("chips con icono y texto, tabla con segundos, consulta más lenta y motivos", async () => {
    const f = fuente({ fallos: vi.fn(async () => completo) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} vistaInicial="proveedores" fuente={f} />);
    const lista = await screen.findByRole("list", { name: "Estado de los proveedores" });
    expect(within(lista).getByText("Normal")).toBeInTheDocument();
    expect(within(lista).getByText("Atención")).toBeInTheDocument();
    expect(within(lista).getByText("Degradado")).toBeInTheDocument();
    const tabla = screen.getByRole("table", { name: "Fallos por proveedor" });
    expect(within(tabla).getByText("4,9 s")).toBeInTheDocument();
    expect(within(tabla).getByText("6,8 s")).toBeInTheDocument();
    expect(screen.getByText("Consulta más lenta")).toBeInTheDocument();
    expect(screen.getByText("Placa y documento")).toBeInTheDocument();
    expect(screen.getByText("Por qué fallan")).toBeInTheDocument();
    expect(f.fallos).toHaveBeenCalledWith(expect.anything(), true);
  });
  it("sin proveedores: estado vacío claro", async () => {
    render(
      <InicioIruc
        superAdmin
        cargar={() => Promise.resolve(datosBase())}
        companias={() => Promise.resolve([])}
        vistaInicial="proveedores"
        fuente={fuente({ fallos: vi.fn(async () => reporte({ porProveedor: null })) })}
      />,
    );
    expect((await screen.findAllByText("Todavía no hay consultas de proveedores en los últimos 30 días.")).length).toBeGreaterThan(0);
  });
  it("sin compañía elegida pide todas las compañías", async () => {
    const f = fuente({ fallos: vi.fn(async () => completo) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([{ id: "t1", nombre: "Transportes Norte" }])} vistaInicial="proveedores" fuente={f} />);
    await screen.findByRole("list", { name: "Estado de los proveedores" });
    expect((f.fallos as ReturnType<typeof vi.fn>).mock.calls[0][0].tenantId).toBeUndefined();
  });
});

describe("Para atender en pantalla", () => {
  it("cliente: fallos altos hoy con «Lo normal» y botón a la pestaña Fallos", async () => {
    const muchos = Array.from({ length: 6 }, (_, i) => ({
      id: `f${i}`,
      fecha: "2026-12-21T15:00:00Z",
      servicioId: "ficha",
      servicio: "Consulta de ficha",
      usuario: "u",
      origen: "web",
      resultado: "Fallida" as const,
    }));
    render(<InicioIruc cargar={() => Promise.resolve(datosBase({ consultasDelMes: muchos, consultasHoy: 6 }))} fuente={fuente()} />);
    expect(await screen.findByText("Hoy fallaron 6 consultas")).toBeInTheDocument();
    expect(screen.getByText(/Lo normal son 0/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Ver fallos" }));
    expect(screen.getByRole("tab", { name: "Fallos", selected: true })).toBeInTheDocument();
  });
  it("SuperAdmin: proveedor degradado y vencimiento por compañía; máximo 3 y «Ver los N pendientes»", async () => {
    const f = fuente({
      fallos: vi.fn(async () => reporte({ porProveedor: [prov("Verifik", 100, 70), prov("SIMIT", 100, 60)] })),
      vencimientos: vi.fn(async () => ({
        filas: [
          { id: "a", tenantId: "t1", cliente: "Transportes Norte", servicioNombre: "RUNT", estado: "Activo", fin: "2027-01-02T00:00:00Z", diasParaVencer: 12 },
          { id: "b", tenantId: "t2", cliente: "Logística Sur", servicioNombre: "Licencia", estado: "Activo", fin: "2026-12-25T00:00:00Z", diasParaVencer: 4 },
        ],
        truncado: false,
      })),
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} fuente={f} />);
    expect(await screen.findByText("Verifik responde mal")).toBeInTheDocument();
    const franja = screen.getByRole("heading", { name: "Para llamar hoy" }).closest("section")!;
    expect(within(franja).getAllByRole("listitem")).toHaveLength(3);
    fireEvent.click(screen.getByRole("button", { name: "Ver los 4 pendientes" }));
    expect(within(franja).getByText("Transportes Norte: RUNT vence en 12 días")).toBeInTheDocument();
    expect(within(franja).getByText("Logística Sur: Licencia vence en 4 días")).toBeInTheDocument();
  });
});

describe("Cupo y recargas: envíos y avisos (administrador)", () => {
  const envios = vi.fn(async () => ({
    total: 2,
    activas: 1,
    enPausa: 1,
    programaciones: [
      {
        consultaId: "c1",
        nombre: "Fallidas de la semana",
        periodicidad: "semanal",
        frecuencia: "Lunes 8:00",
        hora: "08:00",
        activa: true,
        estado: "Activa",
        ultimoEnvio: { fecha: "2026-12-21T13:00:00Z", entregado: true },
        proximoEnvio: "2026-12-28T13:00:00Z",
        destinatarios: 3,
        esMia: true,
      },
      {
        consultaId: "c2",
        nombre: "Todas las consultas",
        periodicidad: "mensual",
        frecuencia: "Día 1 de cada mes, 8:00",
        hora: "08:00",
        activa: false,
        estado: "En pausa",
        ultimoEnvio: null,
        proximoEnvio: null,
        destinatarios: 1,
        esMia: false,
      },
    ],
  }));
  const avisos = (truncado = false) =>
    vi.fn(async () => ({
      total: 2,
      truncado,
      avisos: [
        {
          tipo: "cupo_80",
          tipoTexto: "Aviso de cupo al 80 %",
          fecha: "2026-12-15T13:00:00Z",
          entregado: true,
          estado: "Entregado",
          correos: 3,
          servicio: "Consulta de ficha",
          cliente: "C",
          tenantId: "t1",
        },
        {
          tipo: "recarga",
          tipoTexto: "Aviso de recarga",
          fecha: "2026-12-02T13:00:00Z",
          entregado: false,
          estado: "Fallido",
          correos: null,
          servicio: "Consulta de ficha",
          cliente: "C",
          tenantId: "t1",
        },
      ],
    }));

  it("tabla de envíos con estado, último envío y cuántos correos; nunca correos", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero vistaInicial="cupo" miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={fuente({ envios, avisos: avisos() })} />);
    const tabla = await screen.findByRole("table", { name: "Envíos programados" });
    expect(within(tabla).getByText("Lunes 8:00")).toBeInTheDocument();
    expect(within(tabla).getByText("Activo")).toBeInTheDocument();
    expect(within(tabla).getByText("En pausa")).toBeInTheDocument();
    expect(within(tabla).getByText(/a 3 correos/)).toBeInTheDocument();
    expect(within(tabla).getByText(/a 1 correo$/)).toBeInTheDocument();
    expect(within(tabla).getByText("Entregado")).toBeInTheDocument();
    expect(screen.queryByText(/@/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Administrar envíos" }));
    expect(push).toHaveBeenCalledWith("/reportes");
  });

  it("avisos: cifra de correos solo si hay; nota de privacidad; aviso de truncado", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero vistaInicial="cupo" miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={fuente({ envios, avisos: avisos(true) })} />);
    const lista = await screen.findByRole("list", { name: "Avisos enviados" });
    expect(within(lista).getByText("Aviso de cupo al 80 %")).toBeInTheDocument();
    expect(within(lista).getAllByText(/a \d+ correos?/)).toHaveLength(1);
    expect(screen.getByText("Solo mostramos cuántos correos, no a quién.")).toBeInTheDocument();
    expect(screen.getByText("Mostrando los más recientes.")).toBeInTheDocument();
  });

  it("403 de avisos y envíos: mensaje claro sin reintentar; el resto de la pestaña sigue", async () => {
    const f = fuente({ envios: vi.fn(async () => Promise.reject(new ApiError(403, "no"))), avisos: vi.fn(async () => Promise.reject(new ApiError(403, "no"))) });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero vistaInicial="cupo" miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={f} />);
    await waitFor(() => expect(screen.getAllByText("Tu rol no puede ver esta información.")).toHaveLength(2));
    expect(screen.queryByRole("button", { name: /Reintentar/ })).toBeNull();
    expect(screen.getByText("Cupo por servicio")).toBeInTheDocument();
  });

  it("vacíos: sin envíos y sin avisos", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero vistaInicial="cupo" miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={fuente()} />);
    expect(await screen.findByText("No tienes envíos programados.")).toBeInTheDocument();
    expect(await screen.findByText("Todavía no te hemos enviado avisos.")).toBeInTheDocument();
  });

  it("error con reintento en envíos", async () => {
    const e = vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValue({ total: 0, activas: 0, enPausa: 0, programaciones: [] });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero vistaInicial="cupo" miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={fuente({ envios: e })} />);
    expect(await screen.findByText("No se pudieron cargar los envíos programados.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText("No tienes envíos programados.")).toBeInTheDocument();
  });

  it("los envíos y avisos solo se piden al abrir la pestaña", async () => {
    envios.mockClear();
    const f = fuente({ envios, avisos: avisos() });
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero miCupoRepo={miCupo()} reportesRepo={usuarios()} fuente={f} />);
    await screen.findByRole("tablist");
    expect(f.envios).not.toHaveBeenCalled();
    expect(f.avisos).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("tab", { name: "Cupo y recargas" }));
    await screen.findByRole("table", { name: "Envíos programados" });
    expect(f.envios).toHaveBeenCalledTimes(1);
    expect(f.avisos).toHaveBeenCalledTimes(1);
  });
});

describe("Cupo y recargas del SuperAdmin: cupos por vencer", () => {
  it("ordenados por vencimiento y con aviso si se cortó la lectura", async () => {
    const f = fuente({
      vencimientos: vi.fn(async () => ({
        filas: [
          { id: "a", tenantId: "t1", cliente: "Transportes Norte", servicioNombre: "RUNT", estado: "Activo", fin: "2027-02-01T00:00:00Z", diasParaVencer: 42 },
          { id: "b", tenantId: "t2", cliente: "Logística Sur", servicioNombre: "Licencia", estado: "Activo", fin: "2026-12-25T00:00:00Z", diasParaVencer: 4 },
        ],
        truncado: true,
      })),
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} vistaInicial="cupo" fuente={f} />);
    const tabla = await screen.findByRole("table", { name: "Cupos por vencer" });
    const filas = within(tabla).getAllByRole("row").slice(1);
    expect(within(filas[0]).getByText("Logística Sur")).toBeInTheDocument();
    expect(within(filas[1]).getByText("Transportes Norte")).toBeInTheDocument();
    expect(screen.getByText(/Hay más habilitaciones de las que se pudieron leer/)).toBeInTheDocument();
  });
  it("403: mensaje sin reintento; vacío cuando nada vence", async () => {
    const f = fuente({ vencimientos: vi.fn(async () => Promise.reject(new ApiError(403, "no"))) });
    const { unmount } = render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} vistaInicial="cupo" fuente={f} />);
    expect(await screen.findByText("Tu rol no puede ver esta información.")).toBeInTheDocument();
    unmount();
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} vistaInicial="cupo" fuente={fuente()} />);
    expect(await screen.findByText("No hay servicios por vencer.")).toBeInTheDocument();
  });
});

describe("¿Quién consulta más? truncado", () => {
  it("avisa si el servidor cortó la lista", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero miCupoRepo={miCupo()} reportesRepo={usuarios(true)} fuente={fuente()} />);
    expect(await screen.findByText(/la lista está cortada/)).toBeInTheDocument();
  });
  it("sin truncado no avisa", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(datosBase())} verDinero miCupoRepo={miCupo()} reportesRepo={usuarios(false)} fuente={fuente()} />);
    await screen.findAllByText("Ana Pérez");
    expect(screen.queryByText(/la lista está cortada/)).toBeNull();
  });
});

// ---------- gráficas pulidas ----------

import { escalaEje } from "@/components/inicio/Graficos";

describe("escalaEje", () => {
  it("da marcas redondas que cubren el máximo", () => {
    const e = escalaEje(37);
    expect(e.tope).toBeGreaterThanOrEqual(37);
    expect(e.ticks[0]).toBe(0);
    expect(e.ticks[e.ticks.length - 1]).toBe(e.tope);
  });
  it("con máximo 0 sigue dando un eje válido", () => {
    expect(escalaEje(0).ticks.length).toBeGreaterThan(1);
  });
});

describe("Comparación con el mes pasado: barras", () => {
  it("dibuja las dos barras cuando hay base y ninguna cuando no", async () => {
    const con = datosBase({ mesAnterior: { consultas: 10, exitosas: 9, fallidas: 1, ingreso: 1000, costo: 0 } } as never);
    const { unmount } = render(<InicioIruc cargar={() => Promise.resolve(con)} vistaInicial="consumo" fuente={fuente()} />);
    const barra = await screen.findByTestId("barra-comparacion-Consultas");
    expect(within(barra).getByText("Este mes")).toBeInTheDocument();
    expect(within(barra).getByText("Mes pasado")).toBeInTheDocument();
    unmount();
    render(<InicioIruc cargar={() => Promise.resolve(datosBase({ mesAnterior: null } as never))} vistaInicial="consumo" fuente={fuente()} />);
    await screen.findByText("Comparación con el mes pasado");
    expect(screen.queryByTestId("barra-comparacion-Consultas")).toBeNull();
  });
});

describe("Resumen del SuperAdmin: proveedores", () => {
  it("muestra «¿Cómo están tus proveedores?»", async () => {
    const f = fuente({ fallos: vi.fn(async () => reporte({ porProveedor: [prov("Verifik", 100, 99)] })) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={() => Promise.resolve([])} fuente={f} />);
    expect(await screen.findByText("¿Cómo están tus proveedores?")).toBeInTheDocument();
  });
});

// ---------- última tanda: saldo, recargas, envíos fallidos, proveedor y motivo ----------

import { alcanzanPoco } from "@/lib/inicio/fallos";

const fila = (o: Partial<VenceHabilitacion> = {}): VenceHabilitacion => ({
  id: "x",
  tenantId: "t1",
  cliente: "Transportes Norte",
  servicioNombre: "RUNT",
  estado: "Activo",
  fin: "2027-06-01T00:00:00Z",
  diasParaVencer: 160,
  ...o,
});
const COMPANIAS = () =>
  Promise.resolve([
    { id: "t1", nombre: "Transportes Norte" },
    { id: "t2", nombre: "Logística Sur" },
  ]);

describe("Saldo que alcanza: lógica", () => {
  it("entran los que alcanzan 14 días o menos aunque venzan lejos, lo más urgente primero", () => {
    const filas = [
      fila({ id: "a", alcanzaDias: 20 }),
      fila({ id: "b", tenantId: "t2", cliente: "Logística Sur", alcanzaDias: 6 }),
      fila({ id: "c", alcanzaDias: 12, fin: null, diasParaVencer: null }),
      fila({ id: "d", fin: "2026-12-30T00:00:00Z", diasParaVencer: 9 }),
    ];
    expect(porVencer(filas, HOY).map((f) => f.id)).toEqual(["b", "d", "c", "a"]);
  });
  it("alcanzanPoco da el menor por compañía y respeta el filtro", () => {
    const filas = [fila({ id: "a", alcanzaDias: 12 }), fila({ id: "b", alcanzaDias: 5 }), fila({ id: "c", tenantId: "t2", alcanzaDias: 30 })];
    expect(alcanzanPoco(filas)).toEqual([{ tenantId: "t1", cliente: "Transportes Norte", dias: 5 }]);
    expect(alcanzanPoco(filas, "t2")).toEqual([]);
  });
  it("un servicio agotado (alcanza 0 o saldo 0) no genera renglón de saldo; otro servicio con 5 días sí", () => {
    const agotado = fila({ id: "a", alcanzaDias: 0, saldo: 0 });
    expect(alcanzanPoco([agotado])).toEqual([]);
    expect(alcanzanPoco([fila({ id: "b", alcanzaDias: 3, saldo: 0 })])).toEqual([]);
    expect(alcanzanPoco([agotado, fila({ id: "c", alcanzaDias: 5, saldo: 5000 })])).toEqual([{ tenantId: "t1", cliente: "Transportes Norte", dias: 5 }]);
    expect(alcanzanPoco([agotado, fila({ id: "d", alcanzaDias: null })])).toEqual([]);
  });
  it("renglón «saldo para N días»: peligro a 7 o menos, aviso a 14, con fecha, barra y «Ver compañía»", () => {
    const r = construirPendientes({
      ...base,
      alcanzanCompania: [
        { tenantId: "t1", compania: "Transportes Norte", dias: 5 },
        { tenantId: "t2", compania: "Logística Sur", dias: 12 },
      ],
    });
    expect(r[0]).toMatchObject({
      severidad: "peligro",
      titulo: "Transportes Norte: saldo para 5 días",
      detalle: "Al ritmo de las últimas semanas se queda sin cupo el 26/12.",
      accion: { destino: "compania", texto: "Ver compañía", companiaId: "t1" },
    });
    expect(r[1].severidad).toBe("atencion");
  });
  it("barra del vencimiento: ancho = días restantes / 30, texto «Faltan N de 30 días»", () => {
    const [v] = construirPendientes({ ...base, vencenCompania: [{ id: "a", compania: "Norte", servicio: "RUNT", dias: 6, fin: "2026-12-27T00:00:00Z" }] });
    expect(v.barra).toEqual({ pct: 20, texto: "Faltan 6 de 30 días" });
    expect(v.severidad).toBe("peligro");
    const [w] = construirPendientes({ ...base, vencenCompania: [{ id: "a", compania: "Norte", servicio: "RUNT", dias: 24, fin: "2027-01-14T00:00:00Z" }] });
    expect(w.barra.pct).toBe(80);
    expect(w.severidad).toBe("atencion");
  });
});

describe("Fuente: 404 y privacidad de los contratos nuevos", () => {
  it("recargas y envíos fallidos: 404 devuelve «no disponible»; 500 se propaga", async () => {
    apiFetch.mockRejectedValueOnce(new ApiError(404, "no"));
    expect((await fuenteInicio.recargasRecientes({ desde: "2026-11-22", hasta: HOY })).disponible).toBe(false);
    apiFetch.mockRejectedValueOnce(new ApiError(404, "no"));
    expect((await fuenteInicio.enviosFallidos({ desde: "2026-12-15", hasta: HOY })).disponible).toBe(false);
    apiFetch.mockRejectedValueOnce(new ApiError(500, "no"));
    await expect(fuenteInicio.enviosFallidos({ desde: "2026-12-15", hasta: HOY })).rejects.toBeInstanceOf(ApiError);
  });
  it("solo guarda los campos del contrato (nunca correos)", async () => {
    apiFetch.mockResolvedValueOnce({
      generadoEn: "x",
      total: 1,
      truncado: false,
      totalMes: 10,
      cantidadMes: 1,
      recargas: [{ fecha: "2026-12-20T10:00:00Z", tenantId: "t1", cliente: "Norte", servicio: "RUNT", valor: 10, consultas: 5, correo: "a@b.co" }],
    });
    const r = await fuenteInicio.recargasRecientes({ desde: "2026-11-22", hasta: HOY });
    expect(JSON.stringify(r)).not.toContain("a@b.co");
    apiFetch.mockResolvedValueOnce({
      total: 1,
      programaciones: [{ consultaId: "q", nombre: "Semanal", tenantId: "t1", cliente: "Norte", fecha: "2026-12-20T10:00:00Z", estado: "x", destinatarios: ["a@b.co"] }],
    });
    const e = await fuenteInicio.enviosFallidos({ desde: "2026-12-15", hasta: HOY });
    expect(JSON.stringify(e)).not.toContain("a@b.co");
  });
  it("porProveedorMotivo solo llega al SuperAdmin", async () => {
    const pm = [{ proveedor: "Verifik", motivo: "dato_invalido", motivoTexto: "Dato inválido", cantidad: 3 }];
    apiFetch.mockResolvedValue({ totales: { consultas: 1, exitosas: 1, fallidas: 0, tasaExito: 100 }, porMotivo: [], porServicio: [], porProveedor: [], porProveedorMotivo: pm });
    expect((await fuenteInicio.fallos({ desde: "2026-11-22", hasta: HOY }, true)).porProveedorMotivo).toEqual(pm);
    expect((await fuenteInicio.fallos({ desde: "2026-11-22", hasta: HOY }, false)).porProveedorMotivo).toBeNull();
  });
});

describe("Franja «Para llamar hoy»: saldo y «Ver compañía»", () => {
  const venceF = () =>
    fuente({
      vencimientos: vi.fn(async () => ({
        filas: [fila({ id: "a", alcanzaDias: 5, saldo: 12000 }), fila({ id: "b", tenantId: "t2", cliente: "Logística Sur", alcanzaDias: 12, saldo: 90000, fin: null, diasParaVencer: null })],
        truncado: false,
      })),
    });
  it("pinta el renglón y «Ver compañía» elige la compañía y lleva al Resumen", async () => {
    const cargar = vi.fn((...args: [string?]) => Promise.resolve(args.length ? datosBase() : datosBase()));
    render(<InicioIruc superAdmin cargar={cargar} companias={COMPANIAS} vistaInicial="companias" fuente={venceF()} />);
    expect(await screen.findByText("Transportes Norte: saldo para 5 días")).toBeInTheDocument();
    expect(screen.getByText(/se queda sin cupo el 26\/12/)).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole("button", { name: "Ver compañía" })[0]);
    expect(await screen.findByRole("tab", { name: "Resumen", selected: true })).toBeInTheDocument();
    await waitFor(() => expect(cargar.mock.calls.some((c) => c[0] === "t1")).toBe(true));
  });
  it("máximo 3 renglones visibles", async () => {
    const f = fuente({
      vencimientos: vi.fn(async () => ({
        filas: ["t1", "t2", "t3", "t4"].map((t, i) => fila({ id: t, tenantId: t, cliente: `C${i}`, alcanzaDias: 3 + i })),
        truncado: false,
      })),
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} fuente={f} />);
    const franja = (await screen.findByRole("heading", { name: "Para llamar hoy" })).closest("section")!;
    expect(within(franja).getAllByRole("listitem")).toHaveLength(3);
    expect(screen.getByRole("button", { name: "Ver los 4 pendientes" })).toBeInTheDocument();
  });
  it("Cupos por vencer muestra Saldo y Alcanza y entra el que vence lejos", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} vistaInicial="cupo" fuente={venceF()} />);
    const tabla = await screen.findByRole("table", { name: "Cupos por vencer" });
    expect(within(tabla).getByText("Saldo")).toBeInTheDocument();
    expect(within(tabla).getByText("Alcanza")).toBeInTheDocument();
    expect(within(tabla).getByText("Sin fecha")).toBeInTheDocument();
    expect(within(tabla).getByText("Transportes Norte")).toBeInTheDocument();
  });
});

describe("Cupo y recargas del SuperAdmin: recargas y envíos fallidos", () => {
  const rec = {
    generadoEn: "2026-12-21T10:00:00Z",
    total: 1,
    truncado: false,
    totalMes: 150000,
    cantidadMes: 3,
    recargas: [{ fecha: "2026-12-20T15:00:00Z", tenantId: "t1", cliente: "Transportes Norte", servicio: "RUNT", valor: 50000, consultas: 100 }],
  };
  it("recargas recientes con tabla y pie del mes", async () => {
    const f = fuente({ recargasRecientes: vi.fn(async () => rec) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} vistaInicial="cupo" fuente={f} />);
    const tabla = await screen.findByRole("table", { name: "Recargas recientes" });
    expect(within(tabla).getByText("Transportes Norte")).toBeInTheDocument();
    expect(screen.getByText(/Recargas del mes: .*150\.000.* \(3\)/)).toBeInTheDocument();
  });
  it("404 en ambos: no se pintan ni muestran error", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} vistaInicial="cupo" fuente={fuente()} />);
    await screen.findByRole("heading", { name: "Cupos por vencer" });
    await waitFor(() => expect(screen.queryByText("Recargas recientes")).toBeNull());
    await waitFor(() => expect(screen.queryByText("Envíos programados fallidos")).toBeNull());
    expect(screen.queryByText(/No se pudieron cargar las recargas/)).toBeNull();
  });
  it("error en recargas: reintento, y los envíos fallidos siguen", async () => {
    const f = fuente({
      recargasRecientes: vi.fn(async () => Promise.reject(new Error("x"))),
      enviosFallidos: vi.fn(async () => ({
        total: 2,
        programaciones: [{ consultaId: "q", nombre: "Semanal", tenantId: "t2", cliente: "Logística Sur", fecha: "2026-12-19T10:00:00Z", estado: "Fallido" }],
      })),
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} vistaInicial="cupo" fuente={f} />);
    expect(await screen.findByText("No se pudieron cargar las recargas.")).toBeInTheDocument();
    expect(await screen.findByText("2 envíos no se entregaron esta semana")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Ver compañía Logística Sur para reintentar" }));
    expect(await screen.findByRole("tab", { name: "Resumen", selected: true })).toBeInTheDocument();
  });
  it("sin envíos fallidos: «No hay envíos fallidos»", async () => {
    const f = fuente({ enviosFallidos: vi.fn(async () => ({ total: 0, programaciones: [] })) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosBase())} companias={COMPANIAS} vistaInicial="cupo" fuente={f} />);
    expect(await screen.findByText("No hay envíos fallidos")).toBeInTheDocument();
  });
});

describe("Proveedores: fallos por proveedor y motivo", () => {
  it("con datos reemplaza «Por qué fallan»; sin ellos (null) lo deja", async () => {
    const pm = [
      { proveedor: "Verifik", motivo: "dato_invalido", motivoTexto: "Dato inválido", cantidad: 3 },
      { proveedor: "SIMIT", motivo: "proveedor_sin_respuesta", motivoTexto: "El proveedor no respondió", cantidad: 9 },
    ];
    const { unmount } = render(
      <InicioIruc
        superAdmin
        cargar={() => Promise.resolve(datosBase())}
        companias={COMPANIAS}
        vistaInicial="proveedores"
        fuente={fuente({ fallos: vi.fn(async () => reporte({ porProveedor: [prov("Verifik", 100, 99)], porProveedorMotivo: pm })) })}
      />,
    );
    const t = await screen.findByRole("table", { name: "Fallos por proveedor y motivo" });
    expect(within(within(t).getAllByRole("row")[1]).getByText("SIMIT")).toBeInTheDocument();
    expect(screen.queryByText("Por qué fallan")).toBeNull();
    unmount();
    render(
      <InicioIruc
        superAdmin
        cargar={() => Promise.resolve(datosBase())}
        companias={COMPANIAS}
        vistaInicial="proveedores"
        fuente={fuente({ fallos: vi.fn(async () => reporte({ porProveedor: [prov("Verifik", 100, 99)], porProveedorMotivo: null })) })}
      />,
    );
    expect(await screen.findByText("Por qué fallan")).toBeInTheDocument();
    expect(screen.queryByRole("table", { name: "Fallos por proveedor y motivo" })).toBeNull();
  });
});

describe("Franja: agotado y saldo no se duplican", () => {
  const datosAgotado = () => datosBase({ habilitaciones: [{ id: "ficha", nombre: "Consulta de ficha", total: 100, usado: 100, companiaId: "t1", cliente: "Transportes Norte" } as never] });
  it("agotado + saldo 0: un solo renglón; con otro servicio a 5 días, sale su saldo", async () => {
    const solo = fuente({ vencimientos: vi.fn(async () => ({ filas: [fila({ id: "a", alcanzaDias: 0, saldo: 0 })], truncado: false })) });
    const { unmount } = render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosAgotado())} companias={COMPANIAS} fuente={solo} />);
    await screen.findByRole("heading", { name: "Para llamar hoy" });
    await waitFor(() => expect(solo.vencimientos).toHaveBeenCalled());
    await screen.findAllByText(/agotado/);
    expect(screen.queryByText(/saldo para/)).toBeNull();
    unmount();
    const dos = fuente({
      vencimientos: vi.fn(async () => ({ filas: [fila({ id: "a", alcanzaDias: 0, saldo: 0 }), fila({ id: "b", alcanzaDias: 5, saldo: 9000 })], truncado: false })),
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datosAgotado())} companias={COMPANIAS} fuente={dos} />);
    expect(await screen.findByText("Transportes Norte: saldo para 5 días")).toBeInTheDocument();
  });
});
