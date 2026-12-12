import { afterEach, describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {
  CargaDocumentosTracker,
  CargaDocumentosTrackerProvider,
  useSenalesCargaDocumentos,
} from '../CargaDocumentosTracker';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type { LoteCarga } from '@/lib/tramites/carga-documentos/lote';
import { normalizarResultado } from '@/lib/tramites/carga-documentos/resultado';

const lote = (estado: LoteCarga['estado']): LoteCarga => ({
  id: 'L1',
  estado,
  origen: 'porTramite',
  totalTramites: 1,
  avance: { archivosTotal: 3, archivosAnalizados: 3, archivosConError: 0, tramitesTotal: 1, archivosProcesados: 3 },
  venceSinActividadEn: null,
});

const resultado = () =>
  normalizarResultado({
    loteId: 'L1',
    estado: 'completado',
    resumen: { cargados: 3, noCargados: 0, reemplazados: 0, tramites: 1, tramitesCompletos: 1, tramitesConFaltantes: 0 },
    porTramite: [{ instanceId: 't1', tramiteId: 'FT1-001', placa: 'ABC123', procedureId: 'traspaso', cargados: 3, noCargados: 0, situacion: 'completo', faltantes: [] }],
    porArchivo: [{ archivoId: 'a1', nombre: 's.pdf', estado: 'cargado' }],
  })!;

function Senales() {
  const s = useSenalesCargaDocumentos();
  return <span data-testid="senales">{`${s.nuevaCarga}|${s.volverAlListado}`}</span>;
}

const montar = () =>
  render(
    <CargaDocumentosTrackerProvider habilitado>
      <Senales />
      <CargaDocumentosTracker />
    </CargaDocumentosTrackerProvider>,
  );

afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('Tarjeta y resultado de la carga (HU 5.7)', () => {
  it('lote terminado: «Ver resultado» abre «Carga terminada»; «Cerrar» de la ventana deja la tarjeta', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => lote('completado'), obtenerResultado: async () => resultado() });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    await user.click(within(card).getByRole('button', { name: 'Ver resultado' }));
    expect(await screen.findByRole('heading', { name: 'Carga terminada' })).toBeInTheDocument();
    expect(await screen.findByText('Se cargaron los 3 documentos.')).toBeInTheDocument();
    await user.click(screen.getAllByRole('button', { name: 'Cerrar' }).find((b) => b.closest('[role="dialog"]'))!);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.getByTestId('carga-docs-card')).toBeInTheDocument();
  });

  it('«Nueva carga» y «Volver al listado» quitan la tarjeta y avisan al listado', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => lote('completado'), obtenerResultado: async () => resultado() });
    montar();
    await user.click(within(await screen.findByTestId('carga-docs-card')).getByRole('button', { name: 'Ver resultado' }));
    await user.click(await screen.findByRole('button', { name: 'Nueva carga' }));
    expect(screen.getByTestId('senales')).toHaveTextContent('1|0');
    expect(screen.queryByTestId('carga-docs-card')).toBeNull();
  });

  it('«Volver al listado» avisa para limpiar la selección y refrescar', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => lote('completado'), obtenerResultado: async () => resultado() });
    montar();
    await user.click(within(await screen.findByTestId('carga-docs-card')).getByRole('button', { name: 'Ver resultado' }));
    await user.click(await screen.findByRole('button', { name: 'Volver al listado' }));
    expect(screen.getByTestId('senales')).toHaveTextContent('0|1');
  });

  it('un lote en análisis no ofrece «Ver resultado»', async () => {
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => lote('listo_revision') });
    montar();
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).queryByRole('button', { name: 'Ver resultado' })).toBeNull();
  });
});
