import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { Reportes } from "@/components/reportes/Reportes";
import type { EstadoSesion } from "@/components/ImpuestosShell";
import type { SesionImpuestos } from "@/lib/sesion";

// Uso de ejemplo: /reportes?grupo=flota&reporte=flota-runt. E13: grupo «Flota» con seis reportes sobre GET
// /reportes/{tipo}; montos null = «Sin dato». E14 (FE): Excel sin tope (el servidor parte en .zip, D15) y PDF hasta 1.000
// filas. E9: «Registrar pago» e «Importar pagos» en Estados de pago con impuestos.gerencial.pagos.registrar.

const push = vi.fn();
const replace = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/reportes",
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

const COLUMNAS_PAGOS = [
  { clave: "placa", etiqueta: "Placa" },
  { clave: "vigencia", etiqueta: "Vigencia" },
  { clave: "departamento", etiqueta: "Departamento" },
  { clave: "estado", etiqueta: "Estado" },
  { clave: "descuentoInformado", etiqueta: "Descuento informado por el portal" },
];

let filasPagos: Array<Record<string, unknown>>;
let totalReporte: number;
let anulado: boolean;
const posts: Array<{ ruta: string; cuerpo: unknown }> = [];

function api() {
  return vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(u), "http://app");
    const metodo = init?.method ?? "GET";
    if (metodo === "POST") {
      posts.push({ ruta: url.pathname, cuerpo: init?.body instanceof FormData ? "archivo" : JSON.parse(String(init?.body ?? "null")) });
      if (url.pathname === "/api/v1/impuestos/gerencial/pagos/p9/anular") {
        anulado = true;
        filasPagos = filasPagos.map((f) => (f.placa === "ABC123" ? { ...f, estado: "ABIERTA", fuentePago: null } : f));
        return Response.json({ id: "a9", obligacionId: "o1", fecha: "2026-04-15", monto: -900000, origen: "ANULACION", anulaId: "p9", registradoEn: "2026-04-16T15:00:00Z" });
      }
      if (url.pathname === "/api/v1/impuestos/gerencial/obligaciones/o1/pagos") {
        filasPagos = filasPagos.map((f) => (f.placa === "ABC123" ? { ...f, estado: "PAGADA", fuentePago: "MANUAL" } : f));
        return Response.json({}, { status: 201 });
      }
      // 1.4.0: AnalisisImportacionPagos en analizar y en la confirmación (que reenvía el archivo).
      const analisis = (registradas: number) => ({
        validas: Array.from({ length: 8 }, (_, i) => ({ fila: i + 2, placa: `AAA00${i}`, vigencia: 2026, fecha: "2026-04-15", monto: 900000, referencia: null })),
        rechazadas: [
          { fila: 10, placa: "ZZZ999", motivo: "PLACA_INEXISTENTE" },
          { fila: 11, placa: "ZZZ998", motivo: "PLACA_INEXISTENTE" },
        ],
        registradas,
      });
      if (url.pathname === "/api/v1/impuestos/gerencial/pagos/importacion/analizar") return Response.json(analisis(0));
      if (url.pathname === "/api/v1/impuestos/gerencial/pagos/importacion") return Response.json(analisis(8));
    }
    if (url.pathname === "/api/v1/impuestos/gerencial/obligaciones/o1/pagos")
      return Response.json([{ id: "p9", obligacionId: "o1", fecha: "2026-04-15", monto: 900000, referencia: null, origen: "MANUAL", anulaId: null, anulado, registradoPor: "Persona Demo", registradoEn: "2026-04-15T15:00:00Z" }]);
    if (/\/reportes\/[a-z-]+\/(excel|pdf)$/.test(url.pathname))
      return new Response(new Blob(["x"]), { status: 200, headers: { "Content-Disposition": 'attachment; filename="exp-123.zip"' } });
    if (url.pathname.startsWith("/api/v1/impuestos/reportes/")) {
      const tipo = url.pathname.split("/").at(-1) as string;
      if (tipo === "flota-pagos") return Response.json({ tipo, columnas: COLUMNAS_PAGOS, items: filasPagos, total: totalReporte, page: 1, pageSize: 50 });
      return Response.json({
        tipo,
        columnas: [
          { clave: "placa", etiqueta: "Placa" },
          { clave: "problema", etiqueta: "Problema" },
        ],
        items: [{ placa: "ABC123", problema: "Falta el documento del propietario en el RUNT", empresa: { id: "e-2", nombre: "Transportes Demo" } }],
        total: 1,
        page: 1,
        pageSize: 50,
      });
    }
    if (url.pathname === "/api/v1/impuestos/catalogos/reportes") return Response.json({ departamentos: [], usuarios: [] });
    return Response.json({});
  });
}

const PAGOS = ["impuestos.reportes.ver", "impuestos.reportes.exportar", "impuestos.gerencial.pagos.registrar"];

beforeEach(() => {
  push.mockReset();
  replace.mockReset();
  posts.length = 0;
  anulado = false;
  busqueda = new URLSearchParams("grupo=flota&reporte=flota-pagos");
  filasPagos = [
    { obligacionId: "o1", placa: "ABC123", vigencia: 2026, departamento: "Antioquia", estado: "PAGADA", fuentePago: "INFERIDO", descuentoInformado: 12000 },
    { obligacionId: "o2", placa: "BOG111", vigencia: 2026, departamento: "Bogotá D.C.", estado: "ABIERTA", fuentePago: null, descuentoInformado: null },
  ];
  totalReporte = 2;
  vi.stubGlobal("fetch", api());
});
afterEach(() => vi.unstubAllGlobals());

describe("E13 — grupo Flota en Reportes", () => {
  it("con impuestos.reportes.ver: el grupo «Flota» con sus seis reportes", async () => {
    conSesion(["impuestos.reportes.ver"]);
    busqueda = new URLSearchParams("grupo=flota");
    render(<Reportes />);
    expect(await screen.findByRole("tab", { name: "Flota" })).toHaveAttribute("aria-selected", "true");
    for (const n of ["Problemas RUNT", "Liquidaciones de flota", "Datos faltantes", "Dirección aplicada", "Estados de pago", "Historial de reprocesos"])
      expect(screen.getByRole("tab", { name: n })).toBeInTheDocument();
  });

  it("Super Admin sin compañía: «Problemas RUNT» con la columna «Compañía»", async () => {
    conSesion([], true);
    busqueda = new URLSearchParams("grupo=flota&reporte=flota-runt");
    render(<Reportes />);
    const tabla = await screen.findByRole("table", { name: "Problemas RUNT" });
    expect(within(tabla).getByRole("columnheader", { name: "Compañía" })).toBeInTheDocument();
    expect(within(tabla).getByText("Transportes Demo")).toBeInTheDocument();
  });

  it("Bogotá en Estados de pago: «Descuento informado por el portal» dice «Sin dato», no $0", async () => {
    conSesion(PAGOS);
    render(<Reportes />);
    const tabla = await screen.findByRole("table", { name: "Estados de pago" });
    const bogota = within(tabla).getAllByRole("row").find((r) => within(r).queryByText("BOG111"))!;
    expect(within(bogota).getByText("Sin dato")).toBeInTheDocument();
    expect(within(bogota).queryByText(/\$\s?0/)).toBeNull();
  });
});

describe("E14 (FE) — exportación de flota", () => {
  it("Excel de 120.000 filas no se bloquea: el servidor entrega el .zip con el id de exportación", async () => {
    conSesion(PAGOS);
    totalReporte = 120000;
    const nombres: string[] = [];
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      nombres.push(this.download);
    });
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: () => "blob:x", revokeObjectURL: () => {} }));
    render(<Reportes />);
    await screen.findByRole("table", { name: "Estados de pago" });
    const excel = screen.getByRole("button", { name: /Exportar Excel/ });
    expect(excel).not.toHaveAttribute("aria-disabled");
    fireEvent.click(excel);
    await waitFor(() => expect(nombres).toEqual(["exp-123.zip"]));
    click.mockRestore();
  });

  it("PDF por encima de 1.000 filas: «El PDF admite hasta 1.000 filas. Usa Excel.»", async () => {
    conSesion(PAGOS);
    totalReporte = 1500;
    render(<Reportes />);
    await screen.findByRole("table", { name: "Estados de pago" });
    expect(screen.getByText("El PDF admite hasta 1.000 filas. Usa Excel.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Exportar PDF/ })).toHaveAttribute("aria-disabled", "true");
  });
});

describe("E9 — registrar e importar pagos", () => {
  it("registrar un pago: la fila pasa de «Pagada · Inferido» a «Pagada · Registrado a mano»", async () => {
    conSesion(PAGOS);
    render(<Reportes />);
    const tabla = await screen.findByRole("table", { name: "Estados de pago" });
    expect(within(tabla).getByText("Pagada · Inferido")).toBeInTheDocument();
    fireEvent.click(within(tabla).getByRole("button", { name: "Registrar pago ABC123 2026" }));
    const dialogo = await screen.findByRole("dialog", { name: "Registrar pago" });
    fireEvent.change(within(dialogo).getByLabelText("Fecha de pago"), { target: { value: "2026-04-15" } });
    fireEvent.change(within(dialogo).getByLabelText("Monto pagado"), { target: { value: "900000" } });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Guardar pago" }));
    expect(await screen.findByText("Pagada · Registrado a mano")).toBeInTheDocument();
    expect(posts[0]).toEqual({ ruta: "/api/v1/impuestos/gerencial/obligaciones/o1/pagos", cuerpo: { fecha: "2026-04-15", monto: 900000, referencia: null } });
  });

  it("importar pagos: vista previa con válidas y rechazadas, y se confirman solo las válidas", async () => {
    conSesion(PAGOS);
    render(<Reportes />);
    await screen.findByRole("table", { name: "Estados de pago" });
    fireEvent.click(screen.getByRole("button", { name: "Importar pagos" }));
    const dialogo = await screen.findByRole("dialog", { name: "Importar pagos" });
    expect(within(dialogo).getByRole("button", { name: "Descargar plantilla" })).toBeInTheDocument();
    const archivo = new File(["x"], "pagos.xlsx", { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" });
    fireEvent.change(within(dialogo).getByLabelText("Archivo de pagos"), { target: { files: [archivo] } });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Revisar archivo" }));
    expect(await within(dialogo).findByText("8 filas válidas · 2 rechazadas")).toBeInTheDocument();
    expect(within(dialogo).getAllByText("La placa no es de tu compañía.")).toHaveLength(2);
    fireEvent.click(within(dialogo).getByRole("button", { name: "Confirmar 8 pagos válidos" }));
    await waitFor(() => expect(posts.map((p) => p.ruta)).toContain("/api/v1/impuestos/gerencial/pagos/importacion"));
    expect(await screen.findByText("8 pagos registrados.")).toBeInTheDocument();
  });

  it("D21: «Historial de pagos» de la fila; anular un pago recarga el historial y el reporte (totales)", async () => {
    conSesion(PAGOS);
    render(<Reportes />);
    const tabla = await screen.findByRole("table", { name: "Estados de pago" });
    fireEvent.click(within(tabla).getByRole("button", { name: "Historial de pagos ABC123 2026" }));
    const historial = await screen.findByRole("dialog", { name: "Historial de pagos" });
    fireEvent.click(await within(historial).findByRole("button", { name: "Anular pago del 15/04/2026" }));
    const confirmacion = await screen.findByRole("dialog", { name: "Anular pago" });
    fireEvent.click(within(confirmacion).getByRole("button", { name: "Anular pago" }));
    expect(await within(historial).findByText("Anulado")).toBeInTheDocument();
    expect(posts.map((p) => p.ruta)).toContain("/api/v1/impuestos/gerencial/pagos/p9/anular");
    await waitFor(() => expect(screen.queryByText("Pagada · Inferido")).toBeNull());
    expect(within(screen.getByRole("table", { name: "Estados de pago" })).getAllByText("Pendiente")).toHaveLength(2);
  });

  it("sin permiso de registrar pagos no ve «Registrar pago» ni «Importar pagos»", async () => {
    conSesion(["impuestos.reportes.ver"]);
    render(<Reportes />);
    await screen.findByRole("table", { name: "Estados de pago" });
    expect(screen.queryByRole("button", { name: /Registrar pago/ })).toBeNull();
    expect(screen.queryByRole("button", { name: "Importar pagos" })).toBeNull();
  });
});

describe("F2 — pestaña Gerencial en Reportes", () => {
  it("un gestor no ve «Gerencial»; un admin con impuestos.gerencial.ver sí, y lleva a /reportes/gerencial", async () => {
    conSesion(["impuestos.reportes.ver"]);
    const { unmount } = render(<Reportes />);
    await screen.findByRole("tab", { name: "Flota" });
    expect(screen.queryByRole("tab", { name: "Gerencial" })).toBeNull();
    unmount();

    conSesion(["impuestos.reportes.ver", "impuestos.gerencial.ver"]);
    render(<Reportes />);
    fireEvent.click(await screen.findByRole("tab", { name: "Gerencial" }));
    expect(push).toHaveBeenCalledWith("/reportes/gerencial");
  });
});
