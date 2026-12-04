import { describe, it, expect } from 'vitest';
import { getVehicleStateBlock } from '@/lib/api/tramites-client';

const err = (problem: Record<string, unknown>) => ({ status: 422, problem });

describe('getVehicleStateBlock — extensiones de forzar matrícula', () => {
  it('lee canForce, organismo y fecha cuando vienen', () => {
    expect(
      getVehicleStateBlock(
        err({
          title: 'VEHICLE_STATE_INVALID_FOR_TYPE',
          vehicleStatus: 'ACTIVO',
          procedureType: 'matricula_inicial',
          canForce: true,
          transitOfficeName: ' Tránsito de Envigado ',
          registrationDate: '2024-03-05',
        }),
      ),
    ).toEqual({
      vehicleStatus: 'ACTIVO',
      procedureType: 'matricula_inicial',
      canForce: true,
      transitOfficeName: 'Tránsito de Envigado',
      registrationDate: '2024-03-05',
    });
  });

  it('sin extensiones nuevas: canForce false y datos nulos (banner de siempre)', () => {
    expect(
      getVehicleStateBlock(err({ title: 'VEHICLE_STATE_INVALID_FOR_TYPE', vehicleStatus: 'ACTIVO' })),
    ).toMatchObject({ canForce: false, transitOfficeName: null, registrationDate: null });
  });

  it('solo un valor booleano true habilita forzar', () => {
    expect(
      getVehicleStateBlock(
        err({ title: 'VEHICLE_STATE_INVALID_FOR_TYPE', vehicleStatus: 'ACTIVO', canForce: 'true' }),
      )?.canForce,
    ).toBe(false);
  });
});
