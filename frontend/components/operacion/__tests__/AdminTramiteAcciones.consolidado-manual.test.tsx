// Bug #15315 — «Gestionar consolidado» cuando hay un PDF cargado a mano: el PDF lo ven el gestor y el
// organismo de tránsito, y regenerar encima de él pide confirmación. Con un consolidado de FLIT regenera
// directo, como siempre. Los avisos del backend quedan visibles en el modal.
//
// Uso de ejemplo: item con `consolidadoWizard.origen = 'user'` → «Regenerar consolidado» → modal «Descartar
// el PDF cargado a mano» → «Sí, descartar y regenerar».
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ToastProvider } from '@/components/admin/Toast';
import { TramitesApiError } from '@/lib/api/tramites-client';
import { useAdminTramiteAcciones } from '../AdminTramiteAcciones';
import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';

vi.mock('@/hooks/usePermissions', () => ({
  usePermissions: () => ({ permissions: [], isSuperAdmin: true }),
}));

const limpiar = vi.fn();
const cargar = vi.fn();
const regenerarMandato = vi.fn();
vi.mock('@/lib/api/tramites-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api/tramites-client')>('@/lib/api/tramites-client');
  return {
    ...actual,
    tramitesClient: {
      ...actual.tramitesClient,
      adminLimpiarConsolidado: (...a: unknown[]) => limpiar(...a),
      adminCargarConsolidado: (...a: unknown[]) => cargar(...a),
      regenerarMandatoYConsolidado: (...a: unknown[]) => regenerarMandato(...a),
    },
  };
});

const RADICADO =
  'El PDF quedó cargado para el gestor. El consolidado del organismo ya se radicó en Quipux: el OT conserva el expediente radicado.';
const FALLO =
  'El consolidado del gestor se regeneró, pero el del organismo no: el OT sigue viendo el PDF cargado a mano. Vuelve a intentarlo.';

function Harness({ item }: { item: InstanceSummary }) {
  const { items, modals } = useAdminTramiteAcciones({ item, isAdmin: true, onChanged: vi.fn() });
  return (
    <div>
      {items.map((i) => (
        <button key={i.key} type="button" disabled={i.disabled} onClick={i.onSelect}>
          {i.label}
        </button>
      ))}
      {modals}
    </div>
  );
}

function conOrigen(origen?: 'user' | 'system' | null): InstanceSummary {
  return {
    id: 'inst-8',
    referenceNumber: 'FT1-0008',
    tenantId: 't-1',
    estado: 'entregado',
    consolidadoWizard:
      origen === undefined
        ? null
        : { estado: 'vigente', generadoEn: null, origen, definitivo: false, modo: null },
  } as unknown as InstanceSummary;
}

async function abrir(item: InstanceSummary) {
  render(
    <ToastProvider>
      <Harness item={item} />
    </ToastProvider>,
  );
  await userEvent.click(screen.getByRole('button', { name: 'Gestionar consolidado' }));
  return screen.findByRole('dialog', { name: /Gestionar consolidado/ });
}

const regenerar = (dialog: HTMLElement) =>
  userEvent.click(within(dialog).getByRole('button', { name: 'Regenerar consolidado' }));
const confirmacion = () => screen.findByRole('dialog', { name: /Descartar el PDF cargado a mano/ });

async function cargarPdf(dialog: HTMLElement) {
  const input = dialog.querySelector('input[type="file"]') as HTMLInputElement;
  await userEvent.upload(input, new File(['%PDF-1.4'], 'corregido.pdf', { type: 'application/pdf' }));
  await userEvent.click(within(dialog).getByRole('button', { name: 'Cargar PDF' }));
}

describe('Bug #15315 — consolidado cargado a mano', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    limpiar.mockResolvedValue({ avisos: [] });
    cargar.mockResolvedValue({ attachmentId: 'a-1', avisos: [] });
  });

  it('los textos dicen quién ve el PDF y que se pide confirmación', async () => {
    const dialog = await abrir(conOrigen('system'));
    expect(
      within(dialog).getByText(
        'Vuelve al consolidado que genera FLIT, para el gestor y para el organismo de tránsito. Si hay un PDF cargado a mano, te pedimos confirmar antes de descartarlo.',
      ),
    ).toBeInTheDocument();
    expect(
      within(dialog).getByText(
        'Registra un PDF externo como el expediente consolidado. Lo verán el gestor y el organismo de tránsito. Reemplaza cualquier consolidado vigente.',
      ),
    ).toBeInTheDocument();
  });

  it('con un PDF cargado a mano, regenerar pide confirmación y Cancelar no descarta nada', async () => {
    const dialog = await abrir(conOrigen('user'));
    await regenerar(dialog);

    const confirm = await confirmacion();
    expect(limpiar).not.toHaveBeenCalled();
    expect(within(confirm).getByText('Trámite FT1-0008')).toBeInTheDocument();
    expect(
      within(confirm).getByText(
        'Este trámite usa un consolidado que se cargó a mano. Si continúas, se descarta, y el gestor y el organismo de tránsito vuelven a ver el que genera FLIT.',
      ),
    ).toBeInTheDocument();

    await userEvent.click(within(confirm).getByRole('button', { name: 'Cancelar' }));
    await waitFor(() =>
      expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument(),
    );
    expect(limpiar).not.toHaveBeenCalled();
    expect(screen.getByRole('dialog', { name: /Gestionar consolidado/ })).toBeInTheDocument();
  });

  it('al confirmar regenera una sola vez y ya no vuelve a pedir confirmación', async () => {
    const dialog = await abrir(conOrigen('user'));
    await regenerar(dialog);
    await userEvent.click(
      within(await confirmacion()).getByRole('button', { name: 'Sí, descartar y regenerar' }),
    );

    expect(await screen.findByText('Consolidado regenerado.')).toBeInTheDocument();
    expect(limpiar).toHaveBeenCalledExactlyOnceWith('inst-8', 't-1', true);
    expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument();

    await regenerar(dialog);
    expect(limpiar).toHaveBeenCalledTimes(2);
  });

  it('si otra persona cargó un PDF y el listado está viejo, el servidor lo dice y se pide confirmación', async () => {
    limpiar.mockRejectedValueOnce(
      new TramitesApiError(409, 'Conflict', { error: 'consolidado_manual_sin_confirmar' }),
    );
    const dialog = await abrir(conOrigen('system'));
    await regenerar(dialog);

    const confirm = await confirmacion();
    expect(limpiar).toHaveBeenCalledExactlyOnceWith('inst-8', 't-1', false);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();

    await userEvent.click(within(confirm).getByRole('button', { name: 'Sí, descartar y regenerar' }));

    expect(await screen.findByText('Consolidado regenerado.')).toBeInTheDocument();
    expect(limpiar).toHaveBeenLastCalledWith('inst-8', 't-1', true);
    expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument();
  });

  it('cualquier otro error al regenerar se muestra y no abre la confirmación', async () => {
    limpiar.mockRejectedValueOnce(new TramitesApiError(409, 'Falta el FUR.', { error: 'fur_requerido' }));
    const dialog = await abrir(conOrigen('system'));
    await regenerar(dialog);

    expect((await screen.findAllByText('Falta el FUR.')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument();
  });

  it('Escape con la confirmación abierta cierra solo la confirmación', async () => {
    const dialog = await abrir(conOrigen('user'));
    await regenerar(dialog);
    await confirmacion();

    await userEvent.keyboard('{Escape}');

    await waitFor(() =>
      expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument(),
    );
    expect(screen.getByRole('dialog', { name: /Gestionar consolidado/ })).toBeInTheDocument();
  });

  it.each([['system' as const], [null], [undefined]])(
    'con origen %s regenera directo, sin confirmación',
    async (origen) => {
      const dialog = await abrir(conOrigen(origen));
      await regenerar(dialog);
      expect(limpiar).toHaveBeenCalledTimes(1);
      expect(screen.queryByRole('dialog', { name: /Descartar el PDF/ })).not.toBeInTheDocument();
    },
  );

  it('tras cargar un PDF en este mismo modal, regenerar ya pide confirmación', async () => {
    const dialog = await abrir(conOrigen('system'));
    await cargarPdf(dialog);
    expect(await screen.findByText('Consolidado cargado.')).toBeInTheDocument();

    await regenerar(dialog);

    await confirmacion();
    expect(limpiar).not.toHaveBeenCalled();
  });

  it('tras regenerar el mandato el PDF manual ya se descartó: regenerar no vuelve a pedir confirmación', async () => {
    regenerarMandato.mockResolvedValue({ consolidado: { estado: 'regenerado' }, maestro: { estado: 'regenerado' }, avisos: [] });
    const dialog = await abrir(conOrigen('user'));
    await userEvent.click(within(dialog).getByRole('button', { name: 'Regenerar mandato' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Sí, regenerar' }));
    expect(await screen.findByText('Mandato y consolidado regenerados.')).toBeInTheDocument();

    await regenerar(dialog);

    expect(limpiar).toHaveBeenCalledTimes(1);
  });

  it('si el del organismo ya se radicó, la carga muestra el aviso y no anuncia éxito total', async () => {
    cargar.mockResolvedValue({
      attachmentId: 'a-1',
      avisos: [{ codigo: 'maestro_radicado_conservado', mensaje: RADICADO }],
    });
    const dialog = await abrir(conOrigen('system'));
    await cargarPdf(dialog);

    const avisos = await within(dialog).findByRole('list', { name: 'Avisos de la carga' });
    expect(within(avisos).getByText(RADICADO)).toBeInTheDocument();
    expect(screen.getByText('Consolidado cargado con avisos: revisa el detalle.')).toBeInTheDocument();
  });

  it('si el del organismo no se pudo rearmar, avisa; al reintentar con éxito el aviso se va', async () => {
    limpiar.mockResolvedValueOnce({ avisos: [{ codigo: 'maestro_fallo', mensaje: FALLO }] });
    const dialog = await abrir(conOrigen('user'));
    await regenerar(dialog);
    await userEvent.click(
      within(await confirmacion()).getByRole('button', { name: 'Sí, descartar y regenerar' }),
    );

    expect(await within(dialog).findByText(FALLO)).toBeInTheDocument();
    expect(screen.getByText('Consolidado regenerado con avisos: revisa el detalle.')).toBeInTheDocument();

    await regenerar(dialog);
    await waitFor(() => expect(within(dialog).queryByText(FALLO)).not.toBeInTheDocument());
  });

  it('si la regeneración falla, cierra la confirmación, muestra el error y sigue pidiendo confirmar', async () => {
    limpiar.mockRejectedValueOnce(new Error('No hay adjuntos para consolidar.'));
    const dialog = await abrir(conOrigen('user'));
    await regenerar(dialog);
    await userEvent.click(
      within(await confirmacion()).getByRole('button', { name: 'Sí, descartar y regenerar' }),
    );

    expect(await within(dialog).findByText('No hay adjuntos para consolidar.')).toBeInTheDocument();
    await regenerar(dialog);
    await confirmacion();
    expect(limpiar).toHaveBeenCalledTimes(1);
  });
});
