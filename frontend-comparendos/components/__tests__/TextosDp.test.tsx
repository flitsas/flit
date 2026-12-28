import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import TextoDeFlit from "@/app/(app)/admin/textos-dp/page";
import TextoDeLosDp from "@/app/(app)/configuracion/textos-dp/page";
import { AvisoTextos } from "@/components/inicio/AvisoTextos";
import { ToastProvider } from "@/components/Toast";
import { argumentoTexto, estadoTextos, resumenTexto, versionTexto } from "@/lib/__tests__/textos-ejemplo";
import { ApiError } from "@/lib/api";
import type { ContenidoTexto, EstadoTextos, FlotaPropietario, VersionTexto } from "@/lib/textosDp";

// DP 2.0 (S4.6): el editor del texto legal, para la empresa y para FLIT. La API está simulada y guarda lo que se le manda.
let superAdmin = false;
let permisos: string[] = [];
const push = vi.fn();
vi.mock("next/navigation", () => ({ useRouter: () => ({ push }), usePathname: () => "/configuracion/textos-dp", useSearchParams: () => new URLSearchParams() }));
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos, empresa: null }, cargando: false, error: null }) }));
const apiFetch = vi.fn();
const apiGetBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a), apiGetBlob: (...a: unknown[]) => apiGetBlob(...a) }));
URL.createObjectURL = () => "blob:vista";
URL.revokeObjectURL = () => {};

let estado: EstadoTextos;
let versiones: Record<string, VersionTexto>;
let flotas: FlotaPropietario[];
/** Lo que responde una ruta en vez de lo normal. */
let falla: Record<string, () => unknown>;
const borrador = (extra: Partial<VersionTexto["version"]> = {}) => resumenTexto({ id: "b1", numero: 2, estado: "Borrador", esDeFlit: false, nota: null, aprobadaEn: null, aprobadaPor: null, revision: "r1", ...extra });
const conContenido = (v: VersionTexto, c: ContenidoTexto): VersionTexto => ({
  ...v,
  argumentos: v.argumentos.map((a) => ({ ...a, ...c.argumentos.find((x) => x.letra === a.letra) })),
  bloques: v.bloques.map((b) => ({ ...b, texto: c.bloques[b.clave] ?? "" })),
});

const aLaVista = vi.fn<(this: Element) => void>();

beforeEach(() => {
  Element.prototype.scrollIntoView = aLaVista;
  superAdmin = false;
  permisos = ["comparendos.dp.generar", "comparendos.dp.textos"];
  estado = estadoTextos();
  versiones = { f1: versionTexto() };
  flotas = [{ nit: "900", nombre: "Empresa Uno", esLaEmpresa: true, tipoFlota: null }];
  falla = {};
  apiGetBlob.mockResolvedValue(new Blob(["%PDF"], { type: "application/pdf" }));
  apiFetch.mockImplementation(async (ruta: string, op?: { method?: string; body?: { contenido?: ContenidoTexto; revision?: string; desdeId?: string | null; nit?: string; tipoFlota?: string | null }; query?: { empresa?: string; revision?: string } }) => {
    const metodo = op?.method ?? "GET";
    const f = falla[`${metodo} ${ruta}`];
    if (f) return f();
    if (ruta === "/admin/empresas") return [{ id: "e1", nombre: "Empresa Uno" }];
    if (ruta === "/textos-dp") return estado;
    if (ruta === "/textos-dp/tipo-flota") {
      if (metodo === "PUT") flotas = flotas.map((x) => (x.nit === op!.body!.nit ? { ...x, tipoFlota: op!.body!.tipoFlota as never } : x));
      return flotas;
    }
    if (ruta.endsWith("/vista-previa-correo")) return { asunto: "Asunto", html: "<p>Correo</p>" };
    if (ruta.startsWith("/textos-dp/versiones/")) return versiones[ruta.split("/")[3]];
    if (ruta === "/textos-dp/borrador" && metodo === "POST") {
      versiones.b1 ??= { ...versiones[op!.body!.desdeId ?? estado.vigente?.id ?? "f1"], version: borrador() };
      return versiones.b1;
    }
    if (ruta === "/textos-dp/borrador" && metodo === "PUT") {
      if (op!.body!.revision !== versiones.b1.version.revision) throw new ApiError(409, "Otra persona cambió este borrador.", "TEXTO_CAMBIO");
      versiones.b1 = { ...conContenido(versiones.b1, op!.body!.contenido!), version: borrador({ revision: `${op!.body!.revision}+` }) };
      return versiones.b1;
    }
    if (ruta === "/textos-dp/borrador" && metodo === "DELETE") {
      if (op!.query!.revision !== versiones.b1.version.revision) throw new ApiError(409, "Otra persona cambió este borrador.", "TEXTO_CAMBIO");
      return undefined;
    }
    if (ruta === "/textos-dp/borrador/aprobar") return { ...estado, borrador: null, flitMejoro: false, vigente: resumenTexto({ id: "b1", numero: 2, esDeFlit: false, nota: "Ajuste." }) };
    if (ruta === "/textos-dp/usar-flit") return estadoTextos({ historial: [resumenTexto({ id: "p2", numero: 2, esDeFlit: false })] });
    throw new Error(`sin simular ${metodo} ${ruta}`);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  apiGetBlob.mockReset();
  push.mockReset();
  aLaVista.mockReset();
  Reflect.deleteProperty(Element.prototype, "scrollIntoView");
});

const abrir = async (Pagina = TextoDeLosDp) => {
  await act(async () => void render(<ToastProvider><a href="/bandeja">Bandeja</a><Pagina /></ToastProvider>));
};
const boton = (nombre: string | RegExp, en: { getByRole: typeof screen.getByRole } = screen) => en.getByRole("button", { name: nombre }) as HTMLButtonElement;
const tocar = async (nombre: string | RegExp, en?: { getByRole: typeof screen.getByRole }) => act(async () => void fireEvent.click(boton(nombre, en)));
const caja = (nombre: string) => screen.getByRole("textbox", { name: nombre }) as HTMLTextAreaElement;
const escribir = (nombre: string, value: string) => fireEvent.change(caja(nombre), { target: { value } });
const indice = () => within(screen.getByRole("navigation", { name: "Partes del texto" }));
const irA = async (nombre: RegExp) => act(async () => void fireEvent.click(indice().getAllByRole("button", { name: nombre })[0]));
const pedidos = (metodo: string, ruta: string) => apiFetch.mock.calls.filter(([r, op]) => r === ruta && (op?.method ?? "GET") === metodo);
const situacion = () => screen.getByText((_, e) => e?.id === "estado-texto").textContent;
/** Entra al editor con un borrador que ya existe. */
const conBorrador = async (v: VersionTexto = { ...versionTexto(), version: borrador() }) => {
  versiones.b1 = v;
  estado = { ...estado, borrador: v.version };
  await abrir();
  await screen.findByRole("textbox", { name: "Fundamento" });
};

describe("el texto de la empresa", () => {
  it("dice con qué salen hoy las cartas y de ahí se prepara uno propio", async () => {
    await abrir();
    expect(screen.getByText(/Lo que sale hoy: texto de FLIT, versión 1/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Volver al de FLIT" })).toBeNull();
    await tocar("Preparar un texto propio");
    await screen.findByRole("textbox", { name: "Fundamento" });
    expect(pedidos("POST", "/textos-dp/borrador")[0][1].body).toEqual({ desdeId: null });
    // Una copia sin cambios no se aprueba: no cambiaría nada.
    expect(situacion()).toMatch(/Es igual a lo que sale hoy/);
    expect(boton("Revisar y aprobar").disabled).toBe(true);
  });

  it("sin ningún texto aprobado avisa que no sale ninguna carta", async () => {
    estado = estadoTextos({ vigente: null, flit: null });
    await abrir();
    expect(screen.getByText("Hoy no sale ninguna carta")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Crear borrador" })).toBeNull();
  });

  it("guarda solo lo que cambió de verdad, con la revisión que se leyó", async () => {
    await conBorrador();
    expect(boton("Guardar cambios").disabled).toBe(true);
    await irA(/^C · /);
    escribir("Petición", "Pido otra cosa.");
    expect(situacion()).toBe("Tienes cambios sin guardar.");
    expect(within(indice().getByRole("button", { name: /^C · / })).getByText("Sin guardar")).toBeInTheDocument();
    await tocar("Guardar cambios");
    const { contenido, revision } = pedidos("PUT", "/textos-dp/borrador")[0][1].body;
    expect(revision).toBe("r1");
    expect(contenido.argumentos.map((a: { peticion: string }) => a.peticion)).toEqual(["Pido lo de A.", "Pido otra cosa."]);
    expect(situacion()).toMatch(/^Todo guardado/);
    expect(within(indice().getByRole("button", { name: /^C · / })).getByText("Cambiada")).toBeInTheDocument();
  });

  it("lo que se escribe mientras se guarda no se pierde", async () => {
    await conBorrador();
    escribir("Petición", "Uno.");
    let soltar = () => {};
    const normal = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (r: string, op?: { method?: string }) => {
      const x = await normal(r, op);
      if (op?.method === "PUT") await new Promise<void>((ok) => (soltar = ok));
      return x;
    });
    await tocar("Guardar cambios");
    escribir("Petición", "Uno y dos.");
    await act(async () => soltar());
    expect(caja("Petición").value).toBe("Uno y dos.");
    expect(situacion()).toBe("Tienes cambios sin guardar.");
  });

  it("inserta un dato donde está el cursor", async () => {
    await conBorrador();
    caja("Petición").setSelectionRange(5, 5);
    await tocar("Insertar un dato en Petición");
    await tocar(/^Nombre del organismo/);
    expect(caja("Petición").value).toBe("Pido {{organismo.nombre}}lo de A.");
  });

  it("con algo por corregir no deja aprobar, dice dónde y lleva hasta allá", async () => {
    await conBorrador();
    await irA(/^Hechos/);
    escribir("Texto", "Un hecho con {{placa}}.");
    expect(screen.getByText("«placa» no se puede insertar aquí.")).toBeInTheDocument();
    expect(boton("Revisar y aprobar").disabled).toBe(true);
    await irA(/^A · /);
    expect(situacion()).toMatch(/^1 parte por corregir/);
    await tocar("Ir a corregirla");
    expect(caja("Texto").value).toBe("Un hecho con {{placa}}.");
  });

  it("deshace solo la parte abierta", async () => {
    await conBorrador();
    escribir("Petición", "Cambio en A.");
    await irA(/^C · /);
    escribir("Petición", "Cambio en C.");
    await tocar("Deshacer lo que no he guardado");
    expect(caja("Petición").value).toBe("Pido lo de C.");
    await irA(/^A · /);
    expect(caja("Petición").value).toBe("Cambio en A.");
  });

  it("compara con el de FLIT solo donde cambia y puede traerlo", async () => {
    estado = estadoTextos({ vigente: resumenTexto({ id: "p1", esDeFlit: false }) });
    versiones.p1 = { ...versionTexto(), version: estado.vigente! };
    await conBorrador({ ...versionTexto(), argumentos: [argumentoTexto("A", "Prescripción", { titulo: "Título propio" }), argumentoTexto("C", "Caducidad")], version: borrador() });
    await tocar("Comparar con el texto de FLIT");
    expect(screen.getByText("Título de A")).toBeInTheDocument();
    expect(screen.queryByText("Norma de A")).toBeNull();
    await tocar("Poner aquí el texto de FLIT");
    expect(caja("Título").value).toBe("Título de A");
  });

  it("si otra persona guardó antes, no pierde lo escrito: trae lo último y dice dónde chocaron", async () => {
    await conBorrador();
    escribir("Petición", "Lo mío en A.");
    const suya = versionTexto();
    versiones.b1 = { ...suya, argumentos: [argumentoTexto("A", "Prescripción", { peticion: "Lo suyo en A." }), argumentoTexto("C", "Caducidad", { peticion: "Lo suyo en C." })], version: borrador({ revision: "r9" }) };
    await tocar("Guardar cambios");
    expect(screen.getByText(/Lo que escribiste sigue aquí/)).toBeInTheDocument();
    expect(caja("Petición").value).toBe("Lo mío en A.");
    // Con los botones que lo causan, y a la vista aunque se haya bajado por el texto.
    expect(boton("Guardar cambios").closest(".bg-card")).toContainElement(boton("Traer lo último y conservar lo mío"));
    expect(aLaVista.mock.instances.at(-1)).toContainElement(boton("Traer lo último y conservar lo mío"));
    await tocar("Traer lo último y conservar lo mío");
    expect(screen.getByText(/Otra persona también cambió esta parte.*A · Prescripción/)).toBeInTheDocument();
    expect(caja("Petición").value).toBe("Lo mío en A.");
    await irA(/^C · /);
    expect(caja("Petición").value).toBe("Lo suyo en C.");
    await tocar("Guardar cambios");
    expect(pedidos("PUT", "/textos-dp/borrador").at(-1)![1].body.revision).toBe("r9");
    expect(situacion()).toMatch(/^Todo guardado/);
  });
});

describe("aprobar", () => {
  const conCambio = async () => {
    await conBorrador();
    await irA(/^Texto con la carta/);
    escribir("Texto", "Otro correo.");
  };
  const dialogo = () => within(screen.getByRole("dialog"));

  it("guarda primero, dice qué cambia, y no deja aprobar sin ver ese escrito y sin nota", async () => {
    let soltar = () => {};
    falla["GET /textos-dp/versiones/b1/vista-previa-correo"] = () => new Promise((ok) => (soltar = () => ok({ asunto: "Asunto", html: "<p>Correo</p>" })));
    await conCambio();
    await tocar("Revisar y aprobar");
    expect(pedidos("PUT", "/textos-dp/borrador")).toHaveLength(1);
    expect(dialogo().getByText(/Texto con la carta \(Correo al organismo\)/)).toBeInTheDocument();
    expect(dialogo().getByText("Antes de aprobar, mira el correo con la carta.")).toBeInTheDocument();
    await act(async () => soltar());
    await waitFor(() => expect(dialogo().getByText("Escribe la nota de la revisión.")).toBeInTheDocument());
    expect(boton("Aprobar texto", dialogo()).disabled).toBe(true);
    fireEvent.change(dialogo().getByLabelText(/Nota de la revisión/), { target: { value: "Ajuste." } });
    await tocar("Aprobar texto", dialogo());
    expect(pedidos("POST", "/textos-dp/borrador/aprobar")[0][1].body).toEqual({ nota: "Ajuste.", revision: "r1+" });
    expect(screen.getByText(/Lo que sale hoy: tu texto, versión 2/)).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: "Texto" })).toBeNull();
  });

  it("si el servidor encuentra faltas, vuelve al editor y las muestra una por una", async () => {
    falla["POST /textos-dp/borrador/aprobar"] = () => {
      throw new ApiError(422, "Antes de aprobar, corrige esto: uno; dos.", "TEXTO_POR_CORREGIR", { problemas: ["En «Hechos»; falta algo", "Falta otra cosa"] });
    };
    await conCambio();
    await tocar("Revisar y aprobar");
    await waitFor(() => expect(dialogo().getByText("Escribe la nota de la revisión.")).toBeInTheDocument());
    fireEvent.change(dialogo().getByLabelText(/Nota de la revisión/), { target: { value: "Ajuste." } });
    await tocar("Aprobar texto", dialogo());
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText("En «Hechos»; falta algo").closest("li")).not.toBeNull();
    expect(screen.getByText("Falta otra cosa").closest("li")).not.toBeNull();
  });

  it("un problema dentro del diálogo se dice ahí y no lo cierra", async () => {
    falla["POST /textos-dp/borrador/aprobar"] = () => {
      throw new TypeError("Failed to fetch");
    };
    await conCambio();
    await tocar("Revisar y aprobar");
    await waitFor(() => expect(dialogo().getByText("Escribe la nota de la revisión.")).toBeInTheDocument());
    fireEvent.change(dialogo().getByLabelText(/Nota de la revisión/), { target: { value: "Ajuste." } });
    await tocar("Aprobar texto", dialogo());
    expect(dialogo().getByText(/Se perdió la conexión/)).toBeInTheDocument();
  });
});

describe("salir con cambios sin guardar", () => {
  it("pregunta antes de seguir un enlace; sin cambios no se mete", async () => {
    await conBorrador();
    const enlace = screen.getByRole("link", { name: "Bandeja" });
    // jsdom no navega: basta con ver si se dejó pasar el clic.
    const pasa = () => fireEvent.click(enlace);
    enlace.addEventListener("click", (e) => e.preventDefault());
    pasa();
    expect(screen.queryByRole("dialog")).toBeNull();
    escribir("Petición", "Algo.");
    await act(async () => void pasa());
    const d = within(screen.getByRole("dialog"));
    expect(d.getByText("Tienes cambios sin guardar")).toBeInTheDocument();
    await tocar("Seguir editando", d);
    expect(push).not.toHaveBeenCalled();
    expect(caja("Petición").value).toBe("Algo.");
    await act(async () => void pasa());
    await tocar("Guardar y salir", within(screen.getByRole("dialog")));
    expect(pedidos("PUT", "/textos-dp/borrador")).toHaveLength(1);
    expect(push).toHaveBeenCalledWith("/bandeja");
  });

  it("si no se pudo guardar, no sale", async () => {
    falla["PUT /textos-dp/borrador"] = () => {
      throw new ApiError(500, "Algo falló.");
    };
    await conBorrador();
    escribir("Petición", "Algo.");
    await act(async () => void fireEvent.click(screen.getByRole("link", { name: "Bandeja" })));
    await tocar("Guardar y salir", within(screen.getByRole("dialog")));
    expect(push).not.toHaveBeenCalled();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText("Algo falló.")).toBeInTheDocument();
  });

  it("al cerrar la pestaña también avisa", async () => {
    await conBorrador();
    const cerrar = () => {
      const e = new Event("beforeunload", { cancelable: true });
      window.dispatchEvent(e);
      return e.defaultPrevented;
    };
    expect(cerrar()).toBe(false);
    escribir("Petición", "Algo.");
    expect(cerrar()).toBe(true);
  });
});

describe("versiones", () => {
  const propia = resumenTexto({ id: "p2", numero: 2, esDeFlit: false });
  const vieja = resumenTexto({ id: "p1", numero: 1, esDeFlit: false, retiradaEn: "2026-12-10T15:00:00Z" });

  it("FLIT mejoró el suyo: se puede comparar, y aprobar el mismo texto propio sirve para decir que ya se revisó", async () => {
    estado = estadoTextos({ vigente: propia, flit: resumenTexto({ id: "f1", numero: 3, nota: "Más claro." }), flitMejoro: true, historial: [propia] });
    versiones.p2 = { ...versionTexto(), version: propia };
    await abrir();
    expect(screen.getByText("FLIT mejoró su texto")).toBeInTheDocument();
    await tocar("Comparar con el mío");
    await screen.findByRole("textbox", { name: "Fundamento" });
    expect(boton("Revisar y aprobar").disabled).toBe(false);
  });

  it("volver al de FLIT se confirma", async () => {
    estado = estadoTextos({ vigente: propia, historial: [propia] });
    await abrir();
    await tocar("Volver al de FLIT");
    expect(pedidos("POST", "/textos-dp/usar-flit")).toHaveLength(0);
    await tocar("Volver al de FLIT", within(screen.getByRole("dialog")));
    expect(screen.getByText(/Lo que sale hoy: texto de FLIT/)).toBeInTheDocument();
  });

  it("de una anterior se puede partir, si no hay ya un borrador", async () => {
    estado = estadoTextos({ vigente: propia, historial: [propia, vieja] });
    versiones.p1 = { ...versionTexto(), version: vieja };
    versiones.p2 = { ...versionTexto(), version: propia };
    await abrir();
    await tocar("Partir de esta");
    expect(pedidos("POST", "/textos-dp/borrador")[0][1].body).toEqual({ desdeId: "p1" });
    await screen.findByRole("textbox", { name: "Fundamento" });
    expect(screen.queryByRole("button", { name: "Partir de esta" })).toBeNull();
  });

  it("descartar el borrador se confirma", async () => {
    await conBorrador();
    await tocar("Descartar borrador");
    expect(pedidos("DELETE", "/textos-dp/borrador")).toHaveLength(0);
    await tocar("Descartar borrador", within(screen.getByRole("dialog")));
    expect(pedidos("DELETE", "/textos-dp/borrador")).toHaveLength(1);
    expect(screen.queryByRole("textbox", { name: "Fundamento" })).toBeNull();
  });

  const descartar = async () => {
    await tocar("Descartar borrador");
    await tocar("Descartar borrador", within(screen.getByRole("dialog")));
  };

  it("se descarta lo último que guardó esta persona, no lo que cargó al abrir", async () => {
    await conBorrador();
    escribir("Petición", "Lo mío en A.");
    await tocar("Guardar cambios");
    await descartar();
    expect(pedidos("DELETE", "/textos-dp/borrador").map(([, op]) => op.query.revision)).toEqual(["r1+"]);
    expect(screen.queryByRole("textbox", { name: "Fundamento" })).toBeNull();
  });

  it("si otra persona lo cambió, no lo descarta: lo dice, muestra lo último y desde ahí sí se puede", async () => {
    await conBorrador();
    escribir("Petición", "Lo mío en A.");
    await tocar("Guardar cambios");
    versiones.b1 = { ...versionTexto(), argumentos: [argumentoTexto("A", "Prescripción", { peticion: "Lo suyo en A." })], version: borrador({ revision: "r9" }) };
    estado = { ...estado, borrador: versiones.b1.version };
    await descartar();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText(/^No se descartó: otra persona cambió el borrador/)).toBeInTheDocument();
    await waitFor(() => expect(caja("Petición").value).toBe("Lo suyo en A."));
    await descartar();
    expect(pedidos("DELETE", "/textos-dp/borrador").at(-1)![1].query.revision).toBe("r9");
    expect(screen.queryByText(/^No se descartó/)).toBeNull();
    expect(screen.queryByRole("textbox", { name: "Fundamento" })).toBeNull();
  });

  it("si otra persona ya lo aprobó, no dice «descartado»: muestra que ya es lo que sale hoy", async () => {
    await conBorrador();
    falla["DELETE /textos-dp/borrador"] = () => {
      throw new ApiError(409, "No hay un borrador del texto.", "SIN_BORRADOR");
    };
    estado = { ...estado, borrador: null, vigente: resumenTexto({ id: "b1", numero: 2, esDeFlit: false, nota: "Ajuste." }) };
    await descartar();
    expect(screen.getByText(/^El borrador ya no estaba: otra persona lo aprobó o lo descartó/)).toBeInTheDocument();
    expect(await screen.findByText(/Lo que sale hoy: .*versión 2/)).toBeInTheDocument();
    expect(screen.queryByText("Borrador descartado.")).toBeNull();
  });
});

describe("quién puede qué", () => {
  it("quien solo genera cartas ve el texto, pero no lo cambia", async () => {
    estado = estadoTextos({ puedeAprobar: false, borrador: borrador() });
    await abrir();
    expect(boton(/^Ver la carta/)).toBeInTheDocument();
    expect(boton(/^Ver borrador/)).toBeInTheDocument();
    for (const n of [/Preparar/, /Descartar/, /Revisar y aprobar/]) expect(screen.queryByRole("button", { name: n })).toBeNull();
    expect(screen.queryByRole("combobox", { name: /Quién tiene/ })).toBeNull();
    expect(screen.getByText("Sin indicar")).toBeInTheDocument();
  });

  it("el SuperAdmin elige la empresa y pide la de esa empresa", async () => {
    superAdmin = true;
    estado = estadoTextos({ puedeAprobar: false });
    await abrir();
    expect(pedidos("GET", "/textos-dp")).toHaveLength(0);
    await act(async () => void fireEvent.change(await screen.findByLabelText("Empresa"), { target: { value: "e1" } }));
    expect(pedidos("GET", "/textos-dp")[0][1].query).toMatchObject({ empresa: "e1" });
    expect(pedidos("GET", "/textos-dp/tipo-flota")[0][1].query).toMatchObject({ empresa: "e1" });
  });

  it("en el de FLIT no hay tipo de flota ni «volver al de FLIT», y se compara con lo que sale hoy", async () => {
    superAdmin = true;
    versiones.b1 = { ...versionTexto(), argumentos: [argumentoTexto("A", "Prescripción", { titulo: "Nuevo" }), argumentoTexto("C", "Caducidad")], version: borrador({ esDeFlit: true }) };
    estado = estadoTextos({ borrador: versiones.b1.version });
    await abrir(TextoDeFlit);
    await screen.findByRole("button", { name: "Comparar con lo que sale hoy" });
    expect(pedidos("GET", "/textos-dp")[0][1].query).toMatchObject({ alcance: "flit" });
    expect(screen.queryByText("Quién tiene los vehículos")).toBeNull();
    expect(screen.queryByRole("button", { name: "Volver al de FLIT" })).toBeNull();
  });
});

describe("quién tiene los vehículos", () => {
  it("se guarda al elegir, y «Sin indicar» lo borra", async () => {
    await abrir();
    const lista = () => screen.getByRole("combobox", { name: "Quién tiene los vehículos de Empresa Uno" }) as HTMLSelectElement;
    await act(async () => void fireEvent.change(lista(), { target: { value: "Arrendada" } }));
    expect(pedidos("PUT", "/textos-dp/tipo-flota")[0][1].body).toEqual({ nit: "900", tipoFlota: "Arrendada" });
    expect(lista().value).toBe("Arrendada");
    await act(async () => void fireEvent.change(lista(), { target: { value: "" } }));
    expect(pedidos("PUT", "/textos-dp/tipo-flota")[1][1].body).toEqual({ nit: "900", tipoFlota: null });
  });

  it("si falla, lo dice y queda como estaba", async () => {
    falla["PUT /textos-dp/tipo-flota"] = () => {
      throw new ApiError(404, "Ese NIT no es de tu empresa.");
    };
    await abrir();
    const lista = screen.getByRole("combobox", { name: /Quién tiene/ }) as HTMLSelectElement;
    await act(async () => void fireEvent.change(lista, { target: { value: "Arrendada" } }));
    expect(screen.getByText("Ese NIT no es de tu empresa.")).toBeInTheDocument();
    expect(lista.value).toBe("");
  });
});

describe("lo que confundía", () => {
  it("solo pregunta si los tienen sus clientes; lo guardado antes como propio se lee «Sin indicar»", async () => {
    flotas = [{ nit: "900", nombre: "Empresa Uno", esLaEmpresa: true, tipoFlota: "Propia" }];
    await abrir();
    const lista = screen.getByRole("combobox", { name: /Quién tiene/ }) as HTMLSelectElement;
    expect([...lista.options].map((o) => o.text)).toEqual(["Sin indicar", "Sus clientes"]);
    expect(lista.selectedOptions[0].text).toBe("Sin indicar");
  });

  it("las acciones del borrador van antes del texto y no flotan", async () => {
    await conBorrador();
    const aprobar = boton("Revisar y aprobar");
    expect(aprobar.compareDocumentPosition(caja("Fundamento")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(aprobar.closest('[class*="sticky"]')).toBeNull();
  });
});

describe("el aviso en Inicio", () => {
  const ver = async () => act(async () => void render(<AvisoTextos />));
  it("solo aparece si FLIT mejoró el suyo o si no hay ninguno aprobado", async () => {
    await ver();
    expect(screen.queryByRole("link")).toBeNull();
    cleanup();
    estado = estadoTextos({ flitMejoro: true });
    await ver();
    expect(screen.getByRole("link", { name: "Comparar los textos" })).toHaveAttribute("href", "/configuracion/textos-dp");
    cleanup();
    estado = estadoTextos({ vigente: null });
    await ver();
    expect(screen.getByText("Hoy no puede salir ninguna carta")).toBeInTheDocument();
  });
});
