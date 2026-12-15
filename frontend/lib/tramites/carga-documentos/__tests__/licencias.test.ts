import { describe, expect, it } from 'vitest';
import {
  archivosADesmarcar,
  clasificarLicencias,
  etiquetaBotonLicencias,
  motivoBotonLicencias,
  normalizarResultadoLicencias,
  normalizarRevisionLicencias,
  resolverSeleccionLicencias,
  textoBotonCargarLicencias,
  textoLicenciasAdjuntadas,
  TEXTO_LICENCIAS_QUIPUX,
  TEXTO_LICENCIAS_SIN_ELEGIBLES,
  tituloVentanaLicencias,
  type TramiteLicencia,
} from '../licencias';
import { chipDe, textoMotivo, type ItemRevision } from '../revision';
import { cotejoDeItem, textoAsignadoPor } from '../licencias-fila';

const tr = (i: number, estado = 'entregado'): TramiteLicencia => ({ id: `i-${i}`, referenceNumber: `FT-${i}`, placa: null, vin: null, estado });

const dto = (o: Record<string, unknown> = {}) => ({
  archivoId: 'a1',
  nombre: 'ABC123.pdf',
  tamanoBytes: 2048,
  instanceId: 't1',
  asignadoPor: 'nombre_placa',
  marcado: true,
  marcable: true,
  reemplazar: false,
  motivoCodigo: null,
  motivo: null,
  esError: false,
  cotejo: { parecerLicencia: true, placa: { esperado: 'ABC123', leido: 'ABC123', coincide: true }, vin: { esperado: null, leido: null, coincide: null } },
  conflicto: null,
  ocr: { estado: 'ok', ok: true, mensaje: null },
  puedeElegirTramite: false,
  ...o,
});

const item = (o: Record<string, unknown> = {}): ItemRevision => {
  const rev = normalizarRevisionLicencias({ id: 'L', tramites: [{ instanceId: 't1', id: 'FT-1', placa: 'ABC123', archivos: [dto(o)] }], sinAsignar: [] })!;
  return rev.items.a1!;
};

describe('elegibilidad del botón «Cargar licencias»', () => {
  it('solo Entregado y Aprobado entran, en cualquier mayúscula', () => {
    const r = resolverSeleccionLicencias([tr(1), tr(2, 'Aprobado'), tr(3, 'rechazado'), tr(4, 'preasignacion')]);
    expect(r.entran.map((t) => t.id)).toEqual(['i-1', 'i-2']);
    expect(r.noElegibles).toBe(2);
    expect(r.excedidos).toBe(0);
  });

  it('el tope es de 100 trámites y el resto cuenta como excedido', () => {
    const r = resolverSeleccionLicencias(Array.from({ length: 105 }, (_, i) => tr(i)));
    expect(r.entran).toHaveLength(100);
    expect(r.excedidos).toBe(5);
  });

  it('etiqueta: «(N de M)» solo cuando hay no elegibles', () => {
    expect(etiquetaBotonLicencias(3, 3)).toBe('Cargar licencias');
    expect(etiquetaBotonLicencias(2, 5)).toBe('Cargar licencias (2 de 5)');
  });

  it('motivos: Quipux manda; sin elegibles conocidos explica; desconocidos no bloquea', () => {
    expect(motivoBotonLicencias({ quipux: true, marcadosConocidos: true, elegibles: 3 })).toBe(TEXTO_LICENCIAS_QUIPUX);
    expect(motivoBotonLicencias({ quipux: false, marcadosConocidos: true, elegibles: 0 })).toBe(TEXTO_LICENCIAS_SIN_ELEGIBLES);
    expect(motivoBotonLicencias({ quipux: false, marcadosConocidos: false, elegibles: 0 })).toBeNull();
    expect(motivoBotonLicencias({ quipux: false, marcadosConocidos: true, elegibles: 1 })).toBeNull();
  });

  it('textos de la ventana', () => {
    expect(tituloVentanaLicencias(1)).toBe('Cargar licencias · 1 trámite');
    expect(tituloVentanaLicencias(4)).toBe('Cargar licencias · 4 trámites');
  });
});

describe('clasificarLicencias', () => {
  const pdf = (n: string, size = 10) => new File([new Uint8Array(size)], n, { type: 'application/pdf' });
  it('acepta PDF y rechaza lo demás con su texto', () => {
    const r = clasificarLicencias([pdf('a.pdf'), new File(['x'], 'foto.jpg', { type: 'image/jpeg' })], []);
    expect(r.aceptados).toHaveLength(1);
    expect(r.errores).toEqual(['foto.jpg: solo se admite PDF.']);
  });
  it('rechaza lo que pesa más de 20 MB, lo vacío y lo ya añadido', () => {
    const grande = pdf('grande.pdf', 21 * 1024 * 1024);
    const r = clasificarLicencias([grande, pdf('vacio.pdf', 0), pdf('a.pdf')], [pdf('a.pdf')]);
    expect(r.aceptados).toHaveLength(0);
    expect(r.errores).toEqual(['grande.pdf: pesa más de 20 MB.', 'vacio.pdf: el archivo está vacío.', 'a.pdf: ya lo añadiste.']);
  });
});

describe('normalizarRevisionLicencias', () => {
  it('lleva la revisión al modelo de la compañía con lo propio en `licencia`', () => {
    const rev = normalizarRevisionLicencias({
      id: 'L1',
      ocrHabilitado: true,
      tramites: [
        { instanceId: 't1', id: 'FT-1', placa: 'ABC123', vin: 'V1', licenciaVigente: { nombreArchivo: 'vieja.pdf', origen: 'externo', reemplazable: true }, archivos: [dto()] },
        { instanceId: 't2', id: 'FT-2', placa: 'DEF456', archivos: [] },
      ],
      sinAsignar: [dto({ archivoId: 'a9', nombre: 'raro.pdf', instanceId: null, asignadoPor: 'ninguno', marcado: false, marcable: true, motivoCodigo: 'sin_tramite', puedeElegirTramite: true })],
    })!;
    expect(rev.tramites).toHaveLength(2);
    expect(rev.tramites[0]!.licenciaVigente).toEqual({ nombreArchivo: 'vieja.pdf', origen: 'externo', reemplazable: true });
    expect(rev.tramites[0]!.archivoIds).toEqual(['a1']);
    expect(rev.orden).toEqual(['a1', 'a9']);
    expect(rev.items.a9!.puedeElegirTramite).toBe(true);
    expect(rev.items.a9!.instanceId).toBeNull();
    expect(rev.items.a1!.licencia?.asignadoPor).toBe('nombre_placa');
    expect(rev.items.a1!.puedeElegirTipo).toBe(false);
  });

  it('el conflicto «ya tiene una» es siempre reemplazable (también la de FLITO o la de la compañía)', () => {
    const it = item({ motivoCodigo: 'ya_cargado', marcado: false, conflicto: { tipo: 'licencia', nombreArchivoVigente: 'vieja.pdf', origen: 'externo', reemplazable: true } });
    expect(it.conflicto).toEqual({ adjuntoId: '', nombreArchivo: 'vieja.pdf', esFlito: false, reemplazable: true });
    expect(it.licencia?.origenVigente).toBe('externo');
  });

  it('sin id no hay revisión', () => {
    expect(normalizarRevisionLicencias({})).toBeNull();
  });
});

describe('una licencia por trámite', () => {
  const rev = normalizarRevisionLicencias({
    id: 'L',
    tramites: [
      { instanceId: 't1', id: 'FT-1', archivos: [dto({ archivoId: 'x', nombre: 'x.pdf', marcado: true }), dto({ archivoId: 'y', nombre: 'y.pdf', marcado: false, motivoCodigo: 'repetida' })] },
      { instanceId: 't2', id: 'FT-2', archivos: [dto({ archivoId: 'z', instanceId: 't2', marcado: true })] },
    ],
  })!;
  it('marcar una desmarca la otra marcada del MISMO trámite', () => {
    expect(archivosADesmarcar(rev.items, 'y', true).map((i) => i.archivoId)).toEqual(['x']);
  });
  it('desmarcar no arrastra a nadie y otros trámites no se tocan', () => {
    expect(archivosADesmarcar(rev.items, 'y', false)).toEqual([]);
    expect(archivosADesmarcar(rev.items, 'z', true)).toEqual([]);
  });
});

describe('chip y texto de cada caso (§5.3)', () => {
  const caso = (o: Record<string, unknown>, ocr = true) => {
    const i = item(o);
    const chip = chipDe(i, ocr);
    return { chip, texto: textoMotivo(i, chip) };
  };

  it('asignada y el OCR confirma → «Coincide» (éxito), sin texto', () => {
    expect(caso({})).toEqual({ chip: { label: 'Coincide', tone: 'success' }, texto: '' });
  });
  it('OCR caído → «OCR no disponible» y se carga sin validar', () => {
    const r = caso({ ocr: { estado: 'error', ok: false, mensaje: null }, cotejo: null });
    expect(r.chip).toEqual({ label: 'OCR no disponible', tone: 'warning' });
    expect(r.texto).toBe('No pudimos leer el documento: se carga sin validar. Ábrelo con «Ver» si quieres comprobarlo.');
  });
  it('OCR apagado → «OCR apagado»', () => {
    const r = caso({ cotejo: null }, false);
    expect(r.chip).toEqual({ label: 'OCR apagado', tone: 'neutral' });
    expect(r.texto).toBe('OCR apagado: se asigna por el nombre.');
  });
  it('ya tiene una → chip neutro y sin texto (lo dice el bloque del conflicto)', () => {
    const r = caso({ motivoCodigo: 'ya_cargado', marcado: false, motivo: 'Este trámite ya tiene una licencia. Márcala para reemplazarla.' });
    expect(r.chip).toEqual({ label: 'Ya tiene una', tone: 'neutral' });
    expect(r.texto).toBe('');
  });
  it('otro vehículo → rojo con el texto del servidor', () => {
    const r = caso({
      motivoCodigo: 'otro_vehiculo',
      marcado: false,
      motivo: 'Revisa que sea la licencia de este trámite. Márcala solo si está bien.',
      cotejo: { parecerLicencia: true, placa: { esperado: 'ABC123', leido: 'XYZ789', coincide: false }, vin: { esperado: null, leido: null, coincide: null } },
    });
    expect(r.chip).toEqual({ label: 'Otro vehículo', tone: 'danger' });
    expect(r.texto).toBe('Revisa que sea la licencia de este trámite. Márcala solo si está bien.');
  });
  it('un carácter distinto (0 por O) → «Revisar» en aviso', () => {
    const r = caso({
      motivoCodigo: 'otro_vehiculo',
      marcado: false,
      motivo: 'Revisa que sea la licencia de este trámite. Márcala solo si está bien.',
      cotejo: { parecerLicencia: true, placa: { esperado: 'ABC123', leido: 'ABC123', coincide: true }, vin: { esperado: 'V0N', leido: 'VON', coincide: false } },
    });
    expect(r.chip).toEqual({ label: 'Revisar', tone: 'warning' });
    expect(r.texto).toBe('La placa o el VIN coinciden salvo un carácter: puede ser un error de lectura. Compruébalo.');
  });
  it('no parece licencia → rojo', () => {
    const r = caso({ motivoCodigo: 'no_es_licencia', marcado: false, motivo: 'El documento NO parece una Licencia de Tránsito. Márcalo solo si está bien.' });
    expect(r.chip).toEqual({ label: 'No parece licencia', tone: 'danger' });
    expect(r.texto).toMatch(/NO parece una Licencia/);
  });
  it('sin asignar → aviso con «Elígelo en la lista y márcala»', () => {
    const r = caso({ motivoCodigo: 'sin_tramite', instanceId: null, marcado: false, asignadoPor: 'ninguno', motivo: 'No supimos de qué trámite es. Elígelo en la lista y márcala.' });
    expect(r.chip).toEqual({ label: 'Sin asignar', tone: 'warning' });
    expect(r.texto).toMatch(/Elígelo en la lista/);
  });
  it('repetida → aviso con «Marca el que sirve»', () => {
    const r = caso({ motivoCodigo: 'repetida', marcado: false, motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.' });
    expect(r.chip).toEqual({ label: 'Repetida', tone: 'warning' });
    expect(r.texto).toBe('Subiste dos archivos para este trámite. Marca el que sirve.');
  });
  it('documento dañado → «No se pudo leer» (rojo)', () => {
    const r = caso({ motivoCodigo: 'archivo_corrupto', esError: true, marcable: false, marcado: false, motivo: 'El archivo está dañado o vacío. Quítalo y sube otro.' });
    expect(r.chip).toEqual({ label: 'No se pudo leer', tone: 'danger' });
  });
  it('estado ya no válido → «No admite licencia»', () => {
    expect(caso({ motivoCodigo: 'estado_invalido', marcable: false, marcado: false }).chip).toEqual({ label: 'No admite licencia', tone: 'danger' });
  });
});

describe('«Se asignó por…» y cotejo', () => {
  it('textos exactos por origen', () => {
    expect(textoAsignadoPor('nombre_id')).toBe('Por el ID en el nombre');
    expect(textoAsignadoPor('nombre_placa')).toBe('Por la placa en el nombre');
    expect(textoAsignadoPor('nombre_vin')).toBe('Por el VIN en el nombre');
    expect(textoAsignadoPor('ocr_placa')).toBe('Por la placa leída en el documento');
    expect(textoAsignadoPor('ocr_vin')).toBe('Por el VIN leído en el documento');
    expect(textoAsignadoPor('manual')).toBe('Elegido por ti');
    expect(textoAsignadoPor('ninguno')).toBe('');
  });
  it('el cotejo difiere con placa distinta y no existe si el OCR no leyó nada', () => {
    const i = item({ cotejo: { parecerLicencia: true, placa: { esperado: 'ABC123', leido: 'XYZ789', coincide: false }, vin: { esperado: null, leido: null, coincide: null } } });
    expect(cotejoDeItem(i)?.difiere).toBe(true);
    expect(cotejoDeItem(item({ cotejo: null }))).toBeNull();
  });
});

describe('textos de cierre', () => {
  it('botón de cargar', () => {
    expect(textoBotonCargarLicencias(0, 0)).toBe('Marca al menos una licencia');
    expect(textoBotonCargarLicencias(1, 0)).toBe('Cargar 1 licencia');
    expect(textoBotonCargarLicencias(3, 1)).toBe('Cargar 3 licencias (1 reemplazo)');
  });
  it('resultado: «N licencias adjuntadas. Los trámites siguen en su estado.»', () => {
    expect(textoLicenciasAdjuntadas(4)).toBe('4 licencias adjuntadas. Los trámites siguen en su estado.');
    expect(textoLicenciasAdjuntadas(1)).toBe('1 licencia adjuntada. Los trámites siguen en su estado.');
  });
  it('normaliza el resultado con el resultado por trámite', () => {
    const r = normalizarResultadoLicencias({
      loteId: 'L',
      estado: 'completado_parcial',
      resumen: { cargados: 2, noCargados: 1, reemplazados: 1, tramites: 3 },
      porTramite: [
        { instanceId: 't1', tramiteId: 'FT-1', placa: 'A', resultado: 'adjuntada', archivos: [{ archivoId: 'a', nombre: 'a.pdf', estado: 'cargado' }] },
        { instanceId: 't2', tramiteId: 'FT-2', placa: 'B', resultado: 'reemplazada', archivos: [{ archivoId: 'b', nombre: 'b.pdf', estado: 'cargado', reemplazado: true }] },
        { instanceId: 't3', tramiteId: 'FT-3', placa: 'C', resultado: 'no_cargada', archivos: [{ archivoId: 'c', nombre: 'c.pdf', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'Falló la subida. Inténtalo de nuevo.' }] },
      ],
      porArchivo: [],
    })!;
    expect(r.porTramite.map((t) => t.resultadoLicencia)).toEqual(['adjuntada', 'reemplazada', 'no_cargada']);
    expect(r.resumen).toMatchObject({ cargados: 2, noCargados: 1, reemplazados: 1, tramites: 3 });
    expect(r.porTramite[2]!.archivosNoCargados[0]!.motivo).toBe('Falló la subida. Inténtalo de nuevo.');
  });
});

describe('lote de licencias en lote.ts', () => {
  it('normalizarLote conserva el tipo de licencias y deja el de documentos sin él', async () => {
    const { normalizarLote, tituloTarjeta } = await import('../lote');
    expect(normalizarLote({ id: 'a', estado: 'analizando', tipo: 'licencias_ot' })?.tipo).toBe('licencias_ot');
    expect(normalizarLote({ id: 'a', estado: 'analizando', tipo: 'documentos' })?.tipo).toBeUndefined();
    expect(tituloTarjeta(3, 'licencias_ot')).toBe('Carga de licencias · 3 trámites');
    expect(tituloTarjeta(3)).toBe('Carga de documentos · 3 trámites');
  });
});

describe('ajustes de la prueba en Chrome', () => {
  it('motivos del resultado en palabras de resultado, sin «marca…»', async () => {
    const { motivoResultadoLicencia, textoAvanceLicencias, reconciliarRepetidas } = await import('../licencias');
    expect(motivoResultadoLicencia({ motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.', motivoCodigo: 'repetida' })).toBe('había dos licencias para este trámite.');
    expect(motivoResultadoLicencia({ motivo: null, motivoCodigo: 'otro_codigo' })).toBeNull();
    expect(textoAvanceLicencias(0, 5)).toBe('0 de 5 licencias');
    expect(textoAvanceLicencias(0, 1)).toBe('0 de 1 licencia');
    expect(typeof reconciliarRepetidas).toBe('function');
  });
});
