// Feature B, 1.ª HU — descarga del PDF del seguimiento: nombre del archivo, texto del servidor y objectURL.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { apiGetArchivo } from "@/lib/api";
import { guardarBlob } from "@/lib/guardar-blob";

vi.mock("@flit/auth/client", () => ({ isReauthenticating: () => false, reauthenticate: vi.fn() }));

const pdf = (headers: Record<string, string> = {}) => new Response(new Blob(["%PDF"]), { status: 200, headers: { "content-type": "application/pdf", ...headers } });
const problema = (status: number, detail: string) => new Response(JSON.stringify({ detail }), { status, headers: { "content-type": "application/problem+json" } });

describe("apiGetArchivo", () => {
  beforeEach(() => vi.stubGlobal("fetch", vi.fn()));
  afterEach(() => vi.unstubAllGlobals());

  it("pide la ruta con el prefijo de Comparendos y toma el nombre de Content-Disposition", async () => {
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValue(pdf({ "content-disposition": 'attachment; filename="seguimiento-110010001.pdf"' }));
    const r = await apiGetArchivo("/comparendos/c1/seguimiento/pdf", "respaldo.pdf");
    expect(String((fetch as ReturnType<typeof vi.fn>).mock.calls[0][0])).toBe("/api/v1/comparendos/comparendos/c1/seguimiento/pdf");
    expect(r.filename).toBe("seguimiento-110010001.pdf");
  });

  it("entiende filename*=UTF-8'' y sin cabecera usa el nombre de respaldo", async () => {
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValueOnce(pdf({ "content-disposition": "attachment; filename*=UTF-8''seguimiento-A%20B.pdf" }));
    expect((await apiGetArchivo("/x", "r.pdf")).filename).toBe("seguimiento-A B.pdf");
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValueOnce(pdf());
    expect((await apiGetArchivo("/x", "seguimiento-123.pdf")).filename).toBe("seguimiento-123.pdf");
  });

  it("el detail del servidor sale tal cual (H-2 en 404, H-1 en 500) y no entrega archivo", async () => {
    const h2 = "No puedes descargar el seguimiento de este comparendo: está fuera de tu alcance.";
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValueOnce(problema(404, h2));
    await expect(apiGetArchivo("/x", "r.pdf")).rejects.toThrow(h2);
    const h1 = "No se pudo generar el PDF del seguimiento: fallo al armar el archivo.";
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValueOnce(problema(500, h1));
    await expect(apiGetArchivo("/x", "r.pdf")).rejects.toThrow(h1);
  });
});

describe("apiGetArchivo — texto de los errores (alineado con Impuestos y Diagnóstico)", () => {
  beforeEach(() => vi.stubGlobal("fetch", vi.fn()));
  afterEach(() => vi.unstubAllGlobals());
  const json = (status: number, cuerpo: unknown) => new Response(JSON.stringify(cuerpo), { status, headers: { "content-type": "application/json" } });
  const mensaje = async (r: Response) => {
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValueOnce(r);
    return apiGetArchivo("/x", "r.pdf").then(() => "sin error", (e: Error) => e.message);
  };

  it("con 5xx solo vale detail: un 502 con title en inglés no se muestra (el botón pone su texto)", async () => {
    expect(await mensaje(json(502, { title: "Bad Gateway" }))).toBe("");
    expect(await mensaje(json(500, { title: "Internal Server Error", error: "Algo falló en el servidor" }))).toBe("");
    expect(await mensaje(json(500, { detail: "No se pudo generar el PDF del mensaje: fallo al armar el archivo." }))).toBe("No se pudo generar el PDF del mensaje: fallo al armar el archivo.");
  });

  it("4xx: detail → message → errors → error si es frase → title; un código suelto nunca; 403 sin texto dice que falta permiso", async () => {
    expect(await mensaje(json(400, { error: "Frase del error", detail: "Frase del detail" }))).toBe("Frase del detail");
    expect(await mensaje(json(400, { code: "X", message: "Frase del message", error: "Frase del error" }))).toBe("Frase del message");
    expect(await mensaje(json(422, { errors: { fecha: ["La fecha no es válida."] } }))).toBe("La fecha no es válida.");
    expect(await mensaje(json(400, { error: "Frase del error", title: "Bad Request" }))).toBe("Frase del error");
    expect(await mensaje(json(400, { error: "OUT_OF_SCOPE", title: "Bad Request" }))).toBe("Bad Request");
    expect(await mensaje(json(403, { error: "forbidden" }))).toBe("No tienes permiso para descargar este PDF.");
  });
});

describe("guardarBlob", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("descarga con el nombre dado, quita el enlace y libera el objectURL 1 s después (no antes)", () => {
    const liberar = vi.fn();
    Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue("blob:abc"), revokeObjectURL: liberar });
    let descarga = "";
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      descarga = `${this.download}|${this.href}`;
    });
    guardarBlob(new Blob(["x"]), "seguimiento-1.pdf");
    expect(descarga).toBe("seguimiento-1.pdf|blob:abc");
    expect(document.querySelector("a[download]")).toBeNull();
    vi.advanceTimersByTime(999);
    expect(liberar).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);
    expect(liberar).toHaveBeenCalledWith("blob:abc");
  });

  it("libera el objectURL aunque el clic lance (ruta de error)", () => {
    const liberar = vi.fn();
    Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue("blob:err"), revokeObjectURL: liberar });
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {
      throw new Error("bloqueado");
    });
    expect(() => guardarBlob(new Blob(["x"]), "a.pdf")).toThrow("bloqueado");
    expect(document.querySelector("a[download]")).toBeNull();
    vi.advanceTimersByTime(1000);
    expect(liberar).toHaveBeenCalledWith("blob:err");
  });
});
