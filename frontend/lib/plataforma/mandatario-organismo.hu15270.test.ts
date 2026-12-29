import { describe, expect, it } from "vitest";
import { avisoPrevaleceOrganismo } from "@/lib/plataforma/mandatario-organismo";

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
