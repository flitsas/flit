import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it, vi } from "vitest";

// Uso de ejemplo: el navegador registra /visor-documento-sw.js con scope /visor-documento/ (Bug #14912).
// Se carga el service worker con un `self` simulado y se le dan eventos fetch.

type FetchHandler = (e: { request: Request; respondWith: (r: Promise<Response>) => void }) => void;

function cargarSw(guardado: Response | undefined) {
  const handlers: Record<string, unknown> = {};
  const match = vi.fn(async () => guardado);
  const borrar = vi.fn(async () => true);
  const self = {
    location: { origin: "http://localhost:3013" },
    skipWaiting: vi.fn(),
    clients: { claim: vi.fn() },
    addEventListener: (tipo: string, fn: unknown) => {
      handlers[tipo] = fn;
    },
  };
  const caches = { open: vi.fn(async () => ({ match, delete: borrar, keys: async () => [] })) };
  const codigo = readFileSync(join(process.cwd(), "public", "visor-documento-sw.js"), "utf8");
  new Function("self", "caches", "Response", "URL", codigo)(self, caches, Response, URL);
  return { fetch: handlers.fetch as FetchHandler, match, borrar };
}

async function pedir(fetch: FetchHandler, url: string): Promise<Response | null> {
  let respuesta: Promise<Response> | null = null;
  fetch({ request: new Request(url), respondWith: (r) => (respuesta = r) });
  return respuesta ? await respuesta : null;
}

describe("Bug #14912 — service worker del visor de documentos", () => {
  it("responde el PDF guardado para su ruta", async () => {
    const pdf = new Response("%PDF", {
      headers: { "content-type": "application/pdf", "content-disposition": 'inline; filename="a.pdf"' },
    });
    const { fetch, match } = cargarSw(pdf);
    const ruta = `/visor-documento/${Date.now()}-x/a.pdf`;
    const r = await pedir(fetch, `http://localhost:3013${ruta}`);
    expect(match).toHaveBeenCalledWith(ruta);
    expect(r?.headers.get("content-disposition")).toBe('inline; filename="a.pdf"');
  });

  it("si el PDF ya no está, responde 404 con un mensaje y no va a la red", async () => {
    const { fetch } = cargarSw(undefined);
    const r = await pedir(fetch, `http://localhost:3013/visor-documento/${Date.now()}-x/a.pdf`);
    expect(r?.status).toBe(404);
    expect(await r?.text()).toContain("Vuelve a abrirlo desde FLIT");
  });

  it("no intercepta rutas fuera de su alcance ni de otro origen", async () => {
    const { fetch } = cargarSw(undefined);
    expect(await pedir(fetch, "http://localhost:3013/tramites")).toBeNull();
    expect(await pedir(fetch, "http://otro.test/visor-documento/1-x/a.pdf")).toBeNull();
  });

  it("un PDF vencido (más de 5 min) no se sirve: se borra y responde 404", async () => {
    const pdf = new Response("%PDF", { headers: { "content-type": "application/pdf" } });
    const { fetch, match, borrar } = cargarSw(pdf);
    const ruta = `/visor-documento/${Date.now() - 6 * 60_000}-x/a.pdf`;
    const r = await pedir(fetch, `http://localhost:3013${ruta}`);
    expect(r?.status).toBe(404);
    expect(borrar).toHaveBeenCalledWith(ruta);
    expect(match).not.toHaveBeenCalled();
  });
});
