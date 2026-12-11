// HU #15010 (Feature #15008, Épica #14676) — Plataforma → Carga masiva (OCR). Un test por criterio de aceptación.
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { ApiError } from "@/lib/api/types";
import type { CargaDocumentosOcrSettings } from "@/lib/api/admin-carga-documentos-ocr";
import { canManageCargaDocumentosOcr, type JwtPayload } from "@/lib/auth/jwt";
import { canAccess, moduleRequirement } from "@/lib/nav/module-access";
import { CargaDocumentosOcrPanel } from "../CargaDocumentosOcrPanel";

const getFn = vi.fn();
const putFn = vi.fn();

vi.mock("@/lib/api/admin-carga-documentos-ocr", async () => {
  const actual = await vi.importActual<typeof import("@/lib/api/admin-carga-documentos-ocr")>(
    "@/lib/api/admin-carga-documentos-ocr",
  );
  return {
    ...actual,
    getCargaDocumentosOcr: (...a: unknown[]) => getFn(...a),
    putCargaDocumentosOcr: (...a: unknown[]) => putFn(...a),
  };
});

const base = (): CargaDocumentosOcrSettings => ({
  habilitado: true,
  maxZipMb: 200,
  motivo: null,
  actualizadoPorNombre: null,
  actualizadoEn: null,
});

function renderPanel() {
  return render(
    <ToastProvider>
      <CargaDocumentosOcrPanel />
    </ToastProvider>,
  );
}

beforeEach(() => {
  getFn.mockReset();
  putFn.mockReset();
  getFn.mockResolvedValue(base());
});

describe("CargaDocumentosOcrPanel (HU #15010)", () => {
  it("cargando muestra el cargador y error permite reintentar", async () => {
    getFn.mockReturnValueOnce(new Promise(() => undefined));
    const { unmount } = renderPanel();
    expect(screen.getByTestId("carga-ocr-loading")).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Cargando configuración…" })).toBeInTheDocument();
    unmount();

    getFn.mockRejectedValueOnce(new Error("Sin conexión"));
    renderPanel();
    expect(await screen.findByText("No se pudo cargar la configuración")).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByRole("switch", { name: "Lectura OCR en la carga masiva" })).toBeInTheDocument();
  });

  it("AC1/AC2 ubicación y ayuda: encendido por defecto con su texto y 200 MB", async () => {
    renderPanel();
    const sw = await screen.findByRole("switch", { name: "Lectura OCR en la carga masiva" });
    expect(sw).toHaveAttribute("aria-checked", "true");
    expect(screen.getByTestId("carga-ocr-ayuda")).toHaveTextContent(
      /cada archivo se valida y se extraen sus datos.*No cambia el OCR dentro del trámite/,
    );
    expect(screen.getByTestId("carga-ocr-zip-valor")).toHaveTextContent("200 MB");
    expect(screen.getByText("Tamaño máximo del zip")).toBeInTheDocument();
    expect(screen.getByTestId("carga-ocr-auditoria")).toHaveTextContent("Sin cambios registrados");
  });

  it("AC3 apagar pide motivo obligatorio, guarda, confirma y actualiza el texto", async () => {
    const user = userEvent.setup();
    putFn.mockResolvedValue({
      ...base(),
      habilitado: false,
      motivo: "Proveedor caído",
      actualizadoPorNombre: "Ana",
      actualizadoEn: "2026-12-11T10:00:00Z",
    });
    renderPanel();
    await user.click(await screen.findByRole("switch", { name: "Lectura OCR en la carga masiva" }));
    const dialog = await screen.findByRole("dialog");
    expect(dialog).toBeInTheDocument();
    const guardar = screen.getByRole("button", { name: "Guardar" });
    expect(guardar).toBeDisabled();
    await user.type(screen.getByLabelText(/Motivo/), "  Proveedor caído  ");
    await user.click(guardar);
    await waitFor(() =>
      expect(putFn).toHaveBeenCalledWith({ habilitado: false, motivo: "Proveedor caído" }),
    );
    expect(await screen.findByText("Lectura OCR apagada")).toBeInTheDocument();
    expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "false");
    expect(screen.getByTestId("carga-ocr-ayuda")).toHaveTextContent(/se cargan sin OCR y el tipo sale del nombre o del selector/);
    expect(screen.getByTestId("carga-ocr-auditoria")).toHaveTextContent("Proveedor caído");
  });

  it("AC4 límite de zip: fuera de rango muestra mensaje y no llama al servidor; dentro de rango guarda", async () => {
    const user = userEvent.setup();
    putFn.mockResolvedValue({ ...base(), maxZipMb: 500 });
    renderPanel();
    await user.click(await screen.findByRole("button", { name: "Cambiar el tamaño máximo del zip" }));
    const zip = await screen.findByLabelText("Tamaño máximo (MB)");
    await user.clear(zip);
    await user.type(zip, "5");
    await user.type(screen.getByLabelText(/Motivo/), "Archivos grandes");
    await user.click(screen.getByRole("button", { name: "Guardar" }));
    expect(screen.getByText("Escribe un número entero entre 20 y 1024 MB.")).toBeInTheDocument();
    expect(putFn).not.toHaveBeenCalled();
    await user.clear(zip);
    await user.type(zip, "500");
    await user.click(screen.getByRole("button", { name: "Guardar" }));
    await waitFor(() => expect(putFn).toHaveBeenCalledWith({ maxZipMb: 500, motivo: "Archivos grandes" }));
    expect(await screen.findByText("Tamaño máximo del zip: 500 MB")).toBeInTheDocument();
    expect(screen.getByTestId("carga-ocr-zip-valor")).toHaveTextContent("500 MB");
  });

  it("AC5 error al guardar: el interruptor conserva su valor y el modal muestra el motivo del fallo", async () => {
    const user = userEvent.setup();
    putFn.mockRejectedValue(new ApiError(400, "Bad", { errors: { maxZipMb: ["El tamaño debe estar entre 20 y 1024 MB."] } }));
    renderPanel();
    await user.click(await screen.findByRole("switch", { name: "Lectura OCR en la carga masiva" }));
    await user.type(await screen.findByLabelText(/Motivo/), "Prueba");
    await user.click(screen.getByRole("button", { name: "Guardar" }));
    expect(await screen.findByText("El tamaño debe estar entre 20 y 1024 MB.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Cancelar" }));
    expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "true");
  });

  it("AC6 otros perfiles: solo SuperAdmin o el permiso acceden; la ruta exige el permiso", () => {
    const claims = (p: Partial<JwtPayload>) => p as JwtPayload;
    expect(canManageCargaDocumentosOcr(null)).toBe(false);
    expect(canManageCargaDocumentosOcr(claims({ permissions: ["runt_contingency.manage"] }))).toBe(false);
    expect(canManageCargaDocumentosOcr(claims({ permissions: ["carga_documentos_ocr.manage"] }))).toBe(true);
    const req = moduleRequirement("admin-carga-documentos-ocr");
    expect(req?.permissionsAny).toEqual(["carga_documentos_ocr.manage"]);
    expect(canAccess).toBeTypeOf("function");
  });

  it("AC7 accesibilidad: el switch tiene etiqueta, descripción y área táctil de 44 px", async () => {
    renderPanel();
    const sw = await screen.findByRole("switch", { name: "Lectura OCR en la carga masiva" });
    expect(sw).toHaveAttribute("aria-describedby");
    expect(sw.className).toContain("min-h-11");
    expect(sw.tagName).toBe("BUTTON");
  });
});
