// HU #14946 — columna «Motivo del rechazo» en la bandeja del OT y bloque en el detalle.
import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { ToastProvider } from "@/components/admin/Toast";
import { ClientProceduresTable } from "../ClientProceduresTable";
import { ClientProcedureDetailModal } from "../ClientProcedureDetailModal";
import type { OtClientProcedure } from "@/lib/api/types-ot";
import {
  DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS,
  OT_PROCEDURES_COLUMNS,
  otSelectableColumns,
} from "@/lib/admin/ot-procedures-columns";
import { otProceduresExportFields } from "@/lib/admin/ot-procedures-export";
import { formatFechaHora } from "@/lib/format/date";

const fetchOtClientProcedure = vi.fn();
vi.mock("@/lib/api/admin-ot", () => ({
  fetchOtClientProcedure: (...a: unknown[]) => fetchOtClientProcedure(...a),
  fetchOtDocuments: vi.fn().mockResolvedValue({ data: [] }),
  fetchOtAttachmentPreviewUrl: vi.fn(),
  generarOtConsolidadoMaestro: vi.fn(),
  descargarOtTrackingPdf: vi.fn(),
}));

const MOTIVO =
  "La licencia de tránsito no corresponde al vehículo: el VIN difiere en los últimos tres dígitos y falta el sello del organismo expedidor.";

function fila(id: string, extra: Partial<OtClientProcedure> = {}): OtClientProcedure {
  return {
    id,
    clientTenantId: "t",
    procedureTypeId: "tp",
    procedureTypeName: "Traspaso",
    referenceNumber: `RAD-${id}`,
    status: "entregado",
    createdAt: "2026-08-01T00:00:00Z",
    ...extra,
  };
}

function pintar(rows: OtClientProcedure[], visibleColumns: string[]) {
  return render(
    <ClientProceduresTable
      rows={rows}
      totalCount={rows.length}
      page={1}
      pageSize={20}
      onPageChange={vi.fn()}
      onPageSizeChange={vi.fn()}
      onApprove={vi.fn()}
      onReject={vi.fn()}
      showApprovalActions={false}
      visibleColumns={visibleColumns}
    />,
  );
}

describe("HU #14946 — catálogo de columnas", () => {
  it("AC1 — «Motivo del rechazo» existe en el catálogo y NO va en el default", () => {
    expect(OT_PROCEDURES_COLUMNS.some((c) => c.key === "motivoRechazo" && c.label === "Motivo del rechazo")).toBe(true);
    expect(DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS).not.toContain("motivoRechazo");
  });

  it("AC1 — se ofrece en «Columnas» en todas las pestañas (con y sin dígito de placa)", () => {
    expect(otSelectableColumns(true).map((c) => c.key)).toContain("motivoRechazo");
    expect(otSelectableColumns(false).map((c) => c.key)).toContain("motivoRechazo");
  });
});

describe("HU #14946 — celda de la bandeja", () => {
  it("AC2 — rechazada con motivo: texto completo en `title` y máximo 2 líneas", () => {
    pintar([fila("1", { status: "rechazado", motivoRechazo: MOTIVO })], ["radicado", "motivoRechazo"]);
    const celda = screen.getByTestId("ot-motivo-rechazo");
    expect(celda).toHaveTextContent(MOTIVO);
    expect(celda.className).toContain("whitespace-normal");
    expect(celda.parentElement?.className).toContain("max-w-[360px]");
    expect(celda.className).toContain("line-clamp-2");
    expect(celda).toHaveAttribute("title", MOTIVO);
  });

  it("AC3 — rechazada sin motivo: «Sin motivo registrado»", () => {
    pintar([fila("2", { status: "rechazado", motivoRechazo: null })], ["radicado", "motivoRechazo"]);
    expect(screen.getByText("Sin motivo registrado")).toBeInTheDocument();
  });

  it("AC4 — no rechazada: «—»", () => {
    pintar([fila("3", { status: "aprobado", motivoRechazo: null })], ["motivoRechazo"]);
    const td = document.querySelector('td[data-label="Motivo del rechazo"]') as HTMLElement;
    expect(td).toHaveTextContent("—");
  });

  it("AC5 — con la columna oculta no se pinta", () => {
    pintar([fila("4", { status: "rechazado", motivoRechazo: MOTIVO })], ["radicado"]);
    expect(screen.queryByText(MOTIVO)).not.toBeInTheDocument();
  });
});

describe("HU #14946 — exportación a Excel", () => {
  const campo = (keys: string[]) => otProceduresExportFields(keys).find((c) => c.id === "motivoRechazo");

  it("AC6 — incluye la columna solo si está visible", () => {
    expect(campo(["radicado"])).toBeUndefined();
    expect(campo(["radicado", "motivoRechazo"])?.label).toBe("Motivo del rechazo");
  });

  it("AC6 — exporta el texto completo; vacío si no está rechazada o no hay motivo", () => {
    const f = campo(["motivoRechazo"])!;
    expect(f.value(fila("1", { status: "rechazado", motivoRechazo: MOTIVO }))).toBe(MOTIVO);
    expect(f.raw(fila("1", { status: "rechazado", motivoRechazo: MOTIVO }))).toBe(MOTIVO);
    expect(f.value(fila("2", { status: "rechazado", motivoRechazo: null }))).toBe("");
    expect(f.value(fila("3", { status: "aprobado", motivoRechazo: "x" }))).toBe("");
  });
});

describe("HU #14946 — detalle del trámite", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  function abrir(p: OtClientProcedure) {
    fetchOtClientProcedure.mockResolvedValue(p);
    return render(
      <ToastProvider>
        <ClientProcedureDetailModal open procedure={p} onClose={vi.fn()} />
      </ToastProvider>,
    );
  }

  it("AC7 — rechazado: bloque con motivo, autor y fecha DD/MM/YYYY HH:mm", async () => {
    const changedAt = "2026-12-09T15:30:00Z";
    abrir(
      fila("5", {
        status: "rechazado",
        motivoRechazo: MOTIVO,
        statusHistory: [
          { fromStatus: "entregado", toStatus: "rechazado", changedAt, reason: MOTIVO, changedByName: "Laura Pérez", changedByCompania: "Tránsito de Sabaneta" },
        ],
      }),
    );
    const bloque = await screen.findByTestId("ot-detalle-motivo-rechazo");
    expect(within(bloque).getByText("Motivo del rechazo")).toBeInTheDocument();
    expect(within(bloque).getByText(MOTIVO)).toBeInTheDocument();
    const meta = within(bloque).getByTestId("ot-detalle-motivo-rechazo-meta");
    expect(meta).toHaveTextContent("Tránsito de Sabaneta");
    expect(meta).toHaveTextContent(formatFechaHora(changedAt));
    expect(meta.textContent).toMatch(/\d{2}\/\d{2}\/\d{4} \d{2}:\d{2}/);
  });

  it("AC7 — rechazado sin motivo: «Sin motivo registrado»", async () => {
    abrir(fila("6", { status: "rechazado", motivoRechazo: null, statusHistory: [] }));
    const bloque = await screen.findByTestId("ot-detalle-motivo-rechazo");
    expect(within(bloque).getByText("Sin motivo registrado")).toBeInTheDocument();
  });

  it("AC8 — un trámite no rechazado no muestra el bloque", async () => {
    abrir(fila("7", { status: "entregado" }));
    await screen.findByRole("dialog");
    expect(screen.queryByTestId("ot-detalle-motivo-rechazo")).not.toBeInTheDocument();
  });
});
