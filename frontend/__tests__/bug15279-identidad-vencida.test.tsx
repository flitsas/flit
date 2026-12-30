import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

/**
 * Bug #15279 — identidad aprobada pero vencida y el trámite sin firma: se dice «Identidad vencida» y se
 * puede reenviar la validación desde el menú del trámite. Nada se envía solo.
 */

const mocks = vi.hoisted(() => ({
  adminListValidacionesReenviables: vi.fn(),
  adminReenviarValidacionesLote: vi.fn(),
  permisos: { permissions: ['tramites.admin.reenviar_validacion'] as string[], isSuperAdmin: true },
}));

vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));
vi.mock('@/hooks/usePermissions', () => ({ usePermissions: () => mocks.permisos }));

import { ToastProvider } from '@/components/admin/Toast';
import { useAdminTramiteAcciones } from '@/components/operacion/AdminTramiteAcciones';
import { ReenviarValidacionIdentidadModal } from '@/components/operacion/ReenviarValidacionIdentidadModal';
import { firmaTexto, parteConIdentidadVencida } from '@/lib/tramites/tramites-row-labels';
import { esFirmaPendiente, mensajeFirmaPendiente } from '@/lib/tramites/firma-pendiente';
import { respuestaDeValidacion } from '@/lib/identity/respuesta-validacion';
import { AnilloVigencia } from '@/components/atom/modules/AnilloVigencia';
import { formatFechaHora } from '@/lib/format/date';
import { vigenciaDeIdentidad } from '@/lib/identity/vigencia';
import { estadoDeIdentidad, hitosDeIdentidad } from '@/lib/tramites/identidad-lectura';
import type { BiometricValidation, IdentityAuditEvent, InstanceSummary } from '@/lib/api/types/procedure-runtime';

const fila = {
  id: 'inst-1',
  referenceNumber: 'TR-0001',
  tenantId: 't-1',
  estado: 'asignado',
  identityValidationStatus: 'aprobado',
  modalidad: 'MATRICULAS',
} as unknown as InstanceSummary;

function Menu({ item }: { item: InstanceSummary }) {
  const { items } = useAdminTramiteAcciones({ item, isAdmin: true, onChanged: () => {} });
  const reenviar = items.find((i) => i.key === 'admin-reenviar-validacion');
  return (
    <button type="button" disabled={reenviar?.disabled}>
      {reenviar?.label}
    </button>
  );
}

const vencida = {
  validationId: null,
  partyRole: 'comprador',
  ordinal: 1,
  name: 'Ana',
  email: 'ana@correo.co',
  status: 'vencida',
  captureUrl: null,
  captureExpiresAt: null,
  esFlujoManual: false,
  identidadVencida: true,
};

beforeEach(() => vi.clearAllMocks());

describe('Bug #15279 — listado y menú', () => {
  it('la parte pendiente se lee «Identidad vencida»; sin la marca sigue «Sin firma»', () => {
    expect(firmaTexto('pendiente', true).label).toBe('Identidad vencida');
    expect(firmaTexto('pendiente', false).label).toBe('Sin firma');
    expect(firmaTexto('firmado', true).label).toBe('Firmado');
  });

  it('«Reenviar validación» queda habilitada con identidad aprobada pero vencida', () => {
    const { rerender } = render(<ToastProvider><Menu item={fila} /></ToastProvider>);
    expect(screen.getByRole('button', { name: 'Reenviar validación' })).toBeDisabled();

    rerender(<ToastProvider><Menu item={{ ...fila, identidadVencida: true }} /></ToastProvider>);
    expect(screen.getByRole('button', { name: 'Reenviar validación' })).toBeEnabled();
  });
});

describe('Bug #15279 — cuadro «Reenviar validación»', () => {
  it('lista la identidad vencida marcada como tal y no envía nada hasta que el gestor lo pide', async () => {
    const user = userEvent.setup();
    mocks.adminListValidacionesReenviables.mockResolvedValue({ personas: [vencida] });
    mocks.adminReenviarValidacionesLote.mockResolvedValue({
      items: [{ validationId: 'v-n', partyRole: 'comprador', ordinal: 1, ok: true, queued: false, email: 'ana@correo.co' }],
    });
    render(
      <ReenviarValidacionIdentidadModal
        open
        onClose={() => {}}
        instanceId="inst-1"
        referenceNumber="TR-0001"
        initialValidationId="v-aprobada"
        initialPersona={{ partyRole: 'comprador', name: 'Ana' }}
        onSuccess={() => {}}
        onError={() => {}}
      />,
    );

    const persona = await screen.findByRole('group', { name: 'Comprador · Ana' });
    expect(within(persona).getByText('Identidad vencida')).toBeInTheDocument();
    expect(within(persona).getByRole('checkbox')).toBeChecked();
    expect(screen.queryByText(/ya no está pendiente de firma/)).not.toBeInTheDocument();
    expect(mocks.adminReenviarValidacionesLote).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Reenviar' }));
    await waitFor(() =>
      expect(mocks.adminReenviarValidacionesLote).toHaveBeenCalledWith(
        'inst-1',
        [{ validationId: null, partyRole: 'comprador', ordinal: 1, email: null }],
        undefined,
      ),
    );
    expect(await screen.findByText('Validación de identidad reenviada.')).toBeInTheDocument();
  });
});

describe('Bug #15279 — la persona pedida y la parte vencida', () => {
  it('si la pedida no está, no marca a otra en su lugar', async () => {
    mocks.adminListValidacionesReenviables.mockResolvedValue({ personas: [vencida] });
    render(
      <ReenviarValidacionIdentidadModal
        open
        onClose={() => {}}
        instanceId="inst-1"
        referenceNumber="TR-0001"
        initialValidationId="v-otra"
        initialPersona={{ partyRole: 'vendedor', name: 'Luis' }}
        onSuccess={() => {}}
        onError={() => {}}
      />,
    );

    expect(await screen.findByRole('checkbox', { name: 'Comprador · Ana' })).not.toBeChecked();
    expect(screen.getByText(/ya no está pendiente de firma/)).toBeInTheDocument();
  });

  it('solo se marca la parte que trae `partesIdentidadVencida`', () => {
    const row = { identidadVencida: true, partesIdentidadVencida: ['comprador'] };
    expect(parteConIdentidadVencida(row, 'comprador')).toBe(true);
    expect(parteConIdentidadVencida(row, 'vendedor')).toBe(false);
  });
});

describe('Bug #15279 — error identidad_vencida', () => {
  const problem = {
    title: 'identidad_vencida',
    partesSinFirma: [{ parte: 'comprador', notificacion: 'identidad_vencida' }],
  };

  it('remite a «Reenviar validación» y nunca dice que ya tiene el enlace', () => {
    expect(esFirmaPendiente(problem)).toBe(true);
    for (const contexto of ['asignado', 'wizard'] as const) {
      const msg = mensajeFirmaPendiente(problem, contexto);
      expect(msg).toContain('La identidad del comprador venció.');
      expect(msg).toContain('«Reenviar validación»');
      expect(msg).not.toMatch(/ya tiene el enlace/i);
    }
  });

  it('al radicar llega como firma_pendiente con la parte marcada vencida', () => {
    const msg = mensajeFirmaPendiente({
      title: 'firma_pendiente',
      partesSinFirma: [
        { parte: 'comprador', notificacion: 'identidad_vencida' },
        { parte: 'vendedor', notificacion: 'ya_en_curso' },
      ],
    });
    expect(msg).toContain('La identidad del comprador venció.');
    expect(msg).toContain('También falta la firma del vendedor.');
  });

  it('sin partes da el mensaje genérico de identidad vencida', () => {
    expect(mensajeFirmaPendiente({ title: 'identidad_vencida' }, 'asignado')).toContain(
      'La identidad de una de las partes venció.',
    );
  });
});

describe('Bug #15279 — detalle de la persona', () => {
  it('con puedeRevalidar no la anuncia como validada', () => {
    const r = respuestaDeValidacion(
      { status: 'aprobado', provider: 'kyverum', validatedAt: new Date().toISOString() } as BiometricValidation,
      { enviarEnlace: true, revalidar: true, validacionManual: false, regenerarEnlace: false, revisar: false },
    );
    expect(r.titulo).toBe('La identidad venció');
    expect(r.texto).toContain('Puedes reenviar la validación.');
  });
});

describe('Bug #15279 — tracking del vencimiento', () => {
  const aprobada = { status: 'aprobado', name: 'Ana', provider: 'kyverum', expired: false } as BiometricValidation;
  const eventos = [
    { stage: 'identidad_aprobada', outcome: 'aprobado', resultado: 'aprobado', occurredAt: '2026-10-01T10:00:00Z' },
    { stage: 'identidad_vencida', outcome: 'expirado', resultado: null, conservaFirma: false, occurredAt: '2026-10-31T05:00:00Z' },
  ] as unknown as IdentityAuditEvent[];

  it('muestra «Identidad vencida» con su fecha y mantiene la aprobación anterior', () => {
    const hitos = hitosDeIdentidad(aprobada, eventos);
    expect(hitos.map((h) => h.titulo)).toEqual(['Identidad vencida', 'Identidad aprobada']);
    expect(hitos[0]!.cuando).toBe('2026-10-31T05:00:00Z');
    expect(estadoDeIdentidad(aprobada, new Date(), eventos).label).toBe('Identidad vencida');
  });
});

describe('Bug #15279 — «Ver proceso» de una aprobada vencida', () => {
  const v = {
    status: 'aprobado',
    provider: 'kyverum',
    expired: false,
    vigenciaHasta: '2026-12-12T05:00:00Z',
  } as BiometricValidation;
  const acciones = { enviarEnlace: false, validacionManual: true, regenerarEnlace: false, revisar: false };

  it('dice que se puede reenviar y mantiene la manual como alternativa', () => {
    expect(respuestaDeValidacion(v, { ...acciones, revalidar: true }).texto).toBe(
      'El trámite quedó sin firma. Puedes reenviar la validación o hacer la validación manual.',
    );
  });

  it('el aviso lleva la fecha y hora del vencimiento, no el último día vigente', () => {
    render(
      <AnilloVigencia
        vigencia={vigenciaDeIdentidad(v, Date.parse('2026-12-29T12:00:00Z'))!}
        respuesta={respuestaDeValidacion(v, { ...acciones, revalidar: true })}
        vencioEn={formatFechaHora(v.vigenciaHasta)}
      />,
    );
    expect(screen.getByText(/Venció el 12\/12\/2026 00:00\./)).toBeInTheDocument();
  });
});

describe('Bug #15279 — hitos heredados de una validación anterior', () => {
  const nueva = { status: 'aprobado', name: 'Ana', provider: 'kyverum', expired: false } as BiometricValidation;
  const eventos = [
    { stage: 'identidad_aprobada', resultado: 'aprobado', validacionAnteriorId: 'v-vieja', occurredAt: '2026-10-01T10:00:00Z' },
    { stage: 'identidad_vencida', conservaFirma: false, validacionAnteriorId: 'v-vieja', occurredAt: '2026-10-31T05:00:00Z' },
  ] as unknown as IdentityAuditEvent[];

  it('una validación nueva aprobada no sale como vencida y el historial heredado se conserva', () => {
    expect(estadoDeIdentidad(nueva, new Date(), eventos).label).toBe('Identidad aprobada');
    expect(hitosDeIdentidad(nueva, eventos).map((h) => h.titulo)).toEqual(['Identidad vencida', 'Identidad aprobada']);
  });
});


describe('Bug #15279 — la solicitud de envío que no salió', () => {
  const eventos = [
    { stage: 'send', outcome: 'ok', occurredAt: '2026-10-01T10:00:00Z' },
    { stage: 'resend', outcome: 'ok', occurredAt: '2026-12-29T10:00:00Z' },
  ] as unknown as IdentityAuditEvent[];
  const titulos = (status: string, evs = eventos) =>
    hitosDeIdentidad({ status, name: 'Ana' } as BiometricValidation, evs).map((h) => h.titulo);

  it.each(['error_envio', 'pendiente_envio'])('en %s no afirma que el enlace salió', (status) => {
    expect(titulos(status)).toEqual(['Se pidió reenviar el enlace', 'Se envió el enlace']);
    expect(titulos(status, eventos.slice(0, 1))).toEqual(['Se pidió enviar el enlace']);
  });

  it('con el envío hecho sigue diciendo que se reenvió', () => {
    expect(titulos('enviado')[0]).toBe('Se reenvió el enlace');
  });
});
