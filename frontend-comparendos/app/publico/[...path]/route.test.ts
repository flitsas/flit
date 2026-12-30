// @vitest-environment node
import { expect, it, vi } from "vitest";
import * as ruta from "./route";

const proxy = vi.hoisted(() => vi.fn(async () => new Response("ok")));
vi.mock("@flit/auth/server", () => ({ createApiProxy: () => proxy }));
vi.mock("@/lib/auth.server", () => ({ COMPARENDOS_PRODUCT: "comparendos" }));

it("lo público solo se lee: reenvía el GET y no atiende ningún otro método", async () => {
  const pedido = new Request("http://prueba.test/publico/membrete/abc/encabezado");
  await ruta.GET(pedido, { params: Promise.resolve({ path: ["membrete", "abc", "encabezado"] }) });
  expect(proxy).toHaveBeenCalledWith(pedido, ["comparendos", "publico", "membrete", "abc", "encabezado"]);
  for (const metodo of ["POST", "PUT", "PATCH", "DELETE"]) expect(ruta).not.toHaveProperty(metodo);
});
