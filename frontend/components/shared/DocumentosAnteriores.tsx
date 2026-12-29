'use client';

/**
 * HU #15255 — «Documentos anteriores» dentro de cada fila de documento, solo para Super Admin.
 * Para cualquier otro rol no se pide nada ni se pinta nada (el servidor además responde 404).
 */
import { useEffect, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { ICON_BUTTON_HIT_AREA } from '@/components/atom/RowActions';
import { usePermissions } from '@/hooks/usePermissions';
import { tramitesClient } from '@/lib/api/tramites-client';
import type { DocumentoVersionAnterior } from '@/lib/api/types/procedure-runtime';
import {
  combinarAnteriores,
  type AdjuntoHistorico,
  type DocumentoAnterior,
} from '@/lib/documents/versiones';
import { documentLabel } from '@/lib/tramites/document-labels';
import { formatFechaHora } from '@/lib/format/date';

export interface EstadoDocumentosAnteriores {
  /** `false` = no hay sección (otro rol, o aún no se sabe de qué trámite). */
  visible: boolean;
  cargando: boolean;
  error: boolean;
  anteriores: DocumentoAnterior[];
  reintentar: () => void;
}

export function useDocumentosAnteriores({
  instanceId,
  tenantId,
  adjuntos,
  activo = true,
}: {
  instanceId: string | null;
  tenantId?: string;
  /** Adjuntos ya cargados por la pantalla: aportan los históricos que el servidor no lista. */
  adjuntos: readonly AdjuntoHistorico[];
  activo?: boolean;
}): EstadoDocumentosAnteriores {
  const { isSuperAdmin } = usePermissions();
  const visible = isSuperAdmin && activo && Boolean(instanceId);
  const [intento, setIntento] = useState(0);
  const clave = `${instanceId}|${tenantId ?? ''}|${intento}`;
  const [resultado, setResultado] = useState<{
    clave: string;
    versiones: DocumentoVersionAnterior[] | null;
  } | null>(null);

  useEffect(() => {
    if (!visible || !instanceId) return;
    let cancelado = false;
    const cargar = async () => {
      let versiones: DocumentoVersionAnterior[] | null = null;
      try {
        versiones = await tramitesClient.getDocumentoVersiones(instanceId, tenantId);
      } catch {
        versiones = null;
      }
      if (!cancelado) setResultado({ clave, versiones });
    };
    void cargar();
    return () => {
      cancelado = true;
    };
  }, [visible, instanceId, tenantId, clave]);

  const actual = visible && resultado?.clave === clave ? resultado : null;
  return {
    visible,
    cargando: visible && actual === null,
    error: actual !== null && actual.versiones === null,
    anteriores: actual?.versiones ? combinarAnteriores(actual.versiones, adjuntos) : [],
    reintentar: () => setIntento((n) => n + 1),
  };
}

/** Carga, error con reintento y vacío de la sección. Con documentos que mostrar no pinta nada. */
export function AvisoDocumentosAnteriores({
  estado,
  className = '',
}: {
  estado: EstadoDocumentosAnteriores;
  className?: string;
}) {
  if (!estado.visible) return null;
  if (estado.cargando) {
    return (
      <p className={`text-xs text-muted-foreground ${className}`} role="status" aria-busy="true">
        Cargando documentos anteriores…
      </p>
    );
  }
  if (estado.error) {
    return (
      <div className={`flex flex-wrap items-center gap-2 text-xs ${className}`} role="alert">
        <span style={{ color: 'var(--destructive)' }}>No se pudieron cargar los documentos anteriores.</span>
        <button
          type="button"
          onClick={estado.reintentar}
          aria-label="Reintentar documentos anteriores"
          className="rounded-xl border border-border px-3 py-1.5 font-semibold text-flit-brand transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
        >
          Reintentar
        </button>
      </div>
    );
  }
  if (estado.anteriores.length > 0) return null;
  return (
    <p className={`text-xs text-muted-foreground ${className}`}>
      Este trámite no tiene documentos anteriores.
    </p>
  );
}

function detalleDe(d: DocumentoAnterior): string {
  if (!d.replacedAt) return `Cargado el ${formatFechaHora(d.uploadedAt)}`;
  const accion = d.replacementAttachmentId ? 'Reemplazado' : 'Retirado';
  const autor = d.replacedByName ? ` por ${d.replacedByName}` : '';
  return `${accion} el ${formatFechaHora(d.replacedAt)}${autor}`;
}

/** Desplegable con los anteriores de una fila. Sin ninguno no pinta nada. */
export function DocumentosAnteriores({
  anteriores,
  nombre,
  onVer,
  onDescargar,
}: {
  anteriores: DocumentoAnterior[] | undefined;
  /** Nombre de la fila, para el nombre accesible de la lista. */
  nombre: string;
  onVer: (d: DocumentoAnterior) => void;
  onDescargar: (d: DocumentoAnterior) => void;
}) {
  if (!anteriores?.length) return null;
  const boton = `${ICON_BUTTON_HIT_AREA} shrink-0 rounded-lg border border-border p-1.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand`;
  return (
    <details className="w-full min-w-0">
      <summary className="cursor-pointer text-xs font-semibold text-flit-brand focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand">
        Documentos anteriores ({anteriores.length})
      </summary>
      <ul className="mt-2 flex flex-col gap-2 sm:pl-4" aria-label={`Documentos anteriores de ${nombre}`}>
        {anteriores.map((d) => {
          const referencia = `documento anterior ${d.filename}, ${detalleDe(d).toLowerCase()}`;
          return (
            <li key={d.id} className="flex items-start gap-2 rounded-xl border border-dashed border-border px-3 py-2">
              <span className="min-w-0 flex-1 break-words">
                <span className="block break-all text-xs font-medium text-foreground">{d.filename}</span>
                <span className="block text-xs text-muted-foreground">{detalleDe(d)}</span>
                {d.motivo ? <span className="block text-xs text-muted-foreground">Motivo: {d.motivo}</span> : null}
              </span>
              <span className="flex shrink-0 items-center gap-1.5">
                <button
                  type="button"
                  onClick={() => onVer(d)}
                  aria-label={`Ver ${referencia}`}
                  title="Ver"
                  className={`${boton} text-flit-brand`}
                >
                  <Icono nombre="ojo" className="h-3.5 w-3.5" />
                </button>
                <button
                  type="button"
                  onClick={() => onDescargar(d)}
                  aria-label={`Descargar ${referencia}`}
                  title="Descargar"
                  className={`${boton} text-foreground`}
                >
                  <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
                </button>
              </span>
            </li>
          );
        })}
      </ul>
    </details>
  );
}

/** Anteriores cuyo tipo no tiene fila en pantalla (p. ej. un documento retirado). */
export function DocumentosAnterioresSinFila({
  anteriores,
  onVer,
  onDescargar,
}: {
  anteriores: DocumentoAnterior[];
  onVer: (d: DocumentoAnterior) => void;
  onDescargar: (d: DocumentoAnterior) => void;
}) {
  if (!anteriores.length) return null;
  const grupos = new Map<string, DocumentoAnterior[]>();
  for (const d of anteriores) grupos.set(d.tipo, [...(grupos.get(d.tipo) ?? []), d]);
  return (
    <ul className="flex flex-col gap-2" aria-label="Documentos sin fila vigente">
      {[...grupos].map(([tipo, lista]) => {
        const nombre = lista[0]!.nombre === tipo ? documentLabel(tipo) : lista[0]!.nombre;
        return (
          <li key={tipo} className="flex min-w-0 flex-col gap-1 rounded-xl border border-border px-3 py-2">
            <span className="text-xs font-semibold text-foreground">{nombre}</span>
            <DocumentosAnteriores anteriores={lista} nombre={nombre} onVer={onVer} onDescargar={onDescargar} />
          </li>
        );
      })}
    </ul>
  );
}
