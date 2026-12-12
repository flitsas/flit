import { describe, expect, it } from 'vitest';
import {
  aplicarDecision,
  cambioDeMarcado,
  chipDe,
  mensajeErrorRevision,
  normalizarRevision,
  resumir,
  textoBotonCargar,
  textoMotivo,
  type ItemRevision,
} from '../revision';

export const item = (o: Partial<ItemRevision> = {}): ItemRevision => ({
  archivoId: 'a1',
  nombre: 'soat.pdf',
  tamanoBytes: 2048,
  mimetype: 'application/pdf',
  carpeta: null,
  instanceId: 't1',
  docTipo: 'soat',
  origenTipo: 'nombre',
  marcado: true,
  marcable: true,
  reemplazar: false,
  motivoCodigo: null,
  motivo: null,
  esError: false,
  conflicto: null,
  ocr: null,
  ocrStatus: 'verified',
  ocrReason: null,
  puedeElegirTipo: true,
  puedeElegirTramite: false,
  ...o,
});

describe('normalizarRevision (HU 5.5)', () => {
  it('reparte archivos de trámites y sin asignar en un mapa con orden de llegada', () => {
    const rev = normalizarRevision({
      id: 'L1',
      estado: 'listo_revision',
      ocrHabilitado: false,
      tramites: [
        { instanceId: 't1', id: 'FT1-1', placa: 'ABC123', procedureId: 'traspaso', editable: true, faltantes: [], opcionesTipo: [], avisos: [{ codigo: 'prenda_sin_decision', mensaje: 'Falta la prenda' }], archivos: [item({ archivoId: 'a1' }), item({ archivoId: 'a2' })] },
        { instanceId: 't2', id: 'FT1-2', procedureId: 'traspaso', archivos: [] },
      ],
      sinAsignar: [item({ archivoId: 'a3', instanceId: null })],
    });
    expect(rev?.ocrHabilitado).toBe(false);
    expect(rev?.orden).toEqual(['a1', 'a2', 'a3']);
    expect(rev?.tramites[0]!.archivoIds).toEqual(['a1', 'a2']);
    expect(rev?.tramites[0]!.avisos[0]!.mensaje).toBe('Falta la prenda');
    expect(rev?.tramites[1]!.archivoIds).toEqual([]);
    expect(rev?.items.a3!.instanceId).toBeNull();
  });
  it('sin id de lote no hay revisión', () => expect(normalizarRevision({})).toBeNull());
});

describe('chip y motivo por caso', () => {
  const casos: [Partial<ItemRevision>, string, string][] = [
    [{ ocrStatus: 'verified' }, 'OCR válido', 'success'],
    [{ ocrStatus: 'rejected', motivoCodigo: 'ocr_no_coincide', marcado: false, motivo: 'la placa del documento es XYZ789, no ABC123' }, 'No coincide', 'danger'],
    [{ ocrStatus: null, ocr: { estado: 'error', ok: false, mensaje: null } }, 'OCR no disponible', 'warning'],
    [{ motivoCodigo: 'sin_tipo', docTipo: null, marcado: false, marcable: false }, 'Sin asignar', 'warning'],
    [{ motivoCodigo: 'ya_cargado', marcado: false }, 'Ya cargado', 'warning'],
    [{ motivoCodigo: 'ya_cargado_flito', marcado: false, marcable: false }, 'No reemplazable', 'neutral'],
    [{ motivoCodigo: 'ocr_varios_documentos', marcado: false }, 'Revisar tipo', 'warning'],
    [{ motivoCodigo: 'archivo_corrupto', esError: true, marcado: false, marcable: false }, 'No se pudo leer', 'danger'],
    [{ motivoCodigo: 'carpeta_no_seleccionada', instanceId: null }, 'Trámite no seleccionado', 'danger'],
  ];
  it.each(casos)('%j → %s', (over, label, tone) => {
    const c = chipDe(item(over), true);
    expect(c).toEqual({ label, tone });
  });
  it('OCR apagado y tipo sin OCR', () => {
    expect(chipDe(item({ ocrStatus: 'skipped' }), false).label).toBe('OCR apagado');
    expect(chipDe(item({ ocrStatus: 'skipped' }), true, [], [{ docTipo: 'soat', label: 'SOAT', obligatorio: true, cargableEnLote: true, motivoNoCargable: null, tieneOcr: false }]).label).toBe('Sin OCR');
  });
  it('bolsa: «Se agrega»', () => {
    const c = chipDe(item({ docTipo: 'otro', ocrStatus: null }), true, [{ docTipo: 'otro', label: 'Otro documento', obligatorio: false, esBolsa: true }]);
    expect(c.label).toBe('Se agrega');
  });
  it('el motivo del servidor manda; «No coincide» marcado avisa que se cargará igual', () => {
    const i = item({ motivoCodigo: 'ocr_no_coincide', motivo: 'la placa del documento es XYZ789, no ABC123', marcado: true });
    expect(textoMotivo(i, chipDe(i, true))).toContain('Se cargará aunque no coincide.');
    const v = item();
    expect(textoMotivo(v, chipDe(v, true))).toBe('OCR: coincide con el trámite.');
  });
});

describe('decisiones y contadores', () => {
  it('marcar un «ya cargado» reemplazable manda reemplazar; si no, solo incluir', () => {
    const c = item({ conflicto: { adjuntoId: 'x', nombreArchivo: 'v.pdf', esFlito: false, reemplazable: true } });
    expect(cambioDeMarcado(c, true)).toEqual({ incluir: true, reemplazar: true });
    expect(cambioDeMarcado(item(), true)).toEqual({ incluir: true });
  });
  it('elegir tipo en un «sin tipo» lo desbloquea y asignar trámite lo desmarca', () => {
    const sin = item({ docTipo: null, marcado: false, marcable: false, motivoCodigo: 'sin_tipo', motivo: 'x' });
    const r = aplicarDecision(sin, { docTipo: 'soat', incluir: true });
    expect(r).toMatchObject({ docTipo: 'soat', marcado: true, marcable: true, motivoCodigo: null, origenTipo: 'manual' });
    const t = aplicarDecision(item(), { instanceId: 't2' });
    expect(t).toMatchObject({ instanceId: 't2', marcado: false, docTipo: null });
  });
  it('resumir cuenta marcados, reemplazos, trámites y sin asignar', () => {
    const r = resumir({
      a1: item({ archivoId: 'a1' }),
      a2: item({ archivoId: 'a2', reemplazar: true, instanceId: 't2' }),
      a3: item({ archivoId: 'a3', marcado: false, instanceId: null, docTipo: null }),
      a4: item({ archivoId: 'a4', marcado: false, esError: true }),
    });
    expect(r).toMatchObject({ archivosTotal: 4, marcados: 2, desmarcados: 2, sinAsignar: 1, conError: 1, reemplazos: 1, tramitesConMarcados: 2 });
  });
  it('textos del botón', () => {
    expect(textoBotonCargar(1, 0)).toBe('Cargar 1 documento');
    expect(textoBotonCargar(5, 2)).toBe('Cargar 5 documentos (2 reemplazos)');
  });
  it('error: el texto del servidor manda; sin él, el del código', () => {
    expect(mensajeErrorRevision({ status: 400, codigo: 'decision_tipo_invalido', message: 'El tipo no aplica.' }, 'x')).toBe('El tipo no aplica.');
    expect(mensajeErrorRevision({ status: 409, codigo: 'lote_expirado', message: 'Error 409' }, 'x')).toContain('caducó');
    expect(mensajeErrorRevision({ status: 0, codigo: null, message: 'Sin conexión' }, 'por defecto')).toBe('por defecto');
  });
});
