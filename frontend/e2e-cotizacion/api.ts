/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma */
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { API, CARPETA_AUTH, type Rol } from "./entorno";

export interface Respuesta {
  status: number;
  json: any;
  texto: string;
  cabeceras: Headers;
}

export async function iniciarSesion(email: string, password: string): Promise<string> {
  const r = await fetch(`${API}/api/v1/auth/login`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ email, password }),
  });
  const cuerpo = (await r.json().catch(() => ({}))) as { accessToken?: string };
  if (!r.ok || !cuerpo.accessToken) throw new Error(`login ${email}: HTTP ${r.status}`);
  return cuerpo.accessToken;
}

/** Llamada directa al gateway con el token que guardó global-setup (`null` = sin token); `empresa` viaja en X-Tenant-Id. */
export async function llamar(rol: Rol | null, metodo: string, ruta: string, cuerpo?: unknown, empresa?: string): Promise<Respuesta> {
  const headers: Record<string, string> = empresa ? { "x-tenant-id": empresa } : {};
  if (rol) headers.authorization = `Bearer ${readFileSync(join(CARPETA_AUTH, `${rol}.token`), "utf8")}`;
  let body: BodyInit | undefined;
  if (cuerpo instanceof FormData) body = cuerpo;
  else if (cuerpo !== undefined) {
    headers["content-type"] = "application/json";
    body = JSON.stringify(cuerpo);
  }
  const r = await fetch(`${API}${ruta}`, { method: metodo, headers, body });
  const texto = await r.text();
  let json: any;
  try {
    json = JSON.parse(texto);
  } catch {
    json = undefined;
  }
  return { status: r.status, json, texto, cabeceras: r.headers };
}

export const rutaTarifario = (ot: string, anio: number) => `/api/v1/admin/transit-offices/${ot}/tariffs/${anio}`;

export async function crearAnio(anio: number) {
  const r = await llamar("superA", "POST", "/api/v1/admin/plataforma/company-tariff-years", { year: anio });
  if (r.status !== 201 && r.status !== 200 && r.status !== 409) throw new Error(`crear año ${anio}: HTTP ${r.status} ${r.texto}`);
}

export async function cargar(ot: string, anio: number, excel: { name: string; buffer: Buffer }) {
  const form = new FormData();
  form.append("file", new Blob([new Uint8Array(excel.buffer)]), excel.name);
  const previa = await llamar("superB", "POST", `${rutaTarifario(ot, anio)}/imports/preview`, form);
  if (previa.status >= 300) return previa;
  return llamar("superB", "POST", `${rutaTarifario(ot, anio)}/imports/${previa.json.importId}/confirm`);
}
