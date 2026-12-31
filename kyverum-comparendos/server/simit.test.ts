import { createHash } from "node:crypto";
import { describe, expect, it } from "vitest";
import { estadoDe, evidencia, solve } from "./simit";

describe("consulta SIMIT", () => {
  it("la solución de la prueba de trabajo es un primo cuyo SHA-256 empieza por 0000", () => {
    const solution = solve("c2de57b3bebe6b9224f8e723ed63cf29", 1794490089);
    const hash = createHash("sha256").update(JSON.stringify(solution)).digest("hex");
    expect(hash.startsWith("0000")).toBe(true);
    expect(Object.keys(solution)).toEqual(["question", "time", "nonce"]);
    for (let d = 2; d * d <= solution.nonce; d += 1) expect(solution.nonce % d).not.toBe(0);
  });

  it("clasifica por la cartera: cobro coactivo, acuerdo de pago o pendiente", () => {
    expect(estadoDe({ idEstadoCartera: null })).toBe("vigente");
    expect(estadoDe({ idEstadoCartera: 1 })).toBe("vigente");
    expect(estadoDe({ idEstadoCartera: 12 })).toBe("en_cobro");
    expect(estadoDe({ idEstadoCartera: 1, nroCoactivo: "C-123" })).toBe("en_cobro");
    for (const id of [2, 14, 19]) expect(estadoDe({ idEstadoCartera: id })).toBe("acuerdo_pago");
  });

  it("la evidencia guardada no incluye el nombre ni el documento de nadie", () => {
    const saved = evidencia({ numeroComparendo: "1", valorPagar: 10, infractor: "PERSONA", numeroDocumento: "123" } as never);
    expect(saved).toMatchObject({ numeroComparendo: "1", valorPagar: 10 });
    expect(JSON.stringify(saved)).not.toMatch(/PERSONA|123"/);
  });
});

import { cruzar } from "./datosAbiertos";

describe("verificación de pago con datos abiertos", () => {
  const multas = [
    { placa: "AAA111", fecha_multa: "07/12/2025", valor_multa: "603939", pagado_si_no: "NO" },
    { placa: "AAA111", fecha_multa: "17/05/2024", valor_multa: "572520", pagado_si_no: "SI" },
    { placa: "BBB222", fecha_multa: "01/01/2025", valor_multa: "100", pagado_si_no: "SI" },
    { placa: "BBB222", fecha_multa: "01/01/2025", valor_multa: "100", pagado_si_no: "NO" },
  ];
  it("cruza por placa y día de la infracción en hora de Bogotá", () => {
    expect(cruzar(multas, "AAA111", new Date("2025-12-07T23:30:00-05:00"))).toEqual({ pagado: "NO", valor: 603939 });
    expect(cruzar(multas, "AAA111", new Date("2024-05-17T08:00:00-05:00"))).toEqual({ pagado: "SI", valor: 572520 });
  });
  it("no decide cuando no hay multa ese día o cuando las de ese día se contradicen", () => {
    expect(cruzar(multas, "AAA111", new Date("2025-12-08T08:00:00-05:00"))).toBeNull();
    expect(cruzar(multas, "CCC333", new Date("2025-12-07T08:00:00-05:00"))).toBeNull();
    expect(cruzar(multas, "BBB222", new Date("2025-01-01T08:00:00-05:00"))).toBeNull();
  });
});

import { digitoVerificacion } from "./simit";

describe("NIT", () => {
  it("calcula el dígito de verificación", () => {
    expect(digitoVerificacion("890903938")).toBe(8);
    expect(digitoVerificacion("811011779")).toBe(8);
    expect(digitoVerificacion("901698038")).toBe(3);
  });
});
