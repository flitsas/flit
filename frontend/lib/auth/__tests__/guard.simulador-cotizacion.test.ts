// HU #15311 AC2 — /admin/plataforma/simulador-cotizacion es exclusivo de Super Admin (catch-all /admin).
import { describe, expect, it } from "vitest";
import { evaluateAdminAccess } from "../guard";

const ACCESO_DENEGADO = /^\/\?acceso=denegado/;

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: "none", typ: "JWT" })).toString("base64url");
  const body = Buffer.from(JSON.stringify(payload)).toString("base64url");
  return `${header}.${body}.`;
}

const PATH = "/admin/plataforma/simulador-cotizacion";

describe("evaluateAdminAccess — /admin/plataforma/simulador-cotizacion (HU #15311)", () => {
  it("el Super Admin entra", () => {
    expect(evaluateAdminAccess(makeToken({ sub: "u1", role: "SuperAdmin" }), PATH).allowed).toBe(true);
  });

  it("quien solo consulta trámites no entra y va a acceso denegado", () => {
    const decision = evaluateAdminAccess(
      makeToken({ sub: "u1", role: "Gestor", permissions: ["tramites.read"] }),
      PATH,
    );
    expect(decision.allowed).toBe(false);
    expect(decision.redirectTo).toMatch(ACCESO_DENEGADO);
  });

  it("el Admin de Compañía no entra", () => {
    const decision = evaluateAdminAccess(makeToken({ sub: "u1", role: "AdminCompany" }), PATH);
    expect(decision.allowed).toBe(false);
    expect(decision.redirectTo).toMatch(ACCESO_DENEGADO);
  });
});
