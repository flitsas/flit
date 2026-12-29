import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Carta from "@/app/(app)/cartas/[id]/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { CartaDetalle, CartaFila, PreparacionInsistencia } from "@/lib/cartasDp";
import { detalle, insistencia, renglonCarta } from "@/lib/__tests__/cartas-ejemplo";

// DP 2.0 (S4.5): insistir desde la ficha de la carta. La API está simulada.
let superAdmin = false;
let permisos: string[] = [];
const router = { push: vi.fn() };
vi.mock("next/navigation", () => ({ useParams: () => ({ id: "k1" }), useSearchParams: () => new URLSearchParams(), useRouter: () => router }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: ["comparendos.bandeja.ver", ...permisos], empresa: null }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
const apiPostBlob = vi.fn();
const apiGetBlob = vi.fn();
vi.mock("@/lib/api", async (original) => ({
  ...(await original<typeof import("@/lib/api")>()),
  apiFetch: (...a: unknown[]) => apiFetch(...a),
  apiPostBlob: (...a: unknown[]) => apiPostBlob(...a),
  apiGetBlob: (...a: unknown[]) => apiGetBlob(...a),
}));

const PREPARADA: PreparacionInsistencia = {
  numero: 1, canal: "Correo", enlacePortal: null, instrucciones: null, correosDestino: ["peticiones@ejemplo.test"], correosCopia: ["copia@ejemplo.test"], vencioEl: "2026-12-18", habilesVencidos: 3,
  comparendos: [renglonCarta(1), renglonCarta(2, { sentido: "SinFondo" }), renglonCarta(3)], bloqueos: [], advertencias: [],
};
const VENCIDA: Partial<CartaFila> = { plazoVencido: true, puedeInsistir: true, limiteVigente: "2026-12-18" };
type Opciones = { method?: string; body?: { comparendoIds?: string[]; claveSolicitud?: string } };
let actual: CartaDetalle;
let preparar: (ids?: string[]) => Promise<unknown>;
let alGuardar: (ruta: string) => Promise<unknown>;
const pedidos = (sufijo: string) => apiFetch.mock.calls.filter(([r]) => String(r).endsWith(sufijo)).map(([, o]) => (o as Opciones).body);

beforeEach(() => {
  superAdmin = false;
  permisos = ["comparendos.dp.enviar", "comparendos.dp.enviar_masivo", "comparendos.dp.responder"];
  preparar = (ids) => Promise.resolve(ids ? { ...PREPARADA, comparendos: PREPARADA.comparendos.filter((c) => ids.includes(c.comparendoId)) } : PREPARADA);
  alGuardar = () => Promise.resolve(actual);
  apiPostBlob.mockResolvedValue(new Blob(["%PDF"]));
  apiGetBlob.mockResolvedValue(new Blob(["%PDF"]));
  URL.createObjectURL = vi.fn(() => "blob:x");
  URL.revokeObjectURL = vi.fn();
  apiFetch.mockImplementation((ruta: string, o?: Opciones) => {
    if (ruta.endsWith("/insistencias/preparar")) return preparar(o?.body?.comparendoIds);
    if (o?.method === "POST") return alGuardar(ruta);
    return ruta.endsWith("/correos-organismo") ? Promise.resolve({ buzonConectado: false, ultimaLecturaBuzon: null, correos: [] }) : Promise.resolve(actual);
  });
});
afterEach(() => {
  cleanup();
  for (const m of [apiFetch, apiPostBlob, apiGetBlob]) m.mockReset();
  window.history.replaceState(null, "", "/");
});

const abrir = async (d: CartaDetalle) => {
  actual = d;
  await act(async () => void render(<ToastProvider><Carta /></ToastProvider>));
};
const dialogo = () => within(screen.getAllByRole("dialog").at(-1)!);
const boton = (nombre: string | RegExp, dentro: Pick<typeof screen, "getByRole"> = screen) => dentro.getByRole("button", { name: nombre });
const tocar = (nombre: string | RegExp, dentro?: Pick<typeof screen, "getByRole">) => act(async () => void fireEvent.click(boton(nombre, dentro)));
const abrirInsistir = async (d = detalle(VENCIDA)) => {
  await abrir(d);
  await tocar("Insistir");
};
const quitar = (n: number) => act(async () => void fireEvent.click(dialogo().getByRole("checkbox", { name: `Insistir por ${renglonCarta(n).numero}` })));

describe("cuándo se ofrece insistir", () => {
  it("con el plazo vencido, a quien puede enviar por tantos comparendos", async () => {
    await abrir(detalle(VENCIDA));
    expect(boton("Insistir")).toBeInTheDocument();
    cleanup();
    permisos = ["comparendos.dp.enviar"];
    await abrir(detalle(VENCIDA));
    expect(screen.queryByRole("button", { name: "Insistir" })).toBeNull();
    cleanup();
    // Contestaron por uno y otro se pagó: se insiste por uno solo.
    await abrir(detalle({ ...VENCIDA, respondidos: 1, favorables: 1 }, { comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(2, { sinPlazo: "Pagado" }), renglonCarta(3)] }));
    expect(boton("Insistir")).toBeInTheDocument();
  });

  it("no se ofrece al SuperAdmin ni con una respuesta sin registrar", async () => {
    superAdmin = true;
    await abrir(detalle(VENCIDA));
    expect(screen.queryByRole("button", { name: "Insistir" })).toBeNull();
    cleanup();
    superAdmin = false;
    await abrir(detalle({ ...VENCIDA, porConfirmar: true }));
    expect(screen.queryByRole("button", { name: "Insistir" })).toBeNull();
    expect(screen.getByText(/Registra primero la respuesta que llegó/)).toBeInTheDocument();
  });
});

describe("el diálogo", () => {
  it("antes de enviar dice cuándo venció, a quién sale y por cuántos", async () => {
    await abrirInsistir();
    const d = dialogo();
    expect(screen.getByRole("dialog")).toHaveTextContent("El plazo venció el 18 de dic de 2026, hace 3 días hábiles. Se insiste por 3 comparendos sin respuesta de fondo.");
    expect(d.getByText("peticiones@ejemplo.test")).toBeInTheDocument();
    expect(d.getByText("copia@ejemplo.test")).toBeInTheDocument();
    expect(pedidos("/insistencias")).toEqual([]);
  });

  it("la vista previa y el envío llevan los mismos comparendos que se revisaron", async () => {
    await abrirInsistir();
    await tocar("Ver o quitar comparendos", dialogo());
    await quitar(2);
    expect(pedidos("/preparar")).toEqual([{}, { comparendoIds: ["c1", "c3"] }]);
    expect(screen.getByRole("dialog")).toHaveTextContent("Se insiste por 2 de los 3 comparendos");
    await tocar("Ver cómo llegaría", dialogo());
    expect(apiPostBlob.mock.calls[0].slice(0, 2)).toEqual(["/cartas-dp/k1/insistencias/vista-previa.pdf", { comparendoIds: ["c1", "c3"] }]);
    await tocar("Cerrar", { getByRole: ((rol: string, o: object) => dialogo().getAllByRole(rol, o).at(-1)) as typeof screen.getByRole });
    await tocar("Enviar la insistencia", dialogo());
    expect(pedidos("/insistencias")).toEqual([{ claveSolicitud: expect.any(String), comparendoIds: ["c1", "c3"] }]);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.getByText("La insistencia va en camino.")).toBeInTheDocument();
  });

  it("sin quitar ninguno también viajan los que se vieron, no «todos»", async () => {
    await abrirInsistir();
    await tocar("Enviar la insistencia", dialogo());
    expect(pedidos("/insistencias")).toEqual([{ claveSolicitud: expect.any(String), comparendoIds: ["c1", "c2", "c3"] }]);
  });

  it("no envía con un bloqueo, sin comparendos ni mientras se revisa otra selección", async () => {
    let soltar: (v: unknown) => void = () => undefined;
    preparar = (ids) => (ids ? new Promise((r) => { soltar = r; }) : Promise.resolve({ ...PREPARADA, bloqueos: [{ codigo: "X", mensaje: "El comparendo 2 ya se pagó." }] }));
    await abrirInsistir();
    expect(dialogo().getByText(/ya se pagó/)).toBeInTheDocument();
    expect(boton("Enviar la insistencia", dialogo())).toBeDisabled();
    await tocar("Ver o quitar comparendos", dialogo());
    await quitar(2);
    expect(boton("Revisando…", dialogo())).toBeDisabled();
    // Sin el comparendo que estorbaba ya se puede.
    await act(async () => soltar(PREPARADA));
    expect(dialogo().queryByText(/ya se pagó/)).toBeNull();
    expect(boton("Enviar la insistencia", dialogo())).toBeEnabled();
    await quitar(1);
    await quitar(3);
    expect(dialogo().getByText("Marca al menos un comparendo.")).toBeInTheDocument();
    expect(boton("Enviar la insistencia", dialogo())).toBeDisabled();
    expect(boton("Ver cómo llegaría", dialogo())).toBeDisabled();
  });

  it("sin ningún comparendo marcado no se envía, aunque nada más lo impida", async () => {
    await abrirInsistir();
    await tocar("Ver o quitar comparendos", dialogo());
    for (const n of [1, 2, 3]) await quitar(n);
    expect(dialogo().getByText("Marca al menos un comparendo.")).toBeInTheDocument();
    expect(boton("Enviar la insistencia", dialogo())).toBeDisabled();
  });

  it.each([
    ["COMPARENDO_YA_CONTESTADO", "El comparendo 3 ya no espera respuesta del organismo. Quítalo de la insistencia."],
    ["COMPARENDO_PAGADO", "El comparendo 3 está marcado como pagado. Quítalo de la insistencia."],
    ["COMPARENDO_INACTIVADO", "El comparendo 3 se inactivó a mano. Quítalo de la insistencia."],
    ["COMPARENDO_SALIO_ANTES", "El comparendo 3 dejó de aparecer antes de que el organismo recibiera la carta. Quítalo de la insistencia."],
  ])("si algo cambió mientras tanto (%s), se dice y se vuelve a revisar antes de enviar", async (codigo, mensaje) => {
    alGuardar = () => Promise.reject(new ApiError(409, mensaje, codigo));
    await abrirInsistir();
    await tocar("Enviar la insistencia", dialogo());
    expect(dialogo().getByText(mensaje)).toBeInTheDocument();
    expect(dialogo().queryByRole("button", { name: "Enviar la insistencia" })).toBeNull();
    preparar = () => Promise.resolve({ ...PREPARADA, comparendos: PREPARADA.comparendos.slice(0, 2) });
    await tocar("Revisar de nuevo", dialogo());
    expect(dialogo().queryByText(mensaje)).toBeNull();
    expect(screen.getByRole("dialog")).toHaveTextContent("Se insiste por 2 comparendos sin respuesta de fondo.");
    alGuardar = () => Promise.resolve(actual);
    await tocar("Enviar la insistencia", dialogo());
    expect(pedidos("/insistencias").at(-1)?.comparendoIds).toEqual(["c1", "c2"]);
  });

  it("al revisar de nuevo, lo que se había quitado sigue quitado y se vuelve a preguntar por lo que queda", async () => {
    alGuardar = () => Promise.reject(new ApiError(409, "Llegó una respuesta y nadie la ha registrado.", "RESPUESTA_POR_REGISTRAR"));
    await abrirInsistir();
    await tocar("Ver o quitar comparendos", dialogo());
    await quitar(2);
    await tocar("Enviar la insistencia", dialogo());
    expect(dialogo().getByText("Llegó una respuesta y nadie la ha registrado.")).toBeInTheDocument();
    const antes = pedidos("/insistencias/preparar").length;
    alGuardar = () => Promise.resolve(actual);
    await tocar("Revisar de nuevo", dialogo());
    expect(pedidos("/insistencias/preparar").slice(antes)).toEqual(expect.arrayContaining([{ comparendoIds: ["c1", "c3"] }]));
    await tocar("Enviar la insistencia", dialogo());
    expect(pedidos("/insistencias").at(-1)?.comparendoIds).toEqual(["c1", "c3"]);
  });

  it("el motivo del fallo queda a la vista aunque el diálogo esté lleno", async () => {
    const ver = vi.fn();
    Element.prototype.scrollIntoView = ver;
    alGuardar = () => Promise.reject(new ApiError(500, "El servicio no respondió."));
    await abrirInsistir();
    expect(ver).not.toHaveBeenCalled();
    await tocar("Enviar la insistencia", dialogo());
    expect(ver).toHaveBeenCalledTimes(1);
    expect(boton("Enviar la insistencia", dialogo())).toBeEnabled();
    Reflect.deleteProperty(Element.prototype, "scrollIntoView");
  });

  it("si se cae la conexión, el segundo intento lleva la misma clave", async () => {
    alGuardar = () => Promise.reject(new TypeError("Failed to fetch"));
    await abrirInsistir();
    await tocar("Enviar la insistencia", dialogo());
    expect(dialogo().getByText(/no se envía dos veces/)).toBeInTheDocument();
    alGuardar = () => Promise.resolve(actual);
    await tocar("Enviar la insistencia", dialogo());
    const claves = pedidos("/insistencias").map((p) => p?.claveSolicitud);
    expect(claves).toHaveLength(2);
    expect(claves[0]).toBe(claves[1]);
  });

  it("por portal dice que la radica una persona y desde cuándo corre el plazo", async () => {
    preparar = () => Promise.resolve({ ...PREPARADA, canal: "Portal", correosDestino: [], correosCopia: [], enlacePortal: "https://ejemplo.test/pqrs", instrucciones: "Adjunta el PDF." });
    await abrirInsistir();
    expect(dialogo().getByRole("link", { name: "Abrir el portal" })).toHaveAttribute("href", "https://ejemplo.test/pqrs");
    expect(dialogo().getByText(/tú lo radicas\. Desde esa fecha/)).toBeInTheDocument();
    await tocar("Generar la insistencia", dialogo());
    expect(screen.getByText("Estamos armando el PDF de la insistencia.")).toBeInTheDocument();
  });

  it("varias advertencias van una por renglón y no impiden enviar", async () => {
    preparar = () => Promise.resolve({ ...PREPARADA, advertencias: ["Nadie ha comprobado el canal.", "2 comparendos no traen valor."] });
    await abrirInsistir();
    expect(dialogo().getAllByRole("listitem").map((l) => l.textContent)).toEqual(["Nadie ha comprobado el canal.", "2 comparendos no traen valor."]);
    expect(boton("Enviar la insistencia", dialogo())).toBeEnabled();
  });

  it("si no se pudo preparar lo dice, y no se puede enviar", async () => {
    preparar = () => Promise.reject(new ApiError(500, "El servicio no respondió."));
    await abrirInsistir();
    expect(dialogo().getByText("El servicio no respondió.")).toBeInTheDocument();
    expect(dialogo().queryByRole("button", { name: /insistencia/ })).toBeNull();
  });
});

describe("una insistencia que todavía no llega", () => {
  const con = (extra: Parameters<typeof insistencia>[1]) => detalle({ ...VENCIDA, puedeInsistir: false, insistencias: 1 }, { enlacePortal: "https://ejemplo.test/pqrs", insistencias: [insistencia(1, { fechaRadicacion: null, fechaLimiteRespuesta: null, ...extra })] });

  it("si falló, dice por qué y se vuelve a enviar con su radicado", async () => {
    await abrir(con({ estado: "EnvioFallido", motivoFallo: "El buzón está lleno" }));
    expect(screen.getByText("La insistencia no salió")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Insistir" })).toBeNull();
    await tocar("Volver a enviar");
    expect(dialogo().getByText("IDP-20261211-0001")).toBeInTheDocument();
    await tocar("Volver a enviar", dialogo());
    expect(pedidos("/insistencias/i1/reintentar")).toHaveLength(1);
    expect(screen.getByText("La insistencia va en camino otra vez.")).toBeInTheDocument();
  });

  it("por radicar, pero el organismo ya contestó por uno: lo dice y la salida es descartarla", async () => {
    const d = con({ estado: "PorRadicar", canal: "Portal", documentoId: "doc2", comparendoIds: ["c1", "c2"], sigueCierta: false });
    await abrir({ ...d, comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(2)] });
    expect(screen.getByText("El organismo ya respondió por 1 de los 2 comparendos de la insistencia")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Abrir el portal" })).toBeNull();
    expect(boton("Ya la radiqué")).toBeInTheDocument();
    await tocar("Descartar");
    fireEvent.change(dialogo().getByRole("textbox"), { target: { value: "Ya contestaron por uno" } });
    await act(async () => void fireEvent.click(dialogo().getAllByRole("button").at(-1)!));
    expect(pedidos("/insistencias/i1/descartar")).toEqual([{ motivo: "Ya contestaron por uno" }]);
  });

  it("por radicar, pero ya no hay por quién insistir: no manda a radicarla, y deja registrarla o descartarla", async () => {
    const d = con({ estado: "PorRadicar", canal: "Portal", documentoId: "doc2", comparendoIds: ["c1", "c2"] });
    await abrir({ ...d, comparendos: [renglonCarta(1, { sinPlazo: "Pagado" }), renglonCarta(2, { sinPlazo: "Inactivado" })] });
    expect(screen.getByText("Esta insistencia ya no hace falta")).toBeInTheDocument();
    expect(screen.queryByText("Falta radicar la insistencia en el organismo")).toBeNull();
    expect(screen.queryByRole("link", { name: "Abrir el portal" })).toBeNull();
    expect(boton("Ya la radiqué")).toBeInTheDocument();
    expect(boton("Descartar")).toBeInTheDocument();
  });

  it("por radicar: se abre su PDF, no el de la carta, y se registra la radicación en ella", async () => {
    await abrir(con({ estado: "PorRadicar", canal: "Portal", documentoId: "doc2" }));
    expect(screen.getByRole("link", { name: "Abrir el portal" })).toBeInTheDocument();
    await tocar("Ver el PDF de la insistencia");
    expect(apiGetBlob.mock.calls[0][0]).toBe("/cartas-dp/k1/insistencias/i1/documento.pdf");
    await tocar("Cerrar", { getByRole: ((rol: string, o: object) => dialogo().getAllByRole(rol, o).at(-1)) as typeof screen.getByRole });
    await tocar("Ya la radiqué");
    fireEvent.change(dialogo().getByLabelText("Número de radicado del organismo"), { target: { value: "2027-9" } });
    fireEvent.change(screen.getByRole("dialog").querySelector('input[type="file"]')!, { target: { files: [new File(["%PDF"], "constancia.pdf", { type: "application/pdf" })] } });
    await tocar("Registrar radicación", dialogo());
    expect((pedidos("/insistencias/i1/radicar")[0] as unknown as FormData).get("radicadoOrganismo")).toBe("2027-9");
  });

  it("si volver a enviarla fallaría igual, solo queda descartarla y armar otra", async () => {
    await abrir(con({ estado: "EnvioFallido", reintentable: false, motivoFallo: "El comparendo 2 ya se pagó" }));
    expect(screen.queryByRole("button", { name: "Volver a enviar" })).toBeNull();
    await tocar("Descartar");
    expect(screen.getByRole("dialog")).toHaveTextContent("Podrás armar otra insistencia y IDP-20261211-0001 no se vuelve a usar.");
    fireEvent.change(dialogo().getByLabelText("Motivo"), { target: { value: " Se pagó uno " } });
    await tocar("Descartar insistencia", dialogo());
    expect(pedidos("/insistencias/i1/descartar")).toEqual([{ motivo: "Se pagó uno" }]);
    expect(screen.getByText("Insistencia descartada.")).toBeInTheDocument();
  });

  it("si no queda por quién insistir, al descartarla no promete otra", async () => {
    const d = con({ estado: "EnvioFallido", reintentable: false });
    await abrir({ ...d, carta: { ...d.carta, limiteVigente: null } });
    await tocar("Descartar");
    expect(screen.getByRole("dialog")).toHaveTextContent("La insistencia IDP-20261211-0001 no se vuelve a usar. No se puede deshacer.");
    expect(screen.getByRole("dialog")).not.toHaveTextContent("otra insistencia");
  });

  it("mientras sale lo dice y no pide nada", async () => {
    await abrir(con({ estado: "Enviando" }));
    expect(screen.getByText("La insistencia va en camino")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Volver a|Ya la radiqué|^Insistir$/ })).toBeNull();
  });
});
