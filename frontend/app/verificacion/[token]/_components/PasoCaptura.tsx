"use client";

import { useState } from "react";
import { CameraViewer } from "./CameraViewer";
import { PruebaVida, type ResultadoVida } from "./PruebaVida";
import type { CameraFacing } from "@/lib/captura-manual/useLiveCamera";
import type { EstadoFoto } from "@/lib/captura-manual/captures";
import { noVerificada, type MotorFotos, type ResultadoFoto } from "@/lib/captura-manual/validacionFotos";

export interface CapturaConfig {
  title: string;
  instruction: string;
  shape: "oval" | "rect";
  facing: CameraFacing;
  captureLabel: string;
  hint: string;
}

// Rostro, frente y parte de atrás (claves `anverso`/`reverso` en el contrato) replican el flujo real de Kyverum (capturas del PO, 2026-10-06): títulos,
// textos y aviso de encuadre. A diferencia de Kyverum, aquí cada foto se revisa EN EL DISPOSITIVO (Feature
// #14307; ninguna imagen sale a la red): si no pasa se muestra el motivo y se repite; tras 3 intentos fallidos
// de un lado, o si el dispositivo no puede revisar, la persona continúa y la foto queda «no verificada».
const DOC_HINT = "Encuadra el documento completo, sin reflejos ni dedos sobre los datos, y toca Capturar";

export const CAPTURA_CONFIG = {
  rostro: {
    title: "Verificación facial",
    instruction: "Mira de frente, con buena luz, y retira gafas, gorra y otros accesorios.",
    shape: "oval",
    facing: "user",
    captureLabel: "Capturar rostro",
    hint: "Ubica tu rostro dentro del óvalo",
  },
  anverso: {
    title: "Documento — frente",
    instruction: "Muestra el lado de tu documento con tu FOTO. Encuádralo dentro del marco, siguiendo la guía.",
    shape: "rect",
    facing: "environment",
    captureLabel: "Capturar frente",
    hint: DOC_HINT,
  },
  reverso: {
    title: "Documento — parte de atrás",
    instruction: "Dale la vuelta al mismo documento: ahora la parte de atrás, la del código de barras (o QR). Encuádrala dentro del marco.",
    shape: "rect",
    facing: "environment",
    captureLabel: "Capturar parte de atrás",
    hint: DOC_HINT,
  },
} as const satisfies Record<string, CapturaConfig>;

export type CapturaKind = keyof typeof CAPTURA_CONFIG;

/** Pasos 2–4 (HU #13294): visor en vivo + vista previa con «Repetir»/«Confirmar». */
export function PasoCaptura({
  kind,
  blob,
  onCaptured,
  motor,
  sinReverso,
  foto,
  onFallo,
  vidaHecha = false,
}: {
  kind: CapturaKind;
  blob?: Blob;
  /** `vida`: resultado de la prueba de vida; solo lo trae el paso Rostro (Épica #14777). */
  onCaptured: (blob: Blob, resultado?: ResultadoFoto, vida?: ResultadoVida) => void;
  /** Motor de validación en el dispositivo. */
  motor: MotorFotos;
  /** El documento no tiene reverso (p. ej. pasaporte): se valida que sea un documento, no el lado. */
  sinReverso: boolean;
  /** Intentos fallidos y resultado de esta foto, guardados por el Flow. */
  foto?: EstadoFoto;
  onFallo: (fallos: number) => void;
  /** La prueba de vida ya se hizo en esta sesión (al volver al paso con la misma foto no se repite). */
  vidaHecha?: boolean;
}) {
  const cfg: CapturaConfig = CAPTURA_CONFIG[kind];
  // Rostro confirmado a la espera de la prueba de vida (sub-pantalla del mismo paso).
  const [pendiente, setPendiente] = useState<{ blob: Blob; resultado?: ResultadoFoto } | null>(null);

  function alConfirmar(confirmada: Blob, resultado?: ResultadoFoto) {
    if (kind !== "rostro") return onCaptured(confirmada, resultado);
    // Sin soporte del motor para detectar giros, la prueba se omite sin mostrar nada: queda «no verificada».
    if (!motor.vida?.disponible()) return onCaptured(confirmada, resultado, { resultado: noVerificada("sin_soporte") });
    // Volvió a este paso con la misma foto y la prueba ya hecha: no se repite.
    if (vidaHecha && confirmada === blob) return onCaptured(confirmada, resultado);
    setPendiente({ blob: confirmada, resultado });
  }

  if (pendiente && motor.vida) {
    return (
      <PruebaVida
        motor={motor.vida}
        onTerminar={(vida) => onCaptured(pendiente.blob, pendiente.resultado, vida)}
      />
    );
  }

  return (
    <section aria-labelledby={`paso-${kind}-titulo`} className="mt-6 flex flex-col gap-5">
      <div>
        <h1 id={`paso-${kind}-titulo`} className="text-2xl font-bold text-flit-primary">
          {cfg.title}
        </h1>
        <p className="mt-2 text-base text-muted-foreground">{cfg.instruction}</p>
      </div>
      <CameraViewer
        shape={cfg.shape}
        side={kind === "reverso" ? "reverso" : "anverso"}
        facing={cfg.facing}
        captureLabel={cfg.captureLabel}
        hint={cfg.hint}
        initialBlob={blob}
        onContinue={alConfirmar}
        validacion={{
          kind,
          motor,
          sinReverso,
          fallosIniciales: foto?.fallos ?? 0,
          resultadoInicial: foto?.resultado,
          onFallo,
        }}
      />
    </section>
  );
}
