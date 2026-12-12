import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { useCargaDocumentosLoteActual } from '@/hooks/useCargaDocumentosLoteActual';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import type { LoteCarga } from '@/lib/tramites/carga-documentos/lote';

// Uso de ejemplo:
//   const s = useCargaDocumentosLoteActual({ habilitado: puedeCargarDocumentos });
//   s.mostrarLote(id); s.lote; s.descartar(); s.abrirRevision()

const lote = (estado: LoteCarga['estado'], procesados = 0, total = 100): LoteCarga => ({
  id: 'L1',
  estado,
  origen: 'porTramite',
  totalTramites: 4,
  avance: { archivosTotal: total, archivosAnalizados: procesados, archivosConError: 0, tramitesTotal: 4, archivosProcesados: procesados },
  venceSinActividadEn: null,
});

const tick = async (ms: number) => {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
};

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  vi.useRealTimers();
  usarFuenteCargaDocumentos(fuenteSimulada);
});

describe('useCargaDocumentosLoteActual (HU 5.4)', () => {
  it('al montar recupera el lote activo (recarga o volver otro día)', async () => {
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => lote('listo_revision', 100) });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    await tick(0);
    expect(result.current.lote?.estado).toBe('listo_revision');
  });

  it('204 sin lote: no pinta nada; deshabilitado: no consulta', async () => {
    const obtenerLoteActivo = vi.fn(async () => null);
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: false }));
    await tick(100);
    expect(obtenerLoteActivo).not.toHaveBeenCalled();
    expect(result.current.lote).toBeNull();
  });

  it('sondea mientras procesa y se detiene en revisión lista', async () => {
    const respuestas = [lote('en_cola'), lote('analizando', 40), lote('analizando', 80), lote('listo_revision', 100)];
    const obtenerLote = vi.fn(async () => respuestas.shift() ?? lote('listo_revision', 100));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    expect(obtenerLote).toHaveBeenCalledTimes(1); // consulta inmediata
    await tick(3000);
    expect(result.current.lote?.avance.archivosProcesados).toBe(40);
    await tick(3000);
    await tick(3000);
    expect(result.current.lote?.estado).toBe('listo_revision');
    const llamadas = obtenerLote.mock.calls.length;
    await tick(60_000);
    expect(obtenerLote.mock.calls.length).toBe(llamadas); // terminal: no más consultas
  });

  it('ante un fallo de red conserva lo último, avisa y reintenta con más espera', async () => {
    const obtenerLote = vi
      .fn()
      .mockResolvedValueOnce(lote('analizando', 10))
      .mockRejectedValueOnce(new ErrorCargaDocumentos(0, null, 'Sin conexión'))
      .mockResolvedValue(lote('analizando', 50));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    await tick(3000);
    expect(result.current.errorConsulta).toBe(true);
    expect(result.current.lote?.avance.archivosProcesados).toBe(10);
    await tick(6000); // se duplicó la espera
    expect(result.current.errorConsulta).toBe(false);
    expect(result.current.lote?.avance.archivosProcesados).toBe(50);
  });

  it('un 404 del lote quita la tarjeta', async () => {
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      obtenerLote: vi.fn().mockResolvedValueOnce(lote('analizando', 5)).mockRejectedValue(new ErrorCargaDocumentos(404, 'lote_no_encontrado', 'x')),
    });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    await tick(3000);
    expect(result.current.lote).toBeNull();
  });

  it('con la pestaña oculta no consulta; al volver consulta al instante', async () => {
    const obtenerLote = vi.fn(async () => lote('analizando', 20));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    const antes = obtenerLote.mock.calls.length;
    Object.defineProperty(document, 'hidden', { configurable: true, value: true });
    await tick(20_000);
    expect(obtenerLote.mock.calls.length).toBe(antes);
    Object.defineProperty(document, 'hidden', { configurable: true, value: false });
    await act(async () => {
      document.dispatchEvent(new Event('visibilitychange'));
    });
    expect(obtenerLote.mock.calls.length).toBe(antes + 1);
  });

  it('descartar cancela en el servidor y quita la tarjeta; 409 no_cancelable avisa', async () => {
    const cancelarLote = vi.fn().mockResolvedValueOnce(undefined);
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote: async () => lote('listo_revision', 9), cancelarLote });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1', 'T1'));
    await tick(0);
    await act(async () => result.current.descartar());
    expect(cancelarLote).toHaveBeenCalledWith('L1', 'T1');
    expect(result.current.lote).toBeNull();
  });

  it('descartar con 409 lote_no_cancelable deja la tarjeta y dice por qué', async () => {
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      obtenerLote: async () => lote('listo_revision', 9),
      cancelarLote: async () => {
        throw new ErrorCargaDocumentos(409, 'lote_no_cancelable', 'x');
      },
    });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    await act(async () => result.current.descartar());
    expect(result.current.lote).not.toBeNull();
    expect(result.current.errorAccion).toContain('ya se está adjuntando');
  });

  it('«Revisar» fija el lote en revisión (punto de la HU 5.5)', async () => {
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote: async () => lote('listo_revision', 9) });
    const { result } = renderHook(() => useCargaDocumentosLoteActual({ habilitado: true }));
    act(() => result.current.mostrarLote('L1'));
    await tick(0);
    act(() => result.current.abrirRevision());
    expect(result.current.loteEnRevision).toBe('L1');
    act(() => result.current.cerrarRevision());
    expect(result.current.loteEnRevision).toBeNull();
  });
});
