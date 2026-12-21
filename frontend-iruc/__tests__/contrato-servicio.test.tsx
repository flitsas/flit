import { readFileSync } from "node:fs";
import path from "node:path";
import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { WizardServicio } from "@/components/catalogo/WizardServicio";
import { ApiError } from "@/lib/api";
import { catalogo } from "@/lib/catalogo/api";
import { claveConfiguracion, conexionDelBorrador, contratoTeorico, type ContratoServicio, type PruebaContrato } from "@/lib/catalogo/contrato";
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
const verSolicitud = () => fireEvent.click(screen.getByRole("tab", { name: "Solicitud" }));
const respuesta200 = () => JSON.parse(screen.getByLabelText("Respuesta 200", { selector: "pre" }).textContent ?? "{}");
const etiqueta = (texto: string) => screen.queryByRole("status", { name: `Estado: ${texto}` });

afterEach(() => vi.unstubAllGlobals());

describe("HU15198 · contrato en el paso Mapeo", () => {
  it("Teórico: muestra las tres pestañas con la etiqueta «Ejemplo teórico»", async () => {
    await enMapeo();
    const pestanas = within(screen.getByRole("tablist", { name: "Contrato del servicio" }));
    expect(pestanas.getAllByRole("tab").map((t) => t.textContent)).toEqual(["Solicitud", "Contrato de respuesta (200)", "Si algo falla"]);
    expect(etiqueta("Ejemplo teórico")).toBeInTheDocument();
    verSolicitud();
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
    expect(screen.getByText("Respuesta recibida")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Volver a probar" })).toBeInTheDocument();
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
    fireEvent.click(screen.getByRole("button", { name: "Anterior" }));
    fireEvent.change(screen.getByLabelText("Dirección del servicio"), { target: { value: "https://api.ejemplo.test/otra" } });
    fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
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

  it("una dirección sin https no se puede probar: lo explica y no pinta botón", async () => {
    await enMapeo({ inicial: { ...BORRADOR, url: "http://api.ejemplo.test/consulta" } });
    expect(screen.getByText(/empiecen por https/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Probar con un dato de ejemplo" })).toBeNull();
  });

  it("copia un bloque del contrato", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { ...navigator, clipboard: { writeText } });
    await enMapeo();
    verSolicitud();
    await pulsar("Copiar Solicitud");
    expect(writeText).toHaveBeenCalledWith(expect.stringContaining('"placa": "<Placa>"'));
    expect(screen.getByText("Copiado.")).toBeInTheDocument();
  });
});

const CAMPOS = [
  { ruta: "data", tipo: "objeto" },
  { ruta: "data.plate", tipo: "texto" },
  { ruta: "data.documentNumber", tipo: "texto" },
  { ruta: "data.owner", tipo: "objeto" },
  { ruta: "data.owner.plate", tipo: "texto" },
  { ruta: "items", tipo: "lista" },
] satisfies PruebaContrato["campos"];

const DATOS = { data: { plate: "xxx", documentNumber: "000", owner: { plate: "yyy" } }, items: ["z"] };

function conCampos(cambios: Partial<CatalogoRepositorio> = {}) {
  const contrato = probado();
  contrato.contenido.respuestaCorrecta.cuerpo = { mensaje: "Consulta realizada.", datos: DATOS };
  return repoFalso({ probarContrato: vi.fn().mockResolvedValue({ contrato, pruebaContrato: "comprobante-1", campos: CAMPOS }), ...cambios });
}

const casilla = (nombre: string) => screen.getByRole("checkbox", { name: nombre });
const opcion = (nombre: string) => screen.getByRole("radio", { name: nombre });
/** Alta desde cero hasta el paso Mapeo, con un proveedor ya guardado. */
async function altaEnMapeo(repo: CatalogoRepositorio) {
  render(<WizardServicio repo={repo} />);
  await act(async () => {});
  fireEvent.change(screen.getByLabelText("Nombre del servicio"), { target: { value: "Consulta nueva" } });
  fireEvent.change(screen.getByLabelText("Categoría"), { target: { value: "Consulta vehicular" } });
  fireEvent.focus(screen.getByRole("combobox", { name: "Proveedor" }));
  fireEvent.click(screen.getByRole("option", { name: "Proveedor Alfa" }));
  fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
  fireEvent.change(screen.getByLabelText("Dirección del servicio"), { target: { value: "https://api.ejemplo.test/placa" } });
  fireEvent.focus(screen.getByRole("combobox", { name: "Tipo de consulta" }));
  fireEvent.click(screen.getByRole("option", { name: "GET" }));
  fireEvent.click(screen.getByRole("button", { name: "Agregar dato" }));
  fireEvent.change(screen.getByLabelText("Nombre del campo en el proveedor"), { target: { value: "placa" } });
  fireEvent.change(screen.getByLabelText("Cómo se lo pedimos a quien consulta"), { target: { value: "Placa" } });
  fireEvent.click(screen.getByRole("button", { name: "Continuar" }));
}

describe("IRUC · elegir los datos que ve el usuario", () => {
  it("alta: se puede probar, nada viene marcado y no publica sin elegir", async () => {
    const repo = conCampos();
    await altaEnMapeo(repo);
    expect(opcion("Solo los datos que elija")).not.toBeChecked();
    expect(opcion("Mostrar toda la respuesta")).not.toBeChecked();

    await pulsar("Confirmar y publicar");
    expect(screen.getByText(/Elija qué ve el usuario: solo algunos datos/)).toBeInTheDocument();
    fireEvent.click(opcion("Solo los datos que elija"));
    await pulsar("Confirmar y publicar");
    expect(screen.getByText("Elija al menos un dato.")).toBeInTheDocument();
    expect(repo.publicar).not.toHaveBeenCalled();

    await pulsar("Probar con un dato de ejemplo");
    expect(screen.getByText("Respuesta recibida: 4 datos")).toBeInTheDocument();
    fireEvent.click(casilla("data.plate"));
    await pulsar("Confirmar y publicar");
    expect(repo.publicar).toHaveBeenCalledWith(
      expect.objectContaining({ vistaDatos: "elegidos", mapeo: [{ campoProveedor: "data.plate", campoIruc: "Plate" }] }),
      "comprobante-1",
    );
  });

  it("grupo, nombres únicos, vista previa en vivo y la prueba sigue valiendo", async () => {
    const repo = await enMapeo({ repo: conCampos(), inicial: { ...BORRADOR, mapeo: [] } });
    expect(opcion("Mostrar toda la respuesta")).toBeChecked();
    expect(screen.getByText("Puede incluir datos personales")).toBeInTheDocument();
    await pulsar("Probar con un dato de ejemplo");
    expect(respuesta200().datos).toEqual(DATOS);

    fireEvent.click(opcion("Solo los datos que elija"));
    fireEvent.click(casilla("Elegir todo el grupo data"));
    fireEvent.click(casilla("data.owner.plate"));
    expect(screen.getByText("3 de 30 elegidos")).toBeInTheDocument();
    expect(respuesta200().datos).toEqual({ Plate: "xxx", "Document number": "000", "Data owner plate": "yyy" });

    fireEvent.change(screen.getByLabelText("Nombre que verá el usuario para data.plate"), { target: { value: "Placa" } });
    expect(respuesta200().datos).toHaveProperty("Placa", "xxx");
    expect(etiqueta("Probado con el proveedor")).toBeInTheDocument();

    await pulsar("Guardar cambios");
    expect(repo.actualizar).toHaveBeenCalledWith("CONSULTA-FICHA", expect.anything(), "Activo", "comprobante-1");

    await pulsar("Quitar selección");
    expect(screen.getByText("0 de 30 elegidos")).toBeInTheDocument();
  });

  it("buscador y datos guardados que la prueba no trae", async () => {
    await enMapeo({ repo: conCampos() });
    await pulsar("Probar con un dato de ejemplo");
    expect(screen.getByText("Elegidos que la prueba no trajo")).toBeInTheDocument();
    expect(screen.getByLabelText("Nombre que verá el usuario para vehiculo.marca")).toHaveValue("Marca");
    fireEvent.change(screen.getByLabelText("Buscar dato"), { target: { value: "document" } });
    expect(casilla("data.documentNumber")).toBeInTheDocument();
    expect(screen.queryByRole("checkbox", { name: "data.plate" })).toBeNull();
    await pulsar("Quitar vehiculo.marca");
    expect(screen.queryByText("Elegidos que la prueba no trajo")).toBeNull();
  });

  it("con «toda la respuesta» no se envía el mapeo", async () => {
    expect(conexionDelBorrador({ ...BORRADOR, vistaDatos: "todo" }).mapeo).toEqual([]);
    expect(claveConfiguracion({ ...BORRADOR, mapeo: [] })).toBe(claveConfiguracion(BORRADOR));
  });

  it("no deja pasar de 30 datos", async () => {
    const muchos = Array.from({ length: 31 }, (_, i) => ({ ruta: `campo${i}`, tipo: "texto" as const }));
    const repo = conCampos({ probarContrato: vi.fn().mockResolvedValue({ contrato: probado(), pruebaContrato: "c", campos: muchos }) });
    await enMapeo({ repo, inicial: { ...BORRADOR, mapeo: [] } });
    await pulsar("Probar con un dato de ejemplo");
    fireEvent.click(opcion("Solo los datos que elija"));
    expect(casilla("Elegir todo el grupo Datos generales")).toBeDisabled();
    for (let i = 0; i < 30; i += 1) fireEvent.click(casilla(`campo${i}`));
    expect(casilla("campo30")).toBeDisabled();
    expect(screen.getByText("30 de 30 elegidos. Llegó al máximo.")).toBeInTheDocument();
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
    expect(Object.keys(cuerpo).sort()).toEqual(["codigo", "metodo", "parametros", "proveedorId", "url"]);
    expect(cuerpo.proveedorId).toBe("prov-1");
  });

  it("un proveedor nuevo se prueba con sus datos y sin proveedorId", async () => {
    const fetch = vi.fn().mockResolvedValue(respuesta(200, {}));
    vi.stubGlobal("fetch", fetch);
    const proveedorNuevo = { nombre: "Beta", urlBase: "https://b.test", tipoAutenticacion: "Bearer" as const, credencial: "token-de-prueba" };
    await catalogo.probarContrato("CONSULTA-FICHA", { ...BORRADOR, proveedor: "__nuevo__", proveedorNuevo });
    expect(fetch).toHaveBeenCalledTimes(1);
    const cuerpo = JSON.parse(fetch.mock.calls[0][1].body);
    expect(cuerpo.proveedorNuevo).toEqual(proveedorNuevo);
    expect(cuerpo).not.toHaveProperty("proveedorId");
    expect(cuerpo).not.toHaveProperty("mapeo");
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
