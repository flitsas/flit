'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { iniciarConTexto, ErrorEnvioLote } from '@/lib/tramites/carga-documentos/enviar';
import {
  detieneConsulta,
  ESPERA_BASE_MS,
  siguienteEspera,
  TEXTO_CANCELAR_FALLA,
  TEXTO_NO_CANCELABLE,
  TEXTO_REINTENTO_FALLA,
  type LoteCarga,
  TIPO_LOTE_LICENCIAS,
  type TipoLote,
} from '@/lib/tramites/carga-documentos/lote';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

/**
 * Épica #14676 · HU 5.4 — seguimiento global del lote de carga de documentos (el del usuario es uno solo).
 *
 * Al montar recupera `GET /lotes/activo` (sobrevive a una recarga o a volver otro día; 204 = nada que pintar).
 * `mostrarLote(id)` fija el lote recién enviado o el retomado tras un 409 `lote_activo`. Mientras el lote
 * procesa consulta `GET /lotes/{id}` cada 3 s; si el avance no cambia espera más (hasta 10 s) y ante un fallo
 * de red duplica la espera (hasta 30 s) sin perder lo último que se vio. Se detiene en `listo_revision` y en
 * los estados terminales, y se pausa con la pestaña oculta (al volver consulta al instante).
 */

export interface UseCargaDocumentosLoteActual {
  lote: LoteCarga | null;
  /** La última consulta falló: se conserva lo anterior y se reintenta solo. */
  errorConsulta: boolean;
  cancelando: boolean;
  errorAccion: string | null;
  /** Reintento o «Analizar» en curso. */
  trabajando: boolean;
  /** Lote cuya revisión se pidió abrir (la ventana es de la HU 5.5). */
  loteEnRevision: string | null;
  /** Compañía de la carga (Super Admin); `undefined` rige la de la sesión. */
  tenantId: string | undefined;
  /** `tipo`: `licencias_ot` para el lote de licencias del OT (otra fuente; `tenantId` es entonces el organismo). */
  mostrarLote: (loteId: string, tenantId?: string, tipo?: TipoLote) => void;
  /** Descarta: cancela en el servidor (si aún se puede) y quita la tarjeta. */
  /** `true` si la tarjeta quedó sin lote (se descartó o ya no existía). */
  descartar: () => Promise<boolean>;
  /** Fallo del lote: lo intenta de nuevo; sin conexión: consulta ya. */
  reintentar: () => Promise<void>;
  /** Lote `subiendo` con archivos: lo manda a analizar. */
  analizarSubido: () => Promise<void>;
  abrirRevision: () => void;
  cerrarRevision: () => void;
}

const SIN_HABILITAR: UseCargaDocumentosLoteActual = {
  lote: null,
  errorConsulta: false,
  cancelando: false,
  errorAccion: null,
  trabajando: false,
  loteEnRevision: null,
  tenantId: undefined,
  mostrarLote: () => undefined,
  descartar: async () => false,
  reintentar: async () => undefined,
  analizarSubido: async () => undefined,
  abrirRevision: () => undefined,
  cerrarRevision: () => undefined,
};

const loteDeEspera = (id: string, tipo?: TipoLote): LoteCarga => ({
  id,
  ...(tipo ? { tipo } : {}),
  estado: 'en_cola',
  origen: 'porTramite',
  totalTramites: 0,
  avance: { archivosTotal: 0, archivosAnalizados: 0, archivosConError: 0, tramitesTotal: 0, archivosProcesados: 0 },
  venceSinActividadEn: null,
});

export function useCargaDocumentosLoteActual({
  habilitado,
  recuperarLicencias = false,
}: {
  habilitado: boolean;
  /** OT: al montar también busca el lote activo de licencias (HU #15067). */
  recuperarLicencias?: boolean;
}): UseCargaDocumentosLoteActual {
  const [lote, setLote] = useState<LoteCarga | null>(null);
  const [errorConsulta, setErrorConsulta] = useState(false);
  const [cancelando, setCancelando] = useState(false);
  const [errorAccion, setErrorAccion] = useState<string | null>(null);
  const [trabajando, setTrabajando] = useState(false);
  const [loteEnRevision, setLoteEnRevision] = useState<string | null>(null);
  const tenantRef = useRef<string | undefined>(undefined);
  // Tipo del lote que se sigue: decide la fuente (compañía u OT). Se corrige con lo que diga el servidor.
  const tipoRef = useRef<TipoLote | undefined>(undefined);
  const [tenantActual, setTenantId] = useState<string | undefined>(undefined);
  const loteRef = useRef<LoteCarga | null>(null);
  useEffect(() => {
    loteRef.current = lote;
  }, [lote]);

  const id = lote?.id ?? null;
  const estado = lote?.estado ?? null;

  const aplicar = useCallback((l: LoteCarga | null) => {
    // El servidor dice de qué tipo es el lote: con eso se elige la fuente de las siguientes consultas.
    if (l?.tipo) tipoRef.current = l.tipo;
    // Un lote cancelado ya no se pinta.
    setLote(l && l.estado !== 'cancelado' ? l : null);
  }, []);

  // Recuperación al montar: el lote activo del usuario (el de la compañía o, en el OT, el de licencias).
  useEffect(() => {
    if (!habilitado) return;
    const ctl = new AbortController();
    const buscar = async (): Promise<LoteCarga | null> => {
      try {
        const l = await obtenerFuenteCargaDocumentos().obtenerLoteActivo(ctl.signal);
        if (l) return l;
      } catch {
        /* sin lote que recuperar o sin conexión: se intenta el de licencias si aplica */
      }
      if (!recuperarLicencias || ctl.signal.aborted) return null;
      try {
        return await obtenerFuenteCargaDocumentos(TIPO_LOTE_LICENCIAS).obtenerLoteActivo(ctl.signal);
      } catch {
        return null;
      }
    };
    void buscar().then((l) => {
      if (!ctl.signal.aborted && l && !loteRef.current) aplicar(l);
    });
    return () => ctl.abort();
  }, [habilitado, aplicar, recuperarLicencias]);

  // Sondeo con retroceso: solo mientras el lote procesa (o se adjunta) y con la pestaña visible.
  useEffect(() => {
    if (!habilitado || !id || !estado || detieneConsulta(estado)) return;
    let vivo = true;
    let espera = ESPERA_BASE_MS;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let ultimo = loteRef.current?.avance.archivosProcesados ?? -1;
    const ctl = new AbortController();

    const ciclo = async () => {
      if (!vivo) return;
      if (typeof document !== 'undefined' && document.hidden) return; // pausa; `visibilitychange` la reanuda
      try {
        const l = await obtenerFuenteCargaDocumentos(tipoRef.current).obtenerLote(id, ctl.signal, tenantRef.current);
        if (!vivo) return;
        setErrorConsulta(false);
        const cambio = l.estado !== loteRef.current?.estado || l.avance.archivosProcesados !== ultimo;
        ultimo = l.avance.archivosProcesados;
        aplicar(l);
        if (detieneConsulta(l.estado)) return;
        espera = siguienteEspera(espera, cambio ? 'cambio' : 'sin-cambio');
      } catch (e) {
        if (!vivo) return;
        if (e instanceof ErrorCargaDocumentos && e.status === 404) {
          setLote(null); // el lote ya no existe (purgado o de otra sesión)
          return;
        }
        setErrorConsulta(true);
        espera = siguienteEspera(espera, 'error');
      }
      timer = setTimeout(() => void ciclo(), espera);
    };

    const alVolver = () => {
      if (typeof document !== 'undefined' && document.hidden) return;
      clearTimeout(timer);
      void ciclo();
    };
    document.addEventListener('visibilitychange', alVolver);
    timer = setTimeout(() => void ciclo(), espera);
    return () => {
      vivo = false;
      clearTimeout(timer);
      ctl.abort();
      document.removeEventListener('visibilitychange', alVolver);
    };
  }, [habilitado, id, estado, aplicar]);

  const consultarYa = useCallback(async (loteId: string) => {
    const l = await obtenerFuenteCargaDocumentos(tipoRef.current).obtenerLote(loteId, undefined, tenantRef.current);
    setErrorConsulta(false);
    aplicar(l);
  }, [aplicar]);

  const mostrarLote = useCallback(
    (loteId: string, tenantId?: string, tipo?: TipoLote) => {
      tenantRef.current = tenantId;
      tipoRef.current = tipo;
      setTenantId(tenantId);
      setErrorAccion(null);
      setErrorConsulta(false);
      setLote((actual) => (actual?.id === loteId ? actual : loteDeEspera(loteId, tipo)));
      void consultarYa(loteId).catch(() => setErrorConsulta(true));
    },
    [consultarYa],
  );

  const descartar = useCallback(async (): Promise<boolean> => {
    const actual = loteRef.current;
    if (!actual) return true;
    const enCurso = ['subiendo', 'en_cola', 'analizando', 'listo_revision', 'fallido'].includes(actual.estado);
    setErrorAccion(null);
    if (!enCurso) {
      setLote(null); // terminado o caducado: solo se quita la tarjeta
      return true;
    }
    setCancelando(true);
    try {
      await obtenerFuenteCargaDocumentos(tipoRef.current).cancelarLote(actual.id, tenantRef.current);
      setLote(null);
      return true;
    } catch (e) {
      const err = e instanceof ErrorCargaDocumentos ? e : null;
      if (err?.status === 404) {
        setLote(null);
        return true;
      }
      if (err?.codigo === 'lote_no_cancelable') {
        if (actual.estado === 'fallido') {
          setLote(null);
          return true;
        }
        setErrorAccion(TEXTO_NO_CANCELABLE);
      } else setErrorAccion(TEXTO_CANCELAR_FALLA);
      return false;
    } finally {
      setCancelando(false);
    }
  }, []);

  const reintentar = useCallback(async () => {
    const actual = loteRef.current;
    if (!actual) return;
    setErrorAccion(null);
    setTrabajando(true);
    try {
      if (actual.estado === 'fallido') await iniciarConTexto(obtenerFuenteCargaDocumentos(tipoRef.current), actual.id, tenantRef.current);
      await consultarYa(actual.id);
    } catch {
      if (actual.estado === 'fallido') setErrorAccion(TEXTO_REINTENTO_FALLA);
      else setErrorConsulta(true);
    } finally {
      setTrabajando(false);
    }
  }, [consultarYa]);

  const analizarSubido = useCallback(async () => {
    const actual = loteRef.current;
    if (!actual) return;
    setErrorAccion(null);
    setTrabajando(true);
    try {
      await iniciarConTexto(obtenerFuenteCargaDocumentos(tipoRef.current), actual.id, tenantRef.current);
      await consultarYa(actual.id);
    } catch (e) {
      setErrorAccion(e instanceof ErrorEnvioLote ? e.message : TEXTO_REINTENTO_FALLA);
    } finally {
      setTrabajando(false);
    }
  }, [consultarYa]);

  const abrirRevision = useCallback(() => {
    if (loteRef.current) setLoteEnRevision(loteRef.current.id);
  }, []);
  const cerrarRevision = useCallback(() => setLoteEnRevision(null), []);

  if (!habilitado) return SIN_HABILITAR;
  return {
    lote,
    errorConsulta,
    cancelando,
    errorAccion,
    trabajando,
    loteEnRevision,
    tenantId: tenantActual,
    mostrarLote,
    descartar,
    reintentar,
    analizarSubido,
    abrirRevision,
    cerrarRevision,
  };
}
