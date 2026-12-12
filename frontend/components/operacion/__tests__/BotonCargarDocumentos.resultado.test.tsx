import { afterEach, describe, expect, it } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BotonCargarDocumentos } from '../BotonCargarDocumentos';
import { CargaDocumentosTracker, CargaDocumentosTrackerProvider } from '@/components/shared/CargaDocumentosTracker';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import { normalizarResultado } from '@/lib/tramites/carga-documentos/resultado';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

// HU 5.7 — «Nueva carga» del resultado vuelve a abrir la ventana de carga con los mismos trámites marcados.

const t = (i: number): TramiteMarcado => ({
  id: `i-${i}`, referenceNumber: `TR-${i}`, placa: null, estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: null,
});

afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('BotonCargarDocumentos ← resultado de la carga (HU 5.7)', () => {
  it('«Nueva carga» reabre la ventana de carga con los mismos trámites', async () => {
    const user = userEvent.setup();
    usarFuenteCargaDocumentos({
      ...fuenteSimulada,
      obtenerLoteActivo: async () => ({
        id: 'L9', estado: 'completado', origen: 'porTramite', totalTramites: 2, venceSinActividadEn: null,
        avance: { archivosTotal: 2, archivosAnalizados: 2, archivosConError: 0, tramitesTotal: 2, archivosProcesados: 2 },
      }),
      obtenerResultado: async () =>
        normalizarResultado({
          loteId: 'L9', estado: 'completado',
          resumen: { cargados: 2, noCargados: 0, reemplazados: 0, tramites: 2, tramitesCompletos: 2, tramitesConFaltantes: 0 },
          porTramite: [], porArchivo: [{ archivoId: 'a', nombre: 'a.pdf', estado: 'cargado' }],
        })!,
    });
    render(
      <CargaDocumentosTrackerProvider habilitado>
        <BotonCargarDocumentos marcados={[t(1), t(2)]} esSuperAdmin={false} />
        <CargaDocumentosTracker />
      </CargaDocumentosTrackerProvider>,
    );
    expect(screen.queryByText('Suelta aquí los documentos de este trámite')).toBeNull();
    await user.click(within(await screen.findByTestId('carga-docs-card')).getByRole('button', { name: 'Ver resultado' }));
    await user.click(await screen.findByRole('button', { name: 'Nueva carga' }));
    expect((await screen.findAllByText('Suelta aquí los documentos de este trámite')).length).toBe(2);
  });
});
