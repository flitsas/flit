import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";

import CentroMensajes from "@/app/(app)/mensajes/page";
import DocumentoOcr from "@/app/(app)/ocr/documentos/[id]/page";
import { ToastProvider } from "@/components/Toast";
import { BotonDescargarPdf } from "@/components/ui/BotonDescargarPdf";

// Feature B, oleada 3 — «Descargar PDF» en el detalle de un mensaje y en el documento OCR. API simulada.
let qs = "";
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(qs),
  useParams: () => ({ id: "d1" }),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({
    sesion: { usuario: { id: "u0", esSuperAdmin: false }, permisos: ["comparendos.mensajes.ver", "comparendos.ocr.ver"], empresa: { id: "e1", nombre: "E", capacidades: {} } },
    cargando: false,
    error: null,
  }),
}));
vi.mock("@/components/Pantalla", async (o) => ({ ...(await o<typeof import("@/components/Pantalla")>()), Requiere: ({ children }: { children: React.ReactNode }) => <>{children}</> }));
vi.mock("@/components/detalle/useAbrirDetalle", () => ({ useAbrirDetalle: () => vi.fn() }));
const m = vi.hoisted(() => ({ apiFetch: vi.fn(), apiGetArchivo: vi.fn(), guardarBlob: vi.fn() }));
vi.mock("@/lib/api", async (o) => ({ ...(await o<typeof import("@/lib/api")>()), apiFetch: m.apiFetch, apiGetArchivo: m.apiGetArchivo }));
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: m.guardarBlob }));

const MENSAJE = { id: "m1", asunto: "Aviso", tipo: "Aviso1", estado: "Enviado", creadoEn: "2026-11-01T10:00:00Z", destinatarios: null, comparendoId: null, adjuntos: [], intentos: [], aperturas: 0, html: null };
const DOC = {
  id: "d1", paqueteId: "p1", nombreArchivo: "a.pdf", tipoArchivo: "PDF", archivoId: "ar1", estado: "Completo", intentos: 1, proveedorModelo: null,
  numeroComparendoExtraido: "11001000000012345678", camposFaltantes: [], tipoFallo: null, mensajeError: null, reintentable: false, avisoNumero: null,
  numeroPorConfirmar: false, reprocesos: 0, maximoReprocesos: 3, motivoNoReprocesable: null, versionPrompt: null, comparendoId: null,
  procesadoEn: "2026-11-02T10:00:00Z", revisadoEn: null, motivoDescarte: null, duplicado: null, campos: [], ediciones: [], historialIntentos: [],
};
const pdf = (filename: string) => ({ blob: new Blob(["%PDF"]), filename });
const boton = () => screen.queryByRole("button", { name: /descargar pdf/i });

beforeEach(() => {
  qs = "mensaje=m1";
  m.apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/mensajes") return Promise.resolve({ items: [], total: 0 });
    if (ruta === "/mensajes/m1") return Promise.resolve(MENSAJE);
    if (ruta === "/ocr/documentos/d1") return Promise.resolve(DOC);
    return Promise.resolve([]);
  });
});
afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

describe("Detalle de un mensaje", () => {
  it("el botón sale con el detalle, arriba de la columna de datos (no en el pie: MENOR 8e) y descarga el PDF de ese mensaje", async () => {
    let soltar: () => void = () => {};
    m.apiFetch.mockImplementation((ruta: string) =>
      ruta === "/mensajes/m1" ? new Promise((r) => (soltar = () => r(MENSAJE))) : Promise.resolve({ items: [], total: 0 }),
    );
    m.apiGetArchivo.mockResolvedValue(pdf("mensaje-m1.pdf"));
    await act(async () => render(<ToastProvider><CentroMensajes /></ToastProvider>));
    await screen.findByRole("dialog");
    expect(screen.queryByTestId("mensaje-pdf")).toBeNull();
    expect(boton()).toBeNull();
    await act(async () => soltar());
    expect((await screen.findByTestId("mensaje-pdf")).closest("aside")).not.toBeNull();
    await act(async () => { fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i })); });
    expect(await screen.findByText("Descarga iniciada: mensaje-m1.pdf")).toBeInTheDocument();
    expect(m.apiGetArchivo).toHaveBeenCalledWith("/mensajes/m1/pdf", "mensaje-m1.pdf");
    expect(m.guardarBlob).toHaveBeenCalledTimes(1);
  });

  it("si el detalle falla no se ofrece; el detail del servidor sale tal cual", async () => {
    m.apiFetch.mockImplementation((ruta: string) => (ruta === "/mensajes/m1" ? Promise.reject(new Error("No se pudo cargar el mensaje.")) : Promise.resolve({ items: [], total: 0 })));
    await act(async () => render(<ToastProvider><CentroMensajes /></ToastProvider>));
    await screen.findByText("No se pudo cargar el mensaje.");
    expect(boton()).toBeNull();
  });
});

describe("Documento OCR", () => {
  it("el botón va en la cabecera y pide el PDF de ese documento; H-2 se muestra tal cual", async () => {
    m.apiGetArchivo.mockRejectedValueOnce(new Error("No puedes descargar este documento: está fuera de tu alcance.")).mockResolvedValue(pdf("documento-ocr-d1.pdf"));
    await act(async () => render(<ToastProvider><DocumentoOcr /></ToastProvider>));
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(b.closest("header")).not.toBeNull();
    await act(async () => { fireEvent.click(b); });
    expect(await screen.findByRole("alert")).toHaveTextContent("está fuera de tu alcance");
    await act(async () => { fireEvent.click(b); });
    expect(await screen.findByText("Descarga iniciada: documento-ocr-d1.pdf")).toBeInTheDocument();
    expect(m.apiGetArchivo).toHaveBeenLastCalledWith("/ocr/documentos/d1/pdf", "documento-ocr-d1.pdf");
    expect(m.guardarBlob).toHaveBeenCalledTimes(1); // el fallo no guarda nada; el éxito, una vez
  });
});

describe("BotonDescargarPdf de Comparendos con `objeto`", () => {
  it("los textos de estado y error genérico nombran lo que se descarga", async () => {
    let fallar: (e: unknown) => void = () => {};
    render(<BotonDescargarPdf objeto="del mensaje" aviso="izquierda" onDescargar={() => new Promise((_, rej) => (fallar = rej))} />);
    await act(async () => { fireEvent.click(screen.getByRole("button", { name: /descargar pdf/i })); });
    expect(screen.getByRole("status")).toHaveTextContent("Generando PDF del mensaje…");
    await act(async () => fallar(new TypeError("Failed to fetch")));
    expect(screen.getByRole("alert")).toHaveTextContent("No se pudo generar el PDF del mensaje: no hay conexión con el servidor.");
  });
});
