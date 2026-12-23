import { createRef } from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

// Consulta de persona natural: falla del proveedor, sin datos (confirmación manual) y encontrada.
const mocks = vi.hoisted(() => ({
  getCamaraComercioRequirements: vi.fn(() => Promise.resolve([])),
  getActors: vi.fn(),
  saveActors: vi.fn(),
  runtPersonLookup: vi.fn(),
  confirmRuntPersonManually: vi.fn(),
  ruesPersonLookup: vi.fn(),
  lookupLegalRepresentativeByNit: vi.fn(),
  actorContactLookup: vi.fn(),
  getInstance: vi.fn(),
  patchFieldValues: vi.fn(),
  getBiometricState: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: mocks }));

import { ActorsForm } from '@/components/operacion/ActorsForm';
import type { WizardStepFormHandle } from '@/components/operacion/wizard-step-form';

const INSTANCE = 'inst-1';
const BASE = {
  fullName: null,
  firstName: null,
  lastName: null,
  documentType: 'CC',
  documentNumber: '12345',
  licenseStatus: null,
  source: 'RUNT',
  mode: 'real',
  providerUnavailable: false,
};
const NO_DATA = { ...BASE, found: false };
const UNAVAILABLE = { ...BASE, found: false, providerUnavailable: true };
const FOUND = { ...BASE, found: true, fullName: 'Juan Perez', firstName: 'Juan', lastName: 'Perez' };
const MANUAL = { ...BASE, found: true, mode: 'manual', fullName: 'Ana Ruiz', firstName: 'Ana', lastName: 'Ruiz' };

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.getActors.mockResolvedValue([]);
  mocks.getInstance.mockResolvedValue({ fieldValues: [] });
  mocks.lookupLegalRepresentativeByNit.mockResolvedValue(null);
  mocks.actorContactLookup.mockResolvedValue({});
  mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'mock' });
  mocks.confirmRuntPersonManually.mockResolvedValue(MANUAL);
});

async function consultar(gate = vi.fn()) {
  const user = userEvent.setup();
  render(
    <ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" onConsultationGateChange={gate} />,
  );
  await user.type(await screen.findByLabelText('Número de documento'), '12345');
  await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
  return { user, gate };
}

const lastGate = (gate: ReturnType<typeof vi.fn>) => gate.mock.calls.at(-1)?.[0];

describe('ActorsForm — falla del proveedor RUNT', () => {
  it.each([
    ['providerUnavailable', () => mocks.runtPersonLookup.mockResolvedValue(UNAVAILABLE)],
    ['error de red', () => mocks.runtPersonLookup.mockRejectedValue(new TypeError('Failed to fetch'))],
    ['HTTP 503', () => mocks.runtPersonLookup.mockRejectedValue(Object.assign(new Error('token_expired'), { status: 503 }))],
  ])('%s: aviso sin botón, sin captura manual ni códigos', async (_caso, arrange) => {
    arrange();
    const { user, gate } = await consultar();

    expect(await screen.findByText('El RUNT no está respondiendo')).toBeInTheDocument();
    expect(
      screen.getByText('No pudimos consultar este documento. Intenta de nuevo en unos minutos.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByText(/token_expired|Failed to fetch|manualmente/)).toBeNull();

    expect(screen.queryByRole('button', { name: 'Aceptar' })).toBeNull();
    expect(mocks.runtPersonLookup).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('button', { name: 'Consultar RUNT' })).toBeEnabled();
    expect(lastGate(gate)).toBe(false);
  });
});

describe('ActorsForm — RUNT sin datos de la persona', () => {
  it('confirma nombres y apellidos y deja el actor consultado', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const { user, gate } = await consultar();

    const dialog = await screen.findByRole('dialog', {
      name: 'El RUNT no entregó datos de este comprador',
    });
    const confirm = within(dialog).getByRole('button', { name: 'Confirmar datos' });
    expect(within(dialog).getByText(/quedas como responsable de estos datos/)).toBeInTheDocument();
    expect(confirm).toBeDisabled();
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    expect(confirm).toBeDisabled();
    await user.click(within(dialog).getByRole('checkbox'));
    await user.click(confirm);

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(mocks.confirmRuntPersonManually).toHaveBeenCalledWith(INSTANCE, {
      documentType: 'CC',
      documentNumber: '12345',
      nombres: 'Ana',
      apellidos: 'Ruiz',
    });
    expect(screen.getByText('Datos confirmados manualmente')).toBeInTheDocument();
    expect(screen.queryByText(/Persona encontrada en RUNT|Licencias|Conductor/)).toBeNull();
    await waitFor(() => expect(lastGate(gate)).toBe(true));
    expect(sessionStorage.getItem(`flit:actor-identity-consultation:${INSTANCE}`)).toContain('manual');
  });

  it.each([
    ['paz y salvo sin número', { hasPendingFines: false }, /^Sin multas ni comparendos pendientes$/],
    [
      'multas con detalle',
      { hasPendingFines: true, fines: [{ numero: 'C-99', valor: 1000, infraccion: 'Estacionar mal' }] },
      /ALERTA: Comparendos/,
    ],
    [
      'SIMIT sin respuesta',
      { hasPendingFines: false, finesUnavailable: true },
      'No fue posible consultar las multas en SIMIT',
    ],
  ])('confirmada a mano: %s', async (caso, fines, texto) => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    mocks.confirmRuntPersonManually.mockResolvedValue({ ...MANUAL, ...fines });
    const { user } = await consultar();

    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(dialog).getByRole('checkbox'));
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar datos' }));

    expect(await screen.findByText(texto)).toBeInTheDocument();
    if (caso === 'multas con detalle') expect(screen.getByText('Comparendo C-99')).toBeInTheDocument();
    if (caso === 'SIMIT sin respuesta') expect(screen.queryByText(/Sin multas|Paz y Salvo/)).toBeNull();
  });

  it('se puede cerrar sin confirmar y reabre al consultar de nuevo', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const { user, gate } = await consultar();

    await user.click(await screen.findByRole('button', { name: 'Cerrar' }));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByText(/sin datos de RUNT|ingresar el nombre manualmente/)).toBeNull();
    expect(lastGate(gate)).toBe(false);

    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    expect(mocks.confirmRuntPersonManually).not.toHaveBeenCalled();
  });

  it('«Confirmar datos» reabre sin consultar y se descarta al cambiar el documento', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const { user } = await consultar();

    await user.click(await screen.findByRole('button', { name: 'Cerrar' }));
    expect(
      screen.getByText('El RUNT no entregó datos de este comprador. Confirma sus nombres y apellidos.'),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar datos' }));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    expect(mocks.runtPersonLookup).toHaveBeenCalledTimes(1);

    await user.click(screen.getByRole('button', { name: 'Cerrar' }));
    await user.type(screen.getByLabelText('Número de documento'), '9');
    expect(screen.queryByRole('button', { name: 'Confirmar datos' })).toBeNull();
  });

  it('409: pide consultar de nuevo y no confirma', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    mocks.confirmRuntPersonManually.mockRejectedValue(
      Object.assign(new Error('manual_confirmation_not_allowed'), { status: 409 }),
    );
    const { user } = await consultar();

    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(dialog).getByRole('checkbox'));
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar datos' }));

    expect(await within(dialog).findByText(/consulta el documento de nuevo/)).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Confirmar datos' })).toBeDisabled();
    expect(screen.queryByText(/manual_confirmation_not_allowed/)).toBeNull();
  });

  it('propietario con consulta automática: ofrece «Consultar RUNT» para repetirla', async () => {
    mocks.runtPersonLookup.mockResolvedValue(UNAVAILABLE);
    mocks.getInstance.mockResolvedValue({
      fieldValues: [
        { fieldKey: 'owner_document_type', valueText: 'CC' },
        { fieldKey: 'owner_document_number', valueText: '12345' },
      ],
    });
    const user = userEvent.setup();
    render(
      <ActorsForm
        instanceId={INSTANCE}
        modalidad="traspaso"
        roles={['vendedor']}
        layout="split"
        embeddedInWizard
        seedDocumentoFromOwner
        autoConsultRunt
      />,
    );

    expect(await screen.findByText('El RUNT no está respondiendo')).toBeInTheDocument();
    mocks.runtPersonLookup.mockResolvedValue(FOUND);
    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    expect(await screen.findByText('Persona encontrada en RUNT')).toBeInTheDocument();
  });
});

describe('ActorsForm — persona encontrada', () => {
  it('no muestra modal ni aviso', async () => {
    mocks.runtPersonLookup.mockResolvedValue(FOUND);
    const { gate } = await consultar();

    expect(await screen.findByText('Persona encontrada en RUNT')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByText('El RUNT no está respondiendo')).toBeNull();
    await waitFor(() => expect(lastGate(gate)).toBe(true));
  });
});

/** Vendedor ya guardado con documento y sin nombre (paso 1 tras «sin datos», o carga masiva). */
const SIN_NOMBRE = {
  rol: 'vendedor',
  personType: 'natural',
  tipoDocumento: 'CC',
  numeroDocumento: '12345',
  nombreCompleto: '',
  email: 'v@example.com',
};

describe('ActorsForm — parte guardada sin nombre', () => {
  beforeEach(() => {
    mocks.getActors.mockResolvedValue([SIN_NOMBRE]);
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
  });

  it('con consulta automática: consulta, abre el modal y al confirmar queda pendiente de guardar', async () => {
    const ref = createRef<WizardStepFormHandle>();
    const user = userEvent.setup();
    render(
      <ActorsForm
        ref={ref}
        instanceId={INSTANCE}
        modalidad="traspaso"
        roles={['vendedor']}
        layout="split"
        embeddedInWizard
        autoConsultRunt
      />,
    );

    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(dialog).getByRole('checkbox'));
    expect(ref.current?.hasPendingChanges?.()).toBe(false);
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar datos' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(ref.current?.hasPendingChanges?.()).toBe(true);
  });

  it('propietario inscrito fuera del paso (vendedor sincronizado): ofrece «Consultar RUNT»', async () => {
    const user = userEvent.setup();
    render(
      <ActorsForm
        instanceId={INSTANCE}
        modalidad="traspaso"
        roles={['vendedor']}
        rolDelPropietario="comprador"
      />,
    );

    await user.click(await screen.findByRole('button', { name: 'Consultar RUNT' }));
    expect(await screen.findByRole('dialog', { name: /este vendedor/ })).toBeInTheDocument();
  });
});

describe('ActorsForm — representante legal confirmado a mano', () => {
  it('queda pendiente de guardar', async () => {
    mocks.getActors.mockResolvedValue([
      {
        rol: 'comprador',
        personType: 'juridical',
        tipoDocumento: 'NIT',
        numeroDocumento: '900123',
        nombreCompleto: 'Empresa SAS',
        representanteLegal: { tipoDocumento: 'CC', numeroDocumento: '12345' },
      },
    ]);
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const ref = createRef<WizardStepFormHandle>();
    const user = userEvent.setup();
    render(<ActorsForm ref={ref} instanceId={INSTANCE} modalidad="matricula_inicial" />);

    // Antes de cargar los actores el botón es el de la persona natural por defecto: esperar al RL.
    await screen.findByDisplayValue('12345');
    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    const dialog = await screen.findByRole('dialog', { name: /representante legal/ });
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(dialog).getByRole('checkbox'));
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar datos' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(ref.current?.hasPendingChanges?.()).toBe(true);
  });
});

describe('ActorsForm — caracteres de nombres y apellidos', () => {
  it('rechaza números y símbolos con mensaje y acepta tildes, ñ, apóstrofo, guion y punto', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const { user } = await consultar();

    const dialog = await screen.findByRole('dialog');
    const nombres = within(dialog).getByLabelText(/Nombres/);
    const confirm = within(dialog).getByRole('button', { name: 'Confirmar datos' });
    await user.type(nombres, 'Ana 2');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Muñoz-O’Neil Jr.');
    await user.click(within(dialog).getByRole('checkbox'));
    expect(within(dialog).getByText(/Usa solo letras/)).toBeInTheDocument();
    expect(nombres).toHaveAttribute('aria-invalid', 'true');
    expect(confirm).toBeDisabled();

    await user.clear(nombres);
    await user.type(nombres, 'María José');
    await user.click(confirm);
    await waitFor(() =>
      expect(mocks.confirmRuntPersonManually).toHaveBeenCalledWith(INSTANCE, {
        documentType: 'CC',
        documentNumber: '12345',
        nombres: 'María José',
        apellidos: "Muñoz-O'Neil Jr.",
      }),
    );
  });
});

describe('ActorsForm — cambio de persona', () => {
  it('limpia correo, teléfono y dirección de la persona anterior, no lo escrito antes de consultar', async () => {
    mocks.runtPersonLookup.mockResolvedValue(FOUND);
    const user = userEvent.setup();
    render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);
    const documento = await screen.findByLabelText('Número de documento');
    const correo = screen.getByLabelText(/Correo electrónico/);
    const telefono = screen.getByLabelText(/Teléfono/);
    const direccion = screen.getByLabelText(/Dirección/);

    await user.type(correo, 'uno@flit.test');
    await user.type(documento, '12345');
    expect(correo).toHaveValue('uno@flit.test');

    await user.type(telefono, '3000000000');
    await user.type(direccion, 'Calle 1');
    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    expect(await screen.findByText('Persona encontrada en RUNT')).toBeInTheDocument();

    await user.type(documento, '6');
    expect(correo).toHaveValue('');
    expect(screen.getByLabelText(/Nombres y apellidos/)).toHaveValue('');
    expect(telefono).toHaveValue('');
    expect(direccion).toHaveValue('');
  });
});

describe('ActorsForm — volver al paso con un «sin datos» pendiente', () => {
  it('deja el aviso sin abrir el modal ni consultar otra vez; «Confirmar datos» lo abre', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const user = userEvent.setup();
    const primera = render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);
    await user.type(await screen.findByLabelText('Número de documento'), '12345');
    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    await screen.findByRole('dialog');
    primera.unmount();

    mocks.getActors.mockResolvedValue([
      { rol: 'comprador', tipoDocumento: 'CC', numeroDocumento: '12345', nombreCompleto: '', email: '', telefono: '', ciudad: '', direccion: '', personType: 'natural' },
    ]);
    render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);

    const confirmar = await screen.findByRole('button', { name: 'Confirmar datos' });
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(mocks.runtPersonLookup).toHaveBeenCalledTimes(1);
    await user.click(confirmar);
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
  });
});

describe('ActorsForm — no se pierden datos ya escritos', () => {
  it('confirmar a mano al representante conserva su correo y teléfono', async () => {
    mocks.getActors.mockResolvedValue([
      { rol: 'comprador', personType: 'juridical', tipoDocumento: 'NIT', numeroDocumento: '900123456', nombreCompleto: 'Empresa SAS', representanteLegal: { tipoDocumento: 'CC', numeroDocumento: '12345' } },
    ]);
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const user = userEvent.setup();
    render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);
    await screen.findByDisplayValue('12345');
    await user.click(screen.getByRole('button', { name: 'Consultar RUNT' }));
    let dialog = await screen.findByRole('dialog');
    await user.click(within(dialog).getByRole('button', { name: /cerrar/i }));
    await user.type(screen.getAllByLabelText(/Correo electrónico/).at(-1)!, 'rl@flit.test');
    await user.click(screen.getByRole('button', { name: 'Confirmar datos' }));
    dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(dialog).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(dialog).getByRole('checkbox'));
    await user.click(within(dialog).getByRole('button', { name: 'Confirmar datos' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(screen.getByDisplayValue('rl@flit.test')).toBeInTheDocument();
  });

  it('volver al documento guardado recupera nombre y contacto', async () => {
    mocks.getActors.mockResolvedValue([
      { rol: 'comprador', tipoDocumento: 'CC', numeroDocumento: '12345', nombreCompleto: 'Juan Perez', email: 'juan@flit.test', telefono: '3000000000', ciudad: 'Medellin', direccion: 'Calle 1', personType: 'natural' },
    ]);
    const user = userEvent.setup();
    render(<ActorsForm instanceId={INSTANCE} modalidad="matricula_inicial" />);
    await screen.findByDisplayValue('juan@flit.test');
    const documento = screen.getByLabelText('Número de documento');
    await user.type(documento, '6');
    expect(screen.queryByDisplayValue('juan@flit.test')).toBeNull();
    await user.type(documento, '{Backspace}');
    expect(screen.getByDisplayValue('juan@flit.test')).toBeInTheDocument();
    expect(screen.getByDisplayValue('Calle 1')).toBeInTheDocument();
    expect(screen.getByLabelText(/Nombres y apellidos/)).toHaveValue('Juan Perez');
  });
});
