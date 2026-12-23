import { render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({ contarValidacionesPorAtender: vi.fn() }));
vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));

import { CampanaIncidencias } from '@/components/atom/modules/CampanaIncidencias';

const campana = () => screen.getByRole('button', { name: 'Ver alertas de validación' });

beforeEach(() => vi.clearAllMocks());

describe('Bug #15224: la campana alerta cuando hay incidencias', () => {
  it('suma las atascadas y las personas por atender', async () => {
    mocks.contarValidacionesPorAtender.mockResolvedValue(3);
    render(<CampanaIncidencias atascadas={2} cargando={false} onClick={vi.fn()} />);

    expect(await screen.findByText('5 por atender')).toBeInTheDocument();
    expect(campana()).toHaveAttribute('title', '5 por atender');
  });

  it('sin nada por atender no alerta', async () => {
    mocks.contarValidacionesPorAtender.mockResolvedValue(0);
    render(<CampanaIncidencias atascadas={0} cargando={false} onClick={vi.fn()} />);

    expect(campana()).toHaveAttribute('title', 'Sin incidencias por atender');
    expect(screen.queryByText(/por atender$/)).not.toBeInTheDocument();
  });
});
