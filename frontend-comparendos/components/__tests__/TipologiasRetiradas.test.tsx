import { afterEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Catalogo from "@/app/(app)/admin/tipologias/page";
import Lotes from "@/app/(app)/dp/lotes/page";
import { TipologiasEmpresa } from "@/components/consultas/TipologiasEmpresa";
import { ToastProvider } from "@/components/Toast";
import { esRetirada } from "@/lib/parametrizador";

// DP 2.0 (S4.6): ocho tipologías pasaron a ser argumentos de la carta y el envío masivo de una en una quedó como historial.
const apiFetch = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ replace: vi.fn() }), usePathname: () => "/dp/lotes", useSearchParams: () => new URLSearchParams() }));
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: { usuario: { esSuperAdmin: true }, permisos: ["comparendos.dp.enviar_masivo"] }, cargando: false, error: null }) }));
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

const t = (codigo: string, activo: boolean) => ({ id: codigo, codigo, nombre: `Nombre de ${codigo}`, descripcionJuridica: "Descripción de la tesis jurídica.", prefijoRadicado: codigo, estadosLegalesPermitidos: ["EnTiempo"], permiteMasivo: false, plazoRespuestaOtDiasHabiles: 15, adjuntosRequeridos: [], activo, empresasHabilitadas: 1 });
const abrir = (ui: React.ReactNode) => act(async () => void render(<ToastProvider>{ui}</ToastProvider>));

describe("tipologías que pasaron a la carta", () => {
  it("retirada es la de la lista y además apagada: si alguien la reactiva, vuelve a ser una más", () => {
    expect(["DP", "DI", "DC", "DCI", "DBN", "DPR", "DLL", "DRP"].every((codigo) => esRetirada({ codigo, activo: false }))).toBe(true);
    expect(["DA", "AN", "AA", "OTRA"].some((codigo) => esRetirada({ codigo, activo: false }))).toBe(false);
    expect(esRetirada({ codigo: "DPR", activo: true })).toBe(false);
  });

  it("el catálogo las muestra como retiradas y no deja encenderlas; una apagada cualquiera sí", async () => {
    apiFetch.mockResolvedValue([t("DPR", false), t("AN", false), t("DA", true)]);
    await abrir(<Catalogo />);
    const fila = (codigo: string) => within(screen.getByText(`Nombre de ${codigo}`).closest("tr")!);
    expect(fila("DPR").getByText("Retirada")).toBeInTheDocument();
    expect(fila("AN").getByText("Inactiva")).toBeInTheDocument();
    expect(fila("DA").getByText("Activa")).toBeInTheDocument();
    const interruptor = async (codigo: string) => {
      fireEvent.click(screen.getByText(`Nombre de ${codigo}`));
      const s = (await screen.findByRole("switch", { name: "Activa en el catálogo" })) as HTMLButtonElement;
      const apagado = s.disabled;
      fireEvent.click(screen.getByRole("button", { name: "Cancelar" }));
      return apagado;
    };
    expect(await interruptor("DPR")).toBe(true);
    expect(await interruptor("AN")).toBe(false);
  });

  it("a la empresa se le habla de otros escritos, sin envío masivo", async () => {
    apiFetch.mockResolvedValue([t("DA", true)]);
    await abrir(<TipologiasEmpresa />);
    expect(screen.getByText("Otros escritos que tu empresa puede enviar")).toBeInTheDocument();
    expect(screen.queryByText("Envío masivo")).toBeNull();
  });

  it("los envíos masivos quedan como historial y llevan a donde se arma ahora", async () => {
    apiFetch.mockResolvedValue([]);
    await abrir(<Lotes />);
    expect(screen.getByRole("heading", { name: "Envíos masivos anteriores" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ir a la bandeja" })).toHaveAttribute("href", "/bandeja");
    expect(screen.getByRole("link", { name: "Ver las cartas" })).toHaveAttribute("href", "/cartas");
  });
});
