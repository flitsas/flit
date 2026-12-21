import { readFileSync } from "node:fs";
import path from "node:path";
import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { WizardServicio } from "@/components/catalogo/WizardServicio";
import { ApiError } from "@/lib/api";
import { catalogo } from "@/lib/catalogo/api";
import { contratoTeorico, type ContratoServicio, type PruebaContrato } from "@/lib/catalogo/contrato";
import type { CatalogoRepositorio } from "@/lib/catalogo/repositorio";
import type { BorradorServicio } from "@/lib/catalogo/tipos";

vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn() }) }));

const BORRADOR: BorradorServicio = {
  nombre: "Consulta de ficha",
  categoria: "Consulta vehicular",
  proveedor: "Proveedor Alfa",
  url: "https://api.ejemplo.test/consulta",
  metodo: "POST",
  parametros: [{ nombre: "placa", origen: "usuario", etiqueta: "Placa", valorFijo: "", ubicacion: "cuerpo" }],
  mapeo: [{ campoProveedor: "vehiculo.marca", campoIruc: "Marca" }],
};

const teorico = () => contratoTeorico("CONSULTA-FICHA", BORRADOR.parametros, ["Marca"]);
const probado = (): ContratoServicio => ({ ...teorico(), origen: "probado", probadoEn: "2026-12-21T15:00:00+00:00" });

function repoFalso(cambios: Partial<CatalogoRepositorio> = {}): CatalogoRepositorio {
  const servicio = { id: "1", codigo: "CONSULTA-FICHA", nombre: "Consulta de ficha", categoria: "Consulta vehicular", proveedor: "Proveedor Alfa", estado: "Activo" as const };
  return {
    listar: vi.fn().mockResolvedValue([servicio]),
    categorias: vi.fn().mockResolvedValue([]),
    proveedores: vi.fn().mockResolvedValue(["Proveedor Alfa"]),
    obtener: vi.fn(),
    publicar: vi.fn().mockResolvedValue(servicio),
    actualizar: vi.fn().mockResolvedValue(servicio),
    probarContrato: vi.fn().mockResolvedValue({ contrato: probado(), pruebaContrato: "comprobante-1" } satisfies PruebaContrato),
    eliminar: vi.fn(),
    ...cambios,
  };
}

async function enMapeo(props: Partial<React.ComponentProps<typeof WizardServicio>> = {}) {
  const repo = props.repo ?? repoFalso();
  render(<WizardServicio modo="edicion" codigo="CONSULTA-FICHA" inicial={BORRADOR} {...props} repo={repo} />);
  await act(async () => {});
  fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
  fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
  return repo;
}

const botonProbar = () => screen.getByRole("button", { name: "Probar con un dato de ejemplo" });
const pulsar = async (nombre: string | RegExp) => {
  await act(async () => {
    fireEvent.click(screen.getByRole("button", { name: nombre }));
  });
};
const etiqueta = (texto: string) => screen.queryByRole("status", { name: `Estado: ${texto}` });

afterEach(() => vi.unstubAllGlobals());

describe("HU15198 · contrato en el paso Mapeo", () => {
  it("Teórico: muestra las tres pestañas con la etiqueta «Ejemplo teórico»", async () => {
    await enMapeo();
    const pestanas = within(screen.getByRole("tablist", { name: "Contrato del servicio" }));
    expect(pestanas.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Solicitud", "Respuesta correcta (200)", "Si algo falla"]);
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    expect(screen.getByLabelText("Solicitud", { selector: "pre" })).toHaveTextContent("POST /api/v1/external/iruc/consultas/CONSULTA-FICHA");
  });

  it("Probar: cargador de FLIT, botón en espera y luego el contrato probado", async () => {
    let resolver: (p: PruebaContrato) => void = () => {};
    const probarContrato = vi.fn(() => new Promise<PruebaContrato>((r) => (resolver = r)));
    await enMapeo({ repo: repoFalso({ probarContrato }) });

    await pulsar("Probar con un dato de ejemplo");
    expect(screen.getByRole("status", { name: "Consultando al proveedor…" })).toBeInTheDocument();
    expect(botonProbar()).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(botonProbar());
    expect(probarContrato).toHaveBeenCalledTimes(1);

    await act(async () => resolver({ contrato: probado(), pruebaContrato: "c" }));
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();
    expect(etiqueta("Ejemplo teórico")).toBeNull();
    expect(screen.getByText("Probado el 21/12/2026 10:00")).toBeInTheDocument();
    expect(screen.queryByRole("status", { name: "Consultando al proveedor…" })).toBeNull();
    expect(screen.getByText(/Prueba lista/)).toBeInTheDocument();
  });

  it("Si algo falla: los cinco errores; el 502 no descuenta cupo", async () => {
    await enMapeo();
    fireEvent.click(screen.getByRole("tab", { name: "Si algo falla" }));
    const filas = within(screen.getByRole("table")).getAllByRole("row").slice(1);
    expect(filas.map((f) => within(f).getAllByRole("cell").slice(0, 2).map((c) => c.textContent).join(" "))).toEqual([
      "400 dato_requerido",
      "401 pase_vencido",
      "404 no_habilitado",
      "409 cupo_agotado",
      "502 proveedor_no_responde",
    ]);
    expect(filas[4]).toHaveTextContent("No descuenta cupo ni se cobra.");
  });

  it("Proveedor caído: error con «Reintentar» y se conserva el contrato teórico", async () => {
    const probarContrato = vi
      .fn()
      .mockRejectedValueOnce(new ApiError(502, "Error 502", undefined, undefined, "El proveedor no respondió. El contrato guardado no cambió."))
      .mockResolvedValueOnce({ contrato: probado(), pruebaContrato: "c" });
    await enMapeo({ repo: repoFalso({ probarContrato }) });

    await pulsar("Probar con un dato de ejemplo");
    expect(screen.getByRole("alert")).toHaveTextContent("El proveedor no respondió");
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();

    await pulsar("Reintentar");
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it.each([
    [new ApiError(403, "Error 403"), /Solo el Super Admin/, false],
    [new ApiError(429, "Error 429"), /Espera un minuto/, true],
    [new ApiError(503, "Error 503"), /falta configurar la empresa de pruebas/, false],
    [new ApiError(400, "No se pudo probar", undefined, { proveedorId: ["Elija un proveedor guardado."] }), /Elija un proveedor guardado/, false],
  ])("explica en lenguaje claro el error %#", async (error, texto, reintenta) => {
    await enMapeo({ repo: repoFalso({ probarContrato: vi.fn().mockRejectedValue(error) }) });
    await pulsar("Probar con un dato de ejemplo");
    expect(screen.getByRole("alert")).toHaveTextContent(texto);
    expect(screen.queryByRole("button", { name: "Reintentar" }) !== null).toBe(reintenta);
  });

  it("Guardar: reenvía el comprobante de la prueba", async () => {
    const repo = await enMapeo();
    await pulsar("Probar con un dato de ejemplo");
    await pulsar("Guardar cambios");
    expect(repo.actualizar).toHaveBeenCalledWith("CONSULTA-FICHA", expect.anything(), "Activo", "comprobante-1");
  });

  it("si la consulta cambia después de probar, vuelve a teórico y no envía el comprobante", async () => {
    const repo = await enMapeo({ contratoGuardado: probado() });
    await pulsar("Probar con un dato de ejemplo");
    fireEvent.change(screen.getByLabelText("Cómo se muestra al usuario"), { target: { value: "Fabricante" } });
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    await pulsar("Guardar cambios");
    expect(repo.actualizar).toHaveBeenCalledWith("CONSULTA-FICHA", expect.anything(), "Activo", undefined);
  });

  it("si el servidor rechaza el comprobante, avisa que repita la prueba y el siguiente guardado va sin él", async () => {
    const actualizar = vi
      .fn()
      .mockRejectedValueOnce(new ApiError(400, "Datos inválidos", undefined, { pruebaContrato: ["La prueba ya no corresponde a esta configuración o venció. Vuelva a probar y guarde."] }))
      .mockResolvedValue({ id: "1", codigo: "CONSULTA-FICHA", nombre: "x", categoria: "c", proveedor: "p", estado: "Activo" });
    await enMapeo({ repo: repoFalso({ actualizar }) });
    await pulsar("Probar con un dato de ejemplo");
    await pulsar("Guardar cambios");
    expect(screen.getByRole("alert")).toHaveTextContent("Vuelva a probar");
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    await pulsar("Guardar cambios");
    expect(actualizar).toHaveBeenLastCalledWith("CONSULTA-FICHA", expect.anything(), "Activo", undefined);
  });

  it("Edición: muestra el contrato guardado con su etiqueta", async () => {
    await enMapeo({ contratoGuardado: probado() });
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();
  });

  it("un servicio nuevo no se puede probar: lo explica y no pinta botón", async () => {
    await enMapeo({ modo: "alta", codigo: undefined });
    expect(screen.getByText(/Primero publica el servicio/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Probar con un dato de ejemplo" })).toBeNull();
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
  });

  it.each([
    [{ proveedor: "__nuevo__", proveedorNuevo: { nombre: "Beta", urlBase: "https://b.test", tipoAutenticacion: "Ninguna" as const, credencial: "" } }, /proveedor nuevo todavía no está guardado/],
    [{ url: "http://api.ejemplo.test/consulta" }, /empiecen por https/],
  ])("tampoco cuando la configuración no se puede probar (%#)", async (cambios, motivo) => {
    await enMapeo({ inicial: { ...BORRADOR, ...cambios } });
    expect(screen.getByText(motivo)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Probar con un dato de ejemplo" })).toBeNull();
  });

  it("copia un bloque del contrato", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { ...navigator, clipboard: { writeText } });
    await enMapeo();
    await pulsar("Copiar Solicitud");
    expect(writeText).toHaveBeenCalledWith(expect.stringContaining('"placa": "<Placa>"'));
    expect(screen.getByText("Copiado.")).toBeInTheDocument();
  });
});

describe("HU15198 · llamadas a core-iruc", () => {
  const respuesta = (status: number, cuerpo: unknown) => ({ status, ok: status < 400, json: async () => cuerpo });

  it("la prueba envía la configuración sin dato de ejemplo y conserva el mensaje del servidor", async () => {
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(respuesta(200, [{ proveedor: { id: "prov-1", nombre: "Proveedor Alfa" } }]))
      .mockResolvedValueOnce(respuesta(502, { codigo: "proveedor_no_responde", mensaje: "Sin respuesta." }));
    vi.stubGlobal("fetch", fetch);

    await expect(catalogo.probarContrato("CONSULTA-FICHA", BORRADOR)).rejects.toMatchObject({ status: 502, detalle: "Sin respuesta." });
    expect(fetch.mock.calls[1][0]).toBe("/api/v1/iruc/catalogo/servicios/probar-contrato");
    const cuerpo = JSON.parse(fetch.mock.calls[1][1].body);
    expect(Object.keys(cuerpo).sort()).toEqual(["codigo", "mapeo", "metodo", "parametros", "proveedorId", "url"]);
    expect(cuerpo.proveedorId).toBe("prov-1");
  });

  it("al editar, el comprobante viaja como pruebaContrato", async () => {
    const servicio = { id: "1", codigo: "C", nombre: "n", categoria: "c", estado: "Activo", proveedor: { id: "prov-1", nombre: "Proveedor Alfa" } };
    const fetch = vi.fn().mockResolvedValueOnce(respuesta(200, [servicio])).mockResolvedValueOnce(respuesta(200, servicio));
    vi.stubGlobal("fetch", fetch);
    await catalogo.actualizar("C", BORRADOR, "Activo", "comprobante-1");
    expect(JSON.parse(fetch.mock.calls[1][1].body).pruebaContrato).toBe("comprobante-1");
  });

  it("la vista previa usa los mismos errores que core-iruc", () => {
    const cs = readFileSync(path.resolve(__dirname, "../../services/core-iruc/src/Flit.Iruc.Api/Catalogo/ContratoServicio.cs"), "utf-8");
    for (const e of teorico().contenido.errores) {
      // HU #15205: los códigos viven en constantes (`CodigosErrorConsulta`) que comparten contrato y respuesta.
      const constante = new RegExp(`const string (\\w+) = "${e.codigo}";`).exec(cs)?.[1];
      expect(constante).toBeDefined();
      expect(cs).toContain(`Error(${e.estado}, CodigosErrorConsulta.${constante}, `);
      expect(cs).toContain(e.mensaje.replace("«placa»", "«{clave}»"));
    }
  });
});
