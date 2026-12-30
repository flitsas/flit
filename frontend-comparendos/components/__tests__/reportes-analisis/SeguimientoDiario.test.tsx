import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import Page from "@/app/(app)/reportes/seguimiento/page";
import { aCampoFechaHora, diaDeVencimiento, diaYHora, pieConsultas, pieDescuentos, pieMovimientos } from "@/components/reportes/seguimiento/textos";
import type { Movimiento, Seguimiento } from "@/components/reportes/seguimiento/tipos";

// Épica #15278: la pestaña entera contra un servidor simulado. Las cuentas y el texto del mensaje se prueban en el backend.
interface Llamada {
  ruta: string;
  metodo: string;
  query: Record<string, unknown>;
  body: unknown;
}
let llamadas: Llamada[] = [];
let respuesta: Seguimiento | Error;
let empresas: { id: string; nombre: string }[];
let envios: unknown[] = [];
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: async (ruta: string, o?: { method?: string; query?: Record<string, unknown>; body?: unknown }) => {
    llamadas.push({ ruta, metodo: o?.method ?? "GET", query: o?.query ?? {}, body: o?.body });
    if (ruta === "/admin/empresas") return empresas;
    if (ruta === "/admin/reportes/seguimiento") {
      if (respuesta instanceof Error) throw respuesta;
      return respuesta;
    }
    if (ruta === "/admin/reportes/seguimiento/envios" && (o?.method ?? "GET") === "GET") return envios;
    if (ruta.endsWith("/enviar-ahora")) return { resultado: "Enviado a 1 destinatario" };
    if (o?.method === "DELETE") return undefined;
    if (ruta === "/admin/reportes/seguimiento/envios") return { ...(o!.body as object), id: "p1", diaMes: null, periodoTexto: "Desde el envío anterior", ultimaEjecucion: null, proximaEjecucion: null, ultimoResultado: null, programadoPor: null };
    throw new Error(`Ruta sin simular: ${ruta}`);
  },
}));
let esSuperAdmin = true;
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: { usuario: { id: "u", email: "u@x.test", esSuperAdmin }, permisos: [], empresa: null }, cargando: false, error: null }) }));
let params = new URLSearchParams();
const replace = vi.fn();
vi.mock("next/navigation", () => ({ useSearchParams: () => params, usePathname: () => "/reportes/seguimiento", useRouter: () => ({ replace, push: vi.fn() }) }));
const aviso = vi.fn();
vi.mock("@/components/Toast", () => ({ useToast: () => ({ show: aviso }) }));

const mov = (i: number): Movimiento => ({ id: `m${i}`, placa: `ABC${100 + i}`, numero: `N${i}`, organismo: "Bello", valor: 100_000, cuando: "2026-12-28T12:10:00Z", motivo: "Nuevo en las consultas" });
const base = (): Seguimiento => ({
  empresa: { id: "e1", nombre: "Leasing A" },
  periodo: { desde: "2026-12-28T13:00:00Z", hasta: "2026-12-29T15:00:00Z", hastaAhora: true, desdeElCorte: true },
  mensaje: "Buenos días.\n\n- Entraron: ninguno.",
  consultas: {
    corrieron: 4, sinFallas: 3, pendientes: 1, noCorrieron: 0, municipios: 8, conSimit: true, corrioHoy: true, hayProgramadas: true, proxima: null,
    fallas: [{ fuente: "Bello", esMunicipio: true, esSimit: false, desde: "2026-12-29T12:10:00Z", motivo: "no respondió", vigente: true }],
    enCurso: 0,
  },
  rondas: [{ cuando: "2026-12-29T12:10:00Z", fuente: "Municipios por NIT", estado: "ConFallas", manual: false, detalle: "Bello: no respondió.", tecnico: "SSL connection", cicloId: "c1" }],
  activosAlInicio: 22, activos: 20, entraron: [], salieron: [],
  descuentos: [{ id: "d1", placa: "ABC123", numero: "N9", organismo: "Montenegro", valor: 633_111, porcentaje: 50, vence: "2026-12-31" }],
  enRevision: 0,
});
const pedidos = () => llamadas.filter((l) => l.ruta === "/admin/reportes/seguimiento");
const conEmpresa = (extra = "") => (params = new URLSearchParams(`empresa=e1${extra}`));

beforeEach(() => {
  llamadas = [];
  envios = [];
  respuesta = base();
  empresas = [{ id: "e1", nombre: "Leasing A" }, { id: "e2", nombre: "Renting B" }];
  esSuperAdmin = true;
  params = new URLSearchParams();
  replace.mockReset();
  aviso.mockReset();
});
afterEach(cleanup);

describe("Seguimiento diario", () => {
  it("es solo del SuperAdmin: a los demás no les pide datos", () => {
    esSuperAdmin = false;
    conEmpresa();
    render(<Page />);
    expect(screen.getByText("No tienes acceso")).toBeTruthy();
    expect(llamadas).toEqual([]);
  });

  it("sin empresa no consulta; con una sola disponible, la elige", async () => {
    render(<Page />);
    expect(screen.getByText("Elige una empresa para ver su seguimiento.")).toBeTruthy();
    await screen.findByRole("option", { name: "Renting B" });
    expect(pedidos()).toEqual([]);
    expect(replace).not.toHaveBeenCalled();
    cleanup();

    empresas = [{ id: "e2", nombre: "Renting B" }];
    render(<Page />);
    await waitFor(() => expect(replace).toHaveBeenCalledWith("/reportes/seguimiento?empresa=e2", { scroll: false }));
  });

  it("muestra las cifras, la falla con su respuesta técnica y los vacíos", async () => {
    conEmpresa();
    render(<Page />);
    const cifras = within(await screen.findByTestId("seguimiento-cifras"));
    expect(cifras.getByText("3 de 4")).toBeTruthy();
    expect(cifras.getByText("Falla Bello")).toBeTruthy();
    expect(cifras.getByText("Antes había 22")).toBeTruthy();
    const consultas = within(screen.getByTestId("seguimiento-consultas"));
    expect(consultas.getAllByText("Con fallas").length).toBeGreaterThan(0);
    expect(consultas.getAllByText("SSL connection").length).toBeGreaterThan(0);
    expect(screen.getByText("No entró ningún comparendo en este periodo.")).toBeTruthy();
    expect(screen.getByText("No salió ningún comparendo en este periodo.")).toBeTruthy();
    expect(within(screen.getByTestId("seguimiento-descuentos")).getAllByText("Jueves 31 de diciembre").length).toBeGreaterThan(0);
  });

  it("con muchos comparendos la tabla se pagina y cada uno abre su detalle con regreso", async () => {
    respuesta = { ...base(), entraron: Array.from({ length: 70 }, (_, i) => mov(i)) };
    conEmpresa();
    render(<Page />);
    const tabla = within(await screen.findByTestId("seguimiento-entraron"));
    expect(tabla.getAllByRole("link").length).toBe(10);
    expect(tabla.getByText(/de 70/)).toBeTruthy();
    expect(tabla.getAllByRole("link")[0]!.getAttribute("href")).toBe("/comparendos/m0?volver=%2Freportes%2Fseguimiento%3Fempresa%3De1");
  });

  it("copia el mensaje tal cual y, si el navegador no deja, lo deja seleccionado", async () => {
    conEmpresa();
    const writeText = vi.fn().mockResolvedValueOnce(undefined).mockRejectedValueOnce(new Error("no"));
    vi.stubGlobal("navigator", { ...navigator, clipboard: { writeText } });
    render(<Page />);
    const boton = await screen.findByRole("button", { name: "Copiar mensaje" });
    fireEvent.click(boton);
    await waitFor(() => expect(aviso).toHaveBeenCalledWith("Mensaje copiado"));
    expect(writeText).toHaveBeenCalledWith("Buenos días.\n\n- Entraron: ninguno.");
    fireEvent.click(boton);
    await waitFor(() => expect(aviso).toHaveBeenCalledWith("Quedó seleccionado: cópialo con el teclado", "warning"));
    expect(window.getSelection()?.toString()).toContain("Entraron: ninguno");
    vi.unstubAllGlobals();
  });

  it("las fechas solo viajan si se cambian, con nombres propios y sin tocar el periodo de las otras pestañas", async () => {
    conEmpresa("&desde=2026-12-01&hasta=2026-12-15");
    render(<Page />);
    await screen.findByTestId("seguimiento-mensaje");
    expect(pedidos()[0]!.query).toEqual({ empresa: "e1", desde: null, hasta: null });
    const desde = screen.getByLabelText("Desde") as HTMLInputElement;
    expect(desde.value).toBe("2026-12-28T08:00");

    // Sin cambios vuelve a pedir lo mismo: la dirección no se llena con la fecha calculada.
    fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
    await waitFor(() => expect(pedidos().length).toBe(2));
    expect(replace).not.toHaveBeenCalled();

    fireEvent.change(await screen.findByLabelText("Desde"), { target: { value: "2026-12-24T08:00" } });
    fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
    expect(new URLSearchParams(replace.mock.calls[0]![0].split("?")[1]).toString()).toBe("empresa=e1&desde=2026-12-01&hasta=2026-12-15&corteDesde=2026-12-24T08%3A00");
  });

  it("con la pestaña abierta de un día para otro, «Hasta» sigue siendo hoy", async () => {
    vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-28T20:00:00Z") });
    try {
      conEmpresa();
      render(<Page />);
      await screen.findByTestId("seguimiento-mensaje");
      expect((screen.getByLabelText("Hasta") as HTMLInputElement).value).toBe("2026-12-28");
      vi.setSystemTime(new Date("2026-12-29T13:00:00Z"));
      await screen.findByRole("option", { name: "Renting B" });
      fireEvent.change(screen.getByLabelText("Empresa"), { target: { value: "e2" } });
      fireEvent.click(screen.getByRole("button", { name: "Consultar" }));
      expect(replace).toHaveBeenCalledWith("/reportes/seguimiento?empresa=e2", { scroll: false });
    } finally {
      vi.useRealTimers();
    }
  });

  it("sin descuentos, solo habla de «hoy» si el periodo llega hasta ahora", async () => {
    respuesta = { ...base(), descuentos: [] };
    conEmpresa();
    const { unmount } = render(<Page />);
    expect((await screen.findByTestId("seguimiento-descuentos")).textContent).toContain("Ningún descuento vence hoy ni en los próximos dos días hábiles.");
    expect(within(screen.getByTestId("seguimiento-cifras")).getByText("Ninguno por ahora")).toBeTruthy();
    unmount();

    respuesta = { ...base(), periodo: { ...base().periodo, hastaAhora: false }, descuentos: [] };
    conEmpresa("&corteHasta=2026-12-21");
    render(<Page />);
    expect((await screen.findByTestId("seguimiento-descuentos")).textContent).toContain("Ningún descuento vencía ese día ni en los dos días hábiles siguientes.");
    expect(within(screen.getByTestId("seguimiento-cifras")).getByText("Ninguno en esos días")).toBeTruthy();
  });

  it("de un periodo pasado, un descuento de ese día no «vence hoy»", async () => {
    vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-29T13:00:00Z") });
    try {
      respuesta = { ...base(), periodo: { ...base().periodo, hastaAhora: false }, descuentos: [{ ...base().descuentos[0]!, vence: "2026-12-21" }] };
      conEmpresa("&corteHasta=2026-12-21");
      render(<Page />);
      const cifras = within(await screen.findByTestId("seguimiento-cifras"));
      expect(cifras.getByText("El lunes 21")).toBeTruthy();
      expect(within(screen.getByTestId("seguimiento-descuentos")).queryByText("Hoy")).toBeNull();
      expect((screen.getByLabelText("Hasta") as HTMLInputElement).value).toBe("2026-12-21");
    } finally {
      vi.useRealTimers();
    }
  });

  it("«Enviar ahora» y borrar van a la ruta del seguimiento, no a la del informe gerencial", async () => {
    conEmpresa();
    envios = [{ id: "p9", periodicidad: "semanal", diaMes: null, diasSemana: [1], hora: "08:00", destinatarios: ["a@x.test"], cc: [], asunto: null, cuerpo: null, activa: true, periodoTexto: "Desde el envío anterior", ultimaEjecucion: null, proximaEjecucion: null, ultimoResultado: null, programadoPor: null }];
    render(<Page />);
    fireEvent.click(await screen.findByRole("button", { name: "Programar por correo" }));
    const dialogo = within(await screen.findByRole("dialog"));
    expect(dialogo.getByText(/Es interno de FLIT/)).toBeTruthy();
    expect(dialogo.getByTestId("cmp-informe-programar-para-empresa").textContent).toBe("Empresa: Leasing A");
    fireEvent.click(await dialogo.findByRole("button", { name: /^Enviar ahora/ }));
    expect(dialogo.getByText(/Se enviará ahora el seguimiento de Leasing A a 1 destinatario/)).toBeTruthy();
    fireEvent.click(dialogo.getByRole("button", { name: "Sí, enviar ahora" }));
    await dialogo.findByText("Listo: Enviado a 1 destinatario");
    fireEvent.click(await dialogo.findByRole("button", { name: /^Borrar/ }));
    fireEvent.click(dialogo.getByRole("button", { name: "Borrar programación" }));
    await dialogo.findByText("Programación borrada.");
    expect(llamadas.filter((l) => l.metodo !== "GET").map((l) => [l.metodo, l.ruta, l.query])).toEqual([
      ["POST", "/admin/reportes/seguimiento/envios/p9/enviar-ahora", { empresa: "e1" }],
      ["DELETE", "/admin/reportes/seguimiento/envios/p9", { empresa: "e1" }],
    ]);
  });

  it("si falla, lo dice y deja reintentar", async () => {
    respuesta = new Error("El servicio no respondió.");
    conEmpresa();
    render(<Page />);
    const reintentar = await screen.findByRole("button", { name: "Reintentar" });
    respuesta = base();
    fireEvent.click(reintentar);
    expect(await screen.findByTestId("seguimiento-mensaje")).toBeTruthy();
  });

  it("programar por correo: lunes a viernes a las 8:00, sin mensual ni cuerpo, en su propia ruta", async () => {
    conEmpresa();
    render(<Page />);
    fireEvent.click(await screen.findByRole("button", { name: "Programar por correo" }));
    const dialogo = within(await screen.findByRole("dialog"));
    await dialogo.findByText("Todavía no hay correos programados.");
    fireEvent.click(dialogo.getByRole("button", { name: /Nuevo envío/ }));
    expect(dialogo.queryByText("Mensual")).toBeNull();
    expect(dialogo.queryByLabelText("Mensaje")).toBeNull();
    const para = dialogo.getByLabelText(/^Para/);
    fireEvent.change(para, { target: { value: "operaciones@x.test" } });
    fireEvent.keyDown(para, { key: "Enter" });
    fireEvent.click(dialogo.getByRole("button", { name: "Guardar programación" }));
    await waitFor(() => expect(llamadas.find((l) => l.metodo === "POST")).toBeTruthy());
    const post = llamadas.find((l) => l.metodo === "POST")!;
    expect(post.ruta).toBe("/admin/reportes/seguimiento/envios");
    expect(post.query).toEqual({ empresa: "e1" });
    expect(post.body).toMatchObject({ periodicidad: "semanal", diasSemana: [1, 2, 3, 4, 5], hora: "08:00", destinatarios: ["operaciones@x.test"], cuerpo: null, activa: true });
  });

  it("el asunto: vacío sale el de siempre, los datos se ponen con botones y uno a medias no deja guardar", async () => {
    vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-29T13:00:00Z") });
    try {
      conEmpresa();
      render(<Page />);
      fireEvent.click(await screen.findByRole("button", { name: "Programar por correo" }));
      const dialogo = within(await screen.findByRole("dialog"));
      fireEvent.click(await dialogo.findByRole("button", { name: /Nuevo envío/ }));
      const para = dialogo.getByLabelText(/^Para/);
      fireEvent.change(para, { target: { value: "operaciones@x.test" } });
      fireEvent.keyDown(para, { key: "Enter" });
      const asunto = dialogo.getByLabelText(/^Asunto/) as HTMLInputElement;
      const llega = () => dialogo.getByTestId("cmp-informe-programar-asunto-ayuda").textContent;
      const guardar = () => dialogo.getByRole("button", { name: "Guardar programación" }) as HTMLButtonElement;
      expect(asunto.value).toBe("");
      expect(llega()).toBe("Si sale hoy, llega así: Seguimiento de Comparendos · Leasing A · 29 de diciembre de 2026");

      // El dato entra donde está el cursor.
      fireEvent.change(asunto, { target: { value: "Daily  del " } });
      asunto.setSelectionRange(6, 6);
      fireEvent.click(dialogo.getByRole("button", { name: "Agregar al asunto: Empresa" }));
      asunto.setSelectionRange(asunto.value.length, asunto.value.length);
      fireEvent.click(dialogo.getByRole("button", { name: "Agregar al asunto: Fecha del envío" }));
      expect(asunto.value).toBe("Daily {{empresa}} del {{fecha}}");
      expect(llega()).toBe("Si sale hoy, llega así: Daily Leasing A del 29 de diciembre de 2026");
      expect(guardar().disabled).toBe(false);

      fireEvent.change(asunto, { target: { value: "Daily {{empresa} del {{fecha}}" } });
      expect(dialogo.getByRole("alert").textContent).toContain("Hay un dato incompleto en el asunto");
      expect(guardar().disabled).toBe(true);
      expect((dialogo.getByRole("button", { name: "Enviar ahora" }) as HTMLButtonElement).disabled).toBe(true);

      fireEvent.click(dialogo.getByRole("button", { name: "Usar el de siempre" }));
      expect(asunto.value).toBe("");
      fireEvent.click(guardar());
      await waitFor(() => expect(llamadas.find((l) => l.metodo === "POST")).toBeTruthy());
      expect(llamadas.find((l) => l.metodo === "POST")!.body).toMatchObject({ asunto: null });
    } finally {
      vi.useRealTimers();
    }
  });
});

describe("Textos del seguimiento", () => {
  const consultas = (parcial: Partial<Seguimiento["consultas"]>) => pieConsultas({ ...base().consultas, fallas: [], ...parcial });
  const falla = (fuente: string, vigente: boolean) => ({ ...base().consultas.fallas[0]!, fuente, vigente });

  it("el pie de las consultas dice lo más importante", () => {
    expect(consultas({})).toBe("Todas respondieron");
    expect(consultas({ fallas: [falla("Bello", true), falla("Bello", true)] })).toBe("Falla Bello");
    expect(consultas({ fallas: [falla("Bello", true), falla("Itagüí", true)] })).toBe("Fallan Bello e Itagüí");
    expect(consultas({ fallas: [falla("Bello", true), falla("Cali", true)] })).toBe("Fallan Bello y Cali");
    expect(consultas({ fallas: [falla("a", true), falla("b", true), falla("c", true)] })).toBe("Fallan 3 fuentes");
    expect(consultas({ fallas: [falla("Bello", false)] })).toBe("Bello ya se recuperó");
    expect(consultas({ noCorrieron: 1 })).toBe("Una no corrió");
    expect(consultas({ corrieron: 0, pendientes: 1, enCurso: 1 })).toBe("Una sigue corriendo");
    expect(consultas({ enCurso: 2 })).toBe("2 siguen corriendo");
    expect(consultas({ corrieron: 1, conSimit: false, municipios: 0 })).toBe("Sin NIT ni placas para consultar");
    expect(consultas({ corrieron: 0, pendientes: 2 })).toBe("Todavía no corren");
    expect(consultas({ corrieron: 0, pendientes: 0 })).toBe("No hubo consultas");
  });

  it("fechas en hora de Colombia, sin correrse de día", () => {
    expect(aCampoFechaHora("2026-12-29T02:30:00Z")).toBe("2026-12-28T21:30");
    expect(diaYHora("2026-12-29T12:10:00Z").replace(/\s/g, " ")).toMatch(/^Martes 29, 7:10 a\. ?m\.$/);
    expect(diaDeVencimiento("2026-12-31", "2026-12-29")).toBe("Jueves 31 de diciembre");
    expect(diaDeVencimiento("2026-12-29", "2026-12-29")).toBe("Hoy");
  });

  it("suma de valores y vencimientos más cercanos", () => {
    expect(pieMovimientos([])).toBe("Sin novedades");
    expect(pieMovimientos([{ ...mov(1), valor: null }])).toBe("Sin valor registrado");
    expect(pieMovimientos([mov(1), mov(2)]).replace(/\s/g, " ")).toBe("Suman $ 200.000");
    const d = base().descuentos[0]!;
    expect(pieDescuentos([d, { ...d, vence: "2026-12-30" }], "2026-12-29", true)).toBe("Uno vence el miércoles 30");
    expect(pieDescuentos([d, d, { ...d, vence: "2027-01-04" }], "2026-12-29", true)).toBe("2 vencen el jueves 31");
    expect(pieDescuentos([d, d], "2026-12-29", true)).toBe("El jueves 31");
    expect(pieDescuentos([d, { ...d, vence: "2026-12-29" }], "2026-12-29", true)).toBe("Uno vence hoy");
  });
});
