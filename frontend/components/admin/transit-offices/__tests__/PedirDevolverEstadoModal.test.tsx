/**
 * Épica #15118 / HU #15124 — mensajes de error del envío de «Pedir devolver estado».
 * El texto del RUNT solo aparece cuando la consulta RUNT falló.
 */
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { PedirDevolverEstadoModal } from "../PedirDevolverEstadoModal";
import { pedirDevolucionEstado } from "@/lib/api/admin-ot";
import { ApiError, ApiValidationError } from "@/lib/api/types";
import type { OtClientProcedure } from "@/lib/api/types-ot";

vi.mock("@/lib/api/admin-ot", () => ({ pedirDevolucionEstado: vi.fn() }));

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

const RUNT = "No pudimos consultar el RUNT. Inténtalo de nuevo.";
const GENERICO = "No pudimos enviar la solicitud. Inténtalo de nuevo.";

function problem(status: number, title: string, detail: string) {
  return new ApiError(status, detail, { status, title, detail });
}

async function enviar() {
  const user = userEvent.setup();
  const onSuccess = vi.fn();
  render(
    <PedirDevolverEstadoModal
      open
      procedure={PROCEDURE}
      scope={{ transitOfficeId: "ot-1" }}
      onClose={vi.fn()}
      onSuccess={onSuccess}
    />,
  );
  await user.type(screen.getByLabelText("Observaciones"), "  Error de digitación  ");
  await user.click(screen.getByRole("button", { name: /Enviar solicitud/i }));
  return { onSuccess };
}

describe("PedirDevolverEstadoModal — envío", () => {
  beforeEach(() => vi.clearAllMocks());

  it("envía las observaciones recortadas con el scope, sin tenant", async () => {
    vi.mocked(pedirDevolucionEstado).mockResolvedValue({
      status: "pendiente",
      gestorNombre: "Juan García",
    });
    const { onSuccess } = await enviar();

    expect(pedirDevolucionEstado).toHaveBeenCalledWith("proc-1", "Error de digitación", {
      transitOfficeId: "ot-1",
    });
    expect(onSuccess).toHaveBeenCalledWith("Juan García");
  });

  it("503 de la consulta RUNT: muestra el mensaje del RUNT y permite reintentar", async () => {
    vi.mocked(pedirDevolucionEstado).mockRejectedValue(
      problem(503, "consulta_runt_fallida_en_envio", "Fallo RUNT"),
    );
    await enviar();

    expect(await screen.findByText(RUNT)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Enviar solicitud/i })).toBeEnabled();
  });

  it.each([
    [409, "solicitud_devolucion_existente", "Este trámite ya tiene una solicitud de devolución."],
    [422, "estado_no_permitido_devolucion", "La devolución solo aplica a Aprobado o Asignado."],
  ])("%i %s: muestra el motivo del servidor", async (status, title, detail) => {
    vi.mocked(pedirDevolucionEstado).mockRejectedValue(problem(status, title, detail));
    await enviar();

    expect(await screen.findByText(detail)).toBeInTheDocument();
    expect(screen.queryByText(RUNT)).not.toBeInTheDocument();
  });

  it.each([
    ["400", problem(400, "Bad Request", "Falta header X-Tenant-Id.")],
    ["404", problem(404, "Not Found", "Trámite no encontrado.")],
    ["503 ajeno al RUNT", problem(503, "Service Unavailable", "upstream")],
    ["422 sin detail", new ApiValidationError([], 422)],
    ["fallo de red", new TypeError("Failed to fetch")],
  ])("%s: muestra el mensaje genérico", async (_caso, error) => {
    vi.mocked(pedirDevolucionEstado).mockRejectedValue(error);
    await enviar();

    expect(await screen.findByText(GENERICO)).toBeInTheDocument();
    expect(screen.queryByText(RUNT)).not.toBeInTheDocument();
  });

  it("409 runt_ya_confirmado_en_envio: bloquea y retira el botón de envío", async () => {
    vi.mocked(pedirDevolucionEstado).mockRejectedValue(
      problem(409, "runt_ya_confirmado_en_envio", "Ya registrado"),
    );
    await enviar();

    expect(
      await screen.findByText(
        "Este trámite ya está confirmado en el RUNT. El estado no se puede cambiar.",
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Enviar solicitud/i })).not.toBeInTheDocument();
  });
});
