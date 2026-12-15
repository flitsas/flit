// Feature B, 1.ª HU — botón «Descargar PDF» del seguimiento en la línea de tiempo del detalle. La API está simulada.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ContenidoDetalle } from "@/components/detalle/ContenidoDetalle";
import { ToastProvider } from "@/components/Toast";
import type { DetalleComparendo } from "@/lib/tipos";

const apiFetch = vi.fn();
const apiGetArchivo = vi.fn();
const guardarBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiGetArchivo: (...a: unknown[]) => apiGetArchivo(...a),
}));
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: (...a: unknown[]) => guardarBlob(...a) }));
const sesion = { current: { usuario: { id: "u1", esSuperAdmin: false }, permisos: [] as string[], empresa: null } as unknown };
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: sesion.current, cargando: false, error: null }) }));
vi.mock("next/link", () => ({ default: ({ href, children, ...p }: { href: string; children: React.ReactNode }) => <a href={href} {...p}>{children}</a> }));

const detalle = {
  id: "c1", numero: "11001000000012345", placa: "ABC123", estadoProceso: "SinProcesar", ultimoHito: "Ninguno",
  situacion: { estadoLegal: "EnTiempo", diasHabilesRestantes: 9, proximoAVencer: false, ventanaDescuento: "Descuento50", finDescuentoVigente: "2026-12-12", diasHabilesDescuento: 6 },
  plazos: { limiteGestion: null, limite50: null, limite25: null, caducidad: null, prescripcion: null },
  fuente: "Simit", fuentePrincipal: null,
  vehiculo: { placa: "ABC123", tipoVehiculo: "Automóvil", servicioVehiculo: "Particular" },
  compania: { nitConsultado: null, titular: null, tipoDocumentoInfractor: null, numeroDocumentoInfractor: null, nitMonitoreado: null, placaMonitoreada: null },
  infraccion: { codigo: "C29", descripcion: "Exceso de velocidad", direccion: null, fechaImposicion: "2026-11-01", horaImposicion: null, fechaNotificacion: null, esFotomulta: true },
  organismo: { id: "o1", codigo: "11001", nombre: "Secretaría de Movilidad", municipio: "Bogotá", departamento: null, tieneCorreo: true },
  secretariaTexto: null, valores: { valorCapital: 600000, valorAdicional: 0, valorTotal: 650000 }, estadoFuente: null, enCobroCoactivo: false,
  evidencia: { archivoEvidenciaId: null, fotoEvidenciaUrl: null }, activo: true, motivoInactivacion: null, detalleInactivacion: null,
  estadoCambioContraventor: "SinSolicitud", estadoConsultaContraventor: null, errorConsultaContraventor: null, pagado: false, contraventor: null,
  historialContraventor: [], documentos: [], solicitudesCambio: [], dp: null, pago: null, fuentes: [],
} as unknown as DetalleComparendo;

const evento = (i: number) => ({ id: `e${i}`, tipo: "observacion", ocurridoEn: `2026-11-${String(20 - i).padStart(2, "0")}T10:00:00Z`, actorTipo: "Usuario", actorNombre: "ana", descripcion: `evento ${i}`, relacionadoTipo: null, relacionadoId: null });

class IOFalso {
  observe() {}
  disconnect() {}
  unobserve() {}
  takeRecords() { return []; }
}

function rutas(timeline: () => Promise<unknown>) {
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/comparendos/c1") return Promise.resolve(detalle);
    if (ruta.endsWith("/timeline")) return timeline();
    return Promise.resolve([]);
  });
}
const montar = () => render(<ToastProvider><div data-shell-scroll><ContenidoDetalle id="c1" extensiones={{ acciones: () => null, dp: () => null, pago: () => null }} /></div></ToastProvider>);
const botones = () => screen.queryAllByRole("button", { name: /descargar pdf/i });

beforeEach(() => {
  sesion.current = { usuario: { id: "u1", esSuperAdmin: false }, permisos: [], empresa: null };
  Element.prototype.scrollIntoView = vi.fn();
  vi.stubGlobal("IntersectionObserver", IOFalso);
  rutas(() => Promise.resolve([evento(0)]));
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  apiGetArchivo.mockReset();
  guardarBlob.mockReset();
  vi.unstubAllGlobals();
});

describe("PDF del seguimiento en la línea de tiempo del detalle", () => {
  it("clic feliz: pide el PDF del comparendo, lo guarda con el nombre del servidor y avisa", async () => {
    const blob = new Blob(["x"]);
    apiGetArchivo.mockResolvedValue({ blob, filename: "seguimiento-11001000000012345.pdf" });
    montar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: seguimiento-11001000000012345.pdf")).toBeInTheDocument();
    expect(apiGetArchivo).toHaveBeenCalledWith("/comparendos/c1/seguimiento/pdf", "seguimiento-11001000000012345.pdf");
    expect(guardarBlob).toHaveBeenCalledWith(blob, "seguimiento-11001000000012345.pdf");
  });

  it("el botón vive en la cabecera de «Línea de tiempo» (y no en otra sección)", async () => {
    montar();
    const boton = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(within(screen.getByTestId("detalle-timeline")).getByRole("button", { name: /descargar pdf/i })).toBe(boton);
    expect(botones()).toHaveLength(1);
  });

  it("un error del servidor sale tal cual en alerta y no se guarda nada", async () => {
    apiGetArchivo.mockRejectedValue(new Error("No puedes descargar el seguimiento de este comparendo: está fuera de tu alcance."));
    montar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No puedes descargar el seguimiento de este comparendo: está fuera de tu alcance.");
    expect(guardarBlob).not.toHaveBeenCalled();
    expect(screen.queryByText(/Descarga iniciada/)).toBeNull();
  });

  it("un corte de red se muestra en español, sin «Failed to fetch»", async () => {
    apiGetArchivo.mockRejectedValue(new TypeError("Failed to fetch"));
    montar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent("No se pudo generar el PDF del seguimiento: no hay conexión con el servidor.");
    expect(alerta).not.toHaveTextContent(/Failed to fetch/);
  });

  it("un TypeError de programación NO se disfraza de «sin conexión»", async () => {
    apiGetArchivo.mockRejectedValue(new TypeError("Cannot read properties of undefined (reading 'blob')"));
    montar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).not.toHaveTextContent(/no hay conexión/);
  });

  it("mientras genera: «Generando PDF del seguimiento…», la espera del kit y un segundo clic no pide otro PDF", async () => {
    let resolver: () => void = () => {};
    apiGetArchivo.mockReturnValue(new Promise((r) => (resolver = () => r({ blob: new Blob(["x"]), filename: "s.pdf" }))));
    montar();
    const boton = await screen.findByRole("button", { name: /descargar pdf/i });
    fireEvent.click(boton);
    fireEvent.click(boton); // doble clic: la guarda `enCurso` lo ignora
    expect(screen.getByText("Generando PDF del seguimiento…")).toBeInTheDocument();
    // `cargando` del kit: aria-disabled sin soltar el foco (como en Trámites), no `disabled`.
    expect(screen.getByRole("button", { name: /descargar pdf/i })).toHaveAttribute("aria-disabled", "true");
    expect(apiGetArchivo).toHaveBeenCalledTimes(1);
    resolver();
    expect(await screen.findByText("Descarga iniciada: s.pdf")).toBeInTheDocument();
  });

  it("sin botón si la línea de tiempo no cargó, y sin botón mientras carga", async () => {
    rutas(() => Promise.reject(new Error("falló")));
    montar();
    await screen.findByText("falló");
    expect(botones()).toHaveLength(0);
    cleanup();

    rutas(() => new Promise(() => {}));
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(botones()).toHaveLength(0);
  });

  it("sí hay botón con la línea de tiempo vacía y con más de 8 eventos (el PDF trae todos)", async () => {
    rutas(() => Promise.resolve([]));
    montar();
    expect(await screen.findByRole("button", { name: /descargar pdf/i })).toBeInTheDocument();
    cleanup();

    rutas(() => Promise.resolve(Array.from({ length: 11 }, (_, i) => evento(i))));
    montar();
    expect(await screen.findByRole("button", { name: /descargar pdf/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ver todo (11 eventos)" })).toBeInTheDocument();
  });

  it("no rompe las demás secciones: el contraventor, el DP y el pago siguen ahí sin botón propio", async () => {
    montar();
    await screen.findByRole("button", { name: /descargar pdf/i });
    for (const id of ["detalle-contraventor", "detalle-dp", "detalle-pago"]) {
      const sec = screen.getByTestId(id);
      expect(sec).toBeInTheDocument();
      expect(within(sec).queryByRole("button", { name: /descargar pdf/i })).toBeNull();
      expect(within(sec).getByRole("heading", { level: 2 })).toBeInTheDocument();
    }
  });

  it("al filtrar por tipo (recarga), el botón no parpadea fuera mientras la lista vuelve a cargar", async () => {
    let n = 0;
    rutas(() => (++n === 1 ? Promise.resolve([evento(0)]) : new Promise(() => {})));
    montar();
    await screen.findByRole("button", { name: /descargar pdf/i });
    const filtro = screen.getByLabelText("Filtrar por tipo de evento") as HTMLSelectElement;
    fireEvent.change(filtro, { target: { value: filtro.options[1].value } });
    await waitFor(() => expect(screen.getByText("Cargando eventos…")).toBeInTheDocument());
    expect(botones()).toHaveLength(1);
  });

  it("si una recarga falla después de haber cargado, el botón se retira (no se ofrece con la línea de tiempo caída)", async () => {
    let n = 0;
    rutas(() => (++n === 1 ? Promise.resolve([evento(0)]) : Promise.reject(new Error("se cayó"))));
    montar();
    await screen.findByRole("button", { name: /descargar pdf/i });
    const filtro = screen.getByLabelText("Filtrar por tipo de evento") as HTMLSelectElement;
    fireEvent.change(filtro, { target: { value: filtro.options[1].value } });
    await screen.findByText("se cayó");
    await waitFor(() => expect(botones()).toHaveLength(0));
  });

  it("el SuperAdmin (solo lectura) también lo ve: descargar es leer, y el permiso lo exige la API", async () => {
    sesion.current = { usuario: { id: "u9", esSuperAdmin: true }, permisos: [], empresa: null };
    montar();
    expect(await screen.findByRole("button", { name: /descargar pdf/i })).toBeInTheDocument();
  });

  it("sin permiso: la API responde 403 y el aviso sale en alerta (el botón no inventa permisos)", async () => {
    apiGetArchivo.mockRejectedValue(new Error("No tienes permiso para esta acción."));
    montar();
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No tienes permiso para esta acción.");
    expect(guardarBlob).not.toHaveBeenCalled();
  });
});
