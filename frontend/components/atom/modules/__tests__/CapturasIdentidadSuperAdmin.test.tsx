/**
 * HU #14952 — Visor de capturas del certificado (solo Super Admin).
 * AC1 éxito · AC2 sin imágenes · AC3 parcial · AC4 error con reintento · AC5 oculto para otros roles.
 */
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';

const mocks = vi.hoisted(() => ({
  getProviderImage: vi.fn(),
  getPrevalidacionDetail: vi.fn(),
  esSuperAdmin: true,
}));

vi.mock('@/lib/api/manual-review-client', () => ({ getProviderImage: mocks.getProviderImage }));
vi.mock('@/lib/api/tramites-client', () => ({
  tramitesClient: { getPrevalidacionDetail: mocks.getPrevalidacionDetail },
}));
vi.mock('@/lib/api/client', () => ({ getToken: () => 'tok' }));
vi.mock('@/lib/auth/jwt', () => ({
  decodeJwtPayload: () => ({}),
  isSuperAdmin: () => mocks.esSuperAdmin,
}));

import { CapturasIdentidadSuperAdmin } from '../CapturasIdentidadSuperAdmin';
import type { IdentityImagesStatus } from '@/lib/api/types/procedure-runtime';

const TODAS: IdentityImagesStatus = { rostro: 'disponible', anverso: 'disponible', reverso: 'disponible', firma: 'disponible' };
const NINGUNA: IdentityImagesStatus = { rostro: 'no_devuelta', anverso: 'no_devuelta', reverso: 'no_devuelta', firma: 'no_devuelta' };

beforeEach(() => {
  mocks.esSuperAdmin = true;
  mocks.getProviderImage.mockReset().mockResolvedValue(new Blob(['x'], { type: 'image/jpeg' }));
  mocks.getPrevalidacionDetail.mockReset();
  URL.createObjectURL = vi.fn(() => 'blob:fake');
  URL.revokeObjectURL = vi.fn();
});
afterEach(() => vi.restoreAllMocks());

describe('CapturasIdentidadSuperAdmin', () => {
  it('AC1: muestra las cuatro capturas y las pide con fetch autenticado', async () => {
    render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={TODAS} />);
    expect(await screen.findByAltText('fotografía de rostro')).toBeInTheDocument();
    expect(screen.getByAltText('documento anverso')).toBeInTheDocument();
    expect(screen.getByAltText('documento reverso')).toBeInTheDocument();
    expect(screen.getByAltText('firma')).toBeInTheDocument();
    expect(mocks.getProviderImage).toHaveBeenCalledTimes(4);
  });

  it('AC2 (mejora Épica #14914): sin ninguna foto el recuadro no se muestra ni pide imágenes', () => {
    const { container } = render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={NINGUNA} />);
    expect(container).toBeEmptyDOMElement();
    expect(screen.queryByText('Capturas del certificado')).toBeNull();
    expect(mocks.getProviderImage).not.toHaveBeenCalled();
  });

  it('AC3 (mejora Épica #14914): parcial — solo se ven las que llegaron, sin tarjeta para la faltante', async () => {
    render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={{ ...TODAS, reverso: 'no_devuelta' }} />);
    expect(await screen.findByAltText('fotografía de rostro')).toBeInTheDocument();
    expect(screen.queryByText('El certificado no trae esta captura.')).toBeNull();
    expect(screen.queryByText('Documento (reverso)')).toBeNull();
    expect(screen.getAllByRole('listitem')).toHaveLength(3);
    expect(mocks.getProviderImage).toHaveBeenCalledTimes(3);
  });

  it('AC4: error de carga muestra mensaje y Reintentar recupera la imagen', async () => {
    mocks.getProviderImage.mockRejectedValueOnce(new Error('boom'));
    render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={{ ...NINGUNA, rostro: 'disponible' }} />);
    expect(await screen.findByText('No se pudo cargar la imagen.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /reintentar/i }));
    expect(await screen.findByAltText('fotografía de rostro')).toBeInTheDocument();
  });

  it('AC4: un archivo que el navegador no puede pintar también muestra el aviso con Reintentar', async () => {
    render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={{ ...NINGUNA, firma: 'disponible' }} />);
    fireEvent.error(await screen.findByAltText('firma'));
    expect(await screen.findByText('No se pudo cargar la imagen.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /reintentar firma/i })).toBeInTheDocument();
  });

  it('sin imagenes consulta el detalle (dispara el backfill) y luego pinta', async () => {
    mocks.getPrevalidacionDetail.mockResolvedValue({ imagenes: { ...NINGUNA, firma: 'disponible' } });
    const { container } = render(<CapturasIdentidadSuperAdmin validationId="v1" tenantId="t1" />);
    // Mientras consulta todavía no hay fotos: no se pinta el recuadro.
    expect(container).toBeEmptyDOMElement();
    expect(await screen.findByAltText('firma')).toBeInTheDocument();
    expect(mocks.getPrevalidacionDetail).toHaveBeenCalledWith('v1', 't1');
  });

  it('error del detalle ofrece Reintentar', async () => {
    mocks.getPrevalidacionDetail.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ imagenes: TODAS });
    render(<CapturasIdentidadSuperAdmin validationId="v1" />);
    await userEvent.click(await screen.findByRole('button', { name: /reintentar/i }));
    await waitFor(() => expect(screen.getByAltText('firma')).toBeInTheDocument());
  });

  it('AC5: no se renderiza para roles que no son Super Admin', () => {
    mocks.esSuperAdmin = false;
    const { container } = render(<CapturasIdentidadSuperAdmin validationId="v1" imagenes={TODAS} />);
    expect(container).toBeEmptyDOMElement();
    expect(mocks.getProviderImage).not.toHaveBeenCalled();
    expect(mocks.getPrevalidacionDetail).not.toHaveBeenCalled();
  });
});
