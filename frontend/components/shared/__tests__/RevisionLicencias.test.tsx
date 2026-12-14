import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { RevisionCargaModal } from '../RevisionCargaModal';
import { ResultadoCargaModal } from '../ResultadoCargaModal';
import { fuenteSimulada, usarFuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente';
import type { FuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente-licencias';
import { recordarMarcadasLicencias, normalizarResultadoLicencias, normalizarRevisionLicencias } from '@/lib/tramites/carga-documentos/licencias';
import type { LoteCarga } from '@/lib/tramites/carga-documentos/lote';

const cotejo = (placa: [string | null, string | null, boolean | null] = ['ABC123', 'ABC123', true], vin: [string | null, string | null, boolean | null] = [null, null, null], parece: boolean | null = true) => ({
  parecerLicencia: parece,
  placa: { esperado: placa[0], leido: placa[1], coincide: placa[2] },
  vin: { esperado: vin[0], leido: vin[1], coincide: vin[2] },
});

const dto = (o: Record<string, unknown> = {}) => ({
  archivoId: 'a1',
  nombre: 'abc123.pdf',
  tamanoBytes: 2048,
  instanceId: 't1',
  asignadoPor: 'nombre_placa',
  marcado: true,
  marcable: true,
  reemplazar: false,
  motivoCodigo: null,
  motivo: null,
  esError: false,
  cotejo: cotejo(),
  conflicto: null,
  ocr: { estado: 'ok', ok: true, mensaje: null },
  puedeElegirTramite: false,
  ...o,
});

// eslint-disable-next-line @typescript-eslint/no-explicit-any
const crudo = (): any => ({
  id: 'L1',
  estado: 'listo_revision',
  tipo: 'licencias_ot',
  ocrHabilitado: true,
  tramites: [
    {
      instanceId: 't1',
      id: 'FT-1',
      placa: 'ABC123',
      archivos: [
        dto(),
        dto({ archivoId: 'a2', nombre: 'otra.pdf', asignadoPor: 'ocr_placa', marcado: false, motivoCodigo: 'otro_vehiculo', motivo: 'Revisa que sea la licencia de este trámite. Márcala solo si está bien.', cotejo: cotejo(['ABC123', 'XYZ789', false]) }),
      ],
    },
    {
      instanceId: 't2',
      id: 'FT-2',
      placa: 'DEF456',
      licenciaVigente: { nombreArchivo: 'vieja.pdf', origen: 'externo', reemplazable: true },
      archivos: [
        dto({ archivoId: 'b1', nombre: 'def456.pdf', instanceId: 't2', cotejo: cotejo(['DEF456', 'DEF456', true]), marcado: false, motivoCodigo: 'ya_cargado', motivo: 'Este trámite ya tiene una licencia. Márcala para reemplazarla.', conflicto: { tipo: 'licencia', nombreArchivoVigente: 'vieja.pdf', origen: 'externo', reemplazable: true } }),
      ],
    },
    {
      instanceId: 't3',
      id: 'FT-3',
      placa: 'GHI789',
      archivos: [
        dto({ archivoId: 'c1', nombre: 'ghi789-a.pdf', instanceId: 't3', marcado: false, motivoCodigo: 'repetida', motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.' }),
        dto({ archivoId: 'c2', nombre: 'ghi789-b.pdf', instanceId: 't3', marcado: false, motivoCodigo: 'repetida', motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.' }),
      ],
    },
    { instanceId: 't4', id: 'FT-4', placa: 'JKL012', archivos: [] },
  ],
  sinAsignar: [
    dto({ archivoId: 'd1', nombre: 'suelto.pdf', instanceId: null, asignadoPor: 'ninguno', marcado: false, motivoCodigo: 'sin_tramite', motivo: 'No supimos de qué trámite es. Elígelo en la lista y márcala.', cotejo: null, puedeElegirTramite: true }),
  ],
});

const usar = (extra: Partial<FuenteLicenciasOt> = {}) => {
  const f = { ...(fuenteSimulada as FuenteLicenciasOt), obtenerRevision: async () => normalizarRevisionLicencias(crudo())!, ...extra };
  usarFuenteLicenciasOt(f);
  return f;
};
afterEach(() => usarFuenteLicenciasOt(fuenteSimulada as FuenteLicenciasOt));

const props = (o = {}) => ({
  loteId: 'L1',
  tipo: 'licencias_ot' as const,
  onVolver: vi.fn(),
  onConfirmado: vi.fn(),
  onCancelar: vi.fn().mockResolvedValue(true),
  cancelando: false,
  errorCancelar: null,
  ...o,
});

describe('Revisión de licencias del OT (HU #15067)', () => {
  it('textos de la variante: ayuda, contador y botón; sin selector de tipo ni «Tipo:»', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    expect(await screen.findByText('abc123.pdf')).toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Revisa antes de cargar' })).toBeInTheDocument();
    expect(screen.getByText(/Marca las licencias que se cargan/)).toBeInTheDocument();
    expect(screen.getByTestId('revision-contador')).toHaveTextContent('1 de 6 licencias marcadas · 1 trámite');
    expect(screen.getByRole('button', { name: 'Cargar 1 licencia' })).toBeEnabled();
    expect(screen.queryByText(/Tipo:/)).toBeNull();
    expect(screen.queryByLabelText(/Elegir tipo/)).toBeNull();
    expect(screen.queryByText('¿Tipo correcto?')).toBeNull();
    expect(screen.queryByTestId('reemplazar-en-todos')).toBeNull();
  });

  it('coincide: chip, «Se asignó por…» y cotejo en una línea', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    const fila = (await screen.findByText('abc123.pdf')).closest('li')!;
    expect(within(fila).getByText('Coincide')).toBeInTheDocument();
    expect(within(fila).getByTestId('asignado-por')).toHaveTextContent('Por la placa en el nombre');
    expect(within(fila).getByTestId('cotejo-coincide')).toHaveTextContent('Placa ABC123 coincide con el trámite');
  });

  it('otro vehículo: desmarcada, cotejo en rojo con lo esperado y lo leído, y qué hacer', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    const fila = (await screen.findByText('otra.pdf')).closest('li')!;
    expect(within(fila).getByRole('checkbox', { name: 'Cargar otra.pdf' })).not.toBeChecked();
    expect(within(fila).getByText('Otro vehículo')).toBeInTheDocument();
    const rojo = within(fila).getByTestId('cotejo-difiere');
    expect(rojo).toHaveTextContent('Placa — el trámite es ABC123 y la licencia dice XYZ789');
    expect(within(fila).getByTestId('asignado-por')).toHaveTextContent('Por la placa leída en el documento');
    expect(within(fila).getByText('Revisa que sea la licencia de este trámite. Márcala solo si está bien.')).toBeInTheDocument();
  });

  it('ya tiene una: «Reemplazar por este» marca y cuenta el reemplazo; «Conservar el actual» deshace', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    const fila = (await screen.findByText('def456.pdf')).closest('li')!;
    expect(within(fila).getByText('Ya tiene una')).toBeInTheDocument();
    expect(within(fila).getByText('Este trámite ya tiene una licencia.')).toBeInTheDocument();
    await userEvent.click(within(fila).getByRole('button', { name: 'Reemplazar por este' }));
    expect(within(fila).getByRole('checkbox', { name: 'Cargar def456.pdf' })).toBeChecked();
    expect(within(fila).getByText('Se reemplazará “vieja.pdf” por este archivo.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cargar 2 licencias (1 reemplazo)' })).toBeEnabled();
    expect(within(fila).getByRole('button', { name: 'Conservar el actual' })).toBeInTheDocument();
    await waitFor(() => expect(guardar).toHaveBeenCalled());
    expect(guardar.mock.calls[0]![1]).toEqual([expect.objectContaining({ archivoId: 'b1', incluir: true, reemplazar: true })]);
  });

  it('repetida: ambas desmarcadas; marcar una desmarca la otra en un solo PATCH y lo anuncia', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    const a = (await screen.findByText('ghi789-a.pdf')).closest('li')!;
    const b = screen.getByText('ghi789-b.pdf').closest('li')!;
    expect(within(a).getByText('Repetida')).toBeInTheDocument();
    expect(within(b).getByText('Repetida')).toBeInTheDocument();
    expect(within(a).getByText('Subiste dos archivos para este trámite. Marca el que sirve.')).toBeInTheDocument();
    await userEvent.click(within(a).getByRole('checkbox', { name: 'Cargar ghi789-a.pdf' }));
    expect(within(a).getByRole('checkbox')).toBeChecked();
    // Ahora marcar la otra: la primera se desmarca sola.
    await userEvent.click(within(b).getByRole('checkbox', { name: 'Cargar ghi789-b.pdf' }));
    expect(within(b).getByRole('checkbox')).toBeChecked();
    expect(within(a).getByRole('checkbox')).not.toBeChecked();
    expect(screen.getByTestId('revision-anuncio')).toHaveTextContent('Se desmarcó ghi789-a.pdf.');
    await waitFor(() => expect(guardar).toHaveBeenCalled());
    const decisiones = guardar.mock.calls.at(-1)![1] as { archivoId: string; incluir?: boolean }[];
    expect(decisiones).toEqual(expect.arrayContaining([expect.objectContaining({ archivoId: 'c2', incluir: true }), expect.objectContaining({ archivoId: 'c1', incluir: false })]));
  });

  it('sin asignar: grupo «Sin asignar» al final, select «Asignar a trámite…» y el PATCH lleva el trámite', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    const grupo = await screen.findByTestId('grupo-sin-tramite');
    expect(grupo).toHaveTextContent('Sin asignar');
    expect(await within(grupo).findByText('No supimos de qué trámite son. Elige el trámite en cada una.')).toBeInTheDocument();
    expect(within(grupo).getByRole('heading', { name: /Sin asignar/ })).toBeInTheDocument();
    // El grupo sin asignar va después de los trámites.
    const grupos = screen.getAllByTestId(/grupo-(revision|sin-tramite)/);
    expect(grupos.at(-1)).toBe(grupo);
    const select = within(grupo).getByRole('combobox', { name: 'Asignar suelto.pdf a un trámite' });
    expect(within(select).getByRole('option', { name: 'FT-2 · DEF456 · ya tiene una' })).toBeInTheDocument();
    await userEvent.selectOptions(select, 't1');
    await waitFor(() => expect(guardar).toHaveBeenCalled());
    expect(guardar.mock.calls[0]![1]).toEqual([expect.objectContaining({ archivoId: 'd1', instanceId: 't1' })]);
  });

  it('tras asignar un trámite la pantalla queda como la devuelve el servidor (fila, chip, grupo, contadores y botón)', async () => {
    const antes = crudo();
    const despues = crudo();
    // El servidor asigna «suelto.pdf» a t1: queda repetida y desmarcada, y la que estaba marcada también pasa a repetida.
    const suelto = despues.sinAsignar.shift()!;
    despues.tramites[0]!.archivos = [
      dto({ marcado: false, motivoCodigo: 'repetida', motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.' }),
      dto({ archivoId: 'a2', nombre: 'otra.pdf', asignadoPor: 'ocr_placa', marcado: false, motivoCodigo: 'otro_vehiculo', motivo: 'm', cotejo: cotejo(['ABC123', 'XYZ789', false]) }),
      { ...suelto, instanceId: 't1', asignadoPor: 'manual', marcado: false, motivoCodigo: 'repetida', motivo: 'Subiste dos archivos para este trámite. Marca el que sirve.', puedeElegirTramite: false },
    ];
    const guardarDecisiones = vi.fn().mockResolvedValue([]);
    const obtenerRevision = vi.fn(async () => normalizarRevisionLicencias(guardarDecisiones.mock.calls.length > 0 ? despues : antes)!);
    usar({ obtenerRevision, guardarDecisiones });
    render(<RevisionCargaModal {...props()} />);
    const grupo = await screen.findByTestId('grupo-sin-tramite');
    await userEvent.selectOptions(await within(grupo).findByRole('combobox', { name: 'Asignar suelto.pdf a un trámite' }), 't1');
    await waitFor(() => expect(guardarDecisiones).toHaveBeenCalled());
    await waitFor(() => expect(within(screen.getByText('suelto.pdf').closest('li')!).getByText('Repetida')).toBeInTheDocument());
    expect(screen.queryByTestId('grupo-sin-tramite')).toBeNull();
    const fila = screen.getByText('suelto.pdf').closest('li')!;
    expect(within(fila).getByText('Repetida')).toBeInTheDocument();
    expect(within(fila).queryByText('Sin asignar')).toBeNull();
    expect(within(fila).getByTestId('asignado-por')).toHaveTextContent('Elegido por ti');
    expect(within(screen.getByText('abc123.pdf').closest('li')!).getByRole('checkbox')).not.toBeChecked();
    expect(screen.queryByText(/espera.* que elijas/)).toBeNull();
    expect(screen.getByRole('button', { name: /Cargar 0 licencias|Marca al menos una licencia/ })).toBeDisabled();
  });

  it('el OCR no leyó nada (coincide null): sin chip «Coincide», solo la línea de cómo se asignó', async () => {
    const c = crudo();
    c.tramites[0]!.archivos = [dto({ cotejo: cotejo(['ABC123', null, null], [null, null, null], true) })];
    usar({ obtenerRevision: async () => normalizarRevisionLicencias(c)! });
    render(<RevisionCargaModal {...props()} />);
    const fila = (await screen.findByText('abc123.pdf')).closest('li')!;
    expect(within(fila).queryByText('Coincide')).toBeNull();
    expect(within(fila).getByTestId('asignado-por')).toHaveTextContent('Por la placa en el nombre');
  });

  it('repetida resuelta: la marcada sin aviso, la otra «Se carga la otra.» y el grupo sin «por revisar»', async () => {
    usar({ guardarDecisiones: vi.fn().mockResolvedValue([]), obtenerRevision: async () => normalizarRevisionLicencias(crudo())! });
    render(<RevisionCargaModal {...props()} />);
    const a = (await screen.findByText('ghi789-a.pdf')).closest('li')!;
    const b = screen.getByText('ghi789-b.pdf').closest('li')!;
    const grupo = a.closest('section')!;
    expect(within(grupo).getByTestId('por-revisar-grupo')).toBeInTheDocument();
    await userEvent.click(within(a).getByRole('checkbox'));
    expect(within(a).queryByText(/Subiste dos archivos/)).toBeNull();
    expect(within(b).queryByText(/Subiste dos archivos/)).toBeNull();
    expect(within(b).getByText('Se carga la otra.')).toBeInTheDocument();
    expect(within(grupo).queryByTestId('por-revisar-grupo')).toBeNull();
  });

  it('los trámites sin archivo van plegados en «Sin licencia en esta carga (N)»', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    const det = await screen.findByTestId('sin-licencia-en-carga');
    expect(det).toHaveTextContent('Sin licencia en esta carga (1)');
    expect(within(det).getByText('FT-4 · JKL012')).toBeInTheDocument();
    expect(screen.getAllByTestId('grupo-revision')).toHaveLength(3);
  });

  it('«Ver» pide el archivo a la fuente de licencias', async () => {
    const obtenerContenidoArchivo = vi.fn().mockResolvedValue(new Blob(['%PDF'], { type: 'application/pdf' }));
    usar({ obtenerContenidoArchivo });
    vi.stubGlobal('open', vi.fn().mockReturnValue(null));
    globalThis.URL.createObjectURL = vi.fn(() => 'blob:x');
    render(<RevisionCargaModal {...props()} />);
    const fila = (await screen.findByText('abc123.pdf')).closest('li')!;
    await userEvent.click(within(fila).getByRole('button', { name: 'Ver abc123.pdf' }));
    await waitFor(() => expect(obtenerContenidoArchivo).toHaveBeenCalledWith('L1', 'a1', undefined, undefined));
    vi.unstubAllGlobals();
  });

  it('confirmar: guarda y avisa; la fuente de licencias es la que confirma', async () => {
    const confirmarLote = vi.fn().mockResolvedValue(undefined);
    const p = props();
    usar({ confirmarLote });
    render(<RevisionCargaModal {...p} />);
    await screen.findByText('abc123.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Cargar 1 licencia' }));
    await waitFor(() => expect(p.onConfirmado).toHaveBeenCalled());
    expect(confirmarLote).toHaveBeenCalledWith('L1', undefined);
  });
});

const lote = (estado: LoteCarga['estado']): LoteCarga => ({
  id: 'L1',
  tipo: 'licencias_ot',
  estado,
  origen: 'porTramite',
  totalTramites: 3,
  avance: { archivosTotal: 3, archivosAnalizados: 3, archivosConError: 0, tramitesTotal: 3, archivosProcesados: 3 },
  venceSinActividadEn: null,
});

describe('Resultado de licencias del OT (HU #15067)', () => {
  const resultado = () =>
    normalizarResultadoLicencias({
      loteId: 'L1',
      estado: 'completado_parcial',
      resumen: { cargados: 2, noCargados: 1, reemplazados: 1, tramites: 3 },
      porTramite: [
        { instanceId: 't1', tramiteId: 'FT-1', placa: 'AAA111', resultado: 'adjuntada', archivos: [{ archivoId: 'a', nombre: 'a.pdf', estado: 'cargado' }] },
        { instanceId: 't2', tramiteId: 'FT-2', placa: 'BBB222', resultado: 'reemplazada', archivos: [{ archivoId: 'b', nombre: 'b.pdf', estado: 'cargado', reemplazado: true }] },
        { instanceId: 't3', tramiteId: 'FT-3', placa: 'CCC333', resultado: 'no_cargada', archivos: [{ archivoId: 'c', nombre: 'c.pdf', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'Falló la subida. Inténtalo de nuevo.' }] },
      ],
      porArchivo: [{ archivoId: 'c', nombre: 'c.pdf', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'Falló la subida. Inténtalo de nuevo.' }],
    })!;

  it('dice cuántas se adjuntaron, que el estado no cambia y lista cada trámite con su resultado', async () => {
    const obtenerResultado = vi.fn().mockResolvedValue(resultado());
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerResultado });
    render(<ResultadoCargaModal lote={lote('completado_parcial')} onCerrar={vi.fn()} onNuevaCarga={vi.fn()} onVolverAlListado={vi.fn()} onReintentado={vi.fn()} />);
    expect(await screen.findByTestId('resultado-licencias-adjuntadas')).toHaveTextContent('2 licencias adjuntadas. Los trámites siguen en su estado.');
    expect(screen.getByText('De ellas, 1 reemplazó la que ya tenía.')).toBeInTheDocument();
    const filas = screen.getAllByTestId('fila-licencia-resultado');
    expect(filas).toHaveLength(3);
    expect(filas[0]).toHaveTextContent('FT-1 · AAA111');
    expect(filas[0]).toHaveTextContent('Adjuntada');
    expect(filas[1]).toHaveTextContent('Reemplazada');
    expect(filas[2]).toHaveTextContent('No se cargó: falló la subida. Inténtalo de nuevo.');
    expect(screen.getByRole('button', { name: 'Reintentar 1 pendiente' })).toBeInTheDocument();
    expect(screen.getAllByRole('button', { name: 'Cerrar' }).length).toBeGreaterThan(0);
    expect(screen.getByRole('button', { name: 'Nueva carga' })).toBeInTheDocument();
    expect(obtenerResultado).toHaveBeenCalledWith('L1', expect.anything(), undefined);
  });

  it('sin ninguna adjuntada lo dice sin rodeos', async () => {
    const r = normalizarResultadoLicencias({ loteId: 'L1', estado: 'completado_parcial', resumen: { cargados: 0, noCargados: 1, tramites: 1 }, porTramite: [{ instanceId: 't3', tramiteId: 'FT-3', placa: null, resultado: 'no_cargada', archivos: [{ archivoId: 'c', nombre: 'c.pdf', estado: 'no_cargado', motivoCodigo: 'estado_invalido', motivo: 'x' }] }], porArchivo: [] })!;
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerResultado: async () => r });
    render(<ResultadoCargaModal lote={lote('completado_parcial')} onCerrar={vi.fn()} onNuevaCarga={vi.fn()} onVolverAlListado={vi.fn()} onReintentado={vi.fn()} />);
    expect(await screen.findByText('No se adjuntó ninguna licencia.')).toBeInTheDocument();
    expect(screen.getByText('No se cargó: el trámite ya no está Entregado ni Aprobado.')).toBeInTheDocument();
  });
});

describe('Progreso al confirmar licencias (HU #15067)', () => {
  it('habla de licencias y cuenta solo las marcadas', async () => {
    recordarMarcadasLicencias('L1', 5);
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt) });
    const l: LoteCarga = { ...lote('confirmando'), avance: { archivosTotal: 7, archivosAnalizados: 7, archivosConError: 0, tramitesTotal: 3, archivosProcesados: 7, archivosAdjuntados: 0, archivosNoCargados: 0, archivosPorConfirmar: 7 } };
    render(<ResultadoCargaModal lote={l} onCerrar={vi.fn()} onNuevaCarga={vi.fn()} onVolverAlListado={vi.fn()} onReintentado={vi.fn()} />);
    expect(screen.getByRole('dialog', { name: 'Cargando licencias' })).toBeInTheDocument();
    expect(screen.getByText('Cargando licencias…')).toBeInTheDocument();
    expect(screen.getAllByText('0 de 5 licencias').length).toBeGreaterThan(0);
    expect(screen.queryByText(/documentos/i)).toBeNull();
    window.sessionStorage.clear();
  });
});
