import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type { ChecklistView, InstanceSummary, ProcedureAttachment } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({
  getChecklist: vi.fn(),
  getAttachments: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  getDocumentoVersiones: vi.fn(),
  fetchDocumentoVersionPreviewUrl: vi.fn(),
  downloadDocumentoVersion: vi.fn(),
}));

const permisos = vi.hoisted(() => ({ isSuperAdmin: false }));
vi.mock('@/hooks/usePermissions', () => ({ usePermissions: () => permisos }));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
}));

import { TramiteDetalleDocumentos } from '@/components/operacion/detalle/TramiteDetalleDocumentos';

const ITEM: InstanceSummary = {
  id: 'inst-1',
  referenceNumber: 'TR-001',
  modalidad: 'TRASPASO',
  estado: 'entregado',
  placa: 'ABC123',
  vin: 'VIN-XYZ-001',
  vehiculoMarca: 'Toyota',
  vehiculoLinea: 'Corolla',
  compradorNombre: 'Carlos Mendoza',
  compradorDocumento: '12345678',
  organismoTransito: 'Secretaría de Movilidad Bogotá',
  pasoActual: 6,
  totalPasos: 6,
  createdAt: '2026-06-18T00:00:00Z',
  draftFinalizedAt: null,
  identityValidationStatus: null,
  signaturePending: false,
  canSubmit: true,
  prioritario: false,
  tenantId: '11111111-1111-1111-1111-111111111111',
  companiaNombre: null,
};

function checklist(items: ChecklistView['items']): ChecklistView {
  return { items, faltanObligatorios: items.filter((i) => i.obligatorio && !i.satisfied).length, completo: items.every((i) => i.satisfied) };
}

const ATTACHMENT_SOAT: ProcedureAttachment = {
  id: 'att-soat',
  tipo: 'soat',
  filename: 'soat_vigente.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 204800,
  sha256: 'abc123',
  source: 'user',
  uploadedAt: '2026-06-20T10:00:00Z',
};

const ATTACHMENT_EXTRA: ProcedureAttachment = {
  id: 'att-extra',
  tipo: 'factura',
  filename: 'factura_compra.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 51200,
  sha256: 'def456',
  source: 'user',
  uploadedAt: '2026-06-21T09:30:00Z',
};

const ATTACHMENT_SYSTEM: ProcedureAttachment = {
  id: 'att-system',
  tipo: 'fur',
  filename: 'fur_generado.pdf',
  mimetype: 'application/pdf',
  sizeBytes: 30000,
  sha256: 'ghi789',
  source: 'system',
  uploadedAt: '2026-06-22T09:30:00Z',
};

beforeEach(() => {
  vi.clearAllMocks();
});

describe('TramiteDetalleDocumentos', () => {
  it('muestra el estado de cargando mientras llega la respuesta', () => {
    mocks.getChecklist.mockReturnValue(new Promise(() => {}));
    mocks.getAttachments.mockReturnValue(new Promise(() => {}));

    const { container } = render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    const cargando = container.querySelector('[aria-label="Cargando documentos del trámite"]');
    expect(cargando).toBeInTheDocument();
    expect(cargando).toHaveAttribute('aria-busy', 'true');
  });

  it('muestra error con reintento y recarga al hacer clic', async () => {
    const user = userEvent.setup();
    mocks.getChecklist.mockRejectedValueOnce(new Error('Fallo de red'));
    mocks.getAttachments.mockResolvedValue([]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByRole('alert')).toHaveTextContent('Fallo de red');

    mocks.getChecklist.mockResolvedValueOnce(checklist([]));
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByText('Este trámite no tiene requisitos ni documentos registrados.')).toBeInTheDocument();
    expect(mocks.getChecklist).toHaveBeenCalledTimes(2);
  });

  it('muestra el estado vacío cuando no hay requisitos ni adjuntos', async () => {
    mocks.getChecklist.mockResolvedValue(checklist([]));
    mocks.getAttachments.mockResolvedValue([]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(
      await screen.findByText('Este trámite no tiene requisitos ni documentos registrados.'),
    ).toBeInTheDocument();
  });

  it('muestra badge mockup por requisito (Adjunto / Sin adjuntar)', async () => {
    mocks.getChecklist.mockResolvedValue(
      checklist([
        { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: true },
        { key: 'tecno', label: 'Revisión tecnomecánica', obligatorio: true, docTipo: 'tecno', satisfied: false },
        { key: 'poder', label: 'Poder autenticado', obligatorio: false, docTipo: 'poder', satisfied: false },
      ]),
    );
    mocks.getAttachments.mockResolvedValue([]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByText('✓ Adjunto')).toBeInTheDocument();
    expect(screen.getAllByText('Sin adjuntar')).toHaveLength(2);
  });

  it('el estado de un requisito sale de satisfied, no de si hay un adjunto cargado', async () => {
    // El SOAT tiene un adjunto cargado, pero el checklist todavía NO lo marca satisfecho
    // (p. ej. está pendiente de validación). El badge debe leer "Pendiente", no "Cumplido".
    mocks.getChecklist.mockResolvedValue(
      checklist([
        { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: false },
      ]),
    );
    mocks.getAttachments.mockResolvedValue([ATTACHMENT_SOAT]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    const fila = await screen.findByText('SOAT vigente');
    const li = fila.closest('li');
    expect(li).not.toBeNull();
    expect(within(li as HTMLElement).getByText('Sin adjuntar')).toBeInTheDocument();
    expect(within(li as HTMLElement).queryByText('✓ Adjunto')).not.toBeInTheDocument();
    // El adjunto SÍ está cargado: el botón de descarga se ofrece igual, aunque el requisito no
    // esté satisfecho todavía.
    expect(
      within(li as HTMLElement).getByRole('button', { name: 'Descargar soat_vigente.pdf' }),
    ).toBeInTheDocument();
  });

  it('distingue un requisito opcional de uno obligatorio', async () => {
    mocks.getChecklist.mockResolvedValue(
      checklist([
        { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: true },
        { key: 'poder', label: 'Poder autenticado', obligatorio: false, docTipo: 'poder', satisfied: false },
      ]),
    );
    mocks.getAttachments.mockResolvedValue([]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    const filaObligatoria = (await screen.findByText('SOAT vigente')).closest('li') as HTMLElement;
    const filaOpcional = screen.getByText('Poder autenticado').closest('li') as HTMLElement;

    expect(within(filaObligatoria).queryByText('Opcional')).not.toBeInTheDocument();
    expect(within(filaOpcional).getByText('Opcional')).toBeInTheDocument();
  });

  it('lleno: pinta requisitos y una tarjeta separada de otros adjuntos, excluyendo los de origen system', async () => {
    mocks.getChecklist.mockResolvedValue(
      checklist([
        { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: true },
      ]),
    );
    mocks.getAttachments.mockResolvedValue([ATTACHMENT_SOAT, ATTACHMENT_EXTRA, ATTACHMENT_SYSTEM]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    await screen.findByText('SOAT vigente');

    const otros = screen.getByRole('region', { name: 'Otros adjuntos' });
    expect(within(otros).getByText(/factura_compra\.pdf/)).toBeInTheDocument();
    // El adjunto que casa con el requisito (soat) no se repite aquí.
    expect(within(otros).queryByText(/soat_vigente\.pdf/)).not.toBeInTheDocument();
    // El adjunto de origen 'system' no se repite aquí (lo muestra la sección de trazabilidad).
    expect(within(otros).queryByText(/fur_generado\.pdf/)).not.toBeInTheDocument();
  });

  it('no pinta la tarjeta de otros adjuntos si todos los adjuntos casan con un requisito o son de sistema', async () => {
    mocks.getChecklist.mockResolvedValue(
      checklist([
        { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: true },
      ]),
    );
    mocks.getAttachments.mockResolvedValue([ATTACHMENT_SOAT, ATTACHMENT_SYSTEM]);

    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    await screen.findByText('SOAT vigente');
    expect(screen.queryByRole('region', { name: 'Otros adjuntos' })).not.toBeInTheDocument();
  });
});

// HU #15255 — documentos anteriores dentro de cada fila, solo para Super Admin.
const CHECKLIST_SOAT = checklist([
  { key: 'soat', label: 'SOAT vigente', obligatorio: true, docTipo: 'soat', satisfied: true },
]);

const VERSION_BASE = {
  tipo: 'soat',
  nombre: 'SOAT',
  mimetype: 'application/pdf',
  sizeBytes: 100,
  replacedByUserId: 'u1',
  replacedByName: 'Admin Demo',
  uploadedAt: '2026-06-01T10:00:00Z',
};

const VERSIONES = [
  {
    ...VERSION_BASE,
    versionId: 'ver-2',
    filename: 'soat_segundo.pdf',
    replacedAt: '2026-06-20T20:40:00Z',
    motivo: 'Placa equivocada',
    replacementAttachmentId: 'att-soat',
  },
  {
    ...VERSION_BASE,
    versionId: 'ver-1',
    filename: 'soat_primero.pdf',
    replacedAt: '2026-06-10T15:05:00Z',
    motivo: 'Vigencia vencida',
    replacementAttachmentId: 'ver-2',
  },
];

describe('TramiteDetalleDocumentos — documentos anteriores (HU #15255)', () => {
  beforeEach(() => {
    permisos.isSuperAdmin = true;
    mocks.getChecklist.mockResolvedValue(CHECKLIST_SOAT);
    mocks.getAttachments.mockResolvedValue([ATTACHMENT_SOAT]);
    mocks.getDocumentoVersiones.mockResolvedValue(VERSIONES);
    mocks.fetchDocumentoVersionPreviewUrl.mockResolvedValue({ url: 'https://x/y', expiresAt: '' });
    mocks.downloadDocumentoVersion.mockRejectedValue(new Error('sin red'));
  });

  it('AC1 — lista ambas versiones de la más reciente a la más antigua, con motivo, autor, fecha, Ver y Descargar', async () => {
    const user = userEvent.setup();
    render(<TramiteDetalleDocumentos instanceId="inst-1" tenantId="t-1" item={ITEM} />);

    const fila = within(
      await screen.findByRole('list', { name: 'Requisitos del trámite' }),
    ).getAllByRole('listitem')[0]!;
    await user.click(await within(fila).findByText('Documentos anteriores (2)'));

    const entradas = within(
      within(fila).getByRole('list', { name: 'Documentos anteriores de SOAT vigente' }),
    ).getAllByRole('listitem');
    expect(entradas[0]).toHaveTextContent('soat_segundo.pdf');
    expect(entradas[0]).toHaveTextContent('Reemplazado el 20/06/2026 15:40 por Admin Demo');
    expect(entradas[0]).toHaveTextContent('Motivo: Placa equivocada');
    expect(entradas[1]).toHaveTextContent('soat_primero.pdf');
    expect(mocks.getDocumentoVersiones).toHaveBeenCalledWith('inst-1', 't-1');

    await user.click(within(entradas[0]!).getByRole('button', { name: /^Ver documento anterior soat_segundo\.pdf/ }));
    expect(mocks.fetchDocumentoVersionPreviewUrl).toHaveBeenCalledWith('inst-1', 'ver-2', 't-1');
    expect(mocks.fetchAttachmentPreviewUrl).not.toHaveBeenCalled();

    await user.click(within(entradas[1]!).getByRole('button', { name: /^Descargar documento anterior soat_primero\.pdf/ }));
    expect(mocks.downloadDocumentoVersion).toHaveBeenCalledWith('inst-1', 'ver-1', 't-1', 'soat_primero.pdf');
  });

  it('un retiro sin reemplazo dice «Retirado» y aparece aunque no quede fila', async () => {
    mocks.getDocumentoVersiones.mockResolvedValue([
      { ...VERSIONES[0], versionId: 'ret', tipo: 'aduana', nombre: 'Aduana', replacementAttachmentId: null },
    ]);
    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByText(/Retirado el 20\/06\/2026 15:40 por Admin Demo/)).toBeInTheDocument();
    expect(screen.getByRole('list', { name: 'Documentos anteriores de Aduana' })).toBeInTheDocument();
  });

  it('AC2 — otro rol no ve la sección ni la marca, y no se piden las versiones', async () => {
    permisos.isSuperAdmin = false;
    mocks.getAttachments.mockResolvedValue([
      { ...ATTACHMENT_SOAT, id: 'att-viejo', filename: 'soat_viejo.pdf', isHistorico: true },
      ATTACHMENT_SOAT,
    ]);
    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByRole('button', { name: 'Descargar soat_vigente.pdf' })).toBeInTheDocument();
    expect(screen.queryByText(/Documentos anteriores/)).not.toBeInTheDocument();
    expect(screen.queryByText(/Versi[oó]n(es)? anterior/)).not.toBeInTheDocument();
    expect(screen.queryByText(/soat_viejo/)).not.toBeInTheDocument();
    expect(mocks.getDocumentoVersiones).not.toHaveBeenCalled();
  });

  it('muestra la carga y luego, sin versiones, el estado vacío', async () => {
    let resolver: (v: unknown[]) => void = () => {};
    mocks.getDocumentoVersiones.mockReturnValue(new Promise((r) => (resolver = r)));
    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByText('Cargando documentos anteriores…')).toBeInTheDocument();
    resolver([]);
    expect(await screen.findByText('Este trámite no tiene documentos anteriores.')).toBeInTheDocument();
  });

  it('si falla lo dice, no tapa los vigentes y permite reintentar', async () => {
    const user = userEvent.setup();
    mocks.getDocumentoVersiones.mockRejectedValueOnce(new Error('500'));
    render(<TramiteDetalleDocumentos instanceId="inst-1" item={ITEM} />);

    expect(await screen.findByText('No se pudieron cargar los documentos anteriores.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Descargar soat_vigente.pdf' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar documentos anteriores' }));
    expect(await screen.findByText('Documentos anteriores (2)')).toBeInTheDocument();
  });
});
