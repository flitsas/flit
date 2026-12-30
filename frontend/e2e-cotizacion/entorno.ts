import { join } from "node:path";

export const SALIDA = process.env.E2E_SALIDA ?? "E:/flit/tmp/e2e-15203";
export const CARPETA_AUTH = join(SALIDA, "auth");
export const CARPETA_CAPTURAS = join(SALIDA, "capturas");
export const FRONT = process.env.E2E_BASE_URL ?? "http://localhost:3610";
export const API = process.env.E2E_API_URL ?? "http://127.0.0.1:4602";

export const PG = {
  psql: process.env.E2E_PSQL ?? "C:/Program Files/PostgreSQL/16/bin/psql.exe",
  host: "localhost",
  // Fijo a propósito: 5433 es la instancia de pruebas. En 5432 hay copias de QA y PDN.
  port: "5433",
  user: "postgres",
  db: process.env.E2E_PG_DB ?? "flit_e2e_15203",
};

// La siembra borra tarifarios: solo se admite una base propia de E2E.
if (!/^flit_e2e_[a-z0-9_]+$/.test(PG.db)) throw new Error(`Base no permitida para esta suite: ${PG.db}`);

/** Usuarios ficticios que crea global-setup con una contraseña al azar (o `E2E_PASSWORD`). */
export const USUARIOS = {
  superA: { email: "e2e.super.a@flit.local", nombre: "E2E Super A", rol: "SuperAdmin" },
  superB: { email: "e2e.super.b@flit.local", nombre: "E2E Super B", rol: "SuperAdmin" },
  /** Solo para agotar el límite de simulaciones por hora. */
  superC: { email: "e2e.super.c@flit.local", nombre: "E2E Super C", rol: "SuperAdmin" },
  sinPermiso: { email: "e2e.radicador@empresa.local", nombre: "E2E Radicador", rol: "Radicador" },
  gestor: { email: "e2e.gestor@empresa.local", nombre: "E2E Gestor", rol: "Radicador" },
  consulta: { email: "e2e.consulta@empresa.local", nombre: "E2E Solo Consulta", rol: "E2E_Consulta" },
  ajeno: { email: "e2e.ajeno@otra.local", nombre: "E2E Gestor Ajeno", rol: "Radicador", empresa: "0ad1c0de-0000-4000-8000-000000000001" },
} as const;
export type Rol = keyof typeof USUARIOS;

/** Empresas ficticias que siembra la API: la de los usuarios de prueba y otra distinta. */
export const OTRA_EMPRESA = USUARIOS.ajeno.empresa;

/** Organismos del catálogo RUNT que siembra la API; las tarifas de las pruebas son inventadas. */
export const OT = { id: "ba575641-ea48-5cd2-ac51-ebba02584ba5", codigo: "5631000", nombre: "STRIA TTOyTTE MCPAL SABANETA" };
export const OT2 = { id: "69f48545-a7cf-5201-9198-6e3b3fab9a99", codigo: "5266000", nombre: "STRIA TTEyTTO ENVIGADO" };
