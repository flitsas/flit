// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { COLUMNAS_BANDEJA } from "@/components/bandeja/columnas";
import { TarjetasBandeja } from "@/components/bandeja/TarjetasBandeja";
import { OCULTAS_POR_DEFECTO } from "@/lib/columnas";
import type { FilaBandeja } from "@/lib/tipos";

afterEach(cleanup);

const fila = (extra: Partial<FilaBandeja>) => ({ id: "1", numero: "N1", estadoLegal: "EnTiempo", ventanaDescuento: "Descuento50", finDescuentoVigente: "2026-12-17", ...extra }) as FilaBandeja;
const celda = (clave: string, f: FilaBandeja) => {
  const col = COLUMNAS_BANDEJA.find((c) => c.key === clave)!;
  render(<div data-testid="c">{col.render(f)}</div>);
  return screen.getByTestId("c");
};

describe("Frente 7: tarjetas de la bandeja", () => {
  const props = { ventanas: { Descuento50: 7, Descuento25: 1, SinDescuento: 30, SinFechaBase: 2 }, estadosLegales: { Caducado: 4, Prescrito: 0, Vencido: 9 }, ventanaElegida: "", plazoElegido: "", onVentana: vi.fn(), onPlazo: vi.fn() };

  it("muestran Con 50 %, Con 25 %, Sin descuento, Caducado y Prescrito con su cifra, y ya no «Vencido»", () => {
    render(<TarjetasBandeja {...props} />);
    for (const [nombre, n] of [["Con 50 %", "7"], ["Con 25 %", "1"], ["Sin descuento", "30"], ["Caducado", "4"], ["Prescrito", "0"]]) {
      expect(screen.getByRole("button", { name: new RegExp(`^${nombre}: ${n} comparendo`) })).toBeTruthy();
    }
    expect(screen.queryByText("Vencido")).toBeNull();
    expect(screen.queryByText("En tiempo")).toBeNull();
  });

  it("el clic elige por ventana o por plazo; el segundo clic lo suelta", () => {
    const onVentana = vi.fn();
    const onPlazo = vi.fn();
    const { rerender } = render(<TarjetasBandeja {...props} onVentana={onVentana} onPlazo={onPlazo} />);
    fireEvent.click(screen.getByRole("button", { name: /^Con 25 %/ }));
    expect(onVentana).toHaveBeenLastCalledWith("Descuento25");
    fireEvent.click(screen.getByRole("button", { name: /^Prescrito/ }));
    expect(onPlazo).toHaveBeenLastCalledWith("Prescrito");
    rerender(<TarjetasBandeja {...props} onVentana={onVentana} onPlazo={onPlazo} ventanaElegida="Descuento25" />);
    fireEvent.click(screen.getByRole("button", { name: /^Con 25 %/ }));
    expect(onVentana).toHaveBeenLastCalledWith("");
  });

  it("sin contadores todavía pinta un guion, no un 0", () => {
    render(<TarjetasBandeja {...props} ventanas={null} estadosLegales={null} />);
    expect(screen.getAllByText("—")).toHaveLength(5);
  });

  it("si el servidor aún no manda ventanasDescuento, esas tres van con guion y las otras dos con su cifra", () => {
    render(<TarjetasBandeja {...props} ventanas={null} />);
    expect(screen.getAllByText("—")).toHaveLength(3);
    expect(screen.getByRole("button", { name: /^Caducado: 4/ })).toBeTruthy();
  });
});

describe("Frente 7: columnas de la bandeja", () => {
  it("«Estado legal» ya no está; sí Ventana, Fin del descuento, Plazo legal y Etapa en SIMIT, visibles por defecto", () => {
    const encabezados = COLUMNAS_BANDEJA.map((c) => c.header);
    expect(encabezados).not.toContain("Estado legal");
    expect(COLUMNAS_BANDEJA.some((c) => c.key === "semaforo")).toBe(false);
    for (const h of ["Ventana de descuento", "Fin del descuento", "Plazo legal", "Etapa en SIMIT"]) expect(encabezados).toContain(h);
    for (const k of ["ventana", "finDescuento", "plazoLegal", "etapaSimit"]) expect(OCULTAS_POR_DEFECTO).not.toContain(k);
  });

  it("Plazo legal: «Caducado el {fecha}» o «Prescrito el {fecha}»; vacía en lo demás; nunca dice qué hacer", () => {
    expect(celda("plazoLegal", fila({ estadoLegal: "Caducado", fechaCaducidad: "2026-11-03" })).textContent).toMatch(/^Caducado el 03 de nov de 2026$/);
    cleanup();
    expect(celda("plazoLegal", fila({ estadoLegal: "Prescrito", fechaPrescripcion: "2029-11-03" })).textContent).toMatch(/^Prescrito el 03 de nov de 2029$/);
    for (const e of ["SinNotificar", "EnTiempo", "Vencido"]) {
      cleanup();
      expect(celda("plazoLegal", fila({ estadoLegal: e })).textContent).toBe("");
    }
  });

  it("Etapa en SIMIT: su texto, o guion si la fuente no la dice", () => {
    expect(celda("etapaSimit", fila({ etapaSimit: "CobroCoactivo" })).textContent).toBe("Cobro coactivo");
    cleanup();
    expect(celda("etapaSimit", fila({ etapaSimit: null })).textContent).toBe("—");
    cleanup();
    expect(celda("etapaSimit", fila({})).textContent).toBe("—");
  });
});
