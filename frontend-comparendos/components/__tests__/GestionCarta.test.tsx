import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import Carta from "@/app/(app)/cartas/[id]/page";
import { ToastProvider } from "@/components/Toast";
import { ApiError } from "@/lib/api";
import type { CorreosOrganismo } from "@/lib/buzon";
import type { CartaDetalle } from "@/lib/cartasDp";
import { detalle, renglonCarta } from "@/lib/__tests__/cartas-ejemplo";

// DP 2.0 (S4.3): responder, radicar y descartar desde la ficha. La API está simulada.
let superAdmin = false;
let permisos: string[] = [];
const router = { push: vi.fn() };
vi.mock("next/navigation", () => ({ useParams: () => ({ id: "k1" }), useSearchParams: () => new URLSearchParams(), useRouter: () => router }));
vi.mock("@/components/ComparendosShell", () => ({
  useSesion: () => ({ sesion: { usuario: { id: "u1", esSuperAdmin: superAdmin }, permisos: ["comparendos.bandeja.ver", ...permisos], empresa: null }, cargando: false, error: null }),
}));
const apiFetch = vi.fn();
vi.mock("@/lib/api", async (original) => ({ ...(await original<typeof import("@/lib/api")>()), apiFetch: (...a: unknown[]) => apiFetch(...a) }));

const TODOS = ["comparendos.dp.enviar", "comparendos.dp.enviar_masivo", "comparendos.dp.responder", "comparendos.dp.generar"];
const correos: CorreosOrganismo = {
  ultimaLecturaBuzon: "2026-12-13T15:20:00Z",
  buzonConectado: true,
  correos: [{ id: "m1", remitente: "Organismo", asunto: "Respuesta", recibidoEn: "2026-12-08T15:15:00Z", clasificacion: "RespuestaFondo", metodoAsociacion: "RadicadoDp", confianza: 0.9, sentidoSugerido: "Desfavorable", adjuntos: [{ archivoId: "a1", nombre: "respuesta.pdf" }], cuerpo: "Texto", sinRegistrar: true }],
};
let actual: CartaDetalle;
let delBuzon: () => Promise<unknown>;
let alGuardar: (ruta: string) => Promise<unknown>;
const enviado = (sufijo: string) => apiFetch.mock.calls.filter(([r, o]) => String(r).endsWith(sufijo) && (o as { method?: string })?.method === "POST").map(([, o]) => (o as { body: unknown }).body);

beforeEach(() => {
  superAdmin = false;
  permisos = TODOS;
  delBuzon = () => Promise.resolve({ buzonConectado: false, ultimaLecturaBuzon: null, correos: [] });
  alGuardar = () => Promise.resolve(actual);
  apiFetch.mockImplementation((ruta: string, o?: { method?: string }) => {
    if (ruta === "/cartas-dp/preparar") return Promise.resolve({ cartas: [], fuera: [] });
    if (o?.method === "POST") return alGuardar(ruta);
    return ruta.endsWith("/correos-organismo") ? delBuzon() : Promise.resolve(actual);
  });
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
  window.history.replaceState(null, "", "/");
});
const abrir = async (d: CartaDetalle) => {
  actual = d;
  await act(async () => void render(<ToastProvider><Carta /></ToastProvider>));
};
const tocar = async (nombre: string | RegExp, dentro: ReturnType<typeof within> | typeof screen = screen) => act(async () => void fireEvent.click(dentro.getByRole("button", { name: nombre })));
const dialogo = () => within(screen.getByRole("dialog"));
const pdf = new File(["%PDF"], "respuesta.pdf", { type: "application/pdf" });
const adjuntar = (archivo: File) => fireEvent.change(screen.getByRole("dialog").querySelector('input[type="file"]') as HTMLInputElement, { target: { files: [archivo] } });

describe("registrar la respuesta desde la ficha", () => {
  const llenar = () => {
    fireEvent.change(dialogo().getByLabelText("Radicado de la respuesta"), { target: { value: " R-77 " } });
    adjuntar(pdf);
  };

  it("una respuesta distinta por comparendo: viajan solo los marcados", async () => {
    await abrir(detalle({}, { comparendos: [renglonCarta(1), renglonCarta(2), renglonCarta(3, { estado: "Respondido", sentido: "Favorable" }), renglonCarta(4)] }));
    await tocar("Registrar respuesta");
    // El que ya tiene respuesta de una persona no se puede cambiar.
    expect(dialogo().getAllByRole("combobox")).toHaveLength(3);
    llenar();
    fireEvent.change(dialogo().getByLabelText(`Respuesta para ${renglonCarta(1).numero}`), { target: { value: "Favorable" } });
    fireEvent.change(dialogo().getByLabelText(`Respuesta para ${renglonCarta(4).numero}`), { target: { value: "SinFondo" } });
    expect(dialogo().getByText("1 favorable y 1 sin respuesta de fondo. El otro queda como está.")).toBeInTheDocument();
    await tocar("Registrar respuesta", dialogo());
    const form = enviado("/cartas-dp/k1/respuestas")[0] as FormData;
    expect(form.get("radicadoOt")).toBe("R-77");
    expect(JSON.parse(String(form.get("renglones")))).toEqual([{ comparendoId: "c1", sentido: "Favorable" }, { comparendoId: "c4", sentido: "SinFondo" }]);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("marca de una vez los que se pegan en la búsqueda, también los de otras páginas", async () => {
    await abrir(detalle({}, { comparendos: Array.from({ length: 40 }, (_, i) => renglonCarta(i + 1)) }));
    await tocar("Registrar respuesta");
    expect(dialogo().getAllByRole("combobox")).toHaveLength(10);
    fireEvent.change(dialogo().getByLabelText("Buscar comparendos de la carta"), { target: { value: "ABC001 ABC025 ABC040 ZZZ999" } });
    expect(dialogo().getByText("1 no está por responder en esta carta: ZZZ999.")).toBeInTheDocument();
    await tocar("Desfavorable", dialogo());
    fireEvent.change(dialogo().getByLabelText("Buscar comparendos de la carta"), { target: { value: "" } });
    expect(dialogo().getByText("3 desfavorables. Los otros 37 quedan como están.")).toBeInTheDocument();
  });

  it("si dos comparendos terminan igual no elige ninguno, aunque uno ya tenga respuesta", async () => {
    await abrir(detalle({}, { comparendos: [renglonCarta(1, { numero: "11001000000041123456" }), renglonCarta(2, { numero: "11001000000042123456", estado: "Respondido", sentido: "Favorable" }), renglonCarta(3)] }));
    await tocar("Registrar respuesta");
    fireEvent.change(dialogo().getByLabelText("Buscar comparendos de la carta"), { target: { value: "123456 ABC003" } });
    expect(dialogo().getByText("Más de un comparendo de esta carta termina en 123456. No se eligió ninguno: escribe el número completo.")).toBeInTheDocument();
    expect(dialogo().getAllByRole("combobox")).toHaveLength(1);
  });

  it("sin marcar ninguno no guarda y dice qué falta", async () => {
    await abrir(detalle());
    await tocar("Registrar respuesta");
    llenar();
    expect(dialogo().queryByText(/Marca qué respondió/)).toBeNull();
    await tocar("Registrar respuesta", dialogo());
    expect(dialogo().getByText(/Marca qué respondió/)).toBeInTheDocument();
    expect(enviado("/respuestas")).toHaveLength(0);
  });

  it("con la respuesta en el buzón, usa ese PDF y su fecha; con varios comparendos no marca la sugerencia", async () => {
    delBuzon = () => Promise.resolve(correos);
    await abrir(detalle({ porConfirmar: true }));
    await tocar("Registrar la respuesta");
    expect(dialogo().getByLabelText("PDF de la respuesta")).toHaveDisplayValue("respuesta.pdf (del correo)");
    expect(dialogo().getByLabelText("Fecha de la respuesta")).toHaveValue("2026-12-08");
    expect(dialogo().getByText("Todavía no has marcado ningún comparendo.")).toBeInTheDocument();
    fireEvent.change(dialogo().getByLabelText("Radicado de la respuesta"), { target: { value: "R-1" } });
    await tocar("Favorable", dialogo());
    await tocar("Registrar respuesta", dialogo());
    expect(enviado("/respuesta-desde-correo")[0]).toEqual({
      correoId: "m1", archivoId: "a1", radicadoOt: "R-1", fecha: "2026-12-08", renglones: ["c1", "c2", "c3"].map((comparendoId) => ({ comparendoId, sentido: "Favorable" })),
    });
  });

  it("con un correo en el buzón también se puede subir otro PDF, y nada queda como si viniera del correo", async () => {
    delBuzon = () => Promise.resolve(correos);
    await abrir(detalle({ porConfirmar: true }, { comparendos: [renglonCarta(1)] }));
    await tocar("Registrar la respuesta");
    expect(dialogo().getByLabelText("Desfavorable")).toBeChecked();
    fireEvent.change(dialogo().getByLabelText("PDF de la respuesta"), { target: { value: "otro" } });
    expect(dialogo().getByLabelText("Desfavorable")).not.toBeChecked();
    expect(dialogo().getByLabelText("Fecha de la respuesta")).not.toHaveValue("2026-12-08");
    expect(dialogo().queryByText(/lectura automática/)).toBeNull();
    fireEvent.click(dialogo().getByLabelText("Favorable"));
    await tocar("Registrar respuesta", dialogo());
    expect(dialogo().getByText(/Adjunta el PDF de la respuesta/)).toBeInTheDocument();
    llenar();
    await tocar("Registrar respuesta", dialogo());
    expect(enviado("/respuesta-desde-correo")).toHaveLength(0);
    expect((enviado("/cartas-dp/k1/respuestas")[0] as FormData).get("radicadoOt")).toBe("R-77");
  });

  it("el correo que ya se registró no se ofrece otra vez: el formulario abre en blanco", async () => {
    const d = detalle({ porConfirmar: true }, { comparendos: [renglonCarta(1), renglonCarta(2)] });
    delBuzon = () => Promise.resolve(correos);
    await abrir(d);
    await tocar(/Confirmar y registrar respuesta/);
    fireEvent.change(dialogo().getByLabelText("Radicado de la respuesta"), { target: { value: "R-1" } });
    await tocar("Sin respuesta de fondo", dialogo());
    // Al guardar, la carta vuelve con la respuesta y el buzón dice que ese correo ya se registró.
    alGuardar = () => {
      actual = { ...d, comparendos: d.comparendos.map((r) => ({ ...r, sentido: "SinFondo", soporteRespuestaId: "a1" })) };
      delBuzon = () => Promise.resolve({ ...correos, correos: [{ ...correos.correos[0], sinRegistrar: false }] });
      return Promise.resolve(actual);
    };
    await tocar("Registrar respuesta", dialogo());
    expect(enviado("/respuesta-desde-correo")).toHaveLength(1);
    expect(screen.getByText("Respuesta del organismo por correo")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Confirmar y registrar respuesta/ })).toBeNull();
    await tocar("Registrar la respuesta");
    expect(dialogo().queryByLabelText("PDF de la respuesta")).toBeNull();
    expect(dialogo().getByRole("button", { name: /Elegir PDF/ })).toBeInTheDocument();
  });

  it("cerrar con comparendos marcados pregunta antes; sin marcas cierra", async () => {
    await abrir(detalle());
    const escape = () => act(async () => void fireEvent.keyDown(document.activeElement ?? document.body, { key: "Escape" }));
    const abiertos = () => screen.queryAllByRole("dialog", { hidden: true }).length;
    await tocar("Registrar respuesta");
    await escape();
    expect(abiertos()).toBe(0);
    await tocar("Registrar respuesta");
    await tocar("Favorable", dialogo());
    await escape();
    expect(screen.getByText("Se pierde lo que marcaste en 3 comparendos.")).toBeInTheDocument();
    await tocar("Seguir marcando");
    expect(screen.getByText("3 favorables.")).toBeInTheDocument();
    await tocar("Cancelar");
    await tocar("Cerrar sin registrar");
    expect(abiertos()).toBe(0);
  });

  it("el que está por confirmar no dice que sigue esperando", async () => {
    await abrir(detalle({}, { comparendos: [renglonCarta(1), renglonCarta(2, { estado: "Respondido", sentido: "FavorablePorConfirmar", respuestaAutomatica: true })] }));
    await tocar("Registrar respuesta");
    expect(dialogo().getByLabelText(`Respuesta para ${renglonCarta(1).numero}`)).toHaveDisplayValue("Sigue esperando");
    expect(dialogo().getByLabelText(`Respuesta para ${renglonCarta(2).numero}`)).toHaveDisplayValue("Sigue por confirmar");
  });

  it("con un solo comparendo la sugerencia llega marcada", async () => {
    delBuzon = () => Promise.resolve(correos);
    await abrir(detalle({ porConfirmar: true }, { comparendos: [renglonCarta(1)] }));
    await tocar(/Confirmar y registrar respuesta/);
    expect(dialogo().getByRole("radio", { name: "Desfavorable" })).toBeChecked();
  });

  it("el correo que no es de esta carta se quita por la ruta de la carta", async () => {
    delBuzon = () => Promise.resolve(correos);
    await abrir(detalle());
    await tocar("No es de esta carta");
    await tocar("No es de esta carta", dialogo());
    expect(apiFetch).toHaveBeenCalledWith("/cartas-dp/k1/correos-organismo/m1/desasociar", { method: "POST" });
    // La carta se vuelve a pedir: ese correo podía ser la respuesta por registrar.
    expect(apiFetch.mock.calls.filter(([r]) => r === "/cartas-dp/k1")).toHaveLength(2);
  });

  it("no se ofrece sin permiso, al SuperAdmin, sin nada pendiente ni antes de enviarla", async () => {
    const nada = () => expect(screen.queryByRole("button", { name: /Registrar/ })).toBeNull();
    permisos = [];
    await abrir(detalle({ porConfirmar: true }));
    nada();
    cleanup();
    permisos = TODOS;
    superAdmin = true;
    await abrir(detalle());
    nada();
    cleanup();
    superAdmin = false;
    await abrir(detalle({}, { comparendos: [renglonCarta(1, { estado: "Respondido", sentido: "Desfavorable" })] }));
    nada();
    cleanup();
    await abrir(detalle({ estado: "Enviando" }, { comparendos: [renglonCarta(1, { estado: "Enviando" })] }));
    nada();
  });
});

describe("radicar a mano", () => {
  const portal = () => detalle({ estado: "PorRadicar", canal: "Portal", fechaRadicacion: null, fechaLimiteRespuesta: null }, { enlacePortal: "https://ejemplo.test/pqrs", comparendos: [renglonCarta(1, { estado: "PorRadicar" })] });

  const constancia = new File(["%PDF"], "constancia.pdf", { type: "application/pdf" });

  it("guarda la fecha, el número, el medio y la constancia, que es obligatoria", async () => {
    await abrir(portal());
    await tocar("Ya la radiqué");
    await tocar("Registrar radicación", dialogo());
    expect(dialogo().getByText(/Escribe el número de radicado/)).toBeInTheDocument();
    fireEvent.change(dialogo().getByLabelText("Número de radicado del organismo"), { target: { value: " 2026-55 " } });
    fireEvent.change(dialogo().getByLabelText("Fecha en que la radicaste"), { target: { value: "2026-12-02" } });
    await tocar("Registrar radicación", dialogo());
    expect(dialogo().getByText("Adjunta la constancia de la radicación.")).toBeInTheDocument();
    expect(enviado("/cartas-dp/k1/radicar")).toHaveLength(0);
    adjuntar(constancia);
    await tocar("Registrar radicación", dialogo());
    const form = enviado("/cartas-dp/k1/radicar")[0] as FormData;
    expect(Object.fromEntries(form)).toEqual({ fecha: "2026-12-02", radicadoOrganismo: "2026-55", medio: "Portal", soporte: constancia });
  });

  it("un rechazo se dice sin cerrar ni fingir que se guardó, y se puede corregir", async () => {
    alGuardar = () => Promise.reject(new ApiError(422, "La fecha es anterior a la carta."));
    await abrir(portal());
    await tocar("Ya la radiqué");
    fireEvent.change(dialogo().getByLabelText("Número de radicado del organismo"), { target: { value: "1" } });
    adjuntar(constancia);
    await tocar("Registrar radicación", dialogo());
    expect(dialogo().getByText("La fecha es anterior a la carta.")).toBeInTheDocument();
    expect(dialogo().getByRole("button", { name: "Registrar radicación" })).toBeEnabled();
  });
});

describe("descartar", () => {
  it("pide el motivo y luego ofrece armar otra con los mismos comparendos", async () => {
    await abrir(detalle({ estado: "EnvioFallido" }, { motivoFallo: "El texto se retiró. Descarta esta carta y ármala de nuevo" }));
    await tocar("Descartar");
    expect(dialogo().getByRole("button", { name: "Descartar carta" })).toBeDisabled();
    fireEvent.change(dialogo().getByLabelText("Motivo"), { target: { value: " cambió el texto " } });
    actual = { ...detalle({ estado: "Descartada", total: 3 }), comparendos: [] };
    await tocar("Descartar carta", dialogo());
    expect(enviado("/cartas-dp/k1/descartar")).toEqual([{ motivo: "cambió el texto" }]);
    await tocar("Armar otra con esos 3 comparendos");
    expect(enviado("/cartas-dp/preparar")[0]).toMatchObject({ comparendoIds: ["c1", "c2", "c3"] });
  });

  it("si un correo del organismo lo impide, ese correo aparece en la ficha para poder quitarlo", async () => {
    delBuzon = () => Promise.resolve({ ...correos, correos: [] });
    await abrir(detalle({ estado: "EnvioFallido" }));
    // Una carta que no llegó no espera respuesta: sin correos no se dice nada del buzón.
    expect(screen.queryByTestId("correos-organismo")).toBeNull();
    await tocar("Descartar");
    fireEvent.change(dialogo().getByLabelText("Motivo"), { target: { value: "otra" } });
    delBuzon = () => Promise.resolve(correos);
    alGuardar = () => Promise.reject(new ApiError(409, "Hay un correo del organismo asociado a esta carta."));
    await tocar("Descartar carta", dialogo());
    expect(dialogo().getByText("Hay un correo del organismo asociado a esta carta.")).toBeInTheDocument();
    await tocar("Volver", dialogo());
    expect(within(screen.getByTestId("correos-organismo")).getByRole("button", { name: "No es de esta carta" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Registrar/ })).toBeNull();
  });

  it("no se ofrece en una carta que ya llegó ni sin permiso", async () => {
    await abrir(detalle());
    expect(screen.queryByRole("button", { name: "Descartar" })).toBeNull();
    cleanup();
    permisos = ["comparendos.dp.responder"];
    await abrir(detalle({ estado: "EnvioFallido" }));
    expect(screen.queryByRole("button", { name: "Descartar" })).toBeNull();
  });
});
