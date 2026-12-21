"use client";

/**
 * DR. FLIT en Trámites (Épica #14791): arma los puertos del paquete `@flit/dr-flit` con lo de esta app
 * (identidad desde su JWT, cliente con sus cabeceras, manual y capacidades de Gestión) y monta el asistente.
 */
import { useMemo } from "react";
import { DrFlitAssistant } from "@flit/dr-flit/assistant";
import type { DrFlitIdentity } from "@flit/dr-flit/contracts";
import { useTramitesDrFlitCapabilities } from "@/lib/dr-flit-tramites/capabilities";
import { readJwtPayload, roleFromPayload } from "@/lib/dr-flit-tramites/context";
import { DR_FLIT_TRAMITES_COMPOSER_EXAMPLE } from "@/lib/dr-flit-tramites/copy";
import { tramitesDrFlitHttp } from "@/lib/dr-flit-tramites/http";
import { createTramitesManual } from "@/lib/dr-flit-tramites/manual";
import { resolveAffectedModule } from "@/lib/dr-flit-tramites/support-module";

/** Los enlaces de DR. FLIT abren en otra pestaña: la conversación sigue a la vista. */
function openInNewTab(href: string) {
  window.open(href, "_blank", "noopener,noreferrer");
}

export function TramitesDrFlit({
  displayName,
  email,
  routeScope,
  historialPlacaEnabled,
  canSearchValidaciones,
}: {
  /** Nombre real del usuario; `null` si el token no lo trae (no cae al correo). */
  displayName: string | null;
  email: string | null;
  /** Identificador de módulo/ruta; al cambiar se cierra el panel (sin limpiar chat). */
  routeScope?: string;
  /** HU-C — el usuario tiene el módulo «Historial por placa». */
  historialPlacaEnabled?: boolean;
  /** HU #12711 — el usuario ve el módulo de Validación de Identidad. */
  canSearchValidaciones?: boolean;
}) {
  const identity = useMemo<DrFlitIdentity>(() => {
    const payload = readJwtPayload();
    const tenantId = typeof payload?.tenant_id === "string" && payload.tenant_id ? payload.tenant_id : null;
    return {
      product: "tramites",
      role: roleFromPayload(payload),
      tenantId,
      tenantName: payload?.tenant_name ?? null,
      displayName,
      email,
    };
  }, [displayName, email]);
  const http = useMemo(() => tramitesDrFlitHttp(), []);
  // El rol se lee al buscar en el manual: el token puede cambiar sin remontar el Shell.
  const manual = useMemo(() => createTramitesManual(() => roleFromPayload(readJwtPayload())), []);
  const capabilities = useTramitesDrFlitCapabilities({ historialPlacaEnabled, canSearchValidaciones });

  return (
    <DrFlitAssistant
      identity={identity}
      http={http}
      manual={manual}
      capabilities={capabilities}
      routeScope={routeScope}
      navigate={openInNewTab}
      composerExample={DR_FLIT_TRAMITES_COMPOSER_EXAMPLE}
      resolveAffectedModule={resolveAffectedModule}
    />
  );
}
