import { describe, expect, it } from "vitest";
import { avisoPrevaleceOrganismo, explicarFirmaOrganismo } from "@/lib/plataforma/mandatario-organismo";

// Uso de ejemplo: avisoPrevaleceOrganismo("Sabaneta", true)
describe("avisoPrevaleceOrganismo", () => {
  it("dice que prevalece el del organismo cuando FLIT no firma allí", () => {
    expect(avisoPrevaleceOrganismo("Sabaneta")).toContain("Prevalece el del organismo");
  });

  it("con el Mandatario de FLIT firmando no afirma que prevalece el del organismo", () => {
    const aviso = avisoPrevaleceOrganismo("Sabaneta", true);
    expect(aviso).not.toContain("Prevalece");
    expect(aviso).toContain("Allí firma el Mandatario de FLIT.");
    expect(aviso).toContain("no puede configurar otro");
  });
});

describe("explicarFirmaOrganismo", () => {
  const base = { reason: null, status: "resolved" as const, signerName: "Prueba Baul OT", isFlit: false };

  it("dice la causa y quién firma", () => {
    expect(explicarFirmaOrganismo({ ...base, reason: "baul_sin_firma_vigente" })).toBe(
      "No firma porque su firma guardada no está vigente. En este organismo firma Prueba Baul OT.",
    );
  });

  it("nombra al Mandatario de FLIT cuando es quien firma", () => {
    expect(explicarFirmaOrganismo({ ...base, isFlit: true, signerName: "Ana Alba" })).toContain(
      "Mandatario de FLIT, Ana Alba",
    );
  });

  it("avisa cuando no hay quién firme", () => {
    expect(explicarFirmaOrganismo({ ...base, status: "none", signerName: null, reason: "mandatario_inactivo" })).toBe(
      "No firma porque está inactivo. Hoy no hay quién firme en este organismo.",
    );
  });
});
