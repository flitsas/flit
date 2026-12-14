// Frente 7 (épica #15065) · «Programar envío» con Para, CC, varios días, asunto, cuerpo con {{tabla}}, vista previa,
// «Texto sugerido» y «Enviar ahora», contra el mock de /programaciones (contrato §3). Solo correos @ejemplo.test.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { SesionComparendos } from "@/lib/sesion";

const sesion = vi.hoisted(() => ({ actual: null as SesionComparendos | null }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: sesion.actual, cargando: false, error: null }),
}));
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(window.location.search),
}));

import Page from "@/app/(app)/reportes/consultas/page";
import type { GuardarProgramacion } from "@/lib/api/consultas-personalizadas";
import { PROGRAMADA, instalarServidor, type OpcionesMock, type Peticion } from "./mockServidor";

const CAPACIDADES = { derechosPeticion: true, consultaContraventor: true, cambioContraventor: true, ocr: true, reportes: true };
const T = "cmp-query-programar";

async function abrirPanel(opciones: OpcionesMock = {}) {
  sesion.actual = {
    usuario: { id: "u", email: "a@ejemplo.test", esSuperAdmin: false },
    permisos: ["comparendos.reportes.consultas", "comparendos.reportes.programar"],
    empresa: { id: "mia", nombre: "Mi empresa", capacidades: CAPACIDADES },
  };
  const servidor = instalarServidor(opciones);
  render(<Page />);
  fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
  return { ...servidor, panel: await screen.findByTestId(T) };
}

async function abrirNuevo(opciones: OpcionesMock = {}) {
  const r = await abrirPanel(opciones);
  fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
  return r;
}

function escribir(campo: "destinatarios" | "cc", texto: string) {
  const c = screen.getByTestId(`${T}-${campo}-input`);
  fireEvent.change(c, { target: { value: texto } });
  fireEvent.keyDown(c, { key: "Enter" });
}
const fichas = (cc = false) => screen.queryAllByTestId(cc ? `${T}-cc-chip` : `${T}-chip`).map((c) => c.textContent);
const de = (peticiones: Peticion[], metodo: string, ruta: string) => peticiones.filter((p) => p.metodo === metodo && p.ruta === ruta);
const guardados = (peticiones: Peticion[]) => de(peticiones, "POST", "/programaciones").map((p) => p.cuerpo as GuardarProgramacion);

beforeEach(() => window.history.replaceState(null, "", "/reportes/consultas"));
afterEach(() => vi.unstubAllGlobals());

describe("Frente 7 · el formulario guarda lo nuevo", () => {
  it("varios días, CC, asunto, cuerpo y sin Excel viajan en el cuerpo de guardar, con los días ordenados", async () => {
    const { peticiones } = await abrirNuevo();
    fireEvent.click(screen.getByTestId(`${T}-dia-4`));
    fireEvent.click(screen.getByTestId(`${T}-dia-3`));
    escribir("destinatarios", "Gerencia@Ejemplo.test");
    escribir("cc", "jefe@ejemplo.test, Gerencia@ejemplo.test copia@ejemplo.test");
    fireEvent.change(screen.getByTestId(`${T}-asunto`), { target: { value: "  Comparendos de la semana " } });
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Hola,\n\n{{tabla}}" } });
    fireEvent.click(screen.getByTestId(`${T}-adjuntar-excel`));
    expect(fichas()).toEqual(["gerencia@ejemplo.test"]);
    expect(fichas(true)).toEqual(["jefe@ejemplo.test", "gerencia@ejemplo.test", "copia@ejemplo.test"]);
    fireEvent.click(screen.getByTestId(`${T}-guardar`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(1));
    expect(guardados(peticiones)[0]).toEqual({
      consultaId: "mia-1", periodicidad: "semanal", diasSemana: [1, 3, 4], diaMes: null, hora: "07:00",
      destinatarios: ["gerencia@ejemplo.test"], cc: ["jefe@ejemplo.test", "gerencia@ejemplo.test", "copia@ejemplo.test"],
      asunto: "Comparendos de la semana", cuerpo: "Hola,\n\n{{tabla}}", adjuntarExcel: false, activa: true,
    });
    expect(await screen.findByText(/Listo: cada lunes, miércoles y jueves a las 07:00, a 1 destinatario/)).toBeInTheDocument();
  });

  it("editar un envío con CC, asunto y cuerpo los precarga, y pausarlo no los pierde", async () => {
    const programada = { ...PROGRAMADA, diasSemana: [1, 4], cc: ["copia@ejemplo.test"], asunto: "Mi asunto", cuerpo: "Hola {{tabla}}", adjuntarExcel: false };
    const { panel, peticiones } = await abrirPanel({ programaciones: [programada] });
    const tarjeta = await within(panel).findByTestId(`${T}-envio-prog-1`);
    expect(tarjeta).toHaveTextContent("Cada lunes y jueves a las 07:00");
    expect(within(tarjeta).getByTestId(`${T}-cc-prog-1`)).toHaveTextContent("Copia: copia@ejemplo.test");
    fireEvent.click(within(tarjeta).getByTestId(`${T}-activo-prog-1`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(1));
    expect(guardados(peticiones)[0]).toMatchObject({ id: "prog-1", activa: false, diasSemana: [1, 4], cc: ["copia@ejemplo.test"], asunto: "Mi asunto", cuerpo: "Hola {{tabla}}", adjuntarExcel: false });
    fireEvent.click(await within(panel).findByTestId(`${T}-editar-prog-1`));
    expect(screen.getByTestId(`${T}-asunto`)).toHaveValue("Mi asunto");
    expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Hola {{tabla}}");
    expect(screen.getByTestId(`${T}-adjuntar-excel`)).not.toBeChecked();
    expect(fichas(true)).toEqual(["copia@ejemplo.test"]);
  });

  it("sin ningún día marcado se dice por qué y no se puede guardar ni enviar", async () => {
    await abrirNuevo();
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-dia-1`));
    expect(screen.getByTestId(`${T}-sin-dias`)).toHaveTextContent("Marca al menos un día");
    expect(screen.getByTestId(`${T}-guardar`)).toBeDisabled();
    expect(screen.getByTestId(`${T}-enviar-ahora`)).toBeDisabled();
    fireEvent.click(screen.getByTestId(`${T}-dia-2`));
    expect(screen.queryByTestId(`${T}-sin-dias`)).not.toBeInTheDocument();
    expect(screen.getByTestId(`${T}-guardar`)).toBeEnabled();
  });

  it("mensual no pide días de la semana y su botón dice Guardar; semanal dice «Guardar días»", async () => {
    await abrirNuevo();
    expect(screen.getByTestId(`${T}-guardar`)).toHaveTextContent("Guardar días");
    fireEvent.change(screen.getByTestId(`${T}-periodicidad`), { target: { value: "mensual" } });
    expect(screen.queryByTestId(`${T}-dias`)).not.toBeInTheDocument();
    expect(screen.getByTestId(`${T}-guardar`)).toHaveTextContent(/^Guardar$/);
  });

  it("un correo inválido en CC bloquea Guardar igual que en Para, y se nombra", async () => {
    await abrirNuevo();
    escribir("destinatarios", "a@ejemplo.test");
    escribir("cc", "sin-arroba");
    expect(screen.getByTestId(`${T}-cc-correos-invalidos`)).toHaveTextContent("sin-arroba");
    expect(screen.getByTestId(`${T}-guardar`)).toBeDisabled();
    fireEvent.change(screen.getByTestId(`${T}-cc-input`), { target: { value: "" } });
    expect(screen.getByTestId(`${T}-guardar`)).toBeEnabled();
  });
});

describe("Frente 7 · cuerpo con {{tabla}}", () => {
  it("«Insertar {{tabla}}» la pone donde está el cursor", async () => {
    await abrirNuevo();
    const cuerpo = screen.getByTestId(`${T}-cuerpo`) as HTMLTextAreaElement;
    fireEvent.change(cuerpo, { target: { value: "Hola,\n\nGracias." } });
    cuerpo.setSelectionRange(7, 7);
    fireEvent.click(screen.getByTestId(`${T}-insertar-tabla`));
    expect(cuerpo.value).toBe("Hola,\n\n{{tabla}}Gracias.");
  });

  it("un cuerpo escrito sin {{tabla}} avisa que el correo saldría sin la tabla; vacío no avisa", async () => {
    await abrirNuevo();
    expect(screen.queryByTestId(`${T}-sin-tabla`)).not.toBeInTheDocument();
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Solo texto" } });
    expect(screen.getByTestId(`${T}-sin-tabla`)).toHaveTextContent("saldría sin la tabla");
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Solo texto {{tabla}}" } });
    expect(screen.queryByTestId(`${T}-sin-tabla`)).not.toBeInTheDocument();
  });
});

describe("Frente 7 · vista previa con las filas reales", () => {
  it("se pide con el mismo cuerpo de guardar, muestra asunto, filas y el correo en un iframe sin permisos", async () => {
    const { peticiones } = await abrirNuevo();
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Hola {{tabla}}" } });
    const asunto = await screen.findByTestId(`${T}-vista-asunto`, undefined, { timeout: 3000 });
    expect(asunto).toHaveTextContent("Reporte de comparendos — Mi empresa");
    expect(screen.getByTestId(`${T}-vista-filas`)).toHaveTextContent("2 filas de hoy");
    const marco = screen.getByTestId(`${T}-vista-html`) as HTMLIFrameElement;
    expect(marco.getAttribute("sandbox")).toBe("");
    expect(marco.getAttribute("srcdoc")).toContain("<table>");
    const pedidas = de(peticiones, "POST", "/programaciones/vista-previa");
    expect(pedidas.length).toBeGreaterThan(0);
    expect(pedidas[pedidas.length - 1].cuerpo).toMatchObject({ consultaId: "mia-1", cuerpo: "Hola {{tabla}}", diasSemana: [1], destinatarios: ["a@ejemplo.test"] });
  });

  it("seguir escribiendo no manda una petición por tecla: espera a que se deje de escribir", async () => {
    const { peticiones } = await abrirNuevo();
    await screen.findByTestId(`${T}-vista-asunto`, undefined, { timeout: 3000 });
    const antes = de(peticiones, "POST", "/programaciones/vista-previa").length;
    for (const t of ["H", "Ho", "Hol", "Hola"]) fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: t } });
    await waitFor(() => expect(de(peticiones, "POST", "/programaciones/vista-previa").length).toBe(antes + 1), { timeout: 3000 });
  });

  it("cambiar la hora o pausar no vuelve a pedirla (no cambia el correo)", async () => {
    const { peticiones } = await abrirNuevo();
    await screen.findByTestId(`${T}-vista-asunto`, undefined, { timeout: 3000 });
    const antes = de(peticiones, "POST", "/programaciones/vista-previa").length;
    fireEvent.change(screen.getByTestId(`${T}-hora`), { target: { value: "09:00" } });
    fireEvent.click(screen.getByTestId(`${T}-activo`));
    await new Promise((r) => setTimeout(r, 900));
    expect(de(peticiones, "POST", "/programaciones/vista-previa").length).toBe(antes);
  });

  it("si el servidor no la arma, lo dice y deja reintentar sin cerrar el formulario", async () => {
    const { fetchMock } = await abrirPanel();
    const original = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (entrada, init) =>
      String(entrada).includes("/vista-previa")
        ? new Response(JSON.stringify({ code: "ERROR", error: "No se pudo armar la vista previa ahora." }), { status: 500, headers: { "Content-Type": "application/json" } })
        : original(entrada, init),
    );
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    expect(await within(screen.getByTestId(`${T}-vista-previa`)).findByText("No se pudo armar la vista previa ahora.", undefined, { timeout: 3000 })).toBeInTheDocument();
    expect(within(screen.getByTestId(`${T}-vista-previa`)).getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
    expect(screen.getByTestId(`${T}-formulario`)).toBeInTheDocument();
  });
});

describe("Frente 7 · Texto sugerido", () => {
  it("con el asunto y el cuerpo vacíos los llena sin preguntar", async () => {
    await abrirNuevo();
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    await waitFor(() => expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Hola,\n\n{{tabla}}\n\nEl de mayor valor es CCC330."));
    expect(screen.getByTestId(`${T}-asunto`)).toHaveValue("Reporte de comparendos — Mi empresa");
    expect(screen.queryByTestId(`${T}-confirmar-texto`)).not.toBeInTheDocument();
  });

  it("si ya escribiste algo, pregunta antes de reemplazarlo: «Conservar el mío» no toca nada", async () => {
    const { peticiones } = await abrirNuevo();
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Mi texto {{tabla}}" } });
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    expect(screen.getByTestId(`${T}-confirmar-texto`)).toHaveTextContent("reemplaza el asunto y el cuerpo que escribiste");
    expect(de(peticiones, "GET", "/programaciones/texto-sugerido")).toHaveLength(0);
    fireEvent.click(within(screen.getByTestId(`${T}-confirmar-texto`)).getByRole("button", { name: "Conservar el mío" }));
    expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Mi texto {{tabla}}");
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    fireEvent.click(screen.getByTestId(`${T}-reemplazar-texto`));
    await waitFor(() => expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Hola,\n\n{{tabla}}\n\nEl de mayor valor es CCC330."));
    expect(de(peticiones, "GET", "/programaciones/texto-sugerido")[0].query.get("consultaId")).toBe("mia-1");
  });

  it("Escape en la pregunta la cancela sin cerrar el modal", async () => {
    await abrirNuevo();
    fireEvent.change(screen.getByTestId(`${T}-asunto`), { target: { value: "Mío" } });
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    fireEvent.keyDown(screen.getByTestId(`${T}-confirmar-texto`), { key: "Escape" });
    expect(screen.queryByTestId(`${T}-confirmar-texto`)).not.toBeInTheDocument();
    expect(screen.getByTestId(T)).toBeInTheDocument();
    expect(screen.getByTestId(`${T}-asunto`)).toHaveValue("Mío");
  });

  it("si el servidor falla, lo dice junto al cuerpo y conserva lo escrito", async () => {
    await abrirNuevo({ errorTextoSugerido: { status: 500, code: "ERROR", error: "No se pudo armar el texto ahora." } });
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    expect(await screen.findByTestId(`${T}-error-texto`)).toHaveTextContent("No se pudo armar el texto ahora.");
    expect(screen.getByTestId(`${T}-formulario`)).toBeInTheDocument();
  });
});

describe("Frente 7 · Enviar ahora manda un correo de verdad: se confirma", () => {
  it("desde el formulario: nada sale hasta confirmar; al confirmar guarda y envía, en ese orden", async () => {
    const { peticiones } = await abrirNuevo();
    escribir("destinatarios", "a@ejemplo.test b@ejemplo.test");
    escribir("cc", "c@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    expect(screen.getByTestId(`${T}-confirmar-envio`)).toHaveTextContent("Se enviará ahora a 2 destinatarios (y 1 en copia)");
    expect(guardados(peticiones)).toHaveLength(0);
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    await screen.findByText("Listo: Enviado a 3 destinatarios");
    const orden = peticiones.filter((p) => p.metodo === "POST" && !p.ruta.endsWith("/vista-previa")).map((p) => p.ruta);
    expect(orden).toEqual(["/programaciones", "/programaciones/prog-1/enviar-ahora"]);
    expect(screen.queryByTestId(`${T}-formulario`)).not.toBeInTheDocument();
  });

  it("cancelar la confirmación no envía ni guarda; Escape tampoco cierra el modal", async () => {
    const { peticiones } = await abrirNuevo();
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.keyDown(screen.getByTestId(`${T}-confirmar-envio`), { key: "Escape" });
    expect(screen.queryByTestId(`${T}-confirmar-envio`)).not.toBeInTheDocument();
    expect(screen.getByTestId(T)).toBeInTheDocument();
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(within(screen.getByTestId(`${T}-confirmar-envio`)).getByRole("button", { name: "Cancelar" }));
    expect(guardados(peticiones)).toHaveLength(0);
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
  });

  it("si guarda pero el envío falla, el error se lee y reintentar usa el mismo envío (no lo duplica)", async () => {
    const { peticiones, fetchMock } = await abrirNuevo({ errorEnviar: { status: 502, code: "ERROR", error: "El correo no salió. Intenta de nuevo." } });
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    expect(await screen.findByTestId(`${T}-error`)).toHaveTextContent("El correo no salió. Intenta de nuevo.");
    expect(screen.getByTestId(`${T}-formulario`)).toBeInTheDocument();
    expect(fetchMock).toBeDefined();
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(2));
    expect(guardados(peticiones)[0].id).toBeUndefined();
    expect(guardados(peticiones)[1].id).toBe("prog-1");
  });

  it("desde la tarjeta: pide confirmación y manda el envío ya guardado, sin guardar nada", async () => {
    const { panel, peticiones } = await abrirPanel({ programaciones: [PROGRAMADA] });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    expect(screen.getByTestId(`${T}-confirmar-envio-prog-1`)).toHaveTextContent("Se enviará ahora a 3 destinatarios");
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    await screen.findByText("Listo: Enviado a 3 destinatarios");
    expect(de(peticiones, "POST", "/programaciones/prog-1/enviar-ahora")).toHaveLength(1);
    expect(guardados(peticiones)).toHaveLength(0);
  });

  it("Escape en la confirmación de la tarjeta la cancela sin cerrar el panel", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA] });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.keyDown(screen.getByTestId(`${T}-confirmar-envio-prog-1`), { key: "Escape" });
    expect(screen.queryByTestId(`${T}-confirmar-envio-prog-1`)).not.toBeInTheDocument();
    expect(screen.getByTestId(T)).toBeInTheDocument();
  });

  it("el SuperAdmin no ve «Enviar ahora» (solo lectura)", async () => {
    sesion.actual = { usuario: { id: "s", email: "s@ejemplo.test", esSuperAdmin: true }, permisos: [], empresa: null };
    window.history.replaceState(null, "", "/reportes/consultas?empresa=e1");
    instalarServidor({ programaciones: [PROGRAMADA] });
    render(<Page />);
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    const panel = await screen.findByTestId(T);
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    expect(within(panel).queryByTestId(`${T}-enviar-ahora-prog-1`)).not.toBeInTheDocument();
  });
});
