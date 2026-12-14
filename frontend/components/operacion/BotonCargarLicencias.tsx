'use client';

import { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import { Icono } from '@flit/ui/Icono';
import { Cargador } from '@flit/ui/Loader';
import { CargaLicenciasModal } from './CargaLicenciasModal';
import { useMostrarCargaDocumentos, useSenalesCargaDocumentos } from '@/components/shared/CargaDocumentosTracker';
import {
  etiquetaBotonLicencias,
  motivoBotonLicencias,
  resolverSeleccionLicencias,
  TEXTO_LICENCIAS_NO_PREPARO,
  TEXTO_LICENCIAS_PREPARANDO,
  type SeleccionLicencias,
  type TramiteLicencia,
} from '@/lib/tramites/carga-documentos/licencias';

/**
 * Épica #14676 · HU #15067 — botón «Cargar licencias» de la barra de selección de la bandeja del OT y su ventana.
 *
 * Va junto a «Descargar ZIP» y usa la misma selección. Estados (diseño §8): habilitado con al menos un trámite Entregado o
 * Aprobado (con «(N de M)» si hay no elegibles); deshabilitado con su motivo VISIBLE si ninguno lo es o si el organismo radica
 * con Quipux. Con «todos los del filtro» no se conocen las filas: queda habilitado y la lista se resuelve al pulsar.
 */
export interface BotonCargarLicenciasProps {
  /** Los marcados cuando se conocen todos (selección manual con filas a la vista); `null` = hay que resolverlos al pulsar. */
  marcadosConocidos: readonly TramiteLicencia[] | null;
  /** Cuántos trámites hay en la selección (la barra). */
  contador: number;
  /** Resuelve los marcados con su estado (modo «todos del filtro» o selección entre páginas). */
  resolver: () => Promise<TramiteLicencia[]>;
  /** El organismo radica con Quipux (solo lectura): no se cargan licencias. */
  quipux: boolean;
  /** Super Admin: organismo de tránsito de la carga. */
  organismoId?: string;
  /** La persona terminó: limpia la selección y recarga la bandeja. */
  onTerminado: () => void;
}

export function BotonCargarLicencias({ marcadosConocidos, contador, resolver, quipux, organismoId, onTerminado }: BotonCargarLicenciasProps) {
  const idAyuda = useId();
  const { mostrarLote } = useMostrarCargaDocumentos();
  const { nuevaCarga, volverAlListado } = useSenalesCargaDocumentos();
  const [seleccion, setSeleccion] = useState<SeleccionLicencias | null>(null);
  // La última lista que se abrió: «Nueva carga» la reabre aunque haya salido de «todos los del filtro».
  const [ultima, setUltima] = useState<SeleccionLicencias | null>(null);
  const [preparando, setPreparando] = useState(false);
  const [errorPreparar, setErrorPreparar] = useState(false);
  const vivo = useRef(true);
  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  const conocida = useMemo(() => (marcadosConocidos ? resolverSeleccionLicencias(marcadosConocidos) : null), [marcadosConocidos]);
  const motivo = motivoBotonLicencias({ quipux, marcadosConocidos: conocida !== null, elegibles: conocida?.entran.length ?? 0 });

  const abrir = useCallback(async () => {
    if (conocida) {
      setSeleccion(conocida);
      setUltima(conocida);
      return;
    }
    setPreparando(true);
    setErrorPreparar(false);
    try {
      const filas = await resolver();
      if (vivo.current) {
        const sel = resolverSeleccionLicencias(filas);
        setSeleccion(sel);
        setUltima(sel);
      }
    } catch {
      if (vivo.current) setErrorPreparar(true);
    } finally {
      if (vivo.current) setPreparando(false);
    }
  }, [conocida, resolver]);

  // HU 5.7 — «Nueva carga» del resultado vuelve a abrir esta ventana con los mismos trámites. Patrón «ajustar estado al
  // cambiar una prop»: arranca con el valor vigente, así montarse no abre nada.
  const [nuevaCargaVista, setNuevaCargaVista] = useState(nuevaCarga);
  if (nuevaCargaVista !== nuevaCarga) {
    setNuevaCargaVista(nuevaCarga);
    const otra = conocida ?? ultima;
    if (motivo === null && otra) setSeleccion(otra);
  }

  // HU 5.7 — «Cerrar» del resultado: limpia la selección y recarga la bandeja.
  const volverVisto = useRef(volverAlListado);
  useEffect(() => {
    if (volverAlListado === volverVisto.current) return;
    volverVisto.current = volverAlListado;
    onTerminado();
  }, [volverAlListado, onTerminado]);

  const entran = conocida?.entran.length ?? contador;
  return (
    <>
      <button
        type="button"
        disabled={motivo !== null || preparando}
        aria-describedby={motivo ? idAyuda : undefined}
        aria-busy={preparando}
        title={motivo ?? undefined}
        onClick={() => void abrir()}
        className="inline-flex items-center gap-1 rounded-lg bg-flit-brand px-2.5 py-1 font-semibold text-white transition hover:opacity-90 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1 disabled:cursor-not-allowed disabled:opacity-50 max-lg:min-h-11!"
      >
        {preparando ? <Cargador className="h-4! w-4!" /> : <Icono nombre="nube-subir" className="h-3.5 w-3.5" />}
        {preparando ? TEXTO_LICENCIAS_PREPARANDO : etiquetaBotonLicencias(entran, contador)}
      </button>
      {motivo ? (
        <span id={idAyuda} className="text-muted-foreground">
          {motivo}
        </span>
      ) : null}
      {errorPreparar ? (
        <span role="alert" className="font-semibold text-destructive">
          {TEXTO_LICENCIAS_NO_PREPARO}
        </span>
      ) : null}
      {seleccion ? (
        <CargaLicenciasModal
          open
          onClose={() => setSeleccion(null)}
          tramites={seleccion.entran}
          noElegibles={seleccion.noElegibles}
          excedidos={seleccion.excedidos}
          organismoId={organismoId}
          onLoteIniciado={mostrarLote}
          onRetomarLote={mostrarLote}
        />
      ) : null}
    </>
  );
}
