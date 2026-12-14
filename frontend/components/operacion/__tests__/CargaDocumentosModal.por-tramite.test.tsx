import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { CargaDocumentosModal } from '../CargaDocumentosModal';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type {
  FaltanteDocumental,
  ItemFaltantes,
  TramiteMarcado,
} from '@/lib/tramites/carga-documentos/tipos';

const tramites: TramiteMarcado[] = [
  { id: 'i-1', referenceNumber: 'TR-0001', placa: 'ABC123', estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso' },
  { id: 'i-2', referenceNumber: 'TR-0002', placa: 'XYZ987', estado: 'subsanacion', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Matrícula' },
];

const falt = (docTipo: string, label: string, extra: Partial<FaltanteDocumental> = {}): FaltanteDocumental => ({
  docTipo, label, obligatorio: true, origen: 'checklist', cargableEnLote: true,
  motivoNoCargable: null, sugerenciaNombreArchivo: `${docTipo}.pdf`, tieneOcr: true, ...extra,
});

const item = (instanceId: string, faltantes: FaltanteDocumental[], yaCargados: ItemFaltantes['yaCargados'] = []): ItemFaltantes => ({
  instanceId, procedureId: 'traspaso', id: instanceId, placa: null, vin: null, estado: 'borrador', faltantes, yaCargados,
});

const usar = (items: ItemFaltantes[]) =>
  usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes: async () => ({ items, noDisponibles: [] }) });

const pdf = (nombre: string, bytes = 100) => {
  const f = new File(['x'], nombre, { type: 'application/pdf' });
  Object.defineProperty(f, 'size', { value: bytes });
  return f;
};

const montar = (extra: Partial<React.ComponentProps<typeof CargaDocumentosModal>> = {}) =>
  render(
    <CargaDocumentosModal
      open
      onClose={vi.fn()}
      tramites={tramites}
      noElegibles={0}
      excedidos={0}
      {...extra}
    />,
  );

beforeEach(() => usarFuenteCargaDocumentos(fuenteSimulada));
afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('CargaDocumentosModal · Por trámite (HU 5.2)', () => {
  it('cada fila muestra ID, placa, tipo, estado y los chips «Falta»', async () => {
    usar([
      item('i-1', [falt('soat', 'SOAT'), falt('cedula', 'Cédula')]),
      item('i-2', [falt('camara', 'Cámara de Comercio', { origen: 'camara_comercio' })]),
    ]);
    montar();
    expect(await screen.findByText(/Falta · SOAT/)).toBeInTheDocument();
    expect(screen.getByText('Cédula')).toBeInTheDocument();
    expect(screen.getByText('TR-0001')).toBeInTheDocument();
    expect(screen.getByText('ABC123')).toBeInTheDocument();
    expect(screen.getByText('Traspaso')).toBeInTheDocument();
    expect(screen.getByText('Borrador')).toBeInTheDocument();
    expect(screen.getByText('En subsanación')).toBeInTheDocument();
    expect(screen.getByText(/Cámara de Comercio/)).toBeInTheDocument();
  });

  it('ayuda del nombre: el archivo puede llamarse como sea y se revisa antes de cargar', async () => {
    usar([item('i-1', [falt('soat', 'SOAT')])]);
    montar();
    await screen.findByText(/Falta · SOAT/);
    const ayuda = screen.getByTestId('ayuda-nombre-archivo');
    expect(ayuda).toHaveTextContent('Nombra los archivos como quieras');
    expect(ayuda).toHaveTextContent('lo revisas antes de cargar');
    expect(ayuda).toHaveTextContent('Si el nombre dice qué es');
  });

  it('un obligatorio y un opcional: «Falta» lista solo el obligatorio y «Opcional» va aparte', async () => {
    usar([
      item('i-1', [
        falt('factura', 'Factura de Venta'),
        falt('aduana', 'Certificado de Aduana / Declaración de Importación', {
          obligatorio: false,
        }),
      ]),
      item('i-2', []),
    ]);
    montar();
    const falta = (await screen.findAllByTestId('chips-falta'))[0];
    expect(falta).toHaveTextContent('Falta · Factura de Venta');
    expect(falta).not.toHaveTextContent(/Aduana/);
    expect(screen.getByTestId('chips-opcional')).toHaveTextContent(
      'Opcional · Certificado de Aduana / Declaración de Importación',
    );
  });

  it('solo un opcional: no dice «Falta», dice que no hay obligatorios pendientes y lista el opcional', async () => {
    usar([
      item('i-1', [falt('aduana', 'Certificado de Aduana', { obligatorio: false })]),
      item('i-2', []),
    ]);
    montar();
    expect(await screen.findByText("Completo · solo quedan opcionales")).toBeInTheDocument();
    expect(screen.queryByTestId("chips-falta")).toBeNull();
    expect(screen.getByTestId("chips-opcional")).toHaveTextContent(
      "Opcional · Certificado de Aduana",
    );
  });

  it("suelta 2 PDF en la zona: quedan en la fila con «Quitar» y «Analizar documentos» se habilita", async () => {
    const user = userEvent.setup();
    usar([item("i-1", [falt("soat", "SOAT")]), item("i-2", [falt("cedula", "Cédula")])]);
    montar();
    await screen.findByText(/SOAT/);
    const analizar = screen.getByRole('button', { name: /Analizar documentos/ });
    expect(analizar).toBeDisabled();
    expect(screen.getAllByText('Suelta o')).toHaveLength(2);

    await user.upload(screen.getByTestId('input-archivos-TR-0001'), [pdf('soat.pdf'), pdf('cedula.pdf')]);

    const zona = screen.getByRole('group', { name: 'Documentos del trámite TR-0001' });
    expect(within(zona).getByText(/soat\.pdf/)).toBeInTheDocument();
    expect(within(zona).getByText(/cedula\.pdf/)).toBeInTheDocument();
    expect(within(zona).getByRole('button', { name: 'Quitar soat.pdf' })).toBeInTheDocument();
    expect(within(zona).queryByText('Suelta o')).toBeNull();
    expect(
      within(zona).getByRole('button', { name: 'Añadir más para el trámite TR-0001' }),
    ).toBeInTheDocument();
    expect(analizar).toBeEnabled();
    // La otra fila queda intacta.
    expect(
      within(screen.getByRole('group', { name: 'Documentos del trámite TR-0002' })).queryByText(
        /soat\.pdf/,
      ),
    ).toBeNull();

    await user.click(within(zona).getByRole('button', { name: 'Quitar soat.pdf' }));
    expect(within(zona).queryByText(/soat\.pdf/)).toBeNull();
    await user.click(within(zona).getByRole('button', { name: 'Quitar cedula.pdf' }));
    expect(analizar).toBeDisabled();
  });

  it('archivo inválido: rechazo al instante con alerta y el resto sigue', async () => {
    const user = userEvent.setup({ applyAccept: false });
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar();
    await screen.findByText(/SOAT/);
    const malo = new File(['x'], 'virus.exe', { type: 'application/x-msdownload' });
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), [
      malo,
      pdf('soat.pdf'),
      pdf('enorme.pdf', 21 * 1024 * 1024),
    ]);
    const alertas = screen.getByRole('alert');
    expect(alertas).toHaveTextContent('virus.exe: formato no admitido. Usa PDF, JPG, PNG o WEBP.');
    expect(within(alertas).getByText('virus.exe').tagName).toBe('STRONG');
    expect(alertas).toHaveTextContent(
      'enorme.pdf: pesa más de 20 MB. Reduce el archivo y vuélvelo a subir.',
    );
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
    // La fila sigue usable: el archivo malo no entró y se puede seguir añadiendo.
    expect(screen.queryByText('virus.exe', { selector: 'span.truncate' })).toBeNull();
    expect(
      screen.getByRole('button', { name: 'Añadir más para el trámite TR-0001' }),
    ).toBeEnabled();
    expect(screen.getByRole('button', { name: /Analizar documentos/ })).toBeEnabled();
  });

  it('prenda sin decisión (gravamen no cargable): aviso fijo con enlace «Abrir trámite»', async () => {
    usar([
      item('i-1', [
        falt('prenda_registro', 'Documento de prenda', {
          origen: 'gravamen',
          cargableEnLote: false,
          motivoNoCargable: 'Primero define la decisión de prenda en el trámite.',
        }),
      ]),
      item('i-2', []),
    ]);
    montar();
    expect(
      await screen.findByText(/Falta la decisión de prenda\. Complétala en el trámite\./),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Abrir trámite' })).toHaveAttribute(
      'href',
      '/tramites/i-1',
    );
    expect(screen.queryByTestId('chips-falta')).toBeNull();
  });

  it('trámite con prenda: muestra el acreedor pendiente', async () => {
    usar([
      item('i-1', [falt('prenda_registro', 'Registro de prenda', { origen: 'prenda' })]),
      item('i-2', []),
    ]);
    montar();
    expect(
      await screen.findByText('Acreedor de la prenda: se completa en el trámite.'),
    ).toBeInTheDocument();
  });

  it('ya tiene: lista lo cargado y marca con candado solo lo de FLITO', async () => {
    usar([
      item(
        'i-1',
        [falt('soat', 'SOAT')],
        [
          { docTipo: 'fur', adjuntoId: 'a', filename: 'fur.pdf', source: 'flito', esFlito: true },
          {
            docTipo: 'compraventa',
            adjuntoId: 'b',
            filename: 'c.pdf',
            source: 'manual',
            esFlito: false,
          },
        ],
      ),
      item('i-2', []),
    ]);
    montar();
    const ya = (await screen.findByText('Ya tiene:')).closest('p')!;
    expect(ya).toHaveTextContent('FUR');
    expect(ya).toHaveTextContent('Formato de compraventa');
    expect(within(ya).getAllByTestId('ya-tiene-flito')).toHaveLength(1);
    expect(
      within(ya).getByRole('img', { name: 'Cargado por FLITO: no se reemplaza' }),
    ).toBeInTheDocument();
    // La leyenda del pie aparece solo porque algún trámite tiene lo de FLITO.
    expect(screen.getByText(/= cargado por FLITO; no se reemplaza\./)).toBeInTheDocument();
  });

  it('sin documentos de FLITO: ni candado ni leyenda', async () => {
    usar([
      item(
        'i-1',
        [falt('soat', 'SOAT')],
        [
          {
            docTipo: 'compraventa',
            adjuntoId: 'b',
            filename: 'c.pdf',
            source: 'manual',
            esFlito: false,
          },
        ],
      ),
      item('i-2', []),
    ]);
    montar();
    await screen.findByText('Ya tiene:');
    expect(screen.queryByTestId('ya-tiene-flito')).toBeNull();
    expect(screen.queryByText(/cargado por FLITO; no se reemplaza/)).toBeNull();
  });

  it('trámite completo (ficha compacta): atenuado, «Reemplazar un documento» abre la zona y permite soltar', async () => {
    const user = userEvent.setup();
    usar([
      item('i-1', [falt('soat', 'SOAT')]),
      item(
        'i-2',
        [],
        [{ docTipo: 'soat', adjuntoId: 'a', filename: 's.pdf', source: 'manual', esFlito: false }],
      ),
    ]);
    montar();
    expect(await screen.findByText('Completo · sin pendientes')).toBeInTheDocument();
    const filaCompleta = screen.getByText('TR-0002').closest('tr')!;
    expect(filaCompleta).toHaveAttribute('data-completo', 'true');
    const boton = within(filaCompleta).getByRole('button', { name: 'Reemplazar un documento' });
    expect(boton).toHaveAttribute('aria-expanded', 'false');
    // La zona está plegada, pero el input sigue montado.
    expect(within(filaCompleta).getByText('Suelta o')).not.toBeVisible();
    expect(screen.getByTestId('input-archivos-TR-0002')).toBeInTheDocument();
    await user.click(boton);
    expect(boton).toHaveAttribute('aria-expanded', 'true');
    expect(within(filaCompleta).getByText('Suelta o')).toBeVisible();
    expect(
      within(filaCompleta).getByText('Solo si quieres reemplazar uno que ya tiene.'),
    ).toBeInTheDocument();
    await user.upload(screen.getByTestId('input-archivos-TR-0002'), pdf('nuevo.pdf'));
    const zona = screen.getByRole('group', { name: 'Documentos del trámite TR-0002' });
    expect(within(zona).getByText(/nuevo\.pdf/)).toBeInTheDocument();
  });

  it('trámite completo con un archivo ya añadido: la zona queda abierta (no se oculta lo que el usuario puso)', async () => {
    const user = userEvent.setup();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar();
    await screen.findByText('Completo · sin pendientes');
    await user.click(screen.getByRole('button', { name: 'Reemplazar un documento' }));
    await user.upload(screen.getByTestId('input-archivos-TR-0002'), pdf('nuevo.pdf'));
    expect(screen.queryByRole('button', { name: 'Reemplazar un documento' })).toBeNull();
    expect(screen.getByRole('button', { name: 'Quitar nuevo.pdf' })).toBeVisible();
  });

  it('ficha vacía: una línea «Suelta aquí o elige archivos» con el botón de 44 px', async () => {
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [falt('cedula', 'Cédula')])]);
    montar();
    await screen.findByText(/Falta · SOAT/);
    const zona = screen.getByRole('group', { name: 'Documentos del trámite TR-0001' });
    expect(within(zona).getByText('Suelta o')).toBeInTheDocument();
    expect(
      within(zona).getByRole('button', { name: 'Elegir archivos para el trámite TR-0001' }),
    ).toHaveTextContent('elige archivos');
    expect(within(zona).getByRole('button', { name: /Elegir archivos/ }).className).toContain(
      'min-h-11!',
    );
  });

  it('cabecera de una línea: el chip de estado del listado y la placa; sin placa no se pinta «—»', async () => {
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar({ tramites: [tramites[0], { ...tramites[1], placa: null }] });
    await screen.findByText(/Falta · SOAT/);
    const chip = screen.getByText('Borrador');
    expect(chip.className).toContain('di-estado');
    const fila2 = screen.getByText('TR-0002').closest('tr')!;
    expect(within(fila2).queryByText('—')).toBeNull();
  });

  it('el resumen sobre la tabla aparece solo desde 6 trámites', async () => {
    usar([]);
    const { unmount } = montar();
    await screen.findByText('TR-0001');
    expect(screen.queryByTestId('resumen-tramites')).toBeNull();
    unmount();
    const seis: TramiteMarcado[] = Array.from({ length: 6 }, (_, i) => ({
      ...tramites[0],
      id: `i-${i}`,
      referenceNumber: `TR-${i}`,
    }));
    montar({ tramites: seis });
    expect(await screen.findByTestId('resumen-tramites')).toHaveTextContent(
      '6 trámites · 0 con documentos añadidos · 0 completos',
    );
  });

  it('con archivos, «Volver» pide confirmar; «Seguir aquí» conserva y «Salir» cierra', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar({ onClose });
    await screen.findByText(/SOAT/);
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), pdf('soat.pdf'));
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    expect(onClose).not.toHaveBeenCalled();
    expect(
      screen.getByText('Si sales, se descartan los archivos que subiste. ¿Salir?'),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Seguir aquí' }));
    expect(screen.getByText(/soat\.pdf/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Volver' }));
    await user.click(screen.getByRole('button', { name: 'Salir' }));
    expect(onClose).toHaveBeenCalled();
  });

  it('«Analizar documentos» entrega los archivos por trámite', async () => {
    const user = userEvent.setup();
    const onAnalizar = vi.fn();
    usar([item('i-1', [falt('soat', 'SOAT')]), item('i-2', [])]);
    montar({ onAnalizar });
    await screen.findByText(/SOAT/);
    await user.upload(screen.getByTestId('input-archivos-TR-0001'), pdf('soat.pdf'));
    await user.click(screen.getByRole('button', { name: /Analizar documentos/ }));
    expect(onAnalizar).toHaveBeenCalledTimes(1);
    expect(Object.keys(onAnalizar.mock.calls[0][0])).toEqual(['i-1']);
  });

  it('Super Admin: pide los faltantes con el tenant de la compañía', async () => {
    const obtenerFaltantes = vi.fn().mockResolvedValue({ items: [], noDisponibles: [] });
    usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerFaltantes });
    montar({ companiaNombre: 'Cía A' });
    await screen.findByText('TR-0001');
    expect(obtenerFaltantes).toHaveBeenCalledWith(['i-1', 'i-2'], expect.anything(), 'A');
  });

  it('100 trámites: pinta por tandas con «Mostrar más»', async () => {
    const user = userEvent.setup();
    const muchos: TramiteMarcado[] = Array.from({ length: 100 }, (_, i) => ({
      id: `i-${i}`, referenceNumber: `TR-${String(i).padStart(4, '0')}`, placa: null, estado: 'borrador', tenantId: 'A', companiaNombre: 'Cía A', tipoNombre: 'Traspaso',
    }));
    usar([]);
    montar({ tramites: muchos });
    await screen.findByText('TR-0000');
    expect(screen.queryByText('TR-0099')).toBeNull();
    await user.click(screen.getByRole('button', { name: /Mostrar más trámites \(75 restantes\)/ }));
    expect(screen.getByText('TR-0049')).toBeInTheDocument();
  });
});
