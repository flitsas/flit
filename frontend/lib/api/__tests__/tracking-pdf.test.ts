// Épica #14781 — capa API del PDF del tracking: texto del servidor tal cual y nombre de archivo.
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { tramitesClient } from '../tramites-client';

const pdf = (headers: Record<string, string> = {}) =>
  new Response(new Blob(['%PDF']), { status: 200, headers: { 'content-type': 'application/pdf', ...headers } });
const problema = (status: number, detail: string) =>
  new Response(JSON.stringify({ detail }), { status, headers: { 'content-type': 'application/problem+json' } });

beforeEach(() => vi.stubGlobal('fetch', vi.fn()));
afterEach(() => vi.unstubAllGlobals());

describe('tramitesClient.downloadTrackingPdf / downloadIdentityAuditPdf', () => {
  it('pide la ruta del contrato con X-Tenant-Id y toma el nombre de Content-Disposition', async () => {
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValue(
      pdf({ 'content-disposition': 'attachment; filename="tracking-FT1-9.pdf"' }),
    );
    const r = await tramitesClient.downloadTrackingPdf('inst-1', 'tenant-9');
    const [url, init] = (fetch as ReturnType<typeof vi.fn>).mock.calls[0];
    expect(String(url)).toContain('/api/v1/tramites/instances/inst-1/tracking/pdf');
    expect((init.headers as Record<string, string>)['X-Tenant-Id']).toBe('tenant-9');
    expect(r.filename).toBe('tracking-FT1-9.pdf');
  });

  it('sin Content-Disposition usa un nombre de respaldo; identidad usa su ruta', async () => {
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValue(pdf());
    const r = await tramitesClient.downloadIdentityAuditPdf('val-1');
    expect(String((fetch as ReturnType<typeof vi.fn>).mock.calls[0][0])).toContain(
      '/api/v1/tramites/biometric-validations/val-1/audit/pdf',
    );
    expect(r.filename).toBe('trazabilidad-identidad-val-1.pdf');
  });

  it('un 403/404 de alcance lanza el detail del servidor tal cual (H-2)', async () => {
    const h2 = 'No puedes descargar el tracking de este trámite: está fuera de tu alcance.';
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValue(problema(404, h2));
    await expect(tramitesClient.downloadTrackingPdf('x')).rejects.toThrow(h2);
  });

  it('un 500 lanza el texto H-1 y nunca entrega un archivo', async () => {
    const h1 = 'No se pudo generar el PDF del tracking: fallo al armar el archivo.';
    (fetch as ReturnType<typeof vi.fn>).mockResolvedValue(problema(500, h1));
    await expect(tramitesClient.downloadIdentityAuditPdf('x')).rejects.toThrow(h1);
  });
});
