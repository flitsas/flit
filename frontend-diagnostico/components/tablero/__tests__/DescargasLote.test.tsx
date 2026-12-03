import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { EVENTO_SONDEAR_NOTIFICACIONES } from "@/lib/notificaciones/useNotificaciones";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { DescargasLote } from "@/components/tablero/DescargasLote";
import type { EstadoDiagnostico } from "@/lib/diagnosticos/api";
import { INTERVALO_SONDEO_ZIP_MS, type EstadoEvidencia } from "@/lib/reportes/api";
import { ID, llamadas, simularApi } from "@/lib/tablero/__tests__/datos";

// Uso de ejemplo: <DescargasLote diagnosticoId={grilla.id} estadoLote={grilla.estado} puedeDescargar={capacidades.descargarReportes} />
// en el tablero: «Excel del lote» (HU #14814: botón que abre el selector de columnas «Columnas del Excel») y «PDF de todos (ZIP)», que pide el ZIP en segundo
// plano, anuncia «Preparando N PDF…» (aria-live) sondeando cada 3 s y, en LISTA, muestra el enlace del .zip; en ERROR, el
// aviso con Reintentar. Sin la capacidad no pinta nada.

const EID = "00000000-0000-7000-8000-0000000ee001";
const COLUMNAS = { por_vehiculo: ["RUNT" as const], por_propietario: [], por_locatario: [] };
const PREFERENCIA = {
  guardada: false,
  columnas: ["placa", "runt.estado"],
  actualizada_en: null,
  catalogo: [
    { grupo: "FIJAS", titulo: "Datos del vehículo", columnas: [{ codigo: "placa", titulo: "Placa" }] },
    { grupo: "RUNT", titulo: "RUNT vehículo", columnas: [{ codigo: "runt.estado", titulo: "Estado" }] },
  ],
};
const EID2 = "00000000-0000-7000-8000-0000000ee002";
const PEDIR = `POST /diagnosticos/${ID}/evidencias`;
const ESTADO = `GET /diagnosticos/${ID}/evidencias/${EID}`;
const URL_ARCHIVO = `/api/v1/diagnostico/diagnosticos/${ID}/evidencias/${EID}/archivo`;

const zip = (cambios: Partial<EstadoEvidencia> = {}): EstadoEvidencia => ({
  id: EID,
  tipo: "ZIP",
  estado: "PENDIENTE",
  vehiculos_incluidos: 2,
  vehiculos_pendientes: 1,
  creado_en: "2026-10-22T19:30:00+00:00",
  generado_en: null,
  tipo_error: null,
  ...cambios,
});

/** Responde en orden; la última se repite. */
const enOrden = (...estados: EstadoEvidencia[]) => {
  let n = 0;
  return () => Response.json(estados[Math.min(n++, estados.length - 1)]);
};

const avanzar = (ms = 0) => act(async () => {
  await vi.advanceTimersByTimeAsync(ms);
});

const pintar = (estadoLote: EstadoDiagnostico = "EN_PROCESO", puedeDescargar = true) =>
  render(<DescargasLote diagnosticoId={ID} estadoLote={estadoLote} puedeDescargar={puedeDescargar} columnasGrilla={COLUMNAS} />);

const pedirZip = async () => {
  fireEvent.click(screen.getByRole("button", { name: "PDF de todos (ZIP)" }));
  await avanzar();
};

const estadoZip = () => screen.getByRole("status", { name: /estado del zip/i });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval"] });
  Object.defineProperty(URL, "createObjectURL", { value: vi.fn(() => "blob:prueba"), configurable: true });
  Object.defineProperty(URL, "revokeObjectURL", { value: vi.fn(), configurable: true });
  vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
});
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe("DescargasLote — AC4: sin la capacidad descargarReportes", () => {
  it("no pinta ningún control de descarga", () => {
    const { container } = pintar("EN_PROCESO", false);
    expect(container).toBeEmptyDOMElement();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });
});

describe("DescargasLote — Excel del lote (HU #14814: abre el selector de columnas)", () => {
  it("«Excel del lote» es un botón con aria-haspopup=dialog que abre «Columnas del Excel»; al cerrar, el foco vuelve a él", async () => {
    vi.useRealTimers();
    simularApi({ "GET /preferencias/excel-columnas": () => Response.json(PREFERENCIA) });
    pintar();
    expect(screen.queryByRole("link", { name: "Excel del lote" })).not.toBeInTheDocument();
    const boton = screen.getByRole("button", { name: "Excel del lote" });
    expect(boton).toHaveAttribute("aria-haspopup", "dialog");
    boton.focus();
    fireEvent.click(boton);
    const dialogo = screen.getByRole("dialog", { name: "Columnas del Excel" });
    expect(await within(dialogo).findByRole("checkbox", { name: "Todas las columnas" })).toBeChecked();
    fireEvent.keyDown(document, { key: "Escape" });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await waitFor(() => expect(boton).toHaveFocus());
  });

  it("409 LOTE_SIN_LANZAR al descargar: el diálogo se cierra y el aviso queda en texto claro, sin romper la barra", async () => {
    vi.useRealTimers();
    simularApi({
      "GET /preferencias/excel-columnas": () => Response.json(PREFERENCIA),
      [`GET /diagnosticos/${ID}/excel`]: () => Response.json({ code: "LOTE_SIN_LANZAR", error: "x" }, { status: 409 }),
    });
    pintar();
    fireEvent.click(screen.getByRole("button", { name: "Excel del lote" }));
    await screen.findByRole("checkbox", { name: "Todas las columnas" });
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent("No se descargó el Excel");
    expect(alerta).toHaveTextContent("El lote todavía no se ha lanzado: aún no hay nada que descargar.");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Excel del lote" })).toBeInTheDocument();
  });
});

// Corrección de la épica #14776 (auditoría UI #14814): el aviso de la preferencia solo dice «El Excel se descargó» si la descarga
// arrancó, y si «Guardar de nuevo» vuelve a fallar se avisa con el patrón de error del kit.
describe("DescargasLote — HU #14814: fallos del guardado de columnas y de la descarga", () => {
  const xlsx = () => new Response(new Blob(["xlsx"]), { headers: { "Content-Disposition": "attachment; filename=lote.xlsx" } });
  const fallaPut = () => Response.json({ code: "ERROR", error: "x" }, { status: 500 });
  async function descargarConCambio() {
    fireEvent.click(screen.getByRole("button", { name: "Excel del lote" }));
    await screen.findByRole("checkbox", { name: "Todas las columnas" });
    fireEvent.click(within(screen.getByRole("group", { name: "RUNT vehículo" })).getByRole("checkbox", { name: "Estado" }));
    fireEvent.click(screen.getByRole("button", { name: "Descargar Excel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  }
  const avisoPreferencia = () => screen.getAllByRole("alert").find((a) => a.textContent?.includes("selección de columnas"));

  it("si fallan el guardado y la descarga: error «No se descargó el Excel» y el aviso de columnas no afirma que se descargó", async () => {
    vi.useRealTimers();
    simularApi({
      "GET /preferencias/excel-columnas": () => Response.json(PREFERENCIA),
      "PUT /preferencias/excel-columnas": fallaPut,
      [`GET /diagnosticos/${ID}/excel`]: () => Response.json({ code: "LOTE_SIN_LANZAR", error: "x" }, { status: 409 }),
    });
    pintar();
    await descargarConCambio();
    const alertas = await screen.findAllByRole("alert");
    expect(alertas.some((a) => a.textContent?.includes("No se descargó el Excel"))).toBe(true);
    expect(avisoPreferencia()).toBeDefined();
    expect(avisoPreferencia()).not.toHaveTextContent("El Excel se descargó");
    expect(screen.queryByText(/El Excel se descargó/)).toBeNull();
  });

  it("si solo falla el guardado, el aviso dice que el Excel se descargó y ofrece «Guardar de nuevo»", async () => {
    vi.useRealTimers();
    simularApi({
      "GET /preferencias/excel-columnas": () => Response.json(PREFERENCIA),
      "PUT /preferencias/excel-columnas": fallaPut,
      [`GET /diagnosticos/${ID}/excel`]: xlsx,
    });
    pintar();
    await descargarConCambio();
    await waitFor(() => expect(avisoPreferencia()).toHaveTextContent("El Excel se descargó con las columnas que elegiste."));
    expect(screen.queryByText("No se descargó el Excel")).toBeNull();
  });

  it("si «Guardar de nuevo» vuelve a fallar, queda un error visible (role=alert) y el botón para intentarlo otra vez", async () => {
    vi.useRealTimers();
    const api = simularApi({
      "GET /preferencias/excel-columnas": () => Response.json(PREFERENCIA),
      "PUT /preferencias/excel-columnas": fallaPut,
      [`GET /diagnosticos/${ID}/excel`]: xlsx,
    });
    pintar();
    await descargarConCambio();
    await waitFor(() => expect(avisoPreferencia()).toBeDefined());
    fireEvent.click(screen.getByRole("button", { name: "Guardar de nuevo" }));
    await waitFor(() => expect(llamadas(api, "PUT", "/preferencias/excel-columnas")).toHaveLength(2));
    const error = await screen.findByText("Otra vez no se pudo guardar tu selección de columnas");
    expect(error.closest('[role="alert"]')).not.toBeNull();
    expect(screen.getByRole("button", { name: "Guardar de nuevo" })).not.toHaveAttribute("aria-busy");
  });
});

describe("DescargasLote — AC3: el ZIP pasa de «Preparando» al enlace de descarga", () => {
  it("la región del estado del ZIP es aria-live polite y arranca vacía", () => {
    pintar();
    expect(estadoZip()).toHaveAttribute("aria-live", "polite");
    expect(estadoZip()).toHaveTextContent("");
  });

  it("202: anuncia «Preparando 2 PDF…», sondea cada 3 s y en LISTA muestra el enlace del .zip; luego deja de sondear", async () => {
    const api = simularApi({
      [PEDIR]: () => Response.json(zip(), { status: 202 }),
      [ESTADO]: enOrden(zip({ estado: "GENERANDO" }), zip({ estado: "LISTA", generado_en: "2026-10-22T19:31:00+00:00" })),
    });
    pintar();
    await pedirZip();
    expect(estadoZip()).toHaveTextContent("Preparando 2 PDF…");
    expect(screen.queryByRole("link", { name: /descargar el zip/i })).not.toBeInTheDocument();

    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(1);
    expect(estadoZip()).toHaveTextContent("Preparando 2 PDF…");

    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(2);
    const enlace = screen.getByRole("link", { name: /descargar el zip/i });
    expect(enlace).toHaveAttribute("href", URL_ARCHIVO);
    expect(enlace).toHaveAttribute("download");
    expect(estadoZip()).toHaveTextContent(/el zip está listo/i);

    await avanzar(INTERVALO_SONDEO_ZIP_MS * 3);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(2);
  });

  it("menciona los vehículos sin terminar que quedan fuera del ZIP", async () => {
    simularApi({ [PEDIR]: () => Response.json(zip({ vehiculos_pendientes: 1 }), { status: 202 }), [ESTADO]: enOrden(zip()) });
    pintar();
    await pedirZip();
    expect(estadoZip()).toHaveTextContent("1 vehículo sin terminar no se incluye.");
  });

  it("200 (ya había uno listo): el enlace aparece de una vez, sin sondear", async () => {
    const api = simularApi({ [PEDIR]: () => Response.json(zip({ estado: "LISTA", generado_en: "2026-10-22T19:31:00+00:00" })) });
    pintar();
    await pedirZip();
    expect(screen.getByRole("link", { name: /descargar el zip/i })).toHaveAttribute("href", URL_ARCHIVO);
    await avanzar(INTERVALO_SONDEO_ZIP_MS * 2);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(0);
  });

  it("al desmontar se detiene el sondeo", async () => {
    const api = simularApi({ [PEDIR]: () => Response.json(zip(), { status: 202 }), [ESTADO]: enOrden(zip({ estado: "GENERANDO" })) });
    const { unmount } = pintar();
    await pedirZip();
    unmount();
    await avanzar(INTERVALO_SONDEO_ZIP_MS * 3);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(0);
  });

  it("mientras se prepara, el botón del ZIP queda ocupado y no duplica el pedido", async () => {
    const api = simularApi({ [PEDIR]: () => Response.json(zip(), { status: 202 }), [ESTADO]: enOrden(zip({ estado: "GENERANDO" })) });
    pintar();
    await pedirZip();
    const boton = screen.getByRole("button", { name: "PDF de todos (ZIP)" });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAttribute("aria-busy", "true");
    expect(llamadas(api, "POST", `/diagnosticos/${ID}/evidencias`)).toHaveLength(1);
  });
});

describe("DescargasLote — ZIP en ERROR: aviso con Reintentar", () => {
  it("ERROR: aviso «No se pudo generar el ZIP; vuelve a pedirlo», deja de sondear y Reintentar pide otro", async () => {
    let pedidos = 0;
    const api = simularApi({
      [PEDIR]: () => Response.json(pedidos++ === 0 ? zip() : zip({ id: EID2 }), { status: 202 }),
      [ESTADO]: enOrden(zip({ estado: "ERROR", tipo_error: "GENERACION_FALLIDA" })),
      [`GET /diagnosticos/${ID}/evidencias/${EID2}`]: enOrden(zip({ id: EID2, estado: "GENERANDO" })),
    });
    pintar();
    await pedirZip();
    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    const alerta = screen.getByRole("alert");
    expect(alerta).toHaveTextContent("No se pudo generar el ZIP; vuelve a pedirlo");
    expect(alerta).not.toHaveTextContent("GENERACION_FALLIDA");
    expect(screen.queryByRole("link", { name: /descargar el zip/i })).not.toBeInTheDocument();

    await avanzar(INTERVALO_SONDEO_ZIP_MS * 2);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(1);

    fireEvent.click(within(alerta).getByRole("button", { name: "Reintentar" }));
    await avanzar();
    expect(llamadas(api, "POST", `/diagnosticos/${ID}/evidencias`)).toHaveLength(2);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(estadoZip()).toHaveTextContent("Preparando 2 PDF…");
  });

  it("si el sondeo falla, aviso con Reintentar en lugar de seguir sondeando", async () => {
    const api = simularApi({ [PEDIR]: () => Response.json(zip(), { status: 202 }), [ESTADO]: () => Response.json({ error: "x" }, { status: 500 }) });
    pintar();
    await pedirZip();
    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    expect(within(screen.getByRole("alert")).getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
    await avanzar(INTERVALO_SONDEO_ZIP_MS * 2);
    expect(llamadas(api, "GET", `/diagnosticos/${ID}/evidencias/${EID}`)).toHaveLength(1);
  });
});

describe("DescargasLote — AC5: 409 SIN_VEHICULOS_TERMINADOS", () => {
  it("muestra que aún no hay vehículos terminados y ningún enlace del ZIP", async () => {
    const api = simularApi({ [PEDIR]: () => Response.json({ code: "SIN_VEHICULOS_TERMINADOS", error: "x" }, { status: 409 }) });
    pintar();
    await pedirZip();
    expect(screen.getByRole("alert")).toHaveTextContent("Aún no hay vehículos terminados para armar el ZIP. Inténtalo cuando termine alguno.");
    expect(screen.queryByRole("link", { name: /descargar el zip/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Reintentar" })).not.toBeInTheDocument();
    await avanzar(INTERVALO_SONDEO_ZIP_MS * 2);
    expect(api).toHaveBeenCalledTimes(1);
  });
});

// HU #14562 AC51/AC52: cuando el ZIP termina, la campana sondea de inmediato (evento de fe4b, sin esperar sus 30 s).
describe("DescargasLote — HU #14562 sondeo inmediato de la campana", () => {
  it("dispara el evento de sondeo cuando el ZIP pasa de preparando a LISTA, una sola vez", async () => {
    const oyente = vi.fn();
    window.addEventListener(EVENTO_SONDEAR_NOTIFICACIONES, oyente);
    simularApi({
      [PEDIR]: () => Response.json(zip(), { status: 202 }),
      [ESTADO]: enOrden(zip({ estado: "GENERANDO" }), zip({ estado: "LISTA", generado_en: "2026-10-22T19:31:00+00:00" })),
    });
    pintar();
    await pedirZip();
    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    expect(oyente).not.toHaveBeenCalled();
    await avanzar(INTERVALO_SONDEO_ZIP_MS);
    expect(oyente).toHaveBeenCalledTimes(1);
    await avanzar(INTERVALO_SONDEO_ZIP_MS * 3);
    expect(oyente).toHaveBeenCalledTimes(1);
    window.removeEventListener(EVENTO_SONDEAR_NOTIFICACIONES, oyente);
  });
});
