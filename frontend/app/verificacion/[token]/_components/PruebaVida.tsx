"use client";

import { useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { GHOST_BTN } from "@/lib/captura-manual/styles";
import { useLiveCamera } from "@/lib/captura-manual/useLiveCamera";
import {
  CONFIG_VIDA,
  INSTRUCCION_GIRO,
  type ConfigVida,
  evaluarMuestra,
  iniciarGiro,
  type EstimadorGiro,
  type Giro,
  type MotorVida,
} from "@/lib/captura-manual/pruebaVida";
import { RESULTADO_VERIFICADA, noVerificada, type ResultadoFoto } from "@/lib/captura-manual/validacionFotos";

/** Cada cuánto se mide el giro (ms): unos 10 fotogramas por segundo bastan y cuidan la batería. */
const PERIODO_MUESTREO_MS = 100;

const GIROS: readonly Giro[] = ["derecha", "izquierda"];

export interface ResultadoVida {
  resultado: ResultadoFoto;
  derecha?: Blob;
  izquierda?: Blob;
}

/**
 * Sub-pantalla «Prueba de vida» del paso Rostro (Épica #14777): sin botón; la persona gira la cabeza a la derecha y
 * luego a la izquierda y se toma un fotograma en cada giro. El giro se mide en el dispositivo (ver pruebaVida.ts).
 * Si el motor no carga, o no se detecta el giro tras `maxIntentos` intentos, la persona continúa y la prueba queda
 * «no verificada» para el Super Admin (mismo criterio informativo que las demás fotos).
 */
export function PruebaVida({
  motor,
  onTerminar,
  config = CONFIG_VIDA,
}: {
  motor: MotorVida;
  onTerminar: (r: ResultadoVida) => void;
  config?: ConfigVida;
}) {
  const [estimador, setEstimador] = useState<EstimadorGiro | null>(null);
  const [giro, setGiro] = useState(0);
  const [intento, setIntento] = useState(0);
  const [fallos, setFallos] = useState(0);
  const [aviso, setAviso] = useState("");
  const [agotada, setAgotada] = useState(false);
  const fotos = useRef<{ derecha?: Blob; izquierda?: Blob }>({});
  const terminada = useRef(false);
  const fallosRef = useRef(0); // el bucle lo lee al vencer el tiempo sin reiniciarse por él
  // `onTerminar` cambia en cada render del padre: se lee desde una referencia para no reiniciar los efectos.
  const onTerminarRef = useRef(onTerminar);
  useEffect(() => {
    onTerminarRef.current = onTerminar;
  });

  const { videoRef, status, capture, actualFacing } = useLiveCamera({ facing: "user", enabled: true });
  const listo = status === "ready";

  const terminar = (r: ResultadoVida) => {
    if (terminada.current) return;
    terminada.current = true;
    onTerminarRef.current(r);
  };

  // Carga del detector. Si falla, la prueba se omite como «sin soporte».
  useEffect(() => {
    let cancelado = false;
    let cargado: EstimadorGiro | null = null;
    motor
      .cargar()
      .then((e) => {
        if (cancelado) return e.cerrar();
        cargado = e;
        setEstimador(e);
      })
      .catch(() => {
        if (!cancelado) terminar({ resultado: noVerificada("sin_soporte") });
      });
    return () => {
      cancelado = true;
      cargado?.cerrar();
    };
  }, [motor]);

  // Sin cámara utilizable no hay prueba posible (la cámara ya se había abierto en la foto del rostro).
  const sinCamara = status === "denied" || status === "no-camera" || status === "unsupported" || status === "error";
  useEffect(() => {
    if (sinCamara) terminar({ resultado: noVerificada("sin_soporte") });
  }, [sinCamara]);

  const objetivo = GIROS[Math.min(giro, GIROS.length - 1)];

  // Bucle de muestreo del giro actual. Se reinicia con cada giro nuevo y con cada intento.
  useEffect(() => {
    if (!listo || !estimador || agotada) return;
    let estado = iniciarGiro(objetivo, Date.now());
    let ocupado = false;
    let cancelado = false;

    const id = setInterval(() => {
      const video = videoRef.current;
      if (ocupado || cancelado || !video) return;
      let yaw: number | null = null;
      try {
        yaw = estimador.estimar(video, Date.now());
      } catch {
        yaw = null; // un fotograma que falla cuenta como «sin rostro»
      }
      const ev = evaluarMuestra(estado, yaw, Date.now(), config);
      estado = ev.estado;

      if (ev.tipo === "capturar") {
        ocupado = true;
        void capture().then((blob) => {
          if (cancelado) return;
          if (!blob) {
            ocupado = false;
            estado = { ...estado, estables: 0 };
            return;
          }
          if (objetivo === "derecha") {
            fotos.current.derecha = blob;
            setAviso("Foto del giro a la derecha tomada.");
            setGiro(1);
          } else {
            fotos.current.izquierda = blob;
            terminar({ resultado: RESULTADO_VERIFICADA, ...fotos.current });
          }
        });
      } else if (ev.tipo === "tiempo_agotado") {
        ocupado = true;
        const total = ++fallosRef.current;
        setFallos(total);
        if (total >= config.maxIntentos) {
          setAgotada(true);
          setAviso("No pudimos ver el giro de tu cabeza.");
        } else {
          setAviso("No alcanzamos a ver el giro. Inténtalo de nuevo.");
          setIntento((n) => n + 1);
        }
      }
    }, PERIODO_MUESTREO_MS);

    return () => {
      cancelado = true;
      clearInterval(id);
    };
  }, [listo, estimador, agotada, objetivo, intento, config, capture, videoRef]);

  const mirrored = actualFacing !== "environment";
  const cargando = !listo || !estimador;

  return (
    <section aria-labelledby="paso-vida-titulo" className="mt-6 flex flex-col gap-5">
      <div>
        <h1 id="paso-vida-titulo" className="text-2xl font-bold text-flit-primary">
          Prueba de vida
        </h1>
        <p className="mt-2 text-base text-muted-foreground">
          Para confirmar que eres tú en este momento, gira la cabeza cuando se te indique. Tomamos una foto en cada giro.
        </p>
      </div>

      <div className="relative aspect-square overflow-hidden rounded-[14px] bg-slate-900">
        <video
          ref={videoRef}
          playsInline
          muted
          aria-label="Vista en vivo de la cámara"
          data-mirrored={mirrored ? "true" : "false"}
          className={`size-full object-cover ${mirrored ? "-scale-x-100" : ""}`}
        />
        {cargando ? (
          <div role="status" className="absolute inset-0 flex flex-col items-center justify-center gap-3 bg-slate-900 p-6 text-center text-white">
            <Icono nombre="girador" className="size-8 motion-safe:animate-spin" />
            <p className="text-base">Preparando la prueba de vida…</p>
          </div>
        ) : (
          <div aria-hidden="true" className="pointer-events-none absolute inset-0 flex items-center justify-center">
            <div className="h-[78%] w-[58%] rounded-[50%] border-[3px] border-white" />
          </div>
        )}
      </div>

      {/* La instrucción se anuncia a lectores de pantalla cada vez que cambia. */}
      <p role="status" aria-live="polite" data-testid="instruccion-giro" className="flex items-center justify-center gap-2 text-center text-base font-bold text-flit-primary">
        {!agotada && !cargando ? (
          <Icono
            nombre={objetivo === "derecha" ? "derecha" : "izquierda"}
            className="size-5 shrink-0 text-flit-brand motion-safe:animate-pulse"
          />
        ) : null}
        <span>{agotada ? "No pudimos ver el giro de tu cabeza." : cargando ? "" : INSTRUCCION_GIRO[objetivo]}</span>
      </p>
      <p role="status" aria-live="polite" className="sr-only">
        {aviso}
      </p>
      {!agotada && !cargando ? (
        <p className="text-center text-sm text-muted-foreground">
          Giro {giro + 1} de {GIROS.length}
          {fallos > 0 ? ` · intento ${fallos + 1} de ${config.maxIntentos}` : ""}
        </p>
      ) : null}
      {aviso && !agotada && fallos > 0 ? (
        <p aria-hidden="true" className="text-center text-sm text-muted-foreground">
          {aviso}
        </p>
      ) : null}

      {agotada ? (
        <div className="flex flex-col gap-3">
          <p className="text-center text-sm text-muted-foreground">
            Puedes continuar: tu verificación seguirá y quedará marcada para revisión.
          </p>
          <button
            type="button"
            onClick={() => terminar({ resultado: noVerificada("giro_no_detectado"), ...fotos.current })}
            className={`min-h-12 w-full rounded-xl px-4 ${GHOST_BTN} focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand`}
          >
            Continuar
          </button>
        </div>
      ) : null}
    </section>
  );
}
