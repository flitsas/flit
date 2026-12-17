import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { COLUMNAS_BANDEJA } from "@/components/bandeja/columnas";
import { MenuFiltros } from "@/components/bandeja/MenuFiltros";
import { OCULTAS_POR_DEFECTO, leerOcultas } from "@/lib/columnas";
import { aQuery, contarFiltros, etiquetasAplicadas, FILTROS_VACIOS, filtrosAParams, filtrosDeParams, quitarEtiqueta } from "@/lib/filtros";
import type { FilaBandeja } from "@/lib/tipos";

afterEach(cleanup);
const plazo = COLUMNAS_BANDEJA.find((c) => c.key === "plazoRespuesta")!;

describe("plazo de respuesta de la bandeja", () => {
  it("muestra la fecha y los días calendario que entrega el servidor, y deja vacía la celda nula", () => {
    const { rerender } = render(<div>{plazo.render({ plazoRespuesta: { fechaLimite: "2026-11-20", diasVencidos: 26 } } as FilaBandeja)}</div>);
    expect(screen.getByText("20 de nov de 2026")).toBeInTheDocument();
    expect(screen.getByText("lleva 26 días vencido, en días calendario desde la fecha límite")).toBeInTheDocument();
    rerender(<div data-testid="celda">{plazo.render({ plazoRespuesta: null } as FilaBandeja)}</div>);
    expect(screen.getByTestId("celda")).toBeEmptyDOMElement();
  });

  it("el singular dice «1 día»", () => {
    render(<div>{plazo.render({ plazoRespuesta: { fechaLimite: "2026-11-20", diasVencidos: 1 } } as FilaBandeja)}</div>);
    expect(screen.getByText("lleva 1 día vencido, en días calendario desde la fecha límite")).toBeInTheDocument();
  });

  it("el siguiente paso conserva el aviso de plazo vencido debajo de la acción que tiene más prioridad", () => {
    const paso = COLUMNAS_BANDEJA.find((c) => c.key === "siguientePaso")!;
    const base = { codigo: "AsignarConductor", texto: "Falta el conductor responsable", seccion: "Contraventor", urgencia: "Revisar", dias: null, fecha: null } as const;
    const { rerender } = render(<div>{paso.render({ siguientePaso: { ...base, ademas: "El organismo no ha respondido en el plazo" } } as unknown as FilaBandeja)}</div>);
    expect(screen.getByText("Falta el conductor responsable")).toBeInTheDocument();
    expect(screen.getByText("El organismo no ha respondido en el plazo")).toBeInTheDocument();
    rerender(<div>{paso.render({ siguientePaso: base } as unknown as FilaBandeja)}</div>);
    expect(screen.queryByText("El organismo no ha respondido en el plazo")).toBeNull();
  });

  it("queda visible y exportable aun con preferencias guardadas antes de existir", () => {
    const claves = COLUMNAS_BANDEJA.map((c) => c.key);
    const ocultas = leerOcultas(JSON.stringify({ ocultas: ["dp"], conocidas: ["numero", "dp"] }), claves, OCULTAS_POR_DEFECTO);
    expect(plazo.header).toBe("Plazo de respuesta");
    expect(ocultas).not.toContain("plazoRespuesta");
    expect(claves.filter((c) => !ocultas.includes(c))).toContain("plazoRespuesta");
  });

  it("conserva búsqueda, paginación y filtro en URL; omite el filtro apagado y su etiqueta solo quita ese filtro", () => {
    const f = { ...FILTROS_VACIOS, buscar: "AAA123", sinRespuestaFueraDePlazo: true };
    const p = filtrosAParams(f, { orden: "", descendente: false, pagina: 3, tamano: 50, empresa: null });
    const vuelta = filtrosDeParams(p);
    expect(vuelta.filtros).toEqual(f);
    expect(vuelta.vista.pagina).toBe(3);
    expect(aQuery(f)).toMatchObject({ buscar: "AAA123", sinRespuestaFueraDePlazo: true });
    expect(contarFiltros(f)).toBe(1);
    expect(etiquetasAplicadas(f)).toContainEqual({ clave: "sinRespuestaFueraDePlazo", texto: "Sin respuesta fuera de plazo" });
    const sin = quitarEtiqueta(f, "sinRespuestaFueraDePlazo");
    expect(sin.buscar).toBe("AAA123");
    expect(aQuery(sin).sinRespuestaFueraDePlazo).toBeUndefined();
    expect(filtrosAParams(sin).has("sinRespuestaFueraDePlazo")).toBe(false);
  });

  it("el menú conserva el borrador hasta Aplicar; Escape lo descarta y devuelve el foco", () => {
    const onAplicar = vi.fn();
    render(<MenuFiltros aplicados={FILTROS_VACIOS} onAplicar={onAplicar} empresa={null} nombres={{}} onNombres={vi.fn()} />);
    const abrir = () => {
      fireEvent.click(screen.getByRole("button", { name: "Filtros" }));
      fireEvent.click(screen.getByRole("button", { name: "Sin respuesta fuera de plazo" }));
    };
    abrir();
    fireEvent.click(screen.getByRole("radio", { name: "Sin respuesta fuera de plazo" }));
    expect(onAplicar).not.toHaveBeenCalled();
    fireEvent.keyDown(document, { key: "Escape" });
    expect(screen.getByRole("button", { name: "Filtros" })).toHaveFocus();
    abrir();
    expect(screen.getByRole("radio", { name: "Sin filtrar" })).toBeChecked();
    fireEvent.click(screen.getByRole("radio", { name: "Sin respuesta fuera de plazo" }));
    fireEvent.click(screen.getByRole("button", { name: "Aplicar" }));
    expect(onAplicar).toHaveBeenCalledExactlyOnceWith({ ...FILTROS_VACIOS, sinRespuestaFueraDePlazo: true });
  });
});
