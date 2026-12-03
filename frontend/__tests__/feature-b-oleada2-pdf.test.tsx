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
import { AuditLogPanel, NOTA_FILTROS_RAPIDOS } from "@/components/admin/companies/panels/AuditLogPanel";
import { mensajeDeError } from "@/lib/api/download";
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

  it("el botón va en la fila bajo la barra de filtros (no le quita ancho al buscador) y manda la compañía (y la cabeza de red) con los filtros de servidor", async () => {
    m.fetchAuditLog.mockResolvedValue(PAGINA);
    m.descargarAuditLogPdf.mockResolvedValue(pdf("auditoria-compania-t1.pdf"));
    render(<AuditLogPanel tenantId="t1" networkHeadId="h9" />);
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    const barra = screen.getByRole("search", { name: /filtros del historial/i });
    expect(within(barra).queryByRole("button", { name: /descargar pdf/i })).toBeNull(); // MENOR 8a
    expect(barra.nextElementSibling).toContainElement(b);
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

  it("sin datos no hay fila del botón (MENOR 8k); con los datos sale y manda los filtros activos", async () => {
    let soltar: () => void = () => {};
    m.listPermissionAudit.mockReturnValueOnce(new Promise((r) => (soltar = () => r({ items: [registro], total: 1, page: 1, pageSize: 10 }))));
    m.descargarPermissionAuditPdf.mockResolvedValue(pdf("auditoria-permisos-u1.pdf"));
    render(<PermissionAuditView mode="superadmin" users={[]} initialUserId="u1" />);
    expect(screen.queryByTestId("permission-audit-pdf")).toBeNull();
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

describe("Compañía — aviso de los filtros de la barra (no van al PDF)", () => {
  const PAGINA = { data: [{ entityName: "x", fieldName: "generate_improntas", oldValue: "false", newValue: "true", changedBy: "a", changedAt: "2026-03-01T09:00:00Z" }], totalCount: 1, page: 1, pageSize: 10 };

  it("sale solo con un filtro de la barra activo, en el hueco del aviso, y se va al limpiarlo", async () => {
    m.fetchAuditLog.mockResolvedValue(PAGINA);
    render(<AuditLogPanel tenantId="t1" />);
    const b = await screen.findByRole("button", { name: /descargar pdf/i });
    expect(screen.queryByTestId("nota-pdf")).toBeNull();
    const buscar = screen.getByLabelText(/buscar en el historial/i);
    await userEvent.type(buscar, "impr");
    const nota = await screen.findByTestId("nota-pdf");
    expect(nota).toHaveTextContent(NOTA_FILTROS_RAPIDOS);
    expect(nota.textContent).not.toMatch(/servidor/i);
    expect(enCelda(nota)).toBe(enCelda(b));
    await userEvent.clear(buscar);
    expect(screen.queryByTestId("nota-pdf")).toBeNull();
  });
});

describe("Mensajes de error de los cuerpos propios de cada pantalla", () => {
  it("usa `message` ({code,message}, {error,message}, 422 errors[]) y nunca un código suelto", () => {
    expect(mensajeDeError({ code: "OUT_OF_SCOPE", message: "Ese organismo no es tuyo." })).toBe("Ese organismo no es tuyo.");
    expect(mensajeDeError({ error: "NETWORK_HEAD_MISMATCH", message: "La compañía no es de tu red." })).toBe("La compañía no es de tu red.");
    expect(mensajeDeError({ errors: [{ field: "fechaDesde", message: "La fecha no es válida." }] })).toBe("La fecha no es válida.");
    expect(mensajeDeError({ detail: "No puedes descargar el historial de esta tarifa: está fuera de tu alcance." })).toMatch(/fuera de tu alcance/);
    expect(mensajeDeError({ error: "OUT_OF_SCOPE" })).not.toMatch(/OUT_OF_SCOPE/);
  });
});

describe("mensajeDeError — orden compartido por todas las descargas (downloadFile)", () => {
  it("con `title` genérico en inglés y la frase en `error` (sin detail), muestra la frase", () => {
    expect(mensajeDeError({ title: "Bad Request", error: "El rango de fechas supera los 31 días." })).toBe("El rango de fechas supera los 31 días.");
    expect(mensajeDeError({ title: "Bad Request", error: "INVALID_RANGE" })).toBe("Bad Request");
    expect(mensajeDeError({ detail: "Texto del detail.", error: "Otra frase." })).toBe("Texto del detail.");
  });

  it("descargas existentes (revisión de los 13 llamadores): códigos sueltos ya no se muestran, `message` en español sí; el 401 de sesión vencida no sale en inglés", () => {
    expect(mensajeDeError({ error: "file_missing" })).toBe("No se pudo completar la solicitud. Inténtalo de nuevo.");
    expect(mensajeDeError({ error: "no_documents", message: "El lote no tiene documentos generados para descargar." })).toBe("El lote no tiene documentos generados para descargar.");
    expect(mensajeDeError({ type: "x", title: "descarga_expirada", status: 410, detail: "La descarga expiró.", error: "descarga_expirada" })).toBe("La descarga expiró.");
    expect(mensajeDeError({ code: "PORTAL_REPORTES_RANGO_INVALIDO", message: "El rango de fechas no es válido." })).toBe("El rango de fechas no es válido.");
    expect(mensajeDeError({ error: "Acceso restringido: se requiere rol SuperAdmin" })).toBe("Acceso restringido: se requiere rol SuperAdmin");
    expect(mensajeDeError({ code: "SESSION_EXPIRED", message: "Session expired. Please sign in again." })).toBe("Tu sesión expiró. Vuelve a iniciar sesión.");
  });
});

describe("Compañía — «Limpiar filtros» no encoge el buscador al aparecer (MENOR 8c)", () => {
  it("sin filtros queda montado pero invisible y fuera del teclado; con filtros, visible y usable", async () => {
    m.fetchAuditLog.mockResolvedValue({ data: [{ entityName: "x", fieldName: "generate_improntas", oldValue: "false", newValue: "true", changedBy: "a", changedAt: "2026-03-01T09:00:00Z" }], totalCount: 1, page: 1, pageSize: 10 });
    render(<AuditLogPanel tenantId="t1" />);
    await screen.findByRole("button", { name: /descargar pdf/i });
    expect(screen.queryByRole("button", { name: "Limpiar filtros" })).toBeNull();
    const oculto = screen.getByText("Limpiar filtros").closest("button")!;
    expect(oculto).toHaveAttribute("tabindex", "-1");
    expect(oculto.className).toMatch(/lg:invisible/);
    await userEvent.type(screen.getByLabelText(/buscar en el historial/i), "impr");
    const visible = screen.getByRole("button", { name: "Limpiar filtros" });
    expect(visible.className).not.toMatch(/invisible/);
    await userEvent.click(visible);
    expect(screen.getByLabelText(/buscar en el historial/i)).toHaveValue("");
  });
});

