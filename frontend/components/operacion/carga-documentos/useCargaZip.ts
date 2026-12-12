'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { guardarBlob } from '@/lib/guardar-blob';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import {
  mensajeErrorPlantilla,
  mensajeErrorSubidaZip,
  validarZip,
  zipListoDesdeRespuesta,
  type ZipListo,
} from '@/lib/tramites/carga-documentos/zip';

/**
 * Épica #14676 · HU 5.3 — estado de la pestaña «Zip con plantilla». Vive en la ventana (no en la pestaña)
 * para que cambiar de pestaña no pierda el zip ya subido. Al subir se crea el lote (`origen: zip`) una sola
 * vez por ventana y se reutiliza si el usuario reintenta; el análisis (HU 5.4) parte de `ZipListo`.
 */
export type EstadoPlantilla = { estado: 'reposo' } | { estado: 'generando' } | { estado: 'error'; mensaje: string };

export type EstadoZip =
  | { estado: 'vacio' }
  | { estado: 'subiendo'; nombre: string; progreso: number }
  | { estado: 'error'; mensaje: string }
  | { estado: 'listo'; zip: ZipListo };

const nuevaClave = () =>
  typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID()
    : `zip-${Date.now()}-${Math.random().toString(36).slice(2)}`;

export function useCargaZip(ids: readonly string[], tenantId: string | undefined, limiteInicialMb: number) {
  const [plantilla, setPlantilla] = useState<EstadoPlantilla>({ estado: 'reposo' });
  const [zip, setZip] = useState<EstadoZip>({ estado: 'vacio' });
  // Límite real: el del lote cuando llega; mientras, el de la config / contrato (200 MB por defecto).
  const [limiteDelLote, setLimiteDelLote] = useState<number | null>(null);
  const limiteMb = limiteDelLote ?? limiteInicialMb;
  const lote = useRef<{ id?: string; clave: string }>({ clave: nuevaClave() });
  const abortos = useRef(new Set<AbortController>());

  useEffect(() => {
    const activos = abortos.current;
    return () => {
      activos.forEach((c) => c.abort());
    };
  }, []);

  const descargarPlantilla = useCallback(async () => {
    const ctl = new AbortController();
    abortos.current.add(ctl);
    setPlantilla({ estado: 'generando' });
    try {
      const { blob, filename } = await obtenerFuenteCargaDocumentos().descargarPlantilla(
        [...ids],
        ctl.signal,
        tenantId,
      );
      if (ctl.signal.aborted) return;
      guardarBlob(blob, filename);
      setPlantilla({ estado: 'reposo' });
    } catch (e) {
      if (!ctl.signal.aborted) setPlantilla({ estado: 'error', mensaje: mensajeErrorPlantilla(e) });
    } finally {
      abortos.current.delete(ctl);
    }
  }, [ids, tenantId]);

  const subir = useCallback(
    async (file: File) => {
      const invalido = validarZip(file, limiteMb);
      if (invalido) {
        setZip({ estado: 'error', mensaje: invalido });
        return;
      }
      const ctl = new AbortController();
      abortos.current.add(ctl);
      setZip({ estado: 'subiendo', nombre: file.name, progreso: 0 });
      let limiteVigente = limiteMb;
      try {
        const fuente = obtenerFuenteCargaDocumentos();
        if (!lote.current.id) {
          const creado = await fuente.crearLoteZip([...ids], lote.current.clave, tenantId);
          lote.current.id = creado.id;
          if (creado.maxZipMb) {
            limiteVigente = creado.maxZipMb;
            setLimiteDelLote(creado.maxZipMb);
            // El límite real puede ser menor que el del contrato: se revalida antes de subir 200 MB.
            const otro = validarZip(file, creado.maxZipMb);
            if (otro) {
              setZip({ estado: 'error', mensaje: otro });
              return;
            }
          }
        }
        const r = await fuente.subirZip(
          lote.current.id,
          file,
          (p) => {
            if (!ctl.signal.aborted) setZip({ estado: 'subiendo', nombre: file.name, progreso: p });
          },
          ctl.signal,
        );
        if (ctl.signal.aborted) return;
        setZip({ estado: 'listo', zip: zipListoDesdeRespuesta(lote.current.id, file, r) });
      } catch (e) {
        if (!ctl.signal.aborted) setZip({ estado: 'error', mensaje: mensajeErrorSubidaZip(e, limiteVigente) });
      } finally {
        abortos.current.delete(ctl);
      }
    },
    [ids, tenantId, limiteMb],
  );

  const quitar = useCallback(() => setZip({ estado: 'vacio' }), []);

  return { plantilla, descargarPlantilla, zip, subir, quitar, limiteMb };
}
