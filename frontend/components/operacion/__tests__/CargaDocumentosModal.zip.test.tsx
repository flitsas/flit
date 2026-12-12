import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosModal } from '../CargaDocumentosModal';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

const guardarBlob = vi.hoisted(() => vi.fn());
vi.mock('@/lib/guardar-blob', () => ({ guardarBlob }));

const tramites: TramiteMarcado[] = [
  { id: 'i-1', referenceNumber: 'FT1-0000101', placa: 'ABC123', estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso' },
  { id: 'i-2', referenceNumber: 'FT1-0000102', placa: null, estado: 'subsanacion', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Matrícula' },
];

const MB = 1024 * 1024;
const zip = (nombre = 'mi-carga.zip', bytes = 2 * MB) => new File([new Uint8Array(bytes)], nombre, { type: 'application/zip' });

beforeEach(() => {
  guardarBlob.mockClear();
  usarFuenteCargaDocumentos(fuenteSimulada);
});
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

const montar = (extra: Partial<React.ComponentProps<typeof CargaDocumentosModal>> = {}) => {
  const view = render(<CargaDocumentosModal open onClose={vi.fn()} tramites={tramites} noElegibles={0} excedidos={0} companiaNombre="Cía A" {...extra} />);
  return view;
};

async function irAlZip(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('tab', { name: 'Zip con plantilla' }));
}
const inputZip = () => screen.getByLabelText('Elegir el zip de la plantilla') as HTMLInputElement;

describe('CargaDocumentosModal · pestaña Zip (HU 5.3)', () => {
  it('estado vacío: 3 pasos, árbol de ejemplo y «Analizar» deshabilitado', async () => {
    const user = userEvent.setup();
    montar();
    await irAlZip(user);
    expect(screen.getByText(/Descarga la plantilla: una carpeta por trámite seleccionado \(2\)/)).toBeInTheDocument();
    expect(screen.getByText(/Sube el zip completo/)).toBeInTheDocument();
    const arbol = screen.getByRole('group', { name: 'Estructura de la plantilla' });
    expect(arbol).toHaveTextContent('FT1-0000101_ABC123/');
    expect(arbol).toHaveTextContent('FT1-0000102_SINPLACA/');
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeDisabled();
    expect(screen.getByText('Sube el zip para continuar.')).toBeInTheDocument();
  });

  it('descargar plantilla: cargador del carrito mientras se genera y luego guarda el archivo', async () => {
    const user = userEvent.setup();
    let resolver!: (v: { blob: Blob; filename: string }) => void;
    const descargarPlantilla = vi.fn(() => new Promise<{ blob: Blob; filename: string }>((r) => (resolver = r)));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, descargarPlantilla });
    montar();
    await irAlZip(user);
    await user.click(screen.getByRole('button', { name: 'Descargar plantilla' }));
    expect(screen.getByRole('status', { name: 'Preparando la plantilla…' })).toBeInTheDocument();
    expect(descargarPlantilla).toHaveBeenCalledWith(['i-1', 'i-2'], expect.anything(), 'A');
    resolver({ blob: new Blob(['x']), filename: 'plantilla-carga.zip' });
    await waitFor(() => expect(guardarBlob).toHaveBeenCalledWith(expect.any(Blob), 'plantilla-carga.zip'));
    expect(await screen.findByRole('button', { name: 'Descargar plantilla' })).toBeEnabled();
  });

  it('falla la descarga: mensaje claro y «Reintentar» sin reiniciar la ventana', async () => {
    const user = userEvent.setup();
    const descargarPlantilla = vi
      .fn()
      .mockRejectedValueOnce(new TypeError('Failed to fetch'))
      .mockResolvedValueOnce({ blob: new Blob(['x']), filename: 'plantilla-carga.zip' });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, descargarPlantilla });
    montar();
    await irAlZip(user);
    await user.click(screen.getByRole('button', { name: 'Descargar plantilla' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No se pudo generar la plantilla. Inténtalo de nuevo.');
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => expect(guardarBlob).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('422 sin elegibles: texto propio', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      descargarPlantilla: async () => {
        throw new ErrorCargaDocumentos(422, 'sin_tramites_elegibles', 'x');
      },
    });
    montar();
    await irAlZip(user);
    await user.click(screen.getByRole('button', { name: 'Descargar plantilla' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Ninguno de estos trámites admite cargar documentos ahora. Revisa su estado.');
  });

  it('subir zip válido: crea el lote una vez, muestra «Zip cargado» y habilita «Analizar» que entrega el zip', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const crearLoteZip = vi.fn(async () => ({ id: 'L1', maxZipMb: 200 }));
    const subirZip = vi.fn(async (_id: string, _f: File, onProgreso: (n: number) => void) => {
      onProgreso(0.5);
      return { archivos: [{ instanceId: 'i-1' }, { instanceId: 'i-2' }], rechazados: [], totalArchivos: 2 };
    });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, crearLoteZip, subirZip });
    const onAnalizarZip = vi.fn();
    montar({ onAnalizarZip });
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    expect(await screen.findByText(/Zip cargado: mi-carga\.zip · 2 MB/)).toBeInTheDocument();
    expect(crearLoteZip).toHaveBeenCalledWith(['i-1', 'i-2'], expect.any(String), 'A');
    expect(subirZip).toHaveBeenCalledWith('L1', expect.any(File), expect.any(Function), expect.anything(), 'A');
    const analizar = screen.getByRole('button', { name: /Analizar documentos/ });
    expect(analizar).toBeEnabled();
    await user.click(analizar);
    expect(onAnalizarZip).toHaveBeenCalledWith(expect.objectContaining({ loteId: 'L1', nombre: 'mi-carga.zip', asignados: 2 }));
  });

  it('subiendo: cargador y barra de avance con progreso', async () => {
    const user = userEvent.setup({ applyAccept: false });
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      subirZip: (_i, _f, onProgreso) => {
        onProgreso(0.4);
        return new Promise(() => {});
      },
    });
    montar();
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    expect(await screen.findByText('Subiendo mi-carga.zip…')).toBeInTheDocument();
    expect(screen.getByRole('status', { name: 'Subiendo mi-carga.zip…' })).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('progressbar')).toHaveAttribute('aria-valuenow', '40'));
  });

  it('no es zip o supera el límite: mensaje con el motivo y el límite, sin llamar a la red', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const crearLoteZip = vi.fn();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, crearLoteZip });
    montar();
    await irAlZip(user);
    await user.upload(inputZip(), new File(['x'], 'datos.pdf', { type: 'application/pdf' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('datos.pdf no es un zip. Sube el archivo .zip que armaste con la plantilla.');
    await user.upload(inputZip(), zip('grande.zip', 201 * MB));
    expect(await screen.findByRole('alert')).toHaveTextContent('El zip pesa más de 200 MB. Divídelo en dos y súbelos en dos cargas.');
    expect(crearLoteZip).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeDisabled();
  });

  it('el límite real llega con el lote: se muestra y se revalida', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const subirZip = vi.fn();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, crearLoteZip: async () => ({ id: 'L1', maxZipMb: 1 }), subirZip });
    montar();
    await irAlZip(user);
    await user.upload(inputZip(), zip('a.zip', 2 * MB));
    expect(await screen.findByRole('alert')).toHaveTextContent('El zip pesa más de 1 MB.');
    expect(subirZip).not.toHaveBeenCalled();
    expect(screen.getByText(/Zip de hasta 1 MB/)).toBeInTheDocument();
  });

  it('zip dañado (400 zip_invalido) y error de red: textos claros y se puede reintentar con el mismo lote', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const crearLoteZip = vi.fn(async () => ({ id: 'L1', maxZipMb: 200 }));
    const subirZip = vi
      .fn()
      .mockRejectedValueOnce(new ErrorCargaDocumentos(400, 'zip_invalido', 'x'))
      .mockRejectedValueOnce(new ErrorCargaDocumentos(0, null, 'Sin conexión'))
      .mockResolvedValueOnce({ archivos: [{ instanceId: 'i-1' }], rechazados: [{ nombre: 'a', codigo: 'ruta_insegura', motivo: 'm' }], totalArchivos: 1 });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, crearLoteZip, subirZip });
    montar();
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    expect(await screen.findByRole('alert')).toHaveTextContent('No pudimos abrir el zip. Genera uno nuevo con la plantilla y súbelo de nuevo.');
    await user.upload(inputZip(), zip());
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('No se pudo subir el zip. Revisa tu conexión e inténtalo de nuevo.'));
    await user.upload(inputZip(), zip());
    expect(await screen.findByText(/Zip cargado/)).toBeInTheDocument();
    expect(screen.getByText('1 archivo del zip no se pudo leer y se dejó fuera.')).toBeInTheDocument();
    expect(crearLoteZip).toHaveBeenCalledTimes(1);
  });

  it('zip sin carpetas con ID: mensaje claro y «Analizar» sigue deshabilitado', async () => {
    const user = userEvent.setup({ applyAccept: false });
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      subirZip: async () => ({ archivos: [{ instanceId: null }], rechazados: [], totalArchivos: 1 }),
    });
    montar();
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    expect(await screen.findByRole('alert')).toHaveTextContent('No encontramos carpetas con un ID de trámite.');
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeDisabled();
  });

  it('cambiar de pestaña no pierde el zip ni lo elegido en «Por trámite»; quitar zip lo deshabilita', async () => {
    const user = userEvent.setup({ applyAccept: false });
    montar();
    await screen.findByText('FT1-0000101');
    await user.upload(screen.getByTestId('input-archivos-FT1-0000101'), new File(['x'], 'soat.pdf', { type: 'application/pdf' }));
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('tab', { name: 'Por trámite' }));
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
    await irAlZip(user);
    expect(screen.getByText(/Zip cargado: mi-carga\.zip/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Quitar el zip mi-carga.zip' }));
    expect(screen.queryByText(/Zip cargado/)).toBeNull();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeDisabled();
  });

  it('con un zip cargado, «Volver» pide confirmar la salida', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const onClose = vi.fn();
    montar({ onClose });
    await irAlZip(user);
    await user.upload(inputZip(), zip());
    await screen.findByText(/Zip cargado/);
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    expect(onClose).not.toHaveBeenCalled();
    expect(screen.getByText('Si sales, se descartan los archivos que subiste. ¿Salir?')).toBeInTheDocument();
  });
});
