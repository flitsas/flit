import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import ResumenPage from "@/app/(app)/reportes/page";
import { BotonInformePdf } from "@/components/reportes/resumen/BotonInformePdf";
import { periodoDelInforme } from "@/components/reportes/resumen/ProgramarInforme";
import { ApiError } from "@/lib/api";
import { P } from "@/lib/nav";
import type { InformeProgramado } from "@/lib/informesProgramados";
import { reiniciarNavegacion } from "../consultas-personalizadas/mockNavegacion";

// Frente 6: «Programar informe» en Reportes › Resumen. Se monta la página entera y la empresa se cambia con su selector y
// «Consultar». El servidor es simulado (el backend lo hace otra sesión): nada sale a la red.
interface Llamada {
  ruta: string;
  metodo: string;
  query: Record<string, unknown>;
  body: unknown;
}
let llamadas: Llamada[] = [];
let servidor: (l: Llamada) => unknown;
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: async (ruta: string, o?: { method?: string; query?: Record<string, unknown>; body?: unknown }) => {
    const l = { ruta, metodo: o?.method ?? "GET", query: o?.query ?? {}, body: o?.body };
    llamadas.push(l);
    return servidor(l);
  },
}));
let sesion: unknown = null;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion, cargando: false, error: null }) }));
vi.mock("next/navigation", async () => ({
  ...(await import("../consultas-personalizadas/mockNavegacion")),
  usePathname: () => "/reportes",
}));
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: vi.fn() }) }));
vi.mock("recharts", async (original) => ({ ...(await original<typeof import("recharts")>()), ResponsiveContainer: () => null }));

const capacidades = { derechosPeticion: true, consultaContraventor: false, cambioContraventor: false, ocr: false, reportes: true };
const admin = { usuario: { id: "u1", email: "a@x.test", esSuperAdmin: false }, permisos: [P.reportesVer, P.reportesProgramar], empresa: { id: "e1", nombre: "Gestora Uno", capacidades } };
const superAdmin = { usuario: { id: "s", email: "s@flit.test", esSuperAdmin: true }, permisos: [], empresa: null };
const EMPRESAS = [
  { id: "emp-a", nombre: "Renting A" },
  { id: "emp-b", nombre: "Leasing B" },
];

const BASE = "/reportes/informes-programados";
const programado = (parcial: Partial<InformeProgramado> = {}): InformeProgramado => ({
  id: "p1",
  periodicidad: "semanal",
  diaMes: null,
  diasSemana: [2, 5],
  hora: "07:00",
  destinatarios: ["gerencia@x.test"],
  cc: [],
  asunto: null,
  cuerpo: null,
  activa: true,
  periodoTexto: "Los últimos 30 días",
  ultimaEjecucion: null,
  proximaEjecucion: "2026-12-18T12:00:00Z",
  ultimoResultado: null,
  programadoPor: null,
  ...parcial,
});

let lista: InformeProgramado[] = [];
/** Lo que contesta el servidor simulado a lo de informes; una prueba lo reemplaza para fallar o demorarse. */
let informes: (l: Llamada) => unknown;
function informesPorDefecto(l: Llamada): unknown {
  if (l.ruta === BASE && l.metodo === "GET") return lista;
  if (l.ruta === BASE && l.metodo === "POST") {
    const b = l.body as Partial<InformeProgramado>;
    return programado({ ...b, id: b.id ?? "nuevo" });
  }
  if (l.metodo === "DELETE") return undefined;
  if (l.ruta.endsWith("/enviar-ahora")) return { resultado: "Enviado a 1 destinatario." };
  throw new Error(`ruta sin simular: ${l.metodo} ${l.ruta}`);
}

const colgada = () => new Promise(() => {});
beforeEach(() => {
  llamadas = [];
  lista = [];
  sesion = admin;
  informes = informesPorDefecto;
  servidor = (l) => {
    if (l.ruta.startsWith(BASE)) return informes(l);
    if (l.ruta === "/admin/empresas") return EMPRESAS;
    return colgada();
  };
  window.history.replaceState(null, "", "/reportes");
  reiniciarNavegacion();
});
afterEach(cleanup);

function montar(query = "") {
  window.history.replaceState(null, "", `/reportes${query}`);
  reiniciarNavegacion();
  render(<ResumenPage />);
}
const P_ = "cmp-informe-programar";
const t = (sufijo: string) => screen.getByTestId(`${P_}-${sufijo}`);
const q = (sufijo: string) => screen.queryByTestId(`${P_}-${sufijo}`);
const boton = (sufijo: string) => t(sufijo) as HTMLButtonElement;
const deInformes = () => llamadas.filter((l) => l.ruta.startsWith(BASE));
const escrituras = () => deInformes().filter((l) => l.metodo !== "GET");

async function abrir() {
  fireEvent.click(screen.getByTestId("informe-programar"));
  await waitFor(() => expect(boton("nuevo").disabled).toBe(false));
}
function agregarCorreo(correo: string, campo = "destinatarios") {
  const input = t(`${campo}-input`);
  fireEvent.change(input, { target: { value: correo } });
  fireEvent.keyDown(input, { key: "Enter" });
}
async function nuevoListo() {
  await abrir();
  fireEvent.click(t("nuevo"));
  agregarCorreo("samuel@x.test");
}
async function cambiarEmpresa(id: string) {
  // El selector de Resumen es el de los filtros: se elige y se pulsa «Consultar».
  await waitFor(() => expect(screen.getByRole("option", { name: "Leasing B", hidden: true })).toBeTruthy());
  fireEvent.change(screen.getByLabelText("Empresa"), { target: { value: id } });
  fireEvent.click(screen.getByRole("button", { name: "Consultar", hidden: true }));
}
function pendiente<T>() {
  let resolver!: (v: T) => void;
  const promesa = new Promise<T>((ok) => (resolver = ok));
  return { promesa, resolver };
}

describe("periodo del informe (regla 2 del contrato)", () => {
  it.each([
    ["semanal", [1], "Los últimos 7 días"],
    ["semanal", [5], "Los últimos 7 días"],
    ["semanal", [2, 5], "Los últimos 30 días"],
    ["semanal", [1, 2, 3, 4, 5, 6, 7], "Los últimos 30 días"],
    ["mensual", [], "Los últimos 30 días"],
    ["mensual", [3], "Los últimos 30 días"],
  ] as const)("%s %j → %s", (periodicidad, dias, esperado) => {
    expect(periodoDelInforme(periodicidad, [...dias])).toBe(esperado);
  });

  it("se actualiza en el formulario al marcar días y al pasar a mensual", async () => {
    montar();
    await nuevoListo();
    expect(t("periodo-texto").textContent).toBe("Los últimos 7 días");
    fireEvent.click(t("dia-4"));
    expect(t("periodo-texto").textContent).toBe("Los últimos 30 días");
    fireEvent.click(t("dia-4"));
    expect(t("periodo-texto").textContent).toBe("Los últimos 7 días");
    fireEvent.change(t("periodicidad"), { target: { value: "mensual" } });
    expect(t("periodo-texto").textContent).toBe("Los últimos 30 días");
  });
});

describe("quién ve el botón", () => {
  it.each([
    ["solo ver reportes", [P.reportesVer], false],
    ["solo programar", [P.reportesProgramar], false],
    ["ver y programar", [P.reportesVer, P.reportesProgramar], true],
  ])("%s", (_caso, permisos, visible) => {
    sesion = { ...admin, permisos };
    montar();
    expect(screen.queryByTestId("informe-programar") !== null).toBe(visible);
  });

  it("el botón pide «ver» por su cuenta, sin apoyarse en la guarda de la página", () => {
    sesion = { ...admin, permisos: [P.reportesProgramar] };
    render(<BotonInformePdf empresa={null} nit={null} desde="2026-12-01" hasta="2026-12-15" sinEmpresa={false} />);
    expect(screen.getByTestId("informe-pdf")).toBeTruthy();
    expect(screen.queryByTestId("informe-programar")).toBeNull();
  });

  it("va junto a «Informe gerencial (PDF)» y no llama a nada hasta abrirlo", () => {
    montar();
    expect(screen.getByTestId("informe-pdf").nextElementSibling).toBe(screen.getByTestId("informe-programar"));
    expect(deInformes()).toEqual([]);
  });

  it("superadmin sin empresa: aviso y ninguna llamada", () => {
    sesion = superAdmin;
    montar();
    fireEvent.click(screen.getByTestId("informe-programar"));
    expect(t("sin-empresa").textContent).toContain("Elige una empresa para programar el informe");
    expect(deInformes()).toEqual([]);
  });

  it("un rango inválido en la URL apaga el PDF pero no la programación", () => {
    montar("?desde=2026-12-10&hasta=2026-12-01");
    expect((screen.getByTestId("informe-pdf") as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByTestId("informe-programar") as HTMLButtonElement).disabled).toBe(false);
  });
});

describe("de qué empresa es", () => {
  it("superadmin con empresa: nombre en «Para» y ?empresa= en listar y guardar", async () => {
    sesion = superAdmin;
    montar("?empresa=emp-a");
    await nuevoListo();
    await waitFor(() => expect(t("para-empresa").textContent).toBe("Para: Renting A"));
    fireEvent.click(t("guardar"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    expect(deInformes().map((l) => l.query)).toEqual([{ empresa: "emp-a" }, { empresa: "emp-a" }]);
  });

  it("superadmin: si el listado de empresas falla, «Para» muestra el id", async () => {
    sesion = superAdmin;
    servidor = (l) => {
      if (l.ruta.startsWith(BASE)) return informes(l);
      if (l.ruta === "/admin/empresas") throw new ApiError(500, "falló");
      return colgada();
    };
    montar("?empresa=emp-a");
    await abrir();
    expect(t("para-empresa").textContent).toBe("Para: emp-a");
  });

  it("administrador de empresa: su nombre, y un ?empresa= ajeno en la URL no viaja", async () => {
    montar("?empresa=emp-b");
    await abrir();
    expect(t("para-empresa").textContent).toBe("Para: Gestora Uno");
    expect(deInformes().map((l) => l.query)).toEqual([{ empresa: null }]);
  });

  it("cambiar la empresa con el selector cierra el diálogo, descarta lo escrito y no lo reabre al volver", async () => {
    sesion = superAdmin;
    montar("?empresa=emp-a");
    await nuevoListo();
    fireEvent.change(t("asunto"), { target: { value: "Solo para A" } });
    await cambiarEmpresa("emp-b");
    await waitFor(() => expect(window.location.search).toContain("empresa=emp-b"));
    expect(screen.queryByTestId(P_)).toBeNull();

    await cambiarEmpresa("emp-a");
    await waitFor(() => expect(window.location.search).toContain("empresa=emp-a"));
    expect(screen.queryByTestId(P_)).toBeNull();

    await abrir();
    expect(q("formulario")).toBeNull();
    fireEvent.click(t("nuevo"));
    expect((t("asunto") as HTMLInputElement).value).toBe("");
    expect(escrituras()).toEqual([]);
  });

  it("aunque el botón no se remonte, otra empresa cierra el diálogo y volver no lo reabre", async () => {
    sesion = superAdmin;
    const de = (empresa: string) => <BotonInformePdf empresa={empresa} nit={null} desde="2026-12-01" hasta="2026-12-15" sinEmpresa={false} />;
    const { rerender } = render(de("emp-a"));
    await nuevoListo();
    rerender(de("emp-b"));
    expect(screen.queryByTestId(P_)).toBeNull();
    rerender(de("emp-a"));
    expect(screen.queryByTestId(P_)).toBeNull();
    expect(escrituras()).toEqual([]);
  });

  it("si la empresa cambia mientras se guarda, el correo NO sale", async () => {
    sesion = superAdmin;
    const guardado = pendiente<InformeProgramado>();
    informes = (l) => (l.ruta === BASE && l.metodo === "POST" ? guardado.promesa : informesPorDefecto(l));
    montar("?empresa=emp-a");
    await nuevoListo();
    fireEvent.click(t("enviar-ahora"));
    fireEvent.click(t("enviar-si"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    await cambiarEmpresa("emp-b");
    await waitFor(() => expect(screen.queryByTestId(P_)).toBeNull());
    await act(async () => guardado.resolver(programado({ id: "de-a" })));
    expect(escrituras().map((l) => l.ruta)).toEqual([BASE]);
  });
});

describe("guardar y enviar", () => {
  it("guarda lo escrito con la forma del contrato; asunto y mensaje vacíos van en null", async () => {
    montar();
    await nuevoListo();
    fireEvent.click(t("dia-4"));
    agregarCorreo("copia@x.test", "cc");
    fireEvent.change(t("hora"), { target: { value: "09:00" } });
    fireEvent.click(t("guardar"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    expect(escrituras()[0].body).toEqual({
      id: undefined,
      periodicidad: "semanal",
      diasSemana: [1, 4],
      diaMes: null,
      hora: "09:00",
      destinatarios: ["samuel@x.test"],
      cc: ["copia@x.test"],
      asunto: null,
      cuerpo: null,
      activa: true,
    });
    expect((await screen.findByTestId(`${P_}-aviso`)).dataset.tono).toBe("success");
    expect(q("formulario")).toBeNull();
    expect(t("lista")).toBeTruthy();
  });

  it("mensual manda el día del mes y ningún día de la semana", async () => {
    montar();
    await nuevoListo();
    fireEvent.change(t("periodicidad"), { target: { value: "mensual" } });
    fireEvent.change(t("dia-mes"), { target: { value: "15" } });
    fireEvent.click(t("guardar"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    expect(escrituras()[0].body).toMatchObject({ periodicidad: "mensual", diaMes: 15, diasSemana: [] });
  });

  it("sin destinatarios, sin días o con un correo inválido sin agregar no se puede guardar ni enviar", async () => {
    montar();
    await abrir();
    fireEvent.click(t("nuevo"));
    expect(boton("guardar").disabled).toBe(true);
    expect(boton("enviar-ahora").disabled).toBe(true);
    agregarCorreo("samuel@x.test");
    expect(boton("guardar").disabled).toBe(false);
    fireEvent.click(t("dia-1"));
    expect(t("sin-dias")).toBeTruthy();
    expect(boton("guardar").disabled).toBe(true);
    fireEvent.click(t("dia-1"));
    agregarCorreo("esto-no", "cc");
    expect(t("cc-correos-invalidos")).toBeTruthy();
    expect(boton("guardar").disabled).toBe(true);
    expect(boton("enviar-ahora").disabled).toBe(true);
  });

  it("si guardar falla, el formulario se conserva con el mensaje del servidor", async () => {
    informes = (l) => {
      if (l.metodo === "POST") throw new ApiError(400, "Revisa la hora.");
      return informesPorDefecto(l);
    };
    montar();
    await nuevoListo();
    fireEvent.click(t("guardar"));
    expect((await screen.findByTestId(`${P_}-error`)).textContent).toContain("Revisa la hora.");
    expect(t("chip").textContent).toContain("samuel@x.test");
  });

  it("«Enviar ahora» pide confirmación, dice qué queda guardado y luego guarda y envía en ese orden", async () => {
    montar();
    await nuevoListo();
    fireEvent.click(t("enviar-ahora"));
    expect(t("confirmar-envio").textContent).toContain("Se enviará ahora el informe de Gestora Uno a 1 destinatario");
    expect(t("confirmar-envio").textContent).toContain("La programación queda guardada: cada lunes a las 07:00.");
    expect(escrituras()).toEqual([]);
    fireEvent.click(t("enviar-si"));
    expect((await screen.findByTestId(`${P_}-aviso`)).textContent).toContain("Listo: Enviado a 1 destinatario.");
    expect(escrituras().map((l) => `${l.metodo} ${l.ruta}`)).toEqual([`POST ${BASE}`, `POST ${BASE}/nuevo/enviar-ahora`]);
  });

  it("Escape en la confirmación la cancela sin cerrar el diálogo ni enviar", async () => {
    montar();
    await nuevoListo();
    fireEvent.click(t("enviar-ahora"));
    fireEvent.keyDown(within(t("confirmar-envio")).getByRole("button", { name: "Cancelar" }), { key: "Escape" });
    expect(q("confirmar-envio")).toBeNull();
    expect(t("formulario")).toBeTruthy();
    expect(escrituras()).toEqual([]);
  });

  it("guardó pero no envió: lo dice, y reintentar usa el id guardado (no crea otra)", async () => {
    let intentos = 0;
    informes = (l) => {
      if (l.ruta.endsWith("/enviar-ahora") && ++intentos === 1) throw new ApiError(429, "Espera 2 minutos.", "ENVIO_RECIENTE");
      return informesPorDefecto(l);
    };
    montar();
    await nuevoListo();
    fireEvent.click(t("enviar-ahora"));
    fireEvent.click(t("enviar-si"));
    const error = await screen.findByTestId(`${P_}-error`);
    expect(error.textContent).toContain("La programación quedó guardada, pero el correo no salió. Espera 2 minutos.");
    expect(error.dataset.tono).toBe("aviso");
    await waitFor(() => expect(boton("enviar-ahora").disabled).toBe(false));
    fireEvent.click(t("enviar-ahora"));
    fireEvent.click(t("enviar-si"));
    await screen.findByTestId(`${P_}-aviso`);
    const guardados = escrituras().filter((l) => l.ruta === BASE);
    expect(guardados.map((l) => (l.body as { id?: string }).id)).toEqual([undefined, "nuevo"]);
  });

  it("si el informe no se pudo generar, se lee como aviso y no como éxito", async () => {
    lista = [programado()];
    informes = (l) => (l.ruta.endsWith("/enviar-ahora") ? { resultado: "No se pudo generar el informe gerencial." } : informesPorDefecto(l));
    montar();
    await abrir();
    fireEvent.click(t("enviar-ahora-p1"));
    fireEvent.click(t("enviar-si-p1"));
    expect((await screen.findByTestId(`${P_}-aviso`)).dataset.tono).toBe("warning");
  });
});

describe("programadas existentes", () => {
  it("muestra frecuencia, periodo del servidor y último resultado", async () => {
    lista = [programado({ periodoTexto: "Los últimos 30 días", ultimoResultado: "No se pudo generar el informe gerencial." })];
    montar();
    await abrir();
    const tarjeta = t("envio-p1").textContent;
    expect(tarjeta).toContain("Cada martes y viernes a las 07:00");
    expect(tarjeta).toContain("Los últimos 30 días");
    expect(tarjeta).toContain("No se pudo generar el informe gerencial.");
  });

  it("editar carga sus datos (incluida una hora con minutos) y guarda con su id", async () => {
    lista = [programado({ hora: "11:20:00", asunto: "Cartera", cc: ["jefe@x.test"] })];
    montar();
    await abrir();
    fireEvent.click(t("editar-p1"));
    expect((t("asunto") as HTMLInputElement).value).toBe("Cartera");
    expect((t("hora") as HTMLSelectElement).value).toBe("11:20");
    fireEvent.click(t("guardar"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    expect(escrituras()[0].body).toMatchObject({ id: "p1", hora: "11:20", diasSemana: [2, 5], asunto: "Cartera", cc: ["jefe@x.test"] });
  });

  it("pausar guarda la misma programación con activa en false", async () => {
    lista = [programado()];
    montar();
    await abrir();
    fireEvent.click(t("activo-p1"));
    await waitFor(() => expect(escrituras()).toHaveLength(1));
    expect(escrituras()[0].body).toMatchObject({ id: "p1", activa: false, destinatarios: ["gerencia@x.test"] });
    await waitFor(() => expect(t("envio-p1").textContent).toContain("En pausa"));
  });

  it("borrar pide confirmación; Escape no borra; confirmar sí", async () => {
    lista = [programado()];
    montar();
    await abrir();
    fireEvent.click(t("borrar-p1"));
    fireEvent.keyDown(t("borrar-si-p1"), { key: "Escape" });
    expect(q("confirmar-p1")).toBeNull();
    expect(escrituras()).toEqual([]);
    fireEvent.click(t("borrar-p1"));
    fireEvent.click(t("borrar-si-p1"));
    await waitFor(() => expect(q("envio-p1")).toBeNull());
    expect(escrituras().map((l) => `${l.metodo} ${l.ruta}`)).toEqual([`DELETE ${BASE}/p1`]);
  });

  it("«Enviar ahora» de una tarjeta no manda nada hasta confirmar", async () => {
    lista = [programado()];
    montar();
    await abrir();
    fireEvent.click(t("enviar-ahora-p1"));
    expect(escrituras()).toEqual([]);
    fireEvent.click(t("enviar-si-p1"));
    await waitFor(() => expect(escrituras().map((l) => l.ruta)).toEqual([`${BASE}/p1/enviar-ahora`]));
  });

  it("con 10 programadas no deja crear otra y dice por qué", async () => {
    lista = Array.from({ length: 10 }, (_, i) => programado({ id: `p${i}` }));
    montar();
    fireEvent.click(screen.getByTestId("informe-programar"));
    await screen.findByTestId(`${P_}-lista`);
    expect(boton("nuevo").disabled).toBe(true);
    expect(t("lleno").textContent).toContain("máximo");
  });

  it("con 9 sí deja", async () => {
    lista = Array.from({ length: 9 }, (_, i) => programado({ id: `p${i}` }));
    montar();
    await abrir();
    expect(q("lleno")).toBeNull();
  });

  it("si la lista no carga, lo dice, no ofrece crear y «Reintentar» la trae", async () => {
    let falla = true;
    informes = (l) => {
      if (l.metodo === "GET" && falla) throw new ApiError(500, "No hay conexión.");
      return informesPorDefecto(l);
    };
    montar();
    fireEvent.click(screen.getByTestId("informe-programar"));
    await screen.findByText("No se pudieron cargar los envíos");
    expect(boton("nuevo").disabled).toBe(true);
    falla = false;
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await screen.findByTestId(`${P_}-vacio`);
    expect(boton("nuevo").disabled).toBe(false);
  });
});
