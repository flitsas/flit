import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosModal } from '../CargaDocumentosModal';
import {
  fuenteSimulada,
  usarFuenteCargaDocumentos,
} from '@/lib/tramites/carga-documentos/fuente';
import type { FaltanteDocumental, ItemFaltantes, TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

const tramites: TramiteMarcado[] = [
  { id: 'i-1', referenceNumber: 'TR-0001', placa: 'ABC123', estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso' },
  { id: 'i-2', referenceNumber: 'TR-0002', placa: 'XYZ987', estado: 'subsanacion', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Matrícula' },
];

const falt = (docTipo: string, label: string, extra: Partial<FaltanteDocumental> = {}): FaltanteDocumental => ({
  docTipo, label, obligatorio: true, origen: 'checklist', cargableEnLote: true,
  motivoNoCargable: null, sugerenciaNombreArchivo: `${docTipo}.pdf`, tieneOcr: true, ...extra,
});

const item = (instanceId: string, faltantes: FaltanteDocumental[], yaCargados: ItemFaltantes['yaCargados'] = []): ItemFaltantes => ({
  instanceId, procedureId: 'traspaso', id: instanceId, placa: null, vin: null, estado: 'borrador', faltantes, yaCargados,
});

const usar = (items: ItemFaltantes[]) =>
  usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes: async () => ({ items, noDisponibles: [] }) });

const pdf = (nombre: string, bytes = 100) => {
  const f = new File(['x'], nombre, { type: 'application/pdf' });
  Object.defineProperty(f, 'size', { value: bytes });
  return f;
};

const montar = (extra: Partial<React.ComponentProps<typeof CargaDocumentosModal>> = {}) =>
  render(<CargaDocumentosModal open onClose={vi.fn()} tramites={tramites} noElegibles={0} excedidos={0} {...extra} />);

beforeEach(() => usarFuenteCargaDocumentos(fuenteSimulada));
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('CargaDocumentosModal · Por trámite (HU 5.2)', () => {
  it('cada fila muestra ID, placa, tipo, estado y «Faltan: …»', async () => {
    usar([item('i-1', [falt('soat', 'SOAT'), falt('cedula', 'Cédula')]), item('i-2', [falt('camara', 'Cámara de Comercio', { origen: 'camara_comercio' })])]);
    montar();
    expect(await screen.findByText(/SOAT, Cédula/)).toBeInTheDocument();
    expect(screen.getByText('TR-0001')).toBeInTheDocument();
    expect(screen.getByText('ABC123')).toBeInTheDocument();
    expect(screen.getByText('Traspaso')).toBeInTheDocument();
    expect(screen.getByText('Borrador')).toBeInTheDocument();
    expect(screen.getByText('En subsanación')).toBeInTheDocument();
    expect(screen.getByText(/Cámara de Comercio/)).toBeInTheDocument();
  });

  it('suelta 2 PDF en la zona: quedan en la fila con «Quitar» y «Analizar documentos» se habilita', async () => {
    const user = userEvent.setup();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [falt('cedula', 'Cédula')])]);
    montar();
    await screen.findByText(/SOAT/);
    const analizar = screen.getByRole('button', { name: /Analizar documentos/ });
    expect(analizar).toBeDisabled();
    expect(screen.getAllByText('Suelta aquí los documentos de este trámite')).toHaveLength(2);

    await user.upload(screen.getByTestId('input-archivos-TR-0001'), [pdf('soat.pdf'), pdf('cedula.pdf')]);

    const zona = screen.getByRole('group', { name: 'Documentos del trámite TR-0001' });
    expect(within(zona).getByText(/soat\.pdf/)).toBeInTheDocument();
    expect(within(zona).getByText(/cedula\.pdf/)).toBeInTheDocument();
    expect(within(zona).getByRole('button', { name: 'Añadir más para el trámite TR-0001' })).toBeInTheDocument();
    expect(analizar).toBeEnabled();
    // La otra fila queda intacta.
    expect(within(screen.getByRole('group', { name: 'Documentos del trámite TR-0002' })).queryByText(/soat\.pdf/)).toBeNull();

    await user.click(within(zona).getByRole('button', { name: 'Quitar soat.pdf' }));
    expect(within(zona).queryByText(/soat\.pdf/)).toBeNull();
    await user.click(within(zona).getByRole('button', { name: 'Quitar cedula.pdf' }));
    expect(analizar).toBeDisabled();
  });

  it('archivo inválido: rechazo al instante con alerta y el resto sigue', async () => {
    const user = userEvent.setup({ applyAccept: false });
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar();
    await screen.findByText(/SOAT/);
    const malo = new File(['x'], 'virus.exe', { type: 'application/x-msdownload' });
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), [malo, pdf('soat.pdf'), pdf('enorme.pdf', 21 * 1024 * 1024)]);
    const alertas = screen.getByRole('alert');
    expect(alertas).toHaveTextContent('virus.exe: formato no admitido. Usa PDF, JPG, PNG o WEBP.');
    expect(alertas).toHaveTextContent('enorme.pdf: pesa más de 20 MB. Reduce el archivo y vuélvelo a subir.');
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeEnabled();
  });

  it('prenda sin decisión (gravamen no cargable): aviso fijo con enlace «Abrir trámite»', async () => {
    usar([
      item('i-1', [falt('prenda_registro', 'Documento de prenda', { origen: 'gravamen', cargableEnLote: false, motivoNoCargable: 'Primero define la decisión de prenda en el trámite.' })]),
      item('i-2', []),
    ]);
    montar();
    expect(await screen.findByText(/Falta la decisión de prenda: complétala en el trámite para cargar su documento/)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Abrir trámite' })).toHaveAttribute('href', '/tramites/i-1');
    expect(screen.queryByText(/Faltan:/)).toBeNull();
  });

  it('trámite con prenda: muestra el acreedor pendiente', async () => {
    usar([item('i-1', [falt('prenda_registro', 'Registro de prenda', { origen: 'prenda' })]), item('i-2', [])]);
    montar();
    expect(await screen.findByText('Acreedor de la prenda: se completa en el trámite.')).toBeInTheDocument();
  });

  it('ya tiene: lista lo cargado y avisa que lo de FLITO no se reemplaza', async () => {
    usar([
      item('i-1', [falt('soat', 'SOAT')], [
        { docTipo: 'fur', adjuntoId: 'a', filename: 'fur.pdf', source: 'flito', esFlito: true },
        { docTipo: 'compraventa', adjuntoId: 'b', filename: 'c.pdf', source: 'manual', esFlito: false },
      ]),
      item('i-2', []),
    ]);
    montar();
    expect(await screen.findByText(/FUR, Formato de compraventa/)).toBeInTheDocument();
    expect(screen.getByText(/Lo cargado por FLITO no se reemplaza\./)).toBeInTheDocument();
  });

  it('trámite con todo cargado: dice que no tiene faltantes pero permite soltar para reemplazo', async () => {
    const user = userEvent.setup();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [], [{ docTipo: 'soat', adjuntoId: 'a', filename: 's.pdf', source: 'manual', esFlito: false }])]);
    montar();
    expect(await screen.findByText('Este trámite no tiene documentos pendientes.')).toBeInTheDocument();
    const zona = screen.getByRole('group', { name: 'Documentos del trámite TR-0002' });
    expect(within(zona).getByText(/reemplazar/)).toBeInTheDocument();
    await user.upload(screen.getByTestId('input-archivos-TR-0002'), pdf('nuevo.pdf'));
    expect(within(zona).getByText(/nuevo\.pdf/)).toBeInTheDocument();
  });

  it('con archivos, «Volver» pide confirmar; «Seguir aquí» conserva y «Salir» cierra', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar({ onClose });
    await screen.findByText(/SOAT/);
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), pdf('soat.pdf'));
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    expect(onClose).not.toHaveBeenCalled();
    expect(screen.getByText('Si sales, se descartan los archivos que subiste. ¿Salir?')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Seguir aquí' }));
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    await user.click(screen.getByRole('button', { name: 'Salir' }));
    expect(onClose).toHaveBeenCalled();
  });

  it('«Analizar documentos» entrega los archivos por trámite', async () => {
    const user = userEvent.setup();
    const onAnalizar = vi.fn();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar({ onAnalizar });
    await screen.findByText(/SOAT/);
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), pdf('soat.pdf'));
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    expect(onAnalizar).toHaveBeenCalledTimes(1);
    expect(Object.keys(onAnalizar.mock.calls[0][0])).toEqual(['i-1']);
  });

  it('Super Admin: pide los faltantes con el tenant de la compañía', async () => {
    const obtenerFaltantes = vi.fn().mockResolvedValue({ items: [], noDisponibles: [] });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes });
    montar({ companiaNombre: 'Cía A' });
    await screen.findByText('TR-0001');
    expect(obtenerFaltantes).toHaveBeenCalledWith(['i-1', 'i-2'], expect.anything(), 'A');
  });

  it('100 trámites: pinta por tandas con «Mostrar más»', async () => {
    const user = userEvent.setup();
    const muchos: TramiteMarcado[] = Array.from({ length: 100 }, (_, i) => ({
      id: `i-${i}`, referenceNumber: `TR-${String(i).padStart(4, '0')}`, placa: null, estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso',
    }));
    usar([]);
    montar({ tramites: muchos });
    await screen.findByText('TR-0000');
    expect(screen.queryByText('TR-0099')).toBeNull();
    await user.click(screen.getByRole('button', { name: /Mostrar más trámites \(75 restantes\)/ }));
    expect(screen.getByText('TR-0049')).toBeInTheDocument();
  });
});
