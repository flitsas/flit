import { describe, expect, it } from 'vitest';
import { hitosDeIdentidad } from '@/lib/tramites/identidad-lectura';
import type { BiometricValidation, IdentityAuditEvent } from '@/lib/api/types/procedure-runtime';

const validacion = { id: 'v-1', name: 'Ana Ruiz', status: 'aprobado' } as BiometricValidation;
const evento = (stage: string, outcome: string, occurredAt: string, extra: Partial<IdentityAuditEvent> = {}) =>
  ({ stage, outcome, occurredAt, ...extra }) as IdentityAuditEvent;

describe('Bug #15224: el tracking cuenta vencer y cancelar', () => {
  it('muestra quién venció la identidad', () => {
    const [hito] = hitosDeIdentidad(validacion, [
      evento('vencida_admin', 'ok', '2026-12-23T10:00:00Z', { autor: 'Usuario Demo' }),
    ]);
    expect(hito.titulo).toBe('Un administrador venció la identidad');
    expect(hito.revisadoPor).toBe('Vencida por Usuario Demo');
  });

  it('muestra la validación anterior cancelada, sin nombrar al proveedor', () => {
    const [hito] = hitosDeIdentidad(validacion, [
      evento('kyverum_cancelado_por_manual', 'ok', '2026-12-23T10:00:00Z'),
    ]);
    expect(hito.titulo).toBe('Se canceló la validación anterior');
    expect(`${hito.titulo} ${hito.detalle}`).not.toMatch(/kyverum|verify/i);
  });

  it('muestra el vencimiento detectado al consultar el estado', () => {
    const [hito] = hitosDeIdentidad(validacion, [
      evento('reconcile', 'expirado', '2026-12-23T10:00:00Z', { resultado: 'expirado' }),
    ]);
    expect(hito.titulo).toBe('El enlace venció o se canceló');
  });
});
