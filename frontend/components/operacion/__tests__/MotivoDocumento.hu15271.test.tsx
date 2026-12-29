/**
 * HU #15271 — el asistente pide el motivo cuando el Super Admin reemplaza o borra un documento.
 * Checklist (slots y carga masiva), certificado de blindaje, certificado de Cámara de Comercio y
 * transformaciones. Cliente HTTP y permisos simulados: no hay red.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ChecklistView, ProcedureAttachment } from '@/lib/api/types/procedure-runtime';

const mocks = vi.hoisted(() => ({
  esSuperAdmin: true,
  getChecklist: vi.fn(),
  getAttachments: vi.fn(),
  getInstance: vi.fn(),
  listOcrTipos: vi.fn(),
  analyzeDocument: vi.fn(),
  persistOcrFields: vi.fn(),
  uploadAttachment: vi.fn(),
  deleteAttachment: vi.fn(),
  adminCargarDocumento: vi.fn(),
  getActors: vi.fn(),
  saveActors: vi.fn(),
  runtPersonLookup: vi.fn(),
  ruesPersonLookup: vi.fn(),
  lookupLegalRepresentativeByNit: vi.fn(),
  getCamaraComercioRequirements: vi.fn(),
  patchFieldValues: vi.fn(),
  analyzeBatch: vi.fn(),
}));

vi.mock('@/hooks/usePermissions', () => ({
  usePermissions: () => ({ isSuperAdmin: mocks.esSuperAdmin, permissions: [] }),
}));
vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));

import { DocumentChecklist } from '@/components/operacion/DocumentChecklist';
import { BlindajeDeclaracionCard } from '@/components/operacion/BlindajeDeclaracionCard';
import { CamaraComercioUpload } from '@/components/operacion/CamaraComercioUpload';
import { resetTiposOcrCache, useProcedureDocuments } from '@/hooks/useProcedureDocuments';
import { ActorsForm } from '@/components/operacion/ActorsForm';
import { useProcedureBatchUpload } from '@/hooks/useProcedureBatchUpload';

const INSTANCE = 'inst-1';

const CHECKLIST: ChecklistView = {
  items: [
    { key: 'cedula', label: 'Cédula del comprador', obligatorio: true, docTipo: 'cedula', satisfied: true },
    { key: 'soat', label: 'SOAT vigente', obligatorio: false, docTipo: 'soat', satisfied: false },
  ],
  faltanObligatorios: 0,
  completo: true,
};

function adjunto(tipo: string, id = 'att-1'): ProcedureAttachment {
  return {
    id,
    tipo,
    filename: `${tipo}.pdf`,
    mimetype: 'application/pdf',
    sizeBytes: 2048,
    sha256: 'abc',
    source: 'upload',
    uploadedAt: '2026-06-18T00:00:00Z',
  };
}

const pdf = (name = 'nuevo.pdf') => new File(['%PDF'], name, { type: 'application/pdf' });

const dialogo = () => screen.getByRole('dialog');
const escribirMotivo = (texto: string) =>
  userEvent.type(within(dialogo()).getByLabelText('Motivo'), texto);
const pulsar = (nombre: RegExp | string) =>
  userEvent.click(within(dialogo()).getByRole('button', { name: nombre }));

async function renderChecklist() {
  render(<DocumentChecklist instanceId={INSTANCE} />);
  await screen.findByRole('button', { name: /Borrar Cédula/ });
}

beforeEach(() => {
  vi.clearAllMocks();
  resetTiposOcrCache();
  mocks.esSuperAdmin = true;
  mocks.getChecklist.mockResolvedValue(CHECKLIST);
  mocks.getAttachments.mockResolvedValue([adjunto('cedula')]);
  mocks.getInstance.mockResolvedValue({ fieldValues: [] });
  mocks.listOcrTipos.mockResolvedValue([]);
  mocks.persistOcrFields.mockResolvedValue(undefined);
  mocks.uploadAttachment.mockResolvedValue({ id: 'att-2' });
  mocks.deleteAttachment.mockResolvedValue(undefined);
  mocks.adminCargarDocumento.mockResolvedValue({ attachmentId: 'att-2' });
});

describe('AC1 — reemplazar con motivo', () => {
  it('abre la ventana, pide el motivo y reemplaza con la operación administrativa', async () => {
    await renderChecklist();
    fireEvent.change(screen.getByLabelText(/Subir Cédula/), { target: { files: [pdf()] } });

    expect(await screen.findByRole('dialog', { name: 'Reemplazar documento' })).toBeInTheDocument();
    expect(mocks.uploadAttachment).not.toHaveBeenCalled();
    expect(within(dialogo()).getByRole('button', { name: /cerrar/i })).toBeInTheDocument();

    await escribirMotivo('  El anterior estaba ilegible  ');
    await pulsar('Reemplazar archivo');

    await waitFor(() => expect(mocks.adminCargarDocumento).toHaveBeenCalledTimes(1));
    const [instanceId, input] = mocks.adminCargarDocumento.mock.calls[0];
    expect(instanceId).toBe(INSTANCE);
    expect(input).toMatchObject({
      tipo: 'cedula',
      observacion: 'El anterior estaba ilegible',
      attachmentId: 'att-1',
    });
    expect(input.file.name).toBe('nuevo.pdf');
    expect(mocks.uploadAttachment).not.toHaveBeenCalled();
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });

  it('si el guardado falla, la ventana sigue abierta con el error y se puede reintentar', async () => {
    mocks.adminCargarDocumento.mockRejectedValueOnce(new Error('El documento cambió mientras se guardaba.'));
    await renderChecklist();
    fireEvent.change(screen.getByLabelText(/Subir Cédula/), { target: { files: [pdf()] } });
    await screen.findByRole('dialog');
    await escribirMotivo('Corrección');
    await pulsar('Reemplazar archivo');

    expect(await within(dialogo()).findByText('El documento cambió mientras se guardaba.')).toBeInTheDocument();
    await pulsar('Reemplazar archivo');
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(mocks.adminCargarDocumento).toHaveBeenCalledTimes(2);
  });

  it('respaldo: si el servidor responde motivo_requerido, se pide el motivo y se guarda', async () => {
    mocks.getAttachments.mockResolvedValue([]);
    mocks.uploadAttachment.mockRejectedValue(
      Object.assign(new Error('x'), { status: 409, problem: { error: 'motivo_requerido' } }),
    );
    render(<DocumentChecklist instanceId={INSTANCE} />);
    fireEvent.change(await screen.findByLabelText(/Subir SOAT/), { target: { files: [pdf()] } });

    await screen.findByRole('dialog');
    await escribirMotivo('Ya había uno');
    await pulsar('Reemplazar archivo');
    await waitFor(() => expect(mocks.adminCargarDocumento).toHaveBeenCalledTimes(1));
  });
});

describe('AC2 — borrar con motivo', () => {
  it('pide el motivo y borra enviándolo', async () => {
    await renderChecklist();
    await userEvent.click(screen.getByRole('button', { name: /Borrar Cédula/ }));

    expect(await screen.findByRole('dialog', { name: 'Borrar documento' })).toBeInTheDocument();
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
    await escribirMotivo('Documento de otra persona');
    await pulsar('Borrar documento');

    await waitFor(() =>
      expect(mocks.deleteAttachment).toHaveBeenCalledWith(
        INSTANCE,
        'att-1',
        undefined,
        'Documento de otra persona',
      ),
    );
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });
});

describe('AC3 — sin motivo o cancelar no cambia nada', () => {
  it('con el motivo vacío o en blanco no deja confirmar', async () => {
    await renderChecklist();
    await userEvent.click(screen.getByRole('button', { name: /Borrar Cédula/ }));
    await screen.findByRole('dialog');

    const confirmar = within(dialogo()).getByRole('button', { name: 'Borrar documento' });
    expect(confirmar).toBeDisabled();
    await escribirMotivo('   ');
    expect(confirmar).toBeDisabled();
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
  });

  it('«Cancelar» no borra ni sube, y el foco del motivo arranca vacío al reabrir', async () => {
    await renderChecklist();
    await userEvent.click(screen.getByRole('button', { name: /Borrar Cédula/ }));
    await screen.findByRole('dialog');
    await escribirMotivo('algo');
    await pulsar('Cancelar');
    expect(screen.queryByRole('dialog')).toBeNull();

    fireEvent.change(screen.getByLabelText(/Subir Cédula/), { target: { files: [pdf()] } });
    await screen.findByRole('dialog');
    expect(within(dialogo()).getByLabelText('Motivo')).toHaveValue('');
    await pulsar('Cancelar');

    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
    expect(mocks.uploadAttachment).not.toHaveBeenCalled();
    expect(mocks.adminCargarDocumento).not.toHaveBeenCalled();
    expect(mocks.persistOcrFields).not.toHaveBeenCalled();
  });
});

describe('AC4 — primera carga', () => {
  it('adjunta sin pedir motivo', async () => {
    await renderChecklist();
    fireEvent.change(screen.getByLabelText(/Subir SOAT/), { target: { files: [pdf()] } });

    await waitFor(() => expect(mocks.uploadAttachment).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(mocks.adminCargarDocumento).not.toHaveBeenCalled();
  });
});

describe('AC5 — otro rol', () => {
  beforeEach(() => {
    mocks.esSuperAdmin = false;
  });

  it('reemplaza y borra como hoy, sin ventana', async () => {
    await renderChecklist();
    fireEvent.change(screen.getByLabelText(/Subir Cédula/), { target: { files: [pdf()] } });
    await waitFor(() => expect(mocks.uploadAttachment).toHaveBeenCalledTimes(1));
    await waitFor(() => expect(screen.getByRole('button', { name: /Borrar Cédula/ })).toBeEnabled());

    await userEvent.click(screen.getByRole('button', { name: /Borrar Cédula/ }));
    await waitFor(() => expect(mocks.deleteAttachment).toHaveBeenCalledWith(INSTANCE, 'att-1', undefined));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(mocks.adminCargarDocumento).not.toHaveBeenCalled();
  });
});

describe('Certificado de blindaje', () => {
  beforeEach(() => {
    mocks.getAttachments.mockResolvedValue([adjunto('certificado_blindaje')]);
  });

  it('reemplazar y borrar piden motivo', async () => {
    render(<BlindajeDeclaracionCard instanceId={INSTANCE} readOnly={false} />);
    await screen.findByRole('button', { name: 'Borrar certificado de blindaje' });

    fireEvent.change(screen.getByLabelText('Adjuntar certificado de blindaje'), {
      target: { files: [pdf()] },
    });
    await screen.findByRole('dialog', { name: 'Reemplazar documento' });
    await escribirMotivo('Nivel equivocado');
    await pulsar('Reemplazar archivo');
    await waitFor(() => expect(mocks.adminCargarDocumento).toHaveBeenCalledTimes(1));
    expect(mocks.adminCargarDocumento.mock.calls[0][1]).toMatchObject({
      tipo: 'certificado_blindaje',
      observacion: 'Nivel equivocado',
      attachmentId: 'att-1',
    });
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());

    await userEvent.click(screen.getByRole('button', { name: 'Borrar certificado de blindaje' }));
    await screen.findByRole('dialog', { name: 'Borrar documento' });
    await escribirMotivo('No corresponde');
    await pulsar('Borrar documento');
    await waitFor(() =>
      expect(mocks.deleteAttachment).toHaveBeenCalledWith(INSTANCE, 'att-1', undefined, 'No corresponde'),
    );
  });
});

describe('Certificado de Cámara de Comercio', () => {
  it('reemplazar pide motivo', async () => {
    mocks.getAttachments.mockResolvedValue([adjunto('camara_comercio_comprador')]);
    render(
      <CamaraComercioUpload
        instanceId={INSTANCE}
        requirement={{
          rol: 'comprador',
          tipo: 'camara_comercio_comprador',
          esObligatorio: true,
          exencion: null,
          vigencia: 'indeterminada',
          diasDesdeExpedicion: null,
        } as never}
      />,
    );
    await screen.findByRole('button', { name: /Borrar Certificado de Cámara/ });
    fireEvent.change(screen.getByLabelText(/Subir Certificado de Cámara/), { target: { files: [pdf()] } });

    await screen.findByRole('dialog', { name: 'Reemplazar documento' });
    await escribirMotivo('Certificado vencido');
    await pulsar('Reemplazar archivo');
    await waitFor(() => expect(mocks.adminCargarDocumento).toHaveBeenCalledTimes(1));
    expect(mocks.uploadAttachment).not.toHaveBeenCalled();
  });
});

describe('useProcedureDocuments — tipos que acumulan', () => {
  it('«otro» suma archivos sin pedir motivo', async () => {
    mocks.getAttachments.mockResolvedValue([adjunto('otro')]);
    const { result } = renderHook(() => useProcedureDocuments(INSTANCE));
    await waitFor(() => expect(result.current.state.attachments).toHaveLength(1));

    await act(async () => {
      await result.current.upload('otro', pdf());
    });
    expect(mocks.uploadAttachment).toHaveBeenCalledTimes(1);
    expect(result.current.dialogoMotivo).toBeNull();
  });
});

describe('ActorsForm — la parte deja de ser persona jurídica', () => {
  const actor = {
    rol: 'comprador',
    tipoDocumento: 'NIT',
    numeroDocumento: '900111222',
    nombreCompleto: 'SOCIEDAD SAS',
    personType: 'juridical',
    email: 'contacto@sociedad.co',
    telefono: '3001234567',
    representanteLegal: {
      tipoDocumento: 'CC',
      numeroDocumento: '79123456',
      nombreCompleto: 'Representante Legal',
      email: 'rl@sociedad.co',
    },
  };

  async function pasarAPersonaNatural() {
    mocks.getActors.mockResolvedValue([actor]);
    mocks.getCamaraComercioRequirements.mockResolvedValue([]);
    mocks.getAttachments.mockResolvedValue([adjunto('camara_comercio_comprador', 'att-c')]);
    mocks.lookupLegalRepresentativeByNit.mockResolvedValue(null);
    render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);
    await waitFor(() => expect(mocks.getCamaraComercioRequirements).toHaveBeenCalled());
    const selects = await screen.findAllByLabelText('Tipo de documento');
    await userEvent.selectOptions(selects[0], 'CC');
  }

  it('pide el motivo y borra el certificado con él', async () => {
    await pasarAPersonaNatural();
    await screen.findByRole('dialog', { name: 'Borrar documento' });
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
    await escribirMotivo('La parte es persona natural');
    await pulsar('Borrar documento');
    await waitFor(() =>
      expect(mocks.deleteAttachment).toHaveBeenCalledWith(
        INSTANCE,
        'att-c',
        undefined,
        'La parte es persona natural',
      ),
    );
  });

  it('si cancela, el certificado se conserva', async () => {
    await pasarAPersonaNatural();
    await screen.findByRole('dialog', { name: 'Borrar documento' });
    await pulsar('Cancelar');
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
  });
});

describe('Carga masiva — piezas que pisan un documento', () => {
  it('con motivo reemplaza por la operación administrativa, sin borrar antes', async () => {
    mocks.analyzeBatch.mockResolvedValue({
      piezas: [
        {
          tipo: 'soat',
          sourceFilename: 'lote.pdf',
          filename: 'soat.pdf',
          mimetype: 'application/pdf',
          sizeBytes: 8,
          paginas: [1],
          totalPaginasOrigen: 1,
          confianza: 0.9,
          motivo: null,
          data: { es_valido: true },
          analisisError: null,
          contentBase64: 'JVBERi0=',
        },
      ],
      noReconocidos: [],
      errores: [],
    });
    mocks.listOcrTipos.mockResolvedValue(['soat']);
    const { result } = renderHook(() => useProcedureBatchUpload(INSTANCE));
    await act(async () => {
      await result.current.analyze(
        [new File(['x'], 'lote.pdf')],
        CHECKLIST.items,
        [adjunto('soat', 'att-s')],
      );
    });
    act(() => result.current.setDecision(result.current.state.items[0].id, 'accept'));
    await act(async () => {
      await result.current.confirm('Lote corregido');
    });

    expect(mocks.adminCargarDocumento).toHaveBeenCalledWith(
      INSTANCE,
      expect.objectContaining({ tipo: 'soat', observacion: 'Lote corregido', attachmentId: 'att-s' }),
      undefined,
    );
    expect(mocks.deleteAttachment).not.toHaveBeenCalled();
    expect(mocks.uploadAttachment).not.toHaveBeenCalled();
  });
});
