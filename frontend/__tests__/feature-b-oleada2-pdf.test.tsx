// Feature B, Oleada 2 — «Descargar PDF» en auditorías de admin e historiales de versiones. API simulada; se renderizan
// los componentes reales.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

const m = vi.hoisted(() => ({
  fetchAdminAuditLog: vi.fn(),
  descargarAuditoriaUsuarioPdf: vi.fn(),
  fetchAuditLog: vi.fn(),
  descargarAuditLogPdf: vi.fn(),
  listPermissionAudit: vi.fn(),
  descargarPermissionAuditPdf: vi.fn(),
  fetchVersionesPn: vi.fn(),
  descargarVersionesPnPdf: vi.fn(),
  guardarBlob: vi.fn(),
}));
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: m.guardarBlob }));
vi.mock("@/lib/api/audit", () => ({ fetchAdminAuditLog: m.fetchAdminAuditLog, descargarAuditoriaUsuarioPdf: m.descargarAuditoriaUsuarioPdf }));
vi.mock("@/lib/api/admin-companies", () => ({ fetchAuditLog: m.fetchAuditLog, descargarAuditLogPdf: m.descargarAuditLogPdf }));
vi.mock("@/lib/api/permission-overrides", async (orig) => ({
  ...(await orig<typeof import("@/lib/api/permission-overrides")>()),
  listPermissionAudit: m.listPermissionAudit,
  descargarPermissionAuditPdf: m.descargarPermissionAuditPdf,
}));
vi.mock("@/lib/api/admin-pn-contenido", async (orig) => ({
  ...(await orig<typeof import("@/lib/api/admin-pn-contenido")>()),
  fetchVersionesPn: m.fetchVersionesPn,
  descargarVersionesPnPdf: m.descargarVersionesPnPdf,
}));

import { UserAuditHistoryDrawer } from "@/components/atom/modules/users/UserAuditHistoryDrawer";
import { AuditLogPanel } from "@/components/admin/companies/panels/AuditLogPanel";
import { PermissionAuditView } from "@/components/shared/permissions/PermissionAuditView";
import { TarifaHistorialModal } from "@/components/admin/plataforma/persona-natural/TarifaHistorialModal";
import { VersionesModal } from "@/components/admin/plataforma/persona-natural/contenido/VersionesModal";
import { CELDA_BOTON_PDF_AL_LADO_CLS } from "@/components/atom/BotonDescargarPdf";
import type { TarifasApi } from "@/components/admin/plataforma/persona-natural/tarifas-api";
import type { GrupoTarifa, TarifaPn } from "@/lib/api/admin-pn-tarifas";

const pdf = (filename: string) => ({ blob: new Blob(["%PDF"]), filename });
const boton = () => screen.queryByRole("button", { name: /descargar pdf/i });
const enCelda = (b: HTMLElement) => b.closest(`[class="${CELDA_BOTON_PDF_AL_LADO_CLS}"]`);

beforeEach(() => vi.clearAllMocks());
afterEach(() => cleanup());

describe("Auditoría de un usuario", () => {
  const evento = { id: "a-1", entityName: "user", module: "users", operation: "update", result: "success", changedBy: "x", changedAt: "2026-07-02T15:04:00Z" };

  it("con la lista cargada ofrece el botón (pie, celda reservada) y pide el PDF de ese usuario", async () => {
    m.fetchAdminAuditLog.mockResolvedValue({ data: [evento], total: 1 });
    m.descargarAuditoriaUsuarioPdf.mockResolvedValue(pdf("auditoria-usuario-u1.pdf"));
    render(<UserAuditHistoryDrawer userId="u1" userLabel="Ana" onClose={vi.fn()} />);
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(enCelda(b)).not.toBeNull();
    await userEvent.click(b);
    expect(await screen.findByText("Descarga iniciada: auditoria-usuario-u1.pdf")).toBeInTheDocument();
    expect(m.descargarAuditoriaUsuarioPdf).toHaveBeenCalledWith("u1");
  });

  it("sin botón mientras carga o si falló; el detail del servidor sale tal cual", async () => {
    m.fetchAdminAuditLog.mockReturnValueOnce(new Promise(() => {}));
    render(<UserAuditHistoryDrawer userId="u1" userLabel="Ana" onClose={vi.fn()} />);
    expect(boton()).toBeNull();
    cleanup();
    m.fetchAdminAuditLog.mockRejectedValueOnce(new Error("x"));
    render(<UserAuditHistoryDrawer userId="u1" userLabel="Ana" onClose={vi.fn()} />);
    await screen.findByText(/No se pudo cargar el historial/);
    expect(boton()).toBeNull();
    cleanup();
    m.fetchAdminAuditLog.mockResolvedValue({ data: [], total: 0 });
    m.descargarAuditoriaUsuarioPdf.mockRejectedValue(new Error("No puedes descargar la auditoría de este usuario: está fuera de tu alcance."));
    render(<UserAuditHistoryDrawer userId="u1" userLabel="Ana" onClose={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("está fuera de tu alcance");
  });
});

describe("Historial de configuración de una compañía", () => {
  const PAGINA = { data: [{ entityName: "x", fieldName: "generate_improntas", oldValue: "false", newValue: "true", changedBy: "a", changedAt: "2026-03-01T09:00:00Z" }], totalCount: 1, page: 1, pageSize: 10 };

  it("el botón va en la barra de filtros y manda la compañía (y la cabeza de red) con los filtros de servidor", async () => {
    m.fetchAuditLog.mockResolvedValue(PAGINA);
    m.descargarAuditLogPdf.mockResolvedValue(pdf("auditoria-compania-t1.pdf"));
    render(<AuditLogPanel tenantId="t1" networkHeadId="h9" />);
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(within(screen.getByRole("search", { name: /filtros del historial/i })).getByRole("button", { name: /descargar pdf/i })).toBe(b);
    expect(enCelda(b)).not.toBeNull();
    await userEvent.click(b);
    expect(await screen.findByText("Descarga iniciada: auditoria-compania-t1.pdf")).toBeInTheDocument();
    expect(m.descargarAuditLogPdf).toHaveBeenCalledWith("t1", "h9", {});
  });

  it("sin botón si la primera carga falla", async () => {
    m.fetchAuditLog.mockRejectedValue(new Error("x"));
    render(<AuditLogPanel tenantId="t1" />);
    await screen.findByText(/No se pudo cargar el historial de auditoría/);
    expect(boton()).toBeNull();
  });
});

describe("Auditoría de permisos", () => {
  const registro = { id: "a1", tenantId: "t1", tenantName: "Uno", actorUserId: "u2", actorName: "Beto", actorEmail: "b@x.co", targetUserId: "u1", targetName: "Ana", targetEmail: "a@x.co", productCode: "tramites", moduleCode: "tramites", permissionSlug: "tramites.create", action: "GRANT", outcome: "OK", reasonCode: null, valueBefore: null, valueAfter: "allow", batchId: null, createdAt: "2026-10-19T19:05:00Z" };

  it("la celda está montada desde el principio; el botón sale con los datos y manda los filtros activos", async () => {
    let soltar: () => void = () => {};
    m.listPermissionAudit.mockReturnValueOnce(new Promise((r) => (soltar = () => r({ items: [registro], total: 1, page: 1, pageSize: 10 }))));
    m.descargarPermissionAuditPdf.mockResolvedValue(pdf("auditoria-permisos-u1.pdf"));
    render(<PermissionAuditView mode="superadmin" users={[]} initialUserId="u1" />);
    expect(screen.getByTestId("permission-audit-pdf")).toBeInTheDocument();
    expect(boton()).toBeNull();
    soltar();
    await userEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: auditoria-permisos-u1.pdf")).toBeInTheDocument();
    expect(m.descargarPermissionAuditPdf).toHaveBeenCalledWith({ userId: "u1", tenantId: undefined, actorId: undefined });
  });

  it("en modo admin no manda la compañía", async () => {
    m.listPermissionAudit.mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 10 });
    m.descargarPermissionAuditPdf.mockResolvedValue(pdf("auditoria-permisos.pdf"));
    render(<PermissionAuditView mode="admin" users={[]} />);
    await userEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    await screen.findByText(/Descarga iniciada/);
    expect(m.descargarPermissionAuditPdf).toHaveBeenCalledWith({ userId: undefined, tenantId: undefined, actorId: undefined });
  });
});

describe("Historial de una tarifa (PN y OT con la misma API inyectada)", () => {
  const grupo = { clave: "g", tipoTramiteId: null, tipoTramiteNombre: "Traspaso", organismoId: null, organismoNombre: "Medellín", vigenteDesde: "2026-01-01", estado: "vigente", porConcepto: { DERECHOS_TRANSITO: { id: "tar-1" } } } as unknown as GrupoTarifa;
  const api = (over: Partial<TarifasApi> = {}): TarifasApi => ({
    listar: vi.fn(), registrar: vi.fn(), catalogos: vi.fn(),
    historial: vi.fn().mockResolvedValue([{ id: "tar-1" } as unknown as TarifaPn]),
    historialPdf: vi.fn().mockResolvedValue(pdf("historial-tarifa-tar-1.pdf")),
    ...over,
  });

  it("pide el PDF del cargo elegido por la API inyectada (así el OT conserva su organismo)", async () => {
    const a = api();
    render(<TarifaHistorialModal grupo={grupo} api={a} onClose={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: historial-tarifa-tar-1.pdf")).toBeInTheDocument();
    expect(a.historialPdf).toHaveBeenCalledWith("tar-1");
  });

  it("sin `historialPdf` en la API no hay botón ni pie", async () => {
    render(<TarifaHistorialModal grupo={grupo} api={api({ historialPdf: undefined })} onClose={vi.fn()} />);
    await screen.findByRole("dialog");
    await new Promise((r) => setTimeout(r, 30));
    expect(boton()).toBeNull();
  });
});

describe("Publicaciones anteriores del contenido PN", () => {
  it("con la lista cargada ofrece el botón; si falla, no", async () => {
    m.fetchVersionesPn.mockResolvedValueOnce([{ version: 1, publicadoEn: "2026-01-01T00:00:00Z", preguntas: 3, banners: 1 }]);
    m.descargarVersionesPnPdf.mockResolvedValue(pdf("versiones-contenido-pn.pdf"));
    render(<VersionesModal onClose={vi.fn()} />);
    await userEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByText("Descarga iniciada: versiones-contenido-pn.pdf")).toBeInTheDocument();
    cleanup();
    m.fetchVersionesPn.mockRejectedValueOnce(new Error("x"));
    render(<VersionesModal onClose={vi.fn()} />);
    await screen.findByText(/No se pudieron cargar las publicaciones/);
    expect(boton()).toBeNull();
  });
});
