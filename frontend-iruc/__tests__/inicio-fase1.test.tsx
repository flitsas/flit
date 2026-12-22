import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { pesosAbreviados } from "@/components/inicio/Graficos";
import { InicioIruc } from "@/components/InicioIruc";
import type { DatosInicio } from "@/lib/inicio/api";
import type { CupoServicio, MiCupoRepositorio, Recarga } from "@/lib/habilitaciones/mi-cupo";
import type { Historial } from "@/lib/consulta/repositorio";
import type { FuenteInicio, ReporteFallos } from "@/lib/inicio/fallos";
import { ApiError } from "@/lib/api";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));

beforeEach(() => {
  push.mockClear();
  olvidarColumnasEnMemoria();
  window.history.replaceState(null, "", "/");
});

const fila = (tenantId: string, servicio: string, consultas: number, exitosas: number, ingreso: number, costo: number | null) => ({
  tenantId,
  cliente: tenantId === "t1" ? "Transportes Norte" : "Logística Sur",
  servicio,
  consultas,
  exitosas,
  fallidas: consultas - exitosas,
  ingreso,
  costo,
  margen: costo === null ? null : ingreso - costo,
});

const base = (over: Partial<DatosInicio> = {}): DatosInicio => ({
  hoy: "2026-12-03",
  habilitaciones: [
    { id: "ficha", nombre: "Consulta de ficha", total: 100, usado: 30 },
    { id: "cuenta", nombre: "Estado de cuenta", total: 100, usado: 10 },
  ],
  consultasDelMes: [
    {
      id: "1",
      fecha: "2026-12-03T15:00:00Z",
      servicioId: "ficha",
      servicio: "Consulta de ficha",
      usuario: "u1",
      nombreUsuario: "Ana",
      origen: "web",
      resultado: "Exitosa",
    },
    {
      id: "2",
      fecha: "2026-12-02T15:00:00Z",
      servicioId: "ficha",
      servicio: "Consulta de ficha",
      usuario: "u1",
      nombreUsuario: "Ana",
      origen: "web",
      resultado: "Fallida",
    },
  ],
  consultasHoy: 1,
  fallidasDelMes: 1,
  gastoDelMes: 3000,
  filasMes: [fila("t1", "ficha", 20, 18, 2700, null), fila("t1", "cuenta", 4, 4, 300, null)],
  mesAnterior: { consultas: 20, exitosas: 20, fallidas: 0, ingreso: 3000 },
  ...over,
});

const servicio = (over: Partial<CupoServicio> = {}): CupoServicio => ({
  habilitacionId: "h1",
  servicioCodigo: "ficha",
  servicioNombre: "Consulta de ficha",
  saldo: 150000,
  cuposDisponibles: 70,
  precioUnitario: 1500,
  periodoFin: "2027-01-02T00:00:00Z",
  diasParaVencer: 12,
  alcanzaDias: 20,
  ...over,
});
const recarga: Recarga = {
  id: "r1",
  fecha: "2026-12-02T15:00:00Z",
  servicioCodigo: "ficha",
  servicioNombre: "Consulta de ficha",
  valorPagado: 1200000,
  cupos: 800,
};

const repoCupo = (servicios: CupoServicio[] = [servicio()], recargas: Recarga[] = [recarga]): MiCupoRepositorio => ({
  cupo: vi.fn(async () => ({ servicios })),
  recargas: vi.fn(async () => ({ total: recargas.length, pagina: 1, tamano: 5, filas: recargas })),
});

const reg = (id: string, fecha: string, placa: string) => ({
  id,
  fecha,
  servicioId: "ficha",
  servicio: "Consulta de ficha",
  usuario: "u1",
  origen: "web",
  placa,
  precioCobrado: 1500,
  resultado: "Exitosa" as const,
});
const repoHistorial = (filas: Historial = []) => ({ historial: vi.fn(async () => filas) });
const repoUsuarios = () => ({
  porUsuario: vi.fn(async () => ({
    filas: [
      {
        usuario: "u1",
        nombreUsuario: "Ana Pérez",
        consultas: 40,
        exitosas: 38,
        fallidas: 2,
        gasto: 57000,
      },
      {
        usuario: "u2",
        nombreUsuario: "Luis Gómez",
        consultas: 20,
        exitosas: 20,
        fallidas: 0,
        gasto: 30000,
      },
      {
        usuario: "u3",
        nombreUsuario: "Camila Torres",
        consultas: 10,
        exitosas: 10,
        fallidas: 0,
        gasto: 15000,
      },
      {
        usuario: "u4",
        nombreUsuario: "Julián Ríos",
        consultas: 5,
        exitosas: 5,
        fallidas: 0,
        gasto: 7500,
      },
    ],
  })),
});

const fallosOk = (over: Partial<ReporteFallos> = {}): ReporteFallos => ({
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
const fuenteOk = (over: Partial<FuenteInicio> = {}): FuenteInicio => ({
  fallos: vi.fn(async () => fallosOk()),
  envios: vi.fn(async () => ({ total: 0, activas: 0, enPausa: 0, programaciones: [] })),
  avisos: vi.fn(async () => ({ total: 0, truncado: false, avisos: [] })),
  vencimientos: vi.fn(async () => ({ filas: [], truncado: false })),
  serieSemanal: vi.fn(async () => ({ disponible: false, semanas: [] })),
  recargasRecientes: vi.fn(async () => ({ generadoEn: "", total: 0, truncado: false, totalMes: 0, cantidadMes: 0, recargas: [], disponible: false })),
  enviosFallidos: vi.fn(async () => ({ total: 0, programaciones: [], disponible: false })),
  ...over,
});

const tabs = () => screen.getAllByRole("tab").map((t) => t.textContent);

describe("Inicio: usuario común", () => {
  it("ve Resumen, Consumo y Fallos, sin Cupo y recargas y sin pedir nada de dinero", async () => {
    const cupo = repoCupo();
    const usuarios = repoUsuarios();
    render(<InicioIruc cargar={() => Promise.resolve(base())} miCupoRepo={cupo} reportesRepo={usuarios} />);
    await screen.findByRole("tablist");
    expect(tabs()).toEqual(["Resumen", "Consumo", "Fallos"]);
    expect(screen.queryByText("¿En qué gastas?")).toBeNull();
    expect(screen.queryByText("Tu cupo")).toBeNull();
    expect(screen.queryByText("¿Quién consulta más?")).toBeNull();
    expect(cupo.cupo).not.toHaveBeenCalled();
    expect(usuarios.porUsuario).not.toHaveBeenCalled();
  });

  it("en Consumo no ve placas repetidas ni gasto ni costo", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} historialRepo={repoHistorial([])} />);
    fireEvent.click(await screen.findByRole("tab", { name: "Consumo" }));
    expect(await screen.findByText("Consultas por día")).toBeInTheDocument();
    expect(screen.queryByText("Placas repetidas")).toBeNull();
    expect(screen.queryByText("Gasto")).toBeNull();
    expect(screen.queryByText("Costo por consulta")).toBeNull();
    expect(screen.queryByRole("columnheader", { name: "Gasto" })).toBeNull();
    expect(screen.getByRole("columnheader", { name: "Éxito" })).toBeInTheDocument();
  });

  it("el historial de 30 días solo se pide al abrir Consumo", async () => {
    const historial = repoHistorial([]);
    render(<InicioIruc cargar={() => Promise.resolve(base())} historialRepo={historial} />);
    await screen.findByRole("tablist");
    expect(historial.historial).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("tab", { name: "Consumo" }));
    await waitFor(() => expect(historial.historial).toHaveBeenCalledTimes(1));
    fireEvent.click(screen.getByRole("tab", { name: "Resumen" }));
    fireEvent.click(screen.getByRole("tab", { name: "Consumo" }));
    expect(historial.historial).toHaveBeenCalledTimes(1);
  });

  it("conserva los textos y bloques de siempre y mejora el pie de las tarjetas", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} />);
    expect(await screen.findByText("Últimas consultas")).toBeInTheDocument();
    for (const t of ["Consumo por servicio", "Servicios disponibles", "Cupo usado", "Consultas hoy", "Gasto del mes", "Fallidas del mes", "Ver historial completo", "Nueva consulta"]) {
      expect(screen.getAllByText(t).length).toBeGreaterThan(0);
    }
    expect(screen.getByText("Ayer fueron 1")).toBeInTheDocument();
    expect(screen.getByText(/te alcanza (unos \d+ días|más de un año)/)).toBeInTheDocument();
  });

  it("sin dinero no compara el gasto con el mes pasado", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} />);
    await screen.findByRole("tablist");
    expect(screen.getByText("Lo que paga la compañía en consultas")).toBeInTheDocument();
  });

  it("?vista= abre la pestaña pedida y cambiarla actualiza la URL", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} vistaInicial="consumo" historialRepo={repoHistorial([])} />);
    expect(await screen.findByRole("tab", { name: "Consumo", selected: true })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Resumen" }));
    expect(window.location.search).toBe("");
    fireEvent.click(screen.getByRole("tab", { name: "Consumo" }));
    expect(window.location.search).toBe("?vista=consumo");
  });

  it("una vista que no le corresponde cae en Resumen", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} vistaInicial="cupo" />);
    expect(await screen.findByRole("tab", { name: "Resumen", selected: true })).toBeInTheDocument();
  });
});

describe("Inicio: Para atender", () => {
  it("no se muestra si no hay nada que atender", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} />);
    await screen.findByRole("tablist");
    expect(screen.queryByRole("heading", { name: "Para atender" })).toBeNull();
  });

  it("cupo bajo y vencimiento: texto, fecha y botón que lleva a Cupo y recargas", async () => {
    const datos = base({
      habilitaciones: [{ id: "ficha", nombre: "Consulta de ficha", total: 100, usado: 85 }],
    });
    render(<InicioIruc cargar={() => Promise.resolve(datos)} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("Te quedan 15 consultas del ciclo")).toBeInTheDocument();
    expect(await screen.findByText("Tu servicio Consulta de ficha vence en 12 días")).toBeInTheDocument();
    expect(screen.getAllByText(/Vence el 02\/01\/2027/).length).toBeGreaterThan(0);
    fireEvent.click(screen.getAllByRole("button", { name: "Ver mi cupo" })[0]);
    expect(screen.getByRole("tab", { name: "Cupo y recargas", selected: true })).toBeInTheDocument();
  });

  it("muestra 3 renglones y un enlace para ver todos", async () => {
    const servicios = [
      servicio({ habilitacionId: "a", servicioNombre: "A", diasParaVencer: 3 }),
      servicio({ habilitacionId: "b", servicioNombre: "B", diasParaVencer: 10 }),
      servicio({ habilitacionId: "c", servicioNombre: "C", diasParaVencer: 20 }),
    ];
    const datos = base({ habilitaciones: [{ id: "x", nombre: "X", total: 100, usado: 90 }] });
    render(<InicioIruc cargar={() => Promise.resolve(datos)} verDinero miCupoRepo={repoCupo(servicios)} reportesRepo={repoUsuarios()} />);
    await screen.findByText("Tu servicio A vence en 3 días");
    const franja = screen.getByRole("heading", { name: "Para atender" }).closest("section")!;
    expect(within(franja).getAllByRole("listitem")).toHaveLength(3);
    expect(within(franja).queryByText("Tu servicio C vence en 20 días")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Ver los 4 pendientes" }));
    expect(within(franja).getAllByRole("listitem")).toHaveLength(4);
  });

  it("al usuario común le avisa del cupo pero sin botón a una pestaña que no tiene", async () => {
    const datos = base({ habilitaciones: [{ id: "x", nombre: "X", total: 10, usado: 9 }] });
    render(<InicioIruc cargar={() => Promise.resolve(datos)} />);
    await screen.findByText("Te quedan 1 consulta del ciclo");
    expect(screen.queryByRole("button", { name: /Ver mi cupo/ })).toBeNull();
  });
});

describe("Inicio: administrador de la compañía", () => {
  it("Resumen con dinero: gasto por servicio, Tu cupo, quién consulta más y variación del gasto", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("¿En qué gastas?")).toBeInTheDocument();
    expect(tabs()).toEqual(["Resumen", "Consumo", "Fallos", "Cupo y recargas"]);
    expect(await screen.findByText("Tu cupo")).toBeInTheDocument();
    expect(await screen.findByText("Ana Pérez")).toBeInTheDocument();
    expect(screen.getByText("Igual que el mes pasado")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ver todos" })).toBeInTheDocument();
  });

  it("Consumo: comparación, tabla con gasto y placas repetidas solo como conteo", async () => {
    const hist = Object.assign([reg("1", "2026-12-02T10:00:00Z", "ZZZ999"), reg("2", "2026-12-02T12:00:00Z", "ZZZ999")], {}) as Historial;
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} historialRepo={repoHistorial(hist)} />);
    fireEvent.click(await screen.findByRole("tab", { name: "Consumo" }));
    expect(await screen.findByText("Comparación con el mes pasado")).toBeInTheDocument();
    expect(screen.getByText("Costo por consulta")).toBeInTheDocument();
    expect(within(screen.getByRole("table", { name: "Consumo por servicio del mes" })).getByRole("columnheader", { name: "Gasto" })).toBeInTheDocument();
    expect(await screen.findByText(/Pagaste \$\s?1\.500 por ellas/)).toBeInTheDocument();
    expect(screen.queryByText(/ZZZ999/)).toBeNull();
  });

  it("Cupo y recargas: tu cupo, cupo por servicio y recargas recientes", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero vistaInicial="cupo" miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("Cupo por servicio")).toBeInTheDocument();
    expect(await screen.findByText("Recargas recientes")).toBeInTheDocument();
    expect(await screen.findByText("02/12/2026", { selector: "td" })).toBeInTheDocument();
    expect(await screen.findByText("Envíos programados")).toBeInTheDocument();
    expect(await screen.findByText("Avisos que te enviamos")).toBeInTheDocument();
  });

  it("si un bloque falla, los demás siguen y el bloque ofrece reintentar", async () => {
    const cupo = repoCupo();
    (cupo.cupo as ReturnType<typeof vi.fn>).mockRejectedValueOnce(new Error("caído"));
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={cupo} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("No se pudo cargar tu cupo.")).toBeInTheDocument();
    expect(screen.getByText("Últimas consultas")).toBeInTheDocument();
    expect(await screen.findByText("Ana Pérez")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Reintentar/ }));
    expect(await screen.findByText("consultas disponibles de 200")).toBeInTheDocument();
  });

  it("estado vacío en Recargas recientes", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero vistaInicial="cupo" miCupoRepo={repoCupo([servicio()], [])} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("Todavía no tienes recargas.")).toBeInTheDocument();
  });

  it("Consumo con el historial caído: solo ese bloque muestra el error", async () => {
    const historial = { historial: vi.fn(async () => Promise.reject(new Error("caído"))) };
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} historialRepo={historial} />);
    fireEvent.click(await screen.findByRole("tab", { name: "Consumo" }));
    expect(await screen.findByText("No se pudieron cargar las consultas por día.")).toBeInTheDocument();
    expect(screen.getByText("Comparación con el mes pasado")).toBeInTheDocument();
    expect(within(screen.getByRole("table", { name: "Consumo por servicio del mes" })).getByRole("columnheader", { name: "Gasto" })).toBeInTheDocument();
  });
});

describe("Inicio: Super Admin", () => {
  const datos = base({
    filasMes: [fila("t1", "ficha", 20, 18, 2700, 1200), fila("t2", "ficha", 10, 10, 1500, 700)],
    activasUltimos14: ["t1"],
    consultasDelMes: [
      {
        id: "1",
        fecha: "2026-12-03T15:00:00Z",
        servicioId: "ficha",
        servicio: "Consulta de ficha",
        usuario: "u",
        origen: "web",
        resultado: "Exitosa",
        companiaId: "t1",
        compania: "Transportes Norte",
      },
    ],
  });
  const companias = () =>
    Promise.resolve([
      { id: "t1", nombre: "Transportes Norte" },
      { id: "t2", nombre: "Logística Sur" },
      { id: "t3", nombre: "Carga Express" },
    ]);

  it("pestañas Resumen, Compañías, Proveedores y Cupo y recargas", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} />);
    await screen.findByRole("tablist");
    expect(tabs()).toEqual(["Resumen", "Compañías", "Proveedores", "Cupo y recargas"]);
  });

  it("Resumen: margen, costo, ingreso por consulta, top de compañías y compañías activas", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} />);
    expect(await screen.findByText("Margen del mes")).toBeInTheDocument();
    expect(screen.getByText("Costo de proveedores")).toBeInTheDocument();
    expect(screen.getByText("Ingreso por consulta")).toBeInTheDocument();
    expect(screen.getByText("Tasa de éxito")).toBeInTheDocument();
    expect(screen.getByText("¿Quién te deja más?")).toBeInTheDocument();
    expect(screen.getByText("¿Qué se consulta?")).toBeInTheDocument();
    // 2 compañías consultaron de 3 conocidas; 2 llevan 14 días o más sin consultar (t2 y t3).
    expect(await screen.findByText("de 3 consultaron este mes")).toBeInTheDocument();
    expect(screen.getByText("2 sin consultar hace 14 días o más.")).toBeInTheDocument();
  });

  it("Compañías: tabla con la última consulta y resalta a las que llevan 14 días o más", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} vistaInicial="companias" />);
    const tabla = await screen.findByRole("table", { name: "Compañías del mes" });
    expect(within(tabla).getByText("Carga Express")).toBeInTheDocument();
    expect(within(tabla).getAllByText("Hace 14 días o más").length).toBe(2);
    expect(within(tabla).getByText("Hoy")).toBeInTheDocument();
    expect(screen.getByText("Margen por servicio")).toBeInTheDocument();
  });

  it("Compañías: «Ingreso y costo por semana» aparece con datos del servidor", async () => {
    const semanas = [
      { semana: "2026-12-07", consultas: 10, exitosas: 9, fallidas: 1, ingreso: 1000, costo: 600, margen: 400 },
      { semana: "2026-12-14", consultas: 12, exitosas: 12, fallidas: 0, ingreso: 1500, costo: 800, margen: 700 },
    ];
    const f = fuenteOk({ serieSemanal: vi.fn(async () => ({ disponible: true, semanas })) });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} vistaInicial="companias" fuente={f} />);
    expect(await screen.findByText("Ingreso y costo por semana")).toBeInTheDocument();
    // eje X en dd/mm y eje Y en pesos abreviados
    expect((await screen.findAllByText("14/12")).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/^\$ .* mil$/).length).toBeGreaterThan(0);
    // tooltip con semana, ingreso, costo y margen; la semana en curso se avisa
    const ultima = screen.getByLabelText(/Semana del 14\/12 \(en curso\)/);
    fireEvent.focus(ultima);
    expect(within(ultima).getByRole("tooltip").textContent).toMatch(/ingreso .*costo .*margen/);
    expect(screen.getByText(/punto hueco/)).toBeInTheDocument();
  });

  it("pesosAbreviados abrevia miles, millones y miles de millones", () => {
    expect(pesosAbreviados(50000)).toBe("$ 50 mil");
    expect(pesosAbreviados(1500000)).toBe("$ 1,5 M");
    expect(pesosAbreviados(2000000000)).toBe("$ 2 mil M");
    expect(pesosAbreviados(0)).toBe("$ 0");
  });

  it("Compañías: si el servidor aún no tiene la serie, el bloque no aparece ni rompe nada", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} vistaInicial="companias" fuente={fuenteOk()} />);
    await screen.findByText("Margen por servicio", undefined, { timeout: 5000 });
    await waitFor(() => expect(screen.queryByText("Ingreso y costo por semana")).toBeNull());
  }, 20000);

  it("sin costo configurado (null o 0) no pinta margen ni costo $0: una tarjeta «sin configurar»", async () => {
    for (const costo of [null, 0]) {
      const sinCosto = base({ filasMes: [fila("t1", "ficha", 20, 18, 2700, costo)] });
      const { unmount } = render(<InicioIruc superAdmin cargar={() => Promise.resolve(sinCosto)} companias={companias} />);
      expect(await screen.findByText("Ingreso por consulta")).toBeInTheDocument();
      expect(screen.queryByText("Margen del mes")).toBeNull();
      expect(screen.getByText("Sin configurar")).toBeInTheDocument();
      expect(screen.getByText("Aún no hay costo cargado para calcular el margen")).toBeInTheDocument();
      unmount();
    }
  });

  it("sin costo, la pestaña Compañías deja el margen en «—» y omite «Margen por servicio»", async () => {
    const sinCosto = base({ filasMes: [fila("t1", "ficha", 20, 18, 2700, 0)], activasUltimos14: ["t1"] });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(sinCosto)} companias={companias} vistaInicial="companias" />);
    const tabla = await screen.findByRole("table", { name: "Compañías del mes" });
    expect(within(tabla).getByRole("columnheader", { name: "Margen" })).toBeInTheDocument();
    expect(within(tabla).getAllByText("—").length).toBeGreaterThan(0);
    expect(screen.queryByText("Margen por servicio")).toBeNull();
  });

  it("con costo mayor que cero sí muestra margen, costo y margen por servicio", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(datos)} companias={companias} />);
    expect(await screen.findByText("Margen del mes")).toBeInTheDocument();
    expect(screen.getByText("Costo de proveedores")).toBeInTheDocument();
    expect(screen.queryByText("Sin configurar")).toBeNull();
  });

  it("«Todas las compañías»: el pie de Gasto dice «Lo que pagan las compañías»", async () => {
    render(<InicioIruc superAdmin cargar={() => Promise.resolve({ ...datos, mesAnterior: null })} companias={companias} />);
    expect(await screen.findByText("Lo que pagan las compañías")).toBeInTheDocument();
  });

  it("Para atender: servicio agotado de una compañía y cupo bajo por compañía, máximo 3 y «Ver los N pendientes»", async () => {
    const d = base({
      habilitaciones: [
        { id: "ver", nombre: "Vehículo por placa y documento (Verifik)", total: 10, usado: 10, companiaId: "t1", cliente: "Empresa Demo S.A.S" },
        { id: "fic", nombre: "Ficha", total: 100, usado: 0, companiaId: "t1", cliente: "Empresa Demo S.A.S" },
        { id: "a", nombre: "A", total: 100, usado: 90, companiaId: "t2", cliente: "Logística Sur" },
        { id: "b", nombre: "B", total: 100, usado: 95, companiaId: "t3", cliente: "Carga Express" },
        { id: "c", nombre: "C", total: 100, usado: 85, companiaId: "t4", cliente: "Otra" },
      ],
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(d)} companias={() => Promise.resolve([])} />);
    expect(await screen.findByText("Empresa Demo S.A.S: Vehículo por placa y documento (Verifik) está agotado")).toBeInTheDocument();
    const franja = screen.getByRole("heading", { name: "Para llamar hoy" }).closest("section")!;
    expect(within(franja).getAllByRole("listitem")).toHaveLength(3);
    fireEvent.click(screen.getByRole("button", { name: /Ver los \d+ pendientes/ }));
    expect(within(franja).getAllByRole("listitem").length).toBeGreaterThan(3);
  });

  it("con una compañía elegida, el SuperAdmin ve el agotado como el cliente", async () => {
    const d = base({
      habilitaciones: [
        { id: "ver", nombre: "Verifik", total: 10, usado: 10, companiaId: "t1", cliente: "Transportes Norte" },
        { id: "f", nombre: "Ficha", total: 100, usado: 0, companiaId: "t1", cliente: "Transportes Norte" },
      ],
    });
    const cargar = vi.fn(() => Promise.resolve(d));
    render(<InicioIruc superAdmin cargar={cargar} companias={companias} />);
    await screen.findByText("Transportes Norte: Verifik está agotado");
  });

  it("Cupo y recargas: cupo del ciclo por compañía", async () => {
    const d = base({
      habilitaciones: [
        {
          id: "ficha",
          nombre: "Consulta de ficha",
          total: 100,
          usado: 95,
          companiaId: "t1",
          cliente: "Transportes Norte",
        },
      ],
    });
    render(<InicioIruc superAdmin cargar={() => Promise.resolve(d)} companias={companias} vistaInicial="cupo" />);
    const tabla = await screen.findByRole("table", { name: "Cupos del ciclo por compañía" });
    expect(within(tabla).getByText("Por agotarse")).toBeInTheDocument();
  });
});

describe("Inicio: no pide de más", () => {
  it("todos cargan el mes pasado (para comparar); solo el Super Admin pide actividad reciente", async () => {
    const cargar = vi.fn(() => Promise.resolve(base()));
    const { unmount } = render(<InicioIruc cargar={cargar} />);
    await screen.findByRole("tablist");
    expect(cargar).toHaveBeenCalledWith(undefined, {
      mesAnterior: true,
      actividadReciente: false,
    });
    unmount();
    const c2 = vi.fn(() => Promise.resolve(base()));
    render(<InicioIruc cargar={c2} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} />);
    await screen.findByRole("tablist");
    expect(c2).toHaveBeenCalledWith(undefined, { mesAnterior: true, actividadReciente: false });
  });
});

describe("Inicio: ajustes tras la prueba en navegador", () => {
  const agotado = servicio({
    habilitacionId: "v",
    servicioNombre: "Vehículo por placa y documento (Verifik)",
    cuposDisponibles: 0,
    estado: "Agotado",
    saldo: 0,
    alcanzaDias: null,
    periodoFin: null,
    diasParaVencer: null,
  });

  it("un servicio agotado sale en «Para atender» aunque el cupo total sea alto", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={repoCupo([servicio({ diasParaVencer: 200 }), agotado])} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("Tu servicio Vehículo por placa y documento (Verifik) está agotado")).toBeInTheDocument();
    expect(screen.getByText("Las consultas se rechazan hasta que lo recargues.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Recargar" }));
    expect(screen.getByRole("tab", { name: "Cupo y recargas", selected: true })).toBeInTheDocument();
  });

  it("el usuario común también ve el agotado, sin botón", async () => {
    const d = base({
      habilitaciones: [
        { id: "x", nombre: "Verifik", total: 10, usado: 10 },
        { id: "y", nombre: "Ficha", total: 100, usado: 0 },
      ],
    });
    render(<InicioIruc cargar={() => Promise.resolve(d)} />);
    expect(await screen.findByText("Tu servicio Verifik está agotado")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Recargar" })).toBeNull();
  });

  it("Cupo por servicio: «Agotado» en lugar de «—» y «Sin fecha» cuando no hay vencimiento", async () => {
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero vistaInicial="cupo" miCupoRepo={repoCupo([agotado])} reportesRepo={repoUsuarios()} />);
    const tabla = await screen.findByRole("table", { name: "Cupo por servicio" });
    expect(within(tabla).getByText("Agotado")).toBeInTheDocument();
    expect(within(tabla).getByText("Sin fecha")).toBeInTheDocument();
  });

  it("los días que alcanza no se contradicen: el total usa el mismo dato que la tabla", async () => {
    const cupo = repoCupo([servicio({ alcanzaDias: 315 }), servicio({ habilitacionId: "h2", servicioNombre: "Otro", alcanzaDias: 63 })]);
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={cupo} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText(/te alcanza unos 63 días/)).toBeInTheDocument();
  });

  it("Comparación: variación al lado de cada cifra y base cero explicada", async () => {
    const d = base({ mesAnterior: { consultas: 0, exitosas: 0, fallidas: 0, ingreso: 0 } });
    render(<InicioIruc cargar={() => Promise.resolve(d)} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} historialRepo={repoHistorial([])} />);
    fireEvent.click(await screen.findByRole("tab", { name: "Consumo" }));
    const bloque = (await screen.findByText("Comparación con el mes pasado")).closest("section")!;
    expect(within(bloque).getByText("+24 vs 0")).toBeInTheDocument();
    expect(within(bloque).getAllByText("Sin consultas el mes pasado").length).toBe(3);
  });

  it("Comparación con base: porcentaje, puntos y color por signo", async () => {
    const d = base({ mesAnterior: { consultas: 12, exitosas: 12, fallidas: 0, ingreso: 6000 } });
    render(<InicioIruc cargar={() => Promise.resolve(d)} verDinero miCupoRepo={repoCupo()} reportesRepo={repoUsuarios()} historialRepo={repoHistorial([])} />);
    fireEvent.click(await screen.findByRole("tab", { name: "Consumo" }));
    const bloque = (await screen.findByText("Comparación con el mes pasado")).closest("section")!;
    expect(within(bloque).getByText("+12 (+100 %)")).toBeInTheDocument();
    expect(within(bloque).getByText("−50 % vs el mes pasado")).toBeInTheDocument();
    expect(within(bloque).getByText(/puntos/)).toBeInTheDocument();
  });

  it("403 en Mi cupo: «Tu rol no puede ver el cupo de la compañía», sin reintentar", async () => {
    const cupo = repoCupo();
    (cupo.cupo as ReturnType<typeof vi.fn>).mockRejectedValue(new ApiError(403, "prohibido"));
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero vistaInicial="cupo" miCupoRepo={cupo} reportesRepo={repoUsuarios()} fuente={fuenteOk()} />);
    expect((await screen.findAllByText("Tu rol no puede ver el cupo de la compañía.")).length).toBeGreaterThan(0);
    expect(screen.queryByRole("button", { name: /Reintentar/ })).toBeNull();
  });

  it("«Tu cupo» pone el año cuando «te alcanza hasta» cae en otro año", async () => {
    // hoy = 2026-12-03; 315 días después es el 14 de octubre de 2027.
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={repoCupo([servicio({ alcanzaDias: 315 })])} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText("14 de octubre de 2027")).toBeInTheDocument();
  });

  it("la mini barra de un servicio agotado está vacía y en color de peligro; la de aviso, en ámbar", async () => {
    const d = base({
      habilitaciones: [
        { id: "x", nombre: "Verifik", total: 10, usado: 10 },
        { id: "y", nombre: "Ficha", total: 100, usado: 85 },
      ],
    });
    render(<InicioIruc cargar={() => Promise.resolve(d)} />);
    await screen.findByText("Tu servicio Verifik está agotado");
    const barras = screen.getAllByRole("progressbar");
    const agotada = barras.find((b) => b.getAttribute("aria-label")?.includes("agotado"))!;
    expect(agotada).toHaveAttribute("aria-valuenow", "0");
    expect(agotada).toHaveAttribute("aria-valuetext", "0 consultas disponibles");
    expect(agotada).toHaveAttribute("data-severidad", "peligro");
    expect(agotada.querySelector("[data-parte=relleno]")!.className).toContain("naranja");
    const aviso = barras.find((b) => b.getAttribute("data-severidad") === "atencion");
    expect(aviso?.querySelector("[data-parte=relleno]")!.className).toContain("f9ac00");
  });

  it("más de un año de cupo: sin cifra en el pie de «Cupo usado», en «Tu cupo» y en la tabla", async () => {
    const cupo = repoCupo([servicio({ alcanzaDias: 2793 })]);
    render(<InicioIruc cargar={() => Promise.resolve(base())} verDinero miCupoRepo={cupo} reportesRepo={repoUsuarios()} />);
    expect(await screen.findByText(/te alcanza más de un año/)).toBeInTheDocument();
    expect(screen.getByText("Te alcanza más de un año.")).toBeInTheDocument();
    expect(screen.queryByText(/2793/)).toBeNull();
    fireEvent.click(screen.getByRole("tab", { name: "Cupo y recargas" }));
    expect(await screen.findByText("Más de un año")).toBeInTheDocument();
  });
});
