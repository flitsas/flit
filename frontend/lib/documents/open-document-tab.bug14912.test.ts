import { afterEach, describe, expect, it, vi } from "vitest";
import { buildNamedPdfViewerHtml, openNamedPdfInWindow } from "@/lib/documents/open-document-tab";

// Bug #14912 — el consolidado y el maestro se abren en una pestaña con su nombre y «Descargar».
describe("Bug #14912 — pestaña del PDF con nombre", () => {
  afterEach(() => vi.restoreAllMocks());

  it("la página lleva el nombre como título y en el enlace de descarga, escapado", () => {
    const html = buildNamedPdfViewerHtml('consolidado_maestro_RAD-1_ABC123.pdf');
    expect(html).toContain("<title>consolidado_maestro_RAD-1_ABC123.pdf</title>");
    expect(html).toContain('download="consolidado_maestro_RAD-1_ABC123.pdf"');

    const peligroso = buildNamedPdfViewerHtml('a"><script>x</script>.pdf');
    expect(peligroso).not.toContain("<script>x</script>");
    expect(peligroso).toContain("&lt;script&gt;");
  });

  it("escribe la página en la pestaña ya abierta, con la URL local creada por la pestaña", () => {
    const doc = document.implementation.createHTMLDocument("pestana");
    const createObjectURL = vi.fn(() => "blob:pestana/1");
    const win = {
      closed: false,
      opener: {},
      URL: { createObjectURL },
      document: {
        open: vi.fn(() => doc.open()),
        write: vi.fn((html: string) => doc.write(html)),
        close: vi.fn(() => doc.close()),
        getElementById: (id: string) => doc.getElementById(id),
      },
      location: { replace: vi.fn() },
    };

    openNamedPdfInWindow(
      new Blob(["%PDF"], { type: "application/pdf" }),
      "consolidado_RAD-9_SIN-PLACA.pdf",
      win as unknown as Window,
    );

    expect(createObjectURL).toHaveBeenCalledTimes(1);
    expect(win.location.replace).not.toHaveBeenCalled();
    expect(doc.title).toBe("consolidado_RAD-9_SIN-PLACA.pdf");
    const enlace = doc.getElementById("descargar") as HTMLAnchorElement;
    expect(enlace.getAttribute("download")).toBe("consolidado_RAD-9_SIN-PLACA.pdf");
    expect(enlace.getAttribute("href")).toBe("blob:pestana/1");
    expect((doc.getElementById("visor") as HTMLIFrameElement).getAttribute("src")).toBe("blob:pestana/1");
    expect(win.opener).toBeNull();
  });

  it("si no puede escribir en la pestaña, la abre como antes con la URL local", () => {
    const win = {
      closed: false,
      opener: null,
      URL: { createObjectURL: vi.fn(() => "blob:pestana/2") },
      document: {
        open: vi.fn(() => {
          throw new Error("bloqueado");
        }),
        write: vi.fn(),
        close: vi.fn(),
        getElementById: vi.fn(),
      },
      location: { replace: vi.fn() },
    };
    const original = URL.createObjectURL;
    URL.createObjectURL = vi.fn(() => "blob:fflit/3");
    try {
      openNamedPdfInWindow(new Blob(["%PDF"], { type: "application/pdf" }), "x.pdf", win as unknown as Window);
    } finally {
      URL.createObjectURL = original;
    }
    expect(win.location.replace).toHaveBeenCalledWith("blob:fflit/3");
  });
});
