import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { MiCupo } from "@/components/reportes/MiCupo";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import type { XlsxSheet } from "@/lib/exportar/xlsx";
import type { CupoServicio, MiCupoRepositorio, Recarga } from "@/lib/habilitaciones/mi-cupo";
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

beforeEach(() => {
  olvidarColumnasEnMemoria();
  hojas.length = 0;
  descargas.length = 0;
});

const SIN_CONSULTAS = { repo: { ejecutar: async () => ({ total: 0, pagina: 1, tamano: 10, filas: [] }) } };

const SERVICIOS: CupoServicio[] = [
  { habilitacionId: "h1", servicioCodigo: "PLACA", servicioNombre: "Vehículo por placa", estado: "Activo", saldo: 348_000, cuposDisponibles: 232, precioUnitario: 1500, periodoInicio: "2026-01-01T00:00:00-05:00", periodoFin: "2027-01-31T12:00:00-05:00", diasParaVencer: 41, alcanzaDias: 26 },
  { habilitacionId: "h2", servicioCodigo: "PLACADOC", servicioNombre: "Vehículo por placa y documento", estado: "Activo", saldo: 27_000, cuposDisponibles: 18, precioUnitario: 1500, periodoInicio: "2026-01-01T00:00:00-05:00", periodoFin: "2027-01-05T12:00:00-05:00", diasParaVencer: 15, alcanzaDias: null },
];
const recarga = (n: number): Recarga => ({ id: `r${n}`, fecha: "2026-12-02T14:14:00+00:00", servicioCodigo: "PLACA", servicioNombre: "Vehículo por placa", valorPagado: 450_000, cupos: 300, precioUnitario: 1500, saldoAnterior: 60_000, saldoNuevo: 510_000 });
function cupoRepo(cambios: Partial<MiCupoRepositorio> = {}, total = 25): MiCupoRepositorio {
  return {
    cupo: vi.fn(async () => ({ servicios: SERVICIOS })),
    recargas: vi.fn(async ({ pagina, tamano }) => ({
      total,
      pagina,
      tamano,
      filas: Array.from({ length: Math.max(0, Math.min(tamano, total - (pagina - 1) * tamano)) }, (_, i) => recarga((pagina - 1) * tamano + i)),
    })),
    ...cambios,
  };
}

describe("Mi cupo: pestaña y tarjetas", () => {
  it("la pestaña es solo del administrador de la compañía", async () => {
    const { unmount } = render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" verDinero cupoRepo={cupoRepo()} consultas={SIN_CONSULTAS} />);
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Consultas", "En vivo", "Mi cupo"]);
    unmount();
    const comun = render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" consultas={SIN_CONSULTAS} />);
    expect(screen.queryByRole("tab", { name: "Mi cupo" })).not.toBeInTheDocument();
    comun.unmount();
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} verDinero consultas={SIN_CONSULTAS} />);
    expect(screen.queryByRole("tab", { name: "Mi cupo" })).not.toBeInTheDocument();
  });

  it("tarjetas por servicio: cupos, saldo, precio, vencimiento y cuánto alcanza", async () => {
    render(<MiCupo repo={cupoRepo()} />);
    const tarjetas = await screen.findAllByTestId("tarjeta-cupo");
    expect(tarjetas).toHaveLength(2);
    const primera = within(tarjetas[0]);
    expect(primera.getByText("Vehículo por placa")).toBeInTheDocument();
    expect(primera.getByText("232")).toBeInTheDocument();
    expect(primera.getByText(/348\.000/)).toBeInTheDocument();
    expect(primera.getByText(/1\.500/)).toBeInTheDocument();
    expect(primera.getByText("31/01/2027 (en 41 días)")).toBeInTheDocument();
    expect(primera.getByText("unos 26 días")).toBeInTheDocument();
    expect(primera.queryByText(/vence pronto/i)).not.toBeInTheDocument();
  });

  it("alerta de color cuando vence en 15 días o menos; sin dato de ritmo no inventa «alcanza»", async () => {
    render(<MiCupo repo={cupoRepo()} />);
    const segunda = within((await screen.findAllByTestId("tarjeta-cupo"))[1]);
    expect(segunda.getByText(/vence pronto/i)).toBeInTheDocument();
    expect(segunda.queryByText("Al ritmo actual alcanza")).not.toBeInTheDocument();
    expect(segunda.getByText("05/01/2027 (en 15 días)")).toBeInTheDocument();
  });

  it("sin servicios: estado vacío; con error: reintentar", async () => {
    const repo = cupoRepo({ cupo: vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValue({ servicios: [] }) });
    render(<MiCupo repo={repo} />);
    expect(screen.getAllByTestId("ui-loading").length).toBeGreaterThan(0);
    expect(await screen.findByText("No se pudo cargar tu cupo.")).toBeInTheDocument();
    fireEvent.click(screen.getAllByRole("button", { name: /reintentar/i })[0]);
    expect(await screen.findByText("Aún no tienes servicios habilitados")).toBeInTheDocument();
    expect(repo.cupo).toHaveBeenCalledTimes(2);
  });

  it("tolera campos ausentes o nulos", async () => {
    const repo = cupoRepo({ cupo: async () => ({ servicios: [{ habilitacionId: "h9", servicioCodigo: "X", servicioNombre: "Servicio X" }] }) });
    render(<MiCupo repo={repo} />);
    const t = within(await screen.findByTestId("tarjeta-cupo"));
    expect(t.getByText("Servicio X")).toBeInTheDocument();
    expect(t.getAllByText("—").length).toBeGreaterThan(0);
  });
});

describe("Mi cupo: recargas", () => {
  it("lista con total y pagina en el servidor", async () => {
    const repo = cupoRepo();
    render(<MiCupo repo={repo} />);
    expect(await screen.findByText("25 recargas")).toBeInTheDocument();
    expect(within(screen.getByRole("table", { name: "Recargas de la compañía" })).getAllByRole("row")).toHaveLength(11);
    fireEvent.click(screen.getByRole("button", { name: "Página siguiente" }));
    await waitFor(() => expect(repo.recargas).toHaveBeenLastCalledWith(expect.objectContaining({ pagina: 2, tamano: 10 })));
  });

  it("filtra por fechas y vuelve a la página 1", async () => {
    const repo = cupoRepo();
    render(<MiCupo repo={repo} />);
    await screen.findByText("25 recargas");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-12-01" } });
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-12-31" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(repo.recargas).toHaveBeenLastCalledWith({ desde: "2026-12-01", hasta: "2026-12-31", pagina: 1, tamano: 10 }));
  });

  it("rango invertido: avisa y no busca", async () => {
    render(<MiCupo repo={cupoRepo()} />);
    await screen.findByText("25 recargas");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-12-20" } });
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-12-10" } });
    expect(screen.getByText("La fecha inicial no puede ser posterior a la final.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buscar" })).toBeDisabled();
  });

  it("sin recargas: estado vacío; con error: reintentar", async () => {
    const repo = cupoRepo({ recargas: vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValue({ total: 0, pagina: 1, tamano: 10, filas: [] }) });
    render(<MiCupo repo={repo} />);
    expect(await screen.findByText("No se pudieron cargar las recargas.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("No hay recargas para mostrar")).toBeInTheDocument();
  });

  it("Descargar Excel trae todas las recargas del filtro, con el nombre recargas-AAAA-MM-DD.xlsx", async () => {
    const repo = cupoRepo();
    render(<MiCupo repo={repo} />);
    await screen.findByText("25 recargas");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    await waitFor(() => expect(descargas).toHaveLength(1));
    expect(descargas[0]).toMatch(/^recargas-\d{4}-\d{2}-\d{2}\.xlsx$/);
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Fecha", "Servicio", "Consultas", "Valor pagado", "Precio por consulta", "Saldo antes", "Saldo después"]);
    expect(hojas[0].rows).toHaveLength(25);
    expect(hojas[0].rows[0].slice(2)).toEqual([300, 450_000, 1500, 60_000, 510_000]);
  });

  it("Excel sin recargas: avisa con un toast y no baja archivo", async () => {
    render(<MiCupo repo={cupoRepo({}, 0)} />);
    await screen.findByText("No hay recargas para mostrar");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(await screen.findByText("No hay recargas para exportar.")).toBeInTheDocument();
    expect(descargas).toHaveLength(0);
  });

  it("Excel que falla: avisa y el botón queda disponible", async () => {
    const repo = cupoRepo();
    render(<MiCupo repo={repo} />);
    await screen.findByText("25 recargas");
    (repo.recargas as ReturnType<typeof vi.fn>).mockRejectedValueOnce(new Error("x"));
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(await screen.findByText("No se pudo armar el Excel. Intenta de nuevo.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Descargar Excel" })).toBeEnabled();
  });
});
