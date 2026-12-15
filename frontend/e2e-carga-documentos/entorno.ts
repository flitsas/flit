/**
 * Épica #14676 · HU #15019 — configuración de la suite E2E de la carga masiva de documentos. Todo sale de variables de
 * entorno con valores por defecto que apuntan a la pila AISLADA de `levantar.ps1` (puertos 4503 API, 3510 frontend,
 * 4599 file-manager simulado, 4598 OCR simulado). Nunca apunta al 3000 ni a un file-manager real.
 */
export const API = process.env.E2E_API_URL ?? 'http://127.0.0.1:4503';
export const FRONT = process.env.E2E_BASE_URL ?? 'http://localhost:3510';
export const FM_STUB = process.env.E2E_FM_URL ?? 'http://127.0.0.1:4599';
export const OCR_STUB = process.env.E2E_OCR_STUB_URL ?? 'http://127.0.0.1:4598';
/** `mock` (OCR simulado que acierta) o `falla` (proveedor caído). Debe coincidir con `levantar.ps1 -Ocr`. */
export const OCR_MODO = (process.env.E2E_OCR_MODO ?? 'mock') as 'mock' | 'falla';

export const PG = {
  psql: process.env.E2E_PSQL ?? 'C:\\Program Files\\PostgreSQL\\17\\bin\\psql.exe',
  host: process.env.E2E_PG_HOST ?? 'localhost',
  port: process.env.E2E_PG_PORT ?? '5432',
  db: process.env.E2E_PG_DB ?? 'flit_v2_local',
  user: process.env.E2E_PG_USER ?? 'postgres',
  password: process.env.E2E_PG_PASSWORD ?? 'flitdb',
};

/** Marca de TODOS los datos de la suite: razón social, correos y vendedor de los trámites. La limpieza se guía por ella. */
export const MARCA = 'E2E CARGA';
export const DOMINIO_CORREO = 'e2e-carga.local';

export const CUENTAS = {
  superAdmin: { email: 'demo@flit.local', password: 'DemoPass1!' },
  gestorA: { email: `gestor.a@${DOMINIO_CORREO}`, password: 'AdminPass1!' },
  gestorB: { email: `gestor.b@${DOMINIO_CORREO}`, password: 'AdminPass1!' },
  otXY: { email: `ot.xy@${DOMINIO_CORREO}`, password: 'AdminPass1!' },
} as const;

export const COMPANIAS = {
  A: { razon: `${MARCA} Compania A`, nit: '900880001' },
  B: { razon: `${MARCA} Compania B`, nit: '900880002' },
  C: { razon: `${MARCA} Cliente C`, nit: '900880003' },
} as const;

/** Carpeta de capturas por paso (ignorada por git: está dentro de test-results). */
export const CARPETA_CAPTURAS = 'test-results/carga-documentos-capturas';
