import { describe, expect, it, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { IdentidadParteTrackingModal } from '@/components/operacion/IdentidadParteTrackingModal';

const listBiometricExpediente = vi.fn();
const getBiometricAuditByValidation = vi.fn();

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: {
    listBiometricExpediente: (...args: unknown[]) => listBiometricExpediente(...args),
    getBiometricAuditByValidation: (...args: unknown[]) => getBiometricAuditByValidation(...args),
  },
}));

function abrir(tenantId?: string) {
  return render(
    <IdentidadParteTrackingModal
      open
      instanceId="inst-1"
      parte="comprador"
      rotulo="Comprador"
      tenantId={tenantId}
      onClose={() => undefined}
    />,
  );
}

const VALIDACION_APROBADA = {
  id: 'val-1',
  partyRole: 'comprador',
  provider: 'kyverum',
  status: 'aprobado',
  name: 'Laura Restrepo Ossa',
  documentType: 'CC',
  documentNumber: '1020998455',
  email: 'l.restrepo@correo.com',
  createdAt: '2026-08-27T11:42:00Z',
  expired: false,
};

describe('IdentidadParteTrackingModal', () => {
  beforeEach(() => {
    listBiometricExpediente.mockReset();
    getBiometricAuditByValidation.mockReset();
    getBiometricAuditByValidation.mockResolvedValue({
      events: [
        {
          occurredAt: '2026-08-27T11:42:00Z',
          stage: 'send',
          outcome: 'ok',
          httpStatus: 200,
          signaturePresent: null,
          secretPresent: null,
          decryptOk: null,
          providerStatus: null,
          errorType: null,
          message: null,
        },
        {
          occurredAt: '2026-08-27T11:51:00Z',
          stage: 'webhook_applied',
          outcome: 'aprobado',
          httpStatus: 200,
          signaturePresent: true,
          secretPresent: true,
          decryptOk: true,
          providerStatus: 'APPROVED',
          errorType: null,
          message: null,
        },
      ],
      referencedFromOtherProcedure: false,
    });
  });

  it('sin validación pero con baúl lo explica en lenguaje corriente', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [],
      firmaBaulPartes: ['comprador'],
      provider: 'mock',
    });
    abrir();

    expect(
      await screen.findByText(/quedó acreditada con su firma electrónica/i),
    ).toBeInTheDocument();
  });

  const VALIDACION_MANUAL = {
    ...VALIDACION_APROBADA,
    id: 'val-manual',
    provider: 'manual',
    approvalOrigin: 'manual',
  };

  it('una validación aprobada por el flujo manual se muestra, sin actor', async () => {
    getBiometricAuditByValidation.mockResolvedValue({
      events: [
        { occurredAt: '2026-08-27T11:42:00Z', stage: 'manual_activado', outcome: 'ok' },
        { occurredAt: '2026-08-27T11:51:00Z', stage: 'manual_captura_recibida', outcome: 'ok' },
        { occurredAt: '2026-08-27T12:00:00Z', stage: 'manual_aprobado', outcome: 'aprobado' },
      ],
      referencedFromOtherProcedure: false,
    });
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_MANUAL],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    const historial = await screen.findByRole('list', { name: 'Historial de la validación' });
    expect(within(historial).getByText('Laura envió sus fotos y su firma')).toBeInTheDocument();
    expect(within(historial).getByText('Identidad aprobada')).toBeInTheDocument();
    expect(screen.queryByText(/Todavía no se ha iniciado/i)).toBeNull();
  });

  it('una validación aprobada por el flujo manual se muestra, con actor', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [{ ...VALIDACION_MANUAL, ordinal: 1 }],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    render(
      <IdentidadParteTrackingModal
        open
        instanceId="inst-1"
        parte="comprador"
        rotulo="Comprador"
        actor={{ ordinal: 1, numeroDocumento: '1020998455', nombre: 'Laura Restrepo Ossa' }}
        onClose={() => undefined}
      />,
    );

    expect(
      await screen.findByRole('region', { name: 'Validación de identidad de Laura Restrepo Ossa' }),
    ).toBeInTheDocument();
    expect(screen.queryByText(/Todavía no se ha iniciado/i)).toBeNull();
  });

  it('una validación mock sigue excluida', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [{ ...VALIDACION_APROBADA, provider: 'mock' }],
      firmaBaulPartes: [],
      provider: 'mock',
    });
    abrir();

    expect(
      await screen.findByText(/Todavía no se ha iniciado la validación de identidad/i),
    ).toBeInTheDocument();
  });

  it('sin validación iniciada lo dice sin hablar de bitácoras', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    expect(
      await screen.findByText(/Todavía no se ha iniciado la validación de identidad/i),
    ).toBeInTheDocument();
  });

  // ── HU #12186: la lectura humana va delante ──────────────────────────────────────────────

  it('la cabecera dice quién se validó y en qué quedó', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    const panel = await screen.findByRole('region', {
      name: 'Validación de identidad de Laura Restrepo Ossa',
    });
    expect(within(panel).getByText('Laura Restrepo Ossa')).toBeInTheDocument();
    expect(within(panel).getByText(/CC 1020998455 · comprador/)).toBeInTheDocument();
    // «Identidad aprobada» sale dos veces —la píldora de la cabecera y el hito del historial— y las
    // dos son correctas: la cabecera responde de un vistazo y el hito dice cuándo pasó. Se espera,
    // porque el hito depende de la bitácora y la píldora no: comprobarlo sin esperar cuenta una sola
    // en cuanto la máquina va cargada.
    await waitFor(() =>
      expect(within(panel).getAllByText('Identidad aprobada')).toHaveLength(2),
    );
  });

  it('el historial nombra a la persona y mide su respuesta contra el envío', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    const historial = await screen.findByRole('list', { name: 'Historial de la validación' });
    expect(within(historial).getByText('Identidad aprobada')).toBeInTheDocument();
    expect(within(historial).getByText('Se envió el enlace')).toBeInTheDocument();
    expect(within(historial).getByText('A l.restrepo@correo.com')).toBeInTheDocument();
  });

  it('un rechazo dice el motivo y la salida', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [
        {
          ...VALIDACION_APROBADA,
          status: 'rechazado',
          rejectionReason: 'La foto no coincide con el documento',
        },
      ],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    expect(await screen.findByText('Identidad rechazada')).toBeInTheDocument();
    expect(screen.getByText('La foto no coincide con el documento')).toBeInTheDocument();
    expect(screen.getByText(/enlace nuevo/i)).toBeInTheDocument();
  });

  it('no ofrece la bitácora técnica: este panel no está acotado por permiso', async () => {
    // El modal lo abre cualquiera que vea el listado. La bitácora enseña proveedor, códigos HTTP y
    // reintentos de integración: diagnóstico de soporte, no lectura del gestor. Sigue disponible en
    // el expediente y en los drawers de identidad, que es donde soporte la consulta.
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    await screen.findByRole('region', {
      name: 'Validación de identidad de Laura Restrepo Ossa',
    });
    expect(screen.queryByRole('button', { name: /Bitácora técnica/i })).toBeNull();
    expect(screen.queryByRole('columnheader', { name: /Cifrado/i })).toBeNull();
  });

  it('la lectura humana no menciona ningún servicio externo', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    const panel = await screen.findByRole('region', {
      name: 'Validación de identidad de Laura Restrepo Ossa',
    });
    // Se mira solo lo que está desplegado: la bitácora técnica, plegada, sí puede nombrarlos —para
    // eso es—, pero su contenido no se renderiza hasta que alguien la abre.
    const visible = panel.textContent?.toLowerCase() ?? '';
    for (const prohibido of ['kyverum', 'proveedor', 'webhook', 'http', 'cifrado']) {
      expect(visible).not.toContain(prohibido);
    }
  });

  it('si la bitácora falla, el estado y el motivo se siguen leyendo', async () => {
    // El titular sale de la validación misma, no de la auditoría: perderlo por un fallo de red
    // dejaría el panel sin responder la pregunta que se vino a hacer.
    getBiometricAuditByValidation.mockRejectedValue(new Error('sin red'));
    listBiometricExpediente.mockResolvedValue({
      validations: [{ ...VALIDACION_APROBADA, status: 'rechazado', rejectionReason: 'Documento ilegible' }],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir();

    expect(await screen.findByText('Identidad rechazada')).toBeInTheDocument();
    expect(screen.getByText('Documento ilegible')).toBeInTheDocument();
  });

  // ── La compañía del trámite viaja hasta la bitácora ──────────────────────────────────────
  //
  // El endpoint compara el tenant de la validación con el header y responde 404 si no coinciden.
  // Cuando esto faltaba, quien miraba un trámite de OTRA compañía —el SuperAdmin— veía las
  // tarjetas (el expediente sí mandaba el tenant) pero la línea de tiempo salía vacía.

  it('pide la bitácora con la compañía del trámite, no con la de la sesión', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    abrir('tenant-de-la-fila');

    await waitFor(() =>
      expect(getBiometricAuditByValidation).toHaveBeenCalledWith('val-1', 'tenant-de-la-fila'),
    );
    // Y el expediente pide con el MISMO tenant: las dos llamadas del modal hablan de la misma
    // compañía, que es justo lo que no pasaba.
    expect(listBiometricExpediente).toHaveBeenCalledWith('inst-1', 'tenant-de-la-fila');
  });

  it('si la bitácora falla lo dice, en vez de fingir que no hay movimientos', async () => {
    // Un 404 devolviendo lista vacía se leía como «esta persona no tiene historial», que es una
    // afirmación falsa: fue lo que escondió el fallo de tenant.
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    getBiometricAuditByValidation.mockRejectedValue(new Error('404'));
    abrir('tenant-de-la-fila');

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /No se pudo cargar el historial/i,
    );
    expect(screen.queryByText(/Todavía no hay movimientos/i)).toBeNull();
    // El estado de la persona SÍ se sigue leyendo: sale de la validación, no de la bitácora.
    expect(screen.getByText('Identidad aprobada')).toBeInTheDocument();
  });

  it('el reintento vuelve a pedir la bitácora y la pinta', async () => {
    listBiometricExpediente.mockResolvedValue({
      validations: [VALIDACION_APROBADA],
      firmaBaulPartes: [],
      provider: 'kyverum',
    });
    getBiometricAuditByValidation.mockRejectedValueOnce(new Error('404'));
    abrir('tenant-de-la-fila');

    await userEvent.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('list', { name: 'Historial de la validación' })).toBeInTheDocument();
  });
});

describe('Bug #15279 — ventana con varias validaciones', () => {
  const fila = (id: string, createdAt: string, extra: Record<string, unknown> = {}) => ({
    ...VALIDACION_APROBADA,
    id,
    createdAt,
    validatedAt: createdAt,
    ...extra,
  });
  const evento = (stage: string, occurredAt: string, extra: Record<string, unknown> = {}) => ({
    stage,
    occurredAt,
    outcome: 'ok',
    ...extra,
  });
  const cargar = (validations: unknown[]) =>
    listBiometricExpediente.mockResolvedValue({ validations, firmaBaulPartes: [], provider: 'kyverum' });

  beforeEach(() => {
    listBiometricExpediente.mockReset();
    getBiometricAuditByValidation.mockReset();
    getBiometricAuditByValidation.mockResolvedValue({ events: [] });
  });

  it('una sola cabecera, la actual desplegada y las anteriores plegadas de la más reciente a la más antigua', async () => {
    cargar([
      fila('v-ene', '2026-09-18T12:00:00Z'),
      fila('v-actual', '2026-12-20T12:00:00Z', { status: 'enviado', validatedAt: null }),
      fila('v-nov', '2026-11-18T12:00:00Z'),
      fila('v-oct', '2026-10-18T12:00:00Z', { status: 'rechazado', validatedAt: null }),
    ]);
    abrir();

    expect(await screen.findAllByRole('region')).toHaveLength(1);
    expect(screen.getAllByText('Laura Restrepo Ossa')).toHaveLength(1);
    expect(screen.getByRole('heading', { name: /Validación actual · enviada 20\/12\/2026/ })).toBeInTheDocument();
    const plegadas = () => screen.getAllByRole('button', { name: /^Anterior/ });
    expect(plegadas().map((b) => b.textContent?.replace(/[▸▾]/, ''))).toEqual([
      'Anterior · aprobada 18/11/2026 · venció 18/12/2026',
      'Anterior · rechazada · enviada 18/10/2026',
    ]);
    expect(plegadas()[0]).toHaveAttribute('aria-expanded', 'false');
    expect(getBiometricAuditByValidation).toHaveBeenCalledTimes(1);

    await userEvent.click(plegadas()[0]!);
    expect(plegadas()[0]).toHaveAttribute('aria-expanded', 'true');
    expect(getBiometricAuditByValidation).toHaveBeenLastCalledWith('v-nov', undefined);

    await userEvent.click(screen.getByRole('button', { name: 'Ver anteriores (1)' }));
    expect(plegadas()).toHaveLength(3);
    expect(screen.queryByRole('button', { name: /^Ver anteriores/ })).toBeNull();
  });

  it.each([
    ['error_envio', 'No se pudo enviar el enlace', 'El enlace no le llegó a la persona.'],
    ['pendiente_envio', 'Envío pendiente', 'El enlace todavía no ha salido. El sistema lo está reintentando.'],
  ])('con la actual en %s la cabecera no dice que se esté esperando a la persona', async (status, titulo, texto) => {
    cargar([fila('v-actual', '2026-12-20T12:00:00Z', { status, validatedAt: null })]);
    getBiometricAuditByValidation.mockResolvedValue({ events: [evento('resend', '2026-12-20T12:00:00Z')] });
    abrir();

    expect((await screen.findAllByText(titulo)).length).toBeGreaterThan(0);
    expect(screen.getByText(texto)).toBeInTheDocument();
    expect(screen.queryByText('A la espera de la persona')).toBeNull();
    expect(screen.getByRole('heading', { name: /Validación actual · registrada/ })).toBeInTheDocument();
  });

  it('no repite en la sesión nueva la aprobación y el vencimiento de una anterior que ya está en la ventana', async () => {
    cargar([
      fila('v-actual', '2026-12-20T12:00:00Z', { status: 'enviado', validatedAt: null }),
      fila('v-nov', '2026-11-18T12:00:00Z'),
    ]);
    getBiometricAuditByValidation.mockResolvedValue({
      events: [
        evento('identidad_aprobada', '2026-11-18T12:00:00Z', { resultado: 'aprobado', validacionAnteriorId: 'v-nov' }),
        evento('identidad_vencida', '2026-12-18T05:00:00Z', { validacionAnteriorId: 'v-nov' }),
        evento('send', '2026-12-20T12:00:00Z'),
      ],
    });
    abrir();

    const historial = await screen.findByRole('list', { name: 'Historial de la validación' });
    expect(within(historial).getByText('Se envió el enlace')).toBeInTheDocument();
    expect(within(historial).queryByText('Identidad vencida')).toBeNull();
    expect(within(historial).queryByText('Identidad aprobada')).toBeNull();
    // El vencimiento de la anterior no convierte en vencida la cabecera de la actual.
    expect(screen.getByText('A la espera de la persona')).toBeInTheDocument();
  });
});
