'use client';

import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { usePermissions } from '@/hooks/usePermissions';
import { MotivoDocumentoModal, type AccionMotivo } from './MotivoDocumentoModal';

/** HU #15250 — 409 con el que el servidor rechaza un cambio del Super Admin sin motivo. */
export function esMotivoRequerido(err: unknown): boolean {
  const problem = (err as { problem?: { error?: unknown } | null } | null)?.problem;
  return problem?.error === 'motivo_requerido';
}

export interface PeticionMotivo {
  accion: AccionMotivo;
  documento: string;
  nota?: string;
  /** Guarda el cambio con el motivo. Si lanza, la ventana queda abierta mostrando el error. */
  ejecutar: (motivo: string) => Promise<unknown>;
}

/**
 * HU #15271 — ventana de motivo del asistente. `pedirMotivo` resuelve `true` cuando el cambio quedó
 * guardado y `false` si se canceló (sin haber llamado a nada). Quien lo usa pinta `dialogoMotivo`.
 */
export function useMotivoDocumento(): {
  exigeMotivo: boolean;
  pedirMotivo: (peticion: PeticionMotivo) => Promise<boolean>;
  dialogoMotivo: ReactNode;
} {
  const { isSuperAdmin } = usePermissions();
  const [peticion, setPeticion] = useState<PeticionMotivo | null>(null);
  const resolverRef = useRef<((guardado: boolean) => void) | null>(null);

  const cerrar = useCallback((guardado: boolean) => {
    resolverRef.current?.(guardado);
    resolverRef.current = null;
    setPeticion(null);
  }, []);

  const pedirMotivo = useCallback((nueva: PeticionMotivo) => {
    // Una sola ventana a la vez: una segunda petición se descarta sin tocar la abierta.
    if (resolverRef.current) return Promise.resolve(false);
    return new Promise<boolean>((resolve) => {
      resolverRef.current = resolve;
      setPeticion(nueva);
    });
  }, []);

  useEffect(
    () => () => {
      resolverRef.current?.(false);
      resolverRef.current = null;
    },
    [],
  );

  const dialogoMotivo = peticion ? (
    <MotivoDocumentoModal
      accion={peticion.accion}
      documento={peticion.documento}
      nota={peticion.nota}
      onCancel={() => cerrar(false)}
      onConfirm={async (motivo) => {
        await peticion.ejecutar(motivo);
        cerrar(true);
      }}
    />
  ) : null;

  return { exigeMotivo: isSuperAdmin, pedirMotivo, dialogoMotivo };
}
