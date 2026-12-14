/**
 * HU #12788 / #14206 — Ver abre sin force; force=true solo desde «Reintentar» (sin CTA Re-generar).
 *
 *   · «Ver expediente consolidado (PDF)» → GET …/consolidado/entrega?tipo=consolidado (sin force)
 *   · «Reintentar» (aviso fallo)         → POST …/consolidado?force=true
 */
import { StrictMode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { GenerarConsolidadoResult, ProcedureAttachment } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({
  generarConsolidado: vi.fn(),
  entregarConsolidado: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  openLoadingDocumentTab: vi.fn(() => ({}) as Window),
  openObjectUrlInWindow: vi.fn(),
  showDocumentTabError: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    generarConsolidado: mocks.generarConsolidado,
    entregarConsolidado: mocks.entregarConsolidado,
    fetchAttachmentPreviewUrl: mocks.fetchAttachmentPreviewUrl,
    downloadAttachment: mocks.downloadAttachment,
  },
}));

vi.mock('@/lib/documents/open-document-tab', () => ({
  openLoadingDocumentTab: mocks.openLoadingDocumentTab,
  openObjectUrlInWindow: mocks.openObjectUrlInWindow,
  showDocumentTabError: mocks.showDocumentTabError,
}));

import { resolveApiUrl } from '@/lib/api/client';
import ExpedienteVisor from '@/components/operacion/ExpedienteVisor';

const INSTANCE = 'inst-12788';
const VER = { name: 'Ver expediente consolidado (PDF)' };
const REINTENTAR = { name: 'Reintentar la regeneración del consolidado' };
/** Parámetros de la apertura: el consolidado del wizard, sin force. */
const ENTREGA = { tipo: 'consolidado' };

const CONSOLIDADO_PREVIO: ProcedureAttachment = {
  id: 'att-cons-v1',
  tipo: 'consolidado',
  filename: 'consolidado.pdf',
  mimetype: 'application/pdf',
} as ProcedureAttachment;

function resultado(attachmentId: string): GenerarConsolidadoResult {
  return {
    document: { attachmentId, tipo: 'consolidado', filename: `${attachmentId}.pdf`, sha256: 'h' },
    incompleto: false,
    documentosFaltantes: [],
    avisosCascada: [],
  };
}

let objectUrlSeq = 0;

beforeEach(() => {
  vi.clearAllMocks();
  objectUrlSeq = 0;
  // Sin URL prefirmada → cae a /download: el binario viene del backend en cada apertura.
  mocks.fetchAttachmentPreviewUrl.mockRejectedValue(new Error('preview_url_empty'));
  mocks.downloadAttachment.mockImplementation(async (_i: string, attachmentId: string) => ({
    blob: new Blob([`%PDF-${attachmentId}`], { type: 'application/pdf' }),
    filename: `${attachmentId}.pdf`,
    mimetype: 'application/pdf',
  }));
  vi.stubGlobal('URL', Object.assign(URL, {
    createObjectURL: vi.fn(() => `blob:mock-${++objectUrlSeq}`),
    revokeObjectURL: vi.fn(),
  }));
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('HU #12788 AC1 — bandera vigente: abrir el visor va sin force y muestra el PDF en caché', () => {
  it('«Ver expediente» pide la entrega (tipo=consolidado) sin force y nunca el POST', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v1'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);

    await user.click(screen.getByRole('button', VER));

    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(mocks.entregarConsolidado).toHaveBeenCalledTimes(1);
    expect(mocks.entregarConsolidado).toHaveBeenCalledWith(INSTANCE, ENTREGA);
    // Contrato: ningún force viaja en la apertura y el POST de generación no se usa.
    expect(mocks.entregarConsolidado.mock.calls[0][1]).not.toHaveProperty('force');
    expect(mocks.generarConsolidado).not.toHaveBeenCalled();
  });

  it('Bug #14912 — con visorUrl la pestaña va directo a la URL del API, sin bajar el blob', async () => {
    const VISOR = '/api/v1/visor-documento/tk/consolidado_FT1-1_ABC123.pdf';
    const fetchSpy = vi.spyOn(globalThis, 'fetch');
    mocks.fetchAttachmentPreviewUrl.mockResolvedValue({
      url: 'https://storage.test/firmada',
      expiresAt: '2026-12-14T00:00:00Z',
      visorUrl: VISOR,
    });
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v1'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);

    await user.click(screen.getByRole('button', VER));

    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(mocks.openObjectUrlInWindow.mock.calls[0][0]).toBe(resolveApiUrl(VISOR));
    expect(fetchSpy).not.toHaveBeenCalled();
    expect(mocks.downloadAttachment).not.toHaveBeenCalled();
    fetchSpy.mockRestore();
  });

  it('Bug #14912 — sin visorUrl se conserva el blob local', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v1'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);

    await user.click(screen.getByRole('button', VER));

    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(String(mocks.openObjectUrlInWindow.mock.calls[0][0])).toMatch(/^blob:/);
  });

  it('abre el adjunto cacheado que devuelve el backend (mismo attachmentId previo)', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v1'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);

    await user.click(screen.getByRole('button', VER));

    await waitFor(() =>
      expect(mocks.downloadAttachment).toHaveBeenCalledWith(
        INSTANCE,
        'att-cons-v1',
        undefined,
        'att-cons-v1.pdf',
      ),
    );
    expect(mocks.openObjectUrlInWindow).toHaveBeenCalledWith('blob:mock-1', expect.anything());
  });

  it('sin consolidado previo (primera apertura) también va sin force', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-nuevo'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[]} />);

    expect(screen.queryByRole('button', { name: /Re-generar expediente consolidado/i })).toBeNull();
    await user.click(screen.getByRole('button', VER));

    await waitFor(() => expect(mocks.entregarConsolidado).toHaveBeenCalledWith(INSTANCE, ENTREGA));
  });
});

describe('HU #12788 AC2 — bandera en false: se reconstruye una sola vez (una única petición)', () => {
  it('bajo StrictMode, montar el visor no dispara ninguna petición de consolidado', () => {
    render(
      <StrictMode>
        <ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />
      </StrictMode>,
    );
    expect(mocks.entregarConsolidado).not.toHaveBeenCalled();
  });

  it('un doble clic rápido en «Ver expediente» envía una sola petición', async () => {
    let resolver: (r: GenerarConsolidadoResult) => void = () => undefined;
    mocks.entregarConsolidado.mockImplementation(
      () => new Promise<GenerarConsolidadoResult>((res) => (resolver = res)),
    );
    render(
      <StrictMode>
        <ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />
      </StrictMode>,
    );
    const boton = screen.getByRole('button', VER);

    // Dos clics en el mismo lote de act: React aún no re-renderizó, `disabled` no protege; el
    // candado síncrono (ref) es lo único que impide la segunda petición.
    act(() => {
      boton.click();
      boton.click();
    });

    await waitFor(() => expect(mocks.entregarConsolidado).toHaveBeenCalledTimes(1));
    await act(async () => {
      resolver(resultado('att-cons-v2'));
    });
    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    expect(mocks.entregarConsolidado).toHaveBeenCalledTimes(1);
    expect(mocks.entregarConsolidado).toHaveBeenCalledWith(INSTANCE, ENTREGA);
  });

  it('muestra el PDF reconstruido (attachmentId nuevo que devuelve el backend)', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v2'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);

    await user.click(screen.getByRole('button', VER));

    await waitFor(() =>
      expect(mocks.downloadAttachment).toHaveBeenCalledWith(
        INSTANCE,
        'att-cons-v2',
        undefined,
        'att-cons-v2.pdf',
      ),
    );
    expect(mocks.downloadAttachment).not.toHaveBeenCalledWith(
      INSTANCE,
      'att-cons-v1',
      expect.anything(),
      expect.anything(),
    );
  });
});

describe('HU #12788 AC3 / #14206 — force=true solo desde Reintentar (sin CTA Re-generar)', () => {
  const falloEntrega = (): GenerarConsolidadoResult => ({
    ...resultado('att-cons-v1'),
    regenerado: false,
    avisosCascada: ['consolidado: adjunto_no_disponible'],
  });

  it('«Reintentar» llama generarConsolidado(instanceId, undefined, true)', async () => {
    mocks.entregarConsolidado.mockResolvedValue(falloEntrega());
    mocks.generarConsolidado.mockResolvedValue(resultado('att-cons-v3'));
    const onAttachmentsChange = vi.fn();
    const user = userEvent.setup();
    render(
      <ExpedienteVisor
        instanceId={INSTANCE}
        attachments={[CONSOLIDADO_PREVIO]}
        consolidadoWizard={{
          estado: 'desactualizado',
          generadoEn: '2026-09-20T15:05:00Z',
          origen: 'system',
          definitivo: false,
          modo: null,
        }}
        onAttachmentsChange={onAttachmentsChange}
      />,
    );

    await user.click(screen.getByRole('button', VER));
    await screen.findByTestId('aviso-fallo-regeneracion');
    const entregarAntes = mocks.entregarConsolidado.mock.calls.length;
    await user.click(screen.getByRole('button', REINTENTAR));

    await waitFor(() => expect(mocks.generarConsolidado).toHaveBeenCalledWith(INSTANCE, undefined, true));
    expect(mocks.entregarConsolidado).toHaveBeenCalledTimes(entregarAntes);
    expect(screen.queryByRole('button', { name: /Re-generar expediente consolidado/i })).toBeNull();
  });

  it('mantiene el aviso de FUR no regenerado de la HU #11642 tras Reintentar con force', async () => {
    mocks.entregarConsolidado.mockResolvedValue(falloEntrega());
    mocks.generarConsolidado.mockResolvedValue({
      ...resultado('att-cons-v3'),
      avisosCascada: ['fur: provider_unavailable'],
    });
    const user = userEvent.setup();
    render(
      <ExpedienteVisor
        instanceId={INSTANCE}
        attachments={[CONSOLIDADO_PREVIO]}
        consolidadoWizard={{
          estado: 'desactualizado',
          generadoEn: '2026-09-20T15:05:00Z',
          origen: 'system',
          definitivo: false,
          modo: null,
        }}
      />,
    );

    await user.click(screen.getByRole('button', VER));
    await screen.findByTestId('aviso-fallo-regeneracion');
    await user.click(screen.getByRole('button', REINTENTAR));

    expect(await screen.findByRole('alert')).toHaveTextContent(/No se pudo regenerar el FUR/);
    expect(mocks.generarConsolidado).toHaveBeenCalledWith(INSTANCE, undefined, true);
  });

  it('en estado final no hay CTA Re-generar; solo Ver', () => {
    render(
      <ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} status="aprobado" />,
    );
    expect(screen.queryByRole('button', { name: /Re-generar expediente consolidado/i })).toBeNull();
    expect(screen.getByRole('button', VER)).toBeEnabled();
  });
});

describe('HU #12788 AC4 — tras editar, reabrir el visor no reutiliza un PDF viejo del cliente', () => {
  it('cada apertura pide el consolidado al backend y abre un object URL nuevo', async () => {
    mocks.entregarConsolidado
      .mockResolvedValueOnce(resultado('att-cons-v1'))
      // El gestor editó un campo: el backend invalidó la vigencia y devuelve un consolidado nuevo.
      .mockResolvedValueOnce(resultado('att-cons-v2'));
    const onBefore = vi.fn(async () => undefined);
    const user = userEvent.setup();
    render(
      <ExpedienteVisor
        instanceId={INSTANCE}
        attachments={[CONSOLIDADO_PREVIO]}
        onBeforeGenerateConsolidado={onBefore}
      />,
    );

    await user.click(screen.getByRole('button', VER));
    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(1));
    await user.click(screen.getByRole('button', VER));
    await waitFor(() => expect(mocks.openObjectUrlInWindow).toHaveBeenCalledTimes(2));

    expect(mocks.entregarConsolidado).toHaveBeenCalledTimes(2);
    expect(mocks.entregarConsolidado.mock.calls).toEqual([[INSTANCE, ENTREGA], [INSTANCE, ENTREGA]]);
    expect(onBefore).toHaveBeenCalledTimes(2);
    expect(mocks.downloadAttachment.mock.calls.map((c) => c[1])).toEqual([
      'att-cons-v1',
      'att-cons-v2',
    ]);
    const urls = mocks.openObjectUrlInWindow.mock.calls.map((c) => c[0]);
    expect(urls).toEqual(['blob:mock-1', 'blob:mock-2']);
    expect(new Set(urls).size).toBe(2);
  });

  it('el botón tiene nombre accesible y se habilita de nuevo tras abrir', async () => {
    mocks.entregarConsolidado.mockResolvedValue(resultado('att-cons-v1'));
    const user = userEvent.setup();
    render(<ExpedienteVisor instanceId={INSTANCE} attachments={[CONSOLIDADO_PREVIO]} />);
    const boton = screen.getByRole('button', VER);

    await user.click(boton);

    await waitFor(() => expect(boton).toBeEnabled());
    screen.getAllByRole('button').forEach((b) => {
      expect(b.getAttribute('aria-label') || b.textContent?.trim()).toBeTruthy();
    });
  });
});
