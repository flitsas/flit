import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { RevisionCargaModal } from '../RevisionCargaModal';
import { fuenteSimulada, usarFuenteCargaDocumentos, type FuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { normalizarItem, normalizarRevision, type DecisionRevision } from '@/lib/tramites/carga-documentos/revision';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

const base = {
  tamanoBytes: 1024,
  mimetype: 'application/pdf',
  carpeta: null,
  instanceId: 't1',
  origenTipo: 'nombre',
  reemplazar: false,
  esError: false,
  ocr: null,
  ocrStatus: 'verified',
  ocrReason: null,
  puedeElegirTipo: false,
  puedeElegirTramite: false,
};
const yaCargado = (id: string, inst: string, extra: Record<string, unknown> = {}) => ({
  ...base,
  archivoId: id,
  nombre: `${id}.pdf`,
  instanceId: inst,
  docTipo: 'soat',
  marcado: false,
  marcable: true,
  motivoCodigo: 'ya_cargado',
  motivo: 'Ya tiene SOAT. Márcalo para reemplazarlo.',
  conflicto: { adjuntoId: `adj-${id}`, nombreArchivo: `viejo-${id}.pdf`, esFlito: false, reemplazable: true },
  ...extra,
});
const tramite = (n: number, archivos: unknown[], avisos: unknown[] = []) => ({
  instanceId: `t${n}`,
  id: `FT1-00${n}`,
  placa: `ABC12${n}`,
  procedureId: 'traspaso',
  editable: true,
  faltantes: [],
  opcionesTipo: [
    { docTipo: 'soat', label: 'SOAT', obligatorio: true, esBolsa: false },
    { docTipo: 'otro', label: 'Otro', obligatorio: false, esBolsa: true },
  ],
  avisos,
  archivos,
});
const crudo = () => ({
  id: 'L1',
  estado: 'listo_revision',
  ocrHabilitado: true,
  tramites: [
    tramite(1, [yaCargado('a1', 't1'), yaCargado('a2', 't1', { nombre: 'a2.pdf' })]),
    tramite(2, [
      yaCargado('a3', 't2'),
      yaCargado('a4', 't2', {
        motivoCodigo: 'ya_cargado_flito',
        marcable: false,
        motivo: 'Lo cargó FLITO.',
        conflicto: { adjuntoId: 'x', nombreArchivo: 'flito.pdf', esFlito: true, reemplazable: false },
      }),
      { ...base, archivoId: 'a5', nombre: 'bolsa.pdf', instanceId: 't2', docTipo: 'otro', marcado: true, marcable: true, motivoCodigo: null, motivo: null, conflicto: null },
      { ...base, archivoId: 'a6', nombre: 'prenda.pdf', instanceId: 't2', docTipo: 'prenda_solicitud', marcado: false, marcable: false, motivoCodigo: 'prenda_sin_decision', motivo: null, conflicto: null },
    ], [{ codigo: 'prenda_sin_decision', mensaje: 'Falta la decisión de prenda en el trámite.' }]),
  ],
  sinAsignar: [],
});
const props = () => ({ loteId: 'L1', onVolver: vi.fn(), onConfirmado: vi.fn(), onCancelar: vi.fn().mockResolvedValue(true), cancelando: false, errorCancelar: null });
const usar = (f: Partial<FuenteCargaDocumentos> = {}) =>
  usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerRevision: async () => normalizarRevision(crudo())!, ...f });
const eco = vi.fn(async (_id: string, d: readonly DecisionRevision[]) =>
  d.map((x) => normalizarItem({ ...yaCargado(String(x.archivoId), 't1'), marcado: true, reemplazar: x.reemplazar === true })!),
);

afterEach(() => {
  usarFuenteCargaDocumentos(fuenteSimulada);
  eco.mockClear();
});

describe('RevisionCargaModal · conflictos y prenda (HU 5.6)', () => {
  it('Ya cargado: sale desmarcado y muestra el actual frente al nuevo con «Reemplazar»', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    expect(screen.getByRole('checkbox', { name: 'Cargar a1.pdf' })).not.toBeChecked();
    const fila = screen.getAllByTestId('fila-archivo-revision')[0]!;
    expect(within(fila).getAllByText(/viejo-a1\.pdf/).length).toBeGreaterThan(0);
    expect(within(fila).getByText('Ya tiene “viejo-a1.pdf”. Se conserva, salvo que lo reemplaces.')).toBeInTheDocument();
    // Una sola explicación: ni el texto del servidor ni «Ya cargado: / Nuevo:».
    expect(within(fila).queryByText(/Márcalo para reemplazarlo/)).toBeNull();
    expect(within(fila).queryByText(/Nuevo:/)).toBeNull();
    expect(within(fila).getByRole('button', { name: 'Reemplazar por este' })).toBeInTheDocument();
  });

  it('Tipo por descarte: «¿Tipo correcto?», pregunta con «Ver» y «Reemplazar» discreto', async () => {
    const c = crudo();
    c.tramites[0]!.opcionesTipo[0] = { docTipo: 'soat', label: 'SOAT / Seguro obligatorio', obligatorio: true, esBolsa: false };
    c.tramites[0]!.archivos[0] = yaCargado('a1', 't1', { nombre: 'Escrituras renting.pdf', ocrStatus: null });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerRevision: async () => normalizarRevision(c)! });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar Escrituras renting.pdf' });
    const fila = screen.getAllByTestId('fila-archivo-revision')[0]!;
    expect(within(fila).getByText('Ya tiene uno')).toHaveAttribute('data-tone', 'neutral');
    expect(within(fila).getByText('¿Tipo correcto?')).toBeInTheDocument();
    expect(within(fila).getByText('¿Es un SOAT? El trámite ya tiene uno (“viejo-a1.pdf”). Ábrelo con «Ver» antes de reemplazarlo.')).toBeInTheDocument();
    expect(within(fila).getByRole('button', { name: 'Reemplazar por este' })).toHaveAttribute('data-discreto', 'true');
    // la fila con evidencia (OCR verificado) conserva el texto y el botón de siempre
    const otra = screen.getAllByTestId('fila-archivo-revision')[1]!;
    expect(within(otra).queryByText('¿Tipo correcto?')).toBeNull();
    expect(within(otra).getByRole('button', { name: 'Reemplazar por este' })).not.toHaveAttribute('data-discreto');
  });

  it('OCR dudoso (varios documentos) tapado por «ya cargado»: también es por descarte', async () => {
    const c = crudo();
    c.tramites[0]!.opcionesTipo[0] = { docTipo: 'soat', label: 'SOAT / Seguro obligatorio', obligatorio: true, esBolsa: false };
    c.tramites[0]!.archivos[0] = yaCargado('a1', 't1', {
      nombre: 'Escrituras renting.pdf',
      origenTipo: 'ocr',
      ocrStatus: 'verified',
      ocr: { estado: 'ok', ok: true, mensaje: 'Parece traer varios documentos.' },
    });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerRevision: async () => normalizarRevision(c)! });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar Escrituras renting.pdf' });
    const fila = screen.getAllByTestId('fila-archivo-revision')[0]!;
    expect(within(fila).getByText('Ya tiene uno')).toBeInTheDocument();
    expect(within(fila).getByText('¿Tipo correcto?')).toBeInTheDocument();
    expect(within(fila).getByText(/¿Es un SOAT\? El trámite ya tiene uno \(“viejo-a1\.pdf”\)\. Ábrelo con «Ver» antes de reemplazarlo\./)).toBeInTheDocument();
    expect(within(fila).getByRole('button', { name: 'Reemplazar por este' })).toHaveAttribute('data-discreto', 'true');
  });

  it('Reemplazar uno: marca, manda {incluir, reemplazar} y el botón pasa a «Conservar el actual»', async () => {
    usar({ guardarDecisiones: eco });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    const fila = screen.getAllByTestId('fila-archivo-revision')[0]!;
    await userEvent.click(within(fila).getByRole('button', { name: 'Reemplazar por este' }));
    expect(screen.getByRole('checkbox', { name: 'Cargar a1.pdf' })).toBeChecked();
    expect(within(fila).getByText('Se reemplazará “viejo-a1.pdf” por este archivo.')).toBeInTheDocument();
    expect(within(fila).getByRole('button', { name: /^Conservar el actual/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Cargar 2 documentos \(1 reemplazo\)/ })).toBeInTheDocument();
    await waitFor(() => expect(eco).toHaveBeenCalled());
    expect(eco.mock.calls[0]![1]).toEqual([expect.objectContaining({ archivoId: 'a1', incluir: true, reemplazar: true })]);
  });

  it('FLITO: sin acción y con el texto de que no se reemplaza', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a4.pdf' });
    const fila = screen.getAllByTestId('fila-archivo-revision').find((f) => f.dataset.archivo === 'a4')!;
    expect(within(fila).getByText(/Lo cargó FLITO y no se reemplaza\./)).toBeInTheDocument();
    expect(within(fila).queryByRole('button', { name: /^(?!Ver ).*/ })).toBeNull();
    expect(within(fila).getByRole('checkbox')).toBeDisabled();
  });

  it('Bolsas: no muestran conflicto aunque lo traigan', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar bolsa.pdf' });
    const fila = screen.getAllByTestId('fila-archivo-revision').find((f) => f.dataset.archivo === 'a5')!;
    expect(within(fila).queryByTestId('conflicto-fila')).toBeNull();
  });

  it('Reemplazar en todos: pide confirmar con el número y manda un PATCH solo con los reemplazables', async () => {
    usar({ guardarDecisiones: eco });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    expect(screen.getByTestId('aviso-reemplazo-masivo')).toHaveTextContent('3 documentos ya estaban cargados en 2 trámites.');
    await userEvent.click(screen.getByTestId('reemplazar-en-todos'));
    const dlg = screen.getByRole('dialog', { name: 'Reemplazar 3 documentos' });
    expect(eco).not.toHaveBeenCalled();
    await userEvent.click(within(dlg).getByRole('button', { name: 'Reemplazar 3 documentos' }));
    await waitFor(() => expect(eco).toHaveBeenCalledTimes(1));
    const enviados = eco.mock.calls[0]![1] as { archivoId: string; reemplazar?: boolean }[];
    expect(enviados.map((d) => d.archivoId).sort()).toEqual(['a1', 'a2', 'a3']);
    expect(enviados.every((d) => d.reemplazar === true)).toBe(true);
    expect(screen.getByRole('checkbox', { name: 'Cargar a3.pdf' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar a4.pdf' })).not.toBeChecked();
  });

  it('Reemplazar en todos: cancelar no cambia nada', async () => {
    usar({ guardarDecisiones: eco });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    await userEvent.click(screen.getByTestId('reemplazar-en-todos'));
    await userEvent.click(within(screen.getByRole('dialog', { name: 'Reemplazar 3 documentos' })).getByRole('button', { name: 'Cancelar' }));
    expect(screen.getByRole('checkbox', { name: 'Cargar a1.pdf' })).not.toBeChecked();
    expect(eco).not.toHaveBeenCalled();
  });

  it('Reemplazar en todos: con un 400 revierte y muestra el texto del servidor', async () => {
    const rechazar = vi.fn().mockRejectedValue(new ErrorCargaDocumentos(400, 'decision_no_reemplazable', 'El documento de a2 no se puede reemplazar.'));
    usar({ guardarDecisiones: rechazar });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    await userEvent.click(screen.getByTestId('reemplazar-en-todos'));
    await userEvent.click(within(screen.getByRole('dialog', { name: 'Reemplazar 3 documentos' })).getByRole('button', { name: 'Reemplazar 3 documentos' }));
    expect(await screen.findByText('El documento de a2 no se puede reemplazar.')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Cargar a1.pdf' })).not.toBeChecked();
  });

  it('Sin aviso masivo con un solo conflicto reemplazable', async () => {
    const r = crudo();
    r.tramites[0]!.archivos = [yaCargado('a1', 't1')];
    r.tramites[1]!.archivos = [];
    usar({ obtenerRevision: async () => normalizarRevision(r)! });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar a1.pdf' });
    expect(screen.queryByTestId('reemplazar-en-todos')).toBeNull();
  });

  it('Prenda sin decisión: aviso del grupo con el mensaje del servidor y lo que significa; casilla deshabilitada', async () => {
    usar();
    render(<RevisionCargaModal {...props()} />);
    await screen.findByRole('checkbox', { name: 'Cargar prenda.pdf' });
    expect(screen.getByText('Falta la decisión de prenda en el trámite.')).toBeInTheDocument();
    expect(screen.getByTestId('aviso-prenda-significa')).toHaveTextContent('No se adjunta; se completa en el trámite.');
    expect(screen.getByRole('checkbox', { name: 'Cargar prenda.pdf' })).toBeDisabled();
  });
});
