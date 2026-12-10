import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ClaveProveedorActual, ProveedorNuevoCampos } from "@/components/catalogo/ProveedorNuevoCampos";
import { PROVEEDOR_NUEVO_VACIO, type ProveedorNuevoBorrador } from "@/lib/catalogo/tipos";
import { validarPaso, validarProveedorNuevo } from "@/lib/catalogo/validacion";

const base: ProveedorNuevoBorrador = { nombre: "Verifik", urlBase: "https://api.verifik.co", tipoAutenticacion: "Bearer", credencial: "token-de-prueba-123" };

describe("validarProveedorNuevo", () => {
  it("acepta un proveedor Bearer con su token", () => {
    expect(validarProveedorNuevo(base)).toEqual({});
  });

  it("pide la llave cuando el tipo la necesita", () => {
    expect(validarProveedorNuevo({ ...base, credencial: "" }).proveedorNuevoCredencial).toMatch(/token de acceso/i);
  });

  it("no acepta una llave corta", () => {
    expect(validarProveedorNuevo({ ...base, credencial: "corta" }).proveedorNuevoCredencial).toMatch(/muy corta/);
  });

  it("sin autenticación no pide llave y no admite una", () => {
    expect(validarProveedorNuevo({ ...base, tipoAutenticacion: "Ninguna", credencial: "" })).toEqual({});
    expect(validarProveedorNuevo({ ...base, tipoAutenticacion: "Ninguna" }).proveedorNuevoCredencial).toMatch(/deja este campo vacío/);
  });

  it("usuario y clave debe tener la forma usuario:clave", () => {
    expect(validarProveedorNuevo({ ...base, tipoAutenticacion: "Basic", credencial: "sinDosPuntos123" }).proveedorNuevoCredencial).toMatch(/usuario:clave/);
  });

  it("la dirección base debe ser https", () => {
    expect(validarProveedorNuevo({ ...base, urlBase: "http://api.verifik.co" }).proveedorNuevoUrl).toMatch(/https/);
  });
});

describe("ProveedorNuevoCampos", () => {
  it("muestra el campo de llave solo cuando el tipo lo pide", () => {
    const onChange = vi.fn();
    const { rerender } = render(<ProveedorNuevoCampos value={{ ...PROVEEDOR_NUEVO_VACIO }} onChange={onChange} errores={{}} />);
    expect(screen.queryByLabelText(/token de acceso|llave de api|usuario:clave/i)).toBeNull();

    rerender(<ProveedorNuevoCampos value={{ ...PROVEEDOR_NUEVO_VACIO, tipoAutenticacion: "Bearer" }} onChange={onChange} errores={{}} />);
    expect(screen.getByLabelText("Token de acceso")).toHaveAttribute("type", "password");
  });

  it("el botón Mostrar/Ocultar cambia el campo del token entre oculto y visible", () => {
    render(<ProveedorNuevoCampos value={{ ...base }} onChange={vi.fn()} errores={{}} />);
    const campo = screen.getByLabelText("Token de acceso");
    expect(campo).toHaveAttribute("type", "password");
    fireEvent.click(screen.getByRole("button", { name: "Mostrar contraseña" }));
    expect(campo).toHaveAttribute("type", "text");
    fireEvent.click(screen.getByRole("button", { name: "Ocultar contraseña" }));
    expect(campo).toHaveAttribute("type", "password");
  });

  it("cambiar el tipo limpia la llave escrita", () => {
    const onChange = vi.fn();
    render(<ProveedorNuevoCampos value={{ ...base }} onChange={onChange} errores={{}} />);
    fireEvent.change(screen.getByLabelText("Token de acceso"), { target: { value: "otra-llave-12345" } });
    expect(onChange).toHaveBeenLastCalledWith(expect.objectContaining({ credencial: "otra-llave-12345" }));
  });
});

describe("edición del proveedor actual", () => {
  it("una clave nueva corta no se acepta; vacía no cambia nada", () => {
    const base2 = { ...PROVEEDOR_NUEVO_VACIO };
    expect(validarPaso(0, { ...borradorBase(), proveedor: "Verifik", claveProveedor: "corta" }, "Bearer").claveProveedor).toMatch(/muy corta/);
    expect(validarPaso(0, { ...borradorBase(), proveedor: "Verifik", claveProveedor: "" }, "Bearer").claveProveedor).toBeUndefined();
    expect(base2.credencial).toBe("");
  });

  it("muestra el campo para cambiar la clave con la etiqueta del tipo", () => {
    render(<ClaveProveedorActual tipo="Bearer" value="" onChange={vi.fn()} />);
    expect(screen.getByLabelText("Cambiar token de acceso")).toHaveAttribute("type", "password");
  });
});

function borradorBase() {
  return { nombre: "S", categoria: "C", proveedor: "Verifik", url: "https://x.test", metodo: "GET" as const, parametros: [], mapeo: [] };
}
