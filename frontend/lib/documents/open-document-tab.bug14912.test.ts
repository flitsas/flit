import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  borrarVisorDocumento,
  dispositionInline,
  nombreArchivoVisor,
  openNamedPdfInWindow,
  VISOR_DOCUMENTO_CACHE,
  VISOR_DOCUMENTO_SCOPE,
} from "@/lib/documents/open-document-tab";

// Uso de ejemplo: void openNamedPdfInWindow(blob, "consolidado_maestro_FT1-1_ABC123.pdf", pestanaAbierta)
// Bug #14912 — el consolidado y el maestro se abren en el visor del navegador con su nombre real.

function pestana() {
  return { closed: false, opener: {}, location: { replace: vi.fn() } };
}

describe("Bug #14912 — nombre del archivo en el visor", () => {
  it("nombreArchivoVisor quita rutas y comillas y asegura la extensión .pdf", () => {
    expect(nombreArchivoVisor("consolidado_maestro_FT1-0000332_ZZT921.pdf")).toBe(
      "consolidado_maestro_FT1-0000332_ZZT921.pdf",
    );
    expect(nombreArchivoVisor('../x/"raro"')).toBe("raro.pdf");
    expect(nombreArchivoVisor("")).toBe("documento.pdf");
  });

  it("dispositionInline lleva el nombre en ASCII y en UTF-8", () => {
    expect(dispositionInline("consolidado_FT1-9_SIN-PLACA.pdf")).toBe(
      "inline; filename=\"consolidado_FT1-9_SIN-PLACA.pdf\"; filename*=UTF-8''consolidado_FT1-9_SIN-PLACA.pdf",
    );
    expect(dispositionInline("año.pdf")).toContain('filename="ano.pdf"');
    expect(dispositionInline("año.pdf")).toContain("filename*=UTF-8''a%C3%B1o.pdf");
  });
});

describe("Bug #14912 — openNamedPdfInWindow", () => {
  const put = vi.fn();
  const keys = vi.fn(async () => [] as Request[]);
  const borrar = vi.fn();
  const register = vi.fn();

  beforeEach(() => {
    put.mockReset();
    keys.mockClear();
    borrar.mockReset();
    register.mockReset().mockResolvedValue({ active: {} });
    vi.stubGlobal("caches", { open: vi.fn(async () => ({ put, keys, delete: borrar })) });
    Object.defineProperty(navigator, "serviceWorker", { value: { register }, configurable: true });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, "serviceWorker");
    vi.restoreAllMocks();
  });

  it("guarda el PDF bajo /visor-documento/<id>/<nombre> con Content-Disposition y abre esa ruta en la pestaña", async () => {
    const win = pestana();
    await openNamedPdfInWindow(
      new Blob(["%PDF"], { type: "application/pdf" }),
      "consolidado_maestro_FT1-0000332_ZZT921.pdf",
      win as unknown as Window,
    );

    expect(register).toHaveBeenCalledWith("/visor-documento-sw.js", { scope: VISOR_DOCUMENTO_SCOPE });
    expect(caches.open).toHaveBeenCalledWith(VISOR_DOCUMENTO_CACHE);
    const [ruta, respuesta] = put.mock.calls[0] as [string, Response];
    expect(ruta).toMatch(/^\/visor-documento\/\d+-[0-9a-f-]{36}\/consolidado_maestro_FT1-0000332_ZZT921\.pdf$/);
    expect(respuesta.headers.get("content-type")).toBe("application/pdf");
    expect(respuesta.headers.get("cache-control")).toBeNull();
    expect(respuesta.headers.get("content-disposition")).toContain(
      'filename="consolidado_maestro_FT1-0000332_ZZT921.pdf"',
    );
    expect(win.location.replace).toHaveBeenCalledWith(ruta);
  });

  it("sin service worker abre el PDF como antes (URL local), sin romper la apertura", async () => {
    Reflect.deleteProperty(navigator, "serviceWorker");
    const original = URL.createObjectURL;
    URL.createObjectURL = vi.fn(() => "blob:flit/1");
    const win = pestana();
    try {
      await openNamedPdfInWindow(new Blob(["%PDF"], { type: "application/pdf" }), "x.pdf", win as unknown as Window);
    } finally {
      URL.createObjectURL = original;
    }
    expect(put).not.toHaveBeenCalled();
    expect(win.location.replace).toHaveBeenCalledWith("blob:flit/1");
  });

  it("purga los PDF vencidos del visor antes de guardar uno nuevo", async () => {
    keys.mockResolvedValueOnce([
      new Request("http://localhost/visor-documento/1-viejo/a.pdf"),
      new Request(`http://localhost/visor-documento/${Date.now()}-nuevo/b.pdf`),
    ]);
    await openNamedPdfInWindow(new Blob(["%PDF"], { type: "application/pdf" }), "c.pdf", pestana() as unknown as Window);
    expect(borrar).toHaveBeenCalledTimes(1);
    expect((borrar.mock.calls[0][0] as Request).url).toContain("/1-viejo/");
  });

  it("borrarVisorDocumento borra la caché entera del visor (cierre de sesión)", async () => {
    const borrarCache = vi.fn(async () => true);
    vi.stubGlobal("caches", { delete: borrarCache });
    borrarVisorDocumento();
    expect(borrarCache).toHaveBeenCalledWith(VISOR_DOCUMENTO_CACHE);
  });
});
