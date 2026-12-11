import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import type { InstanceSummary } from "@/lib/api/types/procedure-runtime";
import { TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";
import {
  DEFAULT_TRAMITES_VISIBLE_COLUMNS,
  TRAMITES_COLUMN_KEYS,
  tramitesExportFields,
} from "@/lib/tramites/tramites-table-columns";

// Épica #14914 — columna opcional «Motivo del rechazo» del listado del gestor (paridad con el OT, HU #14946).

const mocks = vi.hoisted(() => ({
  listInstances: vi.fn(),
  searchInstances: vi.fn(),
  searchEstadoCounts: vi.fn(),
  listFilterFields: vi.fn(),
  listInstanceEstadoCounts: vi.fn().mockResolvedValue({}),
  getConsultationConfig: vi.fn(),
  getInstance: vi.fn(),
  getStatusHistory: vi.fn().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 }),
}));
const prefs = vi.hoisted(() => ({ get: vi.fn(), put: vi.fn() }));

vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: "tenant-dev",
  DEV_USER_ID: "user-dev",
}));
vi.mock("@/lib/api/ui-preferences", () => ({
  uiPreferencesClient: { get: prefs.get, put: prefs.put },
}));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramitesTable } from "@/components/operacion/TramitesTable";
import { ToastProvider } from "@/components/admin/Toast";

const TENANT = "11111111-1111-1111-1111-111111111111";

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: "none", typ: "JWT" })).toString("base64url");
  const body = Buffer.from(JSON.stringify(payload)).toString("base64url");
  return `${header}.${body}.`;
}

function fila(num: string, extra: Partial<InstanceSummary>): InstanceSummary {
  return {
    id: `inst-${num}`,
    referenceNumber: `TR-${num}`,
    modalidad: "MATRICULAS",
    estado: "preparado",
    origin: "dashboard",
    isPaused: false,
    placa: `P${num}`,
    vin: `VIN-${num}`,
    vehiculoMarca: "Marca",
    vehiculoLinea: "Linea",
    compradorNombre: `Comprador ${num}`,
    compradorDocumento: `100${num}`,
    vendedorNombre: null,
    vendedorDocumento: null,
    organismoTransito: null,
    pasoActual: 6,
    totalPasos: 6,
    createdAt: "2026-06-18T00:00:00Z",
    draftFinalizedAt: null,
    identityValidationStatus: null,
    signaturePending: false,
    canSubmit: false,
    prioritario: false,
    tenantId: TENANT,
    companiaNombre: null,
    subsanacionActiva: false,
    subsanacionCount: 0,
    ultimoRechazoMotivo: null,
    updatedAt: null,
    gestorNombre: null,
    fuente: "dashboard",
    firmaVendedorEstado: "pendiente",
    firmaCompradorEstado: "pendiente",
    consolidadoAttachmentId: null,
    ...extra,
  } satisfies InstanceSummary;
}

const montar = () =>
  render(
    <ToastProvider>
      <TramitesTable />
    </ToastProvider>,
  );

const MOTIVO = "Falta el certificado de tradición y la cédula del comprador por ambos lados.";
const cabecera = () => screen.queryByRole("columnheader", { name: /Motivo del rechazo/ });

const conColumna = () =>
  prefs.get.mockResolvedValue({
    scope: "tramites.columns",
    value: {
      visible: [...DEFAULT_TRAMITES_VISIBLE_COLUMNS, "motivoRechazo"],
      known: TRAMITES_COLUMN_KEYS,
    },
  });

describe("TramitesTable — columna «Motivo del rechazo» (gestor)", { timeout: 30_000 }, () => {
  beforeEach(() => {
    vi.clearAllMocks();
    sessionStorage.clear();
    window.localStorage.setItem(
      TOKEN_STORAGE_KEY,
      makeToken({
        sub: "u1",
        role: "Gestor",
        tenant_id: TENANT,
        permissions: ["tramites.read", "matriculas.read", "traspasos.read", "otros-tramites.read"],
      }),
    );
    mocks.searchInstances.mockImplementation(async (params?: unknown) => {
      const q = params as { modalidad?: string } | undefined;
      const todos: InstanceSummary[] = ((await mocks.listInstances(params)) ?? []).filter(
        (f: InstanceSummary) => !q?.modalidad || f.modalidad === q.modalidad,
      );
      return { items: todos, total: todos.length };
    });
    mocks.searchEstadoCounts.mockResolvedValue({});
    mocks.listFilterFields.mockResolvedValue([]);
    mocks.getConsultationConfig.mockResolvedValue({
      vehiclePlate: "kyverum_runt",
      onlyOwnVehicles: false,
      blockProcedureFamily: { matriculas: false, traspaso: false, otros: false },
    });
    prefs.put.mockResolvedValue({ scope: "tramites.columns", value: {} });
    mocks.listInstances.mockResolvedValue([
      fila("0001", { estado: "rechazado", ultimoRechazoMotivo: MOTIVO }),
      fila("0002", { estado: "rechazado", ultimoRechazoMotivo: null }),
      fila("0003", { estado: "aprobado", ultimoRechazoMotivo: "Motivo histórico ya subsanado" }),
    ]);
  });

  afterEach(() => {
    window.localStorage.removeItem(TOKEN_STORAGE_KEY);
  });

  it("apagada por defecto: sin cabecera, y el selector «Columnas» la ofrece sin marcar", async () => {
    prefs.get.mockResolvedValue({ scope: "tramites.columns", value: {} });
    montar();
    await screen.findByText("P0001");
    expect(cabecera()).not.toBeInTheDocument();
    expect(DEFAULT_TRAMITES_VISIBLE_COLUMNS).not.toContain("motivoRechazo");
    await userEvent.click(screen.getByRole("button", { name: /Columnas/ }));
    expect(await screen.findByRole("checkbox", { name: /Motivo del rechazo/ })).not.toBeChecked();
  });

  it("activada: texto completo si está rechazado, «Sin motivo registrado» sin texto y «—» en otro estado", async () => {
    conColumna();
    montar();
    await screen.findByText("P0001");
    expect(
      await screen.findByRole("columnheader", { name: /Motivo del rechazo/ }),
    ).toBeInTheDocument();
    const motivo = screen.getByTestId("tramite-motivo-rechazo");
    expect(motivo).toHaveTextContent(MOTIVO);
    expect(motivo.className).toContain("whitespace-normal");
    expect(motivo.className).not.toContain("truncate");
    expect(screen.getByTestId("tramite-motivo-rechazo-vacio")).toHaveTextContent(
      "Sin motivo registrado",
    );
    // El motivo histórico de un trámite que ya no está rechazado no se pinta.
    expect(screen.queryByText("Motivo histórico ya subsanado")).not.toBeInTheDocument();
  });

  it("la exportación la incluye solo con la columna visible, vacía si no está rechazado", () => {
    const f = (keys: string[]) => tramitesExportFields(keys).find((c) => c.id === "motivoRechazo");
    expect(f(["radicado"])).toBeUndefined();
    const campo = f(["radicado", "motivoRechazo"])!;
    expect(campo.label).toBe("Motivo del rechazo");
    expect(campo.value(fila("1", { estado: "rechazado", ultimoRechazoMotivo: MOTIVO }))).toBe(
      MOTIVO,
    );
    expect(campo.value(fila("2", { estado: "rechazado", ultimoRechazoMotivo: null }))).toBe("");
    expect(campo.value(fila("3", { estado: "aprobado", ultimoRechazoMotivo: "x" }))).toBe("");
  });
});
