/**
 * Épica #14791 · Feature A #14919 + C #14918 — contrato CONGELADO del paquete `@flit/dr-flit` (F0, ADR-0103).
 *
 * Este archivo es el acuerdo entre las sesiones:
 *  - S2 (paquete) lo IMPLEMENTA dentro de `packages/dr-flit/src`.
 *  - S3 (seis apps) lo CONSUME desde los Shell de cada app.
 *  - S1 (backend) responde las rutas `/api/v1/dr-flit/*` con estas formas.
 *
 * Cambiarlo exige pasar por la integradora (S0) y actualizar `.trees/drflit-CONTRATO.md`.
 * Solo tipos: nada de lógica aquí.
 */
import type { ReactNode } from "react";

// ── Producto ───────────────────────────────────────────────────────────────────────────────────

/**
 * Código de producto de la suite. Igual a `ProductCodes` del backend y al `aud` del token
 * (`Flit.Modules.Security.Application/Products/ProductCodes.cs`). El Hub usa `plataforma`.
 * Persona Natural queda fuera (portal público, sin sesión de suite).
 */
export type DrFlitProductCode =
  | "tramites"
  | "comparendos"
  | "diagnostico"
  | "flotas"
  | "impuestos"
  | "iruc"
  | "plataforma";

// ── Puerto: identidad ──────────────────────────────────────────────────────────────────────────

/**
 * Rol efectivo de DR. FLIT. Mismo orden de precedencia que hoy (`dr-flit-context.ts`):
 * superadmin > ot_admin > admin_company > gestor.
 */
export type DrFlitRole = "superadmin" | "ot_admin" | "admin_company" | "gestor";

/**
 * Quién está usando DR. FLIT. Cada app lo arma con lo que ya tiene (Trámites desde su JWT; las
 * demás desde las props `user` de su layout). El paquete NUNCA lee tokens ni localStorage.
 * Es solo para la interfaz (saludo, menú, prellenado): el backend decide con el token, no con esto.
 */
export interface DrFlitIdentity {
  product: DrFlitProductCode;
  role: DrFlitRole;
  /** null para SuperAdmin sin compañía activa (el backend usa la de FLIT del token). */
  tenantId: string | null;
  tenantName: string | null;
  displayName: string | null;
  email: string | null;
}

// ── Puerto: cliente HTTP ───────────────────────────────────────────────────────────────────────

/**
 * Cómo habla el paquete con el backend. Cada app lo crea con su forma de llegar a `/api/v1`
 * (Trámites: `resolveApiUrl` + `X-Tenant-Id`; las demás: su proxy `app/api/v1/[...path]`).
 * Un 401 de DR. FLIT NUNCA debe cerrar la sesión del usuario: el cliente lo reporta como error.
 */
export interface DrFlitHttpClientOptions {
  /** Prefijo hasta `/api/v1`, sin barra final. En las apps de la suite suele ser "/api/v1". */
  baseUrl: string;
  /**
   * Cabeceras extra por petición (p. ej. `X-Tenant-Id` del SuperAdmin en Trámites). El cliente se crea una vez por
   * `baseUrl`; esta función se lee en CADA petición, así que puede devolver valores que cambian (token, tenant).
   */
  headers?: () => Record<string, string>;
}

/** Error propio del paquete (no depende del `ApiError` de ninguna app). */
export interface DrFlitHttpErrorShape {
  status: number;
  message: string;
  /** Código de negocio del backend, p. ej. "dr_flit_disabled", "consent_required". */
  code: string | null;
}

// ── Puerto: manual ─────────────────────────────────────────────────────────────────────────────

export interface DrFlitManualArticleRef {
  slug: string;
  title: string;
  /** Ruta absoluta dentro de la app que provee el manual. */
  href: string;
}

/**
 * Manual de la app. Opcional: sin él, DR. FLIT orienta en general y ofrece registrar un caso.
 * Se carga en diferido para no meter el manual en el bundle inicial.
 */
export interface DrFlitManualProvider {
  search(query: string, limit: number): Promise<DrFlitManualArticleRef[]>;
}

// ── Puerto: capacidades (lo que hoy es «Gestión») ──────────────────────────────────────────────

/** Entrada de búsqueda que una capacidad declara (hoy: placa, vin, tramite, cliente en Trámites). */
export interface DrFlitCapabilityInput {
  id: string;
  label: string;
  placeholder?: string;
}

/**
 * Consulta de SOLO LECTURA que un producto ofrece dentro de DR. FLIT. Se ejecuta en el navegador
 * con la sesión del usuario, así que hereda sus permisos (tenant, familia, organismo). El paquete
 * no sabe nada del dominio: solo pinta lo que la capacidad devuelve.
 */
export interface DrFlitCapability<TResult = unknown> {
  /** Estable y único por producto, p. ej. "tramites.buscar-placa". Es el nombre que verá un agente externo. */
  id: string;
  label: string;
  inputs: DrFlitCapabilityInput[];
  run(values: Record<string, string>, signal: AbortSignal): Promise<TResult>;
  render(result: TResult, actions: { navigate(href: string): void }): ReactNode;
}

// ── Puerto: transporte (proveedor intercambiable) ──────────────────────────────────────────────

/** Hoy solo "turnos" (POST /dr-flit/chat). "externo" queda reservado para Mía/Mateo/Exxo (Feature D). */
export type DrFlitTransportMode = "turnos" | "externo";

/** Respuesta de `POST /api/v1/dr-flit/session` (S1). */
export interface DrFlitSessionResponse {
  mode: DrFlitTransportMode;
  /** Ids de capacidades habilitadas para este usuario y producto (subconjunto de las registradas). */
  capabilities: string[];
  /** Solo con mode "externo": URL firmada del proveedor y su vencimiento ISO-8601. */
  external?: { signedUrl: string; expiresAt: string } | null;
}

export interface DrFlitSessionRequest {
  /** Debe coincidir con el `aud` del token; si no, el backend responde 400. */
  product: DrFlitProductCode;
  /** Ids de las capacidades que la app registró. */
  capabilities: string[];
}

export interface DrFlitTransportTurn {
  role: "user" | "assistant";
  text: string;
}

/**
 * Cómo viaja un mensaje al «cerebro». La interfaz no sabe si detrás está el motor actual o un
 * agente externo. La forma de la respuesta es la de hoy (`DrFlitChatResponse`, ADR-0060).
 */
export interface DrFlitTransport<TReply = unknown> {
  readonly mode: DrFlitTransportMode;
  send(message: string, history: DrFlitTransportTurn[], signal?: AbortSignal): Promise<TReply>;
  close?(): void;
}

// ── Montaje ────────────────────────────────────────────────────────────────────────────────────

/**
 * Props del componente que cada app pone en el `overlay` de su Shell
 * (`import { DrFlitAssistant } from "@flit/dr-flit/assistant"`).
 */
export interface DrFlitAssistantProps {
  identity: DrFlitIdentity;
  http: DrFlitHttpClientOptions;
  manual?: DrFlitManualProvider | null;
  capabilities?: DrFlitCapability[];
  /** Al cambiar, se cierra el panel sin borrar la conversación. */
  routeScope?: string;
  navigate(href: string): void;
}

/**
 * Visibilidad por producto: `GET /api/v1/dr-flit/ui?producto=<code>` → `{ uiEnabled }` (solo lectura).
 * Cada app la consulta con `useDrFlitVisibility(product, http)` del paquete; la variable
 * `NEXT_PUBLIC_DR_FLIT_UI_ENABLED=true` la fuerza encendida (local o emergencia).
 */
export interface DrFlitVisibility {
  uiEnabled: boolean;
}

/** Al cerrar sesión, cada app llama a esto para borrar la conversación guardada. */
export type DrFlitClearSession = () => void;
