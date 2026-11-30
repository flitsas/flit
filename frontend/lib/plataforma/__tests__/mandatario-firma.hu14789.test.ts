// HU #14789 (Feature #14787) — consumidores del estado `identity_expired` (identidad aprobada vencida por el fin del rango).
// Uso de ejemplo: tipoDeFirmaMandatario({ signatureMethod: "biometria", identityStatus: "identity_expired" }) → "identidad_vencida"
import { describe, expect, it } from "vitest";
import {
  etiquetaTipoFirma,
  motivoSinFirma,
  tipoDeFirmaMandatario,
} from "@/lib/plataforma/mandatario-firma";
import { perfilInicial } from "@/lib/plataforma/mandatario-modelo";
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";

describe("HU #14789 — identidad vencida en el medio de firma", () => {
  it("con validación de identidad y vencida por rango se presenta como «Identidad vencida», no como pendiente", () => {
    const tipo = tipoDeFirmaMandatario({ signatureMethod: "biometria", identityStatus: "identity_expired" });
    expect(tipo).toBe("identidad_vencida");
    expect(etiquetaTipoFirma(tipo)).toBe("Identidad vencida");
  });

  it("un legado sin forma de firma ni baúl con identidad vencida tampoco queda «sin medio»", () => {
    expect(tipoDeFirmaMandatario({ signatureMethod: null, identityStatus: "identity_expired" })).toBe("identidad_vencida");
  });

  it("el motivo sin firma pide ampliar el rango, no validar de nuevo", () => {
    expect(motivoSinFirma({ signatureMethod: "biometria", identityStatus: "identity_expired" })).toBe(
      "Su identidad venció con el rango de vigencia. Amplía el rango para que vuelva a contar.",
    );
  });

  it("si la vigencia ya terminó, prima el motivo de vigencia", () => {
    expect(
      motivoSinFirma({
        signatureMethod: "biometria",
        identityStatus: "identity_expired",
        signatureInvalidReason: "mandatario_fuera_de_vigencia",
      }),
    ).toBe("Su vigencia terminó.");
  });

  it("los demás estados no cambian", () => {
    expect(tipoDeFirmaMandatario({ signatureMethod: "biometria", identityStatus: "valid" })).toBe("identidad");
    expect(tipoDeFirmaMandatario({ signatureMethod: "biometria", identityStatus: "none" })).toBe("identidad_sin_validar");
  });

  it("al editar un legado sin forma con identidad vencida, el formulario precarga «validación de identidad»", () => {
    const legado = {
      signerModel: "natural",
      signatureMethod: null,
      signatureVaultId: null,
      identityStatus: "identity_expired",
      validityKind: "range",
      validFrom: "2026-01-01",
      validTo: "2026-11-01",
    } as unknown as MandateSigner;
    expect(perfilInicial(legado).method).toBe("biometria");
  });
});
