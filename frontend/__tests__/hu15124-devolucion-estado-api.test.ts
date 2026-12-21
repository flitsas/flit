/**
 * Épica #15118 / HU #15124 — «Pedir devolver estado» va por la superficie del organismo
 * (`/admin/ot/client-procedures/...`), sin `X-Tenant-Id`.
 */
import { beforeEach, describe, expect, it, vi } from "vitest";
import { pedirDevolucionEstado } from "@/lib/api/admin-ot";
import { apiFetch } from "@/lib/api/client";

vi.mock("@/lib/api/client", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/lib/api/client")>()),
  apiFetch: vi.fn(),
}));

describe("pedirDevolucionEstado", () => {
  beforeEach(() => vi.clearAllMocks());

  it("hace POST al endpoint del organismo con transitOfficeId y sin cabeceras de tenant", async () => {
    await pedirDevolucionEstado("proc-1", "motivo", { transitOfficeId: "ot-1" });

    expect(apiFetch).toHaveBeenCalledWith(
      "/api/v1/admin/ot/client-procedures/proc-1/devolucion-estado",
      { method: "POST", body: { observaciones: "motivo" }, query: { transitOfficeId: "ot-1" } },
    );
  });

  it("sin organismo en el scope no envía query", async () => {
    await pedirDevolucionEstado("proc-1", "motivo");

    expect(apiFetch).toHaveBeenCalledWith(
      "/api/v1/admin/ot/client-procedures/proc-1/devolucion-estado",
      { method: "POST", body: { observaciones: "motivo" }, query: undefined },
    );
  });
});
