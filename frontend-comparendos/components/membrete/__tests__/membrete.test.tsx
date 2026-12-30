import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Pagina from "@/app/(app)/configuracion/membrete/page";
import { aDatos, erroresDe, revisarImagen } from "@/components/membrete/reglas";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { EstadoMembrete, Membrete } from "@/lib/membrete";

// DP 2.0 (S3.4): la pantalla del membrete. La API está simulada con un borrador que cambia de verdad.
let superAdmin = false;
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: ["comparendos.configuracion.ver", "comparendos.membrete.editar"], empresa: null }, cargando: false, error: null }),
}));
const push = vi.fn();
vi.mock("next/navigation", async (original) => ({ ...(await original<typeof import("next/navigation")>()), useRouter: () => ({ push }) }));
const apiFetch = vi.fn();
const apiGetBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiGetBlob: (...a: unknown[]) => apiGetBlob(...a),
}));

const version = (n: number, m: Partial<Membrete> = {}): Membrete => ({
  id: `v${n}`, numero: n, estado: "Borrador", imagenes: [], margenSuperiorMm: null, margenInferiorMm: null, textoPieDocumento: null, colorCorreo: null, textoPieCorreo: null,
  creadoEn: "2026-12-20T15:00:00Z", publicadoEn: null, publicadoPor: null, retiradoEn: null, revision: `r${n}`, ...m,
});
const imagen = (pieza: string, archivoId = `a-${pieza}`) => ({ pieza, archivoId, url: `/membrete/v2/imagenes/${pieza}?v=${archivoId}` });
const vigente = version(1, { estado: "Publicado", publicadoEn: "2026-12-10T15:00:00Z", publicadoPor: "Ana Prueba", imagenes: [imagen("encabezado")] });
const estadoDe = (e: Partial<EstadoMembrete> = {}): EstadoMembrete => ({ publicado: null, borrador: null, historial: e.publicado ? [e.publicado] : [], esRenting: false, puedeEditar: true, ...e });

let estado: EstadoMembrete;
/** Lo que falla, por «MÉTODO ruta». */
let fallas: Record<string, unknown>;
const pedidos = () => apiFetch.mock.calls.map(([ruta, o]) => `${(o as { method?: string } | undefined)?.method ?? "GET"} ${ruta}`);

beforeEach(() => {
  superAdmin = false;
  fallas = {};
  URL.createObjectURL = vi.fn(() => "blob:pdf");
  URL.revokeObjectURL = vi.fn();
  apiGetBlob.mockImplementation(async () => new Blob(["%PDF"]));
  apiFetch.mockImplementation(async (ruta: string, o: { method?: string; body?: unknown } = {}) => {
    const clave = `${o.method ?? "GET"} ${ruta}`;
    if (fallas[clave]) throw fallas[clave];
    const [, pieza] = /imagenes\/(.+)$/.exec(ruta) ?? [];
    const cambiar = (m: Partial<Membrete>) => (estado = { ...estado, borrador: { ...estado.borrador!, ...m, revision: `${estado.borrador!.revision}+` } }).borrador;
    if (clave.startsWith("GET /membrete/")) return { asunto: "Ejemplo", html: "<p>Hola</p>" };
    if (clave === "GET /admin/empresas") return [{ id: "e1", nombre: "Empresa Uno" }];
    if (clave === "GET /membrete") return estado;
    if (clave === "POST /membrete/borrador") return (estado = { ...estado, borrador: version(2) }).borrador;
    if (clave === "PUT /membrete/borrador") return cambiar(o.body as Partial<Membrete>);
    if (clave === "DELETE /membrete/borrador") return void (estado = { ...estado, borrador: null });
    if (clave === "POST /membrete/borrador/publicar") {
      const publicado = { ...estado.borrador!, estado: "Publicado", publicadoEn: "2026-12-23T15:00:00Z", publicadoPor: "Ana Prueba" };
      return (estado = { ...estado, publicado, borrador: null, historial: [publicado, ...estado.historial] });
    }
    if (clave === "POST /membrete/retirar") return (estado = { ...estado, publicado: null, historial: estado.historial.map((m) => ({ ...m, retiradoEn: "2026-12-23T15:00:00Z" })) });
    if (pieza && o.method === "POST") return cambiar({ imagenes: [...estado.borrador!.imagenes.filter((i) => i.pieza !== pieza), imagen(pieza, "nueva")] });
    if (pieza && o.method === "DELETE") return cambiar({ imagenes: estado.borrador!.imagenes.filter((i) => i.pieza !== pieza) });
    throw new Error(`Sin respuesta para ${clave}`);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  apiGetBlob.mockReset();
  push.mockReset();
});

const abrir = async (e: Partial<EstadoMembrete> = {}) => {
  estado = estadoDe(e);
  await act(async () => void render(<ToastProvider><a href="/bandeja">Bandeja</a><Pagina /></ToastProvider>));
};
const boton = (name: string | RegExp) => screen.getByRole("button", { name });
const tocar = (name: string | RegExp) => act(async () => void fireEvent.click(boton(name)));
const escribir = (etiqueta: string, value: string) => fireEvent.change(screen.getByLabelText(etiqueta), { target: { value } });
const archivo = (nombre: string, bytes = 10) => new File([new Uint8Array(bytes)], nombre, { type: "image/png" });
const elegir = (titulo: string, f: File) => act(async () => void fireEvent.change(screen.getByLabelText(`Archivo: ${titulo}`), { target: { files: [f] } }));

describe("la pantalla del membrete", () => {
  it("de no tener nada a publicarlo: crea el borrador, sube la imagen, lo ve y lo publica", async () => {
    await abrir();
    expect(screen.getByText("Todavía no tienes un membrete propio")).toBeInTheDocument();
    await tocar("Crear membrete");
    expect(boton("Revisar y publicar")).toBeDisabled();
    expect(screen.getByText("Carga al menos una imagen, un color o un texto para publicar.")).toBeInTheDocument();

    await elegir("Encabezado", archivo("logo.png"));
    expect(screen.getByAltText("Encabezado: imagen cargada")).toHaveAttribute("src", "/api/v1/comparendos/membrete/v2/imagenes/encabezado?v=nueva");
    await tocar("Revisar y publicar");
    const dialogo = within(screen.getByRole("dialog"));
    expect(dialogo.getByText(/las imágenes siguen visibles en esos correos/)).toBeInTheDocument();
    expect(dialogo.getByTitle("Vista previa del documento")).toBeInTheDocument();
    expect(dialogo.getByTitle("Vista previa del correo")).toBeInTheDocument();
    await act(async () => void fireEvent.click(dialogo.getByRole("button", { name: "Publicar membrete" })));

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByRole("heading", { name: /Lo que sale hoy: versión 2/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Revisar y publicar" })).toBeNull();
  });

  it("no deja publicar lo que no se pudo ver", async () => {
    apiGetBlob.mockRejectedValue(new ApiError(500, "No se pudo armar el documento."));
    await abrir({ borrador: version(2, { colorCorreo: "#8A1538" }) });
    await tocar("Revisar y publicar");
    const dialogo = within(screen.getByRole("dialog"));
    expect(dialogo.getByText("No se pudo armar el documento.")).toBeInTheDocument();
    expect(dialogo.getByRole("button", { name: "Publicar membrete" })).toBeDisabled();
    expect(dialogo.getByText("Para publicar tienes que poder ver el documento y el correo.")).toBeInTheDocument();
  });

  it("al revisar para publicar guarda primero lo escrito; si no se pudo guardar, no abre el diálogo ni lo pierde", async () => {
    await abrir({ borrador: version(2) });
    escribir("Texto de pie del correo", "  Carrera 7   # 1-23 ");
    expect(screen.getByText("Tienes cambios sin guardar.")).toBeInTheDocument();
    fallas["PUT /membrete/borrador"] = new TypeError("Failed to fetch");
    await tocar("Revisar y publicar");
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText(/Se perdió la conexión/)).toBeInTheDocument();
    expect(screen.getByLabelText("Texto de pie del correo")).toHaveValue("  Carrera 7   # 1-23 ");

    fallas = {};
    await tocar("Revisar y publicar");
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(estado.borrador?.textoPieCorreo).toBe("Carrera 7 # 1-23");
  });

  it("subir o quitar una imagen no borra lo que se está escribiendo, y el foco no se pierde", async () => {
    await abrir({ borrador: version(2, { imagenes: [imagen("encabezado")] }) });
    escribir("Texto de pie del documento", "Calle 1");
    await elegir("Pie de página", archivo("pie.jpg"));
    await tocar("Quitar: Encabezado");
    expect(screen.queryByAltText("Encabezado: imagen cargada")).toBeNull();
    expect(screen.getByAltText("Pie de página: imagen cargada")).toBeInTheDocument();
    expect(screen.getByLabelText("Texto de pie del documento")).toHaveValue("Calle 1");
    expect(boton("Cargar imagen: Encabezado")).toHaveFocus();
  });

  it("una imagen que no sirve se dice en su sitio, sin llamar a la API; lo que rechaza la API también", async () => {
    await abrir({ borrador: version(2) });
    await elegir("Encabezado", archivo("logo.svg"));
    expect(within(screen.getByRole("group", { name: "Encabezado" })).getByText("La imagen debe ser PNG o JPG.")).toBeInTheDocument();
    expect(pedidos().some((p) => p.includes("/imagenes/"))).toBe(false);
    fallas["POST /membrete/borrador/imagenes/pie"] = new ApiError(422, "La imagen mide 9000 por 100 píxeles.");
    await elegir("Pie de página", archivo("pie.png"));
    expect(within(screen.getByRole("group", { name: "Pie de página" })).getByText("La imagen mide 9000 por 100 píxeles.")).toBeInTheDocument();
  });

  it("con página completa avisa que el texto de pie del documento no sale, y qué reemplaza", async () => {
    await abrir({ borrador: version(2, { imagenes: [imagen("encabezado")] }) });
    expect(screen.queryByText(/Con página completa este texto no sale/)).toBeNull();
    fireEvent.click(screen.getByRole("radio", { name: "Página completa" }));
    expect(screen.getByLabelText("Texto de pie del documento")).toHaveAccessibleDescription("Con página completa este texto no sale. Inclúyelo dentro de la imagen.");
    expect(screen.getByText("Al cargar una página completa se quitan el encabezado y el pie de este borrador.")).toBeInTheDocument();
    escribir("Espacio libre arriba (milímetros)", "90");
    expect(screen.getByText("Escribe un número entero de 5 a 70.")).toBeInTheDocument();
    expect(boton("Guardar cambios")).toBeDisabled();
    expect(boton("Revisar y publicar")).toBeDisabled();
  });

  it("si otra persona ya lo publicó, lo dice y ofrece actualizar", async () => {
    await abrir({ borrador: version(2) });
    fallas["PUT /membrete/borrador"] = new ApiError(409, "No hay un borrador del membrete.", "SIN_BORRADOR");
    const aLaVista = vi.fn<(this: Element) => void>();
    Element.prototype.scrollIntoView = aLaVista;
    escribir("Color de títulos y botones", "8a1538");
    await tocar("Guardar cambios");
    expect(screen.getByText("No hay un borrador del membrete.")).toBeInTheDocument();
    // Con los botones que lo causan, y a la vista aunque se haya bajado por el formulario.
    expect(boton("Guardar cambios").closest(".bg-card")).toContainElement(boton("Actualizar"));
    expect(aLaVista.mock.instances.at(-1)).toContainElement(boton("Actualizar"));
    Reflect.deleteProperty(Element.prototype, "scrollIntoView");
    estado = estadoDe({ publicado: vigente });
    await tocar("Actualizar");
    await waitFor(() => expect(screen.getByRole("heading", { name: /Lo que sale hoy: versión 1/ })).toBeInTheDocument());
  });

  it("publica lo que se vio: si otra persona lo cambió, vuelve al borrador, lo dice y al actualizar lo muestra", async () => {
    await abrir({ borrador: version(2) });
    escribir("Texto de pie del correo", "Calle 1");
    await tocar("Revisar y publicar");
    fallas["POST /membrete/borrador/publicar"] = new ApiError(409, "Otra persona cambió este borrador.", "MEMBRETE_CAMBIO");
    await act(async () => void fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Publicar membrete" })));
    expect(apiFetch).toHaveBeenCalledWith("/membrete/borrador/publicar", { method: "POST", body: { revision: "r2+" } });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText("Otra persona cambió este borrador.")).toBeInTheDocument();
    estado = estadoDe({ borrador: version(2, { textoPieCorreo: "Lo de la otra persona", revision: "r9" }) });
    await tocar("Actualizar");
    await waitFor(() => expect(screen.getByLabelText("Texto de pie del correo")).toHaveValue("Lo de la otra persona"));
  });

  it("si otra persona creó el borrador antes, lo muestra", async () => {
    await abrir();
    fallas["POST /membrete/borrador"] = new ApiError(409, "Ya hay un borrador del membrete.", "BORRADOR_EXISTE");
    estado = estadoDe({ borrador: version(2) });
    await tocar("Crear membrete");
    await waitFor(() => expect(screen.getByRole("region", { name: "Borrador" })).toBeInTheDocument());
    expect(screen.getByText("Ya hay un borrador del membrete.")).toBeInTheDocument();
  });

  it("dejar de usarlo pregunta antes, y la versión pasa a las anteriores", async () => {
    await abrir({ publicado: vigente });
    await tocar("Dejar de usarlo");
    expect(pedidos()).not.toContain("POST /membrete/retirar");
    await act(async () => void fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Dejar de usarlo" })));
    expect(screen.getByText("Todavía no tienes un membrete propio")).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Versiones anteriores" })).getByText("Versión 1")).toBeInTheDocument();
  });

  it("descartar el borrador pregunta antes y no toca lo que sale hoy", async () => {
    await abrir({ publicado: vigente, borrador: version(2) });
    await tocar("Descartar borrador");
    expect(pedidos()).not.toContain("DELETE /membrete/borrador");
    await act(async () => void fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Descartar borrador" })));
    expect(apiFetch).toHaveBeenCalledWith("/membrete/borrador", { method: "DELETE", query: { revision: "r2" } });
    expect(screen.queryByRole("region", { name: "Borrador" })).toBeNull();
    expect(boton("Preparar cambios")).toBeInTheDocument();
  });

  it("descarta lo último que se vio; si otra persona lo cambió, no lo descarta, lo dice y muestra lo suyo", async () => {
    await abrir({ borrador: version(2) });
    escribir("Texto de pie del correo", "Calle 1");
    await tocar("Guardar cambios");
    fallas["DELETE /membrete/borrador"] = new ApiError(409, "Otra persona cambió este borrador.", "MEMBRETE_CAMBIO");
    estado = estadoDe({ borrador: version(2, { textoPieCorreo: "Lo de la otra persona", revision: "r9" }) });
    await tocar("Descartar borrador");
    await act(async () => void fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Descartar borrador" })));
    expect(apiFetch).toHaveBeenCalledWith("/membrete/borrador", { method: "DELETE", query: { revision: "r2+" } });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText(/^No se descartó: otra persona cambió el borrador/)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText("Texto de pie del correo")).toHaveValue("Lo de la otra persona"));
  });

  it("si otra persona ya lo publicó, no dice «descartado»: muestra que ya es lo que sale hoy", async () => {
    await abrir({ borrador: version(2) });
    fallas["DELETE /membrete/borrador"] = new ApiError(409, "No hay un borrador del membrete.", "SIN_BORRADOR");
    estado = estadoDe({ publicado: vigente });
    await tocar("Descartar borrador");
    await act(async () => void fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Descartar borrador" })));
    expect(screen.getByText(/^El borrador ya no estaba: otra persona lo publicó o lo descartó/)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("heading", { name: /Lo que sale hoy: versión 1/ })).toBeInTheDocument());
    expect(screen.queryByText("Borrador descartado.")).toBeNull();
  });

  it("Renting solo ve el aviso, aunque haya un borrador de antes", async () => {
    await abrir({ esRenting: true, borrador: version(2) });
    expect(screen.getByText(/Los documentos y correos de Renting conservan su propio diseño/)).toBeInTheDocument();
    expect(screen.queryByText(/membrete de FLIT/)).toBeNull();
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("quien no puede editar ve lo publicado y el borrador, sin acciones que los cambien", async () => {
    await abrir({ puedeEditar: false, publicado: vigente, borrador: version(2) });
    expect(screen.getByTitle("Vista previa del documento")).toBeInTheDocument();
    for (const nombre of ["Dejar de usarlo", "Preparar cambios", "Descartar borrador", "Revisar y publicar"]) expect(screen.queryByRole("button", { name: nombre })).toBeNull();
    await tocar("Ver borrador: versión 2");
    expect(within(screen.getByRole("dialog")).getByRole("heading", { name: "Versión 2" })).toBeInTheDocument();
  });

  it("el administrador de FLIT elige primero la empresa", async () => {
    superAdmin = true;
    await abrir({ puedeEditar: false });
    expect(screen.getByText("Elige una empresa")).toBeInTheDocument();
    expect(pedidos()).not.toContain("GET /membrete");
    await act(async () => void fireEvent.change(screen.getByLabelText("Empresa"), { target: { value: "e1" } }));
    expect(apiFetch).toHaveBeenCalledWith("/membrete", expect.objectContaining({ query: { empresa: "e1" } }));
    expect(screen.getByText("La empresa no tiene un membrete propio")).toBeInTheDocument();
  });
});

describe("salir con cambios sin guardar", () => {
  /** jsdom no navega: basta con ver si se dejó pasar el clic. */
  const salir = () => {
    const enlace = screen.getByRole("link", { name: "Bandeja" });
    enlace.addEventListener("click", (e) => e.preventDefault(), { once: true });
    return act(async () => void fireEvent.click(enlace));
  };

  it("pregunta antes de seguir un enlace, y puede guardar y salir; sin cambios no se mete", async () => {
    await abrir({ borrador: version(2) });
    await salir();
    expect(screen.queryByRole("dialog")).toBeNull();
    escribir("Texto de pie del correo", "Calle 1");
    await salir();
    expect(within(screen.getByRole("dialog")).getByText("Tienes cambios sin guardar")).toBeInTheDocument();
    expect(push).not.toHaveBeenCalled();
    await tocar("Guardar y salir");
    expect(estado.borrador?.textoPieCorreo).toBe("Calle 1");
    expect(push).toHaveBeenCalledWith("/bandeja");
  });

  it("con un campo mal escrito no guarda ni sale: dice qué corregir", async () => {
    await abrir({ borrador: version(2) });
    fireEvent.click(screen.getByRole("radio", { name: "Página completa" }));
    escribir("Espacio libre arriba (milímetros)", "abc");
    await salir();
    await tocar("Guardar y salir");
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(pedidos()).not.toContain("PUT /membrete/borrador");
    expect(push).not.toHaveBeenCalled();
    expect(screen.getByText("Escribe un número entero de 5 a 70.")).toBeInTheDocument();
  });
});

describe("lo que se revisa antes de llamar a la API", () => {
  const form = { margenSuperiorMm: "", margenInferiorMm: "", textoPieDocumento: "", colorCorreo: "", textoPieCorreo: "" };

  it("márgenes enteros de 5 a 70 y color de seis cifras, con o sin numeral", () => {
    expect(erroresDe({ ...form, margenSuperiorMm: "5", margenInferiorMm: "70", colorCorreo: "1a5fb4" })).toEqual({});
    expect(aDatos({ ...form, colorCorreo: " 1a5fb4 " }).colorCorreo).toBe("#1A5FB4");
    for (const m of ["4", "71", "10.5", "abc"]) expect(erroresDe({ ...form, margenSuperiorMm: m })).toHaveProperty("margenSuperiorMm");
    for (const c of ["#12", "rojo", "#12345G"]) expect(erroresDe({ ...form, colorCorreo: c })).toHaveProperty("colorCorreo");
  });

  it("tipo y peso de la imagen", () => {
    expect(revisarImagen(archivo("Logo.JPEG", 400 * 1024))).toBeNull();
    expect(revisarImagen(archivo("logo.png", 400 * 1024 + 1))).toMatch(/el máximo es 400 KB/);
    expect(revisarImagen(archivo("logo.webp"))).toBe("La imagen debe ser PNG o JPG.");
    expect(revisarImagen(archivo("logo.png", 0))).toBe("El archivo está vacío.");
  });
});
