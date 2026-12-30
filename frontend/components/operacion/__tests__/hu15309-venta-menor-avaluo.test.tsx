// HU #15309 (Feature #15285, Épica #15203) — aviso de venta menor al avalúo en Datos comerciales.
// Uso de ejemplo: <CommercialForm instanceId="inst-1" /> con Fasecolda en 48.000.000 y venta de 40.000.000
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AvaluoSource, SuggestedCommercialValue } from '@/lib/api/types/procedure-runtime';

vi.setConfig({ testTimeout: 15_000 });

const api = vi.hoisted(() => ({
  getCommercial: vi.fn(),
  putCommercial: vi.fn(),
  getSuggestedCommercialValue: vi.fn(),
}));
vi.mock('@/lib/api/tramites-client', () => ({ tramitesClient: api }));

import { CommercialForm } from '../CommercialForm';
import { WizardReadOnlyProvider } from '../WizardReadOnlyContext';

const AVISO = 'El valor de venta es menor al avalúo sugerido';
const fuente = (source: string, value: number | null, status = 'ok'): AvaluoSource => ({
  source,
  status,
  value,
  currency: 'COP',
  message: null,
  muestras: null,
});
const avaluo = (sources: AvaluoSource[], fuentePrincipal: string | null = 'fasecolda'): SuggestedCommercialValue => ({
  sugerido: sources.find((s) => s.source === fuentePrincipal)?.value ?? null,
  fuentePrincipal,
  sources,
});
const FASECOLDA = avaluo([fuente('fasecolda', 48_000_000)]);
const comercial = (valorVenta: number | null) => ({
  valorVenta,
  causal: null,
  tasaImpuesto: null,
  derechos: null,
  metodoPago: null,
});

beforeEach(() => {
  vi.clearAllMocks();
  api.getCommercial.mockResolvedValue(comercial(null));
  api.putCommercial.mockResolvedValue(comercial(null));
  api.getSuggestedCommercialValue.mockResolvedValue(FASECOLDA);
});
afterEach(() => vi.useRealTimers());

const campo = () => screen.getByLabelText<HTMLInputElement>(/^Valor de venta/);
const zona = () => document.getElementById(campo().getAttribute('aria-describedby') ?? '');
const avaluoListo = () => screen.findByText('Fuentes consultadas');
const escribirYSalir = async (valor: string) => {
  const user = userEvent.setup();
  await user.clear(campo());
  await user.type(campo(), valor);
  await user.tab();
};

describe('AC1 — venta menor al avalúo sugerido', () => {
  it('avisa bajo el campo sin marcarlo como error, y deja guardar con esa venta (A-30)', async () => {
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    await escribirYSalir('40000000');

    expect(zona()).toHaveTextContent(AVISO);
    expect(zona()).not.toHaveTextContent('Fasecolda');
    expect(zona()).toHaveAttribute('role', 'status');
    expect(zona()).toHaveAttribute('aria-atomic', 'true');
    expect(campo()).not.toHaveAttribute('aria-invalid');

    await userEvent.click(screen.getByRole('button', { name: 'Guardar datos comerciales' }));
    await waitFor(() =>
      expect(api.putCommercial).toHaveBeenCalledWith('inst-1', expect.objectContaining({ valorVenta: 40_000_000 })),
    );
    expect(await screen.findByText('Datos comerciales guardados')).toBeInTheDocument();
    expect(campo()).toHaveValue('40.000.000');
    expect(zona()).toHaveTextContent(AVISO);
  });

  it('también avisa con una venta ya guardada', async () => {
    api.getCommercial.mockResolvedValue(comercial(10_000_000));
    render(<CommercialForm instanceId="inst-1" />);
    expect(await screen.findByText(AVISO, {}, { timeout: 3_000 })).toBeInTheDocument();
  });

  it('si la fuente principal es otra, dice que compara con Fasecolda (A-31)', async () => {
    api.getSuggestedCommercialValue.mockResolvedValue(
      avaluo([fuente('fasecolda', 48_000_000), fuente('base_gravable', 30_000_000)], 'base_gravable'),
    );
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    await escribirYSalir('40000000');
    expect(zona()).toHaveTextContent(`${AVISO} (Fasecolda)`);
  });

  it('la zona existe desde el inicio y no se actualiza en cada tecla', async () => {
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    const region = zona();
    expect(region).toBeInTheDocument();
    vi.useFakeTimers();
    fireEvent.change(campo(), { target: { value: '4' } });
    act(() => void vi.advanceTimersByTime(500));
    fireEvent.change(campo(), { target: { value: '40' } });
    act(() => void vi.advanceTimersByTime(500));
    expect(region).toBeEmptyDOMElement();
    act(() => void vi.advanceTimersByTime(150));
    expect(region).toHaveTextContent(AVISO);
  });
});

describe('AC2 — sin indicador cuando no corresponde', () => {
  it.each(['48000000', '48000001'])('venta %s, igual o mayor (A-30)', async (venta) => {
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    await escribirYSalir('1000');
    expect(zona()).toHaveTextContent(AVISO);
    await escribirYSalir(venta);
    expect(zona()).toBeEmptyDOMElement();
  });

  it.each([
    ['caída', avaluo([fuente('fasecolda', null, 'error'), fuente('base_gravable', 90_000_000)], 'base_gravable')],
    ['con valor pero sin estado ok', avaluo([fuente('fasecolda', 90_000_000, 'error')])],
    ['en cero', avaluo([fuente('fasecolda', 0)])],
    ['ausente', avaluo([fuente('base_gravable', 90_000_000)], 'base_gravable')],
  ])('Fasecolda %s (A-31)', async (_caso, datos) => {
    api.getSuggestedCommercialValue.mockResolvedValue(datos);
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    await escribirYSalir('1000');
    expect(zona()).toBeEmptyDOMElement();
  });

  it('sin venta no hay indicador', async () => {
    render(<CommercialForm instanceId="inst-1" />);
    await avaluoListo();
    await escribirYSalir('0');
    expect(zona()).toBeEmptyDOMElement();
  });

  it('en solo lectura no consulta el avalúo ni avisa', async () => {
    api.getCommercial.mockResolvedValue(comercial(1_000));
    render(
      <WizardReadOnlyProvider readOnly>
        <CommercialForm instanceId="inst-1" />
      </WizardReadOnlyProvider>,
    );
    await screen.findByDisplayValue('1.000');
    expect(api.getSuggestedCommercialValue).not.toHaveBeenCalled();
    expect(zona()).toBeEmptyDOMElement();
  });

  it('el avalúo de otro trámite no se usa si el del nuevo falla', async () => {
    api.getCommercial.mockResolvedValue(comercial(1_000));
    const { rerender } = render(<CommercialForm instanceId="inst-1" />);
    await screen.findByText(AVISO, {}, { timeout: 3_000 });
    api.getSuggestedCommercialValue.mockRejectedValue(new Error('502'));
    rerender(<CommercialForm instanceId="inst-2" />);
    await screen.findByText(/No se pudo consultar el avalúo/);
    expect(zona()).toBeEmptyDOMElement();
  });
});

it('abrir, escribir y avisar hace una sola consulta de avalúo (A-32)', async () => {
  render(<CommercialForm instanceId="inst-1" />);
  await avaluoListo();
  await escribirYSalir('40000000');
  await escribirYSalir('60000000');
  expect(api.getSuggestedCommercialValue).toHaveBeenCalledTimes(1);
});
