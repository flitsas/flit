import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ResultadoConsulta, etiquetaDeClave, interpretarDatos } from "@/components/consulta/ResultadoConsulta";
import { calcularRecarga, leyendaCupo } from "@/lib/habilitaciones/recarga";
import { validarHabilitacion } from "@/components/habilitaciones/FormularioHabilitacion";

const campos = { cliente: "", servicio: "", precio: "", cupo: "", inicio: "", fin: "", correo: "" };

describe("interpretarDatos", () => {
  it("convierte un objeto JSON en filas con rótulo en español", () => {
    const r = interpretarDatos('{"estado_licencia":"Activa","puntos":0,"bloqueado":false,"vencimiento":null}');
    expect(r.tipo).toBe("campos");
    if (r.tipo !== "campos") return;
    expect(r.filas.map((c) => [c.etiqueta, c.valor])).toEqual([
      ["Estado licencia", "Activa"],
      ["Puntos", "0"],
      ["Bloqueado", "No"],
      ["Vencimiento", "Sin dato"],
    ]);
  });

  it("aplana objetos y listas anidados en grupos con sangría, sin JSON crudo", () => {
    const r = interpretarDatos('{"DATA":{"estado":"UTILIZADO","certificados":[{"categoria":"B1"}]},"SIGNATURE":{"message":"ok"}}');
    if (r.tipo !== "campos") throw new Error("se esperaban campos");
    expect(r.filas).toEqual([
      { nivel: 0, etiqueta: "Data" },
      { nivel: 1, etiqueta: "Estado", valor: "UTILIZADO" },
      { nivel: 1, etiqueta: "Certificados" },
      { nivel: 2, etiqueta: "Certificados 1" },
      { nivel: 3, etiqueta: "Categoria", valor: "B1" },
      { nivel: 0, etiqueta: "Signature" },
      { nivel: 1, etiqueta: "Message", valor: "ok" },
    ]);
    expect(r.filas.some((f) => f.valor?.includes("{"))).toBe(false);
  });

  it("una lista de datos simples se une en una sola línea", () => {
    const r = interpretarDatos('{"placas":["ABC123","XYZ987"],"vacio":[]}');
    if (r.tipo !== "campos") throw new Error("se esperaban campos");
    expect(r.filas).toEqual([
      { nivel: 0, etiqueta: "Placas", valor: "ABC123, XYZ987" },
      { nivel: 0, etiqueta: "Vacio", valor: "Ninguno" },
    ]);
  });

  it("deja el texto tal cual cuando no es JSON y reformatea JSON de otro tipo", () => {
    expect(interpretarDatos("Respuesta simple")).toEqual({ tipo: "texto", texto: "Respuesta simple" });
    expect(interpretarDatos("[1,2]")).toMatchObject({ tipo: "campos", filas: [{ etiqueta: "Resultado 1", valor: "1" }, { etiqueta: "Resultado 2", valor: "2" }] });
    expect(interpretarDatos('"solo texto"')).toEqual({ tipo: "texto", texto: '"solo texto"' });
  });

  it("sin datos", () => {
    expect(interpretarDatos(null)).toEqual({ tipo: "vacio" });
    expect(interpretarDatos("   ")).toEqual({ tipo: "vacio" });
  });

  it("humaniza claves técnicas", () => {
    expect(etiquetaDeClave("fechaVencimiento")).toBe("Fecha vencimiento");
    expect(etiquetaDeClave("estado_licencia")).toBe("Estado licencia");
  });
});

describe("ResultadoConsulta", () => {
  const json = '{"estado_licencia":"Activa","puntos":0}';

  it("muestra el resumen por defecto y la vista JSON formateada al cambiar", () => {
    render(<ResultadoConsulta mensaje="Consulta realizada." datos={json} />);
    expect(screen.getByText("Estado licencia")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "JSON" }));
    const pre = screen.getByLabelText("Respuesta en formato JSON");
    expect(pre.textContent).toBe('{\n  "estado_licencia": "Activa",\n  "puntos": 0\n}');
  });

  it("copia el JSON al portapapeles", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.assign(navigator, { clipboard: { writeText } });
    render(<ResultadoConsulta mensaje="ok" datos={json} />);
    fireEvent.click(screen.getByRole("button", { name: "JSON" }));
    fireEvent.click(screen.getByRole("button", { name: "Copiar" }));
    expect(writeText).toHaveBeenCalledWith('{\n  "estado_licencia": "Activa",\n  "puntos": 0\n}');
  });

  it("sin datos avisa en lugar de mostrar una caja vacía", () => {
    render(<ResultadoConsulta mensaje="ok" datos={null} />);
    expect(screen.getByText("El proveedor respondió sin datos para mostrar.")).toBeInTheDocument();
  });
});

describe("recarga por valor pagado", () => {
  it("divide el valor entre el precio y deja el sobrante", () => {
    expect(calcularRecarga(11_000_000, 1_800)).toEqual({ consultas: 6111, sobrante: 200 });
  });

  it("no calcula con valores que no sirven", () => {
    expect(calcularRecarga(0, 1800)).toBeNull();
    expect(calcularRecarga(1000, 0)).toBeNull();
    expect(calcularRecarga(1000, 1800)).toEqual({ consultas: 0, sobrante: 1000 });
  });

  it("lee el cupo en lenguaje normal", () => {
    expect(leyendaCupo(0, 500)).toBe("Sin consultas disponibles");
    expect(leyendaCupo(120, 500)).toMatch(/Quedan 120 de 500/);
  });
});

describe("validación de habilitación", () => {
  it("pide cliente, servicio, precio y cupo", () => {
    const e = validarHabilitacion(campos, "2026-12-04");
    expect(Object.keys(e).sort()).toEqual(["cliente", "cupo", "precio", "servicio"]);
  });

  it("acepta una habilitación completa y rechaza un fin anterior al inicio", () => {
    const ok = { cliente: "c", servicio: "s", precio: "1800", cupo: "500", inicio: "2026-12-04", fin: "", correo: "" };
    expect(validarHabilitacion(ok, "2026-12-04")).toEqual({});
    expect(validarHabilitacion({ ...ok, fin: "2026-12-01" }, "2026-12-04").fin).toMatch(/anterior/);
    expect(validarHabilitacion({ ...ok, correo: "malo" }, "2026-12-04").correo).toMatch(/correo válido/);
  });
});
