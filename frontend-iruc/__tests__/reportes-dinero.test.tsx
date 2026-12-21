import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { MiCupo } from "@/components/reportes/MiCupo";
import { ReporteDetallado } from "@/components/reportes/ReporteDetallado";
import { ReportesIruc } from "@/components/reportes/ReportesIruc";
import { ApiError } from "@/lib/api";
import { crearConsultaDeMuestra } from "@/lib/consulta/muestra";
import type { Historial } from "@/lib/consulta/repositorio";
import type { RegistroHistorial } from "@/lib/consulta/tipos";
import type { XlsxSheet } from "@/lib/exportar/xlsx";
import type { CupoServicio, MiCupoRepositorio, Recarga } from "@/lib/habilitaciones/mi-cupo";
import { rangoDePeriodoResumen } from "@/lib/reportes/periodo";
import { crearReportesDeMuestra } from "@/lib/reportes/muestra";
import type { ReportesRepositorio } from "@/lib/reportes/repositorio";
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

const encabezados = () => screen.getAllByRole("columnheader").map((h) => h.textContent);
const elegir = (campo: string, opcion: string) => {
  fireEvent.focus(screen.getByRole("combobox", { name: campo }));
  fireEvent.click(screen.getByRole("combobox", { name: campo }));
  fireEvent.mouseDown(screen.getByRole("option", { name: opcion }));
  const sigue = screen.queryByRole("option", { name: opcion });
  if (sigue) fireEvent.click(sigue);
};

const REGISTROS: RegistroHistorial[] = [
  { id: "a", fecha: "2026-12-02T11:00:00+00:00", servicioId: "P", servicio: "Vehículo por placa", usuario: "u1", nombreUsuario: "Ana Ruiz", origen: "web", desde: "Portal web", placa: "ABC123", precioCobrado: 1500, resultado: "Exitosa" },
  { id: "b", fecha: "2026-12-03T11:00:00+00:00", servicioId: "P", servicio: "Vehículo por placa", usuario: "u2", nombreUsuario: "Luis Gómez", origen: "api", placa: "QRS456", precioCobrado: 0, resultado: "Fallida" },
];
const sinDinero = REGISTROS.map((r) => ({ ...r, precioCobrado: undefined }));
const repoHistorial = (filas: RegistroHistorial[]) => ({ ...crearConsultaDeMuestra({ retardoMs: 0 }), historial: async (): Promise<Historial> => filas });

describe("Reporte detallado: placa, desde y valor cobrado", () => {
  it("administrador: mismas columnas y orden que Consulta personalizada, con total cobrado", async () => {
    render(<ReporteDetallado repo={repoHistorial(REGISTROS)} verDinero />);
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Valor cobrado"]);
    const tabla = within(screen.getByRole("table"));
    expect(tabla.getByText("ABC123")).toBeInTheDocument();
    // «Desde» legible del servidor, o traducido del origen cuando no llega.
    expect(tabla.getByText("Portal web")).toBeInTheDocument();
    expect(tabla.getByText("Integración (API)")).toBeInTheDocument();
    expect(within(screen.getByTestId("total-cobrado")).getByText(/1\.500/)).toBeInTheDocument();
  });

  it("el Excel trae Placa, Desde y Valor cobrado numérico", async () => {
    render(<ReporteDetallado repo={repoHistorial(REGISTROS)} verDinero />);
    await screen.findByRole("table");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde", "Valor cobrado"]);
    expect(hojas[0].rows.map((f) => f[6]).sort()).toEqual([0, 1500]);
    expect(hojas[0].rows.map((f) => f[4]).sort()).toEqual(["ABC123", "QRS456"]);
  });

  it("usuario común: ve Placa y Desde pero ni el valor, ni el total, ni se exporta", async () => {
    render(<ReporteDetallado repo={repoHistorial(sinDinero)} />);
    await screen.findByRole("table");
    expect(encabezados()).toEqual(["Fecha", "Servicio", "Resultado", "Quién consultó", "Placa", "Desde"]);
    expect(screen.queryByTestId("total-cobrado")).not.toBeInTheDocument();
    expect(screen.queryByText("Total cobrado")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(hojas[0].columns.map((c) => c.header)).not.toContain("Valor cobrado");
  });

  it("Super Admin: además ve la Compañía, al final", async () => {
    render(<ReporteDetallado repo={repoHistorial(REGISTROS)} superAdmin />);
    await screen.findByRole("table");
    expect(encabezados().slice(-2)).toEqual(["Valor cobrado", "Compañía"]);
  });
});

describe("Resumen: selector de periodo", () => {
  const repoCon = () => {
    const repo = crearReportesDeMuestra(0);
    const resumen = vi.spyOn(repo, "resumen");
    return { repo, resumen };
  };

  it("Mes pasado: pide el rango, muestra el rango aplicado y quita la etiqueta fija de 30 días", async () => {
    const { repo, resumen } = repoCon();
    render(<ReportesIruc repo={repo} alcance="mi-compania" />);
    await screen.findByTestId("barras-servicio");
    expect(screen.getByText("Últimos 30 días")).toBeInTheDocument();
    expect(resumen.mock.calls[0][1]).toEqual({});
    elegir("Periodo", "Mes pasado");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(resumen).toHaveBeenCalledTimes(2));
    expect(resumen.mock.calls[1][1]).toEqual(rangoDePeriodoResumen("mesPasado"));
    expect(await screen.findByText(/^Mes pasado · Del \d{2}\/\d{2}\/\d{4} al \d{2}\/\d{2}\/\d{4}$/)).toBeInTheDocument();
    expect(screen.queryByText("Últimos 30 días")).not.toBeInTheDocument();
  });

  it("ofrece los atajos pedidos", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" />);
    await screen.findByTestId("barras-servicio");
    fireEvent.focus(screen.getByRole("combobox", { name: "Periodo" }));
    fireEvent.click(screen.getByRole("combobox", { name: "Periodo" }));
    expect(screen.getAllByRole("option").map((o) => o.textContent)).toEqual(["Últimos 7 días", "Últimos 30 días", "Últimos 90 días", "Este mes", "Mes pasado", "Personalizado"]);
  });

  it("rango invertido o de más de 366 días: avisa y no busca", async () => {
    const { repo, resumen } = repoCon();
    render(<ReportesIruc repo={repo} alcance="mi-compania" />);
    await screen.findByTestId("barras-servicio");
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-12-10" } });
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-12-20" } });
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2025-01-01" } });
    expect(screen.getByText("El rango no puede superar 366 días.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buscar" })).toBeDisabled();
    expect(resumen).toHaveBeenCalledTimes(1);
  });

  it("un 400 del servidor muestra su mensaje", async () => {
    const repo = crearReportesDeMuestra(0);
    repo.resumen = vi.fn().mockRejectedValueOnce(new ApiError(400, "x", undefined, { rango: ["El rango máximo es de 366 días."] }));
    render(<ReportesIruc repo={repo} alcance="mi-compania" />);
    expect(await screen.findByText("El rango máximo es de 366 días.")).toBeInTheDocument();
  });

  it("el nombre del Excel dice el periodo elegido", async () => {
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" />);
    await screen.findByTestId("barras-servicio");
    elegir("Periodo", "Este mes");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await screen.findByText(/^Este mes · Del/);
    await screen.findByTestId("barras-servicio");
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    expect(descargas[0]).toMatch(/^reporte-servicios-este-mes-\d{4}-\d{2}-\d{2}\.xlsx$/);
  });
});

describe("Resumen: tabla «Por usuario»", () => {
  const conPorUsuario = (porUsuario: ReportesRepositorio["porUsuario"]): ReportesRepositorio => ({ ...crearReportesDeMuestra(0), porUsuario });

  it("administrador: la ve, con el rango elegido y los totales", async () => {
    const porUsuario = vi.fn(crearReportesDeMuestra(0).porUsuario);
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} alcance="mi-compania" verDinero />);
    const seccion = await screen.findByRole("region", { name: "¿Quién consulta más?" }, { timeout: 3000 });
    expect(await within(seccion).findByText("Ana Ruiz")).toBeInTheDocument();
    expect(within(seccion).getByText("Sistema contable")).toBeInTheDocument();
    expect(within(seccion).getByTestId("totales-por-usuario")).toHaveTextContent("351 consultas");
    expect(porUsuario).toHaveBeenCalledTimes(1);
  });

  it("con otro periodo vuelve a pedir con ese rango", async () => {
    const porUsuario = vi.fn(crearReportesDeMuestra(0).porUsuario);
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} alcance="mi-compania" verDinero />);
    await screen.findByRole("region", { name: "¿Quién consulta más?" });
    elegir("Periodo", "Últimos 7 días");
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(porUsuario).toHaveBeenCalledTimes(2));
    expect(porUsuario.mock.calls[1][0]).toMatchObject(rangoDePeriodoResumen("7dias"));
  });

  it("403: la sección no se muestra", async () => {
    const porUsuario = vi.fn().mockRejectedValue(new ApiError(403, "Prohibido"));
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} alcance="mi-compania" verDinero />);
    await screen.findByTestId("barras-servicio");
    await waitFor(() => expect(porUsuario).toHaveBeenCalled());
    await waitFor(() => expect(screen.queryByRole("region", { name: "¿Quién consulta más?" })).not.toBeInTheDocument());
    expect(screen.queryByText("No se pudo cargar el consumo por usuario.")).not.toBeInTheDocument();
  });

  it("otro error: avisa y ofrece reintentar", async () => {
    const porUsuario = vi.fn().mockRejectedValueOnce(new Error("x")).mockResolvedValue({ filas: [] });
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} alcance="mi-compania" verDinero />);
    expect(await screen.findByText("No se pudo cargar el consumo por usuario.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("Nadie consultó en este periodo")).toBeInTheDocument();
  });

  it("usuario común: ni se pide ni se ve", async () => {
    const porUsuario = vi.fn();
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} alcance="mi-compania" />);
    await screen.findByTestId("barras-servicio");
    expect(porUsuario).not.toHaveBeenCalled();
    expect(screen.queryByText("¿Quién consulta más?")).not.toBeInTheDocument();
  });

  it("Super Admin: solo cuando elige una empresa", async () => {
    const porUsuario = vi.fn(crearReportesDeMuestra(0).porUsuario);
    const empresas = { clientes: async () => [{ id: "t1", nombre: "Empresa Demo" }] };
    render(<ReportesIruc repo={conPorUsuario(porUsuario)} empresas={empresas} />);
    await screen.findByTestId("barras-servicio");
    expect(porUsuario).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole("combobox", { name: "Empresa" })).toBeInTheDocument());
    // Espera a que carguen las opciones de empresa.
    await waitFor(() => {
      fireEvent.focus(screen.getByRole("combobox", { name: "Empresa" }));
      fireEvent.click(screen.getByRole("combobox", { name: "Empresa" }));
      expect(screen.getByRole("option", { name: "Empresa Demo" })).toBeInTheDocument();
    });
    fireEvent.mouseDown(screen.getByRole("option", { name: "Empresa Demo" }));
    const sigue = screen.queryByRole("option", { name: "Empresa Demo" });
    if (sigue) fireEvent.click(sigue);
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(porUsuario).toHaveBeenCalled());
    expect(porUsuario.mock.calls[0][0]).toMatchObject({ tenantId: "t1" });
  });
});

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
    const { unmount } = render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" verDinero cupoRepo={cupoRepo()} />);
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Resumen", "Por compañía", "En vivo", "Reporte detallado", "Consulta personalizada", "Mi cupo"]);
    unmount();
    const comun = render(<ReportesIruc repo={crearReportesDeMuestra(0)} alcance="mi-compania" />);
    expect(screen.queryByRole("tab", { name: "Mi cupo" })).not.toBeInTheDocument();
    comun.unmount();
    render(<ReportesIruc repo={crearReportesDeMuestra(0)} verDinero />);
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
