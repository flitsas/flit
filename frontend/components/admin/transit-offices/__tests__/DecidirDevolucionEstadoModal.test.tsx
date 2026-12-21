/**
 * Épica #15118 / HU #15125 — errores de la decisión de devolución de estado, incluida la consulta
 * RUNT que se hace al aprobar.
 */
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { DecidirDevolucionEstadoModal } from "../DecidirDevolucionEstadoModal";
import { decidirDevolucionEstado, fetchDevolucionEstadoDetalle } from "@/lib/api/admin-ot";
import { ApiError } from "@/lib/api/types";
import type { OtClientProcedure } from "@/lib/api/types-ot";

vi.mock("@/lib/api/admin-ot", () => ({
  decidirDevolucionEstado: vi.fn(),
  fetchDevolucionEstadoDetalle: vi.fn(),
}));

const PROCEDURE: OtClientProcedure = {
  id: "proc-1",
  clientTenantId: "tenant-1",
  clientTenantName: "Flota Andina S.A.S.",
  procedureTypeId: "traspaso-type",
  procedureTypeName: "Traspaso",
  referenceNumber: "RAD-2026-001",
  status: "aprobado",
  createdAt: "2026-11-01T10:00:00Z",
};

const GENERICO = "No se pudo registrar la decisión. Inténtalo de nuevo.";
const APROBAR = { name: /Aprobar devolución/i };
const RECHAZAR = { name: /Rechazar devolución/i };

function problem(status: number, title: string, detail: string) {
  return new ApiError(status, detail, { status, title, detail });
}

async function aprobar() {
  const user = userEvent.setup();
  const onSuccess = vi.fn();
  render(
    <DecidirDevolucionEstadoModal
      open
      procedure={PROCEDURE}
      onClose={vi.fn()}
      onSuccess={onSuccess}
    />,
  );
  await user.type(await screen.findByLabelText("Observaciones"), "Revisado");
  await user.click(screen.getByRole("button", APROBAR));
  return { user, onSuccess };
}

describe("DecidirDevolucionEstadoModal — errores de la decisión", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchDevolucionEstadoDetalle).mockResolvedValue({
      status: "pendiente",
      observaciones: "Error de digitación",
    });
  });

  it("409 runt_ya_confirmado_en_decision: muestra el motivo, retira «Aprobar» y deja rechazar", async () => {
    const detail = "El trámite ya está confirmado en el RUNT.";
    vi.mocked(decidirDevolucionEstado).mockRejectedValueOnce(
      problem(409, "runt_ya_confirmado_en_decision", detail),
    );
    const { user, onSuccess } = await aprobar();

    expect(await screen.findByText(detail)).toBeInTheDocument();
    expect(screen.queryByRole("button", APROBAR)).not.toBeInTheDocument();

    vi.mocked(decidirDevolucionEstado).mockResolvedValueOnce({ status: "rechazada" } as never);
    await user.click(screen.getByRole("button", RECHAZAR));
    expect(onSuccess).toHaveBeenCalledWith("rechazar", null);
  });

  it("503 consulta_runt_fallida_en_decision: muestra el motivo y permite reintentar", async () => {
    const detail = "No pudimos consultar el RUNT. Inténtalo de nuevo.";
    vi.mocked(decidirDevolucionEstado).mockRejectedValueOnce(
      problem(503, "consulta_runt_fallida_en_decision", detail),
    );
    const { user, onSuccess } = await aprobar();

    expect(await screen.findByText(detail)).toBeInTheDocument();
    vi.mocked(decidirDevolucionEstado).mockResolvedValueOnce({ status: "aprobada" } as never);
    await user.click(screen.getByRole("button", APROBAR));
    expect(onSuccess).toHaveBeenCalledWith("aprobar", null);
  });

  it.each([404, 409, 422])("%i de negocio: muestra el motivo del servidor", async (status) => {
    const detail = `Motivo de negocio ${status}`;
    vi.mocked(decidirDevolucionEstado).mockRejectedValue(problem(status, "otro_error", detail));
    await aprobar();

    expect(await screen.findByText(detail)).toBeInTheDocument();
    expect(screen.getByRole("button", APROBAR)).toBeEnabled();
  });

  it.each([
    ["400", problem(400, "Bad Request", "Falta header X-Tenant-Id.")],
    ["500", problem(500, "Server Error", "stack")],
    ["fallo de red", new TypeError("Failed to fetch")],
  ])("%s: muestra el mensaje genérico", async (_caso, error) => {
    vi.mocked(decidirDevolucionEstado).mockRejectedValue(error);
    await aprobar();

    expect(await screen.findByText(GENERICO)).toBeInTheDocument();
  });
});
