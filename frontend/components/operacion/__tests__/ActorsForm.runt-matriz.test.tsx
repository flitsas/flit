import { describe, it, expect, vi, beforeEach } from 'vitest';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

// Matriz actor × tipo de trámite × desenlace de la consulta RUNT (trae datos, sin datos, falla).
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
import type { ActorRol } from '@/lib/api/types/procedure-runtime';

const DOC = '12345';
const BASE = {
  fullName: null, firstName: null, lastName: null, documentType: 'CC', documentNumber: DOC,
  licenseStatus: null, source: 'RUNT', mode: 'real', providerUnavailable: false,
};
const NO_DATA = { ...BASE, found: false };
const FOUND = { ...BASE, found: true, fullName: 'Juan Perez', firstName: 'Juan', lastName: 'Perez' };
const MANUAL = { ...BASE, found: true, mode: 'manual', fullName: 'Ana Ruiz', firstName: 'Ana', lastName: 'Ruiz' };

const parte = (rol: ActorRol, extra: Record<string, unknown> = {}): Record<string, unknown> => ({
  rol, ordinal: 1, personType: 'natural', tipoDocumento: 'CC', numeroDocumento: '', nombreCompleto: '',
  email: '', telefono: '', ciudad: '', direccion: '', ...extra,
});
const juridica = (rol: ActorRol) =>
  parte(rol, {
    personType: 'juridical', tipoDocumento: 'NIT', numeroDocumento: '900123456',
    nombreCompleto: 'Empresa SAS', representanteLegal: { tipoDocumento: 'CC', numeroDocumento: DOC },
  });
/** Otra parte ya guardada y consultada: no tiene que volver a consultarse. */
const lista = (rol: ActorRol) =>
  parte(rol, { numeroDocumento: '77777', nombreCompleto: 'Otra Persona' });

type Caso = {
  nombre: string;
  modalidad: 'matricula_inicial' | 'traspaso';
  roles?: ActorRol[];
  actores: ReturnType<typeof parte>[];
  rol: string;
  rotulos?: Partial<Record<ActorRol, string>>;
  pestana?: RegExp;
};

const NATURAL: Caso[] = [
  { nombre: 'Matrícula / Otros — comprador', modalidad: 'matricula_inicial', actores: [parte('comprador', { numeroDocumento: DOC })], rol: 'comprador' },
  { nombre: 'Leasing / Cambio de locatario — propietario', modalidad: 'traspaso', roles: ['comprador', 'locatario'], actores: [parte('comprador', { numeroDocumento: DOC }), lista('locatario')], rol: 'propietario' },
  { nombre: 'Leasing / Cambio de locatario — locatario', modalidad: 'traspaso', roles: ['comprador', 'locatario'], actores: [lista('comprador'), parte('locatario', { numeroDocumento: DOC })], rol: 'locatario' },
  { nombre: 'Traspaso — vendedor', modalidad: 'traspaso', actores: [parte('vendedor', { numeroDocumento: DOC }), lista('comprador')], rol: 'vendedor' },
  { nombre: 'Traspaso — comprador', modalidad: 'traspaso', actores: [lista('vendedor'), parte('comprador', { numeroDocumento: DOC })], rol: 'comprador' },
  { nombre: 'Traspaso unilateral — locatario', modalidad: 'matricula_inicial', actores: [parte('comprador', { numeroDocumento: DOC })], rotulos: { comprador: 'Locatario' }, rol: 'locatario' },
  { nombre: 'Traspaso con copropietarios — segundo comprador', modalidad: 'traspaso', actores: [lista('vendedor'), { ...lista('comprador'), porcentaje: 50 }, parte('comprador', { ordinal: 2, numeroDocumento: DOC, porcentaje: 50 })], rol: 'comprador', pestana: /Comprador 2/ },
];
const JURIDICA: Caso[] = [
  { nombre: 'Matrícula / Otros — representante del comprador', modalidad: 'matricula_inicial', actores: [juridica('comprador')], rol: 'representante legal' },
  { nombre: 'Leasing — representante del comprador', modalidad: 'traspaso', roles: ['comprador', 'locatario'], actores: [juridica('comprador'), lista('locatario')], rol: 'representante legal' },
  { nombre: 'Leasing — representante del locatario', modalidad: 'traspaso', roles: ['comprador', 'locatario'], actores: [lista('comprador'), juridica('locatario')], rol: 'representante legal' },
  { nombre: 'Traspaso — representante del vendedor', modalidad: 'traspaso', actores: [juridica('vendedor'), lista('comprador')], rol: 'representante legal' },
  { nombre: 'Traspaso — representante del comprador', modalidad: 'traspaso', actores: [lista('vendedor'), juridica('comprador')], rol: 'representante legal' },
];

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.getInstance.mockResolvedValue({ fieldValues: [] });
  mocks.lookupLegalRepresentativeByNit.mockResolvedValue(null);
  mocks.actorContactLookup.mockResolvedValue({});
  mocks.getBiometricState.mockResolvedValue({ validations: [], provider: 'mock' });
  mocks.confirmRuntPersonManually.mockResolvedValue(MANUAL);
});

async function consultar(caso: Caso) {
  mocks.getActors.mockResolvedValue(caso.actores);
  const user = userEvent.setup();
  render(<ActorsForm instanceId="inst-1" modalidad={caso.modalidad} roles={caso.roles} rotuloPorRol={caso.rotulos} />);
  if (caso.pestana) await user.click(await screen.findByRole('tab', { name: caso.pestana }));
  await screen.findAllByDisplayValue(DOC);
  const botones = screen.getAllByRole('button', { name: 'Consultar RUNT' });
  // El botón del actor bajo prueba es el que comparte bloque con su documento.
  const boton = botones.find((b) => {
    for (let n: HTMLElement | null = b.parentElement, i = 0; n && i < 3; n = n.parentElement, i++) {
      if (within(n).queryByDisplayValue(DOC)) return true;
    }
    return false;
  });
  expect(boton, 'botón «Consultar RUNT» junto al documento').toBeDefined();
  await user.click(boton!);
  await waitFor(() => expect(mocks.runtPersonLookup).toHaveBeenCalledTimes(1));
  expect(mocks.runtPersonLookup.mock.calls[0]![1]).toMatchObject({ documentNumber: DOC });
  return user;
}

describe.each([...NATURAL, ...JURIDICA])('$nombre', (caso) => {
  const representante = caso.rol === 'representante legal';

  it('trae datos: sin modal ni avisos', async () => {
    mocks.runtPersonLookup.mockResolvedValue(FOUND);
    await consultar(caso);
    expect(
      await screen.findByText(representante ? 'Representante encontrado en RUNT.' : 'Persona encontrada en RUNT'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByText('El RUNT no está respondiendo')).toBeNull();
  });

  it('sin datos: modal del actor, aviso al cerrar y confirmación', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    const user = await consultar(caso);
    const titulo = `El RUNT no entregó datos de este ${caso.rol}`;
    const dialog = await screen.findByRole('dialog', { name: titulo });
    await user.click(within(dialog).getByRole('button', { name: /cerrar/i }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());

    await user.click(screen.getByRole('button', { name: 'Confirmar datos' }));
    const abierto = await screen.findByRole('dialog', { name: titulo });
    await user.type(within(abierto).getByLabelText(/Nombres/), 'Ana');
    await user.type(within(abierto).getByLabelText(/Apellidos/), 'Ruiz');
    await user.click(within(abierto).getByRole('checkbox'));
    await user.click(within(abierto).getByRole('button', { name: 'Confirmar datos' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(mocks.confirmRuntPersonManually).toHaveBeenCalledWith('inst-1', {
      documentType: 'CC', documentNumber: DOC, nombres: 'Ana', apellidos: 'Ruiz',
    });
    expect(
      screen.getByText(representante ? 'Datos del representante confirmados manualmente.' : 'Datos confirmados manualmente'),
    ).toBeInTheDocument();
  });

  it('al devolverse al paso: queda el aviso y el modal no se abre solo', async () => {
    mocks.runtPersonLookup.mockResolvedValue(NO_DATA);
    mocks.getActors.mockResolvedValue(caso.actores);
    await consultar(caso);
    await screen.findByRole('dialog');
    cleanup();

    render(<ActorsForm instanceId="inst-1" modalidad={caso.modalidad} roles={caso.roles} rotuloPorRol={caso.rotulos} />);
    if (caso.pestana) await userEvent.setup().click(await screen.findByRole('tab', { name: caso.pestana }));
    expect(await screen.findByRole('button', { name: 'Confirmar datos' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(mocks.runtPersonLookup).toHaveBeenCalledTimes(1);
  });

  it('falla del proveedor: aviso sin modal', async () => {
    mocks.runtPersonLookup.mockResolvedValue({ ...NO_DATA, providerUnavailable: true });
    await consultar(caso);
    expect(await screen.findByText('El RUNT no está respondiendo')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(mocks.confirmRuntPersonManually).not.toHaveBeenCalled();
  });
});
