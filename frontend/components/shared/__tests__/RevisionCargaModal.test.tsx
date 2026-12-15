import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { RevisionCargaModal } from '../RevisionCargaModal';
import {
  fuenteSimulada,
  usarFuenteCargaDocumentos,
  type FuenteCargaDocumentos,
} from '@/lib/tramites/carga-documentos/fuente';
import { normalizarRevision, type ItemRevision } from '@/lib/tramites/carga-documentos/revision';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';

const it_ = (o: Partial<ItemRevision> = {}) => ({
  archivoId: 'a1',
  nombre: 'soat.pdf',
  tamanoBytes: 2048,
  mimetype: 'application/pdf',
  carpeta: null,
  instanceId: 't1',
  docTipo: 'soat',
  origenTipo: 'nombre',
  marcado: true,
  marcable: true,
  reemplazar: false,
  motivoCodigo: null,
  motivo: null,
  esError: false,
  conflicto: null,
  ocr: null,
  ocrStatus: 'verified',
  ocrReason: null,
  puedeElegirTipo: true,
  puedeElegirTramite: false,
  ...o,
});

const OPCIONES = [
  { docTipo: 'soat', label: 'SOAT', obligatorio: true, esBolsa: false },
  { docTipo: 'cedula', label: 'Cédula', obligatorio: true, esBolsa: false },
];
const tramite = (n: number, archivos: unknown[] = []) => ({
  instanceId: `t${n}`,
  id: `FT1-00${n}`,
  placa: `ABC12${n}`,
  procedureId: 'traspaso',
  vin: null,
  editable: true,
  faltantes: [
    { docTipo: 'soat', label: 'SOAT', obligatorio: true, origen: 'checklist', cargableEnLote: true, motivoNoCargable: null, sugerenciaNombreArchivo: 'soat.pdf', tieneOcr: true },
    { docTipo: 'cedula', label: 'Cédula', obligatorio: true, origen: 'checklist', cargableEnLote: true, motivoNoCargable: null, sugerenciaNombreArchivo: 'cedula.pdf', tieneOcr: true },
  ],
  opcionesTipo: OPCIONES,
  avisos: [],
  archivos,
});

const crudo = (extra: Record<string, unknown> = {}) => ({
  id: 'L1',
  estado: 'listo_revision',
  ocrHabilitado: true,
  tramites: [
    tramite(1, [
      it_({ archivoId: 'a1', nombre: 'soat.pdf' }),
      it_({ archivoId: 'a2', nombre: 'raro.pdf', docTipo: null, marcado: false, marcable: false, motivoCodigo: 'sin_tipo', motivo: 'No pudimos saber el tipo de este documento.', ocrStatus: null }),
      it_({ archivoId: 'a3', nombre: 'cedula.pdf', docTipo: 'cedula', marcado: false, ocrStatus: 'rejected', motivoCodigo: 'ocr_no_coincide', motivo: 'la placa del documento es XYZ789, no ABC121' }),
    ]),
    tramite(2),
  ],
  sinAsignar: [it_({ archivoId: 'a4', nombre: 'huerfano.pdf', instanceId: null, docTipo: null, marcado: false, marcable: false, motivoCodigo: 'carpeta_no_seleccionada', motivo: 'No encontramos este trámite entre los seleccionados.', ocrStatus: null, puedeElegirTipo: false, puedeElegirTramite: true })],
  ...extra,
});

const props = (o = {}) => ({
  loteId: 'L1',
  onVolver: vi.fn(),
  onConfirmado: vi.fn(),
  onCancelar: vi.fn().mockResolvedValue(true),
  cancelando: false,
  errorCancelar: null,
  ...o,
});

const usar = (f: Partial<FuenteCargaDocumentos>) =>
  usarFuenteCargaDocumentos({ ...fuenteSimulada, obtenerRevision: async () => normalizarRevision(crudo())!, ...f });

beforeEach(() => {});
afterEach(() => {
  usarFuenteCargaDocumentos(fuenteSimulada);
  vi.useRealTimers();
});

describe('RevisionCargaModal (HU 5.5)', () => {
  it('estado cargando: muestra el cargador y luego los grupos', async () => {
    usar({});
    render(<RevisionCargaModal {...props()} />);
    expect(screen.getByRole('status', { name: 'Abriendo la revisión…' })).toBeInTheDocument();
    expect(await screen.findByText('FT1-001 · ABC121', { exact: false })).toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Revisa antes de cargar' })).toBeInTheDocument();
  });

  it('estado error: texto, Reintentar y vuelve a pedir', async () => {
    const obtener = vi.fn().mockRejectedValueOnce(new ErrorCargaDocumentos(500, null, 'boom')).mockResolvedValue(normalizarRevision(crudo()));
    usar({ obtenerRevision: obtener });
    render(<RevisionCargaModal {...props()} />);
    expect(
      await screen.findByText('No se pudo abrir la revisión. Inténtalo de nuevo.'),
    ).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByText('soat.pdf')).toBeInTheDocument();
    expect(obtener).toHaveBeenCalledTimes(2);
  });

  it('estado vacío: sin archivos', async () => {
    usar({
      obtenerRevision: async () => normalizarRevision(crudo({ tramites: [], sinAsignar: [] }))!,
    });
    render(<RevisionCargaModal {...props()} />);
    expect(
      await screen.findByText('Esta carga no tiene documentos para revisar.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Marca al menos un documento' })).toBeDisabled();
  });

  it('estado lleno: agrupa por trámite, carpeta sin trámite, resumen y contador del botón', async () => {
    usar({});
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('soat.pdf');
    expect(screen.getAllByTestId('grupo-revision')).toHaveLength(2);
    expect(screen.getByTestId('grupo-sin-tramite')).toHaveTextContent('Carpeta sin trámite');
    expect(screen.getByTestId('revision-contador')).toHaveTextContent(
      '1 de 4 documentos marcados · 1 trámite',
    );
    expect(screen.getByRole('button', { name: 'Cargar 1 documento' })).toBeEnabled();
    expect(
      within(screen.getByTestId('revision-resumen')).getByText('Archivos'),
    ).toBeInTheDocument();
    // lo dudoso viene desmarcado y con su texto
    expect(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' })).not.toBeChecked();
    expect(screen.getByText(/la placa del documento es XYZ789, no ABC121/)).toBeInTheDocument();
    expect(screen.getByText('No coincide')).toBeInTheDocument();
    // sin tipo: casilla deshabilitada hasta elegir tipo
    expect(screen.getByRole('checkbox', { name: 'Cargar raro.pdf' })).toBeDisabled();
    expect(screen.getByLabelText('Elegir tipo para raro.pdf')).toBeInTheDocument();
  });

  it('OCR apagado: aviso con el texto del AC', async () => {
    usar({ obtenerRevision: async () => normalizarRevision(crudo({ ocrHabilitado: false }))! });
    render(<RevisionCargaModal {...props()} />);
    expect(
      await screen.findByText(/La lectura OCR está apagada en la configuración/),
    ).toBeInTheDocument();
  });

  it('agrupa varios cambios seguidos en UN solo PATCH y refleja lo que responde el servidor', async () => {
    const guardar = vi.fn(async (_id: string, d: readonly { archivoId: string }[]) =>
      d.map(
        (x) =>
          normalizarRevision({
            id: 'L1',
            tramites: [
              {
                instanceId: 't1',
                archivos: [
                  it_({
                    archivoId: x.archivoId,
                    nombre: x.archivoId === 'a3' ? 'cedula.pdf' : 'soat.pdf',
                    marcado: true,
                  }),
                ],
              },
            ],
          })!.items[x.archivoId]!,
      ),
    );
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('soat.pdf');
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    await user.click(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' }));
    await user.click(screen.getByRole('checkbox', { name: 'Cargar soat.pdf' }));
    // optimista: ya cambió sin esperar
    expect(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' })).toBeChecked();
    expect(screen.getByTestId('revision-guardado')).toHaveTextContent('Guardando…');
    expect(guardar).not.toHaveBeenCalled();
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400);
    });
    expect(guardar).toHaveBeenCalledTimes(1);
    expect(guardar.mock.calls[0]![1]).toEqual([
      { archivoId: 'a3', incluir: true },
      { archivoId: 'a1', incluir: false },
    ]);
    await waitFor(() =>
      expect(screen.getByTestId('revision-guardado')).toHaveTextContent('Cambios guardados.'),
    );
  });

  it('elegir tipo en un archivo sin asignar lo marca solo y manda {docTipo, incluir}', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('raro.pdf');
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    await user.selectOptions(screen.getByLabelText('Elegir tipo para raro.pdf'), 'cedula');
    expect(screen.getByRole('checkbox', { name: 'Cargar raro.pdf' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar raro.pdf' })).toBeEnabled();
    await act(async () => {
      await vi.advanceTimersByTimeAsync(400);
    });
    expect(guardar.mock.calls[0]![1]).toEqual([{ archivoId: 'a2', docTipo: 'cedula', incluir: true }]);
  });

  it('asignar trámite a un archivo de la carpeta sin trámite lo pasa al grupo de ese trámite', async () => {
    const guardar = vi.fn(async (...[,]: [string, readonly unknown[]]) => [normalizarRevision({ id: 'L1', tramites: [{ instanceId: 't2', archivos: [it_({ archivoId: 'a4', nombre: 'huerfano.pdf', instanceId: 't2', docTipo: null, marcado: false, marcable: false, motivoCodigo: 'sin_tipo', ocrStatus: null })] }] })!.items.a4!]);
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('huerfano.pdf');
    const user = userEvent.setup();
    await user.selectOptions(screen.getByLabelText('Asignar huerfano.pdf a un trámite'), 't2');
    // optimista: sale de la carpeta sin trámite al instante
    await waitFor(() => expect(screen.queryByTestId('grupo-sin-tramite')).not.toBeInTheDocument());
    await waitFor(() => expect(guardar).toHaveBeenCalledTimes(1), { timeout: 2000 });
    expect(guardar.mock.calls[0]![1]).toEqual([{ archivoId: 'a4', instanceId: 't2' }]);
  });

  it('ante un 400 revierte, muestra el texto del servidor y no deja el botón en mal estado', async () => {
    const guardar = vi
      .fn()
      .mockRejectedValue(
        new ErrorCargaDocumentos(400, 'decision_no_marcable', 'Este documento no se puede marcar.'),
      );
    usar({ guardarDecisiones: guardar });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('soat.pdf');
    const user = userEvent.setup();
    await user.click(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' }));
    expect(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' })).toBeChecked();
    expect(
      await screen.findByText('Este documento no se puede marcar.', {}, { timeout: 2000 }),
    ).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' })).not.toBeChecked();
    expect(screen.getByTestId('revision-contador')).toHaveTextContent('1 de 4');
  });

  it('con 0 marcados el botón queda deshabilitado y se explica', async () => {
    const crudoSin = crudo({ tramites: [tramite(1, [it_({ archivoId: 'a1', marcado: false })])], sinAsignar: [] });
    usar({ obtenerRevision: async () => normalizarRevision(crudoSin)! });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('soat.pdf');
    expect(screen.getByRole('button', { name: 'Marca al menos un documento' })).toBeDisabled();
    expect(screen.queryByText(/No hay documentos marcados para cargar/)).toBeNull();
  });

  it('confirmar: guarda lo pendiente, llama a /confirmar y avisa; con 404 muestra un error claro', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    const confirmar = vi.fn().mockRejectedValueOnce(new ErrorCargaDocumentos(404, null, 'Not Found')).mockResolvedValue(undefined);
    usar({ guardarDecisiones: guardar, confirmarLote: confirmar });
    const p = props();
    render(<RevisionCargaModal {...p} />);
    await screen.findByText('soat.pdf');
    const user = userEvent.setup();
    await user.click(screen.getByRole('checkbox', { name: 'Cargar cedula.pdf' }));
    await user.click(screen.getByRole('button', { name: /Cargar 2 documentos/ }));
    expect(
      await screen.findByText(/La carga de documentos todavía no está disponible/),
    ).toBeInTheDocument();
    expect(guardar).toHaveBeenCalledTimes(1); // lo pendiente se guardó antes de confirmar
    expect(p.onConfirmado).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: /Cargar 2 documentos/ }));
    await waitFor(() => expect(p.onConfirmado).toHaveBeenCalledTimes(1));
    expect(confirmar).toHaveBeenLastCalledWith('L1', undefined);
  });

  it('Cancelar carga pide confirmación y luego cancela', async () => {
    usar({});
    const p = props();
    render(<RevisionCargaModal {...p} />);
    await screen.findByText('soat.pdf');
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Cancelar carga' }));
    const dlg = await screen.findByRole('dialog', { name: 'Cancelar la carga' });
    expect(p.onCancelar).not.toHaveBeenCalled();
    await user.click(within(dlg).getByRole('button', { name: 'Cancelar carga' }));
    await waitFor(() => expect(p.onCancelar).toHaveBeenCalledTimes(1));
  });

  it('con muchos trámites arranca plegado y se abre a demanda (sin pintar todas las filas)', async () => {
    const muchos = Array.from({ length: 30 }, (_, i) =>
      tramite(i + 1, [it_({ archivoId: `x${i}`, nombre: `doc${i}.pdf`, instanceId: `t${i + 1}` })]),
    );
    usar({
      obtenerRevision: async () => normalizarRevision(crudo({ tramites: muchos, sinAsignar: [] }))!,
    });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText('doc0.pdf');
    expect(screen.getAllByTestId('fila-archivo-revision')).toHaveLength(3);
    await userEvent.click(screen.getByRole('button', { name: 'Abrir todos' }));
    expect(screen.getAllByTestId('fila-archivo-revision')).toHaveLength(30);
  });
});

describe("RevisionCargaModal · «Faltan» cuenta solo los obligatorios", () => {
  const faltante = (docTipo: string, label: string, obligatorio: boolean) => ({
    docTipo,
    label,
    obligatorio,
    origen: "checklist",
    cargableEnLote: true,
    motivoNoCargable: null,
    sugerenciaNombreArchivo: `${docTipo}.pdf`,
    tieneOcr: true,
  });
  const conFaltantes = (faltantes: unknown[], archivos: unknown[]) => ({
    ...crudo(),
    tramites: [{ ...tramite(1, archivos), faltantes }],
    sinAsignar: [],
  });
  const cabecera = () =>
    within(screen.getByTestId("grupo-revision")).getByRole("heading", { level: 3 });

  it("un obligatorio y un opcional por cubrir: «Falta:» y solo nombra el obligatorio", async () => {
    usar({
      obtenerRevision: async () =>
        normalizarRevision(
          conFaltantes(
            [
              faltante("factura", "Factura de Venta", true),
              faltante("aduana", "Certificado de Aduana", false),
            ],
            [it_({ docTipo: "soat" })],
          ),
        )!,
    });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText("soat.pdf");
    expect(cabecera()).toHaveTextContent("Falta: Factura de Venta");
    expect(cabecera()).not.toHaveTextContent(/Aduana/);
  });

  it("cubierto el obligatorio y solo queda un opcional: «Completo» con check", async () => {
    usar({
      obtenerRevision: async () =>
        normalizarRevision(
          conFaltantes(
            [
              faltante("factura", "Factura de Venta", true),
              faltante("aduana", "Certificado de Aduana", false),
            ],
            [it_({ docTipo: "factura", nombre: "factura.pdf" })],
          ),
        )!,
    });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText("factura.pdf");
    expect(cabecera()).toHaveTextContent("Completo");
    expect(cabecera()).not.toHaveTextContent(/Falta/);
  });
  it("la cabecera del grupo usa el nombre del tipo del listado, nunca «MATRICULA NUEVA»", async () => {
    usar({
      obtenerRevision: async () =>
        normalizarRevision({
          ...crudo(),
          tramites: [{ ...tramite(1, [it_({ docTipo: "soat" })]), procedureId: "MATRICULA_NUEVA" }],
          sinAsignar: [],
        })!,
    });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText("soat.pdf");
    expect(cabecera()).toHaveTextContent("FT1-001 · ABC121 · Matrícula inicial");
    expect(cabecera()).not.toHaveTextContent(/MATRICULA/);
  });

  it("un archivo con «OCR válido» y mensaje «ok» no muestra ninguna línea de motivo", async () => {
    usar({
      obtenerRevision: async () =>
        normalizarRevision({
          ...crudo(),
          tramites: [
            tramite(1, [
              it_({
                docTipo: "soat",
                ocrStatus: "verified",
                ocr: { estado: "ok", ok: true, mensaje: "ok" },
              }),
            ]),
          ],
          sinAsignar: [],
        })!,
    });
    render(<RevisionCargaModal {...props()} />);
    await screen.findByText("soat.pdf");
    const fila = screen.getByTestId("fila-archivo-revision");
    expect(within(fila).getByText("OCR válido")).toBeInTheDocument();
    expect(within(fila).queryByText("ok")).toBeNull();
    expect(within(fila).queryByText(/OCR: coincide/)).toBeNull();
  });
});

describe('RevisionCargaModal · ajustes de usabilidad', () => {
  const conflicto = { adjuntoId: 'adj', nombreArchivo: 'aduana-vieja.pdf', esFlito: false, reemplazable: true };
  const tramiteCon = (n: number, archivos: unknown[], faltantes: unknown[] = []) => ({
    ...tramite(n, archivos),
    faltantes,
  });
  const falt = (docTipo: string, label: string, obligatorio = true) => ({
    docTipo, label, obligatorio, origen: 'checklist', cargableEnLote: true, motivoNoCargable: null, sugerenciaNombreArchivo: null, tieneOcr: false,
  });
  const montar = async (crudoX: unknown, f: Partial<FuenteCargaDocumentos> = {}) => {
    usar({ obtenerRevision: async () => normalizarRevision(crudoX)!, ...f });
    render(<RevisionCargaModal {...props()} />);
    await screen.findAllByTestId('fila-archivo-revision');
  };

  it('1 · un tipo «ya cargado» que no está entre las opciones muestra el nombre y no el código', async () => {
    // «aduana» ya está cargado en t1 (no es faltante ahí); otro trámite de la carga sí trae su etiqueta.
    const yaCargado = it_({
      archivoId: 'c1', nombre: 'aduana.pdf', docTipo: 'aduana', marcado: false, motivoCodigo: 'ya_cargado',
      motivo: 'Ya tiene este documento. Márcalo para reemplazarlo.', conflicto,
    });
    const t2 = { ...tramite(2, []), opcionesTipo: [...OPCIONES, { docTipo: 'aduana', label: 'Certificado de Aduana / Declaración de Importación', obligatorio: false, esBolsa: false }] };
    await montar({ id: 'L1', tramites: [tramiteCon(1, [yaCargado]), t2], sinAsignar: [] });
    const fila = screen.getByTestId('fila-archivo-revision');
    const select = within(fila).getByRole('combobox', { name: 'Elegir tipo para aduana.pdf' });
    // Nombre corto en la opción; el completo, en el tooltip del select.
    expect(within(select).getByRole('option', { name: 'Certificado de Aduana' })).toBeInTheDocument();
    expect(select).toHaveAttribute('title', 'Certificado de Aduana / Declaración de Importación');
    expect(within(select).queryByRole('option', { name: 'aduana' })).toBeNull();
    expect(within(fila).queryByText(/Tipo: aduana/)).toBeNull();
  });

  it('1 · sin etiqueta en ningún trámite usa un texto humano, nunca el código', async () => {
    const it1 = it_({ archivoId: 'c1', nombre: 'x.pdf', docTipo: 'tipo_raro_nuevo', marcado: false });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it1])], sinAsignar: [] });
    const select = within(screen.getByTestId('fila-archivo-revision')).getByRole('combobox', { name: 'Elegir tipo para x.pdf' });
    expect(within(select).getByRole('option', { name: 'Tipo Raro Nuevo' })).toBeInTheDocument();
  });

  it('2 · «Ya cargado»: una sola línea, botón «Reemplazar por este» y deshacer', async () => {
    const it1 = it_({ archivoId: 'c1', nombre: 'nuevo.pdf', docTipo: 'soat', marcado: false, motivoCodigo: 'ya_cargado', motivo: 'Ya tiene este documento. Márcalo para reemplazarlo.', conflicto });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it1])], sinAsignar: [] }, { guardarDecisiones: vi.fn().mockResolvedValue([]) });
    const fila = screen.getByTestId('fila-archivo-revision');
    expect(within(fila).getByText('Ya tiene “aduana-vieja.pdf”. Se conserva, salvo que lo reemplaces.')).toBeInTheDocument();
    expect(within(fila).queryByText(/Ya cargado:|Nuevo:|Márcalo para reemplazarlo|este no se carga/)).toBeNull();
    await userEvent.click(within(fila).getByRole('button', { name: 'Reemplazar por este' }));
    expect(within(fila).getByText('Se reemplazará “aduana-vieja.pdf” por este archivo.')).toBeInTheDocument();
    await userEvent.click(within(fila).getByRole('button', { name: 'Conservar el actual' }));
    expect(within(fila).getByText(/Se conserva, salvo que lo reemplaces/)).toBeInTheDocument();
  });

  it('2 · FLITO: texto que impide reemplazar y sin botón', async () => {
    const it1 = it_({ archivoId: 'c1', nombre: 'nuevo.pdf', marcado: false, marcable: false, motivoCodigo: 'ya_cargado_flito', motivo: 'Ya lo cargó otra persona o proceso primero y no se puede reemplazar.', conflicto: { ...conflicto, esFlito: true, reemplazable: false } });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it1])], sinAsignar: [] });
    const fila = screen.getByTestId('fila-archivo-revision');
    expect(within(fila).getByText(/Lo cargó FLITO y no se reemplaza/)).toBeInTheDocument();
    expect(within(fila).queryByRole('button', { name: /^(?!Ver ).*/ })).toBeNull();
  });

  it('3 · no repite el tipo bajo el nombre y deja el tamaño junto al nombre', async () => {
    await montar(crudo());
    const fila = screen.getAllByTestId('fila-archivo-revision')[0]!;
    expect(within(fila).queryByText(/Tipo:/)).toBeNull();
    expect(within(fila).getByText('2 KB')).toBeInTheDocument();
  });

  it('4 · «varios documentos» dice qué pasa y qué hacer', async () => {
    const it1 = it_({ archivoId: 'c1', nombre: 'v.pdf', marcado: false, motivoCodigo: 'ocr_varios_documentos', motivo: 'Este archivo parece traer varios documentos: revisa el tipo.' });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it1])], sinAsignar: [] });
    expect(screen.getByText('Parece traer varios documentos en un PDF. Ábrelo con «Ver» y confirma el tipo a la derecha antes de marcarlo.')).toBeInTheDocument();
  });

  it('5 · tres cifras (y «Ya cargados» solo si hay)', async () => {
    await montar(crudo());
    const r = screen.getByTestId('revision-resumen');
    expect(within(r).getByText('Archivos')).toBeInTheDocument();
    expect(within(r).getByText('Para cargar')).toBeInTheDocument();
    expect(within(r).getByText('Por revisar')).toBeInTheDocument();
    for (const t of ['Marcados', 'Desmarcados', 'Ya cargados', 'Trámites con marcados', 'Con error', 'Reemplazos']) expect(within(r).queryByText(t)).toBeNull();
  });

  it('5 · «Sin asignar» y «Con error» aparecen solo si hay, con tono de aviso', async () => {
    await montar(crudo());
    expect(within(screen.getByTestId('revision-resumen')).getByText('Sin asignar')).toBeInTheDocument();
  });

  it('5 · «Con error» aparece con error', async () => {
    const err = it_({ archivoId: 'e1', nombre: 'e.pdf', marcado: false, marcable: false, esError: true, motivoCodigo: 'archivo_corrupto' });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [err])], sinAsignar: [] });
    const r = screen.getByTestId('revision-resumen');
    expect(within(r).getByText('Con error').nextElementSibling).toHaveTextContent('1');
    expect(within(r).queryByText('Sin asignar')).toBeNull();
  });

  it('5 · «Ya cargados» aparece cuando hay conflictos', async () => {
    const it1 = it_({ archivoId: 'c1', nombre: 'n.pdf', marcado: false, motivoCodigo: 'ya_cargado', conflicto });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it1])], sinAsignar: [] });
    expect(within(screen.getByTestId('revision-resumen')).getByText('Ya cargados')).toBeInTheDocument();
  });

  it('6 · con 0 marcados no hay párrafo repetido y el botón dice «Marca al menos un documento»', async () => {
    await montar({ id: 'L1', tramites: [tramiteCon(1, [it_({ archivoId: 'a1', marcado: false })], [falt('soat', 'SOAT')])], sinAsignar: [] });
    expect(screen.queryByText(/No hay documentos marcados para cargar/)).toBeNull();
    expect(screen.getByRole('button', { name: 'Marca al menos un documento' })).toBeDisabled();
    expect(screen.queryByRole('button', { name: /Cargar 0 documentos/ })).toBeNull();
  });

  it('7 · cabecera: ya estaba completo, completo con lo marcado y falta', async () => {
    const completoAntes = tramiteCon(1, [it_({ archivoId: 'a1', marcado: false }), it_({ archivoId: 'a2', nombre: 'b.pdf', marcado: false })]);
    const completaConMarcado = tramiteCon(2, [it_({ archivoId: 'a3', nombre: 'c.pdf', instanceId: 't2', marcado: true })], [falt('soat', 'SOAT')]);
    const falta = tramiteCon(3, [it_({ archivoId: 'a4', nombre: 'd.pdf', instanceId: 't3', marcado: false })], [falt('soat', 'SOAT')]);
    await montar({ id: 'L1', tramites: [completoAntes, completaConMarcado, falta], sinAsignar: [] });
    const [g1, g2, g3] = screen.getAllByTestId('grupo-revision');
    expect(g1).toHaveTextContent('0 de 2 marcados · Ya tiene todo lo obligatorio · estos documentos son extra');
    expect(g1).not.toHaveTextContent('✓');
    expect(g2).toHaveTextContent('1 de 1 marcado · Completo');
    expect(g2).not.toHaveTextContent('Ya tiene todo lo obligatorio');
    expect(g3).toHaveTextContent('Falta: SOAT');
  });

  it('8 · «Marcar todos» marca solo lo marcable, fuera del botón del grupo y con el trámite en el aria-label', async () => {
    const guardar = vi.fn().mockResolvedValue([]);
    const normal1 = it_({ archivoId: 'n1', nombre: 'n1.pdf', marcado: false });
    const normal2 = it_({ archivoId: 'n2', nombre: 'n2.pdf', docTipo: 'cedula', marcado: false });
    const ya = it_({ archivoId: 'y1', nombre: 'y1.pdf', marcado: false, motivoCodigo: 'ya_cargado', conflicto });
    const flito = it_({ archivoId: 'f1', nombre: 'f1.pdf', marcado: false, marcable: false, motivoCodigo: 'ya_cargado_flito', conflicto: { ...conflicto, esFlito: true, reemplazable: false } });
    const sinTipo = it_({ archivoId: 's1', nombre: 's1.pdf', docTipo: null, marcado: false, marcable: false, motivoCodigo: 'sin_tipo' });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [normal1, normal2, ya, flito, sinTipo], [falt('soat', 'SOAT')])], sinAsignar: [] }, { guardarDecisiones: guardar });
    const grupo = screen.getByTestId('grupo-revision');
    const boton = within(grupo).getByRole('button', { name: 'Marcar todos los documentos de FT1-001 · ABC121' });
    expect(boton.closest('[aria-expanded]')).toBeNull();
    expect(within(grupo).getByRole('button', { expanded: true }).contains(boton)).toBe(false);
    await userEvent.click(boton);
    expect(screen.getByRole('checkbox', { name: 'Cargar n1.pdf' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar n2.pdf' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar y1.pdf' })).not.toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar f1.pdf' })).not.toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar s1.pdf' })).not.toBeChecked();
    await userEvent.click(within(grupo).getByRole('button', { name: 'Desmarcar todos los documentos de FT1-001 · ABC121' }));
    expect(screen.getByRole('checkbox', { name: 'Cargar n1.pdf' })).not.toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar n2.pdf' })).not.toBeChecked();
  });

  it('8 · lo dudoso no se marca en bloque y se avisa «N por revisar uno a uno»', async () => {
    const normal = it_({ archivoId: 'n1', nombre: 'n1.pdf', marcado: false });
    const varios = it_({ archivoId: 'v1', nombre: 'v1.pdf', docTipo: 'cedula', marcado: false, motivoCodigo: 'ocr_varios_documentos' });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [normal, varios], [falt('soat', 'SOAT')])], sinAsignar: [] });
    expect(screen.getByTestId('por-revisar-grupo')).toHaveTextContent('1 por revisar uno a uno');
    await userEvent.click(screen.getByTestId('marcar-todos-grupo'));
    expect(screen.getByRole('checkbox', { name: 'Cargar n1.pdf' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Cargar v1.pdf' })).not.toBeChecked();
  });

  it('8 · si todo el grupo es dudoso, solo se dice «N por revisar uno a uno»', async () => {
    const a = it_({ archivoId: 'v1', nombre: 'v1.pdf', marcado: false, motivoCodigo: 'ocr_varios_documentos' });
    const b = it_({ archivoId: 'v2', nombre: 'v2.pdf', docTipo: 'cedula', marcado: false, motivoCodigo: 'ocr_no_coincide' });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [a, b], [falt('soat', 'SOAT')])], sinAsignar: [] });
    expect(screen.queryByTestId('marcar-todos-grupo')).toBeNull();
    expect(screen.getByTestId('por-revisar-grupo')).toHaveTextContent('2 por revisar uno a uno');
  });

  it('4 · avisa si el nombre no coincide con el tipo y se actualiza al cambiar el selector', async () => {
    const f = it_({ archivoId: 'x1', nombre: 'cedula.pdf', docTipo: 'soat', marcado: false });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [f], [falt('soat', 'SOAT')])], sinAsignar: [] });
    expect(screen.getByTestId('aviso-nombre-tipo')).toHaveTextContent('El nombre no coincide con el tipo elegido.');
    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Elegir tipo para cedula.pdf' }), 'cedula');
    expect(screen.queryByTestId('aviso-nombre-tipo')).toBeNull();
  });

  it('8 · sin archivos marcables no se ofrece «Marcar todos»', async () => {
    const ya = it_({ archivoId: 'y1', nombre: 'y1.pdf', marcado: false, motivoCodigo: 'ya_cargado', conflicto });
    await montar({ id: 'L1', tramites: [tramiteCon(1, [ya])], sinAsignar: [] });
    expect(screen.queryByTestId('marcar-todos-grupo')).toBeNull();
  });
});
