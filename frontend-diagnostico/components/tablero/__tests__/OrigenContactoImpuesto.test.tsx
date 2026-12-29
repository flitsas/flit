import { describe, expect, it } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { VistaDetalleCelda } from "@/components/tablero/DetalleCelda";
import { lineasOrigenContacto, type ContactoImpuestoAplicado } from "@/lib/tablero/detalle";
import { detalle, impuestoConVigencias } from "@/lib/tablero/__tests__/datosDetalle";

// Uso de ejemplo: el detalle de la celda de impuesto (DetalleCelda.contacto_impuesto, Diagnóstico 1.10.0, HU #14959 D5) pinta
// «Origen del contacto del propietario»: de dónde salió la dirección, el correo y el teléfono enviados al impuesto (RUNT,
// configuración de la compañía o ninguno). Nunca los datos de contacto. Sin contacto_impuesto (otra fuente o API anterior) no
// hay bloque.

const aplicado = (c: Partial<ContactoImpuestoAplicado> = {}): ContactoImpuestoAplicado => ({
  estado: "APLICADO",
  contacto: "General",
  direccion: "RUNT",
  correo: "CONFIGURACION",
  telefono: "NINGUNO",
  ...c,
});

function pintar(contacto: ContactoImpuestoAplicado | undefined) {
  const d = { ...impuestoConVigencias(), ...(contacto ? { contacto_impuesto: contacto } : {}) };
  return render(<VistaDetalleCelda detalle={d} />);
}

const bloque = () => screen.getByRole("list", { name: "Origen del contacto del propietario" });

describe("D5 — origen del contacto en el detalle de la celda de impuesto", () => {
  it("el RUNT no trae el correo: «Correo: configuración de la compañía (General)»", () => {
    pintar(aplicado());
    expect(within(bloque()).getByText("Correo: configuración de la compañía (General)")).toBeInTheDocument();
    expect(within(bloque()).getByText("Dirección: RUNT")).toBeInTheDocument();
    expect(within(bloque()).getByText("Teléfono: ninguno")).toBeInTheDocument();
  });

  it("el RUNT trae el dato: «Correo: RUNT»", () => {
    pintar(aplicado({ correo: "RUNT" }));
    expect(within(bloque()).getByText("Correo: RUNT")).toBeInTheDocument();
  });

  it("Impuestos no responde: «Contacto: RUNT (configuración no disponible)»", () => {
    pintar({ estado: "NO_DISPONIBLE", contacto: null, direccion: "RUNT", correo: "NINGUNO", telefono: "RUNT" });
    expect(within(bloque()).getByText("Contacto: RUNT (configuración no disponible)")).toBeInTheDocument();
  });

  it("compañía sin contacto: «Contacto: RUNT (sin contacto configurado)»", () => {
    pintar({ estado: "SIN_CONFIGURACION", contacto: null, direccion: "RUNT", correo: "RUNT", telefono: "NINGUNO" });
    expect(within(bloque()).getByText("Contacto: RUNT (sin contacto configurado)")).toBeInTheDocument();
  });

  it("sin contacto_impuesto (otra fuente o API 1.9.0) no hay bloque", () => {
    pintar(undefined);
    expect(screen.queryByRole("list", { name: "Origen del contacto del propietario" })).toBeNull();
    render(<VistaDetalleCelda detalle={detalle("RUNT", { contacto_impuesto: aplicado() })} />);
    expect(screen.queryByRole("list", { name: "Origen del contacto del propietario" })).toBeNull();
  });

  it("contrato: nunca pinta datos de contacto, solo el origen; valores fuera del enum caen en «ninguno»", () => {
    const lineas = lineasOrigenContacto({ ...aplicado(), telefono: "OTRO" as never });
    expect(lineas).toEqual(["Dirección: RUNT", "Correo: configuración de la compañía (General)", "Teléfono: ninguno"]);
    expect(lineasOrigenContacto(aplicado({ contacto: null }))).toContain("Correo: configuración de la compañía");
  });
});
