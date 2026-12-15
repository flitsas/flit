import { afterEach, describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { BotonCargarDocumentos } from '../BotonCargarDocumentos';
import { fuenteSimulada, usarFuenteCargaDocumentos } from '@/lib/tramites/carga-documentos/fuente';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';

const t = (i: number, estado = 'borrador', tenantId = 'A'): TramiteMarcado => ({
  id: `i-${i}`, referenceNumber: `TR-${i}`, placa: null, estado, tenantId, companiaNombre: `Cía ${tenantId}`, tipoNombre: null,
});

afterEach(() => usarFuenteCargaDocumentos(fuenteSimulada));

describe('BotonCargarDocumentos (HU 5.1)', () => {
  it('con borradores marcados: habilitado y abre la ventana normal', async () => {
    const user = userEvent.setup();
    render(<BotonCargarDocumentos marcados={[t(1), t(2), t(3), t(4)]} esSuperAdmin={false} />);
    const boton = screen.getByRole('button', { name: 'Cargar documentos' });
    expect(boton).toBeEnabled();
    await user.click(boton);
    expect(screen.getByRole('dialog', { name: 'Cargar documentos · 4 trámites' })).toBeInTheDocument();
  });

  it('sin elegibles: deshabilitado con su motivo accesible', () => {
    render(<BotonCargarDocumentos marcados={[t(1, 'preparado')]} esSuperAdmin={false} />);
    const boton = screen.getByRole('button', { name: /Cargar documentos/ });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAccessibleDescription('Solo se pueden cargar documentos en borradores y trámites en subsanación.');
  });

  it('sin selección: deshabilitado', () => {
    render(<BotonCargarDocumentos marcados={[]} esSuperAdmin={false} />);
    expect(screen.getByRole('button', { name: /Cargar documentos/ })).toBeDisabled();
  });

  it('101 elegibles: el botón cuenta 100 y la ventana avisa el máximo', async () => {
    const user = userEvent.setup();
    render(<BotonCargarDocumentos marcados={Array.from({ length: 101 }, (_, i) => t(i))} esSuperAdmin={false} />);
    await user.click(screen.getByRole('button', { name: 'Cargar documentos (100)' }));
    expect(screen.getByRole('dialog', { name: 'Cargar documentos · 100 trámites' })).toBeInTheDocument();
    expect(screen.getByText(/Máximo 100 trámites por carga/)).toBeInTheDocument();
  });

  it('Super Admin con varias compañías: deshabilitado con «Elige una compañía»', () => {
    render(<BotonCargarDocumentos marcados={[t(1, 'borrador', 'A'), t(2, 'borrador', 'B')]} esSuperAdmin />);
    const boton = screen.getByRole('button', { name: /Cargar documentos/ });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAccessibleDescription(/Elige una compañía/);
  });

  it('Super Admin con una sola compañía: la ventana la muestra', async () => {
    const user = userEvent.setup();
    render(<BotonCargarDocumentos marcados={[t(1, 'borrador', 'A')]} esSuperAdmin />);
    await user.click(screen.getByRole('button', { name: 'Cargar documentos' }));
    expect(screen.getByText('Compañía: Cía A')).toBeInTheDocument();
  });
});
