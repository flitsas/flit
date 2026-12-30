// HU #15307 y #15308 — lectura, cotización y espera (spec-ui-f5-cotizacion §4 a §6), común al Resumen y al detalle.
// Uso de ejemplo: montar({ readOnly: true }); await screen.findByText("Este trámite no tiene cotización.");
import { StrictMode } from "react";
import { act, fireEvent, render, renderHook, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ConsultaModeProvider } from "@/components/operacion/ConsultaModeContext";
import { COPY_SECCION_FUERA_DE_ALCANCE } from "@/lib/tramites/network-scope";
import { setActiveTramitesTenant } from "@/lib/api/tramites-client";
import { CotizacionTramite, type CotizacionTramiteProps } from "../CotizacionTramite";
import { useCotizacionTramite } from "../useCotizacionTramite";
import { cotizacion, crearServidorCotizacion, entrarCon, json, pendiente, rutaCotizacion } from "./servidor-cotizacion";

vi.setConfig({ testTimeout: 15_000 });

const RUTA = rutaCotizacion();
const POST = `POST ${RUTA}`;
const GET = `GET ${RUTA}`;
const VACIO = "Este trámite todavía no tiene cotización.";
const VACIO_SIN_PERMISO = "Este trámite no tiene cotización.";
const ESPERA = "Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.";
const SIGUE = "Sigue en proceso. No cierres esta ventana.";
const ANTERIOR = "Esta es la cotización anterior.";
const LISTO = "Cotización actualizada.";
const SIN_RESPUESTA = "No recibimos la respuesta. La cotización no cambió.";
const SIN_COMPROBAR = "No pudimos comprobar si la cotización se guardó.";

let servidor: ReturnType<typeof crearServidorCotizacion>;
/** Peticiones en espera que la prueba dejó abiertas: se cierran para no pasar a la siguiente. */
let abiertas: (() => void)[];

beforeEach(() => {
  servidor = crearServidorCotizacion();
  abiertas = [];
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(async () => {
  await act(async () => abiertas.forEach((cerrar) => cerrar()));
  entrarCon();
  setActiveTramitesTenant(undefined);
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const elemento = (extra: Partial<CotizacionTramiteProps> = {}) => (
  <CotizacionTramite
    instanceId="inst-1"
    estado="borrador"
    familia="TRASPASO"
    readOnly={false}
    procedureTypeId="t1"
    nivelTitulo={4}
    {...extra}
  />
);
const montar = (extra: Partial<CotizacionTramiteProps> = {}) => render(elemento(extra));
const conVigente = (over: Parameters<typeof cotizacion>[0] = {}) =>
  servidor.estado.vigentes.set("inst-1", cotizacion(over));
const enEspera = (clave: string) => {
  const espera = pendiente<Response>();
  servidor.fijas.set(clave, () => espera.promesa);
  abiertas.push(() => espera.resolver(json(500)));
  return { responder: (r: Response) => act(async () => espera.resolver(r)) };
};
const falla = (clave: string, status: number, body?: unknown) => servidor.fijas.set(clave, () => json(status, body));
const sinRed = (clave: string) => servidor.fijas.set(clave, () => Promise.reject(new TypeError("Failed to fetch")));

const boton = (name: string | RegExp) => screen.findByRole("button", { name });
const sinBoton = (name: string | RegExp) => expect(screen.queryByRole("button", { name })).toBeNull();
const COTIZAR = /^(Cotizar|Recotizar|Cotizando…)$/;
const total = () => screen.findByRole("heading", { name: "Total estimado" });
const texto = () => document.body.textContent!.replace(/\s/g, " ");
const posts = () => servidor.contar("POST", RUTA);
const gets = () => servidor.contar("GET", RUTA);

describe("Lectura", () => {
  it("abrir solo lee: cero POST, también en modo estricto (A-15)", async () => {
    render(<StrictMode>{elemento()}</StrictMode>);
    expect(await screen.findByText(VACIO)).toBeInTheDocument();
    expect(texto()).toContain("Consulta el RUNT, el avalúo y los comparendos para calcular el costo.");
    expect(await boton("Cotizar")).toBeEnabled();
    expect(posts()).toBe(0);
  });

  it("mientras lee lo anuncia y no ofrece cotizar", async () => {
    const { responder } = enEspera(GET);
    montar();
    expect(await screen.findByRole("status", { name: "Cargando la cotización" })).toBeInTheDocument();
    sinBoton(COTIZAR);
    await responder(json(200, cotizacion()));
    await total();
    expect(screen.queryByRole("status", { name: "Cargando la cotización" })).toBeNull();
  });

  it("muestra la vigente con Recotizar y su ayuda", async () => {
    conVigente();
    montar();
    await total();
    expect(await boton("Recotizar")).toBeEnabled();
    expect(texto()).toContain("Si cambias los datos del trámite, vuelve a cotizar.");
    expect(gets()).toBe(1);
    expect(posts()).toBe(0);
  });

  it.each([
    ["trámite que no existe", 404, { error: "tramite_no_encontrado" }, "No encontramos este trámite.", false],
    ["404 sin código", 404, undefined, "No pudimos cargar la cotización.", true],
    ["403", 403, undefined, "No tienes permiso para ver la cotización de este trámite.", false],
    ["500", 500, undefined, "No pudimos cargar la cotización.", true],
  ])("%s da error, no «sin cotización», y no deja cotizar (A-16)", async (_n, status, body, mensaje, reintentar) => {
    falla(GET, status, body);
    montar();
    // Salió al abrir, no por una acción: se anuncia una vez y sin interrumpir.
    expect((await screen.findByText(mensaje)).closest('[role="status"]')).not.toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
    expect(texto()).not.toContain("tiene cotización");
    sinBoton(COTIZAR);
    expect(screen.queryAllByRole("button", { name: "Reintentar" })).toHaveLength(reintentar ? 1 : 0);
  });

  it("Reintentar vuelve a leer, no cotiza, y el foco pasa al resultado", async () => {
    falla(GET, 500);
    conVigente();
    montar();
    const reintentar = await boton("Reintentar");
    servidor.fijas.clear();
    await userEvent.click(reintentar);
    expect(await total()).toHaveFocus();
    expect(screen.queryByRole("alert")).toBeNull();
    expect([gets(), posts()]).toEqual([2, 0]);
  });

  it("si Reintentar vuelve a fallar, interrumpe para avisarlo y el foco sigue en el bloque", async () => {
    falla(GET, 500);
    montar();
    await userEvent.click(await boton("Reintentar"));
    const aviso = await screen.findByRole("alert");
    expect(aviso).toHaveTextContent("No pudimos cargar la cotización.");
    expect(document.activeElement).toContainElement(aviso);
    expect(document.body).not.toHaveFocus();
  });

  it("si cambia el estado del trámite, vuelve a leer y quita el botón", async () => {
    conVigente();
    const { rerender } = montar();
    await boton("Recotizar");
    servidor.estado.tramites.set("inst-1", "entregado");
    rerender(elemento({ estado: "entregado" }));
    await vi.waitFor(() => expect(gets()).toBe(2));
    sinBoton(COTIZAR);
    await total();
  });

  it("conocer el estado después de abrir no repite la lectura", async () => {
    const { rerender } = montar({ estado: null });
    await screen.findByText(VACIO_SIN_PERMISO);
    rerender(elemento());
    await boton("Cotizar");
    expect(gets()).toBe(1);
  });
});

describe("Quién puede cotizar (A-24)", () => {
  it.each<[string, Partial<CotizacionTramiteProps>]>([
    ["fuera de borrador", { estado: "entregado" }],
    ["en solo lectura", { readOnly: true }],
    ["sin conocer la familia", { familia: null }],
  ])("%s no hay botón, con o sin cotización", async (_n, props) => {
    const { unmount } = montar(props);
    expect(await screen.findByText(VACIO_SIN_PERMISO)).toBeInTheDocument();
    sinBoton(COTIZAR);
    unmount();
    conVigente();
    montar(props);
    await total();
    sinBoton(COTIZAR);
    expect(texto()).not.toContain("vuelve a cotizar");
  });

  it("con solo «Ver» de la familia no hay botón, ni en un borrador propio", async () => {
    entrarCon("traspasos.read", "matriculas.create");
    montar();
    await screen.findByText(VACIO_SIN_PERMISO);
    sinBoton(COTIZAR);
  });

  it("con «Crear» de la familia, sí", async () => {
    entrarCon("traspasos.read", "traspasos.create");
    montar();
    expect(await boton("Cotizar")).toBeEnabled();
  });

  it("si el servidor dice que no se puede recotizar, no hay botón", async () => {
    servidor.fijas.set(GET, () => json(200, cotizacion({ canRequote: false })));
    montar();
    await total();
    sinBoton(COTIZAR);
  });

  it("en modo consulta no llama a la API ni ofrece reintentar (A-25)", async () => {
    render(<ConsultaModeProvider consultaMode>{elemento()}</ConsultaModeProvider>);
    expect(await screen.findByRole("status")).toHaveTextContent(COPY_SECCION_FUERA_DE_ALCANCE);
    expect(screen.queryAllByRole("button")).toHaveLength(0);
    expect(servidor.llamadas).toHaveLength(0);
  });
});

describe("Cotizar", () => {
  it("envía la vigente que se ve, muestra la nueva y lleva el foco a su título (A-35)", async () => {
    conVigente();
    servidor.estado.proxima = { totalCop: 123_456 };
    montar();
    await userEvent.click(await boton("Recotizar"));
    expect(await screen.findByText(LISTO)).toBeInTheDocument();
    expect(texto()).toContain("$ 123.456");
    expect(await total()).toHaveFocus();
    expect(servidor.llamadas.filter((l) => l.metodo === "POST").map((l) => l.cuerpo)).toEqual([{ currentQuoteId: "q1" }]);
    expect(texto()).not.toContain(ESPERA);
  });

  it("sin cotización envía null y nunca un segundo POST por dos clics (A-17)", async () => {
    const { responder } = enEspera(POST);
    montar();
    const b = await boton("Cotizar");
    act(() => {
      b.click();
      b.click();
    });
    fireEvent.click(await boton("Cotizando…"));
    await responder(json(200, cotizacion()));
    await total();
    expect(posts()).toBe(1);
    expect(servidor.llamadas.find((l) => l.metodo === "POST")?.cuerpo).toEqual({ currentQuoteId: null });
  });

  it("GET y POST llevan la empresa del trámite (A-26)", async () => {
    montar({ tenantId: "ten-9" });
    await userEvent.click(await boton("Cotizar"));
    await total();
    expect(servidor.llamadas.map((l) => [l.metodo, l.tenant])).toEqual([
      ["GET", "ten-9"],
      ["POST", "ten-9"],
    ]);
  });

  it("la espera se anuncia, el botón conserva el foco y no hay barra de avance", async () => {
    const { responder } = enEspera(POST);
    montar();
    await userEvent.click(await boton("Cotizar"));
    const b = await boton("Cotizando…");
    expect(b).toHaveFocus();
    expect(b).toHaveAttribute("aria-disabled", "true");
    const anuncio = screen.getByText(ESPERA).closest('[role="status"]');
    expect(anuncio).toHaveAttribute("aria-atomic", "true");
    expect(texto()).not.toContain(VACIO);
    expect(texto()).not.toContain(ANTERIOR);
    expect(screen.queryByRole("progressbar")).toBeNull();
    await responder(json(200, cotizacion()));
    await total();
  });

  it("con una cotización, sigue visible y se dice que es la anterior", async () => {
    conVigente();
    const { responder } = enEspera(POST);
    montar();
    await userEvent.click(await boton("Recotizar"));
    expect(await screen.findByText(ANTERIOR)).toBeInTheDocument();
    expect(texto()).toContain("$ 777.777");
    await responder(json(200, cotizacion({ id: "q2" })));
    expect(screen.queryByText(ANTERIOR)).toBeNull();
  });

  it("no mueve el foco si el usuario ya está en otra parte", async () => {
    const { responder } = enEspera(POST);
    render(
      <>
        {elemento()}
        <button type="button">Radicar</button>
      </>,
    );
    await userEvent.click(await boton("Cotizar"));
    screen.getByText("Radicar").focus();
    await responder(json(200, cotizacion()));
    await total();
    expect(screen.getByText("Radicar")).toHaveFocus();
  });

  it("a los 25 s avisa que sigue en proceso", async () => {
    vi.useFakeTimers();
    const { responder } = enEspera(POST);
    montar();
    await act(async () => vi.advanceTimersByTimeAsync(0));
    fireEvent.click(screen.getByRole("button", { name: "Cotizar" }));
    await act(async () => vi.advanceTimersByTimeAsync(24_900));
    expect(texto()).not.toContain(SIGUE);
    await act(async () => vi.advanceTimersByTimeAsync(200));
    expect(texto()).toContain(SIGUE);
    await responder(json(200, cotizacion()));
    expect(texto()).not.toContain(SIGUE);
  });
});

describe("Salir y volver", () => {
  it("al volver se une a la petición en curso, sin otro POST (A-18)", async () => {
    conVigente();
    const { responder } = enEspera(POST);
    const { unmount } = montar();
    await userEvent.click(await boton("Recotizar"));
    unmount();
    montar();
    expect(await boton("Cotizando…")).toHaveAttribute("aria-disabled", "true");
    expect(texto()).toContain(ESPERA);
    expect(texto()).toContain(ANTERIOR);
    await responder(json(200, cotizacion({ id: "q2", totalCop: 222_222 })));
    expect(texto()).toContain("$ 222.222");
    expect(await boton("Recotizar")).toBeEnabled();
    expect(posts()).toBe(1);
  });

  it("con la empresa activa o con la misma empresa explícita es la misma petición (A-18, A-26)", async () => {
    setActiveTramitesTenant("ten-1");
    const { responder } = enEspera(POST);
    const { unmount } = montar();
    await userEvent.click(await boton("Cotizar"));
    unmount();
    setActiveTramitesTenant(undefined);
    montar({ tenantId: "ten-1" });
    expect(await boton("Cotizando…")).toBeInTheDocument();
    await responder(json(200, cotizacion()));
    await total();
    expect(posts()).toBe(1);
    expect(servidor.llamadas.map((l) => l.tenant)).toEqual(["ten-1", "ten-1"]);
  });

  it("con el trámite abierto dos veces, cotizar en la segunda se une a la petición de la primera", async () => {
    const { responder } = enEspera(POST);
    render(
      <>
        {elemento()}
        {elemento()}
      </>,
    );
    const botones = await vi.waitFor(() => {
      const encontrados = screen.getAllByRole("button", { name: "Cotizar" });
      expect(encontrados).toHaveLength(2);
      return encontrados;
    });
    await userEvent.click(botones[0]);
    await userEvent.click(botones[1]);
    expect(screen.getAllByRole("button", { name: "Cotizando…" })).toHaveLength(2);
    await responder(json(200, cotizacion()));
    expect(screen.getAllByText("Total estimado")).toHaveLength(2);
    expect(posts()).toBe(1);
  });

  it("dos clics seguidos muestran el resultado una sola vez (A-17)", async () => {
    conVigente();
    const antesDeCambiar = vi.fn();
    const { result } = renderHook(() =>
      useCotizacionTramite({ instanceId: "inst-1", estado: "borrador", antesDeCambiar }),
    );
    await vi.waitFor(() => expect(result.current.vista.cotizacion).toBeTruthy());
    antesDeCambiar.mockClear();
    act(() => {
      result.current.cotizar();
      result.current.cotizar();
    });
    await vi.waitFor(() => expect(result.current.vista.exito).toBe(true));
    expect(antesDeCambiar).toHaveBeenCalledTimes(1);
    expect(posts()).toBe(1);
  });

  it("una lectura vieja del mismo trámite no tapa lo que se acaba de cotizar", async () => {
    conVigente();
    const { rerender } = montar();
    await boton("Recotizar");
    const lectura = enEspera(GET);
    const envio = enEspera(POST);
    await userEvent.click(await boton("Recotizar"));
    rerender(elemento({ estado: "preparado" }));
    await vi.waitFor(() => expect(gets()).toBe(2));
    await envio.responder(json(200, cotizacion({ id: "q2", totalCop: 222_222 })));
    await lectura.responder(json(200, cotizacion()));
    expect(texto()).toContain("$ 222.222");
    expect(texto()).not.toContain("$ 777.777");
  });

  it("al volver, los 25 s cuentan desde que se cotizó", async () => {
    vi.useFakeTimers();
    enEspera(POST);
    const { unmount } = montar();
    await act(async () => vi.advanceTimersByTimeAsync(0));
    fireEvent.click(screen.getByRole("button", { name: "Cotizar" }));
    unmount();
    await act(async () => vi.advanceTimersByTimeAsync(20_000));
    montar();
    await act(async () => vi.advanceTimersByTimeAsync(5_100));
    expect(texto()).toContain(SIGUE);
  });

  it("una petición terminada no deja rastro: al volver se lee de nuevo", async () => {
    const { responder } = enEspera(POST);
    const { unmount } = montar();
    await userEvent.click(await boton("Cotizar"));
    unmount();
    await responder(json(200, cotizacion()));
    conVigente();
    montar();
    expect(await boton("Recotizar")).toBeEnabled();
    expect(gets()).toBe(2);
  });

  it.each<[string, Partial<CotizacionTramiteProps>]>([
    ["otro trámite", { instanceId: "inst-2" }],
    ["el mismo trámite en otra empresa", { tenantId: "ten-2" }],
  ])("lo que tarda no aparece en %s (A-19)", async (_n, otro) => {
    servidor.estado.tramites.set("inst-2", "borrador");
    const { responder } = enEspera(POST);
    const { rerender } = montar({ tenantId: "ten-1" });
    await userEvent.click(await boton("Cotizar"));
    rerender(elemento({ tenantId: "ten-1", ...otro }));
    expect(await boton("Cotizar")).toBeEnabled();
    await responder(json(200, cotizacion()));
    expect(screen.getByText(VACIO)).toBeInTheDocument();
    expect(texto()).not.toContain(LISTO);
    expect(screen.queryByText("Total estimado")).toBeNull();
  });

  it("al pasar a otro trámite no queda a la vista la cotización del anterior (A-19)", async () => {
    conVigente();
    const { rerender } = montar();
    await total();
    enEspera(`GET ${rutaCotizacion("inst-2")}`);
    rerender(elemento({ instanceId: "inst-2" }));
    expect(screen.queryByText("Total estimado")).toBeNull();
    expect(screen.getByRole("status", { name: "Cargando la cotización" })).toBeInTheDocument();
  });

  it("una lectura que tarda tampoco aparece en otro trámite (A-19)", async () => {
    servidor.estado.tramites.set("inst-2", "borrador");
    const { responder } = enEspera(GET);
    const { rerender } = montar();
    rerender(elemento({ instanceId: "inst-2" }));
    await screen.findByText(VACIO);
    await responder(json(200, cotizacion()));
    expect(screen.getByText(VACIO)).toBeInTheDocument();
  });
});

describe("Errores al cotizar", () => {
  const cotizarCon = async (status: number, body?: unknown, vigente = true) => {
    if (vigente) conVigente();
    falla(POST, status, body);
    montar();
    await userEvent.click(await boton(COTIZAR));
  };

  it.each([
    [401, "actor_requerido", "No pudimos identificar tu usuario."],
    [400, "", "No pudimos identificar la empresa del trámite."],
    [422, "vehiculo_no_encontrado", "El vehículo no aparece en el RUNT. No se puede cotizar. Se conserva la cotización anterior."],
    [422, "total_fuera_de_rango", "El total supera el máximo permitido."],
    [503, "runt_no_disponible", "El RUNT no respondió."],
    [500, "", "No pudimos cotizar el trámite. Inténtalo de nuevo."],
  ])("%s %s: un solo aviso, la anterior sigue y se puede volver a intentar (A-20, A-36)", async (status, error, mensaje) => {
    await cotizarCon(status, { error });
    expect(await screen.findByRole("alert")).toHaveTextContent(mensaje);
    expect(screen.getAllByRole("alert")).toHaveLength(1);
    expect(texto()).toContain("$ 777.777");
    expect(texto()).not.toContain(ESPERA);
    expect(await boton("Recotizar")).toHaveFocus();
    expect(posts()).toBe(1);
  });

  it("sin cotización anterior vuelve el vacío", async () => {
    await cotizarCon(422, { error: "vehiculo_no_encontrado" }, false);
    await screen.findByRole("alert");
    expect(screen.getByText(VACIO)).toBeInTheDocument();
    expect(texto()).not.toContain("Se conserva");
  });

  it.each([
    [403, {}, "No tienes permiso para cotizar este trámite."],
    [404, { error: "tramite_no_encontrado" }, "No encontramos este trámite."],
  ])("%s retira el botón y el foco pasa al aviso (A-35)", async (status, body, mensaje) => {
    await cotizarCon(status, body);
    const aviso = await screen.findByRole("alert");
    expect(aviso).toHaveTextContent(mensaje);
    sinBoton(COTIZAR);
    expect(document.activeElement).toContainElement(aviso);
    expect(document.body).not.toHaveFocus();
    expect(texto()).toContain("$ 777.777");
  });

  it("si ya no es borrador, vuelve a leer y retira el botón", async () => {
    await cotizarCon(409, { error: "cotizacion_solo_borrador" });
    expect(await screen.findByRole("alert")).toHaveTextContent("El trámite ya no está en borrador. No se puede cotizar.");
    sinBoton(COTIZAR);
    expect([gets(), posts()]).toEqual([2, 1]);
    expect(document.body).not.toHaveFocus();
  });

  it("si la cotización cambió, hace un GET y muestra la vigente (A-21)", async () => {
    conVigente();
    montar();
    await boton("Recotizar");
    conVigente({ id: "q9", totalCop: 999_999 });
    await userEvent.click(await boton("Recotizar"));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Algo cambió en el trámite o en su cotización mientras tanto. Revisa los datos antes de cotizar de nuevo.",
    );
    expect(texto()).toContain("$ 999.999");
    expect([gets(), posts()]).toEqual([2, 1]);
  });

  it("si cambió y no se pudo cargar, lo dice y ofrece reintentar la lectura (A-21)", async () => {
    conVigente();
    montar();
    const b = await boton("Recotizar");
    falla(POST, 409, { error: "conflicto_concurrencia" });
    falla(GET, 500);
    await userEvent.click(b);
    expect(await screen.findByRole("alert")).toHaveTextContent("La cotización cambió, pero no pudimos cargarla.");
    sinBoton(COTIZAR);
    conVigente({ id: "q9", totalCop: 999_999 });
    servidor.fijas.clear();
    await userEvent.click(await boton("Reintentar"));
    await vi.waitFor(() => expect(texto()).toContain("$ 999.999"));
    expect(posts()).toBe(1);
  });

  it("si hay otra en curso, Actualizar solo lee", async () => {
    await cotizarCon(409, { error: "cotizacion_en_curso" });
    await userEvent.click(within(await screen.findByRole("alert")).getByRole("button", { name: "Actualizar" }));
    await vi.waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
    expect([gets(), posts()]).toEqual([2, 1]);
    expect(document.body).not.toHaveFocus();
  });

  it("no habilitada es informativo, sin reintento, y la guardada sigue visible (A-23)", async () => {
    conVigente();
    servidor.estado.habilitada = false;
    montar();
    await userEvent.click(await boton("Recotizar"));
    const aviso = (await screen.findByText(/La cotización aún no está habilitada\./)).closest('[role="status"]');
    expect(aviso).not.toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
    sinBoton("Reintentar");
    expect(texto()).toContain("$ 777.777");
  });

  it("el límite con espera bloquea el botón ese tiempo, sin contar en voz alta", async () => {
    vi.useFakeTimers();
    falla(POST, 429, { error: "limite_cotizaciones", retryAfterSeconds: 30 });
    montar();
    await act(async () => vi.advanceTimersByTimeAsync(0));
    fireEvent.click(screen.getByRole("button", { name: "Cotizar" }));
    await act(async () => vi.advanceTimersByTimeAsync(0));
    const mensaje = "Llegaste al límite de cotizaciones. Inténtalo de nuevo en 30 segundos.";
    expect(screen.getByRole("alert")).toHaveTextContent(mensaje);
    const b = screen.getByRole("button", { name: "Cotizar" });
    expect(b).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(b);
    await act(async () => vi.advanceTimersByTimeAsync(29_000));
    expect(screen.getByRole("alert")).toHaveTextContent(mensaje);
    expect(posts()).toBe(1);
    await act(async () => vi.advanceTimersByTimeAsync(1_100));
    expect(screen.queryByRole("alert")).toBeNull();
    expect(b).not.toHaveAttribute("aria-disabled", "true");
  });

  it("el límite sin espera no bloquea el botón", async () => {
    await cotizarCon(429, { error: "limite_cotizaciones" });
    expect(await screen.findByRole("alert")).toHaveTextContent("Inténtalo más tarde.");
    expect(await boton("Recotizar")).not.toHaveAttribute("aria-disabled", "true");
  });

  it("el aviso se desplaza a la vista, sin animación si se pidió menos movimiento", async () => {
    const mover = vi.fn();
    Element.prototype.scrollIntoView = mover;
    vi.stubGlobal("matchMedia", () => ({ matches: true }));
    await cotizarCon(422, { error: "vehiculo_no_encontrado" });
    await screen.findByRole("alert");
    expect(mover).toHaveBeenCalledWith({ block: "nearest", behavior: "auto" });
    Reflect.deleteProperty(Element.prototype, "scrollIntoView");
  });
});

describe("Respuesta perdida (A-22)", () => {
  it.each<[string, () => void]>([
    ["504", () => falla(POST, 504)],
    ["502", () => falla(POST, 502)],
    ["sin red", () => sinRed(POST)],
  ])("%s: comprueba antes de soltar el botón y no repite el POST", async (_n, fallar) => {
    conVigente();
    montar();
    const b = await boton("Recotizar");
    fallar();
    const { responder } = enEspera(GET);
    await userEvent.click(b);
    await vi.waitFor(() => expect(gets()).toBe(2));
    expect(await boton("Cotizando…")).toHaveAttribute("aria-disabled", "true");
    await responder(json(200, cotizacion()));
    expect(await screen.findByRole("alert")).toHaveTextContent(SIN_RESPUESTA);
    expect(await boton("Recotizar")).not.toHaveAttribute("aria-disabled", "true");
    expect([gets(), posts()]).toEqual([2, 1]);
  });

  it("si se había guardado, es un éxito", async () => {
    montar();
    const b = await boton("Cotizar");
    falla(POST, 504);
    conVigente({ id: "q7" });
    await userEvent.click(b);
    expect(await screen.findByText(LISTO)).toBeInTheDocument();
    expect(await total()).toHaveFocus();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("si tampoco se puede comprobar, ofrece comprobar de nuevo y no cotizar", async () => {
    montar();
    const b = await boton("Cotizar");
    falla(POST, 504);
    sinRed(GET);
    await userEvent.click(b);
    expect(await screen.findByRole("alert")).toHaveTextContent(SIN_COMPROBAR);
    sinBoton(COTIZAR);
    expect(document.body).not.toHaveFocus();
    await userEvent.click(await boton("Comprobar de nuevo"));
    expect(await screen.findByRole("alert")).toHaveTextContent(SIN_COMPROBAR);
    servidor.fijas.delete(GET);
    await userEvent.click(await boton("Comprobar de nuevo"));
    await vi.waitFor(() => expect(screen.getByRole("alert")).toHaveTextContent(SIN_RESPUESTA));
    expect(await boton("Cotizar")).toBeEnabled();
    expect(document.body).not.toHaveFocus();
    expect(posts()).toBe(1);
  });
});

// HU #15313: la conciliación pide releer después de registrar una factura.
describe("Recarga pedida desde fuera", () => {
  it("relee sin quitar lo que se ve ni mover el foco, y solo cuando la señal cambia", async () => {
    conVigente();
    const { rerender } = montar({ recarga: 0 });
    const titulo = await total();
    const { responder } = enEspera(GET);
    rerender(elemento({ recarga: 1 }));
    expect(titulo).toBeInTheDocument();
    expect(screen.queryByRole("status", { name: "Cargando la cotización" })).toBeNull();
    await responder(json(200, cotizacion({ totalCop: 888_888 })));
    expect(texto()).toContain("$ 888.888");
    expect(titulo).toBeInTheDocument();
    expect(titulo).not.toHaveFocus();
    rerender(elemento({ recarga: 1 }));
    expect([gets(), posts()]).toEqual([2, 0]);
  });

  it("si falla conserva lo que se ve y ofrece reintentar", async () => {
    conVigente();
    const { rerender } = montar({ recarga: 0 });
    await total();
    falla(GET, 500);
    rerender(elemento({ recarga: 1 }));
    expect((await screen.findByText("No pudimos actualizar la cotización.")).closest('[role="status"]')).not.toBeNull();
    expect(await total()).toBeInTheDocument();
    servidor.fijas.clear();
    await userEvent.click(await boton("Reintentar"));
    await total();
    expect(screen.queryByText("No pudimos actualizar la cotización.")).toBeNull();
  });

  it("una lectura anterior que llega tarde no pisa la recarga", async () => {
    const vieja = enEspera(GET);
    const { rerender } = montar({ recarga: 0 });
    const nueva = enEspera(GET);
    rerender(elemento({ recarga: 1 }));
    await vieja.responder(json(200, cotizacion({ totalCop: 111_111 })));
    expect(texto()).not.toContain("$ 111.111");
    await nueva.responder(json(200, cotizacion({ totalCop: 888_888 })));
    expect(texto()).toContain("$ 888.888");
  });

  it("con una cotización en curso no lee: manda su resultado", async () => {
    conVigente();
    const { rerender } = montar({ recarga: 0 });
    const { responder } = enEspera(POST);
    await userEvent.click(await boton("Recotizar"));
    rerender(elemento({ recarga: 1 }));
    expect(await boton("Cotizando…")).toBeInTheDocument();
    await responder(json(200, cotizacion({ id: "q2", totalCop: 888_888 })));
    expect(await screen.findByText(LISTO)).toBeInTheDocument();
    expect(texto()).toContain("$ 888.888");
    expect([gets(), posts()]).toEqual([1, 1]);
  });
});
