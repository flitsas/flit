"use client";

/**
 * Épica #14791 — visibilidad de DR. FLIT por producto: `GET /dr-flit/ui?producto=<code>` con el cliente
 * propio del paquete (un 401 aquí no cierra la sesión). `NEXT_PUBLIC_DR_FLIT_UI_ENABLED=true` la fuerza.
 */
import { useEffect, useMemo, useState } from "react";
import { getDrFlitUi } from "./ui-api";
import { DR_FLIT_UI_ENABLED } from "./config";
import type { DrFlitHttpClientOptions, DrFlitProductCode } from "./contracts";
import { createDrFlitHttpClient } from "./http";

export interface UseDrFlitVisibilityOptions {
  /** Sin sesión no se consulta (por defecto `true`). */
  enabled?: boolean;
}

export function useDrFlitVisibility(
  product: DrFlitProductCode,
  http: DrFlitHttpClientOptions,
  options: UseDrFlitVisibilityOptions = {},
): boolean {
  const enabled = options.enabled ?? true;
  const [fromApi, setFromApi] = useState(false);
  // Las apps suelen pasar un objeto literal: se consulta por base y producto, no por identidad del objeto.
  const client = useMemo(() => createDrFlitHttpClient(http), [http.baseUrl]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!enabled || DR_FLIT_UI_ENABLED) return;
    const controller = new AbortController();
    getDrFlitUi(client, product, controller.signal)
      .then((v) => {
        if (!controller.signal.aborted) setFromApi(Boolean(v?.uiEnabled));
      })
      .catch(() => {
        if (!controller.signal.aborted) setFromApi(false);
      });
    return () => controller.abort();
  }, [client, product, enabled]);

  return DR_FLIT_UI_ENABLED || (enabled && fromApi);
}
