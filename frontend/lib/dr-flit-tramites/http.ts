/**
 * Cómo llega DR. FLIT a la API desde Trámites: mismo origen que el resto de la SPA (`resolveApiUrl`) y las
 * cabeceras de siempre (`tenantHeader`: Bearer + `X-Tenant-Id` del SuperAdmin). Es el cliente propio del
 * paquete: un 401 de `/dr-flit` no cierra la sesión (contrato §1.6).
 */
import type { DrFlitHttpClientOptions } from "@flit/dr-flit/contracts";
import { resolveApiUrl } from "@/lib/api/client";
import { tenantHeader } from "@/lib/api/tramites-client";

export function tramitesDrFlitHttp(): DrFlitHttpClientOptions {
  return {
    baseUrl: resolveApiUrl("/api/v1").replace(/\/+$/, ""),
    headers: () => tenantHeader() as Record<string, string>,
  };
}
