import { render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { PUBLIC_PRODUCTS } from "@/lib/products";
import ProximamentePage from "../page";

// «Próximamente» de un producto: cuándo se presenta y qué pasa con los enlaces guardados cuando ya se liberó.

const { getSession, fetchMyAppsOnServer } = vi.hoisted(() => ({ getSession: vi.fn(), fetchMyAppsOnServer: vi.fn() }));
vi.mock("server-only", () => ({}));
vi.mock("next/headers", () => ({ headers: async () => new Headers({ host: "127.0.0.1:4022" }) }));
vi.mock("@flit/auth/server", () => ({ getSession }));
vi.mock("@/lib/auth.server", () => ({ HUB_PRODUCT: {} }));
vi.mock("@/lib/me-apps.server", () => ({ fetchMyAppsOnServer }));
vi.mock("@/lib/hub-user", () => ({ toHubUser: (u: unknown) => u }));
vi.mock("@/lib/tramites-url", () => ({ resolveTramitesUrl: async () => "http://t" }));
vi.mock("@/components/HubShell", () => ({ HubShell: ({ children }: { children: React.ReactNode }) => <>{children}</> }));
vi.mock("next/navigation", () => ({
  notFound: () => { throw new Error("404"); },
  redirect: (url: string) => { throw new Error(`redirige a ${url}`); },
}));

const LIBERADOS = ["comparendos", "diagnostico", "impuestos"];
const abrir = (producto: string) => ProximamentePage({ params: Promise.resolve({ producto }) });

describe("/proximamente/[producto]", () => {
  beforeEach(() => {
    getSession.mockReset().mockResolvedValue(null);
    fetchMyAppsOnServer.mockReset().mockResolvedValue(null);
  });

  it("presenta cada producto que el catálogo todavía da por venir", async () => {
    for (const p of PUBLIC_PRODUCTS.filter((x) => x.status === "soon")) {
      const { unmount } = render(await abrir(p.code));
      expect(screen.getByRole("heading", { level: 1, name: p.name })).toBeInTheDocument();
      unmount();
    }
  });

  it.each(LIBERADOS)("%s ya se liberó: sin sesión lleva al inicio en vez de dar 404", async (producto) => {
    await expect(abrir(producto)).rejects.toThrow("redirige a /?inicio=1");
  });

  it("con sesión y el producto apagado en este ambiente lo presenta: la tarjeta del inicio trae aquí", async () => {
    getSession.mockResolvedValue({ email: "a@b.co" });
    fetchMyAppsOnServer.mockResolvedValue([{ code: "diagnostico", comingSoon: true }]);

    render(await abrir("diagnostico"));

    expect(screen.getByRole("heading", { level: 1, name: "Diagnóstico" })).toBeInTheDocument();
    expect(screen.getByText("Próximamente")).toBeInTheDocument();
  });

  it.each([
    ["el producto está encendido", [{ code: "diagnostico", comingSoon: false }]],
    ["el apagado es otro", [{ code: "comparendos", comingSoon: true }]],
    ["la API no responde", null],
    ["la API rechaza la sesión", "unauthorized"],
  ])("con sesión, si %s, lleva al inicio", async (_caso, apps) => {
    getSession.mockResolvedValue({ email: "a@b.co" });
    fetchMyAppsOnServer.mockResolvedValue(apps);

    await expect(abrir("diagnostico")).rejects.toThrow("redirige a /?inicio=1");
  });

  it("un código que no es de la suite da 404", async () => {
    await expect(abrir("demo")).rejects.toThrow("404");
  });
});
