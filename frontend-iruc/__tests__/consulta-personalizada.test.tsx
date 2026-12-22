import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ConsultaPersonalizada, type ConsultaPersonalizadaProps } from "@/components/reportes/ConsultaPersonalizada";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import type { XlsxSheet } from "@/lib/exportar/xlsx";
import { ApiError } from "@/lib/api";
import type { ConsultaGuardada, FilaPersonalizada, GuardarConsulta, OpcionesConsulta, SolicitudConsulta } from "@/lib/reportes/consulta-personalizada";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";

const hojas: XlsxSheet[] = [];
const descargas: string[] = [];
vi.mock("@/lib/exportar/xlsx", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/xlsx")>()),
  buildXlsx: (hoja: XlsxSheet) => {
    hojas.push(hoja);
    return new Uint8Array(new ArrayBuffer(0));
  },
}));
vi.mock("@/lib/exportar/descarga", async (original) => ({
  ...(await original<typeof import("@/lib/exportar/descarga")>()),
  descargarArchivo: (nombre: string) => {
    descargas.push(nombre);
  },
}));

const FILAS: FilaPersonalizada[] = [
  { id: "c1", fecha: "2026-12-02T11:00:00+00:00", servicio: "Consulta de placa", resultado: "Exitosa", quienConsulto: "Cliente API", placa: "AAA123", desde: "Portal web", valorCobrado: 1500, compania: "Empresa Demo" },
  { id: "c2", fecha: "2026-12-03T11:00:00+00:00", servicio: "Consulta de ficha", resultado: "Fallida", quienConsulto: "Operador Demo", placa: null, desde: "Integración API", valorCobrado: 0, compania: "Empresa Demo" },
];

/** Igual que el servidor: entrega solo los campos pedidos y pagina. */
function repoDe(filas: FilaPersonalizada[] = FILAS) {
  return {
    ejecutar: vi.fn(async ({ campos, pagina, tamano }: SolicitudConsulta) => ({
      total: filas.length,
      pagina,
      tamano,
      filas: filas.slice((pagina - 1) * tamano, pagina * tamano).map((f) => ({ id: f.id, ...Object.fromEntries(campos.map((c) => [c, f[c]])) })),
    })),
  };
}

const catalogo = { servicios: async () => [{ id: "PLACA", nombre: "Consulta de placa", campo: "placa" }] };
const empresas = { clientes: async () => [{ id: "t1", nombre: "Empresa Demo" }] };

const SISTEMA: ConsultaGuardada = {
  id: "sistema-fallidas",
  nombre: "Fallidas",
  tipo: "Sistema",
  soloLectura: true,
  filtros: { periodo: "todo", resultados: ["Fallida"] },
  campos: ["fecha", "servicio", "resultado"],
};
const PROPIA: ConsultaGuardada = {
  id: "p1",
  nombre: "Mis placas",
  tipo: "Propia",
  soloLectura: false,
  filtros: { periodo: "30dias", placas: "AAA123", servicios: ["PLACA"] },
  campos: ["fecha", "placa"],
};

function guardadasDe(lista: ConsultaGuardada[] = [SISTEMA, PROPIA]) {
  return {
    listar: vi.fn(async () => lista),
    crear: vi.fn(async (g: GuardarConsulta): Promise<ConsultaGuardada> => ({ id: "n1", tipo: "Propia", soloLectura: false, ...g, campos: [...g.campos] })),
    actualizar: vi.fn(async (id: string, g: GuardarConsulta): Promise<ConsultaGuardada> => ({ id, tipo: "Propia", soloLectura: false, ...g, campos: [...g.campos] })),
    borrar: vi.fn(async () => undefined),
  };
}

const OPCIONES: OpcionesConsulta = {
  usuarios: [{ id: "u1", nombre: "Operador Demo" }, { id: "u2", nombre: "Cliente API" }],
  origenes: [{ codigo: "portal", texto: "Portal web" }, { codigo: "api", texto: "Integración API" }],
  motivos: [{ codigo: "timeout", texto: "Tiempo agotado" }],
  proveedores: [{ codigo: "verifik", texto: "Verifik" }],
};
const opcionesDe = (o: OpcionesConsulta = OPCIONES) => ({ opciones: vi.fn<(tenantId?: string) => Promise<OpcionesConsulta>>(async () => o) });

function montar(props: Partial<ConsultaPersonalizadaProps> = {}) {
  const repo = (props.repo as ReturnType<typeof repoDe> | undefined) ?? repoDe();
  render(<ConsultaPersonalizada repo={repo} catalogo={catalogo} empresas={empresas} guardadas={guardadasDe()} opciones={opcionesDe()} {...props} />);
  return repo;
}

const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
const elegir = (campo: string, opcion: string) => {
  fireEvent.focus(screen.getByRole("combobox", { name: campo }));
  fireEvent.click(screen.getByRole("combobox", { name: campo }));
  fireEvent.mouseDown(screen.getByRole("option", { name: opcion }));
  const sigue = screen.queryByRole("option", { name: opcion });
  if (sigue) fireEvent.click(sigue);
};

describe("Consulta personalizada: pestaña y resultado (HU #15166)", () => {
  it("Pestañas: abre en «Consultas»; «Por compañía» solo para el Super Admin", async () => {
    const consultas = { repo: repoDe(), catalogo, guardadas: guardadasDe() };
    const { unmount } = render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="todas" consultas={consultas} empresas={empresas} />);
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Consultas", "En vivo", "Por compañía"]);
    expect(screen.getByRole("tab", { name: "Consultas" })).toHaveAttribute("aria-selected", "true");
    expect(await screen.findByText("2 consultas")).toBeInTheDocument();
    unmount();
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" consultas={consultas} />);
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Consultas", "En vivo"]);
    expect(await screen.findByText("2 consultas")).toBeInTheDocument();
  });

  it("Resultado: muestra el cargador de FLIT y luego la tabla con cuántas consultas salieron", async () => {
    const repo = montar();
    expect(screen.getByRole("status", { name: "Consultando…" })).toBeInTheDocument();
    expect(await screen.findByText("2 consultas")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Consultas" })).not.toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Consultas" })).toBeInTheDocument();
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde"]);

    elegir("Servicio", "Consulta de placa");
    elegir("Periodo", "Últimos 7 días");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByText("2 consultas");
    expect(repo.ejecutar).toHaveBeenLastCalledWith(expect.objectContaining({ filtros: { periodo: "7dias", servicios: ["PLACA"] }, pagina: 1, tamano: 10 }));
  });

  it("Sin filas: la tabla lo dice con un estado vacío claro", async () => {
    montar({ repo: repoDe([]) });
    expect(await screen.findByText("No hay consultas para mostrar")).toBeInTheDocument();
    expect(screen.getByText("0 consultas")).toBeInTheDocument();
    expect(screen.queryByLabelText("Buscar en esta página")).not.toBeInTheDocument();
    for (const n of [/Datos a incluir/, "Descargar Excel", "Guardar consulta"]) expect(screen.getByRole("button", { name: n })).toBeInTheDocument();
  });

  it("Error: ofrece «Reintentar» y conserva los filtros", async () => {
    const repo = repoDe();
    repo.ejecutar.mockRejectedValueOnce(new Error("x"));
    montar({ repo });
    fireEvent.change(screen.getByLabelText("Placas"), { target: { value: "AAA123" } });
    expect(await screen.findByText("No se pudo ejecutar la consulta.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("2 consultas")).toBeInTheDocument();
    expect(screen.getByLabelText("Placas")).toHaveValue("AAA123");
  });

  it("un filtro mal escrito muestra el mensaje del servidor", async () => {
    const repo = repoDe();
    repo.ejecutar.mockRejectedValueOnce(new ApiError(400, "x", undefined, { servicios: ["Servicio no válido."] }));
    montar({ repo });
    expect(await screen.findByText("Servicio no válido.")).toBeInTheDocument();
  });

  it("Placa mal escrita: el error va en el campo, sin «Reintentar», y se quita al corregir", async () => {
    const repo = montar();
    await screen.findByText("2 consultas");
    repo.ejecutar.mockRejectedValueOnce(new ApiError(400, "x", undefined, { placas: ["Estas placas no son válidas: zz."] }));
    const campo = screen.getByLabelText("Placas");
    fireEvent.change(campo, { target: { value: "zz" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Estas placas no son válidas: zz.");
    expect(campo).toHaveAttribute("aria-invalid", "true");
    expect(campo).toHaveAccessibleDescription("Estas placas no son válidas: zz.");
    expect(screen.queryByRole("button", { name: /reintentar/i })).not.toBeInTheDocument();
    expect(screen.getByText("No hay consultas para mostrar")).toBeInTheDocument();
    expect(screen.queryByLabelText("Buscar en esta página")).not.toBeInTheDocument();

    fireEvent.change(campo, { target: { value: "AAA123" } });
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(campo).not.toHaveAttribute("aria-invalid");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    expect(await screen.findByText("2 consultas")).toBeInTheDocument();
  });

  it("Cliente: no ve el filtro de empresa", async () => {
    montar();
    await screen.findByText("2 consultas");
    expect(screen.queryByRole("combobox", { name: "Empresa" })).not.toBeInTheDocument();
  });

  it("Estado: filtra por exitosas o fallidas y vuelve a «Todos los estados»", async () => {
    const repo = montar();
    await screen.findByText("2 consultas");
    elegir("Estado", "Fallidas");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(repo.ejecutar.mock.calls.at(-1)?.[0].filtros.resultados).toEqual(["Fallida"]));
    fireEvent.click(screen.getByRole("button", { name: "Limpiar" }));
    await waitFor(() => expect(repo.ejecutar.mock.calls.at(-1)?.[0].filtros.resultados).toBeUndefined());
  });

  it("Super Admin: filtra por empresa", async () => {
    const repo = montar({ superAdmin: true });
    await screen.findByText("2 consultas");
    elegir("Empresa", "Empresa Demo");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByText("2 consultas");
    expect(repo.ejecutar.mock.calls.at(-1)?.[0].filtros.tenantId).toBe("t1");
  });

  it("con texto en el buscador aclara que el Excel trae todo el filtro", async () => {
    montar();
    await screen.findByText("2 consultas");
    expect(screen.queryByText("El Excel trae todas las consultas del filtro.")).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Buscar en esta página"), { target: { value: "aaa" } });
    expect(screen.getByRole("button", { name: "Descargar Excel" })).toHaveAccessibleDescription("El Excel trae todas las consultas del filtro.");
  });

  it("pagina en el servidor y busca solo en la página", async () => {
    const muchas = Array.from({ length: 14 }, (_, i) => ({ ...FILAS[0], id: `x${i}`, placa: `ABC${100 + i}` }));
    montar({ repo: repoDe(muchas) });
    await screen.findByText("14 consultas");
    fireEvent.change(screen.getByLabelText("Buscar en esta página"), { target: { value: "abc103" } });
    expect(within(screen.getByRole("table")).getByText("ABC103")).toBeInTheDocument();
    expect(within(screen.getByRole("table")).queryByText("ABC104")).not.toBeInTheDocument();
  });
});

describe("Consulta personalizada: datos a incluir (HU #15167)", () => {
  const COMPLETA = ["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde"];
  // «Motivo» llega para todos pero no se ve hasta que se marca.
  const TODOS = [...COMPLETA, "Motivo"];
  async function abrir() {
    const repo = montar();
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    return { repo, panel: screen.getByRole("dialog", { name: "Elegir columnas visibles" }) };
  }

  it("ofrece los campos en dos grupos y dice cuántos van", async () => {
    const { panel } = await abrir();
    expect(within(within(panel).getByRole("group", { name: "La consulta" })).getAllByRole("checkbox")).toHaveLength(4);
    expect(within(within(panel).getByRole("group", { name: "Quién y qué" })).getAllByRole("checkbox")).toHaveLength(3);
    expect(within(panel).queryByRole("group", { name: "Dinero" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Datos a incluir (6 de 7)" })).toBeInTheDocument();
  });

  it("Desmarcar y marcar Placa: la tabla cambia al instante, sin volver a consultar", async () => {
    const { repo, panel } = await abrir();
    fireEvent.click(within(panel).getByLabelText("Placa"));
    expect(encabezados()).not.toContain("Placa");
    expect(screen.getByRole("button", { name: "Datos a incluir (5 de 7)" })).toBeInTheDocument();
    fireEvent.click(within(panel).getByLabelText("Placa"));
    expect(encabezados()).toEqual(COMPLETA);
    expect(repo.ejecutar).toHaveBeenCalledTimes(1);
  });

  it("Último campo: sigue marcado y avisa", async () => {
    const { panel } = await abrir();
    for (const c of COMPLETA.slice(1)) fireEvent.click(within(panel).getByLabelText(c));
    fireEvent.click(within(panel).getByLabelText("Fecha"));
    expect(within(panel).getByLabelText("Fecha")).toBeChecked();
    expect(within(panel).getByRole("status")).toHaveTextContent("Deje al menos una columna.");
    expect(encabezados()).toEqual(["Fecha"]);
  });

  it("Básica, Completa y ajuste suelto", async () => {
    const { panel } = await abrir();
    fireEvent.click(within(panel).getByRole("button", { name: "Básica" }));
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado"]);
    fireEvent.click(within(panel).getByRole("button", { name: "Completa" }));
    expect(encabezados()).toEqual(TODOS);
    fireEvent.click(within(panel).getByLabelText("Quién consultó"));
    expect(encabezados()).toEqual(TODOS.filter((c) => c !== "Quién consultó"));
  });
});

describe("Consulta personalizada: datos recordados (HU #15167)", () => {
  it("al volver a entrar conserva lo marcado", async () => {
    olvidarColumnasEnMemoria();
    const primera = render(<ConsultaPersonalizada repo={repoDe()} catalogo={catalogo} empresas={empresas} guardadas={guardadasDe()} opciones={opcionesDe()} />);
    await screen.findByText("2 consultas");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: "Placa" }));
    expect(screen.getByRole("button", { name: "Datos a incluir (5 de 7)" })).toBeInTheDocument();
    primera.unmount();

    montar();
    await screen.findByText("2 consultas");
    expect(screen.getByRole("button", { name: "Datos a incluir (5 de 7)" })).toBeInTheDocument();
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Desde"]);
  });
});

describe("Consulta personalizada: Mis consultas (HU #15168)", () => {
  async function preparar() {
    const guardadas = guardadasDe();
    const repo = montar({ guardadas });
    await screen.findByRole("table");
    return { guardadas, repo };
  }
  const tipo = (t: string) => fireEvent.click(screen.getByRole("radio", { name: t }));
  const abrirConsulta = (t: string, nombre: RegExp) => {
    tipo(t);
    fireEvent.focus(screen.getByRole("combobox", { name: "Consulta" }));
    fireEvent.click(screen.getByRole("combobox", { name: "Consulta" }));
    const opcion = screen.getByRole("option", { name: nombre });
    fireEvent.mouseDown(opcion);
    if (opcion.isConnected) fireEvent.click(opcion);
  };
  const guardar = () => fireEvent.click(screen.getByRole("button", { name: "Guardar consulta" }));
  const dialogo = () => screen.getByRole("dialog");
  const escribir = (nombre: string) => fireEvent.change(within(dialogo()).getByLabelText("Nombre"), { target: { value: nombre } });
  const confirmar = (boton = "Guardar") => fireEvent.click(within(dialogo()).getByRole("button", { name: boton }));
  const acciones = (accion: string) => {
    fireEvent.click(screen.getByRole("button", { name: /^Acciones de la consulta/ }));
    fireEvent.click(screen.getByRole("menuitem", { name: accion }));
  };

  it("Guardar con nombre: queda en Mis consultas con sus filtros y campos", async () => {
    const { guardadas } = await preparar();
    fireEvent.change(screen.getByLabelText("Placas"), { target: { value: "AAA123" } });
    guardar();
    escribir("Fallidas de Alba");
    confirmar();
    expect(await screen.findByText("Consulta guardada en Mis consultas.")).toBeInTheDocument();
    expect(guardadas.crear).toHaveBeenCalledWith({
      nombre: "Fallidas de Alba",
      filtros: { periodo: "todo", placas: "AAA123" },
      campos: ["fecha", "servicio", "resultado", "quienConsulto", "placa", "desde"],
    });
    expect(screen.getByRole("combobox", { name: "Consulta" })).toHaveValue("Fallidas de Alba");
    expect(screen.getByRole("radio", { name: "Propia" })).toBeChecked();
  });

  it("Nombre vacío: informa y no guarda", async () => {
    const { guardadas } = await preparar();
    guardar();
    escribir("   ");
    confirmar();
    expect(within(dialogo()).getByRole("alert")).toHaveTextContent("Escribe un nombre.");
    expect(guardadas.crear).not.toHaveBeenCalled();
  });

  it("nombre repetido: muestra el mensaje del servidor", async () => {
    const { guardadas } = await preparar();
    guardadas.crear.mockRejectedValueOnce(new ApiError(409, "x", undefined, { nombre: ["Ya tiene una consulta con ese nombre."] }));
    guardar();
    escribir("Mis placas");
    confirmar();
    expect(await within(dialogo()).findByText("Ya tiene una consulta con ese nombre.")).toBeInTheDocument();
  });

  it("Abrir: carga filtros y campos marcados", async () => {
    const { repo } = await preparar();
    abrirConsulta("Propia", /Mis placas/);
    expect(screen.getByLabelText("Placas")).toHaveValue("AAA123");
    expect(screen.getByRole("combobox", { name: "Servicio" })).toHaveValue("Consulta de placa");
    await screen.findByText("2 consultas");
    expect(encabezados()).toEqual(["Fecha", "Placa"]);
    expect(repo.ejecutar.mock.calls.at(-1)?.[0].filtros).toEqual({ periodo: "30dias", servicios: ["PLACA"], placas: "AAA123" });
  });

  it("una consulta del sistema con orden «Por persona» muestra su chip y se puede quitar", async () => {
    const porPersona: ConsultaGuardada = { ...SISTEMA, id: "sistema-persona", nombre: "Por persona", filtros: { periodo: "todo", orden: "usuario" } };
    const guardadas = guardadasDe([porPersona, PROPIA]);
    montar({ guardadas });
    await screen.findByRole("table");
    abrirConsulta("Sistema", /Por persona/);
    expect(screen.getByText("Ordenadas por persona")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Quitar filtro Ordenadas por persona" }));
    expect(screen.queryByText("Ordenadas por persona")).not.toBeInTheDocument();
  });

  it("volver a elegirla en el combo la recarga después de cambiar filtros", async () => {
    await preparar();
    abrirConsulta("Propia", /Mis placas/);
    fireEvent.change(screen.getByLabelText("Placas"), { target: { value: "ZZZ999" } });
    fireEvent.keyDown(screen.getByRole("combobox", { name: "Consulta" }), { key: "Escape" });
    abrirConsulta("Propia", /Mis placas/);
    expect(screen.getByLabelText("Placas")).toHaveValue("AAA123");
  });

  it("Del sistema: se ofrece guardarla como propia, sin tocar la del sistema", async () => {
    const { guardadas } = await preparar();
    abrirConsulta("Sistema", /Fallidas/);
    // Un solo resultado se ve en el selector «Estado», no como chip.
    expect(screen.getByRole("combobox", { name: "Estado" })).toHaveValue("Fallidas");
    expect(screen.queryByRole("button", { name: "Quitar filtro Resultado: Fallida" })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Guardar como propia" }));
    expect(dialogo()).toHaveAccessibleName("Guardar como propia");
    escribir("Mis fallidas");
    confirmar();
    await screen.findByText("Consulta guardada en Mis consultas.");
    expect(guardadas.actualizar).not.toHaveBeenCalled();
    expect(guardadas.crear).toHaveBeenCalledWith(expect.objectContaining({ filtros: { periodo: "todo", resultados: ["Fallida"] } }));
  });

  it("una propia con el mismo nombre se actualiza y se puede renombrar", async () => {
    const { guardadas } = await preparar();
    abrirConsulta("Propia", /Mis placas/);
    guardar();
    confirmar();
    await screen.findByText("Cambios guardados.");
    expect(guardadas.actualizar).toHaveBeenCalledWith("p1", expect.objectContaining({ nombre: "Mis placas" }));
    acciones("Renombrar");
    escribir("Placas nuevas");
    confirmar();
    await screen.findByText("Consulta renombrada.");
    // La lista quedó abierta (el foco volvió al campo al elegir): se cierra para leer la selección.
    fireEvent.keyDown(screen.getByRole("combobox", { name: "Consulta" }), { key: "Escape" });
    expect(screen.getByRole("combobox", { name: "Consulta" })).toHaveValue("Placas nuevas");
  });

  it("Borrar: pide confirmación y desaparece de Mis consultas", async () => {
    const { guardadas } = await preparar();
    abrirConsulta("Propia", /Mis placas/);
    acciones("Borrar");
    expect(guardadas.borrar).not.toHaveBeenCalled();
    confirmar("Borrar");
    await screen.findByText("Consulta borrada.");
    expect(guardadas.borrar).toHaveBeenCalledWith("p1");
    fireEvent.click(screen.getByRole("combobox", { name: "Consulta" }));
    expect(screen.queryByRole("option", { name: /Mis placas/ })).not.toBeInTheDocument();
  });

  it("en «Sistema» oculta lo de la propia abierta, sin soltarla", async () => {
    const { guardadas } = await preparar();
    abrirConsulta("Propia", /Mis placas/);
    tipo("Sistema");
    expect(screen.queryByRole("button", { name: /^Acciones de la consulta/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Programar envío" })).not.toBeInTheDocument();
    guardar();
    confirmar();
    await screen.findByText("Cambios guardados.");
    expect(guardadas.actualizar).toHaveBeenCalledWith("p1", expect.objectContaining({ nombre: "Mis placas" }));
    expect(guardadas.crear).not.toHaveBeenCalled();
    expect(screen.getByRole("radio", { name: "Propia" })).toBeChecked();
    tipo("Sistema");
    tipo("Propia");
    fireEvent.keyDown(screen.getByRole("combobox", { name: "Consulta" }), { key: "Escape" });
    expect(screen.getByRole("combobox", { name: "Consulta" })).toHaveValue("Mis placas");
    expect(screen.getByRole("button", { name: /^Acciones de la consulta Mis placas/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Programar envío" })).toBeInTheDocument();
  });

  it("si no cargan las consultas guardadas, ofrece reintentar", async () => {
    const guardadas = guardadasDe();
    guardadas.listar.mockRejectedValueOnce(new Error("x"));
    montar({ guardadas });
    expect(await screen.findByText("No se pudieron cargar tus consultas guardadas.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await screen.findByRole("table");
    expect(guardadas.listar).toHaveBeenCalledTimes(2);
  });
});

describe("Consulta personalizada: Excel (HU #15169)", () => {
  beforeEach(() => {
    hojas.length = 0;
    descargas.length = 0;
  });
  const exportar = () => fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
  const marcar = (...campos: string[]) => {
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    for (const c of campos) fireEvent.click(within(screen.getByRole("dialog")).getByLabelText(c));
  };
  const titulos = () => hojas[0].columns.map((c) => c.header);

  it("Excel con lo marcado: solo Fecha, Servicio y Resultado, también en la petición", async () => {
    const repo = montar();
    await screen.findByRole("table");
    marcar("Quién consultó", "Placa", "Desde");
    exportar();
    await waitFor(() => expect(descargas).toHaveLength(1));
    expect(descargas[0]).toMatch(/^consulta-personalizada-.*\.xlsx$/);
    expect(titulos()).toEqual(["Fecha", "Servicio", "Resultado"]);
    expect(hojas[0].rows.every((f) => f.length === 3)).toBe(true);
    expect(repo.ejecutar.mock.calls.at(-1)?.[0]).toMatchObject({ campos: ["fecha", "servicio", "resultado"], tamano: 50 });
  });

  it("Sin Placa: el Excel no la trae", async () => {
    montar();
    await screen.findByRole("table");
    marcar("Placa");
    exportar();
    await waitFor(() => expect(hojas).toHaveLength(1));
    expect(titulos()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Desde"]);
  });

  it("Todas las filas: 120 aunque la página muestre 10", async () => {
    const muchas = Array.from({ length: 120 }, (_, i) => ({ ...FILAS[0], id: `x${i}` }));
    const repo = montar({ repo: repoDe(muchas) });
    await screen.findByText("120 consultas");
    exportar();
    expect(screen.getByRole("status", { name: "Armando el Excel…" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Descargar Excel" })).toBeDisabled();
    await waitFor(() => expect(hojas).toHaveLength(1));
    expect(hojas[0].rows).toHaveLength(120);
    expect(repo.ejecutar.mock.calls.slice(1).map((c) => c[0].pagina)).toEqual([1, 2, 3]);
  });

  it("Sin filas: no baja archivo y lo informa", async () => {
    montar({ repo: repoDe([]) });
    await screen.findByText("0 consultas");
    exportar();
    expect(await screen.findByText("No hay filas para exportar.")).toBeInTheDocument();
    expect(descargas).toHaveLength(0);
  });

  it("si falla, lo informa y el botón vuelve a quedar disponible", async () => {
    const repo = montar();
    await screen.findByRole("table");
    repo.ejecutar.mockRejectedValueOnce(new Error("x"));
    exportar();
    expect(await screen.findByText("No se pudo armar el Excel. Intenta de nuevo.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Descargar Excel" })).toBeEnabled();
  });
});

describe("Consulta personalizada: columna Compañía según quién mira", () => {
  beforeEach(() => olvidarColumnasEnMemoria());

  it("Super Admin: la ofrece y la muestra; «Completa» la incluye", async () => {
    montar({ superAdmin: true });
    await screen.findByRole("table");
    expect(encabezados()).toContain("Compañía");
    expect(screen.getByRole("button", { name: "Datos a incluir (8 de 14)" })).toBeInTheDocument();
  });

  it("Cliente: una consulta guardada con «compania» se abre sin romperse", async () => {
    const soloCompania: ConsultaGuardada = { ...PROPIA, id: "p2", nombre: "Solo compañía", campos: ["compania"] };
    const conCompania: ConsultaGuardada = { ...PROPIA, id: "p3", nombre: "Con compañía", campos: ["placa", "compania"] };
    montar({ guardadas: guardadasDe([soloCompania, conCompania]) });
    await screen.findByRole("table");
    const abrir = (nombre: string) => {
      fireEvent.click(screen.getByRole("radio", { name: "Propia" }));
      elegir("Consulta", nombre);
    };
    abrir("Con compañía");
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Placa"]);
    fireEvent.keyDown(screen.getByRole("combobox", { name: "Consulta" }), { key: "Escape" });
    abrir("Solo compañía");
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Motivo"]);
  });
});

describe("Consulta personalizada: valor cobrado y total (solo quien ve dinero)", () => {
  beforeEach(() => {
    olvidarColumnasEnMemoria();
    hojas.length = 0;
    descargas.length = 0;
  });
  const conTotal = (filas = FILAS, totalCobrado: number | null = 1500) => ({
    ejecutar: vi.fn(async ({ campos, pagina, tamano }: SolicitudConsulta) => ({
      total: filas.length,
      pagina,
      tamano,
      totalCobrado,
      filas: filas.slice((pagina - 1) * tamano, pagina * tamano).map((f) => ({ id: f.id, ...Object.fromEntries(campos.map((c) => [c, f[c]])) })),
    })),
  });

  it("administrador: ofrece Desde y Valor cobrado en ese orden, con el KPI «Total cobrado» de todo el filtro", async () => {
    const repo = conTotal(FILAS, 98_000);
    montar({ repo, verDinero: true });
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Valor cobrado"]);
    expect(within(screen.getByTestId("total-cobrado")).getByText(/98\.000/)).toBeInTheDocument();
    const celdas = within(screen.getByRole("table")).getAllByRole("cell").map((c) => c.textContent);
    expect(celdas).toContain("Portal web");
    expect(celdas.some((c) => /1\.500/.test(c ?? ""))).toBe(true);
    expect(celdas.some((c) => /\$\s?0/.test(c ?? ""))).toBe(true);
    expect(repo.ejecutar.mock.calls[0][0].campos).toContain("valorCobrado");
  });

  it("usuario común: ni columna, ni KPI, ni se pide el campo de dinero", async () => {
    const repo = conTotal();
    montar({ repo });
    await screen.findByRole("table");
    expect(encabezados()).not.toContain("Valor cobrado");
    expect(screen.queryByTestId("total-cobrado")).not.toBeInTheDocument();
    expect(repo.ejecutar.mock.calls[0][0].campos).not.toContain("valorCobrado");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    expect(within(screen.getByRole("dialog")).queryByLabelText("Valor cobrado")).not.toBeInTheDocument();
  });

  it("si el servidor no manda el total, el KPI no se inventa", async () => {
    montar({ repo: conTotal(FILAS, null), verDinero: true });
    await screen.findByRole("table");
    expect(screen.queryByTestId("total-cobrado")).not.toBeInTheDocument();
  });

  it("el Excel trae Desde y Valor cobrado (numérico)", async () => {
    montar({ repo: conTotal(), verDinero: true });
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    await waitFor(() => expect(hojas).toHaveLength(1));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Valor cobrado"]);
    expect(hojas[0].rows.map((f) => f[6])).toEqual([1500, 0]);
    expect(hojas[0].rows.map((f) => f[5])).toEqual(["Portal web", "Integración API"]);
  });

  it("una consulta guardada con «valorCobrado» se abre sin dinero para el usuario común", async () => {
    const conDinero: ConsultaGuardada = { ...PROPIA, id: "p4", nombre: "Con dinero", campos: ["placa", "valorCobrado"] };
    montar({ guardadas: guardadasDe([conDinero]) });
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("radio", { name: "Propia" }));
    elegir("Consulta", "Con dinero");
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Placa"]);
  });
});

describe("Consulta personalizada: datos y filtros nuevos por rol", () => {
  beforeEach(() => {
    olvidarColumnasEnMemoria();
    hojas.length = 0;
    descargas.length = 0;
  });
  const NUEVAS: FilaPersonalizada[] = [
    { ...FILAS[0], motivo: "Consulta normal", ciclo: "Dic 2026", duracion: 1234, proveedor: "Verifik", costoProveedor: 900, margen: 600 },
    { ...FILAS[1], motivo: "Tiempo agotado", ciclo: "Dic 2026", duracion: 850, proveedor: "Verifik", costoProveedor: 0, margen: 0 },
  ];
  const conNuevas = () => ({
    ejecutar: vi.fn(async ({ campos, pagina, tamano }: SolicitudConsulta) => ({
      total: NUEVAS.length,
      pagina,
      tamano,
      totalCobrado: 1500,
      totalCosto: 900,
      totalMargen: 600,
      filas: NUEVAS.slice((pagina - 1) * tamano, pagina * tamano).map((f) => ({ id: f.id, ...Object.fromEntries(campos.map((c) => [c, f[c]])) })),
    })),
  });
  const pedidos = (repo: ReturnType<typeof conNuevas>) => repo.ejecutar.mock.calls[0][0].campos as string[];
  const masFiltros = () => fireEvent.click(screen.getByRole("button", { name: /Más filtros/ }));

  it("usuario común: solo «Motivo»; ni se pide ni se ofrece lo demás", async () => {
    const repo = conNuevas();
    montar({ repo });
    await screen.findByRole("table");
    expect(pedidos(repo)).toContain("motivo");
    for (const c of ["ciclo", "duracion", "proveedor", "costoProveedor", "margen"]) expect(pedidos(repo)).not.toContain(c);
    masFiltros();
    expect(screen.getByText("Origen")).toBeInTheDocument();
    expect(screen.getByText("Motivo del fallo")).toBeInTheDocument();
    expect(screen.queryByText("Quién consultó", { selector: "span" })).not.toBeInTheDocument();
    expect(screen.queryByText("Proveedor", { selector: "span" })).not.toBeInTheDocument();
    expect(screen.queryByTestId("total-costo")).not.toBeInTheDocument();
  });

  it("administrador de compañía: suma «Ciclo» y el filtro «Quién consultó», sin lo del proveedor", async () => {
    const repo = conNuevas();
    montar({ repo, verDinero: true });
    await screen.findByRole("table");
    expect(pedidos(repo)).toEqual(expect.arrayContaining(["motivo", "ciclo"]));
    for (const c of ["duracion", "proveedor", "costoProveedor", "margen"]) expect(pedidos(repo)).not.toContain(c);
    masFiltros();
    expect(screen.getByText("Quién consultó", { selector: "span" })).toBeInTheDocument();
    expect(screen.queryByText("Proveedor", { selector: "span" })).not.toBeInTheDocument();
    expect(screen.queryByTestId("total-costo")).not.toBeInTheDocument();
    expect(screen.queryByTestId("total-margen")).not.toBeInTheDocument();
  });

  it("Super Admin: ve todo, con la duración legible y los totales de costo y margen", async () => {
    const repo = conNuevas();
    montar({ repo, superAdmin: true });
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    fireEvent.click(within(screen.getByRole("dialog", { name: "Elegir columnas visibles" })).getByRole("button", { name: "Completa" }));
    expect(encabezados()).toEqual(expect.arrayContaining(["Motivo", "Ciclo", "Duración", "Proveedor", "Costo del proveedor", "Margen"]));
    const celdas = within(screen.getByRole("table")).getAllByRole("cell").map((c) => c.textContent);
    expect(celdas).toContain("1,2 s");
    expect(celdas).toContain("850 ms");
    expect(within(screen.getByTestId("total-costo")).getByText(/900/)).toBeInTheDocument();
    expect(within(screen.getByTestId("total-margen")).getByText(/600/)).toBeInTheDocument();
    masFiltros();
    expect(screen.getByRole("button", { name: /Proveedor/ })).toBeInTheDocument();
  });

  it("los filtros elegidos viajan con los nombres del contrato, solo los que el rol ve", async () => {
    const repo = repoDe();
    montar({ repo, superAdmin: true });
    await screen.findByRole("table");
    masFiltros();
    for (const [etiqueta, opcion] of [["Quién consultó", "Operador Demo"], ["Origen", "Portal web"], ["Motivo del fallo", "Tiempo agotado"], ["Proveedor", "Verifik"]]) {
      fireEvent.click(screen.getByRole("button", { name: new RegExp(etiqueta) }));
      fireEvent.click(screen.getByRole("checkbox", { name: opcion }));
      fireEvent.keyDown(document, { key: "Escape" });
    }
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() =>
      expect(repo.ejecutar).toHaveBeenLastCalledWith(expect.objectContaining({ filtros: { periodo: "todo", usuarios: ["u1"], origenes: ["portal"], motivos: ["timeout"], proveedores: ["verifik"] } })),
    );
  });

  it("una consulta guardada con filtros y campos que el rol no ve se abre sin pedirlos ni mostrarlos", async () => {
    const vieja: ConsultaGuardada = { ...PROPIA, id: "p9", nombre: "Con todo", filtros: { periodo: "todo", usuarios: ["u1"], proveedores: ["verifik"], origenes: ["portal"] }, campos: ["placa", "margen", "duracion"] };
    const repo = repoDe();
    montar({ repo, guardadas: guardadasDe([vieja]) });
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("radio", { name: "Propia" }));
    elegir("Consulta", "Con todo");
    await waitFor(() => expect(repo.ejecutar).toHaveBeenLastCalledWith(expect.objectContaining({ filtros: { periodo: "todo", origenes: ["portal"] } })));
    expect(encabezados()).toEqual(["Placa"]);
  });

  it("una consulta guardada vieja, sin los filtros nuevos, se abre igual", async () => {
    montar();
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("radio", { name: "Propia" }));
    elegir("Consulta", "Mis placas");
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Placa"]);
  });

  it("opciones que fallan o vienen vacías: el filtro queda en «Sin opciones» y la pantalla sigue", async () => {
    montar({ opciones: { opciones: vi.fn(async () => Promise.reject(new Error("caído"))) } });
    await screen.findByRole("table");
    masFiltros();
    expect(screen.getAllByText("Sin opciones")).toHaveLength(2);
    expect(screen.getByRole("button", { name: /Origen/ })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Buscar" })).toBeEnabled();
  });

  it("Super Admin: pide las opciones de la compañía elegida y vuelve a pedirlas si cambia", async () => {
    const opciones = opcionesDe();
    montar({ superAdmin: true, opciones });
    await screen.findByRole("table");
    expect(opciones.opciones).toHaveBeenLastCalledWith(undefined);
    elegir("Empresa", "Empresa Demo");
    await waitFor(() => expect(opciones.opciones).toHaveBeenLastCalledWith("t1"));
  });

  it("el Excel trae las columnas nuevas con sus encabezados", async () => {
    montar({ repo: conNuevas(), superAdmin: true });
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: /Datos a incluir/ }));
    fireEvent.click(within(screen.getByRole("dialog", { name: "Elegir columnas visibles" })).getByRole("button", { name: "Completa" }));
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    await waitFor(() => expect(hojas).toHaveLength(1));
    const cab = hojas[0].columns.map((c) => c.header);
    expect(cab).toEqual(expect.arrayContaining(["Motivo", "Ciclo", "Duración", "Proveedor", "Costo del proveedor", "Margen"]));
    const fila = hojas[0].rows[0];
    expect(fila[cab.indexOf("Duración")]).toBe("1,2 s");
    expect(fila[cab.indexOf("Costo del proveedor")]).toBe(900);
    expect(fila[cab.indexOf("Margen")]).toBe(600);
    expect(fila[cab.indexOf("Motivo")]).toBe("Consulta normal");
  });
});
