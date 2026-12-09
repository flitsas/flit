import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { TOKEN_STORAGE_KEY } from '@/lib/auth/jwt';
import { TramitesApiError } from '@/lib/api/tramites-client';

const nav = vi.hoisted(() => ({ push: vi.fn(), replace: vi.fn(), lote: null as string | null }));
vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: nav.push, replace: nav.replace, prefetch: vi.fn() }),
  useSearchParams: () => ({ get: (k: string) => (k === 'lote' ? nav.lote : null) }),
}));

const api = vi.hoisted(() => ({
  vistaPrevia: vi.fn(),
  crearLote: vi.fn(),
  obtenerLote: vi.fn(),
  listarItems: vi.fn(),
  reintentarFallidos: vi.fn(),
}));
vi.mock('@/lib/api/envio-ot-masivo-client', async (orig) => ({
  ...(await orig<typeof import('@/lib/api/envio-ot-masivo-client')>()),
  envioOtMasivoClient: api,
}));

import { EnvioOtMasivoFlow } from '../EnvioOtMasivoFlow';
import { PasoResultado } from '../PasoResultado';

const G1 = '11111111-1111-1111-1111-111111111111';
const G2 = '22222222-2222-2222-2222-222222222222';
const TEXTO = `LOTE LT-0001 · destino=entregado · n=2\n${G1}\tR-1\n${G2}\tR-2`;

function token(permissions: string[], extra: object = {}) {
  const b = (o: unknown) => Buffer.from(JSON.stringify(o)).toString('base64url');
  return `${b({ alg: 'none' })}.${b({ sub: 'u', permissions, ...extra })}.`;
}
const vista = (listo: number) => ({
  lote: { clave: 'LT-0001', destino: 'entregado', declarados: 2, lineas: 2 },
  resumen: { listo, yaEntregado: 1, noAsignado: 0, firmaPendiente: 0, noEncontrado: 1, radicadoNoCoincide: 0 },
  items: [
    { linea: 2, procedureInstanceId: G1, radicado: 'R-1', estadoActual: 'asignado', veredicto: listo ? 'listo' : 'ya_entregado', detalle: null },
    { linea: 3, procedureInstanceId: G2, radicado: 'R-2', estadoActual: null, veredicto: 'no_encontrado', detalle: 'No existe' },
  ],
});
const lote = (o: object = {}) => ({
  batchId: 'b1', clave: 'LT-0001', estado: 'terminado', total: 2, pendientes: 0, entregados: 1,
  entregadosConAdvertencia: 0, fallidos: 1, omitidos: 0, creadoPor: 'x', creadoEn: null, terminadoEn: null, ...o,
});
const items = (rows = 1) => ({
  items: Array.from({ length: rows }, (_, i) => ({
    linea: i + 2, procedureInstanceId: G1, radicado: `R-${i + 1}`, resultado: 'fallido', codigo: 'x', detalle: 'Falló', procesadoEn: null,
  })),
  totalCount: rows, page: 1, pageSize: 25,
});

async function pegar(user: ReturnType<typeof userEvent.setup>, texto = TEXTO) {
  const area = await screen.findByLabelText(/Lote armado por FLITO/);
  await user.click(area);
  await user.paste(texto);
}

beforeEach(() => {
  vi.clearAllMocks();
  nav.lote = null;
  window.localStorage.setItem(TOKEN_STORAGE_KEY, token(['tramites.enviar-al-ot.masivo']));
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  window.localStorage.clear();
});

describe('EnvioOtMasivoFlow — HU #14910', () => {
  it('sin el permiso no ofrece la pantalla', () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token([]));
    render(<EnvioOtMasivoFlow />);
    expect(screen.getByRole('alert')).toHaveTextContent(/No tienes permiso/);
    expect(screen.queryByLabelText(/Lote armado/)).toBeNull();
  });

  it('SuperAdmin sin el slug puede usar la pantalla', () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token([], { role: 'SuperAdmin' }));
    render(<EnvioOtMasivoFlow />);
    expect(screen.getByLabelText(/Lote armado/)).toBeInTheDocument();
  });

  it('paso 1: muestra cabecera correcta y habilita la vista previa; con error la deshabilita', async () => {
    const user = userEvent.setup();
    render(<EnvioOtMasivoFlow />);
    expect(screen.getByRole('button', { name: 'Ver vista previa' })).toBeDisabled();
    await pegar(user);
    expect(screen.getByTestId('envio-ot-masivo-estado')).toHaveTextContent(
      'Cabecera correcta · Lote LT-0001 · destino entregado · 2 líneas de 2 declaradas',
    );
    expect(screen.getByRole('button', { name: 'Ver vista previa' })).toBeEnabled();
    await user.clear(screen.getByLabelText(/Lote armado/));
    await pegar(user, TEXTO.replace('n=2', 'n=5'));
    expect(screen.getByTestId('envio-ot-masivo-estado')).toHaveTextContent(/declara 5/);
    expect(screen.getByRole('button', { name: 'Ver vista previa' })).toBeDisabled();
  });

  it('paso 2: muestra veredictos, el texto de solo lectura y envía N trámites', async () => {
    const user = userEvent.setup();
    api.vistaPrevia.mockResolvedValue(vista(1));
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    expect(await screen.findByText(/Revisión de solo lectura/)).toHaveTextContent(/no se consultó el RUNT y no se envió ningún correo/);
    const tabla = screen.getByRole('table', { name: 'Vista previa del lote' });
    expect(within(tabla).getByText('Listo')).toBeInTheDocument();
    expect(within(tabla).getByText('No encontrado en tu compañía')).toBeInTheDocument();
    expect(screen.getByTestId('resumen-listo')).toHaveTextContent('1');
    expect(screen.getByRole('button', { name: 'Enviar 1 trámite al OT' })).toBeEnabled();
  });

  it('paso 2: con 0 listos deshabilita el envío', async () => {
    const user = userEvent.setup();
    api.vistaPrevia.mockResolvedValue(vista(0));
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    expect(await screen.findByRole('button', { name: 'Enviar 0 trámites al OT' })).toBeDisabled();
  });

  it('paso 2: error 400 del servidor se muestra en el paso 1', async () => {
    const user = userEvent.setup();
    api.vistaPrevia.mockRejectedValue(new TramitesApiError(400, 'Conteo distinto', { error: 'conteo_no_coincide' }));
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    expect(await screen.findByText('Conteo distinto')).toBeInTheDocument();
  });

  it('crear lote 202: pasa al resultado y deja el lote en la URL', async () => {
    const user = userEvent.setup();
    api.vistaPrevia.mockResolvedValue(vista(1));
    api.crearLote.mockResolvedValue({ batchId: 'b1', clave: 'LT-0001', total: 2, listos: 1, omitidos: 1, estado: 'en_cola', yaExistia: false });
    api.obtenerLote.mockResolvedValue(lote());
    api.listarItems.mockResolvedValue(items());
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    await user.click(await screen.findByRole('button', { name: /Enviar 1 trámite al OT/ }));
    expect(await screen.findByText('Lote LT-0001')).toBeInTheDocument();
    expect(screen.queryByTestId('lote-ya-aplicado')).toBeNull();
    expect(nav.replace).toHaveBeenCalledWith(expect.stringContaining('lote=b1'));
  });

  it('crear lote 200 (clave existente): indica «Este lote ya se había aplicado»', async () => {
    const user = userEvent.setup();
    api.vistaPrevia.mockResolvedValue(vista(1));
    api.crearLote.mockResolvedValue({ batchId: 'b1', clave: 'LT-0001', total: 2, listos: 1, omitidos: 1, estado: 'terminado', yaExistia: true });
    api.obtenerLote.mockResolvedValue(lote());
    api.listarItems.mockResolvedValue(items());
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    await user.click(await screen.findByRole('button', { name: /Enviar 1 trámite al OT/ }));
    expect(await screen.findByTestId('lote-ya-aplicado')).toHaveTextContent('Este lote ya se había aplicado');
  });
});

describe('Alcance ampliado — HU #14910', () => {
  const conCompania = () => {
    const v = vista(1);
    v.items = v.items.map((i) => ({ ...i, tenantId: 't1', compania: 'ACME SAS' })) as typeof v.items;
    return v;
  };
  async function hastaPrevia() {
    const user = userEvent.setup();
    render(<EnvioOtMasivoFlow />);
    await pegar(user);
    await user.click(screen.getByRole('button', { name: 'Ver vista previa' }));
    await screen.findByText(/Revisión de solo lectura/);
    return user;
  }

  it('el texto ya no dice que se suprimen correos de firma', async () => {
    render(<EnvioOtMasivoFlow />);
    expect(screen.queryByText(/no se envían correos de firma/)).toBeNull();
    expect(screen.getByText(/se avisa a la parte como en el envío individual/)).toBeInTheDocument();
  });

  it('usuario de compañía: «No encontrado en tu compañía» y sin columna Compañía', async () => {
    api.vistaPrevia.mockResolvedValue(conCompania());
    await hastaPrevia();
    const tabla = screen.getByRole('table', { name: 'Vista previa del lote' });
    expect(within(tabla).getByText('No encontrado en tu compañía')).toBeInTheDocument();
    expect(within(tabla).queryByRole('columnheader', { name: /Compañía/ })).toBeNull();
  });

  it('SuperAdmin: «No encontrado» y columna Compañía en la vista previa y el resultado', async () => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, token(['tramites.enviar-al-ot.masivo'], { role: 'SuperAdmin' }));
    api.vistaPrevia.mockResolvedValue(conCompania());
    api.crearLote.mockResolvedValue({ batchId: 'b1', clave: 'LT-0001', total: 2, listos: 1, omitidos: 1, estado: 'terminado', yaExistia: false });
    api.obtenerLote.mockResolvedValue(lote());
    api.listarItems.mockResolvedValue({ ...items(), items: items().items.map((i) => ({ ...i, compania: 'ACME SAS' })) });
    const user = await hastaPrevia();
    const tabla = screen.getByRole('table', { name: 'Vista previa del lote' });
    expect(within(tabla).getByText('No encontrado')).toBeInTheDocument();
    expect(within(tabla).getByRole('columnheader', { name: 'Compañía' })).toBeInTheDocument();
    expect(within(tabla).getAllByText('ACME SAS').length).toBeGreaterThan(0);
    await user.click(screen.getByRole('button', { name: /Enviar 1 trámite al OT/ }));
    const res = await screen.findByRole('table', { name: 'Resultado del lote por trámite' });
    expect(within(res).getByRole('columnheader', { name: 'Compañía' })).toBeInTheDocument();
  });

  it('409 clave_en_uso muestra el mensaje y no avanza', async () => {
    api.vistaPrevia.mockResolvedValue(vista(1));
    api.crearLote.mockRejectedValue(new TramitesApiError(409, 'x', { error: 'clave_en_uso' }));
    const user = await hastaPrevia();
    await user.click(screen.getByRole('button', { name: /Enviar 1 trámite al OT/ }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Esta clave de lote ya se usó. Pide a FLITO un lote nuevo.');
    expect(api.obtenerLote).not.toHaveBeenCalled();
  });
});

describe('PasoResultado — HU #14910', () => {
  it('hace polling hasta que el lote termina y entonces deja de consultar', async () => {
    api.obtenerLote
      .mockResolvedValueOnce(lote({ estado: 'en_proceso', pendientes: 1, fallidos: 0, entregados: 1 }))
      .mockResolvedValue(lote({ estado: 'terminado', pendientes: 0, fallidos: 0, entregados: 2 }));
    api.listarItems.mockResolvedValue(items(0));
    render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} intervaloMs={20} />);
    expect(await screen.findByText('En proceso')).toBeInTheDocument();
    expect(await screen.findByText('Terminado')).toBeInTheDocument();
    const llamadas = api.obtenerLote.mock.calls.length;
    await act(() => new Promise((r) => setTimeout(r, 120)));
    expect(api.obtenerLote.mock.calls.length).toBe(llamadas);
    expect(screen.getByTestId('contador-entregados')).toHaveTextContent('2');
  });

  it('«Reintentar fallidos (n)» solo aparece con fallidos y reintenta', async () => {
    const user = userEvent.setup();
    api.obtenerLote.mockResolvedValue(lote({ fallidos: 3 }));
    api.listarItems.mockResolvedValue(items());
    api.reintentarFallidos.mockResolvedValue(undefined);
    render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} intervaloMs={50} />);
    await user.click(await screen.findByRole('button', { name: 'Reintentar fallidos (3)' }));
    expect(api.reintentarFallidos).toHaveBeenCalledWith('b1');
  });

  it('sin fallidos no ofrece reintentar', async () => {
    api.obtenerLote.mockResolvedValue(lote({ fallidos: 0 }));
    api.listarItems.mockResolvedValue(items());
    render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} />);
    await screen.findByText('Lote LT-0001');
    expect(screen.queryByTestId('envio-ot-reintentar')).toBeNull();
  });

  it('filtra por resultado en el servidor', async () => {
    const user = userEvent.setup();
    api.obtenerLote.mockResolvedValue(lote());
    api.listarItems.mockResolvedValue(items());
    render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} />);
    await user.selectOptions(await screen.findByLabelText('Filtrar por resultado'), 'fallido');
    await waitFor(() =>
      expect(api.listarItems).toHaveBeenLastCalledWith('b1', expect.objectContaining({ resultado: 'fallido', page: 1 })),
    );
  });

  it('estado cargando, vacío y error', async () => {
    // cargando
    api.obtenerLote.mockReturnValue(new Promise(() => {}));
    const a = render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} />);
    expect(a.container.querySelector('[aria-busy="true"], [role="status"]')).not.toBeNull();
    a.unmount();
    // vacío
    api.obtenerLote.mockResolvedValue(lote({ fallidos: 0 }));
    api.listarItems.mockResolvedValue(items(0));
    const b = render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} />);
    expect(await screen.findByText(/Aún no hay resultados/)).toBeInTheDocument();
    b.unmount();
    // error
    api.obtenerLote.mockRejectedValue(new Error('Sin conexión'));
    render(<PasoResultado batchId="b1" yaExistia={false} onVolverATramites={vi.fn()} />);
    expect(await screen.findByText('Sin conexión')).toBeInTheDocument();
  });
});
