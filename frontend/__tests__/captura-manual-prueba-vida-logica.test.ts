// Épica #14777: lógica pura de la prueba de vida (giro de la cabeza a partir de los keypoints de BlazeFace).
import { describe, expect, it } from "vitest";
import {
  CONFIG_VIDA,
  cumpleGiro,
  estimarYawImagen,
  evaluarMuestra,
  iniciarGiro,
  yawPersona,
  type Punto,
} from "@/lib/captura-manual/pruebaVida";

/** Keypoints de BlazeFace: ojo A, ojo B, nariz, boca, oreja A, oreja B. Ojos separados 0,2; punto medio en x = 0,5. */
function kp(narizX: number, ojoA = 0.4, ojoB = 0.6): Punto[] {
  return [
    { x: ojoA, y: 0.4 },
    { x: ojoB, y: 0.4 },
    { x: narizX, y: 0.55 },
    { x: 0.5, y: 0.7 },
    { x: 0.3, y: 0.5 },
    { x: 0.7, y: 0.5 },
  ];
}

describe("estimarYawImagen", () => {
  it("nariz centrada → 0; a la derecha de la imagen → positivo; a la izquierda → negativo", () => {
    expect(estimarYawImagen(kp(0.5))).toBeCloseTo(0);
    expect(estimarYawImagen(kp(0.57))).toBeCloseTo(0.35); // 0,07 / 0,2
    expect(estimarYawImagen(kp(0.43))).toBeCloseTo(-0.35);
  });

  it("se normaliza por la distancia entre ojos (un rostro más lejano da el mismo giro)", () => {
    const cerca = estimarYawImagen(kp(0.57, 0.4, 0.6));
    const lejos = estimarYawImagen(kp(0.535, 0.45, 0.55)); // mitad de distancia, mitad de desplazamiento
    expect(lejos).toBeCloseTo(cerca as number);
  });

  it("devuelve null sin keypoints suficientes o con los ojos superpuestos", () => {
    expect(estimarYawImagen(undefined)).toBeNull();
    expect(estimarYawImagen([])).toBeNull();
    expect(estimarYawImagen(kp(0.5).slice(0, 2))).toBeNull();
    expect(estimarYawImagen(kp(0.5, 0.5, 0.5))).toBeNull();
  });
});

describe("yawPersona (espejo)", () => {
  it("el fotograma crudo invierte el signo: la derecha de la persona queda a la izquierda de la imagen", () => {
    expect(yawPersona(-0.5)).toBeCloseTo(0.5);
    expect(yawPersona(0.5)).toBeCloseTo(-0.5);
  });

  it("si el fotograma ya viene espejado no se invierte", () => {
    expect(yawPersona(0.5, true)).toBeCloseTo(0.5);
    expect(yawPersona(-0.5, true)).toBeCloseTo(-0.5);
  });

  it("de punta a punta: la persona gira a SU derecha → la nariz va a la izquierda de la imagen cruda → «derecha»", () => {
    const yaw = yawPersona(estimarYawImagen(kp(0.42)) as number);
    expect(cumpleGiro(yaw, "derecha")).toBe(true);
    expect(cumpleGiro(yaw, "izquierda")).toBe(false);
  });
});

describe("cumpleGiro (umbral)", () => {
  it("el umbral por defecto es ~0,35 y es configurable", () => {
    expect(CONFIG_VIDA.umbral).toBeCloseTo(0.35);
    expect(cumpleGiro(0.34, "derecha")).toBe(false);
    expect(cumpleGiro(0.35, "derecha")).toBe(true);
    expect(cumpleGiro(-0.35, "izquierda")).toBe(true);
    expect(cumpleGiro(-0.2, "izquierda")).toBe(false);
    expect(cumpleGiro(0.2, "derecha", 0.15)).toBe(true);
  });

  it("un giro hacia el lado contrario no cuenta", () => {
    expect(cumpleGiro(-0.8, "derecha")).toBe(false);
    expect(cumpleGiro(0.8, "izquierda")).toBe(false);
  });
});

describe("evaluarMuestra (estabilidad y tiempo)", () => {
  const t0 = 1_000;

  it("captura solo tras N fotogramas consecutivos por encima del umbral", () => {
    let e = iniciarGiro("derecha", t0);
    for (let i = 1; i < CONFIG_VIDA.framesEstables; i++) {
      const r = evaluarMuestra(e, 0.6, t0 + i * 100);
      expect(r.tipo).toBe("esperando");
      e = r.estado;
    }
    expect(evaluarMuestra(e, 0.6, t0 + 500).tipo).toBe("capturar");
  });

  it("un fotograma que no cumple (o sin rostro) reinicia la cuenta", () => {
    let e = iniciarGiro("izquierda", t0);
    e = evaluarMuestra(e, -0.6, t0 + 100).estado;
    e = evaluarMuestra(e, -0.6, t0 + 200).estado;
    expect(e.estables).toBe(2);
    e = evaluarMuestra(e, 0, t0 + 300).estado;
    expect(e.estables).toBe(0);
    e = evaluarMuestra(e, -0.6, t0 + 400).estado;
    e = evaluarMuestra(e, null, t0 + 500).estado;
    expect(e.estables).toBe(0);
  });

  it("espejo: derecha e izquierda no se confunden", () => {
    expect(evaluarMuestra({ ...iniciarGiro("derecha", t0), estables: 2 }, -0.9, t0 + 100).tipo).toBe("esperando");
    expect(evaluarMuestra({ ...iniciarGiro("izquierda", t0), estables: 2 }, -0.9, t0 + 100).tipo).toBe("capturar");
  });

  it("agota el tiempo si no hay giro estable dentro del límite", () => {
    const e = iniciarGiro("derecha", t0);
    expect(evaluarMuestra(e, 0, t0 + CONFIG_VIDA.tiempoLimiteMs - 1).tipo).toBe("esperando");
    expect(evaluarMuestra(e, 0, t0 + CONFIG_VIDA.tiempoLimiteMs).tipo).toBe("tiempo_agotado");
  });

  it("si completa la estabilidad justo en el último instante gana la captura", () => {
    const e = { ...iniciarGiro("derecha", t0), estables: CONFIG_VIDA.framesEstables - 1 };
    expect(evaluarMuestra(e, 0.9, t0 + CONFIG_VIDA.tiempoLimiteMs).tipo).toBe("capturar");
  });

  it("respeta una configuración distinta", () => {
    const cfg = { umbral: 0.2, framesEstables: 1, tiempoLimiteMs: 50, maxIntentos: 1 };
    expect(evaluarMuestra(iniciarGiro("derecha", 0), 0.25, 10, cfg).tipo).toBe("capturar");
    expect(evaluarMuestra(iniciarGiro("derecha", 0), 0.1, 60, cfg).tipo).toBe("tiempo_agotado");
  });
});
