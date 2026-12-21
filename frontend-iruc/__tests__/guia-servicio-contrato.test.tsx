import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { GuiaServicioApi } from "@/components/integracion/GuiaServicioApi";
import { contratoTeorico, type ContratoServicio } from "@/lib/catalogo/contrato";
import type { DetalleServicio } from "@/lib/catalogo/repositorio";
import { habilitaciones } from "@/lib/habilitaciones/repositorio";

const teorico = contratoTeorico("CONSULTA-FICHA", [{ nombre: "placa", origen: "usuario", etiqueta: "Placa" }], ["Marca"]);
const probado: ContratoServicio = { ...teorico, origen: "probado", probadoEn: "2026-12-21T15:00:00+00:00" };

const habilitado = {
  codigo: "CONSULTA-FICHA",
  nombre: "Consulta de ficha",
  campoConsulta: "Placa",
  claveConsulta: "placa",
  camposRespuesta: ["Marca"],
  onCerrar: () => {},
};
const etiqueta = (texto: string) => screen.queryByRole("status", { name: `Estado: ${texto}` });
const pestana = (nombre: string) => fireEvent.click(screen.getByRole("tab", { name: nombre }));

afterEach(() => vi.unstubAllGlobals());

describe("HU15199 · contrato en la guía del cliente", () => {
  it("Guía con contrato: Cómo pedirlo, Respuesta correcta y Si algo falla con la etiqueta del origen", () => {
    render(<GuiaServicioApi {...habilitado} contrato={teorico} />);
    const pestanas = within(screen.getByRole("tablist", { name: "Contrato del servicio" }));
    expect(pestanas.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Cómo pedirlo", "Respuesta correcta (200)", "Si algo falla"]);
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    expect(screen.getByLabelText("Solicitud", { selector: "pre" })).toHaveTextContent("/api/v1/external/iruc/consultas/CONSULTA-FICHA");
    // Los ejemplos para copiar conservan su formato, sin sangría añadida.
    expect(screen.getByText(/identificador: int-/).textContent).toContain("\nsecreto:       se muestra una sola vez");

    pestana("Respuesta correcta (200)");
    expect(screen.getByLabelText("Respuesta 200", { selector: "pre" })).toHaveTextContent('"Marca": "texto de ejemplo"');

    pestana("Si algo falla");
    expect(screen.getByRole("cell", { name: "proveedor_no_responde" })).toBeInTheDocument();
  });

  it("Probado: la etiqueta dice «Probado con el proveedor»", () => {
    render(<GuiaServicioApi {...habilitado} contrato={probado} />);
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();
    expect(etiqueta("Ejemplo teórico")).toBeNull();
  });

  it("toma el contrato guardado del catálogo, con cargador de FLIT mientras llega", async () => {
    const detalle: DetalleServicio = {
      estado: "Activo",
      contrato: probado,
      borrador: { nombre: "n", categoria: "c", proveedor: "p", url: "", metodo: "POST", parametros: [], mapeo: [] },
    };
    let resolver: (d: DetalleServicio) => void = () => {};
    const cargarDetalle = vi.fn(() => new Promise<DetalleServicio>((r) => (resolver = r)));
    render(<GuiaServicioApi codigo="CONSULTA-FICHA" nombre="n" onCerrar={() => {}} cargarDetalle={cargarDetalle} />);
    expect(screen.getByRole("status", { name: "Cargando el contrato del servicio…" })).toBeInTheDocument();

    await act(async () => resolver(detalle));
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();
  });

  it("Sin contrato guardado: arma el teórico y lo etiqueta", () => {
    render(<GuiaServicioApi {...habilitado} />);
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    pestana("Respuesta correcta (200)");
    expect(screen.getByLabelText("Respuesta 200", { selector: "pre" })).toHaveTextContent('"Marca": "texto de ejemplo"');
  });

  it("Datos personales: muestra los valores enmascarados del contrato y nada del proveedor", () => {
    render(<GuiaServicioApi {...habilitado} contrato={probado} />);
    expect(screen.getByText(/no se muestran datos personales/)).toBeInTheDocument();
    pestana("Respuesta correcta (200)");
    const respuesta = JSON.parse(screen.getByLabelText("Respuesta 200", { selector: "pre" }).textContent ?? "");
    expect(respuesta).toEqual(probado.contenido.respuestaCorrecta.cuerpo);
    expect(document.body.textContent).not.toMatch(/proveedorId|credencial|ejemplo\.test/i);
  });

  it("la habilitación de la compañía trae el contrato desde /servicios", async () => {
    const fetch = vi.fn().mockResolvedValue({ status: 200, ok: true, json: async () => [{ id: "h1", contrato: probado }] });
    vi.stubGlobal("fetch", fetch);
    const [propia] = await habilitaciones.listarPropias();
    expect(fetch.mock.calls[0][0]).toBe("/api/v1/iruc/servicios");
    expect(propia.contrato?.origen).toBe("probado");
  });
});
