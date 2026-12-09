// Épica #14781 — estados del botón «Descargar PDF» del tracking y de su panel.
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { ApiError } from '@/lib/api/types';
import { TramitesApiError } from '@/lib/api/tramites-client';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { BotonDescargarPdf } from '../BotonDescargarPdf';
import { TimelineTrackPanel } from '@/components/operacion/detalle/TimelineTrackPanel';

describe('BotonDescargarPdf — espera del kit (cargando)', () => {
  it('mientras genera usa el girador del kit, sin la nube, y conserva el foco', async () => {
    let resolver: () => void = () => {};
    const { container } = render(<BotonDescargarPdf onDescargar={() => new Promise<string>((r) => (resolver = () => r('a.pdf')))} />);
    const boton = screen.getByRole('button', { name: /descargar pdf/i });
    const nubeAntes = boton.querySelectorAll('svg').length;
    await userEvent.click(boton);
    expect(boton).toHaveAttribute('aria-busy', 'true');
    expect(boton.querySelector('[data-parte="girador"]')).not.toBeNull();
    expect(boton.querySelectorAll('svg').length).toBe(nubeAntes); // girador en lugar de la nube: un solo ícono
    expect(boton).toHaveFocus();
    resolver();
    await screen.findByText('Descarga iniciada: a.pdf');
    expect(boton.querySelector('[data-parte="girador"]')).toBeNull();
    expect(container).toBeTruthy();
  });

  it('con aviso a la izquierda el aviso queda en la misma fila, antes del botón', async () => {
    render(<BotonDescargarPdf aviso="izquierda" onDescargar={vi.fn().mockRejectedValue(new Error('Sin alcance.'))} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    const alerta = await screen.findByRole('alert');
    const fila = alerta.parentElement!;
    expect(fila.className).toContain('flex-row-reverse');
    expect(fila).toContainElement(screen.getByRole('button', { name: /descargar pdf/i }));
  });
});

describe('BotonDescargarPdf — foco y clic repetido (BREGUET)', () => {
  it('mientras genera el foco se queda en el botón y un segundo clic no pide otro PDF', async () => {
    let resolver: () => void = () => {};
    const onDescargar = vi.fn(() => new Promise<string>((r) => (resolver = () => r('a.pdf'))));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    const boton = screen.getByRole('button', { name: /descargar pdf/i });
    await userEvent.click(boton);
    expect(boton).not.toBeDisabled();
    expect(boton).toHaveFocus();
    await userEvent.click(boton);
    expect(onDescargar).toHaveBeenCalledTimes(1);
    resolver();
    expect(await screen.findByText('Descarga iniciada: a.pdf')).toBeInTheDocument();
    await userEvent.click(boton);
    expect(onDescargar).toHaveBeenCalledTimes(2);
  });
});

describe('BotonDescargarPdf — 403 sin texto del servidor', () => {
  const pulsar = async (error: unknown) => {
    render(<BotonDescargarPdf onDescargar={vi.fn().mockRejectedValue(error)} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    return screen.findByRole('alert');
  };

  it('403 del middleware de permisos ({code, message}, sin detail) → «No tienes permiso…» (ApiError y TramitesApiError)', async () => {
    expect(await pulsar(new ApiError(403, 'No se pudo completar la solicitud. Inténtalo de nuevo.', { code: 'FORBIDDEN', message: 'Permisos insuficientes' })))
      .toHaveTextContent('No tienes permiso para descargar este PDF.');
    cleanup();
    expect(await pulsar(new TramitesApiError(403, 'No se pudo completar la solicitud. Revisa los datos e inténtalo de nuevo.', null)))
      .toHaveTextContent('No tienes permiso para descargar este PDF.');
  });

  it('403 CON detail (alcance, familia, compañía) sale tal cual: no se pisa', async () => {
    const familia = 'Tu compañía no tiene habilitada esta familia de trámites.';
    expect(await pulsar(new TramitesApiError(403, familia, { detail: familia }))).toHaveTextContent(familia);
    cleanup();
    const tenant = 'El usuario autenticado no tiene una compañía asignada.';
    expect(await pulsar(new ApiError(403, tenant, { detail: tenant }))).toHaveTextContent(tenant);
  });

  it('otro estado sin detail (500) conserva el mensaje del cliente', async () => {
    expect(await pulsar(new ApiError(500, 'No se pudo completar la solicitud. Inténtalo de nuevo.', null)))
      .toHaveTextContent('No se pudo completar la solicitud. Inténtalo de nuevo.');
  });
});

describe('BotonDescargarPdf', () => {
  it('muestra «Generando PDF del tracking…» (botón deshabilitado) y luego «Descarga iniciada»', async () => {
    let resolver: () => void = () => {};
    const onDescargar = vi.fn(() => new Promise<string>((r) => (resolver = () => r('tracking-FT1-1.pdf'))));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    expect(screen.getByRole('button', { name: /descargar pdf/i })).toHaveAttribute('aria-disabled', 'true');
    expect(screen.getByRole('status')).toHaveTextContent('Generando PDF del tracking…');
    resolver();
    expect(await screen.findByText('Descarga iniciada: tracking-FT1-1.pdf')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('un fallo muestra el texto del servidor en role="alert" y NUNCA «Descarga iniciada»', async () => {
    const onDescargar = vi
      .fn()
      .mockRejectedValue(new Error('No puedes descargar el tracking de este trámite: está fuera de tu alcance.'));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No puedes descargar el tracking de este trámite: está fuera de tu alcance.',
    );
    expect(screen.queryByText(/Descarga iniciada/)).toBeNull();
    expect(screen.getByRole('button', { name: /descargar pdf/i })).toBeEnabled();
  });
});

describe('BotonDescargarPdf — corte de red', () => {
  it('un TypeError («Failed to fetch») se traduce a un texto en español, sin técnica', async () => {
    const onDescargar = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    const alerta = await screen.findByRole('alert');
    expect(alerta).toHaveTextContent('No se pudo generar el PDF del tracking: no hay conexión con el servidor.');
    expect(alerta).not.toHaveTextContent(/Failed to fetch/);
  });
});

describe('BotonDescargarPdf — falso positivo de red', () => {
  it('un TypeError de programación NO se disfraza de «sin conexión»: sale su mensaje real', async () => {
    const onDescargar = vi.fn().mockRejectedValue(new TypeError("Cannot read properties of undefined (reading 'blob')"));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    const alerta = await screen.findByRole('alert');
    expect(alerta).not.toHaveTextContent(/no hay conexión con el servidor/);
    expect(alerta).toHaveTextContent(/Cannot read properties of undefined/);
  });

  it.each(['Load failed', 'NetworkError when attempting to fetch resource.'])('«%s» (Safari/Firefox) sí es corte de red', async (msg) => {
    const onDescargar = vi.fn().mockRejectedValue(new TypeError(msg));
    render(<BotonDescargarPdf onDescargar={onDescargar} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    expect(await screen.findByRole('alert')).toHaveTextContent('no hay conexión con el servidor');
  });
});

describe('TimelineTrackPanel — PDF', () => {
  it('sin onDescargarPdf no hay botón; con él aparece en la cabecera, también sin eventos', async () => {
    const { rerender } = render(<TimelineTrackPanel title="Línea de tiempo" nodes={[]} />);
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
    const onDescargarPdf = vi.fn().mockResolvedValue(undefined);
    rerender(<TimelineTrackPanel title="Línea de tiempo" nodes={[]} onDescargarPdf={onDescargarPdf} />);
    await userEvent.click(screen.getByRole('button', { name: /descargar pdf/i }));
    await waitFor(() => expect(onDescargarPdf).toHaveBeenCalledTimes(1));
  });

  it('si el tracking no cargó informa el motivo y no ofrece el botón', () => {
    render(
      <TimelineTrackPanel
        title="Línea de tiempo"
        nodes={[]}
        motivoSinDescarga="No se ofrece descarga exitosa: el tracking no cargó en pantalla."
      />,
    );
    expect(screen.queryByRole('button', { name: /descargar pdf/i })).toBeNull();
    expect(screen.getByText(/el tracking no cargó en pantalla/)).toBeInTheDocument();
  });
});
