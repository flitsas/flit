// HU #15256 (AC2) — la línea «Cambio de documento» en Auditoría, módulo Trámites.
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import type { AdminAuditLogEntry } from '@/lib/api/types';

const mocks = vi.hoisted(() => ({ fetchAdminAuditLog: vi.fn() }));
vi.mock('@/lib/api/audit', () => ({ fetchAdminAuditLog: mocks.fetchAdminAuditLog }));

import { Auditoria } from '@/components/atom/modules/Auditoria';

const CAMBIO: AdminAuditLogEntry = {
  id: 'log-doc',
  tenantType: 'COMPANY',
  module: 'tramites',
  entityName: 'tramite_documento',
  fieldName: 'soat',
  operation: 'update',
  result: 'success',
  changedBy: 'actor-11111111',
  changedByName: 'Super Admin Demo',
  targetEntityType: 'PROCEDURE_INSTANCE',
  targetEntityId: 'tramite-22222222',
  targetName: 'FT1-0000101',
  changedAt: '2026-12-28T20:40:00Z',
  oldValue: JSON.stringify({ archivo: 'soat-viejo.pdf', attachmentIds: ['a-1'] }),
  newValue: JSON.stringify({
    tramite: 'FT1-0000101',
    documento: 'soat',
    archivo: 'soat-nuevo.pdf',
    motivo: 'La póliza estaba vencida.',
  }),
};

function responder(...data: AdminAuditLogEntry[]) {
  mocks.fetchAdminAuditLog.mockResolvedValue({ data, totalCount: data.length, page: 1, pageSize: 20 });
}

const tabla = () => screen.findByRole('table', { name: 'Registros de auditoría' });

beforeEach(() => mocks.fetchAdminAuditLog.mockReset());

describe('HU15256 — Auditoría, cambio de documento', () => {
  it('muestra trámite, documento, Super Admin, motivo y fecha', async () => {
    responder(CAMBIO);
    render(<Auditoria />);

    const t = await tabla();
    expect(within(t).getByText('Cambio de documento')).toBeInTheDocument();
    expect(within(t).getByText('FT1-0000101 · SOAT')).toBeInTheDocument();
    expect(within(t).getByText('Super Admin Demo')).toBeInTheDocument();
    expect(within(t).getByText('Super Admin')).toBeInTheDocument();
    expect(within(t).getByText('Motivo: La póliza estaba vencida.')).toBeInTheDocument();
    expect(within(t).getByText(/28\/12\/2026/)).toBeInTheDocument();
    expect(within(t).getAllByRole('row')[1]).toHaveAccessibleName(
      /FT1-0000101 · SOAT.*La póliza estaba vencida/,
    );
  });

  it('no ofrece editar ni borrar', async () => {
    responder(CAMBIO);
    render(<Auditoria />);

    expect(within(await tabla()).queryByRole('button')).not.toBeInTheDocument();
  });

  it('distingue el retiro y la carga, y usa el radicado del detalle si no llega resuelto', async () => {
    responder(
      { ...CAMBIO, id: 'r', operation: 'delete', targetName: null },
      { ...CAMBIO, id: 'c', operation: 'create' },
    );
    render(<Auditoria />);

    const t = await tabla();
    expect(within(t).getByText('Documento retirado')).toBeInTheDocument();
    expect(within(t).getByText('Documento adjuntado')).toBeInTheDocument();
    expect(within(t).getAllByText('FT1-0000101 · SOAT')).toHaveLength(2);
  });

  it('un detalle ilegible no rompe la fila', async () => {
    responder({ ...CAMBIO, newValue: '{roto', targetName: null });
    render(<Auditoria />);

    expect(within(await tabla()).getByText('tramite-… · SOAT')).toBeInTheDocument();
  });
});
