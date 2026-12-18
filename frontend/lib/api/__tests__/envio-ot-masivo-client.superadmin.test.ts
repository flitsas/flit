import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { envioOtMasivoClient } from '@/lib/api/envio-ot-masivo-client';
import { setActiveTramitesTenant } from '@/lib/api/tramites-client';
import { TOKEN_STORAGE_KEY } from '@/lib/auth/jwt';

/**
 * HU #14910 AC9 — el cambio masivo no debe mandar X-Tenant-Id: si el SuperAdmin lleva el tenant
 * del JWT o el activo, el middleware lo acota y los trámites de otra compañía (p. ej. TESLA) salen
 * `no_encontrado`. Mismo patrón que consolidados / Validación de Identidad (`ALL_TENANTS`).
 */

const TENANT_JWT = '22222222-2222-2222-2222-222222222222';
const TENANT_ACTIVO = '33333333-3333-3333-3333-333333333333';

function makeToken(payload: Record<string, unknown>): string {
  const header = Buffer.from(JSON.stringify({ alg: 'none', typ: 'JWT' })).toString('base64url');
  const body = Buffer.from(JSON.stringify(payload)).toString('base64url');
  return `${header}.${body}.`;
}

const respuesta = (status: number, body?: unknown) =>
  new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });

describe('envioOtMasivoClient — sin X-Tenant-Id (HU #14910 AC9)', () => {
  const fetchMock = vi.fn();
  const cabeceras = () => {
    const raw = (fetchMock.mock.calls[0][1] as RequestInit).headers as Record<string, string>;
    return new Headers(raw);
  };

  beforeEach(() => {
    fetchMock.mockReset();
    fetchMock.mockResolvedValue(
      respuesta(200, {
        lote: { clave: 'LT-1', destino: 'entregado', declarados: 0, lineas: 0 },
        resumen: {
          listo: 0,
          yaEntregado: 0,
          noAsignado: 0,
          firmaPendiente: 0,
          noEncontrado: 0,
          radicadoNoCoincide: 0,
        },
        items: [],
      }),
    );
    vi.stubGlobal('fetch', fetchMock);
    window.localStorage.setItem(
      TOKEN_STORAGE_KEY,
      makeToken({ sub: 'sa', role: 'SuperAdmin', tenant_id: TENANT_JWT }),
    );
    setActiveTramitesTenant(TENANT_ACTIVO);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    setActiveTramitesTenant(undefined);
    window.localStorage.removeItem(TOKEN_STORAGE_KEY);
  });

  it('vistaPrevia no manda X-Tenant-Id aunque haya tenant en JWT y activo', async () => {
    await envioOtMasivoClient.vistaPrevia('LOTE LT-1 · destino=entregado · n=0\n');
    const h = cabeceras();
    expect(h.has('X-Tenant-Id')).toBe(false);
    expect(h.get('Authorization')).toMatch(/^Bearer /);
    expect(h.get('Content-Type')).toBe('application/json');
  });

  it('crearLote tampoco manda X-Tenant-Id', async () => {
    fetchMock.mockResolvedValueOnce(
      respuesta(202, {
        batchId: '0f8c6a1e-0000-4000-8000-000000000099',
        clave: 'LT-1',
        total: 0,
        listos: 0,
        omitidos: 0,
        estado: 'en_cola',
      }),
    );
    await envioOtMasivoClient.crearLote('LOTE LT-1 · destino=entregado · n=0\n');
    expect(cabeceras().has('X-Tenant-Id')).toBe(false);
  });
});
