// Feature B — `obtenerArchivo`: nombre del Content-Disposition o respaldo, detail del servidor tal cual, sin disparar
// la descarga; y `downloadFile` sigue igual tras extraer la petición.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { downloadFile, obtenerArchivo } from "../download";

const pdf = (headers: Record<string, string> = {}) => new Response(new Blob(["%PDF"]), { status: 200, headers: { "content-type": "application/pdf", ...headers } });
const problema = (status: number, detail: string) => new Response(JSON.stringify({ detail }), { status, headers: { "content-type": "application/problem+json" } });
const f = () => fetch as unknown as ReturnType<typeof vi.fn>;

beforeEach(() => vi.stubGlobal("fetch", vi.fn()));
afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("obtenerArchivo", () => {
  it("pide la ruta con query y toma el nombre (filename y filename*=UTF-8'')", async () => {
    f().mockResolvedValueOnce(pdf({ "content-disposition": 'attachment; filename="logqx-TRM-1.pdf"' }));
    const r = await obtenerArchivo("/api/v1/admin/log-qx/s1/pdf", { fallbackFilename: "x.pdf", query: { a: "1" } });
    expect(String(f().mock.calls[0][0])).toMatch(/\/api\/v1\/admin\/log-qx\/s1\/pdf\?a=1$/);
    expect(r.filename).toBe("logqx-TRM-1.pdf");
    f().mockResolvedValueOnce(pdf({ "content-disposition": "attachment; filename*=UTF-8''historial-placa-ABC%20123.pdf" }));
    expect((await obtenerArchivo("/y", { fallbackFilename: "x.pdf" })).filename).toBe("historial-placa-ABC 123.pdf");
  });

  it("sin Content-Disposition usa el respaldo y NO dispara la descarga en el navegador", async () => {
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click");
    f().mockResolvedValueOnce(pdf());
    expect((await obtenerArchivo("/y", { fallbackFilename: "confirmacion-runt-7-intento-2.pdf" })).filename).toBe("confirmacion-runt-7-intento-2.pdf");
    expect(click).not.toHaveBeenCalled();
  });

  it("un 404/500 lanza el detail del servidor tal cual", async () => {
    const h2 = "No puedes descargar el LOG QX de esta radicación: está fuera de tu alcance.";
    f().mockResolvedValueOnce(problema(404, h2));
    await expect(obtenerArchivo("/y", { fallbackFilename: "x.pdf" })).rejects.toThrow(h2);
    const h1 = "No se pudo generar el PDF del LOG QX: fallo al armar el archivo.";
    f().mockResolvedValueOnce(problema(500, h1));
    await expect(obtenerArchivo("/y", { fallbackFilename: "x.pdf" })).rejects.toThrow(h1);
  });
});

describe("downloadFile sigue igual", () => {
  it("dispara la descarga con el nombre del servidor y lanza el detail en error", async () => {
    let nombre = "";
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      nombre = this.download;
    });
    Object.assign(URL, { createObjectURL: vi.fn().mockReturnValue("blob:x"), revokeObjectURL: vi.fn() });
    f().mockResolvedValueOnce(pdf({ "content-disposition": 'attachment; filename="reporte.xlsx"' }));
    await downloadFile("/z", { fallbackFilename: "r.xlsx" });
    expect(nombre).toBe("reporte.xlsx");
    f().mockResolvedValueOnce(problema(403, "No tienes permiso."));
    await expect(downloadFile("/z", { fallbackFilename: "r.xlsx" })).rejects.toThrow("No tienes permiso.");
  });
});
