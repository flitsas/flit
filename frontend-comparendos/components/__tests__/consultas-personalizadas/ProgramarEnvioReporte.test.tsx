// Frente 7 (épica #15065) · «Programar envío» con Para, CC, varios días, asunto, cuerpo con {{tabla}}, vista previa,
// «Texto sugerido» y «Enviar ahora», contra el mock de /programaciones (contrato §3). Solo correos @ejemplo.test.
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type React from "react";
import type { SesionComparendos } from "@/lib/sesion";

const sesion = vi.hoisted(() => ({ actual: null as SesionComparendos | null }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: sesion.actual, cargando: false, error: null }),
}));
vi.mock("next/navigation", async () => await import("./mockNavegacion"));

import Page from "@/app/(app)/reportes/consultas/page";
import { reiniciarNavegacion } from "./mockNavegacion";
import type { GuardarProgramacion } from "@/lib/api/consultas-personalizadas";
import { clasificarResultado } from "@/components/consultas-personalizadas/ProgramarEnvio";
import { COMPARENDO_CAMPOS_FUTUROS, COMPARENDO_DATE_FIELDS } from "@/lib/api/consultas-personalizadas";
import { DE_FABRICA_REPORTE, DE_FABRICA, PROGRAMADA, instalarServidor, type OpcionesMock, type Peticion } from "./mockServidor";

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

beforeEach(() => {
  reiniciarNavegacion();
  window.history.replaceState(null, "", "/reportes/consultas");
});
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
    expect(fichas()).toEqual(["gerencia@ejemplo.test"]);
    expect(fichas(true)).toEqual(["jefe@ejemplo.test", "gerencia@ejemplo.test", "copia@ejemplo.test"]);
    fireEvent.click(screen.getByTestId(`${T}-guardar`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(1));
    expect(guardados(peticiones)[0]).toEqual({
      consultaId: "mia-1", periodicidad: "semanal", diasSemana: [1, 3, 4], diaMes: null, hora: "07:00",
      destinatarios: ["gerencia@ejemplo.test"], cc: ["jefe@ejemplo.test", "gerencia@ejemplo.test", "copia@ejemplo.test"],
      asunto: "Comparendos de la semana", cuerpo: "Hola,\n\n{{tabla}}", adjuntarExcel: true, activa: true,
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
    expect(guardados(peticiones)[0]).toMatchObject({ id: "prog-1", activa: false, diasSemana: [1, 4], cc: ["copia@ejemplo.test"], asunto: "Mi asunto", cuerpo: "Hola {{tabla}}", adjuntarExcel: true });
    fireEvent.click(await within(panel).findByTestId(`${T}-editar-prog-1`));
    expect(screen.getByTestId(`${T}-asunto`)).toHaveValue("Mi asunto");
    expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Hola {{tabla}}");
    // Aunque el envío viejo lo tuviera sin Excel, ahora va siempre.
    expect(screen.queryByTestId(`${T}-adjuntar-excel`)).not.toBeInTheDocument();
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
    expect(screen.getByTestId(`${T}-confirmar-envio`)).toHaveTextContent("Se enviará ahora el reporte de Mi empresa a 2 destinatarios (y 1 en copia)");
    expect(guardados(peticiones)).toHaveLength(0);
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    await screen.findByText("Listo: Enviado a 3 destinatarios", undefined, { timeout: 3000 });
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
    expect(screen.getByTestId(`${T}-confirmar-envio-prog-1`)).toHaveTextContent("Se enviará ahora el reporte de Mi empresa a 3 destinatarios");
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    await screen.findByText("Listo: Enviado a 3 destinatarios", undefined, { timeout: 3000 });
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
});

describe("Frente 7 · variables del cuerpo", () => {
  it("las cuatro variables se explican en pantalla y cada una se inserta donde está el cursor", async () => {
    await abrirNuevo();
    const zona = screen.getByTestId(`${T}-variables`);
    for (const v of ["{{tabla}}", "{{analisis}}", "{{empresa}}", "{{total}}", "{{fecha}}"]) expect(within(zona).getAllByText(v).length).toBeGreaterThan(0);
    expect(zona).toHaveTextContent("las primeras 10 filas; el resto va en el Excel adjunto");
    expect(zona).toHaveTextContent("el nombre de la empresa elegida: Mi empresa");
    expect(zona).toHaveTextContent("el resumen de las filas de cada envío");
    expect(screen.getByRole("button", { name: "Insertar {{analisis}}: el resumen de las filas de cada envío" })).toBeInTheDocument();
    const cuerpo = screen.getByTestId(`${T}-cuerpo`) as HTMLTextAreaElement;
    fireEvent.change(cuerpo, { target: { value: "Hola , total" } });
    cuerpo.setSelectionRange(5, 5);
    fireEvent.click(screen.getByTestId(`${T}-insertar-empresa`));
    expect(cuerpo.value).toBe("Hola {{empresa}}, total");
    fireEvent.click(screen.getByTestId(`${T}-insertar-fecha`));
    expect(cuerpo.value).toContain("{{fecha}}");
    fireEvent.click(screen.getByTestId(`${T}-insertar-analisis`));
    expect(cuerpo.value).toContain("{{analisis}}");
  });

  it("{{tabla}} dos veces avisa que va una sola vez; una vez no", async () => {
    await abrirNuevo();
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "{{tabla}} y {{tabla}}" } });
    expect(screen.getByTestId(`${T}-tabla-repetida`)).toHaveTextContent("una sola vez");
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "{{tabla}}" } });
    expect(screen.queryByTestId(`${T}-tabla-repetida`)).not.toBeInTheDocument();
  });
});

describe("Frente 7 · «Sin novedades» no es un error", () => {
  const SIN_NOVEDADES = "Sin novedades desde el último envío: no se envió el correo.";

  it("en la tarjeta de la programación se ve como aviso neutro, y un resultado normal queda como texto", async () => {
    const { panel } = await abrirPanel({ programaciones: [{ ...PROGRAMADA, ultimoResultado: SIN_NOVEDADES }, { ...PROGRAMADA, id: "prog-2", ultimoResultado: "Enviado a 3 destinatarios" }] });
    const tarjeta = await within(panel).findByTestId(`${T}-envio-prog-1`);
    expect(within(tarjeta).getByTestId(`${T}-sin-novedades-prog-1`)).toHaveTextContent(SIN_NOVEDADES);
    const otra = await within(panel).findByTestId(`${T}-envio-prog-2`);
    expect(within(otra).queryByTestId(`${T}-sin-novedades-prog-2`)).not.toBeInTheDocument();
    expect(within(tarjeta).queryByRole("alert")).not.toBeInTheDocument();
  });

  it("«Enviar ahora» con ese resultado muestra el aviso neutro, sin «Listo:» ni tono de éxito", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA], resultadoEnvio: SIN_NOVEDADES });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    const aviso = await screen.findByTestId(`${T}-aviso`);
    expect(aviso).toHaveAttribute("data-tono", "neutro");
    expect(aviso).toHaveTextContent(SIN_NOVEDADES);
    expect(aviso).not.toHaveTextContent("Listo");
  });

  it("un envío normal sí dice «Listo» con tono de éxito", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA] });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    const aviso = await screen.findByTestId(`${T}-aviso`);
    expect(aviso).toHaveAttribute("data-tono", "exito");
    expect(aviso).toHaveTextContent("Listo: Enviado a 3 destinatarios");
  });
});

describe("Frente 7 · «Reporte de comparendos» del sistema se programa con una copia transparente", () => {
  async function conReporte(opciones: OpcionesMock = {}) {
    sesion.actual = {
      usuario: { id: "u", email: "a@ejemplo.test", esSuperAdmin: false },
      permisos: ["comparendos.reportes.consultas", "comparendos.reportes.programar"],
      empresa: { id: "mia", nombre: "Mi empresa", capacidades: CAPACIDADES },
    };
    const servidor = instalarServidor({ conReporteDeFabrica: true, ...opciones });
    render(<Page />);
    return { ...servidor, boton: await screen.findByTestId(`cmp-query-programar-${DE_FABRICA_REPORTE.id}`) };
  }

  it("solo ese reporte del sistema ofrece «Programar envío»; las otras del sistema no", async () => {
    await conReporte();
    expect(screen.queryByTestId(`cmp-query-programar-${DE_FABRICA.id}`)).not.toBeInTheDocument();
  });

  it("al pulsarlo guarda una copia con el id de fábrica, sin pedir nombre, y abre el modal de esa copia", async () => {
    const { boton, peticiones } = await conReporte();
    fireEvent.click(boton);
    const panel = await screen.findByTestId(T);
    const guardar = peticiones.filter((p) => p.metodo === "POST" && p.ruta === "/saved");
    expect(guardar).toHaveLength(1);
    expect(guardar[0].cuerpo).toMatchObject({ id: DE_FABRICA_REPORTE.id, nombre: "Reporte de comparendos" });
    expect(screen.queryByRole("dialog", { name: /guardar|nombre/i })).not.toBeInTheDocument();
    // El envío se programa sobre la copia (id nuevo), no sobre la de fábrica.
    fireEvent.click(await within(panel).findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-guardar`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(1));
    expect(guardados(peticiones)[0].consultaId).not.toBe(DE_FABRICA_REPORTE.id);
    expect(guardados(peticiones)[0].consultaId).toMatch(/^copia-/);
  });

  it("si ya hay una copia propia con ese nombre, la reutiliza: no guarda otra", async () => {
    const { boton, peticiones } = await conReporte({ conCopiaDelReporte: true });
    fireEvent.click(boton);
    await screen.findByTestId(T);
    expect(peticiones.some((p) => p.metodo === "POST" && p.ruta === "/saved")).toBe(false);
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-guardar`));
    await waitFor(() => expect(guardados(peticiones)).toHaveLength(1));
    expect(guardados(peticiones)[0].consultaId).toBe("copia-previa");
  });

  it("si la copia falla, lo dice y no abre el modal", async () => {
    const { boton } = await conReporte({ errorGuardar: { status: 500, code: "ERROR", error: "No se pudo guardar ahora." } });
    fireEvent.click(boton);
    expect(await screen.findByText("No se pudo guardar ahora.")).toBeInTheDocument();
    expect(screen.queryByTestId(T)).not.toBeInTheDocument();
  });
});

describe("Frente 7 · «Enviar ahora»: lo que contesta el servidor se muestra tal cual", () => {
  it("clasifica el resultado: Enviado = éxito, Sin novedades = neutro, lo demás = aviso sin «Listo:»", () => {
    expect(clasificarResultado("Enviado a 3 destinatarios")).toEqual({ texto: "Listo: Enviado a 3 destinatarios", tono: "success" });
    expect(clasificarResultado("Sin novedades desde el último envío: no se envió el correo.")).toMatchObject({ tono: "info" });
    expect(clasificarResultado("No se envió por un problema temporal. Intenta de nuevo en unos minutos.")).toEqual({
      texto: "No se envió por un problema temporal. Intenta de nuevo en unos minutos.",
      tono: "warning",
    });
  });

  it("un resultado de «no se envió» sale como aviso con su texto, sin «Listo:»", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA], resultadoEnvio: "No se envió por un problema temporal. Intenta de nuevo en unos minutos." });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    const aviso = await screen.findByTestId(`${T}-aviso`);
    expect(aviso).toHaveAttribute("data-tono", "aviso");
    expect(aviso).toHaveTextContent("No se envió por un problema temporal. Intenta de nuevo en unos minutos.");
    expect(aviso).not.toHaveTextContent("Listo");
  });

  const LIMITE = "Espera 2 minutos entre envíos de este reporte.";

  it("el límite entre envíos (negativa 4xx) en la tarjeta: el mensaje del servidor tal cual, como aviso y no como falla", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA], errorEnviar: { status: 429, code: "ENVIO_RECIENTE", error: LIMITE } });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    const caja = await screen.findByTestId(`${T}-error-tarjeta-prog-1`);
    expect(caja).toHaveAttribute("data-tono", "aviso");
    expect(caja).toHaveTextContent(LIMITE);
  });

  it("el límite desde el formulario: aviso en el pie con el mensaje tal cual, y el envío queda guardado una sola vez", async () => {
    const { peticiones } = await abrirNuevo({ errorEnviar: { status: 429, code: "ENVIO_RECIENTE", error: LIMITE } });
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    const pie = await screen.findByTestId(`${T}-error`);
    expect(pie).toHaveAttribute("data-tono", "aviso");
    expect(pie).toHaveTextContent(LIMITE);
    expect(guardados(peticiones)).toHaveLength(1);
  });

  it("una falla de verdad (500) sigue siendo error, no aviso", async () => {
    const { panel } = await abrirPanel({ programaciones: [PROGRAMADA], errorEnviar: { status: 500, code: "ERROR", error: "El correo no salió." } });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    expect(await screen.findByTestId(`${T}-error-tarjeta-prog-1`)).toHaveAttribute("data-tono", "error");
  });
});

describe("Frente 7 · «Rango sobre» de la consulta del reporte", () => {
  it("al abrir «Reporte de comparendos» el selector muestra «Último cambio…», no la primera opción", async () => {
    sesion.actual = {
      usuario: { id: "u", email: "a@ejemplo.test", esSuperAdmin: false },
      permisos: ["comparendos.reportes.consultas"],
      empresa: { id: "mia", nombre: "Mi empresa", capacidades: CAPACIDADES },
    };
    instalarServidor({ conReporteDeFabrica: true });
    render(<Page />);
    fireEvent.click(await screen.findByTestId(`cmp-query-guardada-${DE_FABRICA_REPORTE.id}`));
    const campo = (await screen.findByTestId("cmp-query-campo-fecha")) as HTMLSelectElement;
    await waitFor(() => expect(campo.value).toBe("ultimo_cambio"));
    expect(campo).toHaveDisplayValue("Último cambio (nuevo o cambio de estado)");
  });

  it("la opción existe en el catálogo del front, en el orden del backend (después de Pago), y no es una fecha futura", () => {
    const valores = COMPARENDO_DATE_FIELDS.map((f) => f.value);
    expect(valores).toContain("ultimo_cambio");
    expect(valores.indexOf("ultimo_cambio")).toBe(valores.indexOf("pago") + 1);
    expect(COMPARENDO_CAMPOS_FUTUROS).not.toContain("ultimo_cambio");
    expect(COMPARENDO_DATE_FIELDS.find((f) => f.value === "ultimo_cambio")?.label).toBe("Último cambio (nuevo o cambio de estado)");
  });
});

describe("Frente 7 · la vista previa escala el correo para que quepa", () => {
  afterEach(() => vi.unstubAllGlobals());

  /** Simula la medida de la columna: el observador avisa el ancho apenas se le pide observar. */
  function columnaDe(ancho: number) {
    vi.stubGlobal(
      "ResizeObserver",
      class {
        constructor(private cb: (e: { contentRect: { width: number } }[]) => void) {}
        observe() {
          this.cb([{ contentRect: { width: ancho } }]);
        }
        disconnect() {}
      },
    );
  }

  it("en una columna de 320 px el correo (640 px) se muestra al 50 % y su alto se duplica para llenar el recuadro", async () => {
    columnaDe(320);
    await abrirNuevo();
    const marco = (await screen.findByTestId(`${T}-vista-html`, undefined, { timeout: 3000 })) as HTMLIFrameElement;
    expect(marco.style.width).toBe("640px");
    expect(marco.style.transform).toBe("scale(0.5)");
    expect(marco.style.height).toBe("832px");
    expect(marco).toHaveAttribute("sandbox", "");
  });

  it("en una columna más ancha que el correo no lo agranda: escala 1", async () => {
    columnaDe(900);
    await abrirNuevo();
    const marco = await screen.findByTestId(`${T}-vista-html`, undefined, { timeout: 3000 });
    expect(marco.style.transform).toBe("scale(1)");
    expect(marco.style.height).toBe("416px");
  });
});

describe("Frente 7 · tras el aviso del límite, la pantalla queda limpia", () => {
  it("el 429 cierra la confirmación «Sí, enviar ahora» y quita el «Listo: Enviado…» de antes; queda solo el mensaje del servidor", async () => {
    const { panel, fetchMock } = await abrirPanel({ programaciones: [PROGRAMADA] });
    await within(panel).findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    expect(await screen.findByText("Listo: Enviado a 3 destinatarios", undefined, { timeout: 3000 })).toBeInTheDocument();

    const original = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (entrada, init) =>
      String(entrada).endsWith("/enviar-ahora")
        ? new Response(JSON.stringify({ code: "ENVIO_RECIENTE", error: "Espera 2 minutos entre envíos de este reporte." }), { status: 429, headers: { "Content-Type": "application/json" } })
        : original(entrada, init),
    );
    fireEvent.click(await screen.findByTestId(`${T}-enviar-ahora-prog-1`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si-prog-1`));
    expect(await screen.findByTestId(`${T}-error-tarjeta-prog-1`)).toHaveTextContent("Espera 2 minutos entre envíos de este reporte.");
    expect(screen.queryByTestId(`${T}-confirmar-envio-prog-1`)).not.toBeInTheDocument();
    expect(screen.queryByText("Listo: Enviado a 3 destinatarios")).not.toBeInTheDocument();
    expect(screen.queryByTestId(`${T}-aviso`)).not.toBeInTheDocument();
  });
});

describe("Frente 7 · el SuperAdmin programa por empresa", () => {
  async function comoSuperAdmin(opciones: OpcionesMock = {}) {
    sesion.actual = { usuario: { id: "s", email: "s@ejemplo.test", esSuperAdmin: true }, permisos: [], empresa: null };
    window.history.replaceState(null, "", "/reportes/consultas?empresa=e1");
    const servidor = instalarServidor(opciones);
    render(<Page />);
    return servidor;
  }
  const conEmpresa = (peticiones: Peticion[]) => peticiones.filter((p) => p.ruta.startsWith("/programaciones")).every((p) => p.query.get("empresa") === "e1");

  it("la cabecera dice para qué empresa programa y {{empresa}} se explica con ese nombre", async () => {
    await comoSuperAdmin();
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    await waitFor(() => expect(screen.getByTestId(`${T}-para-empresa`)).toHaveTextContent("Para: Renting Colombia"));
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    expect(screen.getByTestId(`${T}-variables`)).toHaveTextContent("el nombre de la empresa elegida: Renting Colombia");
  });

  it("vista previa, texto sugerido, guardar y enviar ahora funcionan, todo con ?empresa=", async () => {
    const { peticiones } = await comoSuperAdmin();
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test");
    await screen.findByTestId(`${T}-vista-asunto`, undefined, { timeout: 3000 });
    fireEvent.click(screen.getByTestId(`${T}-texto-sugerido`));
    await waitFor(() => expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("Hola,\n\n{{tabla}}\n\nEl de mayor valor es CCC330."));
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    await screen.findByText("Listo: Enviado a 3 destinatarios", undefined, { timeout: 3000 });
    expect(guardados(peticiones)).toHaveLength(1);
    expect(de(peticiones, "POST", "/programaciones/prog-1/enviar-ahora")).toHaveLength(1);
    expect(conEmpresa(peticiones)).toBe(true);
  });

  it("el reporte del sistema se copia con ?empresa= y la copia se programa en esa empresa", async () => {
    const { peticiones } = await comoSuperAdmin({ conReporteDeFabrica: true });
    fireEvent.click(await screen.findByTestId(`cmp-query-programar-${DE_FABRICA_REPORTE.id}`));
    await screen.findByTestId(T);
    const copia = peticiones.find((p) => p.metodo === "POST" && p.ruta === "/saved")!;
    expect(copia.query.get("empresa")).toBe("e1");
    expect(copia.cuerpo).toMatchObject({ id: DE_FABRICA_REPORTE.id });
  });

  it("sin empresa elegida no se guarda copia del reporte del sistema: solo el aviso", async () => {
    sesion.actual = { usuario: { id: "s", email: "s@ejemplo.test", esSuperAdmin: true }, permisos: [], empresa: null };
    window.history.replaceState(null, "", "/reportes/consultas");
    const { peticiones } = instalarServidor({ conReporteDeFabrica: true });
    render(<Page />);
    fireEvent.click(await screen.findByTestId(`cmp-query-programar-${DE_FABRICA_REPORTE.id}`));
    expect(await screen.findByTestId(`${T}-sin-empresa`)).toHaveTextContent("Elige una empresa para programar el envío");
    expect(peticiones.some((p) => p.metodo === "POST" && p.ruta === "/saved")).toBe(false);
  });
});

describe("Frente 7 · quién programó el envío", () => {
  it("si lo armó otra persona, la tarjeta dice «Programado por …»; si es del propio usuario, no dice nada", async () => {
    const { panel } = await abrirPanel({ programaciones: [{ ...PROGRAMADA, programadoPor: "FLIT" }, { ...PROGRAMADA, id: "prog-2", programadoPor: "Ana Pérez" }, { ...PROGRAMADA, id: "prog-3", programadoPor: null }] });
    expect(await within(panel).findByTestId(`${T}-programado-por-prog-1`)).toHaveTextContent("Programado por FLIT");
    expect(within(panel).getByTestId(`${T}-programado-por-prog-2`)).toHaveTextContent("Programado por Ana Pérez");
    await within(panel).findByTestId(`${T}-envio-prog-3`);
    expect(within(panel).queryByTestId(`${T}-programado-por-prog-3`)).not.toBeInTheDocument();
  });
});

describe("Frente 7 · una empresa nunca se mezcla con otra", () => {
  function comoSuperAdmin(opciones: OpcionesMock = {}) {
    sesion.actual = { usuario: { id: "s", email: "s@ejemplo.test", esSuperAdmin: true }, permisos: [], empresa: null };
    window.history.replaceState(null, "", "/reportes/consultas?empresa=e1");
    const servidor = instalarServidor(opciones);
    const vista = render(<Page />);
    return { ...servidor, ...vista };
  }
  /** El selector cambia la URL (como en Next) y la página se vuelve a leer. */
  async function elegirEmpresa(id: string, rerender: (ui: React.ReactElement) => void) {
    fireEvent.change(await screen.findByLabelText("Empresa"), { target: { value: id } });
    rerender(<Page />);
  }
  const conEmpresa = (peticiones: Peticion[], empresa: string) => peticiones.filter((p) => p.query.get("empresa") === empresa);

  it("al cambiar la empresa con el diálogo y un formulario a medio llenar, el diálogo se cierra y lo escrito se descarta; ningún POST sale con la empresa vieja", async () => {
    const { peticiones, rerender } = comoSuperAdmin();
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test");
    fireEvent.change(screen.getByTestId(`${T}-cuerpo`), { target: { value: "Texto a medias de la empresa A" } });
    await screen.findByTestId(`${T}-vista-asunto`, undefined, { timeout: 3000 });

    const antes = peticiones.length;
    await elegirEmpresa("e2", rerender);
    await waitFor(() => expect(screen.queryByTestId(T)).not.toBeInTheDocument());
    // Pasa el tiempo de la vista previa pendiente y de cualquier temporizador: nada sale con la empresa A.
    await new Promise((r) => setTimeout(r, 900));
    const despues = peticiones.slice(antes);
    expect(despues.filter((p) => p.metodo !== "GET" && p.query.get("empresa") === "e1")).toEqual([]);
    expect(despues.some((p) => p.metodo === "POST" && p.ruta === "/programaciones")).toBe(false);

    // La consola empezó de cero con la empresa nueva (las consultas guardadas se piden de B) y sin la consulta armada de A.
    expect(conEmpresa(despues, "e2").some((p) => p.ruta === "/saved")).toBe(true);
    expect(new URL(window.location.href).searchParams.get("q")).toBeNull();

    // Un diálogo nuevo en B arranca limpio, para B, y volver a A no reabre el viejo.
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    await waitFor(() => expect(screen.getByTestId(`${T}-para-empresa`)).toHaveTextContent("Para: Mobilize"));
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    expect(screen.getByTestId(`${T}-cuerpo`)).toHaveValue("");
    expect(fichas()).toEqual([]);
    await elegirEmpresa("e1", rerender);
    await waitFor(() => expect(screen.queryByTestId(T)).not.toBeInTheDocument());
  });

  it("si la empresa cambia mientras se guarda, el «Enviar ahora» que seguía no sale con la empresa vieja", async () => {
    const { peticiones, fetchMock, rerender } = comoSuperAdmin();
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test");

    // El guardado de A queda en vuelo.
    let soltar: () => void = () => {};
    const original = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation(async (entrada, init) => {
      const url = new URL(String(entrada), "http://127.0.0.1");
      if (init?.method === "POST" && url.pathname.endsWith("/programaciones")) {
        await new Promise<void>((r) => (soltar = r));
      }
      return original(entrada, init);
    });
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    fireEvent.click(screen.getByTestId(`${T}-enviar-si`));
    await waitFor(() => expect(typeof soltar).toBe("function"));

    await elegirEmpresa("e2", rerender);
    await waitFor(() => expect(screen.queryByTestId(T)).not.toBeInTheDocument());
    soltar();
    await new Promise((r) => setTimeout(r, 300));
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
  });

  it("la confirmación de «Enviar ahora» dice de qué empresa es el reporte, en el formulario y en la tarjeta", async () => {
    const { peticiones } = comoSuperAdmin({ programaciones: [PROGRAMADA] });
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    await screen.findByTestId(`${T}-envio-prog-1`);
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora-prog-1`));
    expect(screen.getByTestId(`${T}-confirmar-envio-prog-1`)).toHaveTextContent("Se enviará ahora el reporte de Renting Colombia a 3 destinatarios");
    fireEvent.keyDown(screen.getByTestId(`${T}-confirmar-envio-prog-1`), { key: "Escape" });
    fireEvent.click(await screen.findByTestId(`${T}-nuevo`));
    escribir("destinatarios", "a@ejemplo.test b@ejemplo.test");
    fireEvent.click(screen.getByTestId(`${T}-enviar-ahora`));
    expect(screen.getByTestId(`${T}-confirmar-envio`)).toHaveTextContent("Se enviará ahora el reporte de Renting Colombia a 2 destinatarios");
    expect(peticiones.some((p) => p.ruta.endsWith("/enviar-ahora"))).toBe(false);
  });

  it("la cabecera «Para: …» está a la vista (con relieve propio) apenas abre el diálogo", async () => {
    comoSuperAdmin();
    fireEvent.click(await screen.findByTestId("cmp-query-programar-mia-1"));
    const para = await screen.findByTestId(`${T}-para-empresa`);
    await waitFor(() => expect(para).toHaveTextContent("Para: Renting Colombia"));
    expect(para.className).toMatch(/font-bold/);
  });

  it("«Mis consultas» en «todas»: se piden sin ?empresa= y salen las propias del SuperAdmin y las del sistema; programar una pide elegir empresa", async () => {
    sesion.actual = { usuario: { id: "s", email: "s@ejemplo.test", esSuperAdmin: true }, permisos: [], empresa: null };
    window.history.replaceState(null, "", "/reportes/consultas");
    const { peticiones } = instalarServidor();
    render(<Page />);
    expect(await screen.findByTestId("cmp-query-guardada-mia-1")).toBeInTheDocument();
    expect(await screen.findByTestId(`cmp-query-guardada-${DE_FABRICA.id}`)).toBeInTheDocument();
    const pedidas = de(peticiones, "GET", "/saved");
    expect(pedidas.length).toBeGreaterThan(0);
    for (const p of pedidas) expect(p.query.has("empresa")).toBe(false);
    fireEvent.click(screen.getByTestId("cmp-query-programar-mia-1"));
    expect(await screen.findByTestId(`${T}-sin-empresa`)).toHaveTextContent("Elige una empresa para programar el envío");
    expect(peticiones.some((p) => p.ruta.startsWith("/programaciones"))).toBe(false);
  });

  it("«Mis consultas» con una empresa elegida: se piden con ?empresa= y salen las que devuelve el servidor", async () => {
    const { peticiones } = comoSuperAdmin();
    expect(await screen.findByTestId("cmp-query-guardada-mia-1")).toBeInTheDocument();
    const pedidas = de(peticiones, "GET", "/saved");
    expect(pedidas.length).toBeGreaterThan(0);
    for (const p of pedidas) expect(p.query.get("empresa")).toBe("e1");
  });
});
