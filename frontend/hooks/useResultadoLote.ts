'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import {
  TEXTO_ERROR_RESULTADO,
  TEXTO_REINTENTO_NO_APLICA,
  TEXTO_REINTENTO_NO_DISPONIBLE,
  TEXTO_REINTENTO_RESULTADO_FALLA,
  TEXTO_RESULTADO_EXPIRADO,
  TEXTO_RESULTADO_NO_DISPONIBLE,
  type ResultadoLote,
} from '@/lib/tramites/carga-documentos/resultado';
import type { EstadoLoteCarga, TipoLote } from '@/lib/tramites/carga-documentos/lote';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

/**
 * Épica #14676 · HU 5.7 — estado de la pantalla «Carga terminada».
 *
 * Mientras el lote se adjunta (`confirmando`) no hay nada que pedir: el avance lo trae el seguimiento global
 * (`GET /lotes/{id}`). Cuando el lote queda `completado` o `completado_parcial` pide `GET /lotes/{id}/resultado`.
 * 409 `lote_expirado` (o 404) → «El resultado ya no está disponible.»; 409 `resultado_no_disponible` → explica y
 * deja volver a pedirlo. «Reintentar» (`POST /reintentar`, solo los fallos técnicos) devuelve el lote a «adjuntando».
 */

export type EstadoResultado = 'esperando' | 'cargando' | 'listo' | 'error' | 'expirado' | 'no_disponible';

export interface UseResultadoLote {
  estado: EstadoResultado;
  datos: ResultadoLote | null;
  error: string | null;
  recargar: () => void;
  reintentando: boolean;
  errorReintento: string | null;
  /** `true` si el servidor aceptó el reintento (el lote vuelve a adjuntarse). */
  reintentarPendientes: () => Promise<boolean>;
}

const TERMINADO: ReadonlySet<EstadoLoteCarga> = new Set<EstadoLoteCarga>(['completado', 'completado_parcial']);

export function useResultadoLote({
  loteId,
  tenantId,
  estadoLote,
  tipo,
}: {
  loteId: string;
  tenantId?: string;
  estadoLote: EstadoLoteCarga;
  /** `licencias_ot`: el resultado y el reintento van por las rutas del lote de licencias del OT. */
  tipo?: TipoLote;
}): UseResultadoLote {
  const terminado = TERMINADO.has(estadoLote);
  const [intento, setIntento] = useState(0);
  const [reintentando, setReintentando] = useState(false);
  const [errorReintento, setErrorReintento] = useState<string | null>(null);
  const vivo = useRef(true);
  // Lo último que respondió el servidor y a qué petición corresponde; si la clave no es la vigente, se está cargando.
  const clave = `${loteId}|${tenantId ?? ''}|${intento}`;
  const [respuesta, setRespuesta] = useState<{
    clave: string;
    estado: 'listo' | 'error' | 'expirado' | 'no_disponible';
    datos: ResultadoLote | null;
    error: string | null;
  } | null>(null);

  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  useEffect(() => {
    if (!terminado) return;
    const ctl = new AbortController();
    obtenerFuenteCargaDocumentos(tipo)
      .obtenerResultado(loteId, ctl.signal, tenantId)
      .then((r) => {
        if (!ctl.signal.aborted) setRespuesta({ clave, estado: 'listo', datos: r, error: null });
      })
      .catch((e: unknown) => {
        if (ctl.signal.aborted) return;
        const err = e instanceof ErrorCargaDocumentos ? e : null;
        if (err?.codigo === 'lote_expirado' || err?.codigo === 'lote_no_encontrado') {
          setRespuesta({ clave, estado: 'expirado', datos: null, error: TEXTO_RESULTADO_EXPIRADO });
        } else if (err?.codigo === 'resultado_no_disponible') {
          setRespuesta({ clave, estado: 'no_disponible', datos: null, error: TEXTO_RESULTADO_NO_DISPONIBLE });
        } else {
          setRespuesta({ clave, estado: 'error', datos: null, error: TEXTO_ERROR_RESULTADO });
        }
      });
    return () => ctl.abort();
  }, [loteId, tenantId, terminado, clave, tipo]);

  const vigente = terminado && respuesta?.clave === clave ? respuesta : null;
  const estado: EstadoResultado = !terminado ? 'esperando' : (vigente?.estado ?? 'cargando');
  const datos = vigente?.datos ?? null;
  const error = vigente?.error ?? null;

  const recargar = useCallback(() => setIntento((n) => n + 1), []);

  const reintentarPendientes = useCallback(async (): Promise<boolean> => {
    setReintentando(true);
    setErrorReintento(null);
    try {
      await obtenerFuenteCargaDocumentos(tipo).reintentarLote(loteId, tenantId);
      setIntento((n) => n + 1); // el resultado anterior ya no vale: al terminar de nuevo se vuelve a pedir
      return true;
    } catch (e) {
      const err = e instanceof ErrorCargaDocumentos ? e : null;
      setErrorReintento(
        err?.codigo === 'lote_expirado'
          ? TEXTO_RESULTADO_EXPIRADO
          : err?.codigo === 'lote_no_reintentable'
            ? TEXTO_REINTENTO_NO_APLICA
            : err && (err.status === 404 || err.status === 405)
              ? TEXTO_REINTENTO_NO_DISPONIBLE
              : TEXTO_REINTENTO_RESULTADO_FALLA,
      );
      return false;
    } finally {
      if (vivo.current) setReintentando(false);
    }
  }, [loteId, tenantId, tipo]);

  return { estado, datos, error, recargar, reintentando, errorReintento, reintentarPendientes };
}
