import { describe, expect, it } from "vitest";
import { tarjetasExposicion, textoComparendos, textoImpuesto, type ExposicionFlota } from "@/lib/flota/pilares";

describe("textoComparendos", () => {
  it("distingue sin pendientes, con pendientes, con coactivo y los estados sin cifras", () => {
    expect(textoComparendos({ estado: "ok", pendientes: 0, valor: 0, coactivo: 0 })).toMatchObject({ tono: "success", texto: "Sin pendientes" });
    const con = textoComparendos({ estado: "ok", pendientes: 2, valor: 800000, coactivo: 0 });
    expect(con.tono).toBe("warning");
    expect(con.texto).toContain("2 ·");
    expect(textoComparendos({ estado: "ok", pendientes: 2, valor: 800000, coactivo: 1 })).toMatchObject({ tono: "danger", detalle: "1 en cobro coactivo" });
    expect(textoComparendos({ estado: "sin_producto", pendientes: 0, valor: 0, coactivo: 0 }).texto).toBe("Producto no activo");
    expect(textoComparendos({ estado: "no_disponible", pendientes: 0, valor: 0, coactivo: 0 }).texto).toBe("No disponible");
    expect(textoComparendos(undefined).texto).toBe("—");
  });
});

describe("textoImpuesto", () => {
  it("traduce las situaciones de Impuestos y marca la placa que no está en el producto", () => {
    expect(textoImpuesto({ estado: "ok", situacion: "COACTIVO", conDeuda: true, total: 100000 })).toMatchObject({ tono: "danger", texto: "Cobro coactivo" });
    expect(textoImpuesto({ estado: "ok", situacion: "AL_DIA", conDeuda: false, total: null })).toMatchObject({ tono: "success", texto: "Al día" });
    expect(textoImpuesto({ estado: "sin_dato", situacion: null, conDeuda: false, total: null }).texto).toBe("Placa sin consulta");
    expect(textoImpuesto({ estado: "ok", situacion: "NUEVA", conDeuda: false, total: null }).texto).toBe("NUEVA");
  });
});

describe("tarjetasExposicion", () => {
  const base: ExposicionFlota = {
    estadoComparendos: "ok", estadoImpuesto: "ok", evaluadas: 3, truncada: false, placasConComparendos: 2, comparendosPendientes: 3,
    valorComparendos: 750000, comparendosCoactivo: 1, placasConDeudaImpuesto: 2, placasImpuestoCoactivo: 1, totalImpuesto: 1000000,
  };
  it("muestra las cifras y avisa cuando solo se evaluó una parte de la flota", () => {
    const t = tarjetasExposicion({ ...base, truncada: true, evaluadas: 5000 });
    expect(t.comparendos.pie).toContain("3 pendientes en 2 vehículos");
    expect(t.comparendos.pie).toContain("primeras 5.000 placas");
    expect(t.impuesto.cifra).toBe("2");
  });
  it("no inventa ceros cuando el producto no está activo", () => {
    const t = tarjetasExposicion({ ...base, estadoComparendos: "sin_producto", estadoImpuesto: "no_disponible" });
    expect(t.comparendos).toEqual({ cifra: "—", pie: "Producto no activo" });
    expect(t.impuesto).toEqual({ cifra: "—", pie: "No disponible" });
  });
});
