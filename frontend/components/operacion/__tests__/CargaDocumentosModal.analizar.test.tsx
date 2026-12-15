import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosModal } from '../CargaDocumentosModal';
import { fuenteSimulada, usarFuenteCargaDocumentos, type FuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

// HU 5.4 — «Analizar documentos»: crea el lote, sube, inicia y entrega el lote a la tarjeta flotante.

const tramites: TramiteMarcado[] = [
  { id: 'i-1', referenceNumber: 'TR-0001', placa: 'ABC123', estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso' },
  { id: 'i-2', referenceNumber: 'TR-0002', placa: null, estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Matrícula' },
];
const pdf = (n: string) => new File(['x'], n, { type: 'application/pdf' });
const MB = 1024 * 1024;

const usar = (extra: Partial<FuenteCargaDocumentos>) =>
  usarFuenteCargaDocumentos({ ...fuenteSimulada, ...extra });
const montar = (extra: Partial<React.ComponentProps<typeof CargaDocumentosModal>> = {}) => {
  const props = { onClose: vi.fn(), onLoteIniciado: vi.fn(), onRetomarLote: vi.fn(), ...extra };
  render(
    <CargaDocumentosModal open tramites={tramites} noElegibles={0} excedidos={0} {...props} />,
  );
  return props;
};

beforeEach(() => usarFuenteCargaDocumentos(fuenteSimulada));
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

async function soltar(user: ReturnType<typeof userEvent.setup>) {
  await screen.findAllByText('Suelta o');
  await user.upload(screen.getByTestId('input-archivos-TR-0001'), [
    pdf('soat.pdf'),
    pdf('cedula.pdf'),
  ]);
  await user.upload(screen.getByTestId('input-archivos-TR-0002'), [pdf('fur.pdf')]);
}

describe('CargaDocumentosModal · Analizar documentos (HU 5.4)', () => {
  it('Por trámite: crea el lote, sube cada archivo a su trámite, inicia y entrega el lote antes de cerrar', async () => {
    const user = userEvent.setup();
    const orden: string[] = [];
    usar({
      crearLotePorTramite: vi.fn(async () => (orden.push('crea'), { id: 'L7', maxZipMb: null })),
      subirArchivoTramite: vi.fn(async (_l, i, f) => void orden.push(`sube:${i}:${f.name}`)),
      iniciarLote: vi.fn(async () => void orden.push('inicia')),
    });
    const p = montar({ companiaNombre: 'Cía A' });
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    await waitFor(() => expect(p.onLoteIniciado).toHaveBeenCalledWith('L7', 'A'));
    expect(p.onClose).toHaveBeenCalled();
    expect(orden[0]).toBe('crea');
    expect(orden.at(-1)).toBe('inicia');
    expect(orden).toEqual(
      expect.arrayContaining(['sube:i-1:soat.pdf', 'sube:i-1:cedula.pdf', 'sube:i-2:fur.pdf']),
    );
  });

  it('mientras envía: «Analizando documentos…» con cargador grande, barra y «N de M documentos»; la ventana no se cierra', async () => {
    const user = userEvent.setup();
    let liberar!: () => void;
    usar({ subirArchivoTramite: vi.fn(() => new Promise<void>((r) => (liberar = r))) });
    const p = montar();
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    const vista = await screen.findByTestId('vista-analizando');
    expect(within(vista).getByText('Analizando documentos…')).toBeInTheDocument();
    expect(
      within(vista).getByRole('progressbar', { name: 'Avance del envío de documentos' }),
    ).toBeInTheDocument();
    expect(within(vista).getByText(/0 de 3 documentos/)).toBeInTheDocument();
    expect(within(vista).getByText(/seguir trabajando/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Analizar documentos/ })).toBeNull();
    await user.keyboard("{Escape}");
    expect(p.onClose).not.toHaveBeenCalled();
    liberar();
  });

  it('falla una subida: mensaje claro, conserva los archivos y deja reintentar', async () => {
    const user = userEvent.setup();
    const cancelarLote = vi.fn(async () => undefined);
    usar({
      subirArchivoTramite: vi.fn(async () => {
        throw new TypeError('Failed to fetch');
      }),
      cancelarLote,
    });
    const p = montar();
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Revisa tu conexión');
    expect(cancelarLote).toHaveBeenCalled();
    expect(p.onLoteIniciado).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeEnabled();
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
  });

  it('zip: inicia el lote ya subido y lo entrega', async () => {
    const user = userEvent.setup();
    const iniciarLote = vi.fn(async () => undefined);
    usar({ iniciarLote, subirZip: async (_l, _f, prog) => (prog(1), { archivos: [{ instanceId: 'i-1' }], rechazados: [], totalArchivos: 1 }) });
    const p = montar();
    await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
    await user.upload(screen.getByLabelText('Elegir el zip de la plantilla'), new File([new Uint8Array(MB)], 'c.zip', { type: 'application/zip' }));
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    await waitFor(() => expect(p.onLoteIniciado).toHaveBeenCalledWith('lote-simulado', undefined));
    expect(iniciarLote).toHaveBeenCalledWith('lote-simulado', undefined);
  });

  it('409 lote_activo: «Retomar» abre la tarjeta de ese lote', async () => {
    const user = userEvent.setup();
    usar({ crearLotePorTramite: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-previo'); }) });
    const p = montar();
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    const aviso = await screen.findByTestId('aviso-lote-activo');
    expect(aviso).toHaveTextContent(
      'Ya tienes una carga de documentos en curso. Espera a que termine o revísala desde la tarjeta.',
    );
    await user.click(within(aviso).getByRole('button', { name: 'Retomar' }));
    expect(p.onRetomarLote).toHaveBeenCalledWith('L-previo', undefined);
    expect(p.onClose).toHaveBeenCalled();
  });

  it('409 lote_activo: «Cancelar y empezar de nuevo» cancela ese lote y permite volver a analizar', async () => {
    const user = userEvent.setup();
    const cancelarLote = vi.fn(async () => undefined);
    const crear = vi
      .fn()
      .mockRejectedValueOnce(new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-previo'))
      .mockResolvedValueOnce({ id: 'L-nuevo', maxZipMb: null });
    usar({ crearLotePorTramite: crear, cancelarLote });
    const p = montar();
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    await user.click(await screen.findByRole('button', { name: 'Cancelar y empezar de nuevo' }));
    expect(cancelarLote).toHaveBeenCalledWith('L-previo', undefined);
    await waitFor(() => expect(screen.queryByTestId('aviso-lote-activo')).toBeNull());
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    await waitFor(() => expect(p.onLoteIniciado).toHaveBeenCalledWith('L-nuevo', undefined));
  });

  it('lote activo que ya se confirma: no se puede cancelar y se dice', async () => {
    const user = userEvent.setup();
    usar({
      crearLotePorTramite: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-previo'); }),
      cancelarLote: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_no_cancelable', 'x'); }),
    });
    montar();
    await soltar(user);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    await user.click(await screen.findByRole('button', { name: 'Cancelar y empezar de nuevo' }));
    expect(
      await screen.findByText('La carga ya se está adjuntando y no se puede descartar.'),
    ).toBeInTheDocument();
  });

  it('zip: 409 lote_activo al subir ofrece Retomar / Cancelar y empezar de nuevo', async () => {
    const user = userEvent.setup();
    usar({ crearLoteZip: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-previo'); }) });
    const p = montar();
    await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
    await user.upload(screen.getByLabelText('Elegir el zip de la plantilla'), new File([new Uint8Array(MB)], 'c.zip', { type: 'application/zip' }));
    const aviso = await screen.findByTestId('aviso-lote-activo');
    await user.click(within(aviso).getByRole('button', { name: 'Retomar' }));
    expect(p.onRetomarLote).toHaveBeenCalledWith('L-previo', undefined);
  });

  it('«Quitar zip» cancela el lote en el servidor y vacía la pestaña', async () => {
    const user = userEvent.setup();
    const cancelarLote = vi.fn(async () => undefined);
    usar({ cancelarLote, subirZip: async (_l, _f, prog) => (prog(1), { archivos: [{ instanceId: 'i-1' }], rechazados: [], totalArchivos: 1 }) });
    montar();
    await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
    await user.upload(screen.getByLabelText('Elegir el zip de la plantilla'), new File([new Uint8Array(MB)], 'c.zip', { type: 'application/zip' }));
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('button', { name: 'Quitar el zip c.zip' }));
    expect(cancelarLote).toHaveBeenCalledWith('lote-simulado', undefined);
    await waitFor(() => expect(screen.queryByText(/Zip cargado/)).toBeNull());
  });

  it('«Quitar zip» con lote ya no cancelable: el zip se queda y se explica', async () => {
    const user = userEvent.setup();
    usar({
      cancelarLote: vi.fn(async () => { throw new ErrorCargaDocumentos(409, 'lote_no_cancelable', 'x'); }),
      subirZip: async (_l, _f, prog) => (prog(1), { archivos: [{ instanceId: 'i-1' }], rechazados: [], totalArchivos: 1 }),
    });
    montar();
    await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
    await user.upload(screen.getByLabelText('Elegir el zip de la plantilla'), new File([new Uint8Array(MB)], 'c.zip', { type: 'application/zip' }));
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('button', { name: 'Quitar el zip c.zip' }));
    expect(
      await screen.findByText('La carga ya se está adjuntando y no se puede descartar.'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Zip cargado/)).toBeInTheDocument();
  });

  it('«Salir» con un zip subido cancela su lote', async () => {
    const user = userEvent.setup();
    const cancelarLote = vi.fn(async () => undefined);
    usar({ cancelarLote, subirZip: async (_l, _f, prog) => (prog(1), { archivos: [{ instanceId: 'i-1' }], rechazados: [], totalArchivos: 1 }) });
    const p = montar();
    await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
    await user.upload(screen.getByLabelText('Elegir el zip de la plantilla'), new File([new Uint8Array(MB)], 'c.zip', { type: 'application/zip' }));
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    await user.click(screen.getByRole('button', { name: 'Salir' }));
    expect(cancelarLote).toHaveBeenCalledWith('lote-simulado', undefined);
    expect(p.onClose).toHaveBeenCalled();
  });
});
