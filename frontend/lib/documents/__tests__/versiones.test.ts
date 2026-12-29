// HU #15255 — unión de las versiones del servidor con los históricos que quedan en los adjuntos.
import { describe, expect, it } from 'vitest';
import { combinarAnteriores, repartirAnteriores } from '../versiones';
import type { DocumentoVersionAnterior } from '@/lib/api/types/procedure-runtime';

const version = (o: Partial<DocumentoVersionAnterior> = {}): DocumentoVersionAnterior => ({
  versionId: 'v1',
  tipo: 'soat',
  nombre: 'SOAT',
  filename: 'uno.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 10,
  replacedAt: '2026-12-01T15:00:00Z',
  replacedByUserId: 'u1',
  replacedByName: 'Admin Demo',
  motivo: 'Vencida',
  replacementAttachmentId: 'v2',
  uploadedAt: '2026-11-01T15:00:00Z',
  ...o,
});

describe('combinarAnteriores', () => {
  it('ordena de la más reciente a la más antigua y marca que se abren por versiones', () => {
    const lista = combinarAnteriores(
      [version(), version({ versionId: 'v2', filename: 'dos.pdf', replacedAt: '2026-12-10T15:00:00Z' })],
      [],
    );
    expect(lista.map((d) => d.id)).toEqual(['v2', 'v1']);
    expect(lista.every((d) => d.esVersion)).toBe(true);
  });

  it('suma el histórico del adjunto que el servidor no lista, sin duplicar el que sí', () => {
    const base = { tipo: 'soat', mimetype: 'application/pdf', sizeBytes: 1, uploadedAt: '2026-10-01T15:00:00Z' };
    const lista = combinarAnteriores(
      [version()],
      [
        { ...base, id: 'v1', filename: 'uno.pdf', isHistorico: true },
        { ...base, id: 'viejo', filename: 'viejo.pdf', isHistorico: true },
        { ...base, id: 'actual', filename: 'actual.pdf' },
      ],
    );
    expect(lista.map((d) => d.id)).toEqual(['v1', 'viejo']);
    expect(lista[1]).toMatchObject({ esVersion: false, replacedAt: null, motivo: null });
  });
});

describe('repartirAnteriores', () => {
  const filas = [
    { key: 'f1', tipo: 'otro', ids: ['a'] },
    { key: 'f2', tipo: 'otro', ids: ['b'] },
  ];

  it('sigue la cadena de reemplazos hasta la fila vigente', () => {
    const lista = combinarAnteriores(
      [
        version({ versionId: 'x', tipo: 'otro', replacementAttachmentId: 'y', replacedAt: '2026-12-01T00:00:00Z' }),
        version({ versionId: 'y', tipo: 'otro', replacementAttachmentId: 'b', replacedAt: '2026-12-02T00:00:00Z' }),
      ],
      [],
    );
    const { porFila, sinFila } = repartirAnteriores(lista, filas);
    expect(porFila.f2?.map((d) => d.id)).toEqual(['y', 'x']);
    expect(porFila.f1).toBeUndefined();
    expect(sinFila).toEqual([]);
  });

  it('sin fila de su tipo queda aparte', () => {
    const { sinFila } = repartirAnteriores(
      combinarAnteriores([version({ tipo: 'aduana', replacementAttachmentId: null })], []),
      filas,
    );
    expect(sinFila.map((d) => d.id)).toEqual(['v1']);
  });
});
