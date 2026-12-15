/* eslint-disable react-hooks/rules-of-hooks -- `use` aquí es el callback de las fixtures de Playwright, no un hook de React */
import { test as base, type Page } from 'playwright/test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { iniciarSesion, sesionSuperAdmin, type Sesion } from './api';
import { CUENTAS } from './entorno';
import type { Mundo } from './datos';

export const CARPETA_AUTH = join('test-results', 'carga-documentos-auth');
export type Rol = 'superAdmin' | 'gestorA' | 'gestorB';

interface Fixtures {
  mundo: Mundo;
  /** Sesión API del Super Admin (siembra y verificaciones). */
  sa: Sesion;
  /** Sesiones API por cuenta. */
  sesion: (cuenta: keyof typeof CUENTAS) => Promise<Sesion>;
  /** Página con la sesión de un rol ya iniciada (cookie guardada por el globalSetup). */
  paginaComo: (rol: Rol) => Promise<Page>;
}

export const test = base.extend<Fixtures>({
  mundo: async ({}, use) => {
    await use(JSON.parse(readFileSync(join(CARPETA_AUTH, 'mundo.json'), 'utf8')) as Mundo);
  },
  sa: async ({}, use) => {
    await use(await sesionSuperAdmin());
  },
  sesion: async ({}, use) => {
    await use((cuenta) => iniciarSesion(CUENTAS[cuenta]));
  },
  paginaComo: async ({ browser }, use) => {
    const abiertos: Array<() => Promise<void>> = [];
    await use(async (rol) => {
      const ctx = await browser.newContext({ storageState: join(CARPETA_AUTH, `${rol}.json`) });
      abiertos.push(() => ctx.close());
      return ctx.newPage();
    });
    for (const cerrar of abiertos) await cerrar();
  },
});

export { expect } from 'playwright/test';
