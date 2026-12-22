import { beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { InicioIruc } from "@/components/InicioIruc";
import { ApiError } from "@/lib/api";
import { cargarInicio, tramoAnteriorDe, type DatosInicio, type OpcionesInicio } from "@/lib/inicio/api";
import { consulta } from "@/lib/consulta/api";
import { apiFetch } from "@/lib/api";
import type { MiCupoRepositorio } from "@/lib/habilitaciones/mi-cupo";
import { rangoDePeriodoResumen } from "@/lib/reportes/periodo";
import { olvidarColumnasEnMemoria } from "@/lib/tablas/useColumnasVisibles";

const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }) }));
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: vi.fn() }));

beforeEach(() => {
  push.mockClear();
  olvidarColumnasEnMemoria();
  window.history.replaceState(null, "", "/");
});

const DATOS: DatosInicio = {
  hoy: "2026-12-03",
  habilitaciones: [{ id: "ficha", nombre: "Consulta de ficha", total: 100, usado: 30 }],
  consultasDelMes: [{ id: "1", fecha: "2026-12-03T15:00:00Z", servicioId: "ficha", servicio: "Consulta de ficha", usuario: "u1", nombreUsuario: "Ana", origen: "web", resultado: "Exitosa" }],
  consultasHoy: 1,
  fallidasDelMes: 0,
  gastoDelMes: 3000,
};

const elegir = (campo: string, opcion: string) => {
  fireEvent.focus(screen.getByRole("combobox", { name: campo }));
  fireEvent.click(screen.getByRole("combobox", { name: campo }));
  fireEvent.mouseDown(screen.getByRole("option", { name: opcion }));
  const sigue = screen.queryByRole("option", { name: opcion });
  if (sigue) fireEvent.click(sigue);
};

const miCupo = (): MiCupoRepositorio => ({
  cupo: vi.fn(async () => ({ servicios: [] })),
  recargas: vi.fn(async () => ({ total: 0, pagina: 1, tamano: 5, filas: [] })),
});
const usuarios = (impl?: () => Promise<unknown>) => ({
  porUsuario: vi.fn(
    impl ??
      (async () => ({
        filas: [
          { usuario: "u1", nombreUsuario: "Ana Ruiz", consultas: 40, exitosas: 38, fallidas: 2, gasto: 57000 },
          { usuario: "u2", nombreUsuario: "Sistema contable", consultas: 20, exitosas: 20, fallidas: 0, gasto: 30000 },
          { usuario: "u3", nombreUsuario: "Camila Torres", consultas: 10, exitosas: 10, fallidas: 0, gasto: 15000 },
          { usuario: "u4", nombreUsuario: "Luis Gómez", consultas: 5, exitosas: 5, fallidas: 0, gasto: 7500 },
        ],
        totales: { consultas: 60, exitosas: 58, fallidas: 2, gasto: 87000 },
      })),
  ) as never,
});

describe("Inicio: selector de periodo", () => {
  it("abre en el mes en curso, sin pedir un rango, y ofrece los atajos de Reportes", async () => {
    const cargar = vi.fn<(c?: string, o?: OpcionesInicio) => Promise<DatosInicio>>(async () => DATOS);
    render(<InicioIruc cargar={cargar} />);
    await screen.findByText("Gasto del mes");
    expect(cargar).toHaveBeenCalledWith(undefined, { mesAnterior: true, actividadReciente: false });
    fireEvent.focus(screen.getByRole("combobox", { name: "Periodo" }));
    fireEvent.click(screen.getByRole("combobox", { name: "Periodo" }));
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["Últimos 7 días", "Últimos 30 días", "Este mes", "Mes pasado", "Personalizado"]);
  });

  it("Últimos 7 días: vuelve a cargar con ese rango y los textos hablan del periodo", async () => {
    const cargar = vi.fn<(c?: string, o?: OpcionesInicio) => Promise<DatosInicio>>(async () => DATOS);
    render(<InicioIruc cargar={cargar} />);
    await screen.findByText("Gasto del mes");
    elegir("Periodo", "Últimos 7 días");
    await waitFor(() => expect(cargar).toHaveBeenCalledTimes(2));
    expect(cargar.mock.calls[1][1]).toMatchObject({ mesAnterior: true, rango: rangoDePeriodoResumen("7dias") });
    expect(await screen.findByText("Gasto del periodo")).toBeInTheDocument();
    expect(screen.getByText("Fallidas del periodo")).toBeInTheDocument();
    expect(screen.queryByText("Gasto del mes")).not.toBeInTheDocument();
    elegir("Periodo", "Este mes");
    expect(await screen.findByText("Gasto del mes")).toBeInTheDocument();
  });

  it("Personalizado: parte del rango que ya se veía y avisa si el rango no sirve, sin cargar", async () => {
    const cargar = vi.fn<(c?: string, o?: OpcionesInicio) => Promise<DatosInicio>>(async () => DATOS);
    render(<InicioIruc cargar={cargar} />);
    await screen.findByText("Gasto del mes");
    elegir("Periodo", "Personalizado");
    await waitFor(() => expect(cargar).toHaveBeenCalledTimes(2));
    expect(screen.getByLabelText("Desde")).toHaveValue(rangoDePeriodoResumen("esteMes").desde);
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2025-01-01" } });
    expect(screen.getByText("El rango no puede superar 366 días.")).toBeInTheDocument();
    expect(cargar).toHaveBeenCalledTimes(2);
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-12-01" } });
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-12-02" } });
    await waitFor(() => expect(cargar).toHaveBeenCalledTimes(4));
    expect(cargar.mock.calls[3][1]).toMatchObject({ rango: { desde: "2026-12-01", hasta: "2026-12-02" } });
  });
});

describe("Inicio: consumo por persona (antes en el Resumen de Reportes)", () => {
  it("«Ver todos» del Resumen lleva a Consumo, que trae la tabla con el periodo elegido", async () => {
    const repo = usuarios();
    render(<InicioIruc cargar={async () => DATOS} verDinero miCupoRepo={miCupo()} reportesRepo={repo} historialRepo={{ historial: vi.fn(async () => []) }} />);
    fireEvent.click(await screen.findByRole("button", { name: "Ver todos" }));
    const seccion = await screen.findByRole("region", { name: "Consumo por persona" });
    expect(await within(seccion).findByText("Ana Ruiz")).toBeInTheDocument();
    expect(within(seccion).getByText("Sistema contable")).toBeInTheDocument();
    expect(within(seccion).getByTestId("totales-por-usuario")).toHaveTextContent("60 consultas");
    expect(repo.porUsuario).toHaveBeenCalledWith({ desde: "2026-12-01", hasta: "2026-12-03" });
    elegir("Periodo", "Últimos 7 días");
    await waitFor(() => expect(repo.porUsuario).toHaveBeenLastCalledWith(rangoDePeriodoResumen("7dias")));
  });

  it("403: la tabla no se muestra", async () => {
    const repo = usuarios(async () => Promise.reject(new ApiError(403, "Prohibido")));
    render(<InicioIruc cargar={async () => DATOS} verDinero miCupoRepo={miCupo()} reportesRepo={repo} historialRepo={{ historial: vi.fn(async () => []) }} vistaInicial="consumo" />);
    await screen.findByText("Comparación con el mes pasado");
    await waitFor(() => expect(repo.porUsuario).toHaveBeenCalled());
    expect(screen.queryByRole("region", { name: "Consumo por persona" })).not.toBeInTheDocument();
  });

  it("usuario común: ni se pide ni se ve", async () => {
    const repo = usuarios();
    render(<InicioIruc cargar={async () => DATOS} reportesRepo={repo} historialRepo={{ historial: vi.fn(async () => []) }} vistaInicial="consumo" />);
    await screen.findByText("Comparación con el mes pasado");
    expect(repo.porUsuario).not.toHaveBeenCalled();
    expect(screen.queryByRole("region", { name: "Consumo por persona" })).not.toBeInTheDocument();
  });
});

describe("cargarInicio con periodo", () => {
  const registro = (id: string, ocurridoEn: string, resultado = "Exitosa") => ({ id, ocurridoEn, servicioCodigo: "ficha", servicioNombre: "Ficha", usuario: "u", origen: "web", resultado });

  it("el periodo anterior es el tramo inmediato de la misma duración", () => {
    expect(tramoAnteriorDe("2026-12-01", "2026-12-07")).toEqual({ desde: "2026-11-24", hasta: "2026-11-30" });
    expect(tramoAnteriorDe("2026-11-01", "2026-11-30")).toEqual({ desde: "2026-10-02", hasta: "2026-10-31" });
  });

  it("pide historial y reporte del rango elegido y lo de hoy lo pide aparte al reporte", async () => {
    const historial = vi.spyOn(consulta, "historial");
    historial.mockImplementation(async (f) => (f?.desde === f?.hasta ? [] : []));
    vi.mocked(apiFetch).mockImplementation(async (ruta: string) => {
      if (ruta.startsWith("/servicios")) return [];
      if (ruta.startsWith("/reportes")) return { filas: [] };
      return registro("x", "2026-12-01T10:00:00Z");
    });
    const datos = await cargarInicio(undefined, { mesAnterior: true, rango: { desde: "2026-11-01", hasta: "2026-11-30" } });
    const llamadas = historial.mock.calls.map((c) => c[0]);
    expect(llamadas).toContainEqual(expect.objectContaining({ desde: "2026-11-01", hasta: "2026-11-30" }));
    // Lo de hoy sale del reporte (exacto): un día, el mismo desde y hasta; el historial no se pide por día.
    expect(llamadas.some((f) => f?.desde && f.desde === f.hasta)).toBe(false);
    const reportes = vi.mocked(apiFetch).mock.calls.map((c) => String(c[0])).filter((r) => r.startsWith("/reportes"));
    expect(reportes.some((r) => decodeURIComponent(r).includes("desde=2026-11-01T00:00:00-05:00") && decodeURIComponent(r).includes("hasta=2026-11-30T23:59:59.999-05:00"))).toBe(true);
    expect(datos.fallidasHoy).toBe(0);
    historial.mockRestore();
  });

  it("hoy y las fallidas del periodo salen del reporte (exactas), no del historial recortado", async () => {
    const historial = vi.spyOn(consulta, "historial");
    const recortado = Object.assign([{ id: "a", fecha: "2026-12-01T10:00:00Z", servicioId: "ficha", servicio: "Ficha", usuario: "u", nombreUsuario: "U", origen: "web", resultado: "Exitosa" }], { recortado: true });
    historial.mockResolvedValue(recortado as never);
    vi.mocked(apiFetch).mockImplementation(async (ruta: string) => {
      if (ruta.startsWith("/servicios")) return [];
      if (ruta.startsWith("/reportes")) {
        const dia = decodeURIComponent(ruta).includes("hasta=") && decodeURIComponent(ruta).split("desde=")[1].slice(0, 10) === decodeURIComponent(ruta).split("hasta=")[1].slice(0, 10);
        return { filas: [{ tenantId: "t", cliente: "C", servicio: "s", consultas: dia ? 7 : 9000, exitosas: 0, fallidas: dia ? 2 : 40, ingreso: 0, costo: null, margen: null }] };
      }
      return [];
    });
    const datos = await cargarInicio(undefined, {});
    expect(datos.consultasHoy).toBe(7);
    expect(datos.fallidasHoy).toBe(2);
    expect(datos.fallidasDelMes).toBe(40);
    expect(datos.recortado).toBe(true);
    historial.mockRestore();
  });
});
