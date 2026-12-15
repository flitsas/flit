import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BotonCargarLicencias } from '../BotonCargarLicencias';
import { fuenteSimulada, usarFuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente';
import type { FuenteLicenciasOt } from '@/lib/tramites/carga-documentos/fuente-licencias';
import { ErrorCargaDocumentos } from '@/lib/tramites/carga-documentos/zip';
import { normalizarLote } from '@/lib/tramites/carga-documentos/lote';
import type { TramiteLicencia } from '@/lib/tramites/carga-documentos/licencias';

const t = (i: number, estado = 'entregado'): TramiteLicencia => ({ id: `i-${i}`, referenceNumber: `FT-${i}`, placa: `AAA${100 + i}`, vin: `VIN${i}`, estado });
const base = { contador: 0, resolver: vi.fn().mockResolvedValue([]), quipux: false, onTerminado: vi.fn() };
const pdf = (n: string) => new File([new Uint8Array(10)], n, { type: 'application/pdf' });

afterEach(() => usarFuenteLicenciasOt(fuenteSimulada as FuenteLicenciasOt));

describe('Botón «Cargar licencias» (HU #15067)', () => {
  it('con Entregados o Aprobados marcados: habilitado y abre la ventana normal con el título', async () => {
    render(<BotonCargarLicencias {...base} contador={3} marcadosConocidos={[t(1), t(2, 'aprobado'), t(3)]} />);
    const boton = screen.getByRole('button', { name: 'Cargar licencias' });
    expect(boton).toBeEnabled();
    await userEvent.click(boton);
    expect(screen.getByRole('dialog', { name: 'Cargar licencias · 3 trámites' })).toBeInTheDocument();
  });

  it('mezcla: «Cargar licencias (2 de 3)» y la ventana avisa lo que no entra', async () => {
    render(<BotonCargarLicencias {...base} contador={3} marcadosConocidos={[t(1), t(2), t(3, 'rechazado')]} />);
    await userEvent.click(screen.getByRole('button', { name: 'Cargar licencias (2 de 3)' }));
    expect(screen.getByRole('dialog', { name: 'Cargar licencias · 2 trámites' })).toBeInTheDocument();
    expect(screen.getByText('1 trámite no entra: solo se cargan licencias en trámites Entregados o Aprobados.')).toBeInTheDocument();
  });

  it('ninguno Entregado/Aprobado: deshabilitado con el motivo VISIBLE y accesible', () => {
    render(<BotonCargarLicencias {...base} contador={2} marcadosConocidos={[t(1, 'asignado'), t(2, 'rechazado')]} />);
    const boton = screen.getByRole('button', { name: /Cargar licencias/ });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAccessibleDescription('Solo se cargan licencias en trámites Entregados o Aprobados.');
    expect(screen.getByText('Solo se cargan licencias en trámites Entregados o Aprobados.')).toBeVisible();
  });

  it('OT con Quipux: deshabilitado con «Tu organismo radica con Quipux…» aunque haya elegibles', () => {
    render(<BotonCargarLicencias {...base} contador={1} marcadosConocidos={[t(1)]} quipux />);
    const boton = screen.getByRole('button', { name: /Cargar licencias/ });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAccessibleDescription('Tu organismo radica con Quipux: aquí no se cargan licencias.');
    expect(screen.getByText('Tu organismo radica con Quipux: aquí no se cargan licencias.')).toBeVisible();
  });

  it('«todos del filtro» (no se conocen las filas): habilitado, resuelve al pulsar y respeta el tope de 100', async () => {
    const resolver = vi.fn().mockResolvedValue(Array.from({ length: 120 }, (_, i) => t(i)));
    render(<BotonCargarLicencias {...base} contador={500} marcadosConocidos={null} resolver={resolver} />);
    await userEvent.click(screen.getByRole('button', { name: 'Cargar licencias' }));
    expect(await screen.findByRole('dialog', { name: 'Cargar licencias · 100 trámites' })).toBeInTheDocument();
    expect(screen.getByText('Entran los primeros 100; el resto quedó marcado en la bandeja.')).toBeInTheDocument();
    expect(resolver).toHaveBeenCalledTimes(1);
  });

  it('si no se pueden resolver los marcados, lo dice y deja reintentar', async () => {
    const resolver = vi.fn().mockRejectedValueOnce(new Error('x')).mockResolvedValue([t(1)]);
    render(<BotonCargarLicencias {...base} contador={5} marcadosConocidos={null} resolver={resolver} />);
    await userEvent.click(screen.getByRole('button', { name: 'Cargar licencias' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No se pudo preparar la carga. Inténtalo de nuevo.');
    await userEvent.click(screen.getByRole('button', { name: 'Cargar licencias' }));
    expect(await screen.findByRole('dialog', { name: 'Cargar licencias · 1 trámite' })).toBeInTheDocument();
  });
});

describe('Ventana «Cargar licencias» (HU #15067)', () => {
  const abrir = async (extra: Partial<FuenteLicenciasOt> = {}, marcados = [t(1), t(2)]) => {
    const fuente: FuenteLicenciasOt = {
      ...(fuenteSimulada as FuenteLicenciasOt),
      crearLote: vi.fn().mockResolvedValue({ id: 'L9', maxZipMb: null, lote: normalizarLote({ id: 'L9', estado: 'subiendo', tipo: 'licencias_ot' }), noDisponibles: [], repetido: false }),
      subirArchivo: vi.fn().mockResolvedValue(undefined),
      iniciarLote: vi.fn().mockResolvedValue(undefined),
      ...extra,
    };
    usarFuenteLicenciasOt(fuente);
    render(<BotonCargarLicencias {...base} contador={marcados.length} marcadosConocidos={marcados} organismoId="ORG-1" />);
    await userEvent.click(screen.getByRole('button', { name: 'Cargar licencias' }));
    return { fuente, dialogo: screen.getByRole('dialog') };
  };
  const subir = (...nombres: string[]) => userEvent.upload(screen.getByTestId('input-licencias'), nombres.map(pdf));

  it('una sola zona general, ayuda en una línea, lista de trámites y «Analizar» apagado sin archivos', async () => {
    await abrir();
    expect(screen.getByText(/Suelta las licencias en PDF \(máx\. 20 MB\)/)).toBeInTheDocument();
    expect(screen.getAllByTestId('zona-licencias')).toHaveLength(1);
    expect(screen.queryByRole('tab')).toBeNull();
    const analizar = screen.getByRole('button', { name: 'Analizar licencias' });
    expect(analizar).toBeDisabled();
    expect(analizar).toHaveAccessibleDescription('Añade al menos una licencia.');
    const lista = screen.getByTestId('tramites-licencias');
    expect(within(lista).getByText('FT-1')).toBeInTheDocument();
    expect(within(lista).getByText('VIN2')).toBeInTheDocument();
  });

  it('solo PDF: lo demás se rechaza con su texto (role alert) sin frenar al resto', async () => {
    await abrir();
    await userEvent.upload(screen.getByTestId('input-licencias'), [pdf('a.pdf'), new File(['x'], 'foto.jpg', { type: 'image/jpeg' })], { applyAccept: false });
    expect(screen.getByRole('alert')).toHaveTextContent('foto.jpg: solo se admite PDF.');
    expect(screen.getByText('a.pdf')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Analizar licencias' })).toBeEnabled();
    await userEvent.click(screen.getByRole('button', { name: 'Quitar a.pdf' }));
    expect(screen.getByRole('button', { name: 'Analizar licencias' })).toBeDisabled();
  });

  it('Analizar: crea el lote con los trámites, sube cada PDF (sin trámite por archivo), inicia y entrega el lote', async () => {
    const { fuente } = await abrir();
    await subir('a.pdf', 'b.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Analizar licencias' }));
    await waitFor(() => expect(fuente.iniciarLote).toHaveBeenCalledWith('L9', 'ORG-1'));
    expect(fuente.crearLote).toHaveBeenCalledWith(['i-1', 'i-2'], expect.any(String), 'ORG-1');
    expect(fuente.subirArchivo).toHaveBeenCalledTimes(2);
    await waitFor(() => expect(screen.queryByRole('dialog', { name: /Cargar licencias/ })).toBeNull());
  });

  it('409 lote_activo: mensaje claro con «Retomar» y «Cancelar y empezar de nuevo»', async () => {
    const crearLote = vi.fn().mockRejectedValue(new ErrorCargaDocumentos(409, 'lote_activo', 'x', 'L-previo'));
    const obtenerLote = vi.fn().mockResolvedValue(normalizarLote({ id: 'L-previo', estado: 'listo_revision', tipo: 'licencias_ot' }));
    await abrir({ crearLote, obtenerLote });
    await subir('a.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Analizar licencias' }));
    const aviso = await screen.findByTestId('aviso-lote-activo');
    expect(aviso).toHaveTextContent('Ya tienes una carga en curso');
    expect(within(aviso).getByRole('button', { name: 'Retomar' })).toBeInTheDocument();
    expect(within(aviso).getByRole('button', { name: 'Cancelar y empezar de nuevo' })).toBeInTheDocument();
    await userEvent.click(within(aviso).getByRole('button', { name: 'Retomar' }));
    await waitFor(() => expect(obtenerLote).toHaveBeenCalledWith('L-previo', undefined, 'ORG-1'));
  });

  it('Quipux (403 QUIPUX_READONLY) se explica y no ofrece reintentar', async () => {
    const crearLote = vi.fn().mockRejectedValue(new ErrorCargaDocumentos(403, 'QUIPUX_READONLY', 'x'));
    await abrir({ crearLote });
    await subir('a.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Analizar licencias' }));
    expect(await screen.findByText('Tu organismo radica con Quipux: aquí no se cargan licencias.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reintentar' })).toBeNull();
  });

  it('error de red: texto claro y «Reintentar»', async () => {
    const crearLote = vi.fn().mockRejectedValue(new ErrorCargaDocumentos(0, null, 'Sin conexión'));
    await abrir({ crearLote });
    await subir('a.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Analizar licencias' }));
    expect(await screen.findByText('No se pudo subir los documentos. Revisa tu conexión e inténtalo de nuevo.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();
  });

  it('cerrar con archivos pide confirmar; sin archivos cierra directo', async () => {
    await abrir();
    await subir('a.pdf');
    await userEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
    expect(screen.getByText('Si sales, se descartan los archivos que añadiste. ¿Salir?')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Seguir aquí' }));
    await userEvent.click(screen.getByRole('button', { name: 'Quitar a.pdf' }));
    await userEvent.click(screen.getByRole('button', { name: 'Cancelar' }));
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });
});
