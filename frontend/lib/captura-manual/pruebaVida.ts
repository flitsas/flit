// Prueba de vida de la captura manual (Épica #14777): la persona gira la cabeza a la derecha y luego a la izquierda y
// el dispositivo toma una foto en cada giro. TODO corre en el dispositivo (MediaPipe BlazeFace, el mismo detector de
// Feature #14307); nada se envía a la red salvo las dos fotos con el envío final.
// Este archivo es lógica PURA (sin DOM ni librerías) para poder probarla: el estimador real vive en `motorLocal.ts`.
// El resultado es INFORMATIVO, igual que el de las demás fotos: no es un control de seguridad ni biometría.

/** Punto normalizado (0..1) de un keypoint de BlazeFace. */
export interface Punto {
  x: number;
  y: number;
}

export type Giro = "derecha" | "izquierda";

/** Orden de los keypoints de BlazeFace: ojo derecho, ojo izquierdo, punta de la nariz, boca, oreja der., oreja izq. */
export const KEYPOINT = { ojoA: 0, ojoB: 1, nariz: 2 } as const;

export const CONFIG_VIDA = {
  /** Giro mínimo (desplazamiento de la nariz sobre la distancia entre ojos) para dar el giro por hecho. */
  umbral: 0.35,
  /** Fotogramas CONSECUTIVOS por encima del umbral antes de capturar (evita un falso positivo de un solo cuadro). */
  framesEstables: 3,
  /** Tiempo máximo de cada intento. */
  tiempoLimiteMs: 8000,
  /** Intentos fallidos tras los cuales la persona puede continuar sin la prueba. */
  maxIntentos: 3,
} as const;

export type ConfigVida = { -readonly [K in keyof typeof CONFIG_VIDA]: number };

/**
 * Giro de la cabeza sobre la imagen: desplazamiento horizontal de la punta de la nariz respecto al punto medio de
 * los ojos, normalizado por la distancia entre ojos. Positivo = la nariz se corre hacia la DERECHA de la imagen.
 * Devuelve null si faltan keypoints o los ojos coinciden (no hay rostro utilizable).
 */
export function estimarYawImagen(keypoints: readonly Punto[] | undefined): number | null {
  if (!keypoints || keypoints.length <= KEYPOINT.nariz) return null;
  const a = keypoints[KEYPOINT.ojoA];
  const b = keypoints[KEYPOINT.ojoB];
  const nariz = keypoints[KEYPOINT.nariz];
  if (!a || !b || !nariz) return null;
  const distancia = Math.abs(a.x - b.x);
  if (!Number.isFinite(distancia) || distancia < 1e-4) return null;
  const yaw = (nariz.x - (a.x + b.x) / 2) / distancia;
  return Number.isFinite(yaw) ? yaw : null;
}

/**
 * Giro desde el punto de vista de la PERSONA: positivo = hacia SU derecha. El detector recibe el fotograma crudo de
 * la cámara (sin el espejo CSS de la vista previa): en él la derecha de la persona queda a la IZQUIERDA de la imagen,
 * así que el signo se invierte. Si el fotograma ya viniera espejado (`espejado: true`, p. ej. una cámara que lo
 * entrega invertido) no se invierte.
 */
export function yawPersona(yawImagen: number, espejado = false): number {
  return espejado ? yawImagen : -yawImagen;
}

export function cumpleGiro(yaw: number, objetivo: Giro, umbral: number = CONFIG_VIDA.umbral): boolean {
  return objetivo === "derecha" ? yaw >= umbral : yaw <= -umbral;
}

export interface EstadoGiro {
  objetivo: Giro;
  /** Fotogramas consecutivos que ya cumplen el giro. */
  estables: number;
  /** Instante (ms) en que empezó este intento. */
  inicioMs: number;
}

export type Evaluacion =
  | { tipo: "esperando"; estado: EstadoGiro }
  | { tipo: "capturar"; estado: EstadoGiro }
  | { tipo: "tiempo_agotado"; estado: EstadoGiro };

export function iniciarGiro(objetivo: Giro, ahoraMs: number): EstadoGiro {
  return { objetivo, estables: 0, inicioMs: ahoraMs };
}

/**
 * Avanza el estado con una muestra. `yaw` = giro de la persona (positivo = su derecha) o null si no hubo rostro en
 * ese fotograma. Un fotograma que no cumple (o sin rostro) reinicia la cuenta de estabilidad. Si se acaba el tiempo
 * sin captura, devuelve `tiempo_agotado` (el llamador decide si abre otro intento).
 */
export function evaluarMuestra(
  estado: EstadoGiro,
  yaw: number | null,
  ahoraMs: number,
  config: ConfigVida = CONFIG_VIDA,
): Evaluacion {
  const cumple = yaw !== null && cumpleGiro(yaw, estado.objetivo, config.umbral);
  const siguiente: EstadoGiro = { ...estado, estables: cumple ? estado.estables + 1 : 0 };
  if (siguiente.estables >= config.framesEstables) return { tipo: "capturar", estado: siguiente };
  if (ahoraMs - estado.inicioMs >= config.tiempoLimiteMs) return { tipo: "tiempo_agotado", estado: siguiente };
  return { tipo: "esperando", estado: siguiente };
}

export const INSTRUCCION_GIRO: Record<Giro, string> = {
  derecha: "Gira la cabeza despacio hacia tu derecha",
  izquierda: "Gira la cabeza despacio hacia tu izquierda",
};

/** Estimador del giro sobre un <video> en vivo: lo provee el motor (real o de prueba). */
export interface EstimadorGiro {
  /** Giro de la PERSONA en este fotograma (positivo = su derecha) o null si no se ve el rostro. */
  estimar(video: HTMLVideoElement, tMs: number): number | null;
  cerrar(): void;
}

/** Capacidad opcional del motor: detectar giros de cabeza. Sin ella (o si falla), la prueba se omite: `sin_soporte`. */
export interface MotorVida {
  disponible(): boolean;
  cargar(): Promise<EstimadorGiro>;
}
