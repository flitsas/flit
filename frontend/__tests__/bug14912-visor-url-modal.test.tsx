/**
 * Bug #14912 — con `visorUrl` el visor lleva la pestaña directo a la URL del API (sin bajar el blob);
 * sin ella conserva el blob. Datos ficticios.
 */
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, waitFor } from "@testing-library/react";

const mocks = vi.hoisted(() => ({
  openLoadingDocumentTab: vi.fn(() => ({ closed: false, close: vi.fn() }) as unknown as Window),
  openObjectUrlInWindow: vi.fn(),
}));

vi.mock("@/lib/documents/open-document-tab", () => ({
  openLoadingDocumentTab: mocks.openLoadingDocumentTab,
  openObjectUrlInWindow: mocks.openObjectUrlInWindow,
}));

import { DocumentPreviewModal } from "@/components/shared/DocumentPreviewModal";

const VISOR = "https://api.dev.flitsas.online/api/v1/visor-documento/tk/consolidado_FT1-1_ABC123.pdf";

const BASE = {
  open: true,
  onClose: vi.fn(),
  title: "Consolidado",
  mimetype: "application/pdf",
  loading: false,
  error: null,
  onDownload: vi.fn(),
};

beforeEach(() => {
  vi.clearAllMocks();
  vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:copia"), revokeObjectURL: vi.fn() }));
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("DocumentPreviewModal — visorUrl (Bug #14912)", () => {
  it("con visorUrl la pestaña va a esa URL y no se baja el blob", async () => {
    const fetchSpy = vi.fn();
    vi.stubGlobal("fetch", fetchSpy);
    const onClose = vi.fn();
    render(<DocumentPreviewModal {...BASE} onClose={onClose} url={VISOR} visorUrl={VISOR} descargaEnAviso />);
    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(mocks.openObjectUrlInWindow.mock.calls[0][0]).toBe(VISOR);
    expect(fetchSpy).not.toHaveBeenCalled();
    expect(onClose).toHaveBeenCalled();
  });

  it("sin visorUrl baja el blob y abre una copia local", async () => {
    const fetchSpy = vi.fn(async () => new Response(new Blob(["%PDF"]), { status: 200 }));
    vi.stubGlobal("fetch", fetchSpy);
    render(<DocumentPreviewModal {...BASE} url="https://storage.test/firmada" />);
    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(fetchSpy).toHaveBeenCalledWith("https://storage.test/firmada");
    expect(mocks.openObjectUrlInWindow.mock.calls[0][0]).toBe("blob:copia");
  });
});
