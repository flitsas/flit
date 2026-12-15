import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fuenteHttpCargaDocumentos } from '../fuente-http';
import { ErrorCargaDocumentos } from '../zip';
import { normalizarLote } from '../lote';
import {
  archivosNoCargados,
  cuantosReintentables,
  esReintentable,
  lineasFaltantes,
  normalizarResultado,
  textoCerrarCarga,
  textoMotivo,
  textoTodoCargado,
} from '../resultado';

const archivo = (o: Record<string, unknown> = {}) => ({
  archivoId: 'a1',
  nombre: 'soat.pdf',
  instanceId: 't1',
  tramiteId: 'FT1-001',
  placa: 'ABC123',
  docTipo: 'soat',
  docTipoEtiqueta: 'Soat',
  estado: 'cargado',
  reemplazado: false,
  ...o,
});

const crudo = () => ({
  loteId: 'L1',
  estado: 'completado_parcial',
  terminadoEn: '2026-12-11T10:00:00Z',
  expiraEn: '2026-12-18T10:00:00Z',
  resumen: { cargados: 2, noCargados: 1, reemplazados: 1, tramites: 2, tramitesCompletos: 1, tramitesConFaltantes: 1 },
  porTramite: [
    {
      instanceId: 't1',
      tramiteId: 'FT1-001',
      placa: 'ABC123',
      procedureId: 'traspaso',
      cargados: 2,
      noCargados: 1,
      archivosCargados: [archivo(), archivo({ archivoId: 'a2' })],
      archivosNoCargados: [archivo({ archivoId: 'a3', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'No se pudo adjuntar.' })],
      situacion: 'faltan_documentos',
      situacionTexto: 'Faltan documentos',
      faltantes: [
        { docTipo: 'cedula', etiqueta: 'Cédula', obligatorio: true, pendienteEnTramite: false, texto: '' },
        { docTipo: 'prenda', etiqueta: 'Prenda', obligatorio: true, pendienteEnTramite: true, texto: 'Se completa en el trámite.' },
        { docTipo: 'otro', etiqueta: 'Otro', obligatorio: false, pendienteEnTramite: false, texto: '' },
      ],
    },
  ],
  porArchivo: [
    archivo(),
    archivo({ archivoId: 'a2' }),
    archivo({ archivoId: 'a3', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'No se pudo adjuntar.' }),
  ],
});

describe('normalizarResultado (HU 5.7)', () => {
  it('conserva el resumen, los trámites y los archivos del contrato', () => {
    const r = normalizarResultado(crudo())!;
    expect(r.estado).toBe('completado_parcial');
    expect(r.resumen).toEqual({ cargados: 2, noCargados: 1, reemplazados: 1, tramites: 2, tramitesCompletos: 1, tramitesConFaltantes: 1 });
    expect(r.porTramite[0].faltantes).toHaveLength(3);
    expect(r.porArchivo[0].docTipoEtiqueta).toBe('Soat');
    expect(archivosNoCargados(r).map((a) => a.archivoId)).toEqual(['a3']);
  });

  it('sin loteId no hay resultado; un resumen ausente se deriva de los archivos', () => {
    expect(normalizarResultado({})).toBeNull();
    expect(normalizarResultado(null)).toBeNull();
    const c = crudo();
    const r = normalizarResultado({ ...c, resumen: undefined })!;
    expect(r.resumen.cargados).toBe(2);
    expect(r.resumen.noCargados).toBe(1);
  });

  it('solo cuenta como reintentables los fallos técnicos de un lote parcial', () => {
    const r = normalizarResultado(crudo())!;
    expect(cuantosReintentables(r)).toBe(1);
    expect(cuantosReintentables({ ...r, estado: 'completado' })).toBe(0);
    expect(esReintentable({ estado: 'no_cargado', motivoCodigo: 'ya_cargado' })).toBe(false);
    expect(esReintentable({ estado: 'no_cargado', motivoCodigo: 'error_tecnico' })).toBe(true);
    expect(esReintentable({ estado: 'cargado', motivoCodigo: 'error_tecnico' })).toBe(false);
  });

  it('lo pendiente en el trámite dice «Se completa en el trámite.» y los opcionales se marcan', () => {
    const t = normalizarResultado(crudo())!.porTramite[0];
    const l = lineasFaltantes(t);
    expect(l[0]).toMatchObject({ texto: 'Cédula', opcional: false });
    expect(l[1].texto).toBe('Prenda: Se completa en el trámite.');
    expect(l[2].opcional).toBe(true);
  });

  it('el motivo del servidor manda; sin él sale el de la tabla por código', () => {
    expect(textoMotivo({ motivo: 'Texto del servidor', motivoCodigo: 'sin_tipo' })).toBe('Texto del servidor');
    expect(textoMotivo({ motivo: null, motivoCodigo: 'ya_cargado' })).toBe('Ya estaba cargado; no se reemplazó.');
    expect(textoMotivo({ motivo: null, motivoCodigo: 'codigo_nuevo' })).toMatch(/No se pudo cargar/);
  });

  it('textos exactos del recorrido', () => {
    expect(textoTodoCargado(5)).toBe('Se cargaron los 5 documentos.');
    expect(textoTodoCargado(1)).toBe('Se cargó el documento.');
    expect(textoCerrarCarga(8, 3, 0)).toBe('Se cargaron 8 documentos en 3 trámites.');
    expect(textoCerrarCarga(8, 3, 2)).toBe('Se cargaron 8 documentos; 2 no entraron.');
  });
});

describe('avance de confirmación del lote', () => {
  it('lee los contadores de adjuntado solo si el servidor los manda', () => {
    const base = { id: 'L', estado: 'confirmando', avance: { archivosTotal: 10 } };
    expect(normalizarLote(base)!.avance.archivosAdjuntados).toBeUndefined();
    const l = normalizarLote({ ...base, avance: { archivosTotal: 10, archivosAdjuntados: 4, archivosNoCargados: 1, archivosPorConfirmar: 5 } })!;
    expect(l.avance).toMatchObject({ archivosAdjuntados: 4, archivosNoCargados: 1, archivosPorConfirmar: 5 });
  });
});

describe('fuente HTTP · resultado y reintento (HU 5.7)', () => {
  let fetchMock: ReturnType<typeof vi.fn>;
  beforeEach(() => {
    fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);
  });
  afterEach(() => vi.unstubAllGlobals());

  const json = (status: number, body: unknown) =>
    new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

  it('GET /lotes/{id}/resultado con el X-Tenant-Id del Super Admin', async () => {
    fetchMock.mockResolvedValueOnce(json(200, crudo()));
    const r = await fuenteHttpCargaDocumentos.obtenerResultado('L1', undefined, 'tenant-9');
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toContain('/api/v1/tramites/carga-documentos/lotes/L1/resultado');
    expect(new Headers(init.headers).get('X-Tenant-Id')).toBe('tenant-9');
    expect(r.resumen.cargados).toBe(2);
  });

  it('409 resultado_no_disponible y lote_expirado salen como ErrorCargaDocumentos con su código', async () => {
    fetchMock.mockResolvedValueOnce(json(409, { error: 'resultado_no_disponible', detail: 'Aún se está cargando.' }));
    await expect(fuenteHttpCargaDocumentos.obtenerResultado('L1')).rejects.toMatchObject({ status: 409, codigo: 'resultado_no_disponible' });
    fetchMock.mockResolvedValueOnce(json(409, { error: 'lote_expirado' }));
    const e = await fuenteHttpCargaDocumentos.obtenerResultado('L1').catch((x: unknown) => x);
    expect(e).toBeInstanceOf(ErrorCargaDocumentos);
    expect((e as ErrorCargaDocumentos).codigo).toBe('lote_expirado');
  });

  it('POST /lotes/{id}/reintentar (202) y 409 lote_no_reintentable', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 202 }));
    await fuenteHttpCargaDocumentos.reintentarLote('L1', 't');
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toContain('/lotes/L1/reintentar');
    expect(init.method).toBe('POST');
    fetchMock.mockResolvedValueOnce(json(409, { error: 'lote_no_reintentable' }));
    await expect(fuenteHttpCargaDocumentos.reintentarLote('L1')).rejects.toMatchObject({ codigo: 'lote_no_reintentable' });
  });
});
