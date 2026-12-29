import { useEffect } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { ContenidoDetalle } from "@/components/detalle/ContenidoDetalle";
import { ToastProvider } from "@/components/Toast";
import type { ContextoDetalle } from "@/components/detalle/extensiones";
import type { DetalleComparendo } from "@/lib/tipos";

// Rediseño S1: el detalle como página. Nada sale a la red: la API está simulada.
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
}));
const sesion = { current: { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.comparendo.observar"], empresa: null } as unknown };
vi.mock("@/components/ComparendosShell", () => ({ useSesion: () => ({ sesion: sesion.current, cargando: false, error: null }) }));
vi.mock("next/link", () => ({ default: ({ href, children, ...p }: { href: string; children: React.ReactNode }) => <a href={href} {...p}>{children}</a> }));

const pasoFalla = { codigo: "ReintentarEnvioDp", texto: "El DP no se pudo enviar: reintente el envío", seccion: "Dp", urgencia: "Urgente", dias: null, fecha: null };
const detalle = {
  siguientePaso: pasoFalla,
  id: "c1",
  numero: "11001000000012345",
  placa: "ABC123",
  estadoProceso: "SinProcesar",
  ultimoHito: "Ninguno",
  situacion: { estadoLegal: "EnTiempo", diasHabilesRestantes: 9, proximoAVencer: false, ventanaDescuento: "Descuento50", finDescuentoVigente: "2026-12-12", diasHabilesDescuento: 6 },
  plazos: { limiteGestion: null, limite50: null, limite25: null, caducidad: null, prescripcion: null },
  fuente: "Simit",
  fuentePrincipal: null,
  vehiculo: { placa: "ABC123", tipoVehiculo: "Automóvil", servicioVehiculo: "Particular" },
  compania: { nitConsultado: null, titular: null, tipoDocumentoInfractor: null, numeroDocumentoInfractor: null, nitMonitoreado: null, placaMonitoreada: null },
  infraccion: { codigo: "C29", descripcion: "Exceso de velocidad", direccion: null, fechaImposicion: "2026-11-01", horaImposicion: null, fechaNotificacion: null, esFotomulta: true },
  organismo: { id: "o1", codigo: "11001", nombre: "Secretaría de Movilidad", municipio: "Bogotá", departamento: null, tieneCorreo: true },
  secretariaTexto: null,
  valores: { valorCapital: 600000, valorAdicional: 0, valorTotal: 650000 },
  estadoFuente: null,
  enCobroCoactivo: true,
  evidencia: { archivoEvidenciaId: null, fotoEvidenciaUrl: null },
  activo: true,
  motivoInactivacion: null,
  detalleInactivacion: null,
  estadoCambioContraventor: "SinSolicitud",
  estadoConsultaContraventor: "Error",
  errorConsultaContraventor: "respuesta cruda",
  pagado: false,
  contraventor: null,
  historialContraventor: [],
  documentos: [],
  solicitudesCambio: [],
  dp: null,
  pago: null,
  fuentes: [],
} as unknown as DetalleComparendo;

// Las extensiones cuentan cuántas veces se montan: así se ve que se montan al acercarse y no al cargar.
const montajes = { dp: 0, pago: 0 };
function ExtDp({ ctx }: { ctx: ContextoDetalle }) {
  useEffect(() => {
    montajes.dp++;
  }, []);
  return (
    <p>
      extension DP
      <button type="button" onClick={ctx.recargar}>
        recargar desde DP
      </button>
    </p>
  );
}
function ExtPago() {
  useEffect(() => {
    montajes.pago++;
  }, []);
  return <p>extension Pago</p>;
}
const extensiones = { acciones: () => <button type="button">Enviar aviso</button>, dp: (ctx: ContextoDetalle) => <ExtDp ctx={ctx} />, pago: () => <ExtPago /> };

// IntersectionObserver simulado: la prueba decide qué secciones «se acercan».
const observadores: { cb: IntersectionObserverCallback; els: Element[]; opciones?: IntersectionObserverInit }[] = [];
class IOFalso {
  els: Element[] = [];
  constructor(
    public cb: IntersectionObserverCallback,
    public opciones?: IntersectionObserverInit,
  ) {
    observadores.push(this);
  }
  observe(el: Element) {
    this.els.push(el);
  }
  disconnect() {}
  unobserve() {}
  takeRecords() {
    return [];
  }
}
function acercar(el: Element) {
  act(() => {
    for (const o of observadores) if (o.els.includes(el)) o.cb([{ target: el, isIntersecting: true } as IntersectionObserverEntry], o as unknown as IntersectionObserver);
  });
}

function montar(props: Partial<Parameters<typeof ContenidoDetalle>[0]> = {}) {
  // Como en la app: la página se desplaza dentro del contenedor del shell, no en la ventana.
  return render(
    <ToastProvider>
      <div data-shell-scroll data-testid="shell-scroll">
        <ContenidoDetalle id="c1" extensiones={extensiones} {...props} />
      </div>
    </ToastProvider>,
  );
}
function avisar(el: Element, visible: boolean) {
  act(() => {
    for (const o of observadores) if (o.els.includes(el)) o.cb([{ target: el, isIntersecting: visible } as IntersectionObserverEntry], o as unknown as IntersectionObserver);
  });
}

beforeEach(() => {
  sesion.current = { usuario: { id: "u1", esSuperAdmin: false }, permisos: ["comparendos.comparendo.observar"], empresa: null };
  apiFetch.mockImplementation((ruta: string) => {
    if (ruta === "/comparendos/c1") return Promise.resolve(detalle);
    if (ruta.endsWith("/timeline")) return Promise.resolve([]);
    if (ruta.endsWith("/cambios")) return Promise.resolve([]);
    return Promise.reject(new Error(`ruta inesperada ${ruta}`));
  });
  Element.prototype.scrollIntoView = vi.fn();
  observadores.length = 0;
  montajes.dp = 0;
  montajes.pago = 0;
  vi.stubGlobal("IntersectionObserver", IOFalso);
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  vi.unstubAllGlobals();
});

describe("detalle del comparendo como página (rediseño S1)", () => {
  it("una sola columna: cabecera → qué conviene hacer → barra → resumen → línea de tiempo → contraventor → DP → pago → datos", async () => {
    montar();
    const cabecera = await screen.findByTestId("detalle-cabecera");
    const orden = ["detalle-cabecera", "detalle-siguiente-paso", "detalle-barra", "detalle-tarjetas", "detalle-timeline", "detalle-contraventor", "detalle-dp", "detalle-pago", "detalle-pestanas"].map((t) =>
      screen.getByTestId(t),
    );
    for (let i = 1; i < orden.length; i++) expect(orden[i - 1].compareDocumentPosition(orden[i]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(cabecera).toHaveTextContent("11001000000012345");
    expect(cabecera).toHaveTextContent("C29 — Exceso de velocidad");
    expect(cabecera).toHaveTextContent("Cobro coactivo");
    expect(cabecera).toHaveTextContent("6 días hábiles");
    expect(screen.getByTestId("detalle-acciones")).toHaveTextContent("Enviar aviso");
    // Siempre abiertas: los datos de cada sección se ven sin hacer clic, y ninguna se pliega.
    expect(within(screen.getByTestId("detalle-pago")).getByText("Sin pago registrado.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { expanded: false, name: "Pago" })).toBeNull();
  });

  it("las acciones de DP y Pago no se montan al cargar: se montan al acercarse su sección", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(montajes).toEqual({ dp: 0, pago: 0 });
    const dp = screen.getByTestId("detalle-dp").querySelector("[data-acciones-montadas]")!;
    expect(dp).toHaveAttribute("data-acciones-montadas", "no");
    acercar(dp);
    expect(await screen.findByText("extension DP")).toBeInTheDocument();
    expect(montajes).toEqual({ dp: 1, pago: 0 });
  });

  it("?seccion=dp monta ya las acciones de DP, ubica la sección y deja el foco en su título", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    montar({ seccionInicial: "dp" });
    expect(await screen.findByText("extension DP")).toBeInTheDocument();
    expect(montajes.pago).toBe(0);
    // El foco se fija cuando termina de cargar el detalle (setTimeout 0 tras `cargado`): se espera con waitFor, que avanza
    // los temporizadores falsos, y no un instante fijo, que dependía de qué tan cargada estuviera la máquina.
    try {
      await waitFor(() => expect(document.activeElement?.id).toBe("detalle-dp-titulo"));
    } finally {
      vi.useRealTimers();
    }
  });

  it("la barra lleva a la sección y la marca como la que se está viendo", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const barra = screen.getByTestId("detalle-barra");
    fireEvent.click(within(barra).getByRole("button", { name: /Pago/ }));
    expect(within(barra).getByRole("button", { name: /Pago/ })).toHaveAttribute("aria-current", "location");
    expect(await screen.findByText("extension Pago")).toBeInTheDocument();
  });

  it("la línea de tiempo muestra las 8 más recientes y «Ver los N» trae el resto", async () => {
    const eventos = Array.from({ length: 11 }, (_, i) => ({ id: `e${i}`, tipo: "observacion", ocurridoEn: `2026-11-${String(11 - i).padStart(2, "0")}T10:00:00Z`, actorTipo: "Usuario", actorNombre: "ana", descripcion: `evento ${i}`, relacionadoTipo: null, relacionadoId: null }));
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos/c1") return Promise.resolve(detalle);
      if (ruta.endsWith("/timeline")) return Promise.resolve(eventos);
      return Promise.resolve([]);
    });
    montar();
    await screen.findByText("evento 7");
    expect(screen.queryByText("evento 8")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Ver todo (11 eventos)" }));
    expect(screen.getByText("evento 10")).toBeInTheDocument();
  });

  it("dos saltos seguidos terminan en el último: el primero no la devuelve", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    montar();
    await screen.findByTestId("detalle-cabecera");
    const barra = screen.getByTestId("detalle-barra");
    const scroll = Element.prototype.scrollIntoView as unknown as ReturnType<typeof vi.fn>;
    scroll.mockClear();
    fireEvent.click(within(barra).getByRole("button", { name: /DP/ }));
    fireEvent.click(within(barra).getByRole("button", { name: /Pago/ }));
    await act(async () => vi.advanceTimersByTime(2000));
    const destinos = scroll.mock.contexts.map((el) => (el as Element).id);
    expect(destinos).toContain("detalle-pago");
    expect(destinos).not.toContain("detalle-dp");
    vi.useRealTimers();
  });

  it("control: sin gesto, una sección corrida sí se re-ubica", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    montar();
    await screen.findByTestId("detalle-cabecera");
    const dp = screen.getByTestId("detalle-dp");
    dp.getBoundingClientRect = () => ({ top: 500 }) as DOMRect;
    const scroll = Element.prototype.scrollIntoView as unknown as ReturnType<typeof vi.fn>;
    fireEvent.click(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /DP/ }));
    await act(async () => vi.advanceTimersByTime(10));
    scroll.mockClear();
    await act(async () => vi.advanceTimersByTime(2000));
    expect(scroll.mock.contexts.map((el) => (el as Element).id)).toContain("detalle-dp");
    vi.useRealTimers();
  });

  it("con «reducir movimiento» el salto es directo, sin scroll suave", async () => {
    vi.stubGlobal("matchMedia", (q: string) => ({ matches: q.includes("reduce"), media: q, addEventListener() {}, removeEventListener() {} }));
    vi.useFakeTimers({ shouldAdvanceTime: true });
    montar();
    await screen.findByTestId("detalle-cabecera");
    const scroll = Element.prototype.scrollIntoView as unknown as ReturnType<typeof vi.fn>;
    scroll.mockClear();
    fireEvent.click(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /Pago/ }));
    await act(async () => vi.advanceTimersByTime(10));
    expect(scroll).toHaveBeenCalledWith({ behavior: "auto", block: "start" });
    expect(scroll).not.toHaveBeenCalledWith(expect.objectContaining({ behavior: "smooth" }));
    vi.useRealTimers();
  });

  it("los observadores miden dentro del contenedor de scroll del shell, no en la ventana", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const shell = screen.getByTestId("shell-scroll");
    await waitFor(() => expect(observadores.length).toBeGreaterThan(0));
    for (const o of observadores) expect(o.opciones?.root).toBe(shell);
  });

  it("sin IntersectionObserver las acciones se montan de una (no se esconden)", async () => {
    vi.stubGlobal("IntersectionObserver", undefined);
    montar();
    expect(await screen.findByText("extension DP")).toBeInTheDocument();
    expect(await screen.findByText("extension Pago")).toBeInTheDocument();
  });

  it("la barra mantiene la sección pulsada durante el salto y vuelve a seguir el scroll tras un gesto", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const barra = screen.getByTestId("detalle-barra");
    const boton = (n: RegExp) => within(barra).getByRole("button", { name: n });
    fireEvent.click(boton(/Pago/));
    // Durante el scroll suave cruza el DP: la barra no lo subraya.
    avisar(screen.getByTestId("detalle-dp"), true);
    expect(boton(/Pago/)).toHaveAttribute("aria-current", "location");
    // Un gesto de la gestora devuelve el control al scroll.
    fireEvent.wheel(window);
    avisar(screen.getByTestId("detalle-dp"), true);
    expect(boton(/DP/)).toHaveAttribute("aria-current", "location");
  });

  it("una rueda vertical sobre la barra mueve la página y libera la sección pulsada", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const barra = screen.getByTestId("detalle-barra");
    const boton = (n: RegExp) => within(barra).getByRole("button", { name: n });
    fireEvent.click(boton(/Pago/));
    fireEvent.wheel(barra, { deltaX: 120, deltaY: 0 }); // deslizar la barra: no libera
    avisar(screen.getByTestId("detalle-dp"), true);
    expect(boton(/Pago/)).toHaveAttribute("aria-current", "location");
    fireEvent.wheel(barra, { deltaY: 300 }); // rueda vertical sobre la barra: libera
    avisar(screen.getByTestId("detalle-dp"), true);
    expect(boton(/DP/)).toHaveAttribute("aria-current", "location");
  });

  it("una página que cabe entera no tiene «fondo»: no marca la última", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const shell = screen.getByTestId("shell-scroll");
    Object.defineProperties(shell, { scrollTop: { value: 0, configurable: true }, clientHeight: { value: 900, configurable: true }, scrollHeight: { value: 900, configurable: true } });
    act(() => {
      shell.dispatchEvent(new Event("scroll"));
    });
    expect(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /Datos/ })).not.toHaveAttribute("aria-current");
  });

  it("sin IntersectionObserver la barra sigue respondiendo al scroll (marca la última al fondo)", async () => {
    vi.stubGlobal("IntersectionObserver", undefined);
    montar();
    await screen.findByTestId("detalle-cabecera");
    const shell = screen.getByTestId("shell-scroll");
    Object.defineProperties(shell, { scrollTop: { value: 900, configurable: true }, clientHeight: { value: 600, configurable: true }, scrollHeight: { value: 1500, configurable: true } });
    // Se repite el gesto: con el equipo cargado, el primero puede llegar antes de que la barra empiece a escuchar.
    await waitFor(() => {
      act(() => {
        shell.dispatchEvent(new Event("scroll"));
      });
      expect(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /Datos/ })).toHaveAttribute("aria-current", "location");
    });
  });

  it("al llegar al fondo marca la última sección aunque no alcance a subir", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    const shell = screen.getByTestId("shell-scroll");
    Object.defineProperties(shell, { scrollTop: { value: 900, configurable: true }, clientHeight: { value: 600, configurable: true }, scrollHeight: { value: 1500, configurable: true } });
    act(() => {
      shell.dispatchEvent(new Event("scroll"));
    });
    await waitFor(() => expect(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /Datos/ })).toHaveAttribute("aria-current", "location"));
  });

  it("si la gestora mueve la rueda, no se re-ubica después", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    montar();
    await screen.findByTestId("detalle-cabecera");
    // La sección quedó corrida 500 px: sin gesto, se re-ubicaría a los 700 ms.
    const dp = screen.getByTestId("detalle-dp");
    dp.getBoundingClientRect = () => ({ top: 500 }) as DOMRect;
    const scroll = Element.prototype.scrollIntoView as unknown as ReturnType<typeof vi.fn>;
    fireEvent.click(within(screen.getByTestId("detalle-barra")).getByRole("button", { name: /DP/ }));
    await act(async () => vi.advanceTimersByTime(10));
    scroll.mockClear();
    fireEvent.wheel(window);
    await act(async () => vi.advanceTimersByTime(2000));
    expect(scroll).not.toHaveBeenCalled();
    vi.useRealTimers();
  });

  it("recargar el detalle no vuelve a montar las acciones (no repite llamadas)", async () => {
    montar({ seccionInicial: "dp" });
    await screen.findByText("extension DP");
    fireEvent.click(screen.getByRole("button", { name: "recargar desde DP" }));
    await waitFor(() => expect(apiFetch.mock.calls.filter(([r]) => r === "/comparendos/c1").length).toBe(2));
    expect(montajes.dp).toBe(1);
  });

  it("los historiales largos muestran los primeros y «Ver los N»", async () => {
    detalle.historialContraventor = Array.from({ length: 4 }, (_, i) => ({ id: `h${i}`, origen: "Manual", motivo: null, datosAnteriores: null, datosNuevos: JSON.stringify({ nombres: `Conductor ${i}` }), actorNombre: null, registradoEn: "2026-11-01T10:00:00Z" }));
    try {
      montar();
      await screen.findByText(/Conductor 1/);
      expect(screen.queryByText(/Conductor 2/)).toBeNull();
      fireEvent.click(screen.getByRole("button", { name: "Ver los 4 cambios de conductor" }));
      expect(screen.getByText(/Conductor 3/)).toBeInTheDocument();
    } finally {
      detalle.historialContraventor = [];
    }
  });

  it("los estados largos van como texto que parte línea, no como pill", async () => {
    detalle.contraventor = { nombres: "Ana", tipoDocumento: "CC", numeroDocumento: "", documentoPendiente: true, correo: null, telefono: null, direccion: null, ciudad: null, sucursal: null, tipoContrato: null, origen: "Api" } as unknown as DetalleComparendo["contraventor"];
    try {
    montar();
    const texto = await screen.findByText("Pendiente: la consulta automática no lo trae");
    expect(texto.closest("[data-estado-texto]")).not.toBeNull();
    expect(texto.closest(".kit-etiqueta")).toBeNull();
    } finally {
      detalle.contraventor = null;
    }
  });

  it("el SuperAdmin solo lee: sin acciones ni extensiones, pero ve lo técnico", async () => {
    sesion.current = { usuario: { id: "u0", esSuperAdmin: true }, permisos: [], empresa: null };
    montar({ seccionInicial: "dp" });
    await screen.findByTestId("detalle-cabecera");
    expect(screen.queryByTestId("detalle-acciones")).toBeNull();
    expect(screen.queryByText("extension DP")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Contraventor" }));
    expect(screen.getByText("Qué respondió la consulta (solo FLIT)")).toBeInTheDocument();
  });

  it("la gestora no ve la respuesta técnica de la consulta", async () => {
    montar({ seccionInicial: "contraventor" });
    await screen.findByTestId("detalle-cabecera");
    expect(screen.queryByText("Qué respondió la consulta (solo FLIT)")).toBeNull();
  });

  it("Frente 2: un DP favorable por confirmar se ve amarillo, con origen, verificación de pago y cuándo se confirma", async () => {
    const dp = {
      id: "dp1", radicado: "DA-261104114736-112", tipologia: null, estado: "Respondido", fechaRadicacion: "2026-11-04", fechaLimiteRespuestaOt: null,
      correosDestino: [], documentoArchivoId: "a1", comunicacionId: null, verificacionPagoAl: "2026-12-11T12:00:00Z",
      confirmacion: { frecuencia: "Días hábiles a las 07:00, 13:00", consultas: 2, necesarias: 3 },
      respuesta: { sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion", respuestaRadicadoOt: null, respuestaFecha: "2026-11-07", respuestaArchivoId: null, respuestaRegistradaEn: null },
    };
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos/c1") return Promise.resolve({ ...detalle, dp });
      if (ruta.endsWith("/timeline") || ruta.endsWith("/cambios")) return Promise.resolve([]);
      return Promise.reject(new Error(`ruta inesperada ${ruta}`));
    });
    montar();
    await screen.findByTestId("detalle-cabecera");
    // La tarjeta del Resumen: un solo distintivo «Favorable por confirmar», no «Respondido · Favorable».
    expect(screen.queryByText("Respondido")).toBeNull();
    const seccion = screen.getByTestId("detalle-dp");
    expect(within(seccion).getByText("Por confirmar")).toBeInTheDocument();
    expect(within(seccion).getByText(/^El comparendo dejó de aparecer en la fuente el 07 de nov\.? de 2026$/)).toBeInTheDocument();
    expect(within(seccion).getByText(/^Sin pago registrado · información al 11 de dic\.? de 2026$/)).toBeInTheDocument();
    expect(within(seccion).getByText("Cuando lo hayamos revisado 3 veces, siga sin aparecer y no tenga pago")).toBeInTheDocument();
    expect(within(seccion).getByText(/no cuenta como ahorro/)).toBeInTheDocument();
    expect(within(seccion).getByRole("heading", { name: "Frecuencia de esta compañía" })).toBeInTheDocument();
    expect(within(seccion).getByText("Días hábiles a las 07:00, 13:00")).toBeInTheDocument();
    expect(within(seccion).getByText("2 de 3 consultas")).toBeInTheDocument();
    expect(within(seccion).getByText("Cuando hayamos revisado 3 veces y el comparendo siga sin aparecer, confirmaremos el resultado automáticamente.")).toBeInTheDocument();
    expect(screen.getAllByText("Favorable por confirmar").length).toBeGreaterThanOrEqual(2);
  });

  it("HU #15206: si el comparendo sigue apareciendo, el contador lo dice y no promete confirmar", async () => {
    const dp = {
      id: "dp1", radicado: "DA-1", tipologia: null, estado: "Respondido", fechaRadicacion: "2026-11-04", fechaLimiteRespuestaOt: null,
      correosDestino: [], documentoArchivoId: "a1", comunicacionId: null, verificacionPagoAl: null,
      confirmacion: { frecuencia: "Todos los días a las 07:48", consultas: 0, necesarias: 3, sigueApareciendo: true },
      respuesta: { sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion", respuestaRadicadoOt: null, respuestaFecha: "2026-11-07", respuestaArchivoId: null, respuestaRegistradaEn: null },
    };
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos/c1") return Promise.resolve({ ...detalle, dp });
      if (ruta.endsWith("/timeline") || ruta.endsWith("/cambios")) return Promise.resolve([]);
      return Promise.reject(new Error(`ruta inesperada ${ruta}`));
    });
    montar();
    await screen.findByTestId("detalle-cabecera");
    const seccion = screen.getByTestId("detalle-dp");
    expect(within(seccion).getByText("0 de 3 consultas")).toBeInTheDocument();
    expect(within(seccion).getByText("El comparendo sigue apareciendo en la fuente: estas consultas no cuentan para confirmarlo.")).toBeInTheDocument();
    expect(within(seccion).queryByText(/confirmaremos el resultado automáticamente/)).toBeNull();
  });

  it("HU #15206: detenida gana sobre sigueApareciendo", async () => {
    const dp = {
      id: "dp1", radicado: "DA-1", tipologia: null, estado: "Respondido", fechaRadicacion: "2026-11-04", fechaLimiteRespuestaOt: null,
      correosDestino: [], documentoArchivoId: "a1", comunicacionId: null, verificacionPagoAl: null,
      confirmacion: { frecuencia: "Todos los días a las 07:48", consultas: 0, necesarias: 3, detenida: true, sigueApareciendo: true },
      respuesta: { sentido: "FavorablePorConfirmar", origen: "AutomaticaDesaparicion", respuestaRadicadoOt: null, respuestaFecha: "2026-11-07", respuestaArchivoId: null, respuestaRegistradaEn: null },
    };
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos/c1") return Promise.resolve({ ...detalle, dp });
      if (ruta.endsWith("/timeline") || ruta.endsWith("/cambios")) return Promise.resolve([]);
      return Promise.reject(new Error(`ruta inesperada ${ruta}`));
    });
    montar();
    await screen.findByTestId("detalle-cabecera");
    const seccion = screen.getByTestId("detalle-dp");
    expect(within(seccion).getByText("Este comparendo tiene un pago en proceso o está en cobro coactivo, así que no lo confirmaremos automáticamente.")).toBeInTheDocument();
    expect(within(seccion).queryByText(/sigue apareciendo en la fuente/)).toBeNull();
  });

  it("la tarjeta de DP abre su sección", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(screen.queryByText("extension DP")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Ir al derecho de petición" }));
    expect(await screen.findByText("extension DP")).toBeInTheDocument();
  });

  it("el historial de cambios se pide solo al abrir su pestaña", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(apiFetch.mock.calls.some(([r]) => String(r).endsWith("/cambios"))).toBe(false);
    fireEvent.click(screen.getByRole("tab", { name: /Historial de cambios/ }));
    await waitFor(() => expect(apiFetch.mock.calls.some(([r]) => String(r).endsWith("/cambios"))).toBe(true));
  });
});

describe("Frente 7: etapa en SIMIT y resoluciones en el detalle", () => {
  const conEtapa = {
    ...detalle,
    etapaSimit: "Multa",
    listaSimit: "Multas",
    numeroResolucion: "R-2026-77",
    resoluciones: [
      { numero: "R-2026-77", fecha: "2026-11-24", estado: "Notificada", origen: "simit" },
      { numero: "R-2026-90", fecha: null, estado: null, origen: "resoluciones" },
    ],
  };

  it("la cabecera dice la etapa y el número de resolución; la sección lista las resoluciones sin nombrar proveedores", async () => {
    apiFetch.mockImplementation((ruta: string) => (ruta === "/comparendos/c1" ? Promise.resolve(conEtapa) : ruta.endsWith("/timeline") || ruta.endsWith("/cambios") ? Promise.resolve([]) : Promise.reject(new Error(ruta))));
    montar();
    const etapa = await screen.findByTestId("detalle-etapa-simit");
    expect(etapa).toHaveTextContent("Multa");
    expect(etapa).toHaveTextContent("Resolución R-2026-77");
    const seccion = screen.getByTestId("detalle-resoluciones");
    expect(seccion).toHaveTextContent("R-2026-90");
    expect(seccion).toHaveTextContent("Con el comparendo");
    expect(seccion).toHaveTextContent("Consulta de resoluciones");
    expect(document.body.textContent).not.toMatch(/Verifik|SmartCloud|\bAPI\b/);
    // Va después de la línea de tiempo y antes del contraventor, y la barra la ofrece.
    expect(screen.getByTestId("detalle-timeline").compareDocumentPosition(seccion) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(seccion.compareDocumentPosition(screen.getByTestId("detalle-contraventor")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(within(screen.getByTestId("detalle-barra")).getAllByText(/Resoluciones|Resol\./).length).toBeGreaterThan(0);
  });

  it("sin etapa ni resoluciones (municipal, OCR) no aparece nada de eso", async () => {
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(screen.queryByTestId("detalle-etapa-simit")).toBeNull();
    expect(screen.queryByTestId("detalle-resoluciones")).toBeNull();
  });
});

describe("Frente 7: la cabecera del detalle ya no tiene semáforo", () => {
  const con = (situacion: object, plazos: object = {}) => {
    apiFetch.mockImplementation((ruta: string) =>
      ruta === "/comparendos/c1" ? Promise.resolve({ ...detalle, situacion: { ...detalle.situacion, ...situacion }, plazos: { ...detalle.plazos, ...plazos } }) : ruta.endsWith("/timeline") || ruta.endsWith("/cambios") ? Promise.resolve([]) : Promise.reject(new Error(ruta)),
    );
  };

  it("en tiempo, próximo a vencer o vencido no dice «días hábiles», «Vence hoy» ni «Vencido»; sí el descuento y su fecha fin", async () => {
    for (const [estado, dias] of [["EnTiempo", 9], ["EnTiempo", 0], ["Vencido", null]] as const) {
      con({ estadoLegal: estado, diasHabilesRestantes: dias, proximoAVencer: dias === 0 });
      const { unmount } = montar();
      const cabecera = await screen.findByTestId("detalle-cabecera");
      expect(cabecera).not.toHaveTextContent(/Vence hoy|Vencido|\d+ días? hábiles? restantes?/);
      expect(cabecera).not.toHaveTextContent(/^.*En tiempo/);
      expect(cabecera).toHaveTextContent("Descuento 50%");
      expect(cabecera).toHaveTextContent("hasta 12 de dic de 2026");
      unmount();
    }
  });

  it("caducado o prescrito muestra «Caducado el …» / «Prescrito el …» con su fecha", async () => {
    con({ estadoLegal: "Caducado", ventanaDescuento: "SinDescuento", finDescuentoVigente: null }, { caducidad: "2026-11-03" });
    const { unmount } = montar();
    expect(await screen.findByTestId("detalle-cabecera")).toHaveTextContent("Caducado el 03 de nov de 2026");
    unmount();
    con({ estadoLegal: "Prescrito", ventanaDescuento: "SinDescuento", finDescuentoVigente: null }, { prescripcion: "2029-11-03" });
    montar();
    expect(await screen.findByTestId("detalle-cabecera")).toHaveTextContent("Prescrito el 03 de nov de 2029");
  });
});

// Frente 4: «Qué conviene hacer» y la línea de tiempo con resultado y repeticiones agrupadas.
describe("Frente 4: qué conviene hacer", () => {
  const empresa = { id: "e1", nombre: "E", capacidades: { derechosPeticion: true, consultaContraventor: true, cambioContraventor: true, ocr: false, reportes: false } };
  const conSesion = (permisos: string[], extra: Record<string, unknown> = {}) => {
    sesion.current = { usuario: { id: "u1", esSuperAdmin: false }, permisos, empresa, ...extra };
  };
  const servir = (d: unknown, eventos: unknown[] = []) =>
    apiFetch.mockImplementation((ruta: string) => {
      if (ruta === "/comparendos/c1") return Promise.resolve(d);
      if (ruta.endsWith("/timeline")) return Promise.resolve(eventos);
      return Promise.resolve([]);
    });

  it("muestra la urgencia, el texto y el botón del paso, y el botón salta a la sección sin abrir modales", async () => {
    conSesion(["comparendos.dp.enviar"]);
    servir(detalle);
    montar();
    const tarjeta = await screen.findByTestId("detalle-siguiente-paso");
    expect(tarjeta).toHaveTextContent("Urgente");
    expect(tarjeta).toHaveTextContent("El DP no se pudo enviar: reintente el envío");
    fireEvent.click(within(tarjeta).getByRole("button", { name: "Reintentar envío" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    await waitFor(() => expect(screen.getByTestId("detalle-dp").querySelector("[data-resaltado='si']")).not.toBeNull());
  });

  it("sin el permiso, sin la capacidad o en solo lectura: solo texto, sin botón", async () => {
    servir(detalle);
    conSesion(["comparendos.comparendo.observar"]);
    const a = montar();
    expect(within(await screen.findByTestId("detalle-siguiente-paso")).queryByRole("button")).toBeNull();
    a.unmount();
    conSesion(["comparendos.dp.enviar"], { empresa: { ...empresa, capacidades: { ...empresa.capacidades, derechosPeticion: false } } });
    const b = montar();
    expect(within(await screen.findByTestId("detalle-siguiente-paso")).queryByRole("button")).toBeNull();
    b.unmount();
    sesion.current = { usuario: { id: "u1", esSuperAdmin: true }, permisos: [], empresa };
    montar();
    const t = await screen.findByTestId("detalle-siguiente-paso");
    expect(t).toHaveTextContent("El DP no se pudo enviar");
    expect(within(t).queryByRole("button")).toBeNull();
  });

  it("«Enviar aviso» lleva a las acciones de la cabecera y las resalta", async () => {
    conSesion(["comparendos.avisos.enviar"]);
    servir({ ...detalle, siguientePaso: { codigo: "EnviarAviso", texto: "Avise al conductor", seccion: "Aviso", urgencia: "Revisar", dias: null, fecha: null } });
    montar();
    fireEvent.click(within(await screen.findByTestId("detalle-siguiente-paso")).getByRole("button", { name: "Enviar aviso" }));
    await waitFor(() => expect(screen.getByTestId("detalle-acciones")).toHaveAttribute("data-resaltado", "si"));
  });

  it("«Solicitar cambio» va hasta el bloque de cambio (centrado), le da el foco y lo anuncia", async () => {
    conSesion(["comparendos.cambio_contraventor.solicitar"]);
    servir({ ...detalle, siguientePaso: { codigo: "SolicitarCambioDescuento", texto: "Quedan 2 días del 50 %: solicite el cambio de contraventor", seccion: "Contraventor", urgencia: "Pronto", dias: 2, fecha: null } });
    montar();
    fireEvent.click(within(await screen.findByTestId("detalle-siguiente-paso")).getByRole("button", { name: "Solicitar cambio" }));
    const scroll = Element.prototype.scrollIntoView as unknown as ReturnType<typeof vi.fn>;
    await waitFor(() => {
      const i = scroll.mock.contexts.findIndex((c) => (c as Element).id === "detalle-cambio");
      expect(i).toBeGreaterThanOrEqual(0);
      expect(scroll.mock.calls[i][0]).toMatchObject({ block: "center" });
    });
    await waitFor(() => expect(document.activeElement?.id).toBe("detalle-cambio-titulo"));
    expect(screen.getByTestId("anuncio-paso")).toHaveTextContent("Acción: Solicitar cambio");
    expect(document.getElementById("detalle-cambio")!.querySelector("[data-resaltado='si']")).not.toBeNull();
  });

  it("la línea de tiempo etiqueta los dos eventos del DP automático con su texto, no con el nombre interno", async () => {
    conSesion([]);
    const ev = (id: string, tipo: string) => ({ id, tipo, ocurridoEn: "2026-11-26T15:00:00Z", actorTipo: "Sistema", actorNombre: "Sistema", descripcion: `d-${id}`, datos: null, relacionadoTipo: null, relacionadoId: null });
    servir(detalle, [ev("1", "DpAutomaticoOmitido"), ev("2", "DpEnviandoSinReaccion")]);
    montar();
    const linea = await screen.findByTestId("detalle-timeline");
    expect(await within(linea).findByText("DP automático omitido", { selector: "span" })).toBeInTheDocument();
    expect(within(linea).getByText("DP sin confirmación de envío", { selector: "span" })).toBeInTheDocument();
    expect(within(linea).queryByText("DpAutomaticoOmitido")).toBeNull();
    expect(within(linea).queryByText("DpEnviandoSinReaccion")).toBeNull();
  });

  it("al día no lleva botón; sin siguientePaso (servidor viejo) no hay tarjeta", async () => {
    conSesion([]);
    servir({ ...detalle, siguientePaso: { codigo: "SinPendientes", texto: "Sin acciones pendientes", seccion: "Ninguna", urgencia: "AlDia", dias: null, fecha: null } });
    const a = montar();
    const t = await screen.findByTestId("detalle-siguiente-paso");
    expect(t).toHaveTextContent("Al día");
    expect(within(t).queryByRole("button")).toBeNull();
    a.unmount();
    servir({ ...detalle, siguientePaso: undefined });
    montar();
    await screen.findByTestId("detalle-cabecera");
    expect(screen.queryByTestId("detalle-siguiente-paso")).toBeNull();
  });

  it("la línea de tiempo muestra el resultado (con ahorro solo si el favorable está confirmado) y agrupa lo repetido", async () => {
    conSesion([]);
    const dp = (sentido: string) => ({ id: "d1", radicado: "DP-1", estado: "Respondido", fechaRadicacion: "2026-11-04T15:00:00Z", fechaLimiteRespuestaOt: null, correosDestino: [], documentoArchivoId: "a1", comunicacionId: null, valorAlRadicar: 633232, respuesta: { sentido, origen: null, respuestaFecha: "2026-11-28T15:00:00Z" } });
    const ev = (id: string, tipo: string) => ({ id, tipo, ocurridoEn: "2026-11-26T15:00:00Z", actorTipo: "Sistema", actorNombre: "Sistema", descripcion: "Correo abierto", datos: null, relacionadoTipo: null, relacionadoId: null });
    servir({ ...detalle, dp: dp("Favorable") }, [ev("1", "ComunicacionEstado"), ev("2", "ComunicacionEstado"), ev("3", "ComunicacionEstado"), ev("4", "DpEnviado")]);
    const a = montar();
    const r = await screen.findByTestId("timeline-resultado");
    expect(r).toHaveTextContent("Favorable confirmado");
    expect(r).toHaveTextContent("24 días");
    expect(r).toHaveTextContent("Ahorro: $");
    const linea = screen.getByTestId("detalle-timeline");
    expect(await within(linea).findByText("Estado del correo · 3 veces")).toBeInTheDocument();
    expect(within(linea).queryAllByText("Estado del correo", { selector: "span" })).toHaveLength(0);
    fireEvent.click(within(linea).getByRole("button", { name: "Ver las 3" }));
    expect(within(linea).getAllByText("Estado del correo", { selector: "span" })).toHaveLength(3);
    a.unmount();
    servir({ ...detalle, dp: dp("FavorablePorConfirmar") });
    montar();
    const r2 = await screen.findByTestId("timeline-resultado");
    expect(r2).toHaveTextContent("Favorable por confirmar");
    expect(r2).not.toHaveTextContent("Ahorro");
  });

  it("DP 2.0: una respuesta sin fondo se cuenta como lo que es en la línea de tiempo y en el derecho de petición", async () => {
    conSesion([]);
    const respuesta = { sentido: "SinFondo", origen: "Operador", respuestaRadicadoOt: "R-1", respuestaFecha: "2026-11-20", respuestaArchivoId: null };
    servir({ ...detalle, dp: { id: "d1", radicado: "DP-1", tipologia: null, estado: "Enviado", fechaRadicacion: "2026-11-04T15:00:00Z", fechaLimiteRespuestaOt: null, correosDestino: [], documentoArchivoId: "a1", valorAlRadicar: 633232, respuesta } });
    montar();
    const r = await screen.findByTestId("timeline-resultado");
    expect(r).toHaveTextContent("Sin respuesta de fondo");
    expect(r).toHaveTextContent("se sigue esperando su respuesta");
    expect(r).not.toHaveTextContent("Ahorro");
    const dp = document.getElementById("detalle-dp")!;
    expect(dp).toHaveTextContent("el comparendo sigue esperando respuesta y no cuenta en la tasa de éxito");
    // Una carta no tiene tipología: la fila no se muestra vacía.
    expect(dp).not.toHaveTextContent("Tipología");
  });

  describe("DP 2.0: en qué carta va", () => {
    const conCarta = async (carta: object, dp: object = {}) => {
      conSesion([]);
      servir({ ...detalle, dp: { id: "d1", radicado: "DP-1", tipologia: null, estado: "Enviado", fechaRadicacion: "2026-11-04T15:00:00Z", fechaLimiteRespuestaOt: "2026-11-26", correosDestino: ["peticiones@ejemplo.test"], documentoArchivoId: "a1", valorAlRadicar: 1, respuesta: null, ...dp,
        carta: { id: "k1", estado: "Enviada", canal: "Correo", total: 12, reintentable: false, limiteVigente: "2026-11-26", argumentos: [{ letra: "C", nombre: "Caducidad" }, { letra: "G", nombre: "Notificación tardía" }], insistencias: 0, ...carta } } });
      montar();
      await screen.findAllByText("DP-1");
      return document.getElementById("detalle-dp")!;
    };
    const dato = (dp: HTMLElement, termino: string) => within(dp).queryByText(termino, { selector: "dt" })?.nextElementSibling ?? null;

    it("con cuántos comparendos más, qué se alega por este y el enlace a su ficha", async () => {
      const dp = await conCarta({});
      expect(dato(dp, "Carta")).toHaveTextContent("Va con otros 11 comparendos");
      expect(dato(dp, "Qué se alega")).toHaveTextContent("Caducidad, Notificación tardía");
      expect(within(dp).getByRole("link", { name: "Ver la carta" })).toHaveAttribute("href", expect.stringMatching(/^\/cartas\/k1\?volver=.*seccion%3Ddp/));
      expect(dato(dp, "Fecha de radicación")).not.toBeNull();
      expect(dato(dp, "Insistencias")).toBeNull();
    });

    it("la que lleva solo este comparendo no habla de otros, pero también se abre", async () => {
      expect(dato(await conCarta({ total: 1 }), "Carta")?.textContent).toBe("Ver la carta");
    });

    it("un derecho de petición de antes, con su tipología, se ve como siempre", async () => {
      const dp = await conCarta({ total: 1, argumentos: [] }, { tipologia: { codigo: "DA", nombre: "Audiencia" } });
      expect(dato(dp, "Carta")).toBeNull();
      expect(dato(dp, "Qué se alega")).toBeNull();
      expect(dato(dp, "Tipología")).toHaveTextContent("DA — Audiencia");
    });

    it("tras insistir muestra el plazo que cuenta hoy y no llama radicación de la carta a la de la insistencia", async () => {
      const dp = await conCarta({ insistencias: 1, limiteVigente: "2026-12-18" });
      expect(dato(dp, "Insistencias")).toHaveTextContent("1");
      expect(dato(dp, "Última radicación")).not.toBeNull();
      expect(dato(dp, "Plazo de respuesta del OT (informativo)")).toHaveTextContent("18 de dic de 2026");
    });

    it("por portal dice por dónde se radica en vez de unos correos vacíos, y el documento todavía no se envió", async () => {
      const dp = await conCarta({ canal: "Portal", estado: "PorRadicar", limiteVigente: null }, { estado: "PorRadicar", fechaRadicacion: null, fechaLimiteRespuestaOt: null, correosDestino: [] });
      expect(dato(dp, "Por dónde se radica")).toHaveTextContent("Portal del organismo");
      expect(dato(dp, "Enviado a") ?? dato(dp, "Se envía a")).toBeNull();
      expect(dato(dp, "Documento")).not.toBeNull();
    });
  });
});
