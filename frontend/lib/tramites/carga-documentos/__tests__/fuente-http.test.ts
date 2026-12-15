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

describe('fuenteHttpCargaDocumentos · zip con plantilla (HU 5.3)', () => {
  it('descargarPlantilla: POST a /plantilla con X-Tenant-Id y devuelve blob + nombre del Content-Disposition', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(new Blob(['zip']), {
        status: 200,
        headers: { 'content-type': 'application/zip', 'content-disposition': 'attachment; filename="plantilla-carga.zip"' },
      }),
    );
    const r = await fuenteHttpCargaDocumentos.descargarPlantilla(['a', 'b'], undefined, 'tenant-9');
    const { url, init, headers } = llamada();
    expect(url).toContain('/api/v1/tramites/carga-documentos/plantilla');
    expect(init.method).toBe('POST');
    expect(JSON.parse(init.body as string)).toEqual({ instanceIds: ['a', 'b'] });
    expect(headers.get('X-Tenant-Id')).toBe('tenant-9');
    expect(r.filename).toBe('plantilla-carga.zip');
    expect(r.blob.size).toBeGreaterThan(0);
  });

  it('descargarPlantilla: el 422 conserva el código estable', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'sin_tramites_elegibles', detail: 'x' }), { status: 422 }),
    );
    await expect(fuenteHttpCargaDocumentos.descargarPlantilla(['a'])).rejects.toMatchObject({
      status: 422,
      codigo: 'sin_tramites_elegibles',
    });
  });

  it('crearLoteZip: origen zip, Idempotency-Key y límite del lote', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ lote: { id: 'L1', limites: { maxZipMb: 150 } }, noDisponibles: [] }), {
        status: 201,
        headers: { 'content-type': 'application/json' },
      }),
    );
    const r = await fuenteHttpCargaDocumentos.crearLoteZip(['a'], 'clave-1', 't-1');
    const { url, init, headers } = llamada();
    expect(url).toMatch(/\/carga-documentos\/lotes$/);
    expect(JSON.parse(init.body as string)).toEqual({ instanceIds: ['a'], origen: 'zip' });
    expect(headers.get('Idempotency-Key')).toBe('clave-1');
    expect(headers.get('X-Tenant-Id')).toBe('t-1');
    expect(r).toEqual({ id: 'L1', maxZipMb: 150 });
  });

  it('crearLoteZip: 409 lote_activo trae loteActivoId', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'lote_activo', loteActivoId: 'L0', detail: 'ya hay' }), { status: 409 }),
    );
    await expect(fuenteHttpCargaDocumentos.crearLoteZip(['a'], 'k')).rejects.toMatchObject({
      status: 409,
      codigo: 'lote_activo',
      loteActivoId: 'L0',
    });
  });
});

describe('fuenteHttpCargaDocumentos · lote en segundo plano (HU 5.4)', () => {
  it('crea el lote «Por trámite» con origen porTramite e Idempotency-Key', async () => {
    fetchMock.mockResolvedValueOnce(okJson({ lote: { id: 'L1' } }));
    const r = await fuenteHttpCargaDocumentos.crearLotePorTramite(['a'], 'clave-1', 'T9');
    expect(r.id).toBe('L1');
    const { init, headers } = llamada();
    expect(JSON.parse(init.body as string)).toEqual({ instanceIds: ['a'], origen: 'porTramite' });
    expect(headers.get('Idempotency-Key')).toBe('clave-1');
    expect(headers.get('X-Tenant-Id')).toBe('T9');
  });

  it('sube un archivo con instanceId ANTES de file', async () => {
    fetchMock.mockResolvedValueOnce(new Response('{}', { status: 202 }));
    await fuenteHttpCargaDocumentos.subirArchivoTramite('L1', 'i-1', new File(['x'], 'a.pdf'));
    const { url, init } = llamada();
    expect(url).toContain('/lotes/L1/archivos');
    expect([...(init.body as FormData).keys()]).toEqual(['instanceId', 'file']);
  });

  it('inicia con 202 sin cuerpo y cancela con 204', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 202 }));
    await fuenteHttpCargaDocumentos.iniciarLote('L1');
    expect(fetchMock.mock.calls[0][0]).toContain('/lotes/L1/iniciar');
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await fuenteHttpCargaDocumentos.cancelarLote('L1');
    expect(fetchMock.mock.calls[1][0]).toContain('/lotes/L1/cancelar');
  });

  it('409 lote_no_cancelable sale como error tipado con su código', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'lote_no_cancelable', detail: 'ya se confirma' }), { status: 409, headers: { 'content-type': 'application/problem+json' } }),
    );
    await expect(fuenteHttpCargaDocumentos.cancelarLote('L1')).rejects.toMatchObject({ status: 409, codigo: 'lote_no_cancelable' });
  });

  it('lote activo: 204 es null; 200 trae el avance normalizado', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    expect(await fuenteHttpCargaDocumentos.obtenerLoteActivo()).toBeNull();
    fetchMock.mockResolvedValueOnce(okJson({ id: 'L2', estado: 'listo_revision', avance: { archivosTotal: 10, archivosProcesados: 10 } }));
    const l = await fuenteHttpCargaDocumentos.obtenerLoteActivo();
    expect(l).toMatchObject({ id: 'L2', estado: 'listo_revision' });
    expect(fetchMock.mock.calls[1][0]).toContain('/lotes/activo');
  });

  it('sin red: error con status 0', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));
    await expect(fuenteHttpCargaDocumentos.obtenerLote('L1')).rejects.toMatchObject({ status: 0 });
  });
});

describe('fuenteHttpCargaDocumentos · revisión (HU 5.5)', () => {
  it('GET /revision normaliza; PATCH manda {decisiones} y devuelve los ítems reevaluados; POST /confirmar', async () => {
    fetchMock.mockResolvedValueOnce(okJson({ id: 'L1', estado: 'listo_revision', ocrHabilitado: true, tramites: [], sinAsignar: [{ archivoId: 'a1', nombre: 'x.pdf' }] }));
    const rev = await fuenteHttpCargaDocumentos.obtenerRevision('L1', undefined, 't9');
    expect(rev.orden).toEqual(['a1']);
    expect(llamada().url).toContain('/lotes/L1/revision');
    expect(llamada().headers.get('X-Tenant-Id')).toBe('t9');

    fetchMock.mockReset();
    fetchMock.mockResolvedValueOnce(okJson({ actualizados: [{ archivoId: 'a1', nombre: 'x.pdf', marcado: true }], resumen: {} }));
    const ya = await fuenteHttpCargaDocumentos.guardarDecisiones('L1', [{ archivoId: 'a1', incluir: true }]);
    expect(ya[0]!.marcado).toBe(true);
    const { init } = llamada();
    expect(init.method).toBe('PATCH');
    expect(JSON.parse(init.body as string)).toEqual({ decisiones: [{ archivoId: 'a1', incluir: true }] });

    fetchMock.mockReset();
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await fuenteHttpCargaDocumentos.confirmarLote('L1');
    expect(llamada().url).toContain('/lotes/L1/confirmar');
    expect(llamada().init.method).toBe('POST');
  });

  it('un 400 sale como ErrorCargaDocumentos con el código y el texto del servidor', async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'decision_tipo_invalido', detail: 'Ese tipo no aplica.' }), { status: 400, headers: { 'content-type': 'application/json' } }),
    );
    await expect(fuenteHttpCargaDocumentos.guardarDecisiones('L1', [{ archivoId: 'a1', docTipo: 'zz' }])).rejects.toMatchObject({
      status: 400,
      codigo: 'decision_tipo_invalido',
      message: 'Ese tipo no aplica.',
    });
  });
});

describe('fuenteHttpCargaDocumentos · subirZip (X-Tenant-Id en el XHR)', () => {
  class XhrFalso {
    static ultimo: XhrFalso;
    cabeceras: Record<string, string> = {};
    upload: { onprogress: unknown } = { onprogress: null };
    status = 200;
    responseText = JSON.stringify({ archivos: [], rechazados: [], totalArchivos: 0 });
    onload: (() => void) | null = null;
    onerror: (() => void) | null = null;
    onabort: (() => void) | null = null;
    url = '';
    constructor() {
      XhrFalso.ultimo = this;
    }
    open(_m: string, url: string) {
      this.url = url;
    }
    setRequestHeader(k: string, v: string) {
      this.cabeceras[k] = v;
    }
    send() {
      this.onload?.();
    }
    abort() {}
  }

  const subir = (tenantId?: string) =>
    fuenteHttpCargaDocumentos.subirZip('L1', new File(['x'], 'a.zip'), () => {}, undefined, tenantId);

  beforeEach(() => vi.stubGlobal('XMLHttpRequest', XhrFalso));

  it('con compañía elegida (Super Admin) la cabecera X-Tenant-Id va en el XHR', async () => {
    await subir('tenant-9');
    expect(XhrFalso.ultimo.url).toContain('/carga-documentos/lotes/L1/archivos');
    expect(XhrFalso.ultimo.cabeceras['X-Tenant-Id']).toBe('tenant-9');
  });

  it('sin compañía (Gestor) no se manda X-Tenant-Id', async () => {
    await subir(undefined);
    expect(XhrFalso.ultimo.cabeceras['X-Tenant-Id']).toBeUndefined();
  });
});
