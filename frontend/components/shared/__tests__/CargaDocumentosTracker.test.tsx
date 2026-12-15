import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {
  CargaDocumentosTracker,
  CargaDocumentosTrackerProvider,
  useMostrarCargaDocumentos,
  useRevisionCarga,
} from '../CargaDocumentosTracker';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type { LoteCarga } from '@/lib/tramites/carga-documentos/lote';

const lote = (estado: LoteCarga['estado'], procesados = 0, total = 100): LoteCarga => ({
  id: 'L1',
  estado,
  origen: 'porTramite',
  totalTramites: 4,
  avance: { archivosTotal: total, archivosAnalizados: procesados, archivosConError: 0, tramitesTotal: 4, archivosProcesados: procesados },
  venceSinActividadEn: null,
});

function Pantalla() {
  const { mostrarLote } = useMostrarCargaDocumentos();
  const { loteEnRevision } = useRevisionCarga();
  return (
    <div>
      <button onClick={() => mostrarLote('L1')}>iniciar</button>
      <span data-testid="revision">{loteEnRevision ?? 'ninguna'}</span>
    </div>
  );
}

const montar = (habilitado = true) =>
  render(
    <CargaDocumentosTrackerProvider habilitado={habilitado}>
      <Pantalla />
      <CargaDocumentosTracker />
    </CargaDocumentosTrackerProvider>,
  );

const usar = (
  extra: Parameters<typeof usarFuenteCargaDocumentos>[0] extends infer F ? Partial<F> : never,
) => usarFuenteCargaDocumentos({ ...fuenteSimulada, ...extra });

beforeEach(() => window.localStorage.clear());
afterEach(() => {
  usarFuenteCargaDocumentos(fuenteSimulada);
  vi.useRealTimers();
});

describe('CargaDocumentosTracker (HU 5.4)', () => {
  it('sin lote o sin permiso no pinta nada, pero no consulta sin permiso', async () => {
    const obtenerLoteActivo = vi.fn(async () => null);
    usar({ obtenerLoteActivo });
    montar(false);
    expect(screen.queryByTestId('carga-docs-card')).toBeNull();
    expect(obtenerLoteActivo).not.toHaveBeenCalled();
  });

  it('recupera el lote activo al montar y lo pinta con título, avance, barra y cargador', async () => {
    usar({ obtenerLoteActivo: async () => lote('analizando', 40) });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(
      within(card).getByRole('heading', { name: 'Carga de documentos · 4 trámites' }),
    ).toBeInTheDocument();
    expect(within(card).getByText('Analizando 40 de 100 documentos')).toBeInTheDocument();
    expect(
      within(card).getByRole('progressbar', { name: 'Avance del análisis de documentos' }),
    ).toHaveAttribute('aria-valuenow', '40');
    expect(within(card).getByTestId('carga-docs-cargador')).toBeInTheDocument();
    expect(
      within(card).getByText('Sigue trabajando; te avisamos aquí cuando esté lista.'),
    ).toBeInTheDocument();
    expect(card.querySelector('.animate-spin')).toBeNull(); // nunca un spinner genérico
  });

  it('la región viva anuncia por tramos del 10 %, no en cada consulta', async () => {
    usar({ obtenerLoteActivo: async () => lote('analizando', 43) });
    montar();
    const anuncio = await screen.findByTestId('carga-docs-anuncio');
    expect(anuncio).toHaveAttribute('role', 'status');
    expect(anuncio).toHaveAttribute('aria-live', 'polite');
    expect(anuncio).toHaveTextContent('Analizando documentos: 40 %.');
  });

  it('revisión lista: «Lista para revisar», aviso accesible y «Revisar» abre la revisión sin mover el foco', async () => {
    const user = userEvent.setup();
    usar({ obtenerLoteActivo: async () => lote('listo_revision', 100) });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getByText('Lista para revisar')).toBeInTheDocument();
    expect(screen.getByTestId('carga-docs-anuncio')).toHaveTextContent('La revisión está lista.');
    expect(within(card).queryByRole('progressbar')).toBeNull();
    // Contexto de lo que se va a revisar, sin abrir la revisión.
    expect(within(card).getByTestId('carga-docs-resumen')).toHaveTextContent(
      /^\d+ documentos · \d+ trámites$/,
    );
    await user.click(within(card).getByRole('button', { name: 'Revisar' }));
    expect(screen.getByTestId('revision')).toHaveTextContent('L1');
  });

  it('cancelar pide confirmación; «Cancelar» del diálogo no hace nada; «Descartar» quita la tarjeta', async () => {
    const user = userEvent.setup();
    const cancelarLote = vi.fn(async () => undefined);
    usar({ obtenerLoteActivo: async () => lote('analizando', 10), cancelarLote });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    await user.click(within(card).getByRole('button', { name: 'Descartar' }));
    const dialogo = screen.getByRole('dialog', { name: 'Descartar la carga' });
    expect(dialogo).toHaveTextContent('Se pierde el análisis y no se adjunta nada. Los archivos no se guardan.');
    await user.click(within(dialogo).getByRole('button', { name: 'Cancelar' }));
    expect(cancelarLote).not.toHaveBeenCalled();
    await user.click(within(card).getByRole('button', { name: 'Descartar' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Descartar' }));
    expect(cancelarLote).toHaveBeenCalledWith('L1', undefined);
    await vi.waitFor(() => expect(screen.queryByTestId('carga-docs-card')).toBeNull());
  });

  it('fallo del lote: mensaje claro y «Reintentar»', async () => {
    usar({ obtenerLoteActivo: async () => lote('fallido', 3) });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getAllByText(/No pudimos terminar el análisis/).length).toBeGreaterThan(0);
    expect(within(card).getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();
  });

  it('lote vencido: dice que caducó y solo ofrece «Cerrar»', async () => {
    const user = userEvent.setup();
    usar({ obtenerLoteActivo: async () => lote('expirado') });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(
      within(card).getAllByText(/caducó por llevar 7 días sin actividad/).length,
    ).toBeGreaterThan(0);
    expect(within(card).queryByRole('button', { name: 'Revisar' })).toBeNull();
    await user.click(within(card).getByRole('button', { name: 'Cerrar' }));
    expect(screen.queryByTestId('carga-docs-card')).toBeNull();
  });

  it('minimizar deja una pestaña con el estado y se recuerda por lote; restaurar devuelve el foco', async () => {
    const user = userEvent.setup();
    usar({ obtenerLoteActivo: async () => lote('analizando', 60) });
    montar();
    await screen.findByTestId('carga-docs-card');
    await user.click(screen.getByRole('button', { name: 'Minimizar la carga de documentos' }));
    const pestana = screen.getByTestId('carga-docs-pestana');
    expect(pestana).toHaveAccessibleName(/Mostrar la carga de documentos.*60 %/);
    expect(screen.getByTestId('carga-docs-anuncio')).toBeInTheDocument(); // la región viva sigue montada
    await user.click(pestana);
    expect(screen.getByRole('button', { name: 'Minimizar la carga de documentos' })).toHaveFocus();
  });

  it('un lote subido sin analizar ofrece «Analizar documentos» y lo inicia', async () => {
    const user = userEvent.setup();
    const iniciarLote = vi.fn(async () => undefined);
    const obtenerLote = vi.fn(async () => lote('en_cola'));
    usar({ obtenerLoteActivo: async () => lote('subiendo', 0, 5), iniciarLote, obtenerLote });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(
      within(card).getAllByText('Tienes documentos subidos sin analizar.').length,
    ).toBeGreaterThan(0);
    await user.click(within(card).getByRole('button', { name: 'Analizar documentos' }));
    expect(iniciarLote).toHaveBeenCalledWith('L1', undefined);
    expect(await within(card).findByText(/Analizando 0 de/)).toBeInTheDocument();
  });

  it('mostrarLote desde una pantalla enseña la tarjeta del lote enviado', async () => {
    const user = userEvent.setup();
    usar({ obtenerLote: async () => lote('en_cola', 0, 8) });
    montar();
    await user.click(screen.getByRole('button', { name: 'iniciar' }));
    expect(await screen.findByTestId('carga-docs-card')).toBeInTheDocument();
    await act(async () => undefined);
    expect(screen.getByText('Analizando 0 de 8 documentos')).toBeInTheDocument();
  });
});
