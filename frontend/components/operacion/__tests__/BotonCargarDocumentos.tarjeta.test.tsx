import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BotonCargarDocumentos } from '../BotonCargarDocumentos';
import { CargaDocumentosTracker, CargaDocumentosTrackerProvider } from '@/components/shared/CargaDocumentosTracker';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

// HU 5.4 — el botón del listado entrega el lote enviado a la tarjeta flotante del Shell.

const t = (i: number): TramiteMarcado => ({
  id: `i-${i}`, referenceNumber: `TR-${i}`, placa: null, estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: null,
});

afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('BotonCargarDocumentos → tarjeta flotante (HU 5.4)', () => {
  it('Analizar cierra la ventana y aparece la tarjeta con el lote enviado', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      crearLotePorTramite: async () => ({ id: 'L5', maxZipMb: null }),
      obtenerLoteActivo: async () => null,
      obtenerLote: vi.fn(async () => ({
        id: 'L5', estado: 'analizando' as const, origen: 'porTramite', totalTramites: 2, venceSinActividadEn: null,
        avance: { archivosTotal: 10, archivosAnalizados: 4, archivosConError: 0, tramitesTotal: 2, archivosProcesados: 4 },
      })),
    });
    render(
      <CargaDocumentosTrackerProvider habilitado>
        <BotonCargarDocumentos marcados={[t(1), t(2)]} esSuperAdmin={false} />
        <CargaDocumentosTracker />
      </CargaDocumentosTrackerProvider>,
    );
    await user.click(screen.getByRole('button', { name: 'Cargar documentos' }));
    await screen.findAllByText('Suelta aquí los documentos de este trámite');
    await user.upload(screen.getByTestId('input-archivos-TR-1'), [new File(['x'], 'a.pdf', { type: 'application/pdf' })]);
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    const card = await screen.findByTestId('carga-docs-card');
    expect(within(card).getByRole('heading', { name: 'Carga de documentos · 2 trámites' })).toBeInTheDocument();
    expect(await within(card).findByText('Analizando 4 de 10 documentos')).toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: /Cargar documentos/ })).toBeNull();
  });
});
