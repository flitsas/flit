import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { FilaArchivoRevision } from '../revision-carga/FilaArchivoRevision';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { fuenteHttpCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente-http';
import { liberarUrlsVer } from '@/lib/tramites/carga-documentos/urls-ver';
import { puedeVerArchivo, textoErrorVer, type ItemRevision } from '@/lib/tramites/carga-documentos/revision';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

const item = (o: Partial<ItemRevision> = {}): ItemRevision => ({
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
  puedeElegirTipo: false,
  puedeElegirTramite: false,
  ...o,
});

const montar = (it: ItemRevision, extra: { tenantId?: string } = {}) =>
  render(
    <ul>
      <FilaArchivoRevision
        loteId="L1"
        tenantId={extra.tenantId}
        item={it}
        tramite={null}
        tramites={[]}
        ocrHabilitado
        deshabilitado={false}
        onMarcar={vi.fn()}
        onTipo={vi.fn()}
        onTramite={vi.fn()}
      />
    </ul>,
  );

let abrir: ReturnType<typeof vi.fn>;
let pestana: { location: { href: string }; close: ReturnType<typeof vi.fn>; opener: unknown };

beforeEach(() => {
  pestana = { location: { href: '' }, close: vi.fn(), opener: 'x' };
  abrir = vi.fn(() => pestana);
  vi.stubGlobal('open', abrir);
  URL.createObjectURL = vi.fn(() => 'blob:abc');
  URL.revokeObjectURL = vi.fn();
});
afterEach(() => {
  usarFuenteCargaDocumentos(fuenteSimulada);
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe('«Ver» en la fila de la revisión', () => {
  it('aparece en archivos normales y no en errores ni zip', () => {
    const { unmount } = montar(item());
    expect(screen.getByRole('button', { name: 'Ver soat.pdf' })).toBeInTheDocument();
    unmount();
    const r2 = montar(item({ esError: true }));
    expect(screen.queryByTestId('boton-ver-archivo')).not.toBeInTheDocument();
    r2.unmount();
    montar(item({ nombre: 'lote.zip', mimetype: 'application/zip' }));
    expect(screen.queryByTestId('boton-ver-archivo')).not.toBeInTheDocument();
    expect(puedeVerArchivo(item({ nombre: 'x.ZIP', mimetype: null }))).toBe(false);
  });

  it('pide el contenido con lote, archivo y compañía, y abre el blob en la pestaña', async () => {
    const obtener = vi.fn().mockResolvedValue(new Blob(['x'], { type: 'application/pdf' }));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerContenidoArchivo: obtener });
    montar(item(), { tenantId: 'T9' });
    await userEvent.click(screen.getByRole('button', { name: 'Ver soat.pdf' }));
    await waitFor(() => expect(pestana.location.href).toBe('blob:abc'));
    expect(obtener).toHaveBeenCalledWith('L1', 'a1', undefined, 'T9');
    expect(abrir).toHaveBeenCalledTimes(1);
  });

  it('si el navegador bloquea la pestaña, la abre con la URL al terminar', async () => {
    abrir.mockReturnValueOnce(null).mockReturnValue({});
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerContenidoArchivo: async () => new Blob(['x']) });
    montar(item());
    await userEvent.click(screen.getByRole('button', { name: 'Ver soat.pdf' }));
    await waitFor(() => expect(abrir).toHaveBeenCalledWith('blob:abc', '_blank', 'noopener,noreferrer'));
  });

  it('mientras carga, el botón queda deshabilitado', async () => {
    let fin!: (b: Blob) => void;
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerContenidoArchivo: () => new Promise<Blob>((r) => (fin = r)) });
    montar(item());
    await userEvent.click(screen.getByRole('button', { name: 'Ver soat.pdf' }));
    expect(screen.getByRole('button', { name: 'Ver soat.pdf' })).toBeDisabled();
    expect(screen.getByText('Abriendo…')).toBeInTheDocument();
    fin(new Blob(['x']));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Ver soat.pdf' })).toBeEnabled());
  });

  it.each([
    [410, 'archivo_no_disponible', 'Este archivo ya no está disponible.'],
    [415, 'archivo_tipo_no_visible', 'Este archivo no se puede ver en el navegador.'],
    [429, 'demasiadas_aperturas', 'Estás abriendo muchos archivos a la vez. Espera un momento.'],
    [404, 'lote_no_encontrado', 'No se pudo abrir el archivo. Inténtalo de nuevo.'],
    [0, null, 'No se pudo abrir el archivo. Inténtalo de nuevo.'],
  ])('error %s muestra su texto y cierra la pestaña', async (status, codigo, texto) => {
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      obtenerContenidoArchivo: async () => {
        throw new ErrorCargaDocumentos(status, codigo, status === 0 ? 'Sin conexión' : status === 404 ? 'Error 404' : status === 429 ? 'Error 429' : 'detalle');
      },
    });
    montar(item());
    await userEvent.click(screen.getByRole('button', { name: 'Ver soat.pdf' }));
    expect(await screen.findByTestId('error-ver-archivo')).toHaveTextContent(texto);
    expect(pestana.close).toHaveBeenCalled();
  });
});

describe('seguridad de «Ver»', () => {
  it('al cerrar la ventana se revocan las URLs abiertas', async () => {
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerContenidoArchivo: async () => new Blob(['x']) });
    montar(item());
    await userEvent.click(screen.getByRole('button', { name: 'Ver soat.pdf' }));
    await waitFor(() => expect(pestana.location.href).toBe('blob:abc'));
    liberarUrlsVer();
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:abc');
  });

  it('el 429 usa el detail del servidor', () => {
    expect(textoErrorVer({ status: 429, codigo: 'demasiadas_aperturas', message: 'Espera 10 s.' })).toBe('Espera 10 s.');
  });
});

describe('fuente HTTP: contenido del archivo', () => {
  it('GET .../archivos/{id}/contenido con X-Tenant-Id', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response('%PDF', { status: 200, headers: { 'Content-Type': 'application/pdf' } }));
    vi.stubGlobal('fetch', fetchMock);
    const blob = await fuenteHttpCargaDocumentos.obtenerContenidoArchivo('L1', 'a 1', undefined, 'T9');
    expect(blob.size).toBe(4);
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(String(url)).toContain('/api/v1/tramites/carga-documentos/lotes/L1/archivos/a%201/contenido');
    expect((init.headers as Record<string, string>)['X-Tenant-Id']).toBe('T9');
  });

  it('un Content-Type fuera de la lista no se abre (415)', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('<html>', { status: 200, headers: { 'Content-Type': 'text/html' } })));
    await expect(fuenteHttpCargaDocumentos.obtenerContenidoArchivo('L1', 'a1')).rejects.toMatchObject({
      status: 415,
      codigo: 'archivo_tipo_no_visible',
    });
  });

  it('el Blob toma el tipo permitido de la respuesta', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('x', { status: 200, headers: { 'Content-Type': 'image/PNG; charset=x' } })));
    expect((await fuenteHttpCargaDocumentos.obtenerContenidoArchivo('L1', 'a1')).type).toBe('image/png');
  });

  it('410 sale como ErrorCargaDocumentos con su código', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(new Response(JSON.stringify({ error: 'archivo_no_disponible', detail: 'x' }), { status: 410 })),
    );
    await expect(fuenteHttpCargaDocumentos.obtenerContenidoArchivo('L1', 'a1')).rejects.toMatchObject({
      status: 410,
      codigo: 'archivo_no_disponible',
    });
  });
});
