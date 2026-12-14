import { describe, expect, it } from 'vitest';
import {
  aplicarDecision,
  cambioDeMarcado,
  chipDe,
  mensajeErrorRevision,
  esDudosoPorRevisar,
  esMarcableEnBloque,
  nombreNoCoincideConTipo,
  nombreCortoTipo,
  textoYaCompleto,
  textoConflictoPorDescarte,
  tipoAsignadoPorDescarte,
  textoPorRevisarUnoAUno,
  tipoPorNombre,
  esMensajeOcrTrivial,
  etiquetaTipoDocumento,
  estadoCompletoTramite,
  nombreTipoTramite,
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
        {
          instanceId: 't1',
          id: 'FT1-1',
          placa: 'ABC123',
          procedureId: 'traspaso',
          editable: true,
          faltantes: [],
          opcionesTipo: [],
          avisos: [{ codigo: 'prenda_sin_decision', mensaje: 'Falta la prenda' }],
          archivos: [item({ archivoId: 'a1' }), item({ archivoId: 'a2' })],
        },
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
    [
      {
        ocrStatus: 'rejected',
        motivoCodigo: 'ocr_no_coincide',
        marcado: false,
        motivo: 'la placa del documento es XYZ789, no ABC123',
      },
      'No coincide',
      'danger',
    ],
    [
      { ocrStatus: null, ocr: { estado: 'error', ok: false, mensaje: null } },
      'OCR no disponible',
      'warning',
    ],
    [
      { motivoCodigo: 'sin_tipo', docTipo: null, marcado: false, marcable: false },
      'Sin asignar',
      'warning',
    ],
    [{ motivoCodigo: 'ya_cargado', marcado: false }, 'Ya tiene uno', 'neutral'],
    [
      { motivoCodigo: 'ya_cargado_flito', marcado: false, marcable: false },
      'No reemplazable',
      'neutral',
    ],
    [{ motivoCodigo: 'ocr_varios_documentos', marcado: false }, '¿Tipo correcto?', 'warning'],
    [
      { motivoCodigo: 'archivo_corrupto', esError: true, marcado: false, marcable: false },
      'No se pudo leer',
      'danger',
    ],
    [
      { motivoCodigo: 'carpeta_no_seleccionada', instanceId: null },
      'Trámite no seleccionado',
      'danger',
    ],
  ];
  it.each(casos)('%j → %s', (over, label, tone) => {
    const c = chipDe(item(over), true);
    expect(c).toEqual({ label, tone });
  });
  it('OCR apagado y tipo sin OCR', () => {
    expect(chipDe(item({ ocrStatus: 'skipped' }), false).label).toBe('OCR apagado');
    expect(
      chipDe(
        item({ ocrStatus: 'skipped' }),
        true,
        [],
        [
          {
            docTipo: 'soat',
            label: 'SOAT',
            obligatorio: true,
            cargableEnLote: true,
            motivoNoCargable: null,
            tieneOcr: false,
          },
        ],
      ).label,
    ).toBe('Sin OCR');
  });
  it('bolsa: «Se agrega»', () => {
    const c = chipDe(item({ docTipo: 'otro', ocrStatus: null }), true, [
      { docTipo: 'otro', label: 'Otro documento', obligatorio: false, esBolsa: true },
    ]);
    expect(c.label).toBe('Se agrega');
  });
  it('el motivo del servidor manda; «No coincide» marcado avisa que se cargará igual', () => {
    const i = item({
      motivoCodigo: 'ocr_no_coincide',
      motivo: 'la placa del documento es XYZ789, no ABC123',
      marcado: true,
    });
    expect(textoMotivo(i, chipDe(i, true))).toContain('Se cargará aunque no coincide.');
    const v = item();
    // Con «OCR válido» no se escribe ninguna línea de motivo: el chip ya lo dice.
    expect(textoMotivo(v, chipDe(v, true))).toBe('');
  });
  it('el «ok» del OCR no se muestra aunque el servidor lo mande, con OCR válido', () => {
    const v = item({
      ocrStatus: 'verified',
      ocr: { ok: true, estado: 'ok', mensaje: 'ok' } as ItemRevision['ocr'],
    });
    expect(textoMotivo(v, chipDe(v, true))).toBe('');
  });
  it('el mensaje crudo del OCR solo sale si es dudoso y no es trivial', () => {
    const dudoso = item({
      ocrStatus: 'skipped',
      ocr: {
        ok: false,
        estado: 'error',
        mensaje: 'El documento está borroso',
      } as ItemRevision['ocr'],
    });
    expect(textoMotivo(dudoso, chipDe(dudoso, true))).toBe('El documento está borroso');
    const trivial = item({
      ocrStatus: 'skipped',
      ocr: { ok: false, estado: 'error', mensaje: 'OK' } as ItemRevision['ocr'],
    });
    expect(textoMotivo(trivial, chipDe(trivial, true))).toBe(
      'OCR no disponible: se carga sin validar.',
    );
    const valido = item({
      ocrStatus: 'verified',
      ocr: { ok: true, estado: 'ok', mensaje: 'Coincide con la placa' } as ItemRevision['ocr'],
    });
    expect(textoMotivo(valido, chipDe(valido, true))).toBe('');
  });
  it('mensajes triviales del OCR', () => {
    for (const m of ['', '  ', 'ok', 'OK.', 'Válido', 'valid', 'success', 'abc', null, undefined])
      expect(esMensajeOcrTrivial(m)).toBe(true);
    expect(esMensajeOcrTrivial('La placa no coincide')).toBe(false);
  });
  it('el nombre del tipo de trámite sale del catálogo, nunca el código crudo', () => {
    expect(nombreTipoTramite('MATRICULA_NUEVA')).toBe('Matrícula inicial');
    expect(nombreTipoTramite('TRASPASO_STANDARD')).toBe('Traspaso');
    expect(nombreTipoTramite('canonical-blindaje')).toBe('Blindaje');
    expect(nombreTipoTramite('TIPO_RARO_NUEVO')).toBe('Tipo raro nuevo');
    expect(nombreTipoTramite('traspaso')).toBe('Traspaso');
    expect(nombreTipoTramite('')).toBe('');
    expect(nombreTipoTramite('3f2b8c1e-aaaa-bbbb-cccc-1234567890ab')).toBe('');
  });
});

describe('decisiones y contadores', () => {
  it('marcar un «ya cargado» reemplazable manda reemplazar; si no, solo incluir', () => {
    const c = item({
      conflicto: { adjuntoId: 'x', nombreArchivo: 'v.pdf', esFlito: false, reemplazable: true },
    });
    expect(cambioDeMarcado(c, true)).toEqual({ incluir: true, reemplazar: true });
    expect(cambioDeMarcado(item(), true)).toEqual({ incluir: true });
  });
  it('elegir tipo en un «sin tipo» lo desbloquea y asignar trámite lo desmarca', () => {
    const sin = item({
      docTipo: null,
      marcado: false,
      marcable: false,
      motivoCodigo: 'sin_tipo',
      motivo: 'x',
    });
    const r = aplicarDecision(sin, { docTipo: 'soat', incluir: true });
    expect(r).toMatchObject({
      docTipo: 'soat',
      marcado: true,
      marcable: true,
      motivoCodigo: null,
      origenTipo: 'manual',
    });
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
    expect(r).toMatchObject({
      archivosTotal: 4,
      marcados: 2,
      desmarcados: 2,
      sinAsignar: 1,
      conError: 1,
      reemplazos: 1,
      tramitesConMarcados: 2,
    });
    expect(r).toMatchObject({ archivosTotal: 4, marcados: 2, desmarcados: 2, sinAsignar: 1, conError: 1, reemplazos: 1, tramitesConMarcados: 2 });
  });
  it('textos del botón', () => {
    expect(textoBotonCargar(1, 0)).toBe('Cargar 1 documento');
    expect(textoBotonCargar(5, 2)).toBe('Cargar 5 documentos (2 reemplazos)');
  });
  it('error: el texto del servidor manda; sin él, el del código', () => {
    expect(
      mensajeErrorRevision(
        { status: 400, codigo: 'decision_tipo_invalido', message: 'El tipo no aplica.' },
        'x',
      ),
    ).toBe('El tipo no aplica.');
    expect(
      mensajeErrorRevision({ status: 409, codigo: 'lote_expirado', message: 'Error 409' }, 'x'),
    ).toContain('caducó');
    expect(
      mensajeErrorRevision({ status: 0, codigo: null, message: 'Sin conexión' }, 'por defecto'),
    ).toBe('por defecto');
  });
});

describe('ajustes de usabilidad', () => {
  const tr = (o: Record<string, unknown> = {}) =>
    normalizarRevision({
      id: 'L',
      tramites: [{ instanceId: 't1', id: 'FT1', opcionesTipo: [], faltantes: [], archivos: [], ...o }],
    })!.tramites[0]!;

  it('etiquetaTipoDocumento: opciones, faltantes, otro trámite, catálogo y humanizado; nunca el código crudo', () => {
    const con = tr({ opcionesTipo: [{ docTipo: 'soat', label: 'SOAT' }] });
    expect(etiquetaTipoDocumento('soat', con)).toBe('SOAT');
    const otro = tr({ instanceId: 't2', faltantes: [{ docTipo: 'aduana', label: 'Certificado de Aduana / Declaración de Importación', obligatorio: false }] });
    expect(etiquetaTipoDocumento('aduana', tr(), [otro])).toBe('Certificado de Aduana / Declaración de Importación');
    expect(etiquetaTipoDocumento('aduana', tr())).toBe('Declaración de importación');
    expect(etiquetaTipoDocumento('tipo_raro', tr())).toBe('Tipo Raro');
    // una opción cuya etiqueta es el propio código no cuenta como etiqueta
    expect(etiquetaTipoDocumento('tipo_raro', tr({ opcionesTipo: [{ docTipo: 'tipo_raro' }] }))).toBe('Tipo Raro');
  });

  it('textoMotivo: varios documentos accionable; ya cargado no se repite; no coincide añade qué hacer', () => {
    const chip = { label: 'x', tone: 'warning' as const };
    expect(textoMotivo(item({ motivoCodigo: 'ocr_varios_documentos', motivo: 'otro' }), chip)).toBe(
      'Parece traer varios documentos en un PDF. Ábrelo con «Ver» y confirma el tipo a la derecha antes de marcarlo.',
    );
    const conflicto = { adjuntoId: 'a', nombreArchivo: 'v.pdf', esFlito: false, reemplazable: true };
    expect(textoMotivo(item({ motivoCodigo: 'ya_cargado', motivo: 'Ya tiene este documento. Márcalo para reemplazarlo.', conflicto, marcado: false }), chip)).toBe('');
    expect(textoMotivo(item({ motivoCodigo: 'ocr_no_coincide', marcado: false, motivo: 'La placa o el VIN del documento no coincide con el trámite. Revísalo.' }), chip)).toBe(
      'La placa o el VIN del documento no coincide con el trámite. Márcalo solo si está bien.',
    );
    expect(textoMotivo(item({ motivoCodigo: 'sin_tipo', marcado: false, docTipo: null, motivo: 'No pudimos saber el tipo de este documento.' }), chip)).toBe(
      'No pudimos saber el tipo de este documento. Elige el tipo en la lista y márcalo.',
    );
  });

  it('textoBotonCargar con 0 marcados', () => {
    expect(textoBotonCargar(0, 0)).toBe('Marca al menos un documento');
    expect(textoBotonCargar(2, 1)).toBe('Cargar 2 documentos (1 reemplazo)');
  });

  it('estadoCompletoTramite y esMarcableEnBloque', () => {
    const f = { docTipo: 'soat', label: 'SOAT', obligatorio: true };
    expect(estadoCompletoTramite(tr(), [])).toBe('ya_completo');
    const t = tr({ faltantes: [f] });
    expect(estadoCompletoTramite(t, [item({ marcado: false })])).toBe('faltan');
    expect(estadoCompletoTramite(t, [item({ marcado: true })])).toBe('completo');
    expect(esMarcableEnBloque(item({ marcado: false }))).toBe(true);
    expect(esMarcableEnBloque(item({ marcable: false }))).toBe(false);
    expect(esMarcableEnBloque(item({ docTipo: null }))).toBe(false);
    expect(esMarcableEnBloque(item({ instanceId: null }))).toBe(false);
    expect(esMarcableEnBloque(item({ motivoCodigo: 'ya_cargado', conflicto: { adjuntoId: 'a', nombreArchivo: 'v', esFlito: false, reemplazable: true } }))).toBe(false);
  });
});

describe('ajustes de la revisión (Épica #14676)', () => {
  it('«Marcar todos» no incluye lo que tiene motivo de revisión', () => {
    expect(esMarcableEnBloque(item({ marcado: false, motivoCodigo: 'ocr_varios_documentos' }))).toBe(false);
    expect(esMarcableEnBloque(item({ marcado: false, motivoCodigo: 'ocr_no_coincide' }))).toBe(false);
    expect(esDudosoPorRevisar(item({ marcado: false, motivoCodigo: 'ocr_varios_documentos' }))).toBe(true);
    expect(esDudosoPorRevisar(item({ marcado: true, motivoCodigo: 'ocr_varios_documentos' }))).toBe(false);
    expect(esDudosoPorRevisar(item({ marcado: false }))).toBe(false);
  });

  it('textoPorRevisarUnoAUno', () => {
    expect(textoPorRevisarUnoAUno(1)).toBe('1 por revisar uno a uno');
    expect(textoPorRevisarUnoAUno(3)).toBe('3 por revisar uno a uno');
  });

  const tipos = [
    { docTipo: 'soat', label: 'SOAT', esBolsa: false },
    { docTipo: 'contrato_leasing', label: 'Contrato de Leasing', esBolsa: false },
    { docTipo: 'certificado_aduana', label: 'Certificado de Aduana / Declaración de Importación', esBolsa: false },
    { docTipo: 'certificado_dijin', label: 'Certificado Dijin o Policía', esBolsa: false },
    { docTipo: 'otro', label: 'Otro', esBolsa: true },
  ];

  it('nombre que coincide con el tipo: sin aviso', () => {
    expect(tipoPorNombre('ABC123_SOAT (1).pdf', tipos)).toBe('soat');
    expect(nombreNoCoincideConTipo({ nombre: 'soat.pdf', docTipo: 'soat' }, { opcionesTipo: tipos.map((t) => ({ ...t, obligatorio: false })), faltantes: [] })).toBe(false);
  });

  it('nombre distinto del tipo elegido: avisa (por etiqueta)', () => {
    expect(tipoPorNombre('Contrato de Leasing.pdf', tipos)).toBe('contrato_leasing');
    expect(
      nombreNoCoincideConTipo({ nombre: 'Contrato de Leasing.pdf', docTipo: 'certificado_aduana' }, { opcionesTipo: tipos.map((t) => ({ ...t, obligatorio: false })), faltantes: [] }),
    ).toBe(true);
  });

  it('nombre genérico: no avisa', () => {
    expect(tipoPorNombre('scan_001.pdf', tipos)).toBeNull();
    expect(tipoPorNombre('otro_documento.pdf', tipos)).toBeNull();
    expect(tipoPorNombre('otro.pdf', tipos)).toBe('otro');
    expect(nombreNoCoincideConTipo({ nombre: 'scan.pdf', docTipo: 'soat' }, { opcionesTipo: tipos.map((t) => ({ ...t, obligatorio: false })), faltantes: [] })).toBe(false);
  });

  it('nombre ambiguo: no avisa', () => {
    expect(tipoPorNombre('soat cedula.pdf', [tipos[0]!, { docTipo: 'cedula', label: 'Cédula', esBolsa: false }])).toBeNull();
    expect(tipoPorNombre('soat contrato de leasing.pdf', [tipos[0]!, tipos[1]!])).toBe('contrato_leasing');
  });

  it('tildes y mayúsculas', () => {
    expect(tipoPorNombre('CERTIFICADO DIJIN O POLICÍA.PDF', tipos)).toBe('certificado_dijin');
    expect(tipoPorNombre('Certificado de Aduana / Declaración de Importación.pdf', tipos)).toBe('certificado_aduana');
  });

  describe('trámite completo (solo «aduana» como opción)', () => {
    const completo = { opcionesTipo: [{ docTipo: 'aduana', label: 'Declaración de importación', obligatorio: false, esBolsa: false }], faltantes: [] };
    const avisa = (nombre: string) => nombreNoCoincideConTipo({ nombre, docTipo: 'aduana' }, completo);
    it('avisa con el catálogo global', () => {
      expect(avisa('factura_venta.pdf')).toBe(true);
    });
    it('no avisa si el nombre coincide o no hay tipo en el catálogo', () => {
      expect(avisa('Certificado de Aduana.pdf')).toBe(false);
      expect(avisa('Contrato de Leasing.pdf')).toBe(false);
      expect(avisa('Escrituras renting.pdf')).toBe(false);
    });
    it('usa los tipos de los demás trámites de la carga', () => {
      const otro = { opcionesTipo: [{ docTipo: 'contrato_leasing', label: 'Contrato de Leasing', obligatorio: false, esBolsa: false }], faltantes: [] };
      expect(nombreNoCoincideConTipo({ nombre: 'Contrato de Leasing.pdf', docTipo: 'aduana' }, completo, [otro])).toBe(true);
    });
  });
});


describe('tipoAsignadoPorDescarte · tipo sin evidencia', () => {
  const tramite = {
    opcionesTipo: [{ docTipo: 'certificado_aduana', label: 'Certificado de Aduana / Declaración de Importación', obligatorio: false, esBolsa: false }],
    faltantes: [],
  };
  const base = { docTipo: 'certificado_aduana', origenTipo: 'nombre' as const, ocrStatus: null };
  it('nombre que no dice el tipo y sin OCR: por descarte', () => {
    expect(tipoAsignadoPorDescarte({ ...base, nombre: 'Escrituras renting.pdf' }, tramite)).toBe(true);
  });
  it('el nombre propone el mismo tipo: hay evidencia', () => {
    expect(tipoAsignadoPorDescarte({ ...base, docTipo: 'soat', nombre: 'SOAT vigente.pdf' }, { opcionesTipo: [{ docTipo: 'soat', label: 'SOAT', obligatorio: false, esBolsa: false }], faltantes: [] })).toBe(false);
  });
  it('OCR verificado, origen ocr o decisión manual: hay evidencia', () => {
    expect(tipoAsignadoPorDescarte({ ...base, nombre: 'x.pdf', ocrStatus: 'verified' }, tramite)).toBe(false);
    expect(tipoAsignadoPorDescarte({ ...base, nombre: 'x.pdf', origenTipo: 'ocr' }, tramite)).toBe(false);
    expect(tipoAsignadoPorDescarte({ ...base, nombre: 'x.pdf', origenTipo: 'manual' }, tramite)).toBe(false);
  });
  it('OCR con duda (varios documentos) no es evidencia: caso «Escrituras renting»', () => {
    const it0 = { ...base, nombre: 'Escrituras renting.pdf', origenTipo: 'ocr' as const, ocrStatus: 'verified' as const, motivoCodigo: 'ya_cargado' };
    expect(tipoAsignadoPorDescarte({ ...it0, ocr: { estado: 'ok', ok: true, mensaje: 'Parece traer varios documentos.' } }, tramite)).toBe(true);
    expect(tipoAsignadoPorDescarte({ ...it0, ocr: { estado: 'ok', ok: true, mensaje: null }, ocrReason: 'Parece traer varios documentos.' }, tramite)).toBe(true);
    expect(tipoAsignadoPorDescarte({ ...it0, ocr: { estado: 'ok', ok: true, mensaje: null } }, tramite)).toBe(false);
  });
  it('sin tipo no aplica', () => {
    expect(tipoAsignadoPorDescarte({ ...base, docTipo: null, nombre: 'x.pdf' }, tramite)).toBe(false);
  });
});

describe('textos nuevos de la revisión', () => {
  it('nombre corto: lo anterior a « / »', () => {
    expect(nombreCortoTipo('Certificado de Aduana / Declaración de Importación')).toBe('Certificado de Aduana');
    expect(nombreCortoTipo('SOAT')).toBe('SOAT');
  });
  it('cabecera singular y plural', () => {
    expect(textoYaCompleto(1)).toBe('Ya tiene todo lo obligatorio · este documento es extra');
    expect(textoYaCompleto(3)).toBe('Ya tiene todo lo obligatorio · estos documentos son extra');
  });
  it('pregunta por descarte', () => {
    expect(textoConflictoPorDescarte('Certificado de Aduana', 'a.pdf')).toBe(
      '¿Es un Certificado de Aduana? El trámite ya tiene uno (“a.pdf”). Ábrelo con «Ver» antes de reemplazarlo.',
    );
  });
});
