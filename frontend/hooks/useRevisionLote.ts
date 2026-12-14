'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { obtenerFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import {
  aplicarDecision,
  cambioDeMarcado,
  mensajeErrorRevision,
  resumir,
  TEXTO_CONFIRMAR_NO_DISPONIBLE,
  TEXTO_ERROR_ABRIR,
  TEXTO_ERROR_CONFIRMAR,
  TEXTO_ERROR_GUARDAR,
  unirCambios,
  MAX_DECISIONES_PATCH,
  type CambioRevision,
  type ItemRevision,
  type ResumenRevision,
  type RevisionLote,
} from '@/lib/tramites/carga-documentos/revision';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import { TIPO_LOTE_LICENCIAS, type TipoLote } from '@/lib/tramites/carga-documentos/lote';
import { archivosADesmarcar, reconciliarRepetidas, textoSeDesmarco } from '@/lib/tramites/carga-documentos/licencias';

/**
 * Épica #14676 · HU 5.5 — estado de la ventana «Revisa antes de cargar».
 *
 * Carga `GET /lotes/{id}/revision` y guarda cada decisión con `PATCH` (todo o nada). Las decisiones se aplican en
 * local al instante (actualización optimista) y se agrupan: lo que el usuario cambie en 350 ms viaja en un solo PATCH,
 * y nunca hay dos PATCH a la vez (si llegan más cambios mientras uno vuela, esperan su turno). Si el servidor rechaza
 * (400) o la red falla, los archivos afectados vuelven a lo último confirmado y se muestra el texto del servidor.
 * Al cerrar la ventana lo pendiente se envía de inmediato.
 */

export const ESPERA_AGRUPAR_MS = 350;

export type EstadoGuardado = 'inactivo' | 'guardando' | 'guardado' | 'error';

export interface UseRevisionLote {
  estado: 'cargando' | 'error' | 'listo';
  errorCarga: string | null;
  datos: RevisionLote | null;
  /** Archivos por id con las decisiones aplicadas en local. */
  items: Record<string, ItemRevision>;
  resumen: ResumenRevision;
  guardado: EstadoGuardado;
  errorGuardado: string | null;
  confirmando: boolean;
  errorConfirmar: string | null;
  /** Licencias: lo que se anuncia al lector de pantalla cuando marcar una licencia desmarca otra del mismo trámite. */
  anuncio: string;
  recargar: () => void;
  marcar: (archivoId: string, incluir: boolean) => void;
  elegirTipo: (archivoId: string, docTipo: string) => void;
  elegirTramite: (archivoId: string, instanceId: string) => void;
  /** Cambio genérico (lo usará la HU 5.6 para «Reemplazar en todos»). */
  decidir: (archivoId: string, cambio: CambioRevision) => void;
  /** Envía ya lo pendiente; `true` si todo quedó guardado. */
  guardarPendiente: () => Promise<boolean>;
  /** Guarda lo pendiente y confirma la carga. `true` si el servidor aceptó. */
  confirmar: () => Promise<boolean>;
}

export function useRevisionLote({
  loteId,
  tenantId,
  habilitado = true,
  tipo,
}: {
  loteId: string;
  /** Compañía de la carga (Super Admin); en licencias, el organismo de tránsito. */
  tenantId?: string;
  habilitado?: boolean;
  /** `licencias_ot`: revisión de licencias del OT (otra fuente y «una licencia por trámite»). */
  tipo?: TipoLote;
}): UseRevisionLote {
  const [estado, setEstado] = useState<UseRevisionLote['estado']>('cargando');
  const [errorCarga, setErrorCarga] = useState<string | null>(null);
  const [datos, setDatos] = useState<RevisionLote | null>(null);
  const [crudos, setItems] = useState<Record<string, ItemRevision>>({});
  const [guardado, setGuardado] = useState<EstadoGuardado>('inactivo');
  const [errorGuardado, setErrorGuardado] = useState<string | null>(null);
  const [confirmando, setConfirmando] = useState(false);
  const [errorConfirmar, setErrorConfirmar] = useState<string | null>(null);
  const [intento, setIntento] = useState(0);
  const [anuncio, setAnuncio] = useState('');

  // Última versión confirmada por el servidor de cada archivo (a lo que se vuelve si un PATCH falla).
  const confirmado = useRef<Record<string, ItemRevision>>({});
  const pendientes = useRef<Map<string, CambioRevision>>(new Map());
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const cola = useRef<Promise<boolean>>(Promise.resolve(true));
  const enVuelo = useRef(0);
  const itemsRef = useRef(crudos);
  const vivo = useRef(true);
  const fallos = useRef(0);
  // Decisiones que ya esperan turno en la cola (no se vuelven a enviar si llega otro vaciado).
  const encoladas = useRef<WeakSet<CambioRevision>>(new WeakSet());

  useEffect(() => {
    itemsRef.current = crudos;
  }, [crudos]);

  // Licencias: la «repetida» se lee con su pareja (si ya hay una marcada, la otra no pide nada más).
  const items = useMemo(() => (tipo === TIPO_LOTE_LICENCIAS ? reconciliarRepetidas(crudos) : crudos), [crudos, tipo]);

  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);

  useEffect(() => {
    if (!habilitado) return;
    const ctl = new AbortController();
    obtenerFuenteCargaDocumentos(tipo)
      .obtenerRevision(loteId, ctl.signal, tenantId)
      .then((rev) => {
        if (ctl.signal.aborted) return;
        confirmado.current = { ...rev.items };
        pendientes.current.clear();
        setDatos(rev);
        setItems(rev.items);
        setGuardado('inactivo');
        setEstado('listo');
      })
      .catch((e: unknown) => {
        if (ctl.signal.aborted) return;
        const err = e instanceof ErrorCargaDocumentos ? e : null;
        setErrorCarga(mensajeErrorRevision(err, TEXTO_ERROR_ABRIR));
        setEstado('error');
      });
    return () => ctl.abort();
  }, [loteId, tenantId, habilitado, intento, tipo]);

  const enviarLote = useCallback(
    async (lote: Map<string, CambioRevision>): Promise<boolean> => {
      const ids = [...lote.keys()];
      enVuelo.current += 1;
      try {
        // Trozos de 2000 (tope del contrato); lo normal es un solo PATCH.
        for (let i = 0; i < ids.length; i += MAX_DECISIONES_PATCH) {
          const trozo = ids.slice(i, i + MAX_DECISIONES_PATCH);
          const decisiones = trozo.map((archivoId) => ({ archivoId, ...lote.get(archivoId)! }));
          const nuevos = await obtenerFuenteCargaDocumentos(tipo).guardarDecisiones(loteId, decisiones, tenantId);
          if (!vivo.current) continue;
          for (const it of nuevos) confirmado.current[it.archivoId] = it;
          setItems((prev) => {
            const sig = { ...prev };
            for (const it of nuevos) {
              // Si el usuario ya volvió a tocar ese archivo, manda su decisión más nueva hasta que se guarde.
              if (pendientes.current.get(it.archivoId) === lote.get(it.archivoId)) sig[it.archivoId] = it;
            }
            return sig;
          });
        }
        // Licencias: un cambio mueve otros archivos (la pareja repetida, el grupo, los avisos). Se relee la revisión
        // para que la pantalla quede EXACTAMENTE como la tiene el servidor (si el usuario no tocó nada más entre tanto).
        if (tipo === TIPO_LOTE_LICENCIAS && vivo.current) {
          const sinNovedad = [...pendientes.current.entries()].every(([id, c]) => lote.get(id) === c);
          if (sinNovedad) {
            try {
              const rev = await obtenerFuenteCargaDocumentos(tipo).obtenerRevision(loteId, undefined, tenantId);
              const sigueSinNovedad = [...pendientes.current.entries()].every(([id, c]) => lote.get(id) === c);
              if (vivo.current && sigueSinNovedad) {
                confirmado.current = { ...rev.items };
                setDatos(rev);
                setItems(rev.items);
              }
            } catch {
              // Si no se puede releer, queda lo que devolvió el PATCH; el próximo cambio vuelve a intentarlo.
            }
          }
        }
        return true;
      } catch (e) {
        if (!vivo.current) return false;
        const err = e instanceof ErrorCargaDocumentos ? e : null;
        // El PATCH no guarda nada si falla: se vuelve a lo confirmado en lo enviado y en lo que esperaba turno.
        const afectados = new Set([...ids, ...pendientes.current.keys()]);
        pendientes.current.clear();
        setItems((prev) => {
          const sig = { ...prev };
          afectados.forEach((id) => {
            const base = confirmado.current[id];
            if (base) sig[id] = base;
          });
          return sig;
        });
        fallos.current += 1;
        setErrorGuardado(mensajeErrorRevision(err, TEXTO_ERROR_GUARDAR));
        setGuardado('error');
        return false;
      } finally {
        enVuelo.current -= 1;
      }
    },
    [loteId, tenantId, tipo],
  );

  const vaciar = useCallback(async (): Promise<boolean> => {
    clearTimeout(timer.current);
    timer.current = undefined;
    const antes = fallos.current;
    const lote = new Map<string, CambioRevision>();
    pendientes.current.forEach((c, id) => {
      if (!encoladas.current.has(c)) {
        lote.set(id, c);
        encoladas.current.add(c);
      }
    });
    if (lote.size > 0) {
      cola.current = cola.current.then(async () => {
        const ok = await enviarLote(lote);
        lote.forEach((c, id) => {
          if (pendientes.current.get(id) === c) pendientes.current.delete(id);
        });
        if (ok && vivo.current && pendientes.current.size === 0 && enVuelo.current === 0) {
          setErrorGuardado(null);
          setGuardado('guardado');
        }
        return ok;
      });
    }
    await cola.current;
    return fallos.current === antes;
  }, [enviarLote]);

  // Al cerrar la ventana, lo que esperaba el temporizador se envía ya.
  useEffect(
    () => () => {
      if (pendientes.current.size > 0) void vaciar();
    },
    [vaciar],
  );

  const decidir = useCallback(
    (archivoId: string, cambio: CambioRevision) => {
      const actual = itemsRef.current[archivoId];
      if (!actual) return;
      pendientes.current.set(archivoId, unirCambios(pendientes.current.get(archivoId), cambio));
      setItems((prev) => {
        const it = prev[archivoId];
        return it ? { ...prev, [archivoId]: aplicarDecision(it, cambio) } : prev;
      });
      setErrorGuardado(null);
      setGuardado('guardando');
      clearTimeout(timer.current);
      timer.current = setTimeout(() => void vaciar(), ESPERA_AGRUPAR_MS);
    },
    [vaciar],
  );

  const marcar = useCallback(
    (archivoId: string, incluir: boolean) => {
      const it = itemsRef.current[archivoId];
      if (!it) return;
      if (tipo === TIPO_LOTE_LICENCIAS) {
        // Una licencia por trámite: marcar una desmarca la otra en el mismo PATCH (el servidor rechaza dos marcadas).
        const otros = archivosADesmarcar(itemsRef.current, archivoId, incluir);
        otros.forEach((o) => decidir(o.archivoId, { incluir: false }));
        setAnuncio(otros.map((o) => textoSeDesmarco(o.nombre)).join(' '));
      }
      decidir(archivoId, cambioDeMarcado(it, incluir));
    },
    [decidir, tipo],
  );
  const elegirTipo = useCallback(
    (archivoId: string, docTipo: string) => decidir(archivoId, { docTipo, incluir: true }),
    [decidir],
  );
  const elegirTramite = useCallback(
    (archivoId: string, instanceId: string) => decidir(archivoId, { instanceId }),
    [decidir],
  );

  const confirmar = useCallback(async (): Promise<boolean> => {
    setConfirmando(true);
    setErrorConfirmar(null);
    try {
      if (!(await vaciar())) return false;
      await obtenerFuenteCargaDocumentos(tipo).confirmarLote(loteId, tenantId);
      return true;
    } catch (e) {
      const err = e instanceof ErrorCargaDocumentos ? e : null;
      setErrorConfirmar(
        err && (err.status === 404 || err.status === 405) && err.codigo !== 'lote_no_encontrado'
          ? TEXTO_CONFIRMAR_NO_DISPONIBLE
          : mensajeErrorRevision(err, TEXTO_ERROR_CONFIRMAR),
      );
      return false;
    } finally {
      if (vivo.current) setConfirmando(false);
    }
  }, [vaciar, loteId, tenantId, tipo]);

  const resumen = useMemo(() => resumir(items), [items]);
  const recargar = useCallback(() => {
    setEstado('cargando');
    setErrorCarga(null);
    setIntento((n) => n + 1);
  }, []);

  return {
    estado,
    errorCarga,
    datos,
    items,
    resumen,
    guardado,
    errorGuardado,
    confirmando,
    errorConfirmar,
    anuncio,
    recargar,
    marcar,
    elegirTipo,
    elegirTramite,
    decidir,
    guardarPendiente: vaciar,
    confirmar,
  };
}
