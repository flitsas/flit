/**
 * Puertos de prueba del paquete: capacidades con la misma forma que la Gestión de Trámites (placa, VIN,
 * radicado y cliente con dos ramas) y un manual en memoria. El paquete no conoce Trámites: estas pruebas
 * cubren el núcleo; lo propio de Trámites se prueba en `frontend/lib/dr-flit-tramites`.
 */
import { vi } from "vitest";
import type { DrFlitIdentity } from "../contracts";
import type { DrFlitHelpResult } from "../help-types";
import type { DrFlitGestionCapability, DrFlitManualPort, DrFlitManualRuntime } from "../ports";

export interface FakeRow {
  radicado: string;
  href: string;
}

export const runs = {
  placa: vi.fn(async (_v: Record<string, string>, _s: AbortSignal): Promise<FakeRow[]> => []),
  vin: vi.fn(async (_v: Record<string, string>, _s: AbortSignal): Promise<FakeRow[]> => []),
  tramite: vi.fn(async (_v: Record<string, string>, _s: AbortSignal): Promise<FakeRow[]> => []),
  clienteTramites: vi.fn(async (_v: Record<string, string>, _s: AbortSignal): Promise<FakeRow[]> => []),
  clienteValidaciones: vi.fn(async (_v: Record<string, string>, _s: AbortSignal): Promise<FakeRow[]> => []),
};

function rows(result: unknown, actions: { navigate(href: string): void }) {
  const list = result as FakeRow[];
  return (
    <ul aria-label="Resultados">
      {list.map((r) => (
        <li key={r.radicado}>
          <button type="button" onClick={() => actions.navigate(r.href)}>
            {r.radicado}
          </button>
        </li>
      ))}
    </ul>
  );
}

const describeRows = (label: string) => (result: unknown, values: Record<string, string>) =>
  `Encontré **${(result as FakeRow[]).length}** para **${label}** \`${Object.values(values)[0] ?? ""}\`.`;

function simple(key: "placa" | "vin" | "tramite", label: string, valueLabel: string, prompt?: string): DrFlitGestionCapability {
  return {
    id: `prueba.buscar-${key}`,
    label,
    inputs: [{ id: key, label: valueLabel }],
    prompt,
    suggestionKey: key,
    run: (v, s) => runs[key](v, s),
    describe: describeRows(key),
    render: rows,
  };
}

export const clienteTramites: DrFlitGestionCapability = {
  id: "prueba.cliente-tramites",
  label: "Ver trámites",
  inputs: [{ id: "cliente", label: "cliente" }],
  run: (v, s) => runs.clienteTramites(v, s),
  describe: describeRows("cliente"),
  render: rows,
};

export const clienteValidaciones: DrFlitGestionCapability = {
  id: "prueba.cliente-validaciones",
  label: "Ver validación de identidad",
  inputs: [{ id: "cliente", label: "cliente" }],
  run: (v, s) => runs.clienteValidaciones(v, s),
  describe: describeRows("validaciones"),
  render: rows,
};

export function fakeCapabilities(): DrFlitGestionCapability[] {
  return [
    simple("placa", "Buscar por placa", "placa"),
    simple("vin", "Buscar por VIN", "VIN"),
    simple("tramite", "Buscar por trámite", "radicado", "Indícame el número de radicado del trámite."),
    {
      id: "prueba.buscar-cliente",
      label: "Buscar por cliente",
      inputs: [{ id: "cliente", label: "cliente (documento o nombre)" }],
      suggestionKey: "cliente",
      branches: {
        prompt: (v) => `¿Qué deseas consultar para **${v.cliente}**?`,
        options: [
          { id: "tramites", label: "Ver trámites", capability: clienteTramites },
          { id: "validaciones", label: "Ver validación de identidad", capability: clienteValidaciones },
        ],
      },
      run: (v, s) => runs.clienteTramites(v, s),
      render: rows,
    },
  ];
}

export const byKey = (caps: DrFlitGestionCapability[], key: string) => caps.find((c) => c.suggestionKey === key)!;

export function help(slug: string, title: string, extra: Partial<DrFlitHelpResult> = {}): DrFlitHelpResult {
  return { slug, title, audience: "Todos", summary: `Resumen de ${title}`, href: `/manual/${slug}`, ...extra };
}

export const ARTICLES = [
  help("gestor/crear-tramite", "Crear un trámite"),
  help("gestor/documentos", "Documentos del trámite"),
  help("normativa/resolucion", "Resolución de prueba", {
    primarySource: true,
    sourceHref: "/legal/norma.pdf",
    sourceLabel: "Abrir la norma (PDF)",
  }),
];

export function fakeManualRuntime(overrides: Partial<DrFlitManualRuntime> = {}): DrFlitManualRuntime {
  return {
    search: (q) => {
      const t = q.toLowerCase();
      return ARTICLES.filter((a) => t.split(/\s+/).some((w) => w.length > 3 && a.title.toLowerCase().includes(w)));
    },
    getBySlug: (slug) => ARTICLES.find((a) => a.slug === slug) ?? null,
    contextArticle: () => null,
    normativa: {
      label: "Normativa",
      description: "La norma de prueba",
      intro: "La **Resolución de prueba** es la fuente principal.",
      article: ARTICLES[2],
    },
    helpPrompt: "Cuéntame qué necesitas. Por ejemplo: «cómo creo un trámite».",
    homeHref: "/manual",
    ...overrides,
  };
}

export function fakeManualPort(runtime: DrFlitManualRuntime = fakeManualRuntime()): DrFlitManualPort {
  return {
    load: () => Promise.resolve(runtime),
    search: async (q, limit) => runtime.search(q, limit).map(({ slug, title, href }) => ({ slug, title, href })),
  };
}

export function identity(overrides: Partial<DrFlitIdentity> = {}): DrFlitIdentity {
  return {
    product: "tramites",
    role: "gestor",
    tenantId: "11111111-1111-1111-1111-111111111111",
    tenantName: "Compañía Demo",
    displayName: "Ana Pérez",
    email: "ana@empresa.local",
    ...overrides,
  };
}

export const HTTP = { baseUrl: "/api/v1" };

// ── Montaje del asistente ──────────────────────────────────────────────────────────────────────

import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { DrFlitAssistant, type DrFlitAssistantExtras } from "../DrFlitAssistant";
import type { DrFlitAssistantProps } from "../contracts";

export const navigate = vi.fn();

export function renderAssistant(props: Partial<DrFlitAssistantProps & DrFlitAssistantExtras> = {}) {
  return render(
    <DrFlitAssistant
      identity={identity()}
      http={HTTP}
      manual={fakeManualPort()}
      capabilities={fakeCapabilities()}
      navigate={navigate}
      {...props}
    />,
  );
}

/** Abre el panel y espera el chunk diferido (next/dynamic). */
export async function openPanel(user = userEvent.setup()) {
  await user.click(screen.getByRole("button", { name: "Abrir DR. FLIT" }));
  await screen.findByRole("dialog", { name: /DR\. FLIT/ });
  return user;
}
