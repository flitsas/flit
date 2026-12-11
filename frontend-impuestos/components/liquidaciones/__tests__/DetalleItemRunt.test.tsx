import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/react";
import { DetalleItem } from "@/components/liquidaciones/DetalleItem";
import { BanderasProvider } from "@/lib/banderas";
import { detalle, fetchPorRuta } from "./fixtures";

// Uso de ejemplo: en /liquidaciones/L/items/I, con la bandera del visor encendida (DEV), «Ver respuesta RUNT completa»
// abre el visor (C8); el enlace «Ver todas las ejecuciones de la placa» lleva al detalle de la placa (B6).

vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones/L/items/I",
  useRouter: () => ({ replace: vi.fn(), push: vi.fn(), refresh: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
  notFound: () => {
    throw new Error("NEXT_NOT_FOUND");
  },
}));

afterEach(() => vi.unstubAllGlobals());

function montar(visorRunt: boolean) {
  vi.stubGlobal(
    "fetch",
    fetchPorRuta([
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items\/I\/runt/, () => Response.json({ disponible: false })],
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items\/I(\?|$)/, () => Response.json(detalle({ id: "I", liquidacionId: "L" }))],
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L(\?|$)/, () => Response.json({ code: "X" }, { status: 404 })],
    ]),
  );
  render(
    <BanderasProvider value={{ visorRunt, atributosFlota: false }}>
      <DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin={false} />
    </BanderasProvider>,
  );
}

describe("DetalleItem — C8 visor del RUNT y enlace al detalle de la placa", () => {
  it("con la bandera encendida abre el visor", async () => {
    montar(true);
    fireEvent.click(await screen.findByRole("button", { name: "Ver respuesta RUNT completa" }));
    expect(await screen.findByText("La respuesta completa del RUNT no está disponible para esta ejecución")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ver todas las ejecuciones de la placa" })).toHaveAttribute("href", "/liquidaciones/placas/ABC123");
  });

  it("con la bandera apagada no hay botón", async () => {
    montar(false);
    await screen.findByRole("link", { name: "Ver todas las ejecuciones de la placa" });
    expect(screen.queryByRole("button", { name: "Ver respuesta RUNT completa" })).toBeNull();
  });
});
