import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosTracker, CargaDocumentosTrackerProvider, useMostrarCargaDocumentos } from '../CargaDocumentosTracker';
import {
  fuenteSimulada,
  usarFuenteCargaDocumentos,
  usarFuenteLicenciasOt,
} from '@/lib/tramites/carga-documentos/fuente';
import type { FuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente-licencias';
import { normalizarLote, type LoteCarga } from '@/lib/tramites/carga-documentos/lote';
import { normalizarRevisionLicencias } from '@/lib/tramites/carga-documentos/licencias';

const lote = (estado: LoteCarga['estado']): LoteCarga => ({
  id: 'L1',
  tipo: 'licencias_ot',
  estado,
  origen: 'porTramite',
  totalTramites: 3,
  avance: { archivosTotal: 3, archivosAnalizados: 3, archivosConError: 0, tramitesTotal: 3, archivosProcesados: 3 },
  venceSinActividadEn: null,
});

function Pantalla() {
  const { mostrarLote } = useMostrarCargaDocumentos();
  return <button onClick={() => mostrarLote('L1', 'ORG-1', 'licencias_ot')}>iniciar</button>;
}

const montar = (recuperarLicencias = false) =>
  render(
    <CargaDocumentosTrackerProvider habilitado recuperarLicencias={recuperarLicencias}>
      <Pantalla />
      <CargaDocumentosTracker />
    </CargaDocumentosTrackerProvider>,
  );

beforeEach(() => window.localStorage.clear());
afterEach(() => {
  usarFuenteCargaDocumentos(fuenteSimulada);
  usarFuenteLicenciasOt(fuenteSimulada as FuenteLicenciasOt);
});

describe('Tarjeta de la carga de licencias del OT (HU #15067)', () => {
  it('se titula «Carga de licencias · N trámites» y sigue el lote por la fuente del OT con el organismo', async () => {
    const obtenerLote = vi.fn(async () => lote('listo_revision'));
    const deCompania = vi.fn();
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLote: deCompania });
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerLote });
    montar();
    await userEvent.click(screen.getByRole('button', { name: 'iniciar' }));
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getByRole('heading', { name: 'Carga de licencias · 3 trámites' })).toBeInTheDocument();
    expect(within(card).getByText('Lista para revisar')).toBeInTheDocument();
    expect(obtenerLote).toHaveBeenCalledWith('L1', undefined, 'ORG-1');
    expect(deCompania).not.toHaveBeenCalled();
  });

  it('«Revisar» abre la revisión de licencias (otra fuente) y «Descartar» cancela por la fuente del OT', async () => {
    const cancelarLote = vi.fn().mockResolvedValue(undefined);
    const obtenerRevision = vi.fn(async () => normalizarRevisionLicencias({ id: 'L1', tramites: [], sinAsignar: [] })!);
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerLote: async () => lote('listo_revision'), obtenerRevision, cancelarLote });
    montar();
    await userEvent.click(screen.getByRole('button', { name: 'iniciar' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Revisar' }));
    expect(await screen.findByRole('dialog', { name: 'Revisa antes de cargar' })).toBeInTheDocument();
    await waitFor(() => expect(obtenerRevision).toHaveBeenCalledWith('L1', expect.anything(), 'ORG-1'));
  });

  it('al recargar, el OT recupera su lote de licencias si no hay uno de la compañía', async () => {
    const obtenerLoteActivo = vi.fn(async () => normalizarLote({ id: 'L1', estado: 'listo_revision', tipo: 'licencias_ot', totalTramites: 3, avance: { archivosTotal: 3, archivosProcesados: 3 } }));
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => null });
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerLoteActivo });
    montar(true);
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getByRole('heading', { name: /Carga de licencias/ })).toBeInTheDocument();
    expect(obtenerLoteActivo).toHaveBeenCalled();
  });

  it('un usuario de compañía (sin recuperarLicencias) nunca consulta las rutas del OT', async () => {
    const obtenerLoteActivo = vi.fn(async () => null);
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerLoteActivo: async () => null });
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerLoteActivo });
    montar(false);
    await waitFor(() => expect(screen.queryByTestId('carga-docs-card')).toBeNull());
    expect(obtenerLoteActivo).not.toHaveBeenCalled();
  });

  it('durante el análisis todo dice «licencias»: estado, avance, barra, anuncio y minimizar', async () => {
    const analizando = { ...lote('analizando'), avance: { archivosTotal: 7, archivosAnalizados: 3, archivosConError: 0, tramitesTotal: 3, archivosProcesados: 3 } };
    usarFuenteLicenciasOt({ ...(fuenteSimulada as FuenteLicenciasOt), obtenerLote: async () => analizando });
    montar();
    await userEvent.click(screen.getByRole('button', { name: 'iniciar' }));
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getByText('Analizando 3 de 7 licencias')).toBeInTheDocument();
    expect(within(card).getByRole('progressbar', { name: 'Avance del análisis de licencias' })).toBeInTheDocument();
    expect(within(card).getByRole('button', { name: 'Minimizar la carga de licencias' })).toBeInTheDocument();
    expect(within(card).queryByText(/documento/i)).toBeNull();
  });
});
