import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const mocks = vi.hoisted(() => ({ listTenantBiometricPersons: vi.fn() }));
vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));

import { NovedadesValidaciones } from '@/components/atom/modules/NovedadesValidaciones';

const persona = (extra: object) => ({
  name: 'Ana Ruiz',
  documentType: 'CC',
  documentNumber: '100',
  latestValidationId: 'v-1',
  status: 'rechazado',
  rondas: 5,
  rondasMaximas: 5,
  ...extra,
});

beforeEach(() => vi.clearAllMocks());

describe('Bug #15224: incidencias por tipo en la campana', () => {
  it('cada tipo tiene su pestaña y marca las rondas agotadas', async () => {
    const user = userEvent.setup();
    const onVer = vi.fn();
    mocks.listTenantBiometricPersons.mockImplementation(({ status }: { status: string }) =>
      Promise.resolve(status === 'rechazado' ? { persons: [persona({})], total: 1 } : { persons: [], total: 0 }),
    );

    render(<NovedadesValidaciones onVer={onVer} atascadas={{ total: 0, pendiente: false, content: <p>cola técnica</p> }} />);

    expect(await screen.findByText('Rondas agotadas')).toBeInTheDocument();
    // Los grupos en cero no tienen pestaña.
    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['Rechazadas· 1']);
    await user.click(screen.getByRole('button', { name: 'Ver la validación de Ana Ruiz' }));
    expect(onVer).toHaveBeenCalledTimes(1);
  });

  it('sin nada por atender muestra un solo mensaje y ninguna pestaña', async () => {
    mocks.listTenantBiometricPersons.mockResolvedValue({ persons: [], total: 0 });

    render(<NovedadesValidaciones onVer={vi.fn()} atascadas={{ total: 0, pendiente: false, content: <p>cola técnica</p> }} />);

    expect(await screen.findByText('No hay incidencias en las validaciones.')).toBeInTheDocument();
    expect(screen.queryByRole('tab')).not.toBeInTheDocument();
  });
});
