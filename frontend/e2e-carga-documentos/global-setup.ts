import { chromium } from 'playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { API, CUENTAS, FM_STUB, FRONT, OCR_MODO, OCR_STUB } from './entorno';
import { sembrarMundo, crearBorradores } from './datos';
import { cancelarLoteActivo, fijarOcr, iniciarSesion, llamar, sesionSuperAdmin } from './api';
import { CARPETA_AUTH } from './base';
import { entrar, guardarSesion } from './ui';

/**
 * Antes de cualquier prueba:
 *  1. verifica que la pila AISLADA esté arriba (API, frontend, file-manager simulado y, en modo falla, el OCR simulado);
 *  2. PRUEBA que la API resuelve el almacenamiento al stub (si no, se DETIENE: nada se sube);
 *  3. siembra (idempotente) compañías, usuarios y alcance del OT; deja el OCR encendido;
 *  4. guarda la sesión de cada rol.
 */
export default async function globalSetup() {
  const vivo = async (url: string, que: string) => {
    try {
      const r = await fetch(url);
      if (r.status >= 500) throw new Error(`HTTP ${r.status}`);
    } catch (e) {
      throw new Error(`${que} no responde en ${url} (${String(e)}). Levanta la pila: pwsh -File e2e-carga-documentos/levantar.ps1`);
    }
  };
  await vivo(`${API}/health/ready`, 'La API');
  await vivo(`${FRONT}/login`, 'El frontend');
  await vivo(`${FM_STUB}/healthz`, 'El file-manager simulado');
  if (OCR_MODO === 'falla') await vivo(`${OCR_STUB}/healthz`, 'El OCR simulado');

  mkdirSync(CARPETA_AUTH, { recursive: true });
  const mundo = await sembrarMundo();
  const sa = await sesionSuperAdmin();

  // Compuerta de seguridad: la URL de subida que entrega la API DEBE apuntar al stub. Si apuntara a otro host, se aborta.
  const [probe] = await crearBorradores(sa, mundo.companias.A, 1);
  const presign = await llamar<{ url?: string }>(sa, 'POST', `/api/v1/tramites/instances/${probe.id}/attachments/presign`, {
    cuerpo: { tipo: 'factura', filename: 'preflight.pdf', mimetype: 'application/pdf', sizeBytes: 100 },
    tenant: mundo.companias.A,
  });
  const destino = presign.json?.url ?? '';
  if (presign.status !== 200 || !destino.startsWith(FM_STUB)) {
    throw new Error(
      `ABORTADO: el almacenamiento de la API NO resuelve al stub (${FM_STUB}). Obtuve HTTP ${presign.status} url=${destino.replace(/[?].*/, '')}. ` +
        'No se sube nada. Revisa FileManager__BaseUrl en levantar.ps1.',
    );
  }
  console.log(`[carga-documentos] almacenamiento verificado: la API sube a ${FM_STUB} (stub). OCR=${OCR_MODO}.`);

  // Estado inicial limpio: OCR encendido (lo cambia y restaura una prueba) y sin lotes activos de las cuentas de prueba.
  await fijarOcr(sa, true, 'E2E carga documentos: estado inicial');
  for (const c of [CUENTAS.gestorA, CUENTAS.gestorB]) {
    await cancelarLoteActivo(await iniciarSesion(c));
  }
  await cancelarLoteActivo(sa, mundo.companias.A);

  writeFileSync(join(CARPETA_AUTH, 'mundo.json'), JSON.stringify(mundo, null, 2));

  const navegador = await chromium.launch({ headless: true });
  for (const [rol, cuenta] of [
    ['superAdmin', CUENTAS.superAdmin],
    ['gestorA', CUENTAS.gestorA],
    ['gestorB', CUENTAS.gestorB],
  ] as const) {
    const ctx = await navegador.newContext({ baseURL: FRONT });
    const pagina = await ctx.newPage();
    await entrar(pagina, cuenta);
    await guardarSesion(ctx, join(CARPETA_AUTH, `${rol}.json`));
    await ctx.close();
  }
  await navegador.close();
}
