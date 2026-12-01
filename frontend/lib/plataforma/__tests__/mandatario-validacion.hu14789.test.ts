// HU #14789 (Feature #14787) — vencimiento de la identidad del mandatario en las listas.
import { describe, expect, it } from "vitest";
import { ApiError } from "@/lib/api/types";
import {
  mensajeErrorReenvio,
  presentarValidacion,
  puedeReenviarValidacion,
} from "../mandatario-validacion";

const base = {
  signerModel: "natural" as const,
  signatureMethod: "biometria" as const,
  signatureVaultId: null,
  isActive: true,
  puedeEditar: true,
};

describe("HU #14789 — presentarValidacion", () => {
  it("AC1: valid con identityValidUntil → Aprobada (success) y «Válida hasta DD/MM/AAAA»", () => {
    const v = presentarValidacion("valid", "2026-12-31T23:59:59-05:00");
    expect(v.texto).toBe("Aprobada");
    expect(v.tone).toBe("success");
    expect(v.detalle).toBe("Válida hasta 31/12/2026");
  });

  it("AC2: valid sin identityValidUntil (vigencia fija) conserva el texto de hoy", () => {
    const v = presentarValidacion("valid", null);
    expect(v.texto).toBe("Aprobada");
    expect(v.detalle).toBe("La persona validó su identidad.");
  });

  it("AC3: identity_expired → «Identidad vencida» (warning) con «Venció el …»", () => {
    const v = presentarValidacion("identity_expired", "2026-11-15T23:59:59-05:00");
    expect(v.texto).toBe("Identidad vencida");
    expect(v.tone).toBe("warning");
    expect(v.detalle).toBe(
      "Venció el 15/11/2026. Amplía el rango de vigencia para que vuelva a contar.",
    );
  });

  it("AC4: expired sigue siendo «Enlace vencido» con su texto actual", () => {
    const v = presentarValidacion("expired", "2026-11-15T23:59:59-05:00");
    expect(v.texto).toBe("Enlace vencido");
    expect(v.detalle).toBe("El enlace venció sin completarse. Reenvía la validación.");
  });

  it("AC6: «Reenviar validación» no aparece con valid ni identity_expired, sí con expired", () => {
    expect(puedeReenviarValidacion({ ...base, identityStatus: "valid" })).toBe(false);
    expect(puedeReenviarValidacion({ ...base, identityStatus: "identity_expired" })).toBe(false);
    expect(puedeReenviarValidacion({ ...base, identityStatus: "expired" })).toBe(true);
  });

  it("AC6: 409 identidad_ya_aprobada muestra su mensaje; el otro 409 conserva el suyo", () => {
    const ya = new ApiError(409, "x", { code: "identidad_ya_aprobada" });
    expect(mensajeErrorReenvio(ya)).toBe(
      "La identidad ya está aprobada. Para que vuelva a contar, amplía el rango de vigencia del mandatario.",
    );
    expect(mensajeErrorReenvio(new ApiError(409, "x", { code: "otro" }))).toBe(
      "Este mandatario no requiere validación de identidad.",
    );
  });
});
