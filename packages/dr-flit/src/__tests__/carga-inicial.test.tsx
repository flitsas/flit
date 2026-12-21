import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { describe, expect, it } from "vitest";

import { render, screen } from "@testing-library/react";

import { DrFlitFab } from "../DrFlitFab";

const SRC = resolve(__dirname, "..");

/** Módulos que alcanza un archivo por imports ESTÁTICOS (los `import()` dinámicos quedan fuera: son diferidos). */
function staticGraph(entry: string): Set<string> {
  const seen = new Set<string>();
  const visit = (file: string) => {
    if (seen.has(file)) return;
    seen.add(file);
    const code = readFileSync(file, "utf8");
    for (const m of code.matchAll(/^\s*(?:import|export)\s+(?!type\b)[^;]*?from\s+"(\.\/[^"]+)"/gm)) {
      const spec = m[1]!;
      if (/\.(css|webp)$/.test(spec)) continue;
      const base = resolve(dirname(file), spec);
      const candidates = [`${base}.ts`, `${base}.tsx`];
      const hit = candidates.find((c) => {
        try {
          readFileSync(c);
          return true;
        } catch {
          return false;
        }
      });
      if (hit) visit(hit);
    }
  };
  visit(resolve(SRC, entry));
  return new Set([...seen].map((f) => f.slice(SRC.length + 1)));
}

/**
 * AC6 #14926 / AC2 #14922 — lo que carga siempre (botón y visibilidad) no arrastra el chat, el cliente
 * completo ni la conversación: eso va en el chunk diferido del panel.
 */
describe("carga inicial de DR. FLIT", () => {
  const DIFERIDOS = ["api.ts", "useDrFlitChat.ts", "conversation.ts", "DrFlitChatPanel.tsx", "DrFlitPanelHost.tsx", "transport.ts"];

  it.each(["DrFlitAssistant.tsx", "visibility.ts", "session-store.ts", "identity.ts"])("%s no importa lo diferido", (entry) => {
    const graph = staticGraph(entry);
    for (const heavy of DIFERIDOS) expect(graph.has(heavy), `${entry} → ${heavy}`).toBe(false);
  });

  it("el botón suma el alto del pie de la suite (`--suite-pie-alto`) para no pisar dock ni pie", () => {
    render(<DrFlitFab open={false} onClick={() => undefined} buttonRef={{ current: null }} controlsId="p" />);
    const fab = screen.getByRole("button", { name: "Abrir DR. FLIT" });
    expect(fab.className).toContain("bottom-[calc(6rem+env(safe-area-inset-bottom)+var(--suite-pie-alto,0px))]");
    expect(fab.className).not.toMatch(/(?:^|\s)(?:lg|xl):bottom-/);
  });
});
