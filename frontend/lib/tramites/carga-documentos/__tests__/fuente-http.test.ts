import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fuenteHttpCargaDocumentos } from '../fuente-http';
import { TramitesApiError } from '@/lib/api/tramites-client';

const okJson = (body: unknown) =>
  new Response(JSON.stringify(body), { status: 200, headers: { 'content-type': 'application/json' } });

let fetchMock: ReturnType<typeof vi.fn>;

beforeEach(() => {
  fetchMock = vi.fn();
  vi.stubGlobal('fetch', fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

const llamada = () => {
  const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
  return { url, init, headers: new Headers(init.headers) };
};

describe('fuenteHttpCargaDocumentos (HU 5.2)', () => {
  it('hace UNA sola llamada POST a /faltantes con los instanceIds y el X-Tenant-Id del Super Admin', async () => {
    fetchMock.mockResolvedValueOnce(okJson({ items: [], noDisponibles: [] }));
    await fuenteHttpCargaDocumentos.obtenerFaltantes(['a', 'b'], undefined, 'tenant-9');
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const { url, init, headers } = llamada();
    expect(url).toContain('/api/v1/tramites/carga-documentos/faltantes');
    expect(init.method).toBe('POST');
    expect(JSON.parse(init.body as string)).toEqual({ instanceIds: ['a', 'b'] });
    expect(headers.get('X-Tenant-Id')).toBe('tenant-9');
  });

  it('normaliza la respuesta: motivo nulo, yaCargados con esFlito y noDisponibles', async () => {
    fetchMock.mockResolvedValueOnce(
      okJson({
        items: [
          {
            instanceId: 'a',
            procedureId: 'traspaso',
            id: 'FT1-1',
            placa: 'ABC123',
            estado: 'borrador',
            faltantes: [
              { docTipo: 'soat', label: 'SOAT', obligatorio: true, origen: 'checklist', cargableEnLote: true, sugerenciaNombreArchivo: 'soat.pdf', tieneOcr: true },
            ],
            yaCargados: [{ docTipo: 'fur', adjuntoId: 'x', filename: 'fur.pdf', source: 'flito', esFlito: true }],
          },
        ],
        noDisponibles: [{ instanceId: 'z', codigo: 'no_editable', motivo: 'Este trámite ya no admite cambios.' }],
      }),
    );
    const r = await fuenteHttpCargaDocumentos.obtenerFaltantes(['a']);
    expect(r.items[0].faltantes[0].motivoNoCargable).toBeNull();
    expect(r.items[0].yaCargados[0].esFlito).toBe(true);
    expect(r.noDisponibles).toHaveLength(1);
  });

  it('sin ids no llama a la red', async () => {
    const r = await fuenteHttpCargaDocumentos.obtenerFaltantes([]);
    expect(r).toEqual({ items: [], noDisponibles: [] });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('un error del servidor se propaga como TramitesApiError con el detalle', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'compania_requerida', detail: 'Elige una compañía.' }), {
        status: 400,
        headers: { 'content-type': 'application/problem+json' },
      }),
    );
    await expect(fuenteHttpCargaDocumentos.obtenerFaltantes(['a'])).rejects.toBeInstanceOf(TramitesApiError);
  });

  it('la config usa los valores por defecto del contrato', async () => {
    expect(await fuenteHttpCargaDocumentos.obtenerConfig()).toMatchObject({ maxAdjuntoMb: 20, maxTramites: 100 });
  });
});
