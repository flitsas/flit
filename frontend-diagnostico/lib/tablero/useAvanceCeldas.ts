"use client";

// Sondeo del contador de consultas del tablero (HU #14806, F#14800). Lee GET /diagnosticos/{id}/avance de inmediato:
// mientras el lote está en vivo (EN_PROCESO) vuelve a leer cada 3 s; con el lote CREADO (celdas null) sigue leyendo a ritmo
// de reposo (30 s) para enterarse de que arrancó; con el lote terminado hace esa única lectura y se detiene. Con la pestaña
// oculta el sondeo se pausa y, al volver, lee de inmediato. Un fallo aislado se reintenta a los 3 s; tras
// FALLOS_ANTES_DE_DETENER fallos seguidos marca `errorLectura`, conserva el último conteo y se detiene hasta `reintentar()`.
// Mismos ritmos y tolerancia que useGrillaIncremental. El `estimado` (contrato: solo con ?estimado=true) se pide en la primera
// lectura —y otra vez solo si esa falló—; después se conserva el último recibido y los sondeos no lo piden.
import { useCallback, useEffect, useRef, useState } from "react";
import { obtenerAvance, type AvanceCeldas } from "@/lib/tablero/api";
import { FALLOS_ANTES_DE_DETENER, INTERVALO_REPOSO_MS, INTERVALO_SONDEO_MS } from "@/lib/tablero/useGrillaIncremental";

export interface EstadoAvance {
  /** Última lectura buena (null antes de la primera). */
  avance: AvanceCeldas | null;
  /** El sondeo falló de forma repetida: el último conteo sigue a la vista y el sondeo se detiene. */
  errorLectura: boolean;
  /** Vuelve a leer de inmediato y retoma el sondeo (tras un error de lectura o un cambio de estado del lote). */
  reintentar: () => void;
}

interface Opciones {
  /** Sin permiso de ver diagnósticos no se consulta. */
  habilitado?: boolean;
}

const oculta = () => typeof document !== "undefined" && document.visibilityState === "hidden";

export function useAvanceCeldas(id: string, { habilitado = true }: Opciones = {}): EstadoAvance {
  const [avance, setAvance] = useState<AvanceCeldas | null>(null);
  const [errorLectura, setErrorLectura] = useState(false);
  const [ciclo, setCiclo] = useState(0);
  // Lote del que ya hubo una lectura buena con ?estimado=true; y el último estimado recibido de ese lote.
  const estimadoDe = useRef<{ id: string; estimado: AvanceCeldas["estimado"] } | null>(null);

  useEffect(() => {
    if (!habilitado) return;
    let vivo = true;
    let temporizador: ReturnType<typeof setTimeout> | undefined;
    let siguiente: number | null = null;
    let enVuelo = false;
    let fallos = 0;
    const controller = new AbortController();

    function programar(ms: number) {
      siguiente = ms;
      if (oculta()) return;
      temporizador = setTimeout(() => {
        siguiente = null;
        void leer();
      }, ms);
    }

    async function leer() {
      enVuelo = true;
      try {
        const pedirEstimado = estimadoDe.current?.id !== id;
        const respuesta = await obtenerAvance(id, { estimado: pedirEstimado, signal: controller.signal });
        if (!vivo) return;
        fallos = 0;
        if (pedirEstimado || respuesta.estimado !== undefined) estimadoDe.current = { id, estimado: respuesta.estimado };
        const estimado = estimadoDe.current?.estimado;
        const leido = estimado === undefined ? respuesta : { ...respuesta, estimado };
        setAvance(leido);
        setErrorLectura(false);
        if (leido.terminado) return;
        programar(leido.en_vivo ? INTERVALO_SONDEO_MS : INTERVALO_REPOSO_MS);
      } catch {
        if (!vivo || controller.signal.aborted) return;
        fallos += 1;
        if (fallos < FALLOS_ANTES_DE_DETENER) {
          programar(INTERVALO_SONDEO_MS);
          return;
        }
        setErrorLectura(true);
      } finally {
        enVuelo = false;
      }
    }

    function alCambiarVisibilidad() {
      if (oculta()) {
        clearTimeout(temporizador);
        return;
      }
      if (siguiente == null || enVuelo) return;
      clearTimeout(temporizador);
      siguiente = null;
      void leer();
    }
    document.addEventListener("visibilitychange", alCambiarVisibilidad);
    void leer();

    return () => {
      vivo = false;
      controller.abort();
      clearTimeout(temporizador);
      document.removeEventListener("visibilitychange", alCambiarVisibilidad);
    };
  }, [id, habilitado, ciclo]);

  const reintentar = useCallback(() => setCiclo((c) => c + 1), []);

  return { avance, errorLectura, reintentar };
}
