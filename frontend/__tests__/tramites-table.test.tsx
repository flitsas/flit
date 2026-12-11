import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

import type { InstanceSummary } from '@/lib/api/types/procedure-runtime';

// ── Mock del cliente HTTP (sin red real) ───────────────────────────
const mocks = vi.hoisted(() => ({
  listInstances: vi.fn(),
  searchInstances: vi.fn(),
  searchEstadoCounts: vi.fn(),
  listFilterFields: vi.fn(),
  // La tira de KPIs pide sus conteos al backend (no se derivan del array del listado).
  listInstanceEstadoCounts: vi.fn().mockResolvedValue({}),
  setPriority: vi.fn(),
  // HU #11054 / #11055 — documentos y consolidado desde el listado.
  getAttachments: vi.fn(),
  fetchAttachmentPreviewUrl: vi.fn(),
  downloadAttachment: vi.fn(),
  // HU #12786 — el consolidado se pide a la ruta de entrega (vigente), no al id del resumen.
  entregarConsolidado: vi.fn(),
  // Frente C, etapa 1 — modal de detalle de un trámite ya radicado.
  getInstance: vi.fn(),
  // HU #12185 — el panel del trámite pide el historial paginado (que sí trae usuario y compañía),
  // no el `statusHistory` del detalle, que no trae ninguno de los dos.
  getStatusHistory: vi.fn().mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 50 }),
  listBiometricExpediente: vi.fn(),
  // ICT (PR #204) — pausa individual y masiva + cierre del subflujo de placa.
  pauseInstance: vi.fn(),
  pauseInstancesMassive: vi.fn(),
  enviarAlOt: vi.fn(),
  // Bug #13194 (P3) — soporte del SOAT en asignado desde el modal «Enviar al OT».
  analyzeDocument: vi.fn(),
  uploadAttachment: vi.fn(),
  persistOcrFields: vi.fn(),
  validateSoatViaRunt: vi.fn(),
  // La tabla consulta la config del tenant al montar (bloqueo de creación por familia y
  // "solo vehículos propios"); sin este mock el efecto revienta y tumba todo el archivo.
  getConsultationConfig: vi.fn(),
}));

vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: mocks,
  DEV_TENANT_ID: 'tenant-dev',
  DEV_USER_ID: 'user-dev',
}));

// Preferencias de columnas: sin mock, el put fallaba y el selector revertía la selección.
vi.mock('@/lib/api/ui-preferences', () => ({
  uiPreferencesClient: {
    get: vi.fn().mockResolvedValue({ scope: 'tramites.columns', value: {} }),
    put: vi.fn().mockResolvedValue({ scope: 'tramites.columns', value: { visible: [] } }),
  },
}));

// La tabla usa useRouter para abrir cada fila; en jsdom no hay router montado.
const routerPush = vi.hoisted(() => vi.fn());
vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: routerPush, replace: vi.fn(), prefetch: vi.fn() }),
}));

import { TramitesTable } from '@/components/operacion/TramitesTable';
// HU #12163 — el menú de acciones avanzadas del admin usa `useToast` (feedback de las 5 acciones
// nuevas): la tabla ahora necesita `<ToastProvider>` en el árbol, igual que en producción
// (`app/page.tsx` y `app/tramites/layout.tsx` ya envuelven la pantalla con él).
import { ToastProvider } from '@/components/admin/Toast';
import { TOKEN_STORAGE_KEY } from '@/lib/auth/jwt';
import { uiPreferencesClient } from '@/lib/api/ui-preferences';
import { TRAMITES_COLUMN_KEYS } from '@/lib/tramites/tramites-table-columns';

/** Genera n instancias draft con placa única (P0001, P0002, …). */
/**
 * Enciende desde el selector columnas que NO vienen en el default de la pantalla (Firmas, Gestor,
 * Fuente y los desgloses). Cierra el panel al terminar para que sus etiquetas no interfieran con
 * las búsquedas por texto del propio test.
 */
async function activarColumnas(...labels: string[]): Promise<void> {
  await userEvent.click(screen.getByRole('button', { name: /Columnas/i }));
  for (const label of labels) {
    await userEvent.click(screen.getByRole('checkbox', { name: new RegExp(`^${label}$`, 'i') }));
  }
  await userEvent.keyboard('{Escape}');
}

function makeInstances(n: number): InstanceSummary[] {
  return Array.from({ length: n }, (_, i) => {
    const num = String(i + 1).padStart(4, '0');
    return {
      id: `inst-${num}`,
      referenceNumber: `TR-${num}`,
      modalidad: 'TRASPASO',
      estado: 'borrador',
      placa: `P${num}`,
      vin: `VIN-${num}`,
      vehiculoMarca: 'Toyota',
      vehiculoLinea: 'Corolla',
      compradorNombre: `Comprador ${num}`,
      compradorDocumento: `100${num}`,
      vendedorNombre: `Vendedor ${num}`,
      vendedorDocumento: `200${num}`,
      organismoTransito: null,
      pasoActual: 2,
      totalPasos: 6,
      createdAt: '2026-06-18T00:00:00Z',
      // HU #10350 — defaults: borrador no finalizado, sin validación async ni firma pendiente.
      draftFinalizedAt: null,
      identityValidationStatus: null,
      signaturePending: false,
      canSubmit: false,
      prioritario: false,
      tenantId: '11111111-1111-1111-1111-111111111111',
      companiaNombre: null,
      subsanacionActiva: false,
      subsanacionCount: 0,
      ultimoRechazoMotivo: null,
      // HU #11056 — columnas de seguimiento. Por defecto: sin modificar, sin gestor resuelto,
      // origen plataforma, partes sin acreditar y sin consolidado generado.
      updatedAt: null,
      gestorNombre: null,
      fuente: 'dashboard',
      firmaVendedorEstado: 'pendiente',
      firmaCompradorEstado: 'pendiente',
      consolidadoAttachmentId: null,
    } satisfies InstanceSummary;
  });
}

/**
 * Abre el menú de acciones de una fila. Desde HU #11037 las acciones de la fila viven dentro de un
 * `ActionsMenu` (dropdown) en vez de botones sueltos: hay que abrirlo antes de buscar el ítem.
 */
async function abrirAcciones(referenceNumber = 'TR-0001') {
  await userEvent.click(
    screen.getByRole('button', { name: new RegExp(`Acciones del trámite ${referenceNumber}`) }),
  );
}

beforeEach(() => {
  vi.clearAllMocks();
  // El tamaño de página se recuerda en `sessionStorage` (HU #12188) y este no se limpia solo entre
  // casos: sin esto, el que elige 25 filas se lo dejaría puesto a todos los que vienen después.
  sessionStorage.clear();
  // HU #12107 — la tabla pasó al camino POST (`searchInstances`), que es el único que lleva
  // condiciones. Se cablea sobre `listInstances` para que los casos que ya sembraban filas por ahí
  // sigan valiendo sin tocarlos: lo que cambió es el transporte, no lo que devuelve el servidor.
  //
  // HU #12188 — y desde que la tabla pagina contra el servidor, este puente tiene que COMPORTARSE
  // como uno: aplicar la búsqueda y el marcado prioritario, recortar por `skip`/`take` y devolver
  // el total del universo, no el de la página. Un doble que devolviera siempre todo dejaría pasar
  // en verde justo lo que esta HU corrige — una tabla que pagina sobre lo que ya tenía en memoria.
  mocks.searchInstances.mockImplementation(async (params?: unknown) => {
    const todos: InstanceSummary[] = (await mocks.listInstances(params)) ?? [];
    const p = (params ?? {}) as {
      busqueda?: string;
      prioritario?: boolean;
      skip?: number;
      take?: number;
    };

    let universo = todos;

    const texto = p.busqueda?.trim().toLowerCase();
    if (texto) {
      universo = universo.filter((i) => {
        // El radicado casa EXACTO, igual que en el servidor: con un consecutivo numérico corto,
        // la subcadena convierte cualquier búsqueda en medio listado.
        if (i.referenceNumber?.toLowerCase() === texto) return true;
        return [
          i.placa,
          i.vin,
          i.compradorNombre,
          i.vendedorNombre,
          i.compradorDocumento,
          i.vendedorDocumento,
          i.organismoTransito,
          i.companiaNombre,
        ]
          .filter(Boolean)
          .join(' ')
          .toLowerCase()
          .includes(texto);
      });
    }

    if (p.prioritario) universo = universo.filter((i) => i.prioritario);

    const skip = p.skip ?? 0;
    const take = p.take ?? universo.length;
    return { items: universo.slice(skip, skip + take), total: universo.length };
  });
  mocks.searchEstadoCounts.mockImplementation((params?: unknown) =>
    mocks.listInstanceEstadoCounts(params),
  );
  mocks.listFilterFields.mockResolvedValue([]);
  // clearAllMocks borra la implementación: sin re-armarla el efecto de config recibe undefined
  // y encadena .then sobre él. Por defecto, ninguna familia bloqueada.
  mocks.getConsultationConfig.mockResolvedValue({
    vehiclePlate: 'kyverum_runt',
    onlyOwnVehicles: false,
    blockProcedureFamily: { matriculas: false, traspaso: false, otros: false },
  });
});

/**
 * HU #12188 — la paginación consulta al SERVIDOR: `page`/`pageSize` viajan como `skip`/`take` y el
 * total lo cuenta el servidor. El doble de `searchInstances` (arriba) se comporta como tal, así que
 * estos casos ejercitan el contrato de verdad y no un recorte en memoria.
 *
 * El resumen dice el RANGO —«Mostrando 11–20 de 23»— y no «10 de 23»: con paginación de servidor lo
 * segundo no distingue la página 2 de la primera.
 */
describe('TramitesTable — paginación', () => {
  it('no muestra botones de página cuando todo cabe en una página, pero sí el conteo', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(10));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    const nav = screen.getByRole('navigation', { name: 'Paginación de trámites' });
    // La píldora de conteo suelta desapareció: la cuenta ahora vive SOLO aquí, incluso con una
    // única página.
    expect(within(nav).getByText('Mostrando 1–10 de 10')).toBeInTheDocument();
    expect(within(nav).queryByRole('button', { name: 'Página anterior' })).not.toBeInTheDocument();
    expect(within(nav).queryByRole('button', { name: 'Página 1' })).not.toBeInTheDocument();
  });

  it('pagina a 10 filas por página y navega entre páginas', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(23));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    // Página 1: P0001..P0010 visibles, P0011 no.
    await screen.findByText('P0001');
    expect(screen.getByText('P0010')).toBeInTheDocument();
    expect(screen.queryByText('P0011')).not.toBeInTheDocument();

    const nav = screen.getByRole('navigation', { name: 'Paginación de trámites' });
    // Paginación numerada del diseño: la página activa se marca con aria-current="page".
    expect(within(nav).getByRole('button', { name: 'Página 1', current: 'page' })).toBeInTheDocument();
    expect(within(nav).getByText('Mostrando 1–10 de 23')).toBeInTheDocument();
    // En la primera página "Anterior" está deshabilitado.
    expect(within(nav).getByRole('button', { name: 'Página anterior' })).toBeDisabled();

    // Avanzar a página 2. Ahora es una consulta nueva, no un `slice`: hay que esperar la respuesta.
    await userEvent.click(
      within(nav).getByRole('button', { name: 'Página siguiente' }),
    );
    expect(await screen.findByText('P0011')).toBeInTheDocument();
    expect(screen.queryByText('P0010')).not.toBeInTheDocument();
    expect(screen.getByText('P0020')).toBeInTheDocument();
    // Y la página se pidió al servidor con su tramo, que es lo que esta HU corrige: antes se
    // pedían 200 filas una vez y las páginas siguientes no existían.
    expect(mocks.searchInstances).toHaveBeenLastCalledWith(
      expect.objectContaining({ skip: 10, take: 10 }),
    );

    // Avanzar a página 3 (última, parcial: 3 filas) → "Siguiente" deshabilitado.
    await userEvent.click(
      screen.getByRole('button', { name: 'Página siguiente' }),
    );
    expect(await screen.findByText('P0021')).toBeInTheDocument();
    expect(screen.getByText('P0023')).toBeInTheDocument();
    // Se vuelve a consultar el `nav`: cada página es un render nuevo, y el nodo capturado antes
    // puede haber quedado desprendido del documento.
    const navFinal = screen.getByRole('navigation', { name: 'Paginación de trámites' });
    expect(within(navFinal).getByRole('button', { name: 'Página 3', current: 'page' })).toBeInTheDocument();
    expect(within(navFinal).getByText('Mostrando 21–23 de 23')).toBeInTheDocument();
    expect(
      within(navFinal).getByRole('button', { name: 'Página siguiente' }),
    ).toBeDisabled();
  });

  it('vuelve a la primera página al aplicar un filtro de búsqueda', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(23));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const nav = await screen.findByRole('navigation', {
      name: 'Paginación de trámites',
    });
    await userEvent.click(
      within(nav).getByRole('button', { name: 'Página siguiente' }),
    );
    expect(await screen.findByText('P0011')).toBeInTheDocument();
    // Se vuelve a consultar el `nav`: cada página es un render nuevo.
    expect(
      screen.getByRole('button', { name: 'Página 2', current: 'page' }),
    ).toBeInTheDocument();

    // Buscar "Comprador" casa las 23 (siguen 3 páginas) pero vuelve a la 1: con otro conjunto de
    // resultados, «la página 2» ya no describe el mismo tramo.
    await userEvent.type(
      screen.getByRole('searchbox', { name: 'Buscar trámites' }),
      'Comprador',
    );
    expect(await screen.findByText('P0001')).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Página 1', current: 'page' }),
    ).toBeInTheDocument();
    expect(screen.queryByText('P0011')).not.toBeInTheDocument();
  });

  it('la búsqueda se resuelve en el SERVIDOR, no sobre las filas cargadas', async () => {
    // Es el defecto que motiva la HU: con la búsqueda en el cliente, un trámite que existe pero
    // quedó fuera de la página respondía «sin resultados» — una respuesta falsa, no una limitación.
    mocks.listInstances.mockResolvedValue(makeInstances(23));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    // P0023 está en la tercera página: en el navegador no se ha cargado nunca.
    await userEvent.type(screen.getByRole('searchbox', { name: 'Buscar trámites' }), 'P0023');

    expect(await screen.findByText('P0023')).toBeInTheDocument();
    await waitFor(() =>
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ busqueda: 'P0023' }),
      ),
    );
  });

  it('el tamaño de página se elige, vuelve a la primera y se recuerda en la sesión', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(23));
    const { unmount } = render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    await userEvent.selectOptions(screen.getByLabelText('Filas por página'), '30');

    expect(await screen.findByText('P0023')).toBeInTheDocument();
    await waitFor(() =>
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ skip: 0, take: 30 }),
      ),
    );

    // Se recuerda «durante la sesión»: al volver a la pantalla sigue en 30.
    unmount();
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    expect(await screen.findByLabelText('Filas por página')).toHaveValue('30');
  });
});

describe('TramitesTable — filtro por estado en el slider KPI', () => {
  // El estado dejó de filtrarse en cliente: la tarjeta manda `estado` al backend. Lo que se
  // comprueba aquí es esa llamada, no que el array se recorte en memoria — el listado trae como
  // mucho una página, así que recortarla contestaba "los entregados que cupieron", no "los
  // entregados". Y el conteo de la tarjeta viene del backend por la misma razón.
  it('al clic en una tarjeta pide ese estado al backend y no expone el filtro en Filtros', async () => {
    const [a, b] = makeInstances(2);
    const borrador = { ...a, estado: 'borrador', placa: 'AAA111' };
    const entregado = { ...b, estado: 'entregado', placa: 'BBB222' };
    // El mock hace de servidor: devuelve según el `estado` pedido.
    mocks.listInstances.mockImplementation(async (params?: { estado?: string }) =>
      params?.estado === 'entregado' ? [entregado] : [borrador, entregado],
    );
    mocks.listInstanceEstadoCounts.mockResolvedValue({ borrador: 1, entregado: 1 });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AAA111');
    expect(screen.getByText('BBB222')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Entregado: 1 trámite' }));
    await waitFor(() =>
      expect(mocks.listInstances).toHaveBeenCalledWith(
        expect.objectContaining({ estado: 'entregado' }),
      ),
    );
    expect(await screen.findByText('BBB222')).toBeInTheDocument();
    expect(screen.queryByText('AAA111')).not.toBeInTheDocument();

    // Segundo clic en la misma tarjeta: quita el filtro y la petición vuelve a ir sin `estado`.
    await userEvent.click(screen.getByRole('button', { name: 'Entregado: 1 trámite' }));
    expect(await screen.findByText('AAA111')).toBeInTheDocument();
    expect(screen.getByText('BBB222')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /^Filtros/ }));
    expect(screen.queryByText('Filtrar por estado')).not.toBeInTheDocument();
  });

  // La tira habla del UNIVERSO, la tabla de una página: por eso los conteos no se derivan de las
  // filas traídas. Si se derivaran, un tenant que no cupiera en la ventana vería "1 borrador"
  // teniendo cientos.
  it('los conteos de la tira los sirve el backend, no se cuentan las filas de la página', async () => {
    const [a] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([{ ...a, estado: 'borrador', placa: 'AAA111' }]);
    mocks.listInstanceEstadoCounts.mockResolvedValue({ borrador: 340, entregado: 12 });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AAA111');
    expect(
      await screen.findByRole('button', { name: 'Borrador: 340 trámites' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Entregado: 12 trámites' })).toBeInTheDocument();
  });
});

describe('TramitesTable — validación de identidad async (HU #10350, AC3)', () => {
  const [base] = makeInstances(1);

  it('borrador finalizado en proceso muestra el chip "Pendiente validación"', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'pending',
        placa: 'PEND01',
        estado: 'borrador',
        draftFinalizedAt: '2026-06-20T10:00:00Z',
        identityValidationStatus: 'en_proceso',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const row = (await screen.findByText('PEND01')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Pendiente validación')).toBeInTheDocument();
    // Accesible: el chip expone su estado por aria-label.
    expect(within(row).getByLabelText('Estado: Pendiente validación')).toBeInTheDocument();
    // Aún no se puede radicar → la acción sigue siendo "Continuar". Desde HU #11037 vive dentro del
    // menú de acciones de la fila, así que hay que abrirlo.
    await abrirAcciones();
    expect(screen.getByRole('menuitem', { name: /Continuar/ })).toBeInTheDocument();
  });

  it('identidad aprobada con firma pendiente muestra "Pendiente firma"', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'firma',
        placa: 'FIRM01',
        estado: 'borrador',
        draftFinalizedAt: '2026-06-20T10:00:00Z',
        identityValidationStatus: 'aprobado',
        signaturePending: true,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const row = (await screen.findByText('FIRM01')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Pendiente firma')).toBeInTheDocument();
  });

  it('identidad aprobada + canSubmit muestra "Listo para radicar" y acción "Radicar"', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'ready',
        placa: 'RDY001',
        estado: 'borrador',
        draftFinalizedAt: '2026-06-20T10:00:00Z',
        identityValidationStatus: 'aprobado',
        signaturePending: false,
        canSubmit: true,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const row = (await screen.findByText('RDY001')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Listo para radicar')).toBeInTheDocument();
    // La acción vive dentro del menú de la fila desde HU #11037.
    await abrirAcciones();
    expect(screen.getByRole('menuitem', { name: /Radicar/ })).toBeInTheDocument();
  });
});

describe('TramitesTable — organismo de tránsito', () => {
  const [base] = makeInstances(1);

  it('muestra el organismo en la fila y permite filtrar por él', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'a', placa: 'BOG001', organismoTransito: 'Secretaría de Movilidad Bogotá' },
      { ...base, id: 'b', placa: 'CAL001', organismoTransito: 'Cali — STTMP' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('BOG001');
    expect(screen.getByText('Secretaría de Movilidad Bogotá')).toBeInTheDocument();
    expect(screen.getByText('Cali — STTMP')).toBeInTheDocument();

    // El buscador también filtra por organismo (siempre visible en la tarjeta de filtros). Desde la
    // HU #12188 la búsqueda va al servidor tras un respiro, así que hay que esperar la respuesta.
    await userEvent.type(
      screen.getByRole('searchbox', { name: 'Buscar trámites' }),
      'Cali',
    );
    await waitFor(() => expect(screen.queryByText('BOG001')).not.toBeInTheDocument());
    expect(screen.getByText('CAL001')).toBeInTheDocument();
  });
});

// ── HU #10536 — trámite prioritario: estrella (toggle) + filtro "Prioritarios" ──
describe('TramitesTable — HU #10536 prioridad', () => {
  const [base] = makeInstances(1);

  it('la estrella marca prioritario: llama a setPriority y refleja el estado (optimista)', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'p1', placa: 'PRI001', prioritario: false },
    ]);
    mocks.setPriority.mockResolvedValue({ id: 'p1', prioritario: true });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const star = await screen.findByRole('button', {
      name: /Marcar como prioritario el trámite/,
    });
    expect(star).toHaveAttribute('aria-pressed', 'false');

    await userEvent.click(star);

    expect(mocks.setPriority).toHaveBeenCalledWith('p1', true, undefined);
    // Optimista: la fila pasa a ofrecer "Quitar prioridad" sin esperar un refetch.
    expect(
      await screen.findByRole('button', { name: /Quitar prioridad al trámite/ }),
    ).toBeInTheDocument();
  });

  it('al marcar prioritario la fila sube a la primera posición sin recargar', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'x1', referenceNumber: 'TR-X1', placa: 'AAA111', prioritario: false },
      { ...base, id: 'x2', referenceNumber: 'TR-X2', placa: 'BBB222', prioritario: false },
    ]);
    mocks.setPriority.mockResolvedValue({ id: 'x2', prioritario: true });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AAA111');
    const filas = () =>
      within(screen.getByRole('table', { name: 'Trámites en curso' }))
        .getAllByRole('row')
        .slice(1);
    expect(filas()[0].textContent).toContain('AAA111');

    await userEvent.click(
      screen.getByRole('button', { name: 'Marcar como prioritario el trámite TR-X2' }),
    );

    // Sin refetch ni recarga: el listado se reordena con el MISMO criterio del backend
    // (prioritarios primero), así que la fila marcada pasa a encabezar la tabla.
    expect(mocks.listInstances).toHaveBeenCalledTimes(1);
    expect(filas()[0].textContent).toContain('BBB222');
    expect(filas()[1].textContent).toContain('AAA111');
  });

  it('al marcar prioritario la fila sube a la primera posición sin recargar', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'x1', referenceNumber: 'TR-X1', placa: 'AAA111', prioritario: false },
      { ...base, id: 'x2', referenceNumber: 'TR-X2', placa: 'BBB222', prioritario: false },
    ]);
    mocks.setPriority.mockResolvedValue({ id: 'x2', prioritario: true });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AAA111');
    const filas = () =>
      within(screen.getByRole('table', { name: 'Trámites en curso' }))
        .getAllByRole('row')
        .slice(1);
    expect(filas()[0].textContent).toContain('AAA111');

    await userEvent.click(
      screen.getByRole('button', { name: 'Marcar como prioritario el trámite TR-X2' }),
    );

    // Sin refetch ni recarga: el listado se reordena con el MISMO criterio del backend
    // (prioritarios primero), así que la fila marcada pasa a encabezar la tabla.
    expect(mocks.listInstances).toHaveBeenCalledTimes(1);
    expect(filas()[0].textContent).toContain('BBB222');
    expect(filas()[1].textContent).toContain('AAA111');
  });

  it('el filtro "Prioritarios" muestra solo los trámites prioritarios', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'a', placa: 'PRIO01', prioritario: true },
      { ...base, id: 'b', placa: 'NORM01', prioritario: false },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('PRIO01');
    expect(screen.getByText('NORM01')).toBeInTheDocument();

    await userEvent.click(
      screen.getByRole('button', { name: 'Mostrar solo trámites prioritarios' }),
    );

    expect(screen.getByText('PRIO01')).toBeInTheDocument();
    expect(screen.queryByText('NORM01')).not.toBeInTheDocument();
  });
});

// ── #1 — SuperAdmin: columna + filtro Compañía + abrir con ?t= ──────────────
function superAdminToken(): string {
  const b64 = (o: unknown) =>
    btoa(JSON.stringify(o)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${b64({ alg: 'none' })}.${b64({ sub: 'admin', role: 'SuperAdmin' })}.`;
}

function instance(over: Partial<InstanceSummary>): InstanceSummary {
  return {
    id: 'i', referenceNumber: 'TR', modalidad: 'TRASPASO', estado: 'borrador',
    placa: 'P', vin: 'V', vehiculoMarca: 'M', vehiculoLinea: 'L',
    compradorNombre: 'C', compradorDocumento: '1', organismoTransito: null,
    pasoActual: 1, totalPasos: 6, createdAt: '2026-06-18T00:00:00Z',
    draftFinalizedAt: null, identityValidationStatus: null,
    signaturePending: false, canSubmit: false, prioritario: false,
    tenantId: 't', companiaNombre: null,
    subsanacionActiva: false, subsanacionCount: 0, ultimoRechazoMotivo: null,
    ...over,
  };
}

describe('TramitesTable — subsanación / motivo de rechazo', () => {
  const [base] = makeInstances(1);

  it('no muestra chips en la fila; el aviso abre la ventanita de subsanación con flags', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'sub-1',
        placa: 'SUB001',
        estado: 'rechazado',
        subsanacionActiva: true,
        subsanacionCount: 2,
        ultimoRechazoMotivo: null,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const row = (await screen.findByText('SUB001')).closest('tr') as HTMLElement;
    expect(within(row).queryByText('En subsanación')).not.toBeInTheDocument();
    expect(within(row).queryByText('Subsanado ×2')).not.toBeInTheDocument();

    await userEvent.click(
      screen.getByRole('button', { name: 'Ver subsanación de TR-0001' }),
    );
    const dialog = screen.getByRole('dialog', { name: 'Subsanación de TR-0001' });
    expect(within(dialog).getByText('En subsanación')).toBeInTheDocument();
    expect(within(dialog).getByText('Subsanado ×2')).toBeInTheDocument();
    expect(within(dialog).queryByText('Motivo del OT')).not.toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();

    // Escape cierra la ventanita.
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('dialog', { name: 'Subsanación de TR-0001' })).not.toBeInTheDocument();

    // Clic fuera también la cierra.
    await userEvent.click(screen.getByRole('button', { name: 'Ver subsanación de TR-0001' }));
    expect(screen.getByRole('dialog', { name: 'Subsanación de TR-0001' })).toBeInTheDocument();
    await userEvent.click(document.body);
    expect(screen.queryByRole('dialog', { name: 'Subsanación de TR-0001' })).not.toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('un rechazado sin subsanación no muestra el aviso; su motivo vive en la columna «Motivo del rechazo»', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'rej-1',
        placa: 'REJ001',
        estado: 'rechazado',
        subsanacionActiva: false,
        subsanacionCount: 0,
        ultimoRechazoMotivo: 'Falta certificado de tradición',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('REJ001');
    expect(screen.queryByRole('button', { name: /Ver subsanación de/ })).not.toBeInTheDocument();
    expect(screen.queryByText('Falta certificado de tradición')).not.toBeInTheDocument();

    await activarColumnas('Motivo del rechazo');
    expect(screen.getByTestId('tramite-motivo-rechazo')).toHaveTextContent(
      'Falta certificado de tradición',
    );
    expect(screen.queryByText('Motivo del OT')).not.toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  // Bug #12376, defecto 1 — al anular un trámite que venía de Rechazado, el motivo del OT ya NO es
  // vigente (el historial general sí lo conserva; esto solo cubre la UI del estado actual).
  it('en Anulado no muestra el motivo del OT como vigente', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'anu-1',
        placa: 'ANU001',
        estado: 'anulado',
        subsanacionActiva: false,
        subsanacionCount: 1,
        ultimoRechazoMotivo: 'Falta certificado de tradición',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('ANU001');
    await activarColumnas('Motivo del rechazo');
    // La celda de la columna no pinta el motivo en Anulado.
    expect(screen.queryByText('Falta certificado de tradición')).not.toBeInTheDocument();
    expect(screen.getByRole('columnheader', { name: /Motivo del rechazo/ })).toBeInTheDocument();
    expect(screen.queryByTestId('tramite-motivo-rechazo')).not.toBeInTheDocument();
    expect(screen.queryByTestId('tramite-motivo-rechazo-vacio')).not.toBeInTheDocument();

    const trigger = screen.getByRole('button', { name: 'Ver subsanación de TR-0001' });
    await userEvent.click(trigger);
    expect(screen.queryByText('Motivo del OT')).not.toBeInTheDocument();
    expect(screen.queryByText('Falta certificado de tradición')).not.toBeInTheDocument();
    // La subsanación histórica (conteo) sí puede seguir mostrándose: no es "motivo activo".
    expect(screen.getByText('Subsanado ×1')).toBeInTheDocument();
  });
});

describe('TramitesTable — SuperAdmin multi-tenant', () => {
  beforeEach(() => {
    document.cookie = `flit_token=${superAdminToken()}; path=/`;
  });
  afterEach(() => {
    document.cookie = 'flit_token=; path=/; Max-Age=0';
  });

  // HU #11057 — la columna dedicada "Compañía" desapareció: la razón social vive ahora en la
  // columna "Gestor" (empresa + persona que radica), que es la misma información con más contexto y
  // para todos los perfiles. El filtro por compañía del SuperAdmin sigue intacto.
  it('muestra la compañía en Gestor, conserva el filtro y abre con el tenant de la fila (?t=)', async () => {
    // El catálogo se pide al montar, así que se fija ANTES del render.
    mocks.listFilterFields.mockResolvedValue([
      {
        id: 'compania', label: 'Compañía', kind: 'opcion', group: 'Alcance',
        operators: ['es_alguno', 'no_es_ninguno'],
        options: [{ value: 'ten-a', label: 'Empresa A' }],
        hint: null, admiteLista: true,
      },
    ]);
    mocks.listInstances.mockResolvedValue([
      instance({ id: 'a', placa: 'AAA111', tenantId: 'ten-a', companiaNombre: 'Empresa A' }),
      instance({ id: 'b', placa: 'BBB222', tenantId: 'ten-b', companiaNombre: 'Empresa B' }),
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AAA111');
    // Ajuste 2026-11-10 (D2=a) — Gestor viene en el default: no hace falta encenderla.
    // `getByRole('row')` ya no es único: la cabecera y cada fila de datos son `<tr>` (role="row"
    // implícito), así que se acota a la cabecera con `getAllByRole('row')[0]`.
    const table = screen.getByRole('table', { name: 'Trámites en curso' });
    const header = within(table).getAllByRole('row')[0];
    expect(within(header).getByText('Gestor')).toBeInTheDocument();
    expect(within(header).queryByText('Compañía')).not.toBeInTheDocument();
    expect(within(table).getByText('Empresa A')).toBeInTheDocument();
    // El filtro por compañía ya no es un desplegable propio del panel: es un campo más del
    // catálogo que sirve el servidor, en el grupo «Alcance», igual que en Consultas. El de antes
    // solo conocía las compañías de la PÁGINA cargada y filtraba sobre ella, así que escondía
    // filas en vez de acotar el listado — y el total seguía contando las escondidas.
    await userEvent.click(screen.getByRole('button', { name: /^Filtros/ }));
    await waitFor(() =>
      expect(
        within(screen.getByTestId('tramites-campos')).getByRole('button', { name: 'Compañía' }),
      ).toBeInTheDocument(),
    );
    await userEvent.keyboard('{Escape}');

    // Abrir una fila navega con ?t=<tenant de la fila>. Desde el ajuste 2026-11-10 solo el
    // radicado abre (el resto de la fila se puede seleccionar y copiar).
    const filaA = screen.getByText('AAA111').closest('tr') as HTMLElement;
    await userEvent.click(within(filaA).getByRole('button', { name: /^Abrir trámite/ }));
    expect(routerPush).toHaveBeenCalledWith('/tramites/a?t=ten-a');
  });
});

// HU #11020 — el dashboard identifica el traspaso por sus DOS actores, sin abrir el trámite.
describe('TramitesTable — actores del traspaso (HU #11020)', () => {
  it('muestra las columnas de vendedor y comprador con sus valores', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    // La cabecera dice "Vendedor" a secas: la celda solo pinta `vendedorNombre`. El filtro
    // específico conserva su propio rótulo, así que basta con que el texto exista ≥1 vez.
    expect(screen.getAllByText('Vendedor').length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText('Comprador').length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('Vendedor 0001')).toBeInTheDocument();
    expect(screen.getByText('Comprador 0001')).toBeInTheDocument();
  });

  it('en matrícula inicial (sin vendedor) la celda queda vacía sin romper la fila', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, modalidad: 'MATRICULAS', vendedorNombre: null, vendedorDocumento: null },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.getByText('Comprador 0001')).toBeInTheDocument();
    expect(screen.queryByText('Vendedor 0001')).toBeNull();
  });
});

// HU #11057 — columnas del listado; el default es compacto (el resto se activa con "Columnas").
describe('TramitesTable — columnas del listado (HU #11057)', () => {
  it('muestra por defecto las columnas esenciales (sin scroll de catálogo completo)', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    // `getByRole('row')` ya no es único (cabecera + una fila por `<tr>`): se acota a la cabecera.
    const header = within(screen.getByRole('table', { name: 'Trámites en curso' })).getAllByRole(
      'row',
    )[0];
    for (const col of [
      'Radicado',
      'Vehículo',
      'Vendedor',
      'Comprador',
      'Gestor',
      'Trámite',
      'Organismo de tránsito',
      'Acciones',
    ]) {
      expect(within(header).getByText(col)).toBeInTheDocument();
    }
    // Placa, VIN y marca/modelo van juntos en la columna "Vehículo": no hay columnas propias.
    expect(within(header).queryByText('VIN')).not.toBeInTheDocument();
    expect(within(header).queryByText('Placa')).not.toBeInTheDocument();
    // Columnas cuyo dato viaja apilado en una celda compuesta: fuera de la cabecera por defecto,
    // disponibles en el selector para moverlo a su propia columna.
    expect(within(header).queryByText('Paso')).not.toBeInTheDocument();
    expect(within(header).queryByText('Estado')).not.toBeInTheDocument();
    expect(within(header).queryByText('Fecha radicación')).not.toBeInTheDocument();
    // La acreditación de cada parte va dentro de su columna de actor: no hay columna "Firmas".
    expect(within(header).queryByText('Firmas')).not.toBeInTheDocument();
    // Fuera del default por decisión de producto: el gestor la enciende desde "Columnas".
    expect(within(header).queryByText('Fuente')).not.toBeInTheDocument();
  });

  it('permite activar columnas opcionales desde el selector', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    // Preferencias: sin backend en test, setVisible actualiza estado local.
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    await userEvent.click(screen.getByRole('button', { name: /Columnas/i }));
    await userEvent.click(screen.getByRole('checkbox', { name: /^Estado$/i }));
    await userEvent.click(screen.getByRole('checkbox', { name: /^Paso$/i }));

    const header = within(screen.getByRole('table', { name: 'Trámites en curso' })).getAllByRole(
      'row',
    )[0];
    expect(within(header).getByText('Estado')).toBeInTheDocument();
    expect(within(header).getByText('Paso')).toBeInTheDocument();
  });

  it('al activar una columna compuesta, el dato se MUEVE a su columna en vez de duplicarse', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, vehiculoMarca: 'RENAULT', vehiculoLinea: 'STEPWAY' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    const rows = () => screen.getByRole('table', { name: 'Trámites en curso' });
    // Por defecto la marca va apilada dentro de "Vehículo", bajo la placa: aparece UNA vez.
    expect(within(rows()).getAllByText('RENAULT STEPWAY')).toHaveLength(1);

    await activarColumnas('Marca / modelo');

    // Con la columna de desglose activa sigue apareciendo UNA sola vez, ya en su propia celda.
    expect(within(rows()).getAllByText('RENAULT STEPWAY')).toHaveLength(1);
  });

  it('proyecta gestor, fuente y fecha de actualización cuando el usuario las activa', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        companiaNombre: 'Empresa Gestora SAS',
        gestorNombre: 'Ana Gestora',
        fuente: 'integracion',
        // Media mañana UTC: el día calendario en Bogotá (UTC-5) es el mismo, así que la aserción
        // no depende del desfase de zona que aplica `formatFecha`.
        updatedAt: '2026-07-20T15:00:00Z',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    // Gestor viene en el default (ajuste 2026-11-10); Fuente está fuera por decisión de producto
    // y la fecha de actualización viaja apilada dentro del radicado.
    await activarColumnas('Fuente', 'Fecha de actualización');

    const rows = screen.getByRole('table', { name: 'Trámites en curso' });
    expect(within(rows).getByText('Empresa Gestora SAS')).toBeInTheDocument();
    expect(within(rows).getByText('Ana Gestora')).toBeInTheDocument();
    expect(within(rows).getByText('Integración')).toBeInTheDocument();
    expect(within(rows).getByText('20/07/2026 10:00')).toBeInTheDocument();
  });

  // La acreditación de cada parte vive DENTRO de la celda de esa parte: quién firmó lo dice la
  // columna en la que está, no un rótulo repetido dentro de la celda.
  it('en traspaso cada actor muestra su propia acreditación en su columna', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        modalidad: 'TRASPASO',
        firmaVendedorEstado: 'firmado',
        firmaCompradorEstado: 'rechazado',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    // Sin encender nada: las dos columnas de actor vienen en el default y cada una trae su firma.
    const tabla = screen.getByRole('table', { name: 'Trámites en curso' });
    const fila = within(tabla).getAllByRole('row')[1];
    expect(within(fila).getByText('Firmado')).toBeInTheDocument();
    expect(within(fila).getByText('Rechazado')).toBeInTheDocument();
    // Y cada una está en la celda de SU parte: la acción de trazabilidad lo nombra.
    expect(
      within(fila).getByRole('button', { name: 'Ver tracking de identidad de Vendedor' }),
    ).toBeInTheDocument();
    expect(
      within(fila).getByRole('button', { name: 'Ver tracking de identidad de Comprador' }),
    ).toBeInTheDocument();
    // Una sola vez por parte: el valor no se repite en otra columna.
    expect(within(fila).getAllByText('Firmado')).toHaveLength(1);
  });

  // La columna del vendedor se ata a la pestaña, no a la preferencia: en matrícula inicial no
  // existe vendedor, pero en "Todos" la lista mezcla ambas modalidades y el dato sí aplica.
  it('la columna Vendedor sigue a la pestaña sin alterar la preferencia guardada', async () => {
    // Una instancia de cada modalidad: si no, al cambiar de pestaña el listado queda vacío y no
    // hay cabecera que comprobar (el caso se estaría midiendo contra el estado "Sin resultados").
    const [uno, dos] = makeInstances(2);
    mocks.listInstances.mockResolvedValue([
      { ...uno, modalidad: 'MATRICULAS' },
      { ...dos, modalidad: 'TRASPASO' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    const header = () =>
      within(screen.getByRole('table', { name: 'Trámites en curso' })).getAllByRole('row')[0];
    // Pestaña "Todos": presente.
    expect(within(header()).getByText('Vendedor')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('tab', { name: 'Matrículas' }));
    expect(within(header()).queryByText('Vendedor')).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('tab', { name: 'Traspaso' }));
    expect(within(header()).getByText('Vendedor')).toBeInTheDocument();

    // Y al volver a "Todos" reaparece: nunca se tocó la preferencia, solo se derivó la vista.
    await userEvent.click(screen.getByRole('tab', { name: 'Todos' }));
    expect(within(header()).getByText('Vendedor')).toBeInTheDocument();
  });

  it('en matrícula inicial solo aparece la línea del comprador (no hay vendedor)', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        modalidad: 'MATRICULAS',
        vendedorNombre: null,
        firmaVendedorEstado: null,
        firmaCompradorEstado: null,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    const tabla = screen.getByRole('table', { name: 'Trámites en curso' });
    const fila = within(tabla).getAllByRole('row')[1];
    // El vendedor NO EXISTE en matrícula inicial: su celda no ofrece acreditación (un "Sin
    // registrar" ahí se leería como una firma pendiente que nadie va a dar).
    expect(
      within(fila).queryByRole('button', { name: 'Ver tracking de identidad de Vendedor' }),
    ).toBeNull();
    // El comprador sí existe: sin acreditación registrada se dice, no se deja un guion mudo.
    expect(within(fila).getByText('Sin registrar')).toBeInTheDocument();
    expect(
      within(fila).getByRole('button', { name: 'Ver tracking de identidad de Comprador' }),
    ).toBeInTheDocument();
  });

  it('un actor todavía sin capturar no muestra acreditación (ni "Sin registrar")', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        modalidad: 'TRASPASO',
        vendedorNombre: null,
        compradorNombre: null,
        firmaVendedorEstado: null,
        firmaCompradorEstado: null,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    const tabla = screen.getByRole('table', { name: 'Trámites en curso' });
    const fila = within(tabla).getAllByRole('row')[1];
    // Borrador sin actores capturados: las dos celdas muestran el guion y nada más. "Sin
    // registrar" bajo un guion se leería como una firma pendiente de alguien que no existe aún.
    expect(within(fila).queryByText('Sin registrar')).toBeNull();
    expect(
      within(fila).queryAllByRole('button', { name: /Ver tracking de identidad/ }),
    ).toHaveLength(0);
  });
});

// HU #11054 — documentos del expediente desde el listado; HU #11055 — consolidado en la fila.
// Ajuste 2026-11-10 (D2=a) — Gestor visible por defecto para todos, y re-mostrada UNA vez a quien
// ya tenía preferencia guardada sin ella. Después, si la oculta, se respeta.
describe('TramitesTable — Gestor visible por defecto (ajuste 2026-11-10)', () => {
  const cabecera = () =>
    within(screen.getByRole('table', { name: 'Trámites en curso' })).getAllByRole('row')[0];
  // `clearAllMocks` no borra la implementación: sin esto la preferencia sembrada aquí se filtraría a
  // los describes siguientes (p. ej. ocultaría «Marcas»).
  afterEach(() => {
    vi.mocked(uiPreferencesClient.get).mockResolvedValue({ scope: 'tramites.columns', value: {} });
  });

  it('re-muestra Gestor a una preferencia guardada que no la traía (sin marca reshown)', async () => {
    vi.mocked(uiPreferencesClient.get).mockResolvedValue({
      scope: 'tramites.columns',
      value: {
        visible: ['radicado', 'placa', 'propietario', 'comprador', 'tramite', 'secretaria'],
        known: TRAMITES_COLUMN_KEYS.filter((k) => k !== 'cliente'),
      },
    });
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    await waitFor(() => expect(within(cabecera()).getByText('Gestor')).toBeInTheDocument());
  });

  it('respeta que la ocultó después de re-mostrarla (marca reshown presente)', async () => {
    vi.mocked(uiPreferencesClient.get).mockResolvedValue({
      scope: 'tramites.columns',
      value: {
        visible: ['radicado', 'placa', 'propietario', 'comprador', 'tramite', 'secretaria'],
        known: [...TRAMITES_COLUMN_KEYS],
        reshown: ['gestor'],
      },
    });
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    // La preferencia guardada no trae «Marcas» (y `known` la conoce): cuando desaparece de la
    // cabecera es que la preferencia ya se aplicó.
    await waitFor(() => expect(within(cabecera()).queryByText('Marcas')).not.toBeInTheDocument());
    expect(within(cabecera()).queryByText('Gestor')).not.toBeInTheDocument();
  });
});

// Ajuste 2026-11-10 — copiar datos sin abrir el asistente/detalle: la fila deja de ser clicable y
// solo el radicado (un <button>) abre el trámite, con ratón o teclado.
describe('TramitesTable — solo el radicado abre el trámite (ajuste 2026-11-10)', () => {
  it('clic en una celda que no es el radicado NO abre el trámite', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await userEvent.click(await screen.findByText('Comprador 0001'));
    await userEvent.click(screen.getByText('P0001'));
    expect(routerPush).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('la fila no lleva cursor de enlace ni bloquea la selección de texto', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    const fila = (await screen.findByText('P0001')).closest('tr') as HTMLElement;
    expect(fila.className).not.toMatch(/cursor-pointer/);
    expect(fila.className).not.toMatch(/select-none/);
  });

  it('clic en el radicado abre el trámite', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    await userEvent.click(screen.getByRole('button', { name: 'Abrir trámite TR-0001' }));
    expect(routerPush).toHaveBeenCalledWith('/tramites/inst-0001');
  });

  it('Enter y Espacio sobre el radicado abren el trámite', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    screen.getByRole('button', { name: 'Abrir trámite TR-0001' }).focus();
    await userEvent.keyboard('{Enter}');
    await userEvent.keyboard(' ');
    expect(routerPush).toHaveBeenCalledTimes(2);
  });
});

describe('TramitesTable — documentos y consolidado desde el listado', () => {
  it('abre el panel de documentos sin navegar al wizard', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    mocks.getAttachments.mockResolvedValue([
      {
        id: 'att-1',
        tipo: 'fur',
        filename: 'fur.pdf',
        mimetype: 'application/pdf',
        sizeBytes: 1024,
        sha256: 'abc',
        source: 'system',
        uploadedAt: '2026-07-01T00:00:00Z',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await abrirAcciones();
    await userEvent.click(screen.getByRole('menuitem', { name: 'Ver documentos' }));

    expect(await screen.findByText('Documentos · TR-0001')).toBeInTheDocument();
    expect(await screen.findByText('FUR')).toBeInTheDocument();
    expect(mocks.getAttachments).toHaveBeenCalledWith('inst-0001', undefined);
    // La acción vive dentro de una fila clickable: no debe abrir el trámite.
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('informa cuando el trámite no tiene documentos', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await abrirAcciones();
    await userEvent.click(screen.getByRole('menuitem', { name: 'Ver documentos' }));

    expect(
      await screen.findByText(/aún no tiene documentos en el expediente/),
    ).toBeInTheDocument();
  });

  it('sin consolidado generado la fila NO ofrece la acción', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await abrirAcciones();
    // El item no existe en el menu: la accion se OMITE, no se muestra deshabilitada.
    expect(screen.queryByRole('menuitem', { name: /consolidado/i })).toBeNull();
    expect(screen.getByRole('menuitem', { name: 'Ver documentos' })).toBeInTheDocument();
  });

  it('con el consolidado generado lo abre en el visor sin navegar', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, consolidadoAttachmentId: 'att-consolidado' },
    ]);
    mocks.fetchAttachmentPreviewUrl.mockResolvedValue({
      url: 'https://s3.local/consolidado.pdf',
      expiresAt: '2026-07-29T00:10:00Z',
    });
    // HU #12786 — la entrega devuelve el adjunto vigente (aquí el mismo id: `modo: "vigente"`).
    mocks.entregarConsolidado.mockResolvedValue({
      document: {
        attachmentId: 'att-consolidado',
        tipo: 'consolidado',
        filename: 'expediente-consolidado-TR-0001.pdf',
        sha256: 'x',
      },
      regenerado: false,
      definitivoPorEstadoFinal: false,
      modo: 'vigente',
    });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await abrirAcciones();
    await userEvent.click(screen.getByRole('menuitem', { name: 'Ver consolidado' }));

    expect(await screen.findByRole('dialog', { name: 'Consolidado' })).toBeInTheDocument();
    // HU #12786 — se pide a la ruta de entrega y se abre el adjunto que ella devuelve; no se
    // consultan los adjuntos del trámite.
    expect(mocks.entregarConsolidado).toHaveBeenCalledWith('inst-0001', {}, undefined);
    await waitFor(() =>
      expect(mocks.fetchAttachmentPreviewUrl).toHaveBeenCalledWith(
        'inst-0001',
        'att-consolidado',
        undefined,
      ),
    );
    expect(mocks.getAttachments).not.toHaveBeenCalled();
    expect(routerPush).not.toHaveBeenCalled();
  });
});

// Frente C, etapa 1 — armazón del modal de detalle (Tramites.tsx:222 de la propuesta): borrador
// sigue navegando al asistente; radicado (estado ≠ 'borrador') abre el modal de detalle, sin
// navegar. Cubre el cableado (fila / botón del radicado / acción "Ver") y el contenido del modal
// (trazabilidad + archivos finales) con los 4 estados de carga.
describe('TramitesTable — Frente C etapa 1: modal de detalle del trámite radicado', () => {
  const [base] = makeInstances(1);

  it('un trámite radicado abre el modal de detalle al hacer clic en el radicado, sin navegar', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-1', referenceNumber: 'TR-RAD1', placa: 'RAD001', estado: 'entregado' },
    ]);
    mocks.getInstance.mockResolvedValue({ id: 'rad-1', statusHistory: [] });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD1' }));

    expect(await screen.findByRole('dialog', { name: /Detalle de traspaso/ })).toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  // La secuencia de pasos y sus nombres los fija la norma FLIT (prototype_rules, «Reglas de
  // wizards y trámites»): trámite general con CINCO pasos y matrícula inicial con CUATRO, porque
  // no tiene datos comerciales. «Prohibido reordenar o renombrar pasos sin HU que lo respalde»,
  // así que esto se blinda en un test en vez de confiarlo a la revisión.
  it('los pasos del detalle son los de la norma: cinco en traspaso, cuatro en matrícula inicial', async () => {
    mocks.getInstance.mockResolvedValue({ id: 'rad-p', statusHistory: [] });
    mocks.getAttachments.mockResolvedValue([]);

    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-p', referenceNumber: 'TR-P', placa: 'PASO01', estado: 'entregado' },
    ]);
    const { unmount } = render(<ToastProvider><TramitesTable /></ToastProvider>);
    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-P' }));
    // Se comparan los NOMBRES ACCESIBLES: ordinal + rótulo (el estado visual lo lleva el círculo).
    const tabsTraspaso = within(
      await screen.findByRole('tablist', { name: 'Pasos del trámite' }),
    ).getAllByRole('tab');
    expect(tabsTraspaso.map((t) => t.getAttribute('aria-label'))).toEqual([
      'Paso 1: Trámite y vehículo',
      'Paso 2: Actores y validación',
      'Paso 3: Documentos',
      'Paso 4: Datos comerciales',
      'Paso 5: FUR y expediente',
    ]);
    unmount();

    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'rad-m',
        referenceNumber: 'MI-P',
        placa: 'PASO02',
        estado: 'entregado',
        modalidad: 'MATRICULAS',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite MI-P' }));
    const tabsMatricula = within(
      await screen.findByRole('tablist', { name: 'Pasos del trámite' }),
    ).getAllByRole('tab');
    expect(tabsMatricula.map((t) => t.getAttribute('aria-label'))).toEqual([
      'Paso 1: Consulta VIN y placa',
      'Paso 2: Comprador y rep. legal',
      'Paso 3: Documentos',
      'Paso 4: FUR y expediente',
    ]);
  });

  it('el botón del radicado de un trámite radicado abre el modal sin navegar', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-2', referenceNumber: 'TR-RAD2', placa: 'RAD002', estado: 'aprobado' },
    ]);
    mocks.getInstance.mockResolvedValue({ id: 'rad-2', statusHistory: [] });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD2' }));

    expect(await screen.findByRole('dialog', { name: /Detalle de traspaso/ })).toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('la acción "Ver" del menú de un trámite radicado abre el modal sin navegar', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-3', referenceNumber: 'TR-RAD3', placa: 'RAD003', estado: 'preparado' },
    ]);
    mocks.getInstance.mockResolvedValue({ id: 'rad-3', statusHistory: [] });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('RAD003');
    await abrirAcciones('TR-RAD3');
    await userEvent.click(screen.getByRole('menuitem', { name: /^Ver$/ }));

    expect(await screen.findByRole('dialog', { name: /Detalle de traspaso/ })).toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('un trámite en borrador sigue navegando al asistente en vez de abrir el modal', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'brw-1', referenceNumber: 'TR-BRW1', placa: 'BRW001', estado: 'borrador' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-BRW1' }));

    expect(routerPush).toHaveBeenCalledWith('/tramites/brw-1');
    expect(screen.queryByRole('dialog', { name: /Detalle de/ })).toBeNull();
    expect(mocks.getInstance).not.toHaveBeenCalled();
  });

  it('la trazabilidad pinta los hitos del statusHistory devuelto por getInstance', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-4', referenceNumber: 'TR-RAD4', placa: 'RAD004', estado: 'entregado' },
    ]);
    mocks.getInstance.mockResolvedValue({
      id: 'rad-4',
      statusHistory: [
        { fromStatus: null, toStatus: 'borrador', changedAt: '2026-07-01T09:00:00Z', reason: null },
        { fromStatus: 'borrador', toStatus: 'preparado', changedAt: '2026-07-02T09:00:00Z', reason: null },
      ],
    });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD4' }));
    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(within(dialog).getByText('Borrador')).toBeInTheDocument();
    expect(within(dialog).getByText(/Preparado desde Borrador/)).toBeInTheDocument();
  });

  it('HU #12726 (C.2) — el chip de Estado abre el detalle en la línea de tiempo', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-tl', referenceNumber: 'TR-TL', placa: 'RADTL1', estado: 'entregado' },
    ]);
    mocks.getInstance.mockResolvedValue({
      id: 'rad-tl',
      status: 'entregado',
      statusHistory: [
        { fromStatus: null, toStatus: 'borrador', changedAt: '2026-07-01T09:00:00Z', reason: null },
        { fromStatus: 'borrador', toStatus: 'entregado', changedAt: '2026-07-03T09:00:00Z', reason: null },
      ],
    });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(
      await screen.findByRole('button', { name: /Ver línea de tiempo de TR-TL/i }),
    );

    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(dialog).toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: /Trámite TR-TL/i })).toBeNull();
    expect(routerPush).not.toHaveBeenCalled();
    expect(await within(dialog).findByText('Línea de tiempo del trámite')).toBeInTheDocument();
    expect(within(dialog).getByText(/Entregado desde Borrador/)).toBeInTheDocument();
  });

  // Uso de ejemplo: clic en radicado (no en chip) → panel por defecto, sin TimelineTrackPanel (AC2).
  it('HU #12726 (AC2) — clic fuera del chip abre el detalle en panel por defecto', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-def', referenceNumber: 'TR-DEF', placa: 'RADDEF', estado: 'entregado' },
    ]);
    mocks.getInstance.mockResolvedValue({
      id: 'rad-def',
      status: 'entregado',
      statusHistory: [
        { fromStatus: null, toStatus: 'borrador', changedAt: '2026-07-01T09:00:00Z', reason: null },
        { fromStatus: 'borrador', toStatus: 'entregado', changedAt: '2026-07-03T09:00:00Z', reason: null },
      ],
    });
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByText('TR-DEF'));
    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(within(dialog).queryByText('Línea de tiempo del trámite')).not.toBeInTheDocument();
    expect(within(dialog).getByLabelText('Datos del vehículo')).toBeInTheDocument();
  });

  it('la línea Firmas abre el modal de tracking de identidad de esa parte sin navegar', async () => {
    mocks.listInstances.mockResolvedValue([
      {
        ...base,
        id: 'rad-id',
        referenceNumber: 'TR-ID',
        placa: 'RADID1',
        estado: 'entregado',
        firmaCompradorEstado: 'firmado',
      },
    ]);
    mocks.listBiometricExpediente.mockResolvedValue({
      validations: [],
      firmaBaulPartes: ['comprador'],
    });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('RADID1');
    await userEvent.click(
      await screen.findByRole('button', { name: /Ver tracking de identidad de Comprador/i }),
    );

    expect(
      await screen.findByRole('dialog', { name: /Validación de identidad · Comprador/i }),
    ).toBeInTheDocument();
    expect(routerPush).not.toHaveBeenCalled();
  });

  it('los archivos finales del sistema muestran su SHA-256 completo (y excluyen los de otro origen)', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-5', referenceNumber: 'TR-RAD5', placa: 'RAD005', estado: 'entregado' },
    ]);
    mocks.getInstance.mockResolvedValue({ id: 'rad-5', statusHistory: [] });
    mocks.getAttachments.mockResolvedValue([
      {
        id: 'att-sys',
        tipo: 'fur',
        filename: 'fur-generado.pdf',
        mimetype: 'application/pdf',
        sizeBytes: 2048,
        sha256: 'a91f2c7d4e88b013aabbccddeeff00112233445566778899aabbccddeeff00',
        source: 'system',
        uploadedAt: '2026-07-05T00:00:00Z',
      },
      {
        id: 'att-user',
        tipo: 'cedula',
        filename: 'cedula.pdf',
        mimetype: 'application/pdf',
        sizeBytes: 1024,
        sha256: 'zzzz',
        source: 'user',
        uploadedAt: '2026-07-04T00:00:00Z',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD5' }));
    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(await within(dialog).findByText('fur-generado.pdf')).toBeInTheDocument();
    expect(
      within(dialog).getByText(
        /SHA-256 · a91f2c7d4e88b013aabbccddeeff00112233445566778899aabbccddeeff00/,
      ),
    ).toBeInTheDocument();
    expect(within(dialog).queryByText('cedula.pdf')).toBeNull();
    expect(
      within(dialog).getByRole('button', { name: 'Descargar fur-generado.pdf' }),
    ).toBeInTheDocument();
  });

  it('estado de carga: muestra el skeleton de trazabilidad mientras getInstance está pendiente', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-6', referenceNumber: 'TR-RAD6', placa: 'RAD006', estado: 'entregado' },
    ]);
    let resolveGetInstance: (value: unknown) => void = () => {};
    mocks.getInstance.mockReturnValue(
      new Promise((resolve) => {
        resolveGetInstance = resolve;
      }),
    );
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD6' }));
    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(within(dialog).getByRole('status', { name: 'Cargando historial' })).toBeInTheDocument();

    resolveGetInstance({ id: 'rad-6', statusHistory: [] });
    await vi.waitFor(() => {
      expect(within(dialog).queryByRole('status', { name: 'Cargando historial' })).toBeNull();
    });
  });

  it('estado de error: muestra el mensaje con botón Reintentar y vuelve a llamar a getInstance', async () => {
    mocks.listInstances.mockResolvedValue([
      { ...base, id: 'rad-7', referenceNumber: 'TR-RAD7', placa: 'RAD007', estado: 'entregado' },
    ]);
    mocks.getInstance.mockRejectedValueOnce(new Error('Fallo de red'));
    mocks.getAttachments.mockResolvedValue([]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Abrir trámite TR-RAD7' }));
    const dialog = await screen.findByRole('dialog', { name: /Detalle de traspaso/ });
    expect(await within(dialog).findByText('Fallo de red')).toBeInTheDocument();

    mocks.getInstance.mockResolvedValueOnce({ id: 'rad-7', statusHistory: [] });
    // El historial de auditoría tiene reintento propio (no el genérico «Reintentar»).
    await userEvent.click(
      within(dialog).getByRole('button', { name: 'Reintentar el historial de auditoría' }),
    );

    await vi.waitFor(() => {
      expect(within(dialog).queryByText('Fallo de red')).toBeNull();
    });
    expect(mocks.getInstance).toHaveBeenCalledTimes(2);
  });
});

describe('TramitesTable — pausa ICT (pauseDraftProcess / starts_procedure_in_paused)', () => {
  it('muestra el badge "Pausado" con la observación en el label cuando isPaused', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, isPaused: true, pausedObservation: 'En espera de liquidación' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    const badge = screen.getByLabelText('Trámite pausado: En espera de liquidación');
    expect(badge).toBeInTheDocument();
    expect(badge).toHaveTextContent('Pausado');
  });

  it('no muestra el badge "Pausado" cuando el trámite no está pausado (default)', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1)); // isPaused undefined ⇒ sin badge
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.queryByText('Pausado')).toBeNull();
  });

  // Pedido del usuario (2026-09-16): "Pausado", el sub-estado de revocatoria y la nota de placa
  // podían aparecer los tres a la vez bajo el chip de Estado sin jerarquía entre ellos. Ahora se
  // muestra UNO SOLO: revocatoria > pausado > placa asignada.
  it('con revocatoria Y pausado a la vez, solo se ve el sub-estado de revocatoria', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        estado: 'aprobado',
        isPaused: true,
        pausedObservation: 'En espera de liquidación',
        revocationRequestStatus: 'rechazada',
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.getByText('Revocatoria rechazada')).toBeInTheDocument();
    expect(screen.queryByText('Pausado')).not.toBeInTheDocument();
  });

  it('con pausado Y asignado (sin revocatoria), solo se ve "Pausado"', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      {
        ...item,
        estado: 'asignado',
        isPaused: true,
      },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.getByText('Pausado')).toBeInTheDocument();
    expect(screen.queryByText('Placa asignada por el OT')).not.toBeInTheDocument();
  });

  it('sin revocatoria ni pausa, el estado asignado lo dice el chip principal (ADR-0059)', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([{ ...item, estado: 'asignado' }]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const row = (await screen.findByText('P0001')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Asignado')).toBeInTheDocument();
    expect(within(row).queryByText('Placa asignada por el OT')).not.toBeInTheDocument();
  });

  // HU #14668 (AC1) — el menú NO toglea al instante; abre un modal con textarea de observación.
  it('en un borrador ICT el menú de acciones ofrece "Pausar" y al elegirlo abre el modal de observación; confirmar llama a pauseInstance (optimista → "Reanudar")', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'ict1', referenceNumber: 'TR-ICT', placa: 'ICT001', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    mocks.pauseInstance.mockResolvedValue({ id: 'ict1', isPaused: true, pausedObservation: null });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-ICT' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Pausar' }));

    // HU #14668 (AC1) — modal abierto; no debe llamar pauseInstance todavía.
    const dialog = await screen.findByRole('dialog', { name: /Pausar trámite/i });
    expect(mocks.pauseInstance).not.toHaveBeenCalled();

    // Confirmar sin observación → observation = null.
    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmar' }));

    expect(mocks.pauseInstance).toHaveBeenCalledWith('ict1', true, null, undefined);
    // Optimista: reabrir el menú ahora ofrece "Reanudar".
    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-ICT' }));
    expect(await screen.findByRole('menuitem', { name: 'Reanudar' })).toBeInTheDocument();
  });

  it('un trámite de plataforma (sin origin ict) no ofrece "Pausar" en el menú ni checkbox de selección', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([{ ...item, referenceNumber: 'TR-PLT', placa: 'PLT001', estado: 'borrador' }]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('PLT001');
    expect(screen.queryByRole('checkbox')).toBeNull();
    await userEvent.click(screen.getByRole('button', { name: 'Acciones del trámite TR-PLT' }));
    expect(screen.queryByRole('menuitem', { name: 'Pausar' })).toBeNull();
  });

  it('al continuar un trámite PAUSADO abre un modal FLIT (no confirm nativo): cancelar no navega, confirmar sí', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'pz', referenceNumber: 'TR-PZ', placa: 'PZ0001', origin: 'ict', estado: 'borrador', isPaused: true },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-PZ' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Continuar' }));

    // Modal de diseño FLIT (role=dialog), no window.confirm.
    const dialog = await screen.findByRole('dialog', { name: /Trámite pausado/i });
    expect(routerPush).not.toHaveBeenCalled();

    // Cancelar cierra sin navegar.
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));
    expect(routerPush).not.toHaveBeenCalled();

    // Reabrir menú → Continuar → confirmar navega.
    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-PZ' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Continuar' }));
    const dialog2 = await screen.findByRole('dialog', { name: /Trámite pausado/i });
    await userEvent.click(within(dialog2).getByRole('button', { name: /Continuar de todos modos/ }));
    expect(routerPush).toHaveBeenCalled();
  });
});

// ── HU #14668 — Pausa con observación (AC1 individual, AC2 masivo) ────────────────────────────

describe('HU #14668 — AC1: modal Pausar trámite con observación', () => {
  it('Cancelar en el modal de pausa NO llama a pauseInstance', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'ac1a', referenceNumber: 'TR-AC1A', placa: 'AC1001', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-AC1A' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Pausar' }));

    const dialog = await screen.findByRole('dialog', { name: /Pausar trámite/i });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancelar' }));

    expect(mocks.pauseInstance).not.toHaveBeenCalled();
    expect(screen.queryByRole('dialog', { name: /Pausar trámite/i })).toBeNull();
  });

  it('confirmar con observación llama a pauseInstance con la observación escrita', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'ac1b', referenceNumber: 'TR-AC1B', placa: 'AC1002', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    mocks.pauseInstance.mockResolvedValue({ id: 'ac1b', isPaused: true, pausedObservation: 'En espera de doc.' });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-AC1B' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Pausar' }));

    const dialog = await screen.findByRole('dialog', { name: /Pausar trámite/i });
    const textarea = within(dialog).getByRole('textbox');
    await userEvent.clear(textarea);
    await userEvent.type(textarea, 'En espera de doc.');

    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmar' }));

    expect(mocks.pauseInstance).toHaveBeenCalledWith('ac1b', true, 'En espera de doc.', undefined);
  });

  it('el modal de Reanudar muestra la observación existente como contexto y no muestra textarea editable', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'ac1c', referenceNumber: 'TR-AC1C', placa: 'AC1003', origin: 'ict', estado: 'borrador', isPaused: true, pausedObservation: 'Esperando pago' },
    ]);
    mocks.pauseInstance.mockResolvedValue({ id: 'ac1c', isPaused: false, pausedObservation: null });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-AC1C' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Reanudar' }));

    const dialog = await screen.findByRole('dialog', { name: /Reanudar trámite/i });
    // Observación actual visible como contexto.
    expect(within(dialog).getByText('Esperando pago')).toBeInTheDocument();
    // No hay textarea editable en el modal de Reanudar.
    expect(within(dialog).queryByRole('textbox')).toBeNull();

    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmar' }));
    expect(mocks.pauseInstance).toHaveBeenCalledWith('ac1c', false, null, undefined);
  });

  it('el modal de Pausar está prellenado con la observación existente cuando ya había una', async () => {
    const [item] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...item, id: 'ac1d', referenceNumber: 'TR-AC1D', placa: 'AC1004', origin: 'ict', estado: 'borrador', isPaused: false, pausedObservation: 'Observación previa' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(await screen.findByRole('button', { name: 'Acciones del trámite TR-AC1D' }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Pausar' }));

    const dialog = await screen.findByRole('dialog', { name: /Pausar trámite/i });
    const textarea = within(dialog).getByRole('textbox');
    expect(textarea).toHaveValue('Observación previa');
  });
});

describe('HU #14668 — AC2: modal de pausa masiva con modo de observación', () => {
  it('Cancelar en el modal de pausa masiva NO llama a pauseInstancesMassive', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'ac2a', placa: 'AC2001', origin: 'ict', estado: 'borrador' },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AC2001');
    await userEvent.click(screen.getAllByRole('checkbox')[0]);
    await userEvent.click(screen.getByRole('button', { name: 'Pausar' }));

    const bulkDialog = await screen.findByRole('dialog', { name: /Pausar trámites/i });
    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Cancelar' }));

    expect(mocks.pauseInstancesMassive).not.toHaveBeenCalled();
  });

  it('modo "Una observación para todos" muestra textarea global y la envía', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'ac2b1', placa: 'AC2B01', origin: 'ict', estado: 'borrador' },
      { ...b, id: 'ac2b2', placa: 'AC2B02', origin: 'ict', estado: 'borrador' },
    ]);
    mocks.pauseInstancesMassive.mockResolvedValue({ total: 2, processed: 2, detail: [] });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AC2B01');
    for (const chk of screen.getAllByRole('checkbox')) await userEvent.click(chk);
    await userEvent.click(screen.getByRole('button', { name: 'Pausar' }));

    const bulkDialog = await screen.findByRole('dialog', { name: /Pausar trámites/i });
    // Elegir modo "Una observación para todos"
    await userEvent.click(within(bulkDialog).getByRole('radio', { name: 'Una observación para todos' }));

    const globalTextarea = within(bulkDialog).getByPlaceholderText(/Escribe la observación/i);
    await userEvent.type(globalTextarea, 'Pausa temporal');

    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Confirmar' }));
    expect(mocks.pauseInstancesMassive).toHaveBeenCalledWith(
      expect.arrayContaining(['ac2b1', 'ac2b2']),
      true,
      'Pausa temporal',
      undefined,
    );
  });

  it('modo "Editar por trámite" muestra textareas por ítem y llama pauseInstance individualmente', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'ac2d1', referenceNumber: 'TR-PI-1', placa: 'AC2D01', origin: 'ict', estado: 'borrador' },
      { ...b, id: 'ac2d2', referenceNumber: 'TR-PI-2', placa: 'AC2D02', origin: 'ict', estado: 'borrador' },
    ]);
    mocks.pauseInstance.mockResolvedValue({ isPaused: true, pausedObservation: null });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AC2D01');
    for (const chk of screen.getAllByRole('checkbox')) await userEvent.click(chk);
    await userEvent.click(screen.getByRole('button', { name: 'Pausar' }));

    const bulkDialog = await screen.findByRole('dialog', { name: /Pausar trámites/i });
    await userEvent.click(within(bulkDialog).getByRole('radio', { name: 'Editar por trámite' }));

    // Debe haber un textarea por cada trámite de la lista.
    const textareas = within(bulkDialog).getAllByRole('textbox');
    expect(textareas).toHaveLength(2);

    // Escribir observaciones individuales.
    await userEvent.type(textareas[0], 'Obs TR-PI-1');
    await userEvent.type(textareas[1], 'Obs TR-PI-2');

    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Confirmar' }));

    // Fallback por ítem (backend no soporta items[] aún).
    expect(mocks.pauseInstance).toHaveBeenCalledTimes(2);
    expect(mocks.pauseInstance).toHaveBeenCalledWith('ac2d1', true, 'Obs TR-PI-1', undefined);
    expect(mocks.pauseInstance).toHaveBeenCalledWith('ac2d2', true, 'Obs TR-PI-2', undefined);
  });

  it('modo "Dejar observaciones tal cual" (default) envía observation null a pauseInstancesMassive', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'ac2c', placa: 'AC2C01', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    mocks.pauseInstancesMassive.mockResolvedValue({ total: 1, processed: 1, detail: [] });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('AC2C01');
    await userEvent.click(screen.getAllByRole('checkbox')[0]);
    await userEvent.click(screen.getByRole('button', { name: 'Pausar' }));

    const bulkDialog = await screen.findByRole('dialog', { name: /Pausar trámites/i });
    // El radio "Dejar observaciones tal cual" debe ser el seleccionado por defecto.
    expect(within(bulkDialog).getByRole('radio', { name: 'Dejar observaciones tal cual' })).toBeChecked();

    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Confirmar' }));
    expect(mocks.pauseInstancesMassive).toHaveBeenCalledWith(['ac2c'], true, null, undefined);
  });
});

// El trámite puede avanzar a Terminado CON salvedades (compañía que permite continuar sin SOAT
// vigente). Enviarlo al OT en silencio en ese caso es el bug que esta suite cubre.
describe('TramitesTable — «Enviar al OT» desde asignado (ADR-0059, HU #12601)', () => {
  const asignado = () => {
    const [item] = makeInstances(1);
    return { ...item, id: 'proc1', referenceNumber: 'TR-PROC', placa: 'PRC001', estado: 'asignado' } satisfies InstanceSummary;
  };

  it('AC1 — en asignado el menú destaca «Enviar al OT»; en otros estados no existe', async () => {
    const [otro] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      asignado(),
      { ...otro, id: 'pre1', referenceNumber: 'TR-PRE', estado: 'preasignacion' } satisfies InstanceSummary,
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await userEvent.click(
      await screen.findByRole('button', {
        name: /Acciones del trámite TR-PROC.*Pendiente por enviar al OT/,
      }),
    );
    const enviar = await screen.findByRole('menuitem', { name: 'Enviar al OT' });
    expect(enviar).toHaveClass('bg-[var(--badge-warning-bg)]');
    await userEvent.keyboard('{Escape}');

    await userEvent.click(await screen.findByRole('button', { name: /Acciones del trámite TR-PRE/ }));
    expect(screen.queryByRole('menuitem', { name: 'Enviar al OT' })).toBeNull();
  });

  async function enviarAlOt(trasEnviar: InstanceSummary[] = [asignado()]) {
    // La primera carga trae la fila en asignado; tras enviar, la tabla recarga (contadores y
    // filtro activo) y el backend devuelve lo que `trasEnviar` diga.
    mocks.listInstances.mockResolvedValueOnce([asignado()]).mockResolvedValue(trasEnviar);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    // Con la fila pendiente por enviar, ActionsMenu añade el hint al nombre accesible.
    await userEvent.click(
      await screen.findByRole('button', { name: /Acciones del trámite TR-PROC/ }),
    );
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Enviar al OT' }));
    await userEvent.click(screen.getByRole('button', { name: 'Enviar al OT' }));
  }

  it('AC1 — el modal es el mismo de checks SOAT/impuesto y al confirmar el trámite pasa a Entregado', async () => {
    mocks.enviarAlOt.mockResolvedValue({ instance: null, warningCode: null, warningMessage: null });

    await enviarAlOt([{ ...asignado(), estado: 'entregado' }]);

    expect(mocks.enviarAlOt).toHaveBeenCalledWith(
      'proc1',
      { soatPagado: false, impuestoDepartamentalPagado: false },
      undefined,
    );
    expect(screen.queryByRole('dialog', { name: 'Enviar al organismo de tránsito' })).toBeNull();
    // La fila dice Entregado (el otro «Entregado» es la tarjeta de la tira KPI).
    const fila = screen.getByText('TR-PROC').closest('tr');
    expect(fila).not.toBeNull();
    expect(await within(fila!).findByText('Entregado')).toBeInTheDocument();
  });

  it('HU #13266 AC2 — impuesto marcado por FLITO: check marcado, deshabilitado, «Pagado (comprobante cargado)» y se envía en true', async () => {
    mocks.getInstance.mockResolvedValue({
      fieldValues: [
        {
          formFieldId: '',
          fieldKey: 'impuesto_departamental_pagado',
          valueText: 'true',
          valueJson: null,
          source: 'flito',
        },
      ],
    });
    mocks.enviarAlOt.mockResolvedValue({ instance: null, warningCode: null, warningMessage: null });
    mocks.listInstances.mockResolvedValue([asignado()]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await userEvent.click(await screen.findByRole('button', { name: /Acciones del trámite TR-PROC/ }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Enviar al OT' }));

    const dialogo = screen.getByRole('dialog', { name: 'Enviar al organismo de tránsito' });
    const check = await within(dialogo).findByRole('checkbox', { name: /Pagado \(comprobante cargado\)/ });
    expect(check).toBeChecked();
    expect(check).toBeDisabled();
    expect(check).toHaveAccessibleDescription(/El pago quedó registrado/);
    expect(mocks.getInstance).toHaveBeenCalledWith('proc1', undefined);

    await userEvent.click(within(dialogo).getByRole('button', { name: 'Enviar al OT' }));
    expect(mocks.enviarAlOt).toHaveBeenCalledWith(
      'proc1',
      { soatPagado: false, impuestoDepartamentalPagado: true },
      undefined,
    );
  });

  it('AC5 — muestra la advertencia del backend y deja el modal abierto', async () => {
    mocks.enviarAlOt.mockResolvedValue({
      instance: null,
      warningCode: 'soat_no_vigente_advertencia',
      warningMessage: 'El trámite se envió al OT SIN SOAT vigente: el RUNT no lo reporta vigente.',
    });

    await enviarAlOt();

    const dialog = screen.getByRole('dialog', { name: 'Enviar al organismo de tránsito' });
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/SIN SOAT vigente/);
    // La operación fue exitosa: ya no se puede reintentar, solo cerrar.
    expect(within(dialog).queryByRole('button', { name: 'Enviar al OT' })).toBeNull();

    await userEvent.click(within(dialog).getByRole('button', { name: 'Entendido' }));
    expect(screen.queryByRole('dialog', { name: 'Enviar al organismo de tránsito' })).toBeNull();
  });

  it('AC5 — con SOAT no vigente y la compañía sin permiso de continuar, el modal muestra el error y el trámite sigue en Asignado', async () => {
    mocks.enviarAlOt.mockRejectedValue(
      new Error('El RUNT no reporta un SOAT vigente para el vehículo. La compañía tiene desactivada la opción de continuar sin SOAT vigente.'),
    );

    await enviarAlOt();

    const dialog = screen.getByRole('dialog', { name: 'Enviar al organismo de tránsito' });
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/SOAT vigente/);
    // Sigue pudiendo reintentar: el trámite no se movió.
    expect(within(dialog).getByRole('button', { name: 'Enviar al OT' })).toBeInTheDocument();
    expect(screen.getAllByText('Asignado').length).toBeGreaterThan(0);
  });
});

// Bug #13194 — P4 (gate de firma) y P3 (soporte del SOAT en asignado) desde el modal «Enviar al OT».
describe('TramitesTable — «Enviar al OT»: firma pendiente y soporte del SOAT (Bug #13194)', () => {
  const asignado = () => {
    const [item] = makeInstances(1);
    return { ...item, id: 'proc1', referenceNumber: 'TR-PROC', placa: 'PRC001', estado: 'asignado' } satisfies InstanceSummary;
  };

  async function abrirYEnviar() {
    mocks.listInstances.mockResolvedValue([asignado()]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await userEvent.click(await screen.findByRole('button', { name: /Acciones del trámite TR-PROC/ }));
    await userEvent.click(await screen.findByRole('menuitem', { name: 'Enviar al OT' }));
    await userEvent.click(screen.getByRole('button', { name: 'Enviar al OT' }));
    return screen.getByRole('dialog', { name: 'Enviar al organismo de tránsito' });
  }

  it('P4 — 409 firma_pendiente: explica la salida en asignado (módulo Identidad / baúl), no el paso 4', async () => {
    mocks.enviarAlOt.mockRejectedValue(
      Object.assign(new Error('x'), {
        status: 409,
        problem: { title: 'firma_pendiente', status: 409, detail: 'No se permite enviar…' },
      }),
    );
    const dialog = await abrirYEnviar();
    const alerta = await within(dialog).findByRole('alert');
    expect(alerta).toHaveTextContent(/Falta la validación de identidad o firma de una de las partes/);
    expect(alerta).toHaveTextContent(/módulo Identidad/);
    expect(alerta).not.toHaveTextContent(/paso 4/);
    expect(within(dialog).getByRole('button', { name: 'Enviar al OT' })).toBeInTheDocument();
  });

  it('P3 — 409 soat_no_vigente abre la carga del PDF; al cargarlo registra la lectura y permite reintentar', async () => {
    mocks.enviarAlOt.mockRejectedValueOnce(
      Object.assign(new Error('El RUNT no reporta un SOAT vigente para el vehículo.'), {
        status: 409,
        problem: { title: 'soat_no_vigente', status: 409 },
      }),
    );
    mocks.analyzeDocument.mockResolvedValue({ ok: true, tipo: 'soat', data: { fecha_vencimiento: '2027-05-01' } });
    mocks.uploadAttachment.mockResolvedValue({ id: 'att-1' });
    mocks.persistOcrFields.mockResolvedValue({ persistidos: 1 });
    mocks.validateSoatViaRunt.mockResolvedValue({
      vigente: true,
      soatEstado: 'vigente',
      vencimiento: null,
      aseguradora: null,
      message: 'El RUNT no reporta el SOAT, pero el soporte cargado está vigente: se conserva.',
    });

    const dialog = await abrirYEnviar();
    const disclosure = await within(dialog).findByRole('button', { name: /Cargar PDF del SOAT/ });
    expect(disclosure).toHaveAttribute('aria-expanded', 'true');

    const input = within(dialog).getByLabelText(/PDF del SOAT/);
    await userEvent.upload(input, new File(['%PDF-1.4'], 'soat.pdf', { type: 'application/pdf' }));

    const ok = await within(dialog).findByText(/Ya puedes enviar el trámite al OT/);
    expect(ok.closest('[role="status"]')).not.toBeNull();
    expect(mocks.persistOcrFields).toHaveBeenCalledWith('proc1', 'soat', { fecha_vencimiento: '2027-05-01' }, undefined);
    // El error anterior del SOAT se retira: el siguiente paso es reintentar el envío.
    expect(within(dialog).queryByText(/no reporta un SOAT vigente/)).toBeNull();

    mocks.enviarAlOt.mockResolvedValue({ instance: null, warningCode: null, warningMessage: null });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Enviar al OT' }));
    await waitFor(() => expect(mocks.enviarAlOt).toHaveBeenCalledTimes(2));
  });
});

describe('TramitesTable — pausa masiva ICT (pause-unpause-massive)', () => {
  it('selecciona varios borradores ICT y los pausa en lote', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'm1', placa: 'MAS001', origin: 'ict', estado: 'borrador' },
      { ...b, id: 'm2', placa: 'MAS002', origin: 'ict', estado: 'borrador' },
    ]);
    mocks.pauseInstancesMassive.mockResolvedValue({ total: 2, processed: 2, detail: [] });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('MAS001');
    const checks = screen.getAllByRole('checkbox');
    expect(checks).toHaveLength(2);

    await userEvent.click(checks[0]);
    await userEvent.click(checks[1]);
    // HU #13380 — una sola barra para la selección única (descarga y pausa en lote).
    expect(screen.getByText('2 trámites seleccionados')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Pausar' }));
    // HU #14668 (AC2) — modal de pausa masiva; confirmar con modo 'keep' (default) → observation null.
    const bulkDialog = await screen.findByRole('dialog', { name: /Pausar trámites/i });
    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Confirmar' }));
    expect(mocks.pauseInstancesMassive).toHaveBeenCalledWith(['m1', 'm2'], true, null, undefined);
  });

  // Bug #13109 (punto 3) — la barra ofrece la acción que corresponde al estado de la selección,
  // igual que el menú por fila: nada pausado → Pausar; todo pausado → Reanudar; mezcla → ninguna.
  async function seleccionarTodas(placa: string) {
    await screen.findByText(placa);
    for (const check of screen.getAllByRole('checkbox')) await userEvent.click(check);
    return screen.getByRole('region', { name: 'Acciones sobre los trámites seleccionados' });
  }

  it('Bug #13109 — sin ninguna fila pausada la barra solo ofrece "Pausar"', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'n1', placa: 'NOP001', origin: 'ict', estado: 'borrador', isPaused: false },
      { ...b, id: 'n2', placa: 'NOP002', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const barra = await seleccionarTodas('NOP001');
    expect(within(barra).getByRole('button', { name: 'Pausar' })).toBeInTheDocument();
    expect(within(barra).queryByRole('button', { name: 'Reanudar' })).not.toBeInTheDocument();
  });

  it('Bug #13109 — con todas las filas pausadas la barra solo ofrece "Reanudar" y reanuda en lote', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'p1', placa: 'PAU001', origin: 'ict', estado: 'borrador', isPaused: true },
      { ...b, id: 'p2', placa: 'PAU002', origin: 'ict', estado: 'borrador', isPaused: true },
    ]);
    mocks.pauseInstancesMassive.mockResolvedValue({ total: 2, processed: 2, detail: [] });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const barra = await seleccionarTodas('PAU001');
    expect(within(barra).queryByRole('button', { name: 'Pausar' })).not.toBeInTheDocument();
    await userEvent.click(within(barra).getByRole('button', { name: 'Reanudar' }));
    // HU #14668 (AC2) — modal de reanuda masiva; confirmar.
    const bulkDialog = await screen.findByRole('dialog', { name: /Reanudar trámites/i });
    await userEvent.click(within(bulkDialog).getByRole('button', { name: 'Confirmar' }));
    expect(mocks.pauseInstancesMassive).toHaveBeenCalledWith(['p1', 'p2'], false, null, undefined);
  });

  it('Bug #13109 — con una mezcla de pausadas y no pausadas la barra no ofrece ninguna de las dos', async () => {
    const [b] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([
      { ...b, id: 'x1', placa: 'MIX001', origin: 'ict', estado: 'borrador', isPaused: true },
      { ...b, id: 'x2', placa: 'MIX002', origin: 'ict', estado: 'borrador', isPaused: false },
    ]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const barra = await seleccionarTodas('MIX001');
    expect(within(barra).getByText('2 trámites seleccionados')).toBeInTheDocument();
    expect(within(barra).queryByRole('button', { name: 'Pausar' })).not.toBeInTheDocument();
    expect(within(barra).queryByRole('button', { name: 'Reanudar' })).not.toBeInTheDocument();
    // «Limpiar selección» sigue disponible para salir de la selección.
    expect(within(barra).getByRole('button', { name: 'Limpiar selección' })).toBeInTheDocument();
  });
});

describe('TramitesTable — filtros y ordenamiento server-side', () => {
  // HU #12107 — los filtros del listado usan la gramática de Consultas: dentro del popover
  // "Filtros" vive `QueryFilterBar` (campo → operador → valores → chip). El rótulo del disparador
  // cambia a "Filtros (n)" con condiciones aplicadas, así que se abre por regex.
  async function abrirPopoverFiltro() {
    if (screen.queryByRole('dialog', { name: 'Filtros del listado' })) return;
    await userEvent.click(screen.getByRole('button', { name: /^Filtros/ }));
  }
  async function abrirPopoverPeriodo() {
    if (screen.queryByRole('dialog', { name: 'Elegir periodo' })) return;
    // Rótulo "Periodo" en reposo ("Sin periodo"); una vez elegido un periodo, el botón muestra su
    // nombre (p. ej. "Mes actual"). En estos tests siempre se abre en reposo, antes de elegir.
    await userEvent.click(screen.getByRole('button', { name: 'Periodo' }));
  }
  /**
   * Arma una condición con la gramática: elige campo, operador y valores, y la aplica. Deja el
   * popover "Filtros" abierto para poder encadenar varias.
   */
  async function agregarCondicion(
    fieldId: string,
    label: string,
    operador: string,
    valores: string,
  ) {
    await abrirPopoverFiltro();
    await userEvent.click(
      within(screen.getByTestId('tramites-campos')).getByRole('button', { name: label }),
    );
    await userEvent.selectOptions(screen.getByLabelText('Operador'), operador);
    const caja = screen.queryByTestId(`tramites-valores-${fieldId}`);
    if (caja) await userEvent.type(caja, valores);
    await userEvent.click(screen.getByTestId(`tramites-aplicar-${fieldId}`));
  }

  /** Catálogo mínimo con la forma que sirve el backend (HU #12106). */
  const CATALOGO = [
    {
      id: 'placa', label: 'Placa', kind: 'texto', group: 'Vehículo',
      operators: ['es_alguno', 'contiene', 'esta_vacio', 'no_esta_vacio'],
      options: [], hint: null, admiteLista: true,
    },
    {
      id: 'comprador', label: 'Comprador', kind: 'texto', group: 'Personas',
      operators: ['es_alguno', 'contiene', 'esta_vacio', 'no_esta_vacio'],
      options: [], hint: null, admiteLista: true,
    },
  ];

  it('aplica condiciones y un rango de creación al listado, y las muestra como chips', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    mocks.listFilterFields.mockResolvedValue(CATALOGO);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    // La condición se arma eligiendo campo, operador y valores — no hay un input fijo por campo.
    await agregarCondicion('placa', 'Placa', 'contiene', 'ABC');
    await agregarCondicion('comprador', 'Comprador', 'es_alguno', 'García');

    // Rango propio sobre "Fecha radicación": vive en el popover "Periodo", un disparador distinto.
    // Abrirlo cierra "Filtros" (clic fuera), pero el borrador sigue vivo — todo el estado vive en
    // TramitesTable, no en el popover.
    await abrirPopoverPeriodo();
    await userEvent.selectOptions(screen.getByLabelText('Periodo'), 'Rango propio');
    await userEvent.type(screen.getByLabelText('Fecha inicial del rango propio'), '2026-01-01');
    await userEvent.type(screen.getByLabelText('Fecha final del rango propio'), '2026-01-31');

    await abrirPopoverFiltro();
    await userEvent.click(screen.getByRole('button', { name: 'Aplicar' }));

    await vi.waitFor(() => {
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({
          condiciones: [
            { fieldId: 'placa', operator: 'contiene', values: ['ABC'] },
            { fieldId: 'comprador', operator: 'es_alguno', values: ['García'] },
          ],
          createdFrom: '2026-01-01',
          createdTo: '2026-01-31',
          take: 10,
          skip: 0,
        }),
      );
    });

    // Y lo aplicado se lee como chips, con la etiqueta del catálogo y no con el id del campo.
    expect(await screen.findByText(/Placa contiene ABC/)).toBeInTheDocument();
  });

  it('aplica un rango de fechas propio sobre la última actualización', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    await abrirPopoverPeriodo();
    await userEvent.selectOptions(screen.getByLabelText('Rango sobre'), 'Última actualización');
    await userEvent.selectOptions(screen.getByLabelText('Periodo'), 'Rango propio');
    await userEvent.type(screen.getByLabelText('Fecha inicial del rango propio'), '2026-02-01');
    await userEvent.type(screen.getByLabelText('Fecha final del rango propio'), '2026-02-28');
    await userEvent.click(screen.getByRole('button', { name: 'Aplicar' }));

    await vi.waitFor(() => {
      expect(mocks.listInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({
          updatedFrom: '2026-02-01',
          updatedTo: '2026-02-28',
        }),
      );
    });
  });

  it('empieza sin condiciones y "Empezar de cero" las retira todas', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    mocks.listFilterFields.mockResolvedValue(CATALOGO);
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    await abrirPopoverFiltro();
    // En reposo no hay ninguna condición y no hay nada que limpiar.
    expect(screen.queryByTestId('tramites-chip-placa')).toBeNull();
    expect(screen.getByRole('button', { name: 'Empezar de cero' })).toBeDisabled();

    await agregarCondicion('placa', 'Placa', 'es_alguno', 'XYZ999');
    await userEvent.click(screen.getByRole('button', { name: 'Aplicar' }));

    await vi.waitFor(() => {
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({
          condiciones: [{ fieldId: 'placa', operator: 'es_alguno', values: ['XYZ999'] }],
        }),
      );
    });

    // "Aplicar" cerró el popover: se reabre (ahora con rótulo "Filtros (1)") para llegar a
    // "Empezar de cero".
    await abrirPopoverFiltro();
    await userEvent.click(screen.getByRole('button', { name: 'Empezar de cero' }));
    await vi.waitFor(() => {
      // Sin condiciones el cuerpo solo lleva la paginación: nada que filtrar. Desde la HU #12188
      // `take` es el TAMAÑO DE PÁGINA elegido, no la ventana fija de 200 que había antes.
      expect(mocks.searchInstances).toHaveBeenLastCalledWith({ take: 10, skip: 0 });
    });
  });

  it('ordena por placa y por VIN desde la cabecera de Vehículo (HU #12108)', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    // "Vehículo" apila placa y VIN: la cabecera abre un menú en vez de alternar a ciegas.
    await userEvent.click(screen.getByRole('button', { name: /^Ordenar Vehículo$/ }));
    await userEvent.click(
      within(screen.getByRole('menu', { name: /Ordenar por, en Vehículo/ })).getByRole(
        'menuitemradio',
        { name: /Placa.*A-Z/ },
      ),
    );

    await vi.waitFor(() => {
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ sortBy: 'placa', sortDir: 'asc', take: 10 }),
      );
    });

    // El mismo menú permite ordenar por el VIN, que antes exigía encender su columna de desglose.
    await userEvent.click(
      screen.getByRole('button', { name: /Ordenar Vehículo\. Ahora: Placa ascendente/ }),
    );
    await userEvent.click(
      within(screen.getByRole('menu', { name: /Ordenar por, en Vehículo/ })).getByRole(
        'menuitemradio',
        { name: /VIN.*Z-A/ },
      ),
    );

    await vi.waitFor(() => {
      expect(mocks.searchInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ sortBy: 'vin', sortDir: 'desc' }),
      );
    });
  });

  it('ordena por comprador y fecha de creación desde cabeceras visibles', async () => {
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');

    // Toda cabecera ordenable abre el mismo menú, tenga uno o varios datos dentro.
    await userEvent.click(screen.getByRole('button', { name: /^Ordenar Comprador$/ }));
    await userEvent.click(
      within(screen.getByRole('menu', { name: /Ordenar por, en Comprador/ })).getByRole(
        'menuitemradio',
        { name: 'Comprador: A-Z' },
      ),
    );
    await vi.waitFor(() => {
      expect(mocks.listInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ sortBy: 'comprador', sortDir: 'asc' }),
      );
    });

    // La fecha de creación va apilada bajo el radicado en el default: para ordenar por ella hay
    // que sacarla a su propia columna, que es donde vive la cabecera ordenable.
    await userEvent.click(screen.getByRole('button', { name: /Columnas/i }));
    await userEvent.click(screen.getByRole('checkbox', { name: /^Fecha radicación$/i }));

    await userEvent.click(screen.getByRole('button', { name: /^Ordenar Fecha radicación$/ }));
    await userEvent.click(
      within(screen.getByRole('menu', { name: /Ordenar por, en Fecha radicación/ })).getByRole(
        'menuitemradio',
        { name: 'Fecha radicación: Más antigua' },
      ),
    );
    await vi.waitFor(() => {
      expect(mocks.listInstances).toHaveBeenLastCalledWith(
        expect.objectContaining({ sortBy: 'createdAt', sortDir: 'asc' }),
      );
    });
  });
});

/**
 * ADR-0050 — la fila dice QUÉ trámite es.
 *
 * La familia identifica bien una matrícula o un traspaso, pero «Otros» agrupa quince tipos: tres
 * filas seguidas decían «Otros» y no había forma de distinguir un blindaje de un levantamiento de
 * prenda sin abrirlas.
 */
describe('TramitesTable — rótulo del trámite', () => {
  function conTipo(
    modalidad: InstanceSummary['modalidad'],
    tipoNombre: string | null,
  ): InstanceSummary[] {
    const [base] = makeInstances(1);
    return [{ ...base, modalidad, tipoNombre }];
  }

  it('en OTROS muestra el nombre del tipo, no la familia', async () => {
    mocks.listInstances.mockResolvedValue(conTipo('OTROS', 'Levantamiento de prenda'));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    expect(await screen.findByText('Levantamiento de prenda')).toBeInTheDocument();
    expect(screen.queryByText('Otros')).not.toBeInTheDocument();
  });

  it('sin nombre de tipo cae a la familia y nunca deja la celda vacía', async () => {
    // Expediente servido por un backend anterior al campo.
    mocks.listInstances.mockResolvedValue(conTipo('OTROS', null));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    expect(await screen.findByText('Otros')).toBeInTheDocument();
  });

  /**
   * HU #12181 — REVIERTE a propósito el guardián anterior, que fijaba que matrícula y traspaso
   * conservaran el rótulo de FAMILIA.
   *
   * Aquella decisión venía de ADR-0050, donde el problema visible era «Otros». Pero la familia
   * tampoco identifica en las otras dos: «Matrícula Leasing» y «Matrícula Inicial» se leían las
   * dos «Matrícula», y en un `TRASPASO_UNILATERAL` el comprador ni siquiera comparece. Son
   * trámites distintos y el gestor los reconoce por su nombre.
   */
  it('matrícula y traspaso también nombran su tipo, no la familia', async () => {
    mocks.listInstances.mockResolvedValue(conTipo('MATRICULAS', 'Matrícula Leasing'));
    const { unmount } = render(<ToastProvider><TramitesTable /></ToastProvider>);
    expect(await screen.findByText('Matrícula Leasing')).toBeInTheDocument();
    unmount();

    mocks.listInstances.mockResolvedValue(conTipo('TRASPASO', 'Traspaso Unilateral'));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    expect(await screen.findByText('Traspaso Unilateral')).toBeInTheDocument();
  });

  it('sin nombre de tipo, matrícula y traspaso siguen cayendo a la familia', async () => {
    mocks.listInstances.mockResolvedValue(conTipo('TRASPASO', null));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    expect(await screen.findByText('Traspaso')).toBeInTheDocument();
  });
});

/**
 * ADR-0050 — el rótulo del paso sale del recorrido del TIPO, no de una lista por familia.
 * La lista de OTROS estaba vacía, así que esas filas mostraban «—» pasara lo que pasara.
 */
// Pedido del usuario (2026-09-16) — el progreso de pasos ya NO se apila en "Trámite / Estado" ni
// en ninguna otra celda por defecto: solo informa mientras el trámite se arma (Borrador/Preparado)
// y, una vez Entregado, es SIEMPRE X/X — competía sin aportar nada con el chip de Estado. Sigue
// disponible como columna propia («Paso», Desglose adicional) para quien la active.
describe('TramitesTable — paso en curso', () => {
  function conPaso(
    modalidad: InstanceSummary['modalidad'],
    pasoNombre: string | null,
    pasoActual = 2,
  ): InstanceSummary[] {
    const [base] = makeInstances(1);
    return [{ ...base, modalidad, pasoNombre, pasoActual, totalPasos: 5 }];
  }

  it('sin activar la columna "Paso", el progreso no aparece en ninguna celda', async () => {
    mocks.listInstances.mockResolvedValue(conPaso('OTROS', 'Decisión de prenda'));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.queryByText('2/5')).not.toBeInTheDocument();
    expect(screen.queryByText('Decisión de prenda')).not.toBeInTheDocument();
  });

  it('con la columna "Paso" activada, muestra el nombre del paso que manda el servidor', async () => {
    mocks.listInstances.mockResolvedValue(conPaso('OTROS', 'Decisión de prenda'));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    await activarColumnas('Paso');

    // Acotado al bloque del progreso: hay otros «—» en la fila (vehículo, organismo).
    const progreso = await screen.findByText('2/5');
    expect(progreso.parentElement).toHaveTextContent('Decisión de prenda');
  });

  it('con la columna "Paso" activada, sin nombre del servidor cae al respaldo por familia', async () => {
    // Expediente de un backend anterior al campo: matrícula sí tiene lista de respaldo.
    mocks.listInstances.mockResolvedValue(conPaso('MATRICULAS', null, 1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    await activarColumnas('Paso');

    const progreso = await screen.findByText('1/5');
    expect(progreso.parentElement).toHaveTextContent('Consulta VIN');
  });

  it('con la columna "Paso" activada, sin nombre y sin respaldo no rompe: muestra un guion', async () => {
    mocks.listInstances.mockResolvedValue(conPaso('OTROS', null));
    render(<ToastProvider><TramitesTable /></ToastProvider>);
    await screen.findByText('P0001');
    await activarColumnas('Paso');

    const progreso = await screen.findByText('2/5');
    expect(progreso.parentElement?.textContent).toContain('—');
  });
});

/**
 * Enrutamiento de la fila. El detalle de un radicado es de SOLO LECTURA, así que un trámite en
 * subsanación no puede acabar ahí: ni "Re-radicar" ni "Cancelar la subsanación" existen fuera del
 * asistente, y mandarlo al modal dejaba al gestor sin salida de lo que él mismo activó.
 */
describe('TramitesTable — abrir un trámite en subsanación', () => {
  const rechazado = (subsanacionActiva: boolean): InstanceSummary => ({
    ...makeInstances(1)[0],
    estado: 'rechazado',
    subsanacionActiva,
    ultimoRechazoMotivo: 'Corrige el documento del comprador.',
  });

  it('con la subsanación activa abre el asistente de pasos, no el detalle', async () => {
    mocks.listInstances.mockResolvedValue([rechazado(true)]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await userEvent.click(screen.getByRole('button', { name: 'Abrir trámite TR-0001' }));

    expect(routerPush).toHaveBeenCalledWith('/tramites/inst-0001');
    expect(screen.queryByRole('dialog', { name: /Detalle de traspaso/ })).not.toBeInTheDocument();
  });

  it('rechazado SIN subsanación activa sigue abriendo el detalle (ahí se activa)', async () => {
    mocks.listInstances.mockResolvedValue([rechazado(false)]);
    mocks.getInstance.mockResolvedValue({ statusHistory: [], fieldValues: [], actors: [] });
    mocks.getAttachments.mockResolvedValue([]);
    mocks.listBiometricExpediente.mockResolvedValue({ validations: [], firmaBaulPartes: [] });
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await userEvent.click(screen.getByRole('button', { name: 'Abrir trámite TR-0001' }));

    expect(routerPush).not.toHaveBeenCalled();
    expect(await screen.findByRole('dialog')).toBeInTheDocument();
  });

  it('la acción de la fila se llama "Continuar" en subsanación, no "Ver"', async () => {
    mocks.listInstances.mockResolvedValue([rechazado(true)]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    await abrirAcciones();
    expect(screen.getByRole('menuitem', { name: /Continuar/ })).toBeInTheDocument();
    expect(screen.queryByRole('menuitem', { name: /^Ver$/ })).not.toBeInTheDocument();
  });
});

/**
 * HU #12183 — la columna de marcas: prenda y transformación.
 *
 * Son DOS y solo dos —el borrador del requerimiento pedía «un ícono por tipo de trámite», que
 * serían quince y ninguno diría nada que la columna «Trámite» no diga ya con palabras—, son
 * informativas (no filtran, no ordenan, no responden al clic) y el color no puede ser lo único que
 * las distinga: cada una lleva su rótulo accesible.
 */
describe('TramitesTable — marcas de prenda y transformación', () => {
  function conMarcas(tienePrenda: boolean, tieneTransformacion: boolean): InstanceSummary[] {
    const [base] = makeInstances(1);
    return [{ ...base, tienePrenda, tieneTransformacion }];
  }

  it('pinta el ícono de prenda con su rótulo accesible', async () => {
    mocks.listInstances.mockResolvedValue(conMarcas(true, false));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const icono = await screen.findByAltText('Con prenda');
    expect(icono).toHaveAttribute('src', '/assets/kit/tramite-prenda.svg');
    expect(screen.queryByAltText('Con transformación')).not.toBeInTheDocument();
  });

  it('pinta el ícono de transformación con su rótulo accesible', async () => {
    mocks.listInstances.mockResolvedValue(conMarcas(false, true));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const icono = await screen.findByAltText('Con transformación');
    expect(icono).toHaveAttribute('src', '/assets/kit/tramite-transformacion.svg');
    expect(screen.queryByAltText('Con prenda')).not.toBeInTheDocument();
  });

  it('un trámite con las dos muestra los dos íconos, no uno', async () => {
    mocks.listInstances.mockResolvedValue(conMarcas(true, true));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    expect(await screen.findByAltText('Con prenda')).toBeInTheDocument();
    expect(screen.getByAltText('Con transformación')).toBeInTheDocument();
  });

  it('sin marcas pinta un guion, no una celda vacía', async () => {
    // Una celda vacía se lee como un dato que falta —o como una fila que no cargó— y no como
    // «este trámite no tiene ninguna de las dos».
    mocks.listInstances.mockResolvedValue(conMarcas(false, false));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.queryByAltText('Con prenda')).not.toBeInTheDocument();
    expect(screen.queryByAltText('Con transformación')).not.toBeInTheDocument();
    expect(screen.getAllByText('—').length).toBeGreaterThan(0);
  });

  it('un expediente servido sin las marcas no rompe la fila', async () => {
    // Backend anterior al campo: `tienePrenda`/`tieneTransformacion` llegan indefinidos.
    const [base] = makeInstances(1);
    mocks.listInstances.mockResolvedValue([base]);
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.queryByAltText('Con prenda')).not.toBeInTheDocument();
  });

  it('los íconos son informativos: no son botones ni enlaces', async () => {
    mocks.listInstances.mockResolvedValue(conMarcas(true, true));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    const prenda = await screen.findByAltText('Con prenda');
    expect(prenda.closest('button')).toBeNull();
    expect(prenda.closest('a')).toBeNull();
  });

  it('la cabecera de Marcas no ofrece ordenar', async () => {
    mocks.listInstances.mockResolvedValue(conMarcas(true, false));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByAltText('Con prenda');
    const cabecera = screen.getByRole('columnheader', { name: /Marcas/i });
    expect(within(cabecera).queryByRole('button')).toBeNull();
  });
});

// HU #12578 (Feature #12565, AC2) — el enlace "Revocatorias" del toolbar se retiró (pedido del
// usuario 2026-09-16): el filtro "Revocado" del EstadoFunnel ya cubre ese caso de uso sin una
// pantalla aparte. Se deja un test negativo para que no reaparezca por accidente.
describe('TramitesTable — HU #12578 sin entrada a "Revocatorias" en el toolbar', () => {
  function makeToken(payload: Record<string, unknown>): string {
    const header = Buffer.from(JSON.stringify({ alg: 'none', typ: 'JWT' })).toString('base64url');
    const body = Buffer.from(JSON.stringify(payload)).toString('base64url');
    return `${header}.${body}.`;
  }

  afterEach(() => {
    window.localStorage.removeItem(TOKEN_STORAGE_KEY);
  });

  it('un Administrador de compañía NO ve el enlace "Revocatorias" en el toolbar', async () => {
    window.localStorage.setItem(
      TOKEN_STORAGE_KEY,
      makeToken({ sub: 'u1', role: 'AdminCompany', email: 'admin@empresa.local' }),
    );
    mocks.listInstances.mockResolvedValue(makeInstances(1));
    render(<ToastProvider><TramitesTable /></ToastProvider>);

    await screen.findByText('P0001');
    expect(screen.queryByTestId('tramites-revocatorias-link')).not.toBeInTheDocument();
  });
});
