import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { Alertas } from "@/components/alertas/Alertas";
import { CampanaAvisos } from "@/components/CampanaAvisos";
import type { EstadoSesion } from "@/components/ImpuestosShell";
import type { SesionImpuestos } from "@/lib/sesion";

// Uso de ejemplo: /alertas (G6) con impuestos.alertas.ver. Cada alerta accionable trae «Liquidar ahora», que envía sus
// placas por el reproceso unificado (B5). La campana suma las alertas abiertas a su contador.

vi.mock("next/navigation", () => ({
  usePathname: () => "/alertas",
  useRouter: () => ({ replace: vi.fn(), push: vi.fn(), refresh: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));

let estadoSesion: EstadoSesion;
vi.mock("@/components/ImpuestosShell", () => ({ useSesion: () => estadoSesion }));

function conSesion(permisos: string[]) {
  const s: SesionImpuestos = { usuario: { id: "u" }, empresa: { id: "e-1", nombre: "Compañía Demo" }, roles: [], permisos, esSuperAdmin: false, aprovisionamiento: null };
  estadoSesion = { sesion: s, cargando: false, error: null, recargar: vi.fn() };
}

const PLACAS = Array.from({ length: 12 }, (_, i) => `RPV${String(i).padStart(3, "0")}`);
const ALERTA = { id: "a1", tipo: "RECIBO_POR_VENCER", titulo: "12 placas con recibo por vencer · $14,2 M", detalle: "Antioquia, vencen el 16/12/2026", placas: PLACAS, total: 14200000, accionable: true };
let cuerpoReproceso: unknown;

function api(alertas: unknown[] = [ALERTA]) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async (u: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(u), "http://app");
      if (url.pathname.endsWith("/liquidaciones/reprocesos")) {
        cuerpoReproceso = JSON.parse(String(init?.body));
        return Response.json({ aceptadas: 12, rechazadas: [] });
      }
      if (url.pathname.endsWith("/alertas/contador")) return Response.json({ abiertas: alertas.length });
      if (url.pathname.endsWith("/alertas")) return Response.json({ items: alertas, total: alertas.length, page: 1, pageSize: 20 });
      if (url.pathname.endsWith("/notificaciones")) return Response.json({ items: [{ id: "n1", leida: false, titulo: "Lote terminado", liquidacionId: "L", creadaEn: "2026-12-10T10:00:00Z" }] });
      return Response.json({});
    }),
  );
}

beforeEach(() => {
  cuerpoReproceso = null;
});
afterEach(() => vi.unstubAllGlobals());

describe("G6 — alertas accionables", () => {
  it("«Liquidar ahora» en la alerta de 12 placas: «12 placas enviadas»", async () => {
    conSesion(["impuestos.alertas.ver", "impuestos.liquidaciones.crear"]);
    api();
    render(<Alertas />);
    expect(await screen.findByText("12 placas con recibo por vencer · $14,2 M")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Liquidar ahora: 12 placas con recibo por vencer · $14,2 M" }));
    expect(await screen.findByText("12 placas enviadas")).toBeInTheDocument();
    expect(cuerpoReproceso).toEqual({ placas: PLACAS });
  });

  it("la racha de cinco fallas ofrece «Liquidar ahora»", async () => {
    conSesion(["impuestos.alertas.ver", "impuestos.liquidaciones.crear"]);
    const racha = {
      id: "racha-05",
      tipo: "RACHA_FALLAS",
      titulo: "Antioquia sumó cinco fallas seguidas",
      detalle: "El portal del departamento falló al responder. Puedes relanzar la placa.",
      placas: ["ABC123"],
      accionable: true,
    };
    api([racha]);
    render(<Alertas />);
    expect(await screen.findByText("Antioquia sumó cinco fallas seguidas")).toBeInTheDocument();
    expect(screen.getByText("El portal del departamento falló al responder. Puedes relanzar la placa.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Liquidar ahora: Antioquia sumó cinco fallas seguidas" }));
    expect(await screen.findByText("12 placas enviadas")).toBeInTheDocument();
    expect(cuerpoReproceso).toEqual({ placas: ["ABC123"] });
  });

  it("sin impuestos.alertas.ver: «No tienes permiso» y no se pide nada", () => {
    conSesion(["impuestos.liquidaciones.ver"]);
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
    render(<Alertas />);
    expect(screen.getByText("No tienes permiso")).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("vacío: «No hay alertas abiertas»", async () => {
    conSesion(["impuestos.alertas.ver"]);
    api([]);
    render(<Alertas />);
    expect(await screen.findByText("No hay alertas abiertas")).toBeInTheDocument();
  });

  it("la campana muestra el número de alertas abiertas", async () => {
    api([ALERTA, { ...ALERTA, id: "a2" }]);
    render(<CampanaAvisos verAlertas />);
    await waitFor(() => expect(screen.getByRole("button", { name: /2 alertas abiertas/ })).toBeInTheDocument());
    fireEvent.click(screen.getByRole("button", { name: /Avisos/ }));
    expect(screen.getByRole("link", { name: "2 alertas abiertas" })).toHaveAttribute("href", "/alertas");
  });
});

describe("G5/G6 — aviso «Recibos por vencer» en la campana (Notificacion 1.4.0: liquidacionId null + texto)", () => {
  const AVISO_RECIBOS = { id: "n2", tipo: "RECIBOS_POR_VENCER", liquidacionId: null, texto: "12 placas con recibo por vencer · $14,2 M", creadaEn: "2026-12-10T10:00:00Z", leida: false };

  function apiAvisos(items: unknown[]) {
    const fetchMock = vi.fn<(u: RequestInfo | URL, init?: RequestInit) => Promise<Response>>(async (u) => {
      const url = new URL(String(u), "http://app");
      if (url.pathname.endsWith("/alertas/contador")) return Response.json({ abiertas: 0 });
      if (url.pathname.endsWith("/notificaciones")) return Response.json({ items });
      return Response.json({});
    });
    vi.stubGlobal("fetch", fetchMock);
    return fetchMock;
  }

  it("título «Recibos por vencer», el texto del aviso y «Ver alertas» hacia /alertas (sin «Ver lote»)", async () => {
    apiAvisos([AVISO_RECIBOS]);
    render(<CampanaAvisos verAlertas />);
    fireEvent.click(await screen.findByRole("button", { name: /1 aviso sin leer/ }));
    const panel = screen.getByRole("region", { name: "Avisos" });
    expect(await screen.findByText("Recibos por vencer")).toBeInTheDocument();
    expect(panel).toHaveTextContent("12 placas con recibo por vencer · $14,2 M");
    expect(screen.queryByRole("link", { name: /^Ver lote/ })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Ver alertas/ })).toHaveAttribute("href", "/alertas");
  });

  it("sin impuestos.alertas.ver: no hay enlace roto; «Marcar como leído» lo marca", async () => {
    const fetchMock = apiAvisos([AVISO_RECIBOS]);
    render(<CampanaAvisos />);
    fireEvent.click(await screen.findByRole("button", { name: /1 aviso sin leer/ }));
    expect(await screen.findByText("Recibos por vencer")).toBeInTheDocument();
    expect(screen.queryAllByRole("link").filter((a) => a.getAttribute("href")?.includes("null"))).toHaveLength(0);
    fireEvent.click(screen.getByRole("button", { name: /^Marcar como leído/ }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([u, i]) => String(u).endsWith("/notificaciones/n2/leida") && i?.method === "POST")).toBe(true));
  });

  it("un aviso de lote con liquidacionId null no pinta «/liquidaciones/null»", async () => {
    apiAvisos([{ id: "n3", tipo: "LOTE_TERMINADO", liquidacionId: null, texto: null, creadaEn: "2026-12-10T10:00:00Z", leida: false }]);
    render(<CampanaAvisos />);
    fireEvent.click(await screen.findByRole("button", { name: /1 aviso sin leer/ }));
    expect(await screen.findByText("Lote terminado")).toBeInTheDocument();
    expect(screen.queryAllByRole("link").filter((a) => a.getAttribute("href")?.includes("null"))).toHaveLength(0);
  });
});
