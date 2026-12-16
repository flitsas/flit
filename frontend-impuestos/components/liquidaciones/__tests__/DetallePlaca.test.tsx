import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { DetallePlaca } from "@/components/liquidaciones/DetallePlaca";
import { BanderasProvider } from "@/lib/banderas";
import { fetchPorRuta } from "./fixtures";

// Uso de ejemplo: <DetallePlaca placa="ABC123" puedeLiquidar puedeVerPropietario /> en /liquidaciones/placas/ABC123.
// Cabecera con la placa, las señales (B13) y «Liquidar ahora» o «Verificar pago» (B7); un acordeón por ejecución, de la
// más reciente a la más antigua, con su marca (B6), capa y error amigable (C4), vigencias con señales y el visor del RUNT
// completo (C8). Datos de prueba con placeholders (Ley 1581): ningún nombre ni documento real.

const push = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones/placas/ABC123",
  useRouter: () => ({ replace: vi.fn(), push, refresh: vi.fn() }),
  useSearchParams: () => busqueda,
}));

const EJECUCIONES = /^GET \/api\/v1\/impuestos\/liquidaciones\/placas\/ABC123\/ejecuciones/;
const LIQUIDAR = /^POST \/api\/v1\/impuestos\/liquidaciones\/placas\/ABC123\/liquidar/;
const RUNT = /^GET \/api\/v1\/impuestos\/liquidaciones\/L1\/items\/I1\/runt/;

function vigencia(periodo: string, parcial: Record<string, unknown> = {}) {
  return {
    periodo,
    avaluo: 50000000,
    impuesto: 800000,
    sancion: null,
    intereses: 0,
    descuentos: null,
    pagosPrevios: null,
    totalAPagar: 884000,
    otrosCargos: [],
    vencimiento: "2026-12-20",
    referenciaPago: null,
    noLiquidable: false,
    senales: [],
    ...parcial,
  };
}

function ejecucion(parcial: Record<string, unknown> = {}) {
  return {
    id: "E1",
    numero: 1,
    disparo: "EXPRESS",
    liquidacion: { id: "L1", tipo: "INDIVIDUAL", nombreArchivo: null },
    itemId: "I1",
    iniciadoEn: "2026-12-10T14:00:00Z",
    terminadoEn: "2026-12-10T14:02:00Z",
    estado: "EXITOSO",
    resultadoStatus: "con_deuda",
    statusMotivo: null,
    parcial: false,
    capa: null,
    errorCodigo: null,
    errorClase: null,
    errorMensaje: null,
    departamento: { codigo: "05", nombre: "Antioquia" },
    total: 884000,
    vigencias: [vigencia("2026")],
    recibos: [{ id: "R1", tipo: "VIGENCIA", periodos: ["2026"], estado: "GUARDADO", motivo: null }],
    ultimoPago: null,
    origenDireccion: "CONFIGURACION",
    origenCorreo: "RUNT",
    origenTelefono: "NINGUNO",
    contactoNombre: "Sede Antioquia",
    tieneRunt: true,
    iniciadoPor: "Usuaria Demo",
    cambioPropietario: false,
    senales: [],
    ...parcial,
  };
}

const pagina = (items: unknown[]) => ({ placa: "ABC123", items, total: items.length, page: 1, pageSize: 20 });

function montar(items: unknown[], props: Partial<Parameters<typeof DetallePlaca>[0]> = {}, extra: Array<[RegExp, () => Response]> = [], visorRunt = true) {
  const fetchMock = fetchPorRuta([[EJECUCIONES, () => Response.json(pagina(items))], ...extra]);
  vi.stubGlobal("fetch", fetchMock);
  render(
    <BanderasProvider value={{ visorRunt, atributosFlota: true }}>
      <DetallePlaca placa="ABC123" puedeLiquidar puedeVerPropietario puedeDescargar {...props} />
    </BanderasProvider>,
  );
  return fetchMock;
}

beforeEach(() => {
  push.mockReset();
  busqueda = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

describe("B6 — detalle de la placa con acordeones", () => {
  it("marcas por resultado: Exitosa, Fallida y En curso; solo el más reciente expandido", async () => {
    montar([
      ejecucion({ id: "E3", numero: 3, estado: "ENVIADO", resultadoStatus: null, iniciadoEn: "2026-12-10T15:00:00Z", total: null, vigencias: [], recibos: [] }),
      ejecucion({ id: "E2", numero: 2, estado: "ERROR", resultadoStatus: "error", capa: "IMPUESTO", errorCodigo: "captcha_blocked", iniciadoEn: "2026-12-09T15:00:00Z" }),
      ejecucion({ id: "E1", numero: 1, iniciadoEn: "2026-12-01T15:00:00Z" }),
    ]);
    const botones = await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(botones).toHaveLength(3);
    expect(within(botones[0]).getByText("En curso")).toBeInTheDocument();
    expect(within(botones[1]).getByText("Fallida")).toBeInTheDocument();
    expect(within(botones[2]).getByText("Exitosa")).toBeInTheDocument();
    expect(botones.map((b) => b.getAttribute("aria-expanded"))).toEqual(["true", "false", "false"]);
  });

  it("contenido completo: vigencias con montos, recibo descargable, origen de la dirección y quién la ejecutó; sin dato no es $0", async () => {
    montar([ejecucion()]);
    const tabla = await screen.findByRole("table", { name: /Vigencias de la ejecución/ });
    const fila = within(tabla).getAllByRole("row")[1];
    expect(within(fila).getByText("2026")).toBeInTheDocument();
    // sanción y descuentos null → «Sin dato», nunca $0.
    expect(within(fila).getAllByText("Sin dato").length).toBeGreaterThanOrEqual(2);
    expect(screen.getByRole("button", { name: /Descargar recibo/ })).toBeInTheDocument();
    expect(screen.getByText("Dirección: Configuración (Sede Antioquia)")).toBeInTheDocument();
    expect(screen.getByText("Ejecutada por Usuaria Demo")).toBeInTheDocument();
  });

  it("placa de otra compañía: «No encontramos esta placa en tu compañía»", async () => {
    vi.stubGlobal("fetch", fetchPorRuta([[EJECUCIONES, () => Response.json({ code: "PLACA_NO_ENCONTRADA" }, { status: 404 })]]));
    render(<DetallePlaca placa="ABC123" puedeLiquidar puedeVerPropietario puedeDescargar />);
    expect(await screen.findByText("No encontramos esta placa en tu compañía")).toBeInTheDocument();
  });

  it("drill-down: ?ejecucion= expande esa ejecución y no la más reciente (F10)", async () => {
    busqueda = new URLSearchParams("ejecucion=E1");
    montar([ejecucion({ id: "E2", numero: 2, iniciadoEn: "2026-12-09T15:00:00Z" }), ejecucion({ id: "E1" })]);
    const botones = await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(botones.map((b) => b.getAttribute("aria-expanded"))).toEqual(["false", "true"]);
  });
});

describe("contrato 1.4.0 — ejecucionId estable y omisión por la regla del mismo día", () => {
  it("drill-down por ejecucionId: abre esa ejecución aunque comparta el ítem con la más reciente", async () => {
    busqueda = new URLSearchParams("ejecucion=0193eeee-0000-7000-8000-000000000001");
    // Forma del contrato: sin `id` interno, con `ejecucionId`.
    const sinId = (p: Record<string, unknown>) => Object.fromEntries(Object.entries(ejecucion(p)).filter(([k]) => k !== "id"));
    montar([
      sinId({ ejecucionId: "0193eeee-0000-7000-8000-000000000002", numero: 2, disparo: "REPROCESO", iniciadoEn: "2026-12-09T15:00:00Z" }),
      sinId({ ejecucionId: "0193eeee-0000-7000-8000-000000000001", numero: 1 }),
    ]);
    const botones = await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(botones.map((b) => b.getAttribute("aria-expanded"))).toEqual(["false", "true"]);
  });

  it("ejecución omitida: marca «Omitida» y el literal «ya quedó en paz y salvo hoy»", async () => {
    montar([
      ejecucion({ id: "E2", numero: 2, disparo: "CARGA", estado: "OMITIDA", resultadoStatus: null, total: null, vigencias: [], recibos: [], mensajeAmigable: "Omitida: esta placa ya quedó en paz y salvo hoy" }),
    ]);
    const boton = await screen.findByRole("button", { name: /Ejecución del/ });
    expect(within(boton).getByText("Omitida")).toBeInTheDocument();
    expect(screen.getByText("Omitida: esta placa ya quedó en paz y salvo hoy")).toBeInTheDocument();
  });
});

// Uso de ejemplo: una ejecución con NOTIFICACION y ESTADO_CUENTA muestra «Documentos del portal» bajo «Recibos» (HU14960).
describe("HU14960 — documentos del portal en la ejecución", () => {
  it("bloque «Documentos del portal» con título de nivel 5 bajo el h4 «Recibos»; el recibo de vigencia sigue aparte", async () => {
    montar([
      ejecucion({
        recibos: [
          { id: "R1", tipo: "VIGENCIA", periodos: ["2026"], estado: "GUARDADO", motivo: null },
          { id: "D1", tipo: "NOTIFICACION", periodos: ["2024"], estado: "GUARDADO", motivo: null },
          { id: "D2", tipo: "ESTADO_CUENTA", periodos: [], estado: "GUARDADO", motivo: null },
        ],
      }),
    ]);
    const bloque = await screen.findByRole("region", { name: "Documentos del portal" });
    expect(within(bloque).getByRole("heading", { level: 5, name: "Documentos del portal" })).toBeInTheDocument();
    expect(within(bloque).getByText("Notificación 2024")).toBeInTheDocument();
    expect(within(bloque).getByText("No es paz y salvo")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Descargar recibo: Recibo de vigencia 2026" })).toBeInTheDocument();
  });

  it("sin documentos del portal no aparece el bloque", async () => {
    montar([ejecucion()]);
    await screen.findByRole("button", { name: "Descargar recibo: Recibo de vigencia 2026" });
    expect(screen.queryByText("Documentos del portal")).toBeNull();
  });
});

describe("C4 — capa y error en el acordeón", () => {
  it("el mensaje del portal solo se ve en «Ver detalle técnico» del super admin", async () => {
    montar([ejecucion({ estado: "ERROR", resultadoStatus: "error", capa: "IMPUESTO", errorCodigo: "http_status", errorHttpStatus: 500, errorMensaje: "status 500 en el portal", mensajeAmigable: "El portal del departamento falló al responder. Puedes relanzar la placa.", vigencias: [], recibos: [] })], { esSuperAdmin: true });
    expect(await screen.findByText("El portal del departamento falló al responder. Puedes relanzar la placa.")).toBeInTheDocument();
    const tecnico = screen.getByText("Ver detalle técnico");
    expect(tecnico.closest("details")).not.toHaveAttribute("open");
    expect(screen.getByText(/status 500 en el portal/)).not.toBeVisible();
    expect(screen.getByText(/http_status · 500 · status 500 en el portal/)).toBeInTheDocument();
  });

  it("gestor y administrador no tienen el detalle técnico", async () => {
    montar([ejecucion({ estado: "ERROR", resultadoStatus: "error", capa: "IMPUESTO", errorCodigo: "http_status", errorMensaje: "status 500 en el portal", mensajeAmigable: "El portal del departamento falló al responder. Puedes relanzar la placa.", vigencias: [], recibos: [] })]);
    expect(await screen.findByText("El portal del departamento falló al responder. Puedes relanzar la placa.")).toBeInTheDocument();
    expect(screen.getByText("Ver detalle técnico no está para este rol. El código y la frase del portal quedan ocultos.")).toBeInTheDocument();
    expect(screen.queryByText("Ver detalle técnico")).toBeNull();
    expect(screen.queryByText(/status 500 en el portal/)).toBeNull();
  });

  it("parcial: «Exitosa» con el aviso «Faltó descargar un recibo»", async () => {
    montar([ejecucion({ parcial: true })]);
    const boton = await screen.findByRole("button", { name: /Ejecución del/ });
    expect(within(boton).getByText("Exitosa")).toBeInTheDocument();
    expect(screen.getByText("Faltó descargar un recibo")).toBeInTheDocument();
  });
});

describe("B7 — Liquidar ahora y Verificar pago", () => {
  it("última ejecución con deuda: «Verificar pago» abre una ejecución nueva «En curso»", async () => {
    let llamadas = 0;
    const fetchMock = fetchPorRuta([
      [
        EJECUCIONES,
        () =>
          Response.json(
            pagina(
              llamadas === 0
                ? [ejecucion()]
                : [ejecucion({ id: "E2", numero: 2, disparo: "LIQUIDAR_AHORA", estado: "ENVIADO", resultadoStatus: null, iniciadoEn: "2026-12-10T16:00:00Z", vigencias: [], recibos: [] }), ejecucion()],
            ),
          ),
      ],
      [
        LIQUIDAR,
        () => {
          llamadas += 1;
          return Response.json({ liquidacionId: "L2", itemId: "I2" }, { status: 201 });
        },
      ],
    ]);
    vi.stubGlobal("fetch", fetchMock);
    render(<DetallePlaca placa="ABC123" puedeLiquidar puedeVerPropietario puedeDescargar />);

    fireEvent.click(await screen.findByRole("button", { name: "Verificar pago" }));

    expect(await screen.findByText("Liquidación iniciada")).toBeInTheDocument();
    await waitFor(() => expect(screen.getAllByRole("button", { name: /Ejecución del/ })).toHaveLength(2));
    expect(within(screen.getAllByRole("button", { name: /Ejecución del/ })[0]).getByText("En curso")).toBeInTheDocument();
  });

  it("una ejecución que termina en paz y salvo: «Exitosa» con el resultado «Paz y salvo»; el botón dice «Liquidar ahora»", async () => {
    montar([ejecucion({ resultadoStatus: "paz_y_salvo", total: 0, vigencias: [] })]);
    const boton = await screen.findByRole("button", { name: /Ejecución del/ });
    expect(within(boton).getByText("Exitosa")).toBeInTheDocument();
    expect(within(boton).getByText("Paz y salvo")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Liquidar ahora" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Verificar pago" })).toBeNull();
  });

  it("sin permiso de liquidar no ve ninguno de los dos botones", async () => {
    montar([ejecucion()], { puedeLiquidar: false });
    await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(screen.queryByRole("button", { name: "Liquidar ahora" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Verificar pago" })).toBeNull();
  });
});

// 1.6.0: cada vigencia de la ejecución puede traer motivoNoLiquidable (texto del portal).
describe("proceso fiscal y total por confirmar en las vigencias de la ejecución", () => {
  it("no liquidable sin total: «Por confirmar»; columna «Proceso fiscal» con el motivo o «Ninguno»", async () => {
    montar([ejecucion({ vigencias: [vigencia("2023", { noLiquidable: true, totalAPagar: null, motivoNoLiquidable: "Proceso de cobro coactivo" }), vigencia("2024")] })]);
    const tabla = await screen.findByRole("table", { name: /Vigencias de la ejecución/ });
    const cabeceras = within(tabla).getAllByRole("columnheader").map((h) => h.textContent);
    expect(cabeceras).toContain("Proceso fiscal");
    const col = (n: string) => cabeceras.indexOf(n);
    const [, f2023, f2024] = within(tabla).getAllByRole("row");
    const celdas = (f: HTMLElement) => Array.from(f.children).map((c) => c.textContent);
    expect(celdas(f2023)[col("Total")]).toBe("Por confirmar");
    expect(celdas(f2023)[col("Proceso fiscal")]).toBe("Proceso de cobro coactivo");
    expect(celdas(f2024)[col("Proceso fiscal")]).toBe("Ninguno");
  });

  it("sin motivo en ninguna vigencia: sin columna «Proceso fiscal»", async () => {
    montar([ejecucion()]);
    const tabla = await screen.findByRole("table", { name: /Vigencias de la ejecución/ });
    expect(within(tabla).queryByRole("columnheader", { name: "Proceso fiscal" })).toBeNull();
  });
});

// 1.6.0: cada vigencia trae procesosFiscales (contrato del webhook §4.2.1); manda sobre motivoNoLiquidable en la columna.
const proceso = (n: number, parcial: Record<string, unknown> = {}) => ({ codigo: `PF-${n}`, descripcion: `Proceso ${n}`, estado: "Abierto", resolucion: `R-${n}`, ...parcial });

describe("procesos fiscales en las vigencias de la ejecución", () => {
  const celdaProceso = async (periodo: string) => {
    const tabla = await screen.findByRole("table", { name: /Vigencias de la ejecución/ });
    const cabeceras = within(tabla).getAllByRole("columnheader").map((h) => h.textContent);
    const fila = within(tabla).getAllByRole("row").find((f) => f.firstElementChild?.textContent === periodo)!;
    return { tabla, cabeceras, fila, celda: fila.children[cabeceras.indexOf("Proceso fiscal")] as HTMLElement, total: fila.children[cabeceras.indexOf("Total")] as HTMLElement };
  };

  it("con procesos y sin motivo: columna «Proceso fiscal» con descripción y detalle; liquidable sin total → «Por confirmar»", async () => {
    montar([
      ejecucion({
        vigencias: [vigencia("2023", { totalAPagar: null, procesosFiscales: [proceso(1, { resolucion: null })] }), vigencia("2024", { procesosFiscales: [] })],
      }),
    ]);
    const { cabeceras, celda, total } = await celdaProceso("2023");
    expect(cabeceras).toContain("Proceso fiscal");
    const [item] = within(celda).getAllByRole("listitem");
    expect(within(item).getByText("Proceso 1")).toBeInTheDocument();
    expect(within(item).getByText("Estado: Abierto · Código: PF-1")).toBeInTheDocument();
    expect(total).toHaveTextContent("Por confirmar");
    expect((await celdaProceso("2024")).celda).toHaveTextContent("Ninguno");
  });

  it("sin procesos pero con motivo: el motivo; null liquidable sin procesos ni motivo sigue «Sin dato»", async () => {
    montar([
      ejecucion({
        vigencias: [vigencia("2023", { procesosFiscales: [], motivoNoLiquidable: "Proceso de cobro coactivo", noLiquidable: true }), vigencia("2024", { totalAPagar: null, procesosFiscales: [] })],
      }),
    ]);
    expect((await celdaProceso("2023")).celda).toHaveTextContent("Proceso de cobro coactivo");
    expect((await celdaProceso("2024")).total).toHaveTextContent("Sin dato");
  });

  it("más de 3 procesos: los 3 primeros y «Ver 2 más» (aria-expanded) despliega el resto", async () => {
    montar([ejecucion({ vigencias: [vigencia("2020", { procesosFiscales: [1, 2, 3, 4, 5].map((n) => proceso(n)) })] })]);
    const { celda } = await celdaProceso("2020");
    expect(within(celda).getAllByRole("listitem")).toHaveLength(3);
    expect(within(celda).queryByText("Proceso 4")).toBeNull();
    const boton = within(celda).getByRole("button", { name: "Ver 2 más" });
    expect(boton).toHaveAttribute("aria-expanded", "false");
    fireEvent.click(boton);
    expect(within(celda).getAllByRole("listitem")).toHaveLength(5);
    expect(within(celda).getByText("Proceso 5")).toBeInTheDocument();
    const menos = within(celda).getByRole("button", { name: "Ver menos" });
    expect(menos).toHaveAttribute("aria-expanded", "true");
    expect(boton.getAttribute("aria-controls")).toBeTruthy();
    expect(document.getElementById(boton.getAttribute("aria-controls")!)).toBe(within(celda).getByRole("list"));
  });

  it("el texto del portal se pinta como texto, nunca como HTML", async () => {
    montar([ejecucion({ vigencias: [vigencia("2023", { procesosFiscales: [proceso(1, { descripcion: "<b>Cobro</b>", estado: "<img src=x>" })] })] })]);
    const { celda } = await celdaProceso("2023");
    expect(celda.querySelector("b, img")).toBeNull();
    expect(within(celda).getByText("<b>Cobro</b>")).toBeInTheDocument();
    expect(within(celda).getByText("Estado: <img src=x> · Resolución: R-1 · Código: PF-1")).toBeInTheDocument();
  });

  it("un proceso sin descripción dice «Sin descripción»", async () => {
    montar([ejecucion({ vigencias: [vigencia("2023", { procesosFiscales: [proceso(1, { descripcion: null })] })] })]);
    expect(within((await celdaProceso("2023")).celda).getByText("Sin descripción")).toBeInTheDocument();
  });
});

describe("B13 — señales en el detalle", () => {
  it("alertas por vigencia y resumen de la cabecera", async () => {
    montar([
      ejecucion({
        vigencias: [
          vigencia("2025", { vencimiento: "2026-11-30", senales: [{ tipo: "VENCIDA" }] }),
          vigencia("2026", { senales: [{ tipo: "RECIBO_POR_VENCER", dias: 10 }] }),
        ],
      }),
    ]);
    expect(await screen.findByText("1 vigencia vencida · 1 recibo vence en 10 días")).toBeInTheDocument();
    const tabla = screen.getByRole("table", { name: /Vigencias de la ejecución/ });
    const [, f2025, f2026] = within(tabla).getAllByRole("row");
    expect(within(f2025).getByText("Vencida")).toBeInTheDocument();
    expect(within(f2026).getByText("Recibo por vencer · 10 días")).toBeInTheDocument();
  });

  it("cobro coactivo y franja de cambio de propietario sin nombre ni documento", async () => {
    montar([
      ejecucion({ id: "E2", numero: 2, cambioPropietario: true, iniciadoEn: "2026-12-09T15:00:00Z", vigencias: [vigencia("2024", { totalAPagar: null, senales: [{ tipo: "COACTIVO_O_EMBARGO", origen: "period_not_liquidable" }] })] }),
      ejecucion({ id: "E1", iniciadoEn: "2026-12-01T15:00:00Z" }),
    ]);
    expect(await screen.findByText("Deuda sin cuantificar — posible cobro coactivo, bloqueo o acuerdo de pago")).toBeInTheDocument();
    const franja = screen.getByRole("note");
    expect(franja).toHaveTextContent("Cambió el propietario");
    expect(franja.textContent).toBe("Cambió el propietario");
  });

  it("deuda que cambió e indeterminada", async () => {
    montar([
      ejecucion({
        vigencias: [vigencia("2026", { senales: [{ tipo: "DEUDA_CAMBIO" }] }), vigencia("2019", { senales: [{ tipo: "INDETERMINADA" }] })],
      }),
    ]);
    expect(await screen.findByText("La deuda cambió")).toBeInTheDocument();
    expect(screen.getByText("Indeterminada: prescripción probable")).toBeInTheDocument();
  });

  it("departamento sin fecha límite: «El portal no informa fecha límite» y ningún chip de vencida ni por vencer", async () => {
    montar([ejecucion({ departamento: { codigo: "52", nombre: "Nariño" }, vigencias: [vigencia("2026", { vencimiento: null, senales: [{ tipo: "SIN_FECHA_LIMITE" }] })] })]);
    expect(await screen.findByText("El portal no informa fecha límite")).toBeInTheDocument();
    expect(screen.queryByText("Vencida")).toBeNull();
    expect(screen.queryByText(/Recibo por vencer/)).toBeNull();
  });
});

describe("C8 — visor del RUNT completo", () => {
  const CUERPO = {
    secciones: {
      "Información general": { clase: "AUTOMOVIL", combustible: "GASOLINA", fechaMatricula: "2020-01-15" },
      SOAT: { vigente: true },
      RTM: { vigente: false },
      Propietarios: [{ nombre: "Propietario Demo", documento: "CC 0000000" }],
    },
  };

  it("ver el RUNT completo: secciones y aviso de Ley 1581, sin descarga ni exportación", async () => {
    montar([ejecucion()], {}, [[RUNT, () => Response.json(CUERPO)]]);
    fireEvent.click(await screen.findByRole("button", { name: "Ver respuesta RUNT completa" }));
    const dialogo = await screen.findByRole("dialog", { name: "Respuesta RUNT completa" });
    expect(await within(dialogo).findByText("AUTOMOVIL")).toBeInTheDocument();
    expect(within(dialogo).getByText("GASOLINA")).toBeInTheDocument();
    expect(within(dialogo).getByText("2020-01-15")).toBeInTheDocument();
    for (const s of ["Información general", "SOAT", "RTM", "Propietarios"]) expect(within(dialogo).getByRole("button", { name: s })).toBeInTheDocument();
    expect(within(dialogo).getByText(/Ley 1581 de 2012/)).toBeInTheDocument();
    expect(within(dialogo).queryByRole("button", { name: /Descargar|Exportar/ })).toBeNull();
    expect(within(dialogo).queryByRole("link", { name: /Descargar|Exportar/ })).toBeNull();
  });

  it("sin cuerpo: el texto de no disponible", async () => {
    montar([ejecucion()], {}, [[RUNT, () => Response.json({ disponible: false, cuerpo: null })]]);
    fireEvent.click(await screen.findByRole("button", { name: "Ver respuesta RUNT completa" }));
    expect(await screen.findByText("La respuesta completa del RUNT no está disponible para esta ejecución")).toBeInTheDocument();
  });

  it("sin permiso de ver al propietario no ve el botón", async () => {
    montar([ejecucion()], { puedeVerPropietario: false });
    await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(screen.queryByRole("button", { name: "Ver respuesta RUNT completa" })).toBeNull();
  });

  it("bandera apagada (QA y PDN mientras G-12 no esté resuelto): el botón no aparece", async () => {
    montar([ejecucion()], {}, [], false);
    await screen.findAllByRole("button", { name: /Ejecución del/ });
    expect(screen.queryByRole("button", { name: "Ver respuesta RUNT completa" })).toBeNull();
  });
});
