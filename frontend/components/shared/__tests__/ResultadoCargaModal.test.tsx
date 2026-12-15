import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ResultadoCargaModal } from '../ResultadoCargaModal';
import { fuenteSimulada, usarFuenteCargaDocumentos, type FuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type { LoteCarga } from '@/lib/tramites/carga-documentos/lote';
import { normalizarResultado } from '@/lib/tramites/carga-documentos/resultado';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

const lote = (estado: LoteCarga['estado'], avance: Partial<LoteCarga['avance']> = {}): LoteCarga => ({
  id: 'L1',
  estado,
  origen: 'porTramite',
  totalTramites: 2,
  avance: { archivosTotal: 10, archivosAnalizados: 10, archivosConError: 0, tramitesTotal: 2, archivosProcesados: 10, ...avance },
  venceSinActividadEn: null,
});

const arch = (o: Record<string, unknown> = {}) => ({
  archivoId: 'a1', nombre: 'soat.pdf', instanceId: 't1', tramiteId: 'FT1-001', placa: 'ABC123', docTipo: 'soat', docTipoEtiqueta: 'Soat',
  estado: 'cargado', reemplazado: false, ...o,
});
const tramite = (n: number, o: Record<string, unknown> = {}) => ({
  instanceId: `t${n}`, tramiteId: `FT1-00${n}`, placa: `ABC12${n}`, procedureId: 'traspaso', cargados: 2, noCargados: 0,
  archivosCargados: [], archivosNoCargados: [], situacion: 'completo', situacionTexto: '', faltantes: [], ...o,
});

const parcial = () =>
  normalizarResultado({
    loteId: 'L1',
    estado: 'completado_parcial',
    resumen: { cargados: 8, noCargados: 2, reemplazados: 1, tramites: 2, tramitesCompletos: 1, tramitesConFaltantes: 1 },
    porTramite: [
      tramite(1),
      tramite(2, {
        cargados: 1,
        noCargados: 2,
        situacion: 'faltan_documentos',
        faltantes: [{ docTipo: 'cedula', etiqueta: 'Cédula del vendedor', obligatorio: true, pendienteEnTramite: false, texto: '' }],
      }),
    ],
    porArchivo: [
      arch(),
      arch({ archivoId: 'a2', nombre: 'ced.pdf', instanceId: 't2', tramiteId: 'FT1-002', placa: 'ABC122', estado: 'no_cargado', motivoCodigo: 'error_almacenamiento', motivo: 'No se pudo adjuntar. Inténtalo de nuevo desde el trámite.' }),
      arch({ archivoId: 'a3', nombre: 'dup.pdf', instanceId: 't2', tramiteId: 'FT1-002', placa: 'ABC122', estado: 'no_cargado', motivoCodigo: 'ya_cargado', motivo: 'Ya estaba cargado; no se reemplazó.' }),
    ],
  })!;

const todo = () =>
  normalizarResultado({
    loteId: 'L1',
    estado: 'completado',
    resumen: { cargados: 5, noCargados: 0, reemplazados: 0, tramites: 1, tramitesCompletos: 1, tramitesConFaltantes: 0 },
    porTramite: [tramite(1)],
    porArchivo: [arch()],
  })!;

const usar = (extra: Partial<FuenteCargaDocumentos>) => usarFuenteCargaDocumentos({ ...fuenteSimulada, ...extra });
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

const props = (o: Partial<React.ComponentProps<typeof ResultadoCargaModal>> = {}) => ({
  lote: lote('completado_parcial'),
  onCerrar: vi.fn(),
  onNuevaCarga: vi.fn(),
  onVolverAlListado: vi.fn(),
  onReintentado: vi.fn(),
  ...o,
});

describe('ResultadoCargaModal (HU 5.7)', () => {
  it('mientras adjunta: cargador del carrito, «x de y documentos», barra y solo «Cerrar»', () => {
    const obtenerResultado = vi.fn();
    usar({ obtenerResultado });
    render(
      <ResultadoCargaModal
        {...props({ lote: lote('confirmando', { archivosAdjuntados: 3, archivosNoCargados: 1, archivosPorConfirmar: 6 }) })}
      />,
    );
    const progreso = screen.getByTestId('resultado-progreso');
    expect(within(progreso).getByText('Cargando documentos…')).toBeInTheDocument();
    expect(within(progreso).getByText('4 de 10 documentos')).toBeInTheDocument();
    expect(within(progreso).getByRole('progressbar', { name: 'Avance de la carga de documentos' })).toHaveAttribute('aria-valuenow', '4');
    expect(screen.getByTestId('resultado-anuncio')).toHaveTextContent('Cargando documentos: 40 %.');
    expect(screen.getAllByRole('button', { name: 'Cerrar' }).length).toBeGreaterThan(0); // pie y X del modal
    expect(screen.queryByRole('button', { name: 'Nueva carga' })).toBeNull();
    expect(obtenerResultado).not.toHaveBeenCalled();
    expect(document.querySelector('.animate-spin')).toBeNull();
  });

  it('terminado: tres cifras, tabla «No se cargaron» con motivo exacto y tabla de faltantes con «Completo»', async () => {
    usar({ obtenerResultado: async () => parcial() });
    render(<ResultadoCargaModal {...props()} />);
    const cifras = await screen.findByTestId('resultado-cifras');
    expect(within(cifras).getByText('8')).toBeInTheDocument();
    expect(within(cifras).getAllByText('2', { selector: 'dd' })).toHaveLength(2); // no cargados y trámites
    expect(within(cifras).getByText(/1 completos? · 1 con faltantes/)).toBeInTheDocument();
    expect(within(cifras).getByText(/1 reemplazó un documento anterior/)).toBeInTheDocument();

    const noCargados = screen.getByTestId('tabla-no-cargados');
    expect(within(noCargados).getAllByRole('columnheader').map((c) => c.textContent)).toEqual(['Trámite', 'Archivo', 'Motivo', 'Acciones']);
    expect(within(noCargados).getAllByTestId('fila-no-cargado')).toHaveLength(2);
    expect(within(noCargados).getByText('Ya estaba cargado; no se reemplazó.')).toBeInTheDocument();
    expect(within(noCargados).getAllByText('FT1-002 · ABC122').length).toBeGreaterThan(0);
    expect(within(noCargados).getAllByRole('link', { name: /Abrir trámite/ })[0]).toHaveAttribute('href', '/tramites/t2');

    const faltantes = screen.getByTestId('tabla-faltantes');
    const filas = within(faltantes).getAllByTestId('fila-faltantes');
    expect(within(filas[0]).getByText('Completo')).toBeInTheDocument();
    expect(within(filas[1]).getByText('Cédula del vendedor')).toBeInTheDocument();
    expect(within(faltantes).getAllByRole('columnheader').map((c) => c.textContent)).toEqual(['Trámite', 'Cargados', 'Faltan']);
  });

  it('el foco llega al título «Carga terminada» y la región viva dice las cifras', async () => {
    usar({ obtenerResultado: async () => parcial() });
    render(<ResultadoCargaModal {...props()} />);
    const titulo = await screen.findByRole('heading', { name: 'Carga terminada' });
    await waitFor(() => expect(titulo).toHaveFocus());
    expect(screen.getByTestId('resultado-anuncio')).toHaveTextContent('Carga terminada: 8 cargados y 2 no cargados.');
    expect(screen.getByTestId('resultado-anuncio')).toHaveAttribute('aria-live', 'polite');
  });

  it('todo cargado: mensaje positivo y sin tabla de no cargados', async () => {
    usar({ obtenerResultado: async () => todo() });
    render(<ResultadoCargaModal {...props({ lote: lote('completado') })} />);
    expect(await screen.findByText('Se cargaron los 5 documentos.')).toBeInTheDocument();
    expect(screen.queryByTestId('tabla-no-cargados')).toBeNull();
    expect(screen.queryByRole('button', { name: /Reintentar/ })).toBeNull();
    expect(screen.getByTestId('tabla-faltantes')).toBeInTheDocument();
  });

  it('«Nueva carga» y «Volver al listado» avisan a quien monta la ventana', async () => {
    const user = userEvent.setup();
    usar({ obtenerResultado: async () => todo() });
    const p = props({ lote: lote('completado') });
    render(<ResultadoCargaModal {...p} />);
    await user.click(await screen.findByRole('button', { name: 'Nueva carga' }));
    expect(p.onNuevaCarga).toHaveBeenCalledTimes(1);
    await user.click(screen.getByRole('button', { name: 'Volver al listado' }));
    expect(p.onVolverAlListado).toHaveBeenCalledTimes(1);
  });

  it('fallo parcial técnico: ofrece reintentar solo esos y vuelve a consultar el lote', async () => {
    const user = userEvent.setup();
    const reintentarLote = vi.fn(async () => undefined);
    usar({ obtenerResultado: async () => parcial(), reintentarLote });
    const p = props();
    render(<ResultadoCargaModal {...p} />);
    await user.click(await screen.findByRole('button', { name: 'Reintentar 1 pendiente' }));
    expect(reintentarLote).toHaveBeenCalledWith('L1', undefined);
    await waitFor(() => expect(p.onReintentado).toHaveBeenCalled());
  });

  it('el reintento con ruta inexistente (404) muestra un error claro y no cierra nada', async () => {
    const user = userEvent.setup();
    usar({
      obtenerResultado: async () => parcial(),
      reintentarLote: async () => {
        throw new ErrorCargaDocumentos(404, null, 'Not Found');
      },
    });
    const p = props();
    render(<ResultadoCargaModal {...p} />);
    await user.click(await screen.findByRole('button', { name: 'Reintentar 1 pendiente' }));
    expect(await screen.findByText(/El reintento todavía no está disponible/)).toBeInTheDocument();
    expect(p.onReintentado).not.toHaveBeenCalled();
  });

  it('409 lote_expirado: «El resultado ya no está disponible.»', async () => {
    usar({
      obtenerResultado: async () => {
        throw new ErrorCargaDocumentos(409, 'lote_expirado', 'x');
      },
    });
    render(<ResultadoCargaModal {...props()} />);
    expect(await screen.findByText('El resultado ya no está disponible.')).toBeInTheDocument();
    expect(screen.queryByTestId('resultado-cifras')).toBeNull();
  });

  it('409 resultado_no_disponible: explica y deja volver a pedirlo', async () => {
    const user = userEvent.setup();
    const obtenerResultado = vi
      .fn()
      .mockRejectedValueOnce(new ErrorCargaDocumentos(409, 'resultado_no_disponible', 'x'))
      .mockResolvedValueOnce(todo());
    usar({ obtenerResultado });
    render(<ResultadoCargaModal {...props({ lote: lote('completado') })} />);
    expect(await screen.findByText(/todavía no está disponible/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByTestId('resultado-cifras')).toBeInTheDocument();
  });

  it('error de red: mensaje y «Reintentar»; el cargador del carrito mientras abre', async () => {
    usar({
      obtenerResultado: () => new Promise(() => undefined),
    });
    const { unmount } = render(<ResultadoCargaModal {...props()} />);
    expect(screen.getByRole('status', { name: 'Abriendo el resultado…' })).toBeInTheDocument();
    unmount();
    usar({
      obtenerResultado: async () => {
        throw new ErrorCargaDocumentos(500, null, 'boom');
      },
    });
    render(<ResultadoCargaModal {...props()} />);
    expect(await screen.findByText('No se pudo abrir el resultado. Inténtalo de nuevo.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();
  });

  it('lote fallido: texto de fallo total y solo «Volver al listado»', () => {
    render(<ResultadoCargaModal {...props({ lote: lote('fallido') })} />);
    expect(screen.getByText(/No se pudo completar la carga/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Volver al listado' })).toBeInTheDocument();
  });

  it('sin documentos en el resultado: estado vacío', async () => {
    usar({
      obtenerResultado: async () =>
        normalizarResultado({ loteId: 'L1', estado: 'completado', resumen: { cargados: 0, noCargados: 0, tramites: 0 }, porTramite: [], porArchivo: [] })!,
    });
    render(<ResultadoCargaModal {...props({ lote: lote('completado') })} />);
    expect(await screen.findByText('No hay documentos en esta carga.')).toBeInTheDocument();
  });
});
