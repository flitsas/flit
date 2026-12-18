import { describe, expect, it } from "vitest";
import { textoResultadoImpuesto, textoResultadoExterno, urlWebhookValida } from "@/lib/flota/integraciones";
import { textoComparendos } from "@/lib/flota/pilares";

describe("integraciones", () => {
  it("valida la URL del webhook como lo hace el servidor", () => {
    expect(urlWebhookValida("https://cliente.com/hook")).toBe(true);
    expect(urlWebhookValida("http://cliente.com/hook")).toBe(false);
    expect(urlWebhookValida("https://localhost/x")).toBe(false);
    expect(urlWebhookValida("https://u:p@cliente.com/x")).toBe(false);
    expect(urlWebhookValida("https://intranet/x")).toBe(false);
    expect(urlWebhookValida("no es url")).toBe(false);
  });
  it("resume el resultado de la consulta externa", () => {
    expect(textoResultadoExterno({ consultadas: 3, vigentes: 1, sinPresupuesto: 0, errores: 0, restantes: 0 })).toBe("3 consultadas · 1 ya vigentes");
    expect(textoResultadoExterno({ consultadas: 3, vigentes: 0, sinPresupuesto: 2, errores: 1, restantes: 4 })).toContain("4 por consultar");
  });
  it("marca en la tabla que el dato viene de una consulta externa", () => {
    const t = textoComparendos({ estado: "ok", pendientes: 1, valor: 100000, coactivo: 0, consultadoEn: "2026-12-17T10:00:00Z" });
    expect(t.detalle).toBe("consulta externa del 2026-12-17");
  });
  it("resume la consulta de impuesto con sus casos especiales", () => {
    const t = textoResultadoImpuesto({ consultadas: 2, vigentes: 0, sinCobertura: 1, noAplica: 1, sinDatos: 0, sinPresupuesto: 0, errores: 1, restantes: 0 });
    expect(t).toContain("1 en departamentos sin fuente");
    expect(t).toContain("1 de servicio público (no aplica)");
    expect(t).toContain("1 con error");
  });
});
