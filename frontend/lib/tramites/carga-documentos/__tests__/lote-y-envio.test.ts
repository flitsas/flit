import { describe, expect, it, vi } from 'vitest';
import {
  detieneConsulta,
  normalizarLote,
  porcentajeAvance,
  siguienteEspera,
  tituloTarjeta,
  textoAvance,
} from '../lote';
import { enviarLotePorTramite, ErrorEnvioLote } from '../enviar';
import { fuenteSimulada, type FuenteCargaDocumentos } from '../fuente';
import { ErrorCargaDocumentos } from '../zip';

const archivo = (n: string) => new File(['x'], n, { type: 'application/pdf' });

describe('lote (HU 5.4)', () => {
  it('normaliza el lote del contrato y desenvuelve `{ lote }` de POST /lotes', () => {
    const l = normalizarLote({
      lote: { id: 'L1', estado: 'analizando', origen: 'porTramite', totalTramites: 3, avance: { archivosTotal: 100, archivosAnalizados: 35, archivosConError: 5, tramitesTotal: 3, archivosProcesados: 40 } },
    });
    expect(l).toMatchObject({ id: 'L1', estado: 'analizando', totalTramites: 3 });
    expect(l?.avance.archivosProcesados).toBe(40);
    expect(porcentajeAvance(l!)).toBe(40);
    expect(textoAvance(40, 100)).toBe('40 de 100 documentos');
  });

  it('un estado desconocido sigue consultando; los terminales no', () => {
    expect(normalizarLote({ id: 'x', estado: 'raro' })?.estado).toBe('analizando');
    for (const e of ['listo_revision', 'completado', 'completado_parcial', 'fallido', 'cancelado', 'expirado', 'subiendo'] as const) {
      expect(detieneConsulta(e)).toBe(true);
    }
    for (const e of ['en_cola', 'analizando', 'confirmando'] as const) expect(detieneConsulta(e)).toBe(false);
  });

  it('retroceso: crece sin cambios (tope 10 s), se reinicia con cambio y se duplica ante error (tope 30 s)', () => {
    expect(siguienteEspera(3000, 'sin-cambio')).toBe(4500);
    expect(siguienteEspera(9000, 'sin-cambio')).toBe(10000);
    expect(siguienteEspera(9000, 'cambio')).toBe(3000);
    expect(siguienteEspera(20000, 'error')).toBe(30000);
  });

  it('título con singular y plural', () => {
    expect(tituloTarjeta(1)).toBe('Carga de documentos · 1 trámite');
    expect(tituloTarjeta(4)).toBe('Carga de documentos · 4 trámites');
  });
});

describe('enviarLotePorTramite (HU 5.4)', () => {
  const base = (f: Partial<FuenteCargaDocumentos>) => ({
    fuente: { ...fuenteSimulada, ...f } as FuenteCargaDocumentos,
    instanceIds: ['a', 'b'],
    archivos: { a: [archivo('1.pdf'), archivo('2.pdf')], b: [archivo('3.pdf')] },
    claveIdempotencia: 'k',
  });

  it('crea el lote, sube cada archivo a su trámite e inicia, en ese orden', async () => {
    const orden: string[] = [];
    const subirArchivoTramite = vi.fn(async (_l: string, i: string, f: File) => void orden.push(`sube:${i}:${f.name}`));
    const p = base({
      crearLotePorTramite: vi.fn(async () => (orden.push('crea'), { id: 'L9', maxZipMb: null })),
      subirArchivoTramite,
      iniciarLote: vi.fn(async () => void orden.push('inicia')),
    });
    const progreso: number[] = [];
    const id = await enviarLotePorTramite({ ...p, onProgreso: (h) => progreso.push(h) });
    expect(id).toBe('L9');
    expect(orden[0]).toBe('crea');
    expect(orden.at(-1)).toBe('inicia');
    expect(subirArchivoTramite).toHaveBeenCalledTimes(3);
    expect(orden).toEqual(expect.arrayContaining(['sube:a:1.pdf', 'sube:a:2.pdf', 'sube:b:3.pdf']));
    expect(progreso.at(-1)).toBe(3);
  });

  it('si falla una subida cancela el lote, no inicia y da un texto claro', async () => {
    const cancelarLote = vi.fn(async () => undefined);
    const iniciarLote = vi.fn();
    const p = base({
      subirArchivoTramite: vi.fn(async (_l, _i, f) => {
        if (f.name === '2.pdf') throw new ErrorCargaDocumentos(413, 'archivo_muy_grande', 'x');
      }),
      cancelarLote,
      iniciarLote,
    });
    await expect(enviarLotePorTramite(p)).rejects.toThrow('2.pdf pesa más de lo permitido');
    expect(cancelarLote).toHaveBeenCalledWith('lote-simulado', undefined);
    expect(iniciarLote).not.toHaveBeenCalled();
  });

  it('409 lote_activo al crear: conserva el id del lote que ya existe', async () => {
    const p = base({ crearLotePorTramite: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-viejo'); }) });
    const e = await enviarLotePorTramite(p).catch((x) => x);
    expect(e).toBeInstanceOf(ErrorEnvioLote);
    expect(e.loteActivoId).toBe('L-viejo');
    expect(e.message).toContain('Ya tienes una carga de documentos en curso');
  });

  it('sin conexión al crear: texto de red', async () => {
    const p = base({ crearLotePorTramite: vi.fn(async () => { throw new TypeError('Failed to fetch'); }) });
    await expect(enviarLotePorTramite(p)).rejects.toThrow('Revisa tu conexión');
  });
});
