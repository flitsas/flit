import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { createRef } from 'react';

// Bug #15351 — al retomar un traspaso en borrador, el vendedor no está persistido (sin comprador no
// hubo guardado) pero su consulta sigue en sessionStorage. Restaurarla debe devolver también el nombre.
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

import { ActorsForm, type ActorsFormHandle } from '@/components/operacion/ActorsForm';

const INSTANCE = 'inst-1';
const DOC_VENDEDOR = '12345';
const DOC_COMPRADOR = '67890';
const NIT = '900123456';

const runt = (doc: string, fullName: string) => ({
  found: true, fullName, firstName: null, lastName: null, documentType: 'CC', documentNumber: doc,
  licenseStatus: null, source: 'RUNT', mode: 'real', providerUnavailable: false,
});

function recordarConsulta(tipo: string, numero: string, state: unknown) {
  sessionStorage.setItem(
    `flit:actor-identity-consultation:${INSTANCE}`,
    JSON.stringify({
      [`vendedor|${tipo}|${numero}`]: { rol: 'vendedor', tipoDocumento: tipo, numeroDocumento: numero, state },
    }),
  );
}

function propietario(tipo: string, numero: string) {
  mocks.getInstance.mockResolvedValue({
    fieldValues: [
      { fieldKey: 'owner_document_type', valueText: tipo },
      { fieldKey: 'owner_document_number', valueText: numero },
    ],
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.getActors.mockResolvedValue([]);
  mocks.saveActors.mockResolvedValue({ enlacesManuales: [] });
  mocks.patchFieldValues.mockResolvedValue(undefined);
  mocks.lookupLegalRepresentativeByNit.mockResolvedValue(null);
  mocks.actorContactLookup.mockResolvedValue({});
  mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'mock' });
  mocks.runtPersonLookup.mockResolvedValue(runt(DOC_COMPRADOR, 'Ana Ruiz'));
});

function montar() {
  const ref = createRef<ActorsFormHandle>();
  const consulta = vi.fn();
  const campos = vi.fn();
  const view = render(
    <ActorsForm
      ref={ref}
      instanceId={INSTANCE}
      modalidad="traspaso"
      embeddedInWizard
      seedDocumentoFromOwner
      autoConsultRunt
      onConsultationGateChange={consulta}
      onCamposRequeridosGateChange={campos}
    />,
  );
  return { ...view, ref, consulta, campos };
}

const campo = (container: HTMLElement, id: string) => container.querySelector<HTMLInputElement>(`#${id}`)!;

async function llenarContacto(user: UserEvent, container: HTMLElement, rol: string) {
  await user.type(campo(container, `actor-${rol}-email`), `${rol}@correo.co`);
  await user.type(campo(container, `actor-${rol}-telefono`), '3001234567');
  await user.type(campo(container, `actor-${rol}-ciudad`), 'Medellín');
  await user.type(campo(container, `actor-${rol}-direccion`), 'Calle 1 # 2-3');
}

async function capturarComprador(user: UserEvent, container: HTMLElement) {
  await user.type(campo(container, 'actor-comprador-numeroDoc'), DOC_COMPRADOR);
  const tarjeta = screen.getByRole('group', { name: 'Comprador' });
  await user.click(within(tarjeta).getByRole('button', { name: 'Consultar RUNT' }));
  await within(tarjeta).findByText('Persona encontrada en RUNT');
  await llenarContacto(user, container, 'comprador');
}

async function guardar(ref: React.RefObject<ActorsFormHandle | null>) {
  let ok = false;
  await act(async () => {
    ok = await ref.current!.save();
  });
  return ok;
}

const consultasDe = (doc: string) =>
  mocks.runtPersonLookup.mock.calls.filter((c) => c[1].documentNumber === doc);

describe('Bug #15351 — vendedor restaurado de la consulta guardada en la sesión', { timeout: 30_000 }, () => {
  it('recupera el nombre y permite continuar sin volver a consultar al vendedor', async () => {
    propietario('CC', DOC_VENDEDOR);
    recordarConsulta('CC', DOC_VENDEDOR, { status: 'found', kind: 'runt', result: runt(DOC_VENDEDOR, 'Juan Perez') });
    const user = userEvent.setup();
    const { container, ref, consulta, campos } = montar();

    await waitFor(() =>
      expect(within(screen.getByRole('group', { name: 'Vendedor' })).getByText('Persona encontrada en RUNT')).toBeInTheDocument(),
    );

    await llenarContacto(user, container, 'vendedor');
    await capturarComprador(user, container);

    await waitFor(() => expect(campos).toHaveBeenLastCalledWith(true));
    expect(consulta).toHaveBeenLastCalledWith(true, []);
    expect(await guardar(ref)).toBe(true);
    expect(mocks.saveActors.mock.calls[0]![1][0]).toMatchObject({
      rol: 'vendedor', numeroDocumento: DOC_VENDEDOR, nombreCompleto: 'Juan Perez',
    });
    expect(consultasDe(DOC_VENDEDOR)).toHaveLength(0);
  });

  it('conserva el documento sembrado si los actores guardados responden después', async () => {
    propietario('CC', DOC_VENDEDOR);
    recordarConsulta('CC', DOC_VENDEDOR, { status: 'found', kind: 'runt', result: runt(DOC_VENDEDOR, 'Juan Perez') });
    let soltarActores: () => void = () => {};
    mocks.getActors.mockReturnValue(new Promise((resolve) => (soltarActores = () => resolve([]))));
    const user = userEvent.setup();
    const { container, ref, consulta, campos } = montar();

    await screen.findByText('Persona encontrada en RUNT');
    await act(async () => soltarActores());

    await llenarContacto(user, container, 'vendedor');
    await capturarComprador(user, container);

    await waitFor(() => expect(campos).toHaveBeenLastCalledWith(true));
    expect(consulta).toHaveBeenLastCalledWith(true, []);
    expect(await guardar(ref)).toBe(true);
    expect(mocks.saveActors.mock.calls[0]![1][0]).toMatchObject({
      rol: 'vendedor', numeroDocumento: DOC_VENDEDOR, nombreCompleto: 'Juan Perez',
    });
    expect(consultasDe(DOC_VENDEDOR)).toHaveLength(0);
  });

  it('persona jurídica: recupera la razón social sin pisar el representante legal digitado', async () => {
    propietario('NIT', NIT);
    recordarConsulta('NIT', NIT, {
      status: 'found',
      kind: 'rues',
      result: { found: true, razonSocial: 'Transportes del Valle SAS, Sigla TDV', documentNumber: NIT },
      directory: null,
    });
    const user = userEvent.setup();
    const { container, ref, consulta, campos } = montar();

    await screen.findByText('Empresa encontrada en RUES');
    await llenarContacto(user, container, 'vendedor');
    await user.type(container.querySelector<HTMLInputElement>('[id="0-rl-email"]')!, 'rl@correo.co');
    await capturarComprador(user, container);

    await waitFor(() => expect(campos).toHaveBeenLastCalledWith(true));
    expect(consulta).toHaveBeenLastCalledWith(true, []);
    expect(await guardar(ref)).toBe(true);
    expect(mocks.saveActors.mock.calls[0]![1][0]).toMatchObject({
      rol: 'vendedor',
      nombreCompleto: 'Transportes del Valle SAS',
      representanteLegal: { email: 'rl@correo.co' },
    });
    expect(mocks.ruesPersonLookup).not.toHaveBeenCalled();
  });

  it('no pisa el nombre ya guardado con el de la consulta en sesión', async () => {
    propietario('CC', DOC_VENDEDOR);
    recordarConsulta('CC', DOC_VENDEDOR, { status: 'found', kind: 'runt', result: runt(DOC_VENDEDOR, 'Juan Perez') });
    mocks.getActors.mockResolvedValue([
      {
        rol: 'vendedor', ordinal: 1, personType: 'natural', tipoDocumento: 'CC', numeroDocumento: DOC_VENDEDOR,
        nombreCompleto: 'Nombre Guardado', email: 'v@correo.co', telefono: '3001234567', ciudad: 'Medellín',
        direccion: 'Calle 1',
      },
    ]);
    const user = userEvent.setup();
    const { container, ref } = montar();

    await screen.findByText('Persona encontrada en RUNT');
    await capturarComprador(user, container);

    expect(await guardar(ref)).toBe(true);
    expect(mocks.saveActors.mock.calls[0]![1][0]).toMatchObject({ nombreCompleto: 'Nombre Guardado' });
  });
});
