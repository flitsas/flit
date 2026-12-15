'use client';

import { useId, useMemo, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { CargaDocumentosModal } from './CargaDocumentosModal';
import { useMostrarCargaDocumentos, useSenalesCargaDocumentos } from '@/components/shared/CargaDocumentosTracker';
import {
  TEXTO_ELIGE_COMPANIA,
  TEXTO_SIN_ELEGIBLES,
  etiquetaBoton,
  resolverSeleccionParaCarga,
} from '@/lib/tramites/carga-documentos/seleccion';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

/**
 * Épica #14676 · HU 5.1 — botón «Cargar documentos» de la barra de selección del listado y su ventana.
 *
 * Recibe los trámites marcados (en modo «uno a uno») y decide: habilitado con al menos un elegible
 * (borrador o subsanación); deshabilitado con su motivo si no hay ninguno, o si un Super Admin marcó
 * trámites de varias compañías (la carga es de una compañía a la vez). Abre la ventana con los primeros
 * 100 elegibles y avisa de lo que quedó fuera. HU 5.4: «Analizar documentos» crea el lote, sube y lo inicia desde
 * la ventana; el botón entrega el lote a la tarjeta flotante (`useMostrarCargaDocumentos`).
 */
export interface BotonCargarDocumentosProps {
  marcados: readonly TramiteMarcado[];
  /** Super Admin: la compañía se muestra en la ventana y no se mezclan compañías. */
  esSuperAdmin: boolean;
  /** Sin enlaces a `/tramites/{id}` en la ventana (el OT no tiene acceso a ese listado). */
  sinEnlaces?: boolean;
  /** Texto del botón deshabilitado cuando nada es elegible (por defecto el del listado de Trámites). */
  textoSinElegibles?: string;
}

export function BotonCargarDocumentos({ marcados, esSuperAdmin, sinEnlaces = false, textoSinElegibles }: BotonCargarDocumentosProps) {
  const [abierto, setAbierto] = useState(false);
  const idAyuda = useId();
  // HU 5.4: el lote enviado (o retomado) pasa a la tarjeta flotante del Shell.
  const { mostrarLote } = useMostrarCargaDocumentos();
  const seleccion = useMemo(() => resolverSeleccionParaCarga(marcados), [marcados]);

  const sinElegibles = seleccion.entran.length === 0;
  const variasCompanias = esSuperAdmin && seleccion.tenants.length > 1;
  const motivo = sinElegibles ? (textoSinElegibles ?? TEXTO_SIN_ELEGIBLES) : variasCompanias ? TEXTO_ELIGE_COMPANIA : null;
  // HU 5.7: «Nueva carga» del resultado vuelve a abrir esta ventana con los mismos trámites marcados.
  const { nuevaCarga } = useSenalesCargaDocumentos();
  // Patrón «ajustar estado al cambiar una prop»: arranca con el valor vigente, así montarse no abre nada.
  const [nuevaCargaVista, setNuevaCargaVista] = useState(nuevaCarga);
  if (nuevaCargaVista !== nuevaCarga) {
    setNuevaCargaVista(nuevaCarga);
    if (motivo === null) setAbierto(true);
  }
  const compania =
    esSuperAdmin && seleccion.tenants.length === 1 ? (seleccion.entran[0]?.companiaNombre ?? null) : null;

  return (
    <>
      <button
        type="button"
        disabled={motivo !== null}
        aria-describedby={motivo ? idAyuda : undefined}
        title={motivo ?? undefined}
        onClick={() => setAbierto(true)}
        className="inline-flex items-center gap-1 rounded-lg bg-flit-brand px-2.5 py-1 font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1 disabled:cursor-not-allowed disabled:opacity-50 max-lg:min-h-11!"
      >
        <Icono nombre="nube-subir" className="h-3.5 w-3.5" />
        {etiquetaBoton(seleccion.entran.length, marcados.length)}
      </button>
      {motivo ? (
        <span id={idAyuda} className="text-muted-foreground">
          {motivo}
        </span>
      ) : null}
      {abierto ? (
        <CargaDocumentosModal
          open
          onClose={() => setAbierto(false)}
          tramites={seleccion.entran}
          noElegibles={seleccion.noElegibles}
          excedidos={seleccion.excedidos}
          companiaNombre={compania}
          onLoteIniciado={mostrarLote}
          onRetomarLote={mostrarLote}
          sinEnlaces={sinEnlaces}
        />
      ) : null}
    </>
  );
}
