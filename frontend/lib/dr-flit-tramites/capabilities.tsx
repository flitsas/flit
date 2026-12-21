"use client";

/**
 * Épica #14791 (ADR-0103 §4) — la «Gestión» de Trámites registrada como capacidades de DR. FLIT: consultas
 * de solo lectura que corren en el navegador con la sesión del usuario (heredan tenant, red y organismo de
 * los endpoints de siempre). Este módulo es liviano: la búsqueda y las tarjetas llegan en diferido (`impl`).
 */
import { useEffect, useMemo, useState } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import type { DrFlitGestionCapability } from "@flit/dr-flit/ports";
import { useNetworkScope } from "@/hooks/useNetworkScope";
import { readJwtPayload, resolveDrFlitContext, type DrFlitSearchContext } from "./context";
import {
  buildClientBranchPrompt,
  buildHistorialPlacaHref,
  buildTramitesIntro,
  buildValidacionesHref,
  buildValidacionesIntro,
  DR_FLIT_CLIENT_BRANCHES,
  DR_FLIT_GESTION_INTENTS,
  queryLabelForIntent,
  type DrFlitIntentId,
} from "./copy";
import type { TramitesCapabilityResult, ValidacionesCapabilityResult } from "./impl";

type Impl = typeof import("./impl");
let implModule: Impl | null = null;
let implPromise: Promise<Impl> | null = null;

function loadImpl(): Promise<Impl> {
  implPromise ??= import("./impl").then((m) => (implModule = m));
  return implPromise;
}

/** Pinta con el módulo diferido; si aún no llegó (resultado restaurado al recargar), lo trae y repinta. */
function ImplView({ render }: { render: (impl: Impl) => React.ReactNode }) {
  const [impl, setImpl] = useState<Impl | null>(implModule);
  useEffect(() => {
    if (!impl) void loadImpl().then(setImpl);
  }, [impl]);
  return impl ? <>{render(impl)}</> : null;
}

/** Ids estables: son los nombres que verá un agente externo (ADR-0103 §4). */
export const TRAMITES_CAPABILITY_IDS: Record<DrFlitIntentId, string> = {
  placa: "tramites.buscar-placa",
  vin: "tramites.buscar-vin",
  tramite: "tramites.buscar-radicado",
  cliente: "tramites.buscar-cliente",
};
export const TRAMITES_CLIENTE_TRAMITES_ID = "tramites.cliente-tramites";
export const TRAMITES_CLIENTE_VALIDACIONES_ID = "tramites.cliente-validaciones";

const BRANCH_ICONS = { tramites: iconoComo("archivo"), validaciones: iconoComo("escudo") } as const;

export interface TramitesCapabilityOptions {
  /** Devuelve el contexto de rol/red vigente al momento de buscar (el token o el alcance pueden cambiar). */
  context: () => DrFlitSearchContext;
  /** HU-C — el usuario tiene el módulo «Historial por placa». */
  historialPlacaEnabled: boolean;
  /** HU #12711 — sin el módulo de Validación de Identidad no se ofrece esa rama. */
  canSearchValidaciones: boolean;
}

function tramitesView(result: unknown, actions: { navigate(href: string): void }) {
  return (
    <ImplView render={(impl) => <impl.TramitesResultView result={result as TramitesCapabilityResult} navigate={actions.navigate} />} />
  );
}

export function buildTramitesCapabilities(options: TramitesCapabilityOptions): DrFlitGestionCapability[] {
  const searchFor = (intent: DrFlitIntentId) => async (value: string): Promise<TramitesCapabilityResult> => {
    const ctx = options.context();
    const impl = await loadImpl();
    const results = await impl.searchTramites(intent, value, ctx);
    // El OT no tiene la SPA «Historial por placa» (su universo es la bandeja del organismo).
    const historialHref =
      intent === "placa" && options.historialPlacaEnabled && ctx.role !== "ot_admin" ? buildHistorialPlacaHref(value) : null;
    return { items: results.items, total: results.total, historialHref };
  };

  const describeTramites =
    (intent: DrFlitIntentId) =>
    (result: unknown, values: Record<string, string>): string => {
      const r = result as TramitesCapabilityResult;
      return buildTramitesIntro(queryLabelForIntent(intent), values[intent] ?? "", r.items.length, r.total);
    };

  const simple = (intent: Exclude<DrFlitIntentId, "cliente">): DrFlitGestionCapability => {
    const def = DR_FLIT_GESTION_INTENTS.find((i) => i.id === intent)!;
    return {
      id: TRAMITES_CAPABILITY_IDS[intent],
      label: def.label,
      inputs: [{ id: intent, label: def.valueLabel }],
      prompt: def.prompt,
      suggestionKey: intent,
      run: (values) => searchFor(intent)(values[intent] ?? ""),
      describe: describeTramites(intent),
      render: tramitesView,
    };
  };

  const clienteDef = DR_FLIT_GESTION_INTENTS.find((i) => i.id === "cliente")!;
  const clienteTramites: DrFlitGestionCapability = {
    id: TRAMITES_CLIENTE_TRAMITES_ID,
    label: DR_FLIT_CLIENT_BRANCHES[0].label,
    inputs: [{ id: "cliente", label: clienteDef.valueLabel }],
    run: (values) => searchFor("cliente")(values.cliente ?? ""),
    describe: describeTramites("cliente"),
    render: tramitesView,
  };
  const clienteValidaciones: DrFlitGestionCapability = {
    id: TRAMITES_CLIENTE_VALIDACIONES_ID,
    label: DR_FLIT_CLIENT_BRANCHES[1].label,
    inputs: [{ id: "cliente", label: clienteDef.valueLabel }],
    run: async (values): Promise<ValidacionesCapabilityResult> => {
      const cliente = values.cliente ?? "";
      const impl = await loadImpl();
      return { items: await impl.searchValidaciones(cliente), href: buildValidacionesHref(cliente) };
    },
    describe: (result, values) => buildValidacionesIntro(values.cliente ?? "", (result as ValidacionesCapabilityResult).items.length),
    render: (result, actions) => (
      <ImplView
        render={(impl) => <impl.ValidacionesResultView result={result as ValidacionesCapabilityResult} navigate={actions.navigate} />}
      />
    ),
  };

  const cliente: DrFlitGestionCapability = {
    id: TRAMITES_CAPABILITY_IDS.cliente,
    label: clienteDef.label,
    inputs: [{ id: "cliente", label: clienteDef.valueLabel }],
    suggestionKey: "cliente",
    branches: {
      prompt: (values) => buildClientBranchPrompt(values.cliente ?? ""),
      options: [
        { id: "tramites", label: DR_FLIT_CLIENT_BRANCHES[0].label, icon: BRANCH_ICONS.tramites, capability: clienteTramites },
        ...(options.canSearchValidaciones
          ? [{ id: "validaciones", label: DR_FLIT_CLIENT_BRANCHES[1].label, icon: BRANCH_ICONS.validaciones, capability: clienteValidaciones }]
          : []),
      ],
    },
    // Con ramas, `run` y `render` no se usan: corre la capacidad de la rama elegida.
    run: (values) => searchFor("cliente")(values.cliente ?? ""),
    describe: describeTramites("cliente"),
    render: tramitesView,
  };

  return [simple("placa"), simple("vin"), simple("tramite"), cliente];
}

/**
 * Capacidades de Trámites con el contexto vigente. HU #12363 — DR. FLIT busca donde el usuario está
 * mirando: el mismo alcance (propio / red / un hijo) que eligió para la tabla de trámites.
 */
export function useTramitesDrFlitCapabilities({
  historialPlacaEnabled = true,
  canSearchValidaciones = true,
}: {
  historialPlacaEnabled?: boolean;
  canSearchValidaciones?: boolean;
}): DrFlitGestionCapability[] {
  const { networkActive, scope } = useNetworkScope();
  // Cambiar el alcance rearma las capacidades (mismos ids: la sesión no se vuelve a pedir); el JWT se lee al buscar.
  return useMemo(
    () =>
      buildTramitesCapabilities({
        context: () => resolveDrFlitContext(readJwtPayload(), { networkActive, scope }),
        historialPlacaEnabled,
        canSearchValidaciones,
      }),
    [networkActive, scope, historialPlacaEnabled, canSearchValidaciones],
  );
}
