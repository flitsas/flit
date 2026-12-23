import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup as cleanupPdf, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { DetalleItem } from "@/components/liquidaciones/DetalleItem";
import { detalle, errorRegla, fetchPorRuta, periodo } from "./fixtures";

// Uso de ejemplo: <DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin={false} /> en
// /liquidaciones/L/items/I. Muestra la placa con su propietario (sin dirección, correo ni teléfono), los totales y las
// vigencias (un monto null dice «Sin dato», un 0 dice «$ 0»: F2b-CF7), las observaciones del proveedor (nunca
// `validations[].sent`), el error clasificado, los recibos con «Descargar recibo» por el proxy BFF y «Relanzar».

const push = vi.fn();
let busqueda = new URLSearchParams();
vi.mock("next/navigation", () => ({
  usePathname: () => "/liquidaciones/L/items/I",
  useRouter: () => ({ replace: vi.fn(), push, refresh: vi.fn() }),
  useSearchParams: () => busqueda,
  notFound: () => {
    throw new Error("NEXT_NOT_FOUND");
  },
}));

const RUTA_ITEM = /^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items\/I(\?|$)/;

function montar(cuerpo: unknown, props: Partial<Parameters<typeof DetalleItem>[0]> = {}, extra: Parameters<typeof fetchPorRuta>[0] = []) {
  const fetchMock = fetchPorRuta([[RUTA_ITEM, () => Response.json(cuerpo)], ...extra]);
  vi.stubGlobal("fetch", fetchMock);
  render(<DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin={false} {...props} />);
  return fetchMock;
}

beforeEach(() => {
  push.mockReset();
  busqueda = new URLSearchParams();
});
afterEach(() => vi.unstubAllGlobals());

describe("DetalleItem — montos (F2b-CF7: null ≠ 0)", () => {
  it("total null dice «Sin dato»; en las vigencias el 0 es «$ 0» y el null «Sin dato»", async () => {
    montar(detalle({ totalAPagar: null, periodos: [periodo({ impuesto: 0, sancion: null })] }));

    const totales = await screen.findByRole("region", { name: "Totales" });
    expect(within(totales).getByText("Total a pagar").nextElementSibling).toHaveTextContent("Sin dato");
    const tabla = screen.getByRole("table", { name: "Vigencias" });
    const fila = within(tabla).getAllByRole("row")[1];
    expect(within(fila).getByText("$ 0")).toBeInTheDocument();
    expect(within(fila).getAllByText("Sin dato").length).toBeGreaterThanOrEqual(2);
    expect(within(tabla).queryByText("$ 0,00")).toBeNull();
  });

  it("un período no liquidable lleva el literal del contrato", async () => {
    montar(detalle({ periodos: [periodo({ noLiquidable: true, totalAPagar: null })] }));
    expect(await screen.findByText("El portal no permite liquidar esta vigencia")).toBeInTheDocument();
  });

  // 1.6.0: motivo del portal por vigencia no liquidable («proceso fiscal») y total «Por confirmar».
  it("no liquidable sin total: «Por confirmar» en vez de «Sin dato»; columna «Proceso fiscal» con el motivo o «Ninguno»", async () => {
    montar(
      detalle({
        periodos: [periodo({ periodo: "2023", noLiquidable: true, totalAPagar: null, motivoNoLiquidable: "Proceso de cobro coactivo" }), periodo({ periodo: "2024" })],
      }),
    );
    const tabla = await screen.findByRole("table", { name: "Vigencias" });
    expect(within(tabla).getByRole("columnheader", { name: "Proceso fiscal" })).toBeInTheDocument();
    const [, f2023, f2024] = within(tabla).getAllByRole("row");
    expect(within(f2023).getByText((_, el) => el?.getAttribute("data-label") === "Total a pagar")).toHaveTextContent("Por confirmar");
    expect(within(f2023).getByText((_, el) => el?.getAttribute("data-label") === "Proceso fiscal")).toHaveTextContent("Proceso de cobro coactivo");
    expect(within(f2024).getByText((_, el) => el?.getAttribute("data-label") === "Proceso fiscal")).toHaveTextContent("Ninguno");
  });

  it("sin motivo en ninguna vigencia: no hay columna «Proceso fiscal»; un null liquidable sigue «Sin dato»", async () => {
    montar(detalle({ periodos: [periodo({ totalAPagar: null })] }));
    const tabla = await screen.findByRole("table", { name: "Vigencias" });
    expect(within(tabla).queryByRole("columnheader", { name: "Proceso fiscal" })).toBeNull();
    expect(within(tabla).getAllByRole("row")[1].querySelector("[data-label='Total a pagar']")).toHaveTextContent("Sin dato");
  });

  // 1.6.0: procesosFiscales por vigencia (contrato del webhook §4.2.1); el backend viejo no los manda.
  it("con procesos fiscales: columna «Proceso fiscal» con la lista; null sin no liquidable → «Por confirmar»", async () => {
    const pf = (n: number) => ({ codigo: `PF-${n}`, descripcion: `Proceso ${n}`, estado: n === 1 ? "Abierto" : null, resolucion: null });
    montar(detalle({ periodos: [periodo({ periodo: "2020", totalAPagar: null, procesosFiscales: [1, 2, 3, 4].map(pf) }), periodo({ periodo: "2024" })] }));
    const tabla = await screen.findByRole("table", { name: "Vigencias" });
    expect(within(tabla).getByRole("columnheader", { name: "Proceso fiscal" })).toBeInTheDocument();
    const [, f2020, f2024] = within(tabla).getAllByRole("row");
    expect(f2020.querySelector("[data-label='Total a pagar']")).toHaveTextContent("Por confirmar");
    const celda = f2020.querySelector("[data-label='Proceso fiscal']") as HTMLElement;
    expect(within(celda).getAllByRole("listitem")).toHaveLength(3);
    expect(within(celda).getByText("Estado: Abierto · Código: PF-1")).toBeInTheDocument();
    const boton = within(celda).getByRole("button", { name: "Ver 1 más" });
    expect(boton).toHaveAttribute("aria-expanded", "false");
    fireEvent.click(boton);
    expect(within(celda).getAllByRole("listitem")).toHaveLength(4);
    expect(within(celda).getByRole("button", { name: "Ver menos" })).toHaveAttribute("aria-expanded", "true");
    expect(f2024.querySelector("[data-label='Proceso fiscal']")).toHaveTextContent("Ninguno");
  });

  it("texto del portal en un proceso fiscal: se pinta como texto, nunca como HTML", async () => {
    montar(detalle({ periodos: [periodo({ procesosFiscales: [{ codigo: null, descripcion: "<script>x</script>", estado: null, resolucion: null }] })] }));
    const tabla = await screen.findByRole("table", { name: "Vigencias" });
    const celda = tabla.querySelector("[data-label='Proceso fiscal']") as HTMLElement;
    expect(celda.querySelector("script")).toBeNull();
    expect(within(celda).getByText("<script>x</script>")).toBeInTheDocument();
  });

  it("sin vigencias: «Sin vigencias pendientes»", async () => {
    montar(detalle({ periodos: [] }));
    expect(await screen.findByText("Sin vigencias pendientes")).toBeInTheDocument();
  });
});

describe("DetalleItem — propietario, observaciones y PII", () => {
  it("propietario y documento completos (DA-7=b), sin pintar validations[].sent", async () => {
    montar(
      detalle({
        resultado: {
          warnings: [{ code: "period_not_liquidable", message: "Vigencia 2019 no liquidable" }],
          validations: [{ field: "owner_name", message: "El nombre no coincide", sent: "Dato Enviado Secreto", portal: "otro" }],
          file_errors: [{ fileId: "f-1", message: "No se pudo generar el PDF" }],
        },
      }),
    );

    expect(await screen.findByText("Propietario Demo")).toBeInTheDocument();
    expect(screen.getByText("CC 0000000")).toBeInTheDocument();
    expect(screen.getByText("Cundinamarca")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Observaciones del proveedor" }));
    expect(screen.getByText("Vigencia 2019 no liquidable")).toBeInTheDocument();
    expect(screen.getByText(/El nombre no coincide/)).toBeInTheDocument();
    expect(screen.getByText("No se pudo generar el PDF")).toBeInTheDocument();
    expect(screen.queryByText(/Dato Enviado Secreto/)).toBeNull();
  });

  it("sin observaciones, la tarjeta no se pinta", async () => {
    montar(detalle({ resultado: null }));
    await screen.findByText("Propietario Demo");
    expect(screen.queryByRole("button", { name: "Observaciones del proveedor" })).toBeNull();
  });
});

describe("DetalleItem — estado y relanzar", () => {
  it("error reintentable: aviso con la clase del contrato y «Relanzar» solo con permiso", async () => {
    montar(detalle({ estado: "ERROR", errorClase: "REINTENTABLE", errorCodigo: "PROVIDER_TIMEOUT", resultadoStatus: "error", totalAPagar: null }));
    expect(await screen.findByText("Reintentable como nueva consulta")).toBeInTheDocument();
    expect(screen.getByRole("status", { name: "Estado: Con error" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Relanzar" })).toBeInTheDocument();
    // El código solo lo ve el Super Admin.
    expect(screen.queryByText(/PROVIDER_TIMEOUT/)).toBeNull();
  });

  it("sin impuestos.liquidaciones.crear no hay «Relanzar» en el DOM; el SA ve el código", async () => {
    // El Super Admin lee con ?empresa (regla del backend 1.1.0).
    busqueda = new URLSearchParams("empresa=e-9");
    montar(detalle({ estado: "INCIERTO_REQUIERE_DECISION", errorCodigo: "X_CODE" }), { puedeRelanzar: false, esSuperAdmin: true });
    await screen.findByRole("status", { name: "Estado: Incierto — requiere decisión" });
    expect(screen.queryByRole("button", { name: "Relanzar" })).toBeNull();
    expect(screen.getByText("Código: X_CODE")).toBeInTheDocument();
  });

  it("datos incompletos: nombra el campo faltante con la etiqueta del contrato", async () => {
    montar(detalle({ estado: "DATOS_INCOMPLETOS", campoFaltante: "OwnerEmail", resultadoStatus: null, totalAPagar: null, periodos: [] }));
    expect(await screen.findByText("Faltan datos del RUNT para liquidar: Correo del propietario.")).toBeInTheDocument();
  });

  it("paz y salvo exitoso: chip «Paz y salvo»; marcas parcial y posible duplicado con texto", async () => {
    montar(detalle({ resultadoStatus: "paz_y_salvo", parcial: true, posibleDuplicado: true }));
    expect(await screen.findByRole("status", { name: "Estado: Paz y salvo" })).toBeInTheDocument();
    expect(screen.getAllByText("Parcial").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Posible duplicado").length).toBeGreaterThan(0);
  });
});

describe("DetalleItem — mensajes propios por código, placa no inscrita y relanzables", () => {
  const NO_INSCRITA = "EviewDetailVehicles: La placa ingresada no se encuentra inscrita en nuestra base de datos.";
  const ERROR = { estado: "ERROR", resultadoStatus: "error", totalAPagar: null, periodos: [] };
  /** Párrafo del título del aviso: el InlineAlert pinta su color con el token del tono. */
  const tonoDelTitulo = (titulo: HTMLElement) => titulo.getAttribute("style") ?? "";

  it("source_inactive sin errorMensaje: el texto propio con el departamento, no el respaldo genérico", async () => {
    montar(detalle({ ...ERROR, errorClase: "REINTENTABLE", errorCodigo: "source_inactive", errorMensaje: null, departamento: { codigo: "15", nombre: "Boyacá" } }));
    expect(
      await screen.findByText("El proveedor tiene deshabilitado temporalmente el departamento de Boyacá. Puedes relanzar la placa más tarde."),
    ).toBeInTheDocument();
    expect(screen.queryByText("El proveedor no pudo liquidar esta placa.")).toBeNull();
    expect(screen.getByRole("button", { name: "Relanzar" })).toBeInTheDocument();
  });

  it("placa no inscrita: aviso warning «Errores encontrados», cuerpo ajustado, chip en advertencia y «Relanzar» con permiso", async () => {
    montar(detalle({ ...ERROR, errorClase: "DEPENDE", errorCodigo: "portal_rejected", errorMensaje: NO_INSCRITA }));
    const titulo = await screen.findByText("Errores encontrados");
    expect(tonoDelTitulo(titulo)).toContain("--badge-warning-fg");
    expect(
      screen.getByText("EviewDetailVehicles: La placa ingresada no se encuentra inscrita en nuestra base de datos o no tiene vigencias pendientes."),
    ).toBeInTheDocument();
    expect(screen.queryByText("Depende del mensaje")).toBeNull();
    expect(screen.getByRole("status", { name: "Estado: Con novedad" })).toHaveAttribute("data-tono", "warning");
    expect(screen.getByRole("button", { name: "Relanzar" })).toBeInTheDocument();
  });

  it("placa no inscrita sin permiso: sin «Relanzar»", async () => {
    montar(detalle({ ...ERROR, errorClase: "DEPENDE", errorCodigo: "portal_rejected", errorMensaje: NO_INSCRITA }), { puedeRelanzar: false });
    await screen.findByText("Errores encontrados");
    expect(screen.queryByRole("button", { name: "Relanzar" })).toBeNull();
  });

  it("DATOS_INCOMPLETOS: mantiene el aviso y ofrece «Relanzar»", async () => {
    montar(detalle({ estado: "DATOS_INCOMPLETOS", campoFaltante: "OwnerEmail", resultadoStatus: null, totalAPagar: null, periodos: [] }));
    expect(await screen.findByText("Faltan datos del RUNT para liquidar: Correo del propietario.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Relanzar" })).toBeInTheDocument();
  });

  it("portal_rejected con otro mensaje: sigue en error, con el mensaje del proveedor y sin «Relanzar»", async () => {
    montar(detalle({ ...ERROR, errorClase: "DEPENDE", errorCodigo: "portal_rejected", errorMensaje: "El documento del propietario no coincide." }));
    const titulo = await screen.findByText("Depende del mensaje");
    expect(tonoDelTitulo(titulo)).toContain("--badge-danger-fg");
    expect(screen.getByText("El documento del propietario no coincide.")).toBeInTheDocument();
    expect(screen.queryByText("Errores encontrados")).toBeNull();
    expect(screen.getByRole("status", { name: "Estado: Con error" })).toHaveAttribute("data-tono", "danger");
    expect(screen.queryByRole("button", { name: "Relanzar" })).toBeNull();
  });
});

describe("DetalleItem — recibos por el proxy BFF", () => {
  const RECIBOS = [
    { id: "R-1", tipo: "VIGENCIA", periodos: ["2025"], estado: "GUARDADO", motivo: null, razon: null },
    { id: "R-2", tipo: "CONSOLIDADO", periodos: [], estado: "SIN_ARCHIVO", motivo: "SIN_FILE_ID", razon: "el portal no generó recibo" },
  ];

  it("«Descargar recibo» pide el PDF al BFF con ?empresa= y lo entrega como descarga", async () => {
    busqueda = new URLSearchParams("empresa=e-9");
    const crear = vi.fn(() => "blob:x");
    vi.stubGlobal("URL", Object.assign(globalThis.URL, { createObjectURL: crear, revokeObjectURL: vi.fn() }));
    const fetchMock = montar(detalle({ recibos: RECIBOS }), {}, [
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items\/I\/recibos\/R-1\?empresa=e-9$/, () => new Response(new Blob(["%PDF"]), { status: 200, headers: { "Content-Type": "application/pdf" } })],
    ]);

    const boton = await screen.findByRole("button", { name: "Descargar recibo: Recibo de vigencia 2025" });
    fireEvent.click(boton);

    await waitFor(() => expect(crear).toHaveBeenCalled());
    expect(fetchMock.mock.calls.some(([u]) => String(u).includes("/recibos/R-1?empresa=e-9"))).toBe(true);
    expect(screen.getByText("Sin recibo: el portal no generó recibo")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Recibo consolidado/ })).toBeNull();
  });

  it("409 RECIBO_NO_DISPONIBLE: el literal del contrato bajo el botón con role=alert", async () => {
    montar(detalle({ recibos: RECIBOS }), {}, [[/recibos\/R-1/, () => errorRegla(409, "RECIBO_NO_DISPONIBLE", "El recibo no está disponible.")]]);
    fireEvent.click(await screen.findByRole("button", { name: "Descargar recibo: Recibo de vigencia 2025" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("El recibo no está disponible.");
  });

  it("sin impuestos.recibos.descargar solo se ve el estado del recibo", async () => {
    montar(detalle({ recibos: RECIBOS }), { puedeDescargar: false });
    expect(await screen.findByText("Disponible")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Descargar recibo/ })).toBeNull();
  });

  it("sin recibos: «Esta liquidación no tiene recibos.»", async () => {
    montar(detalle({ recibos: [] }));
    expect(await screen.findByText("Esta liquidación no tiene recibos.")).toBeInTheDocument();
  });

  it("paz y salvo sin PDF: dice que está al día y el portal no entregó documento", async () => {
    montar(detalle({ estado: "EXITOSO", resultadoStatus: "paz_y_salvo", recibos: [], periodos: [], totalAPagar: 0 }));
    expect(await screen.findByText("Al día. El portal no entregó documento de paz y salvo.")).toBeInTheDocument();
    expect(screen.queryByText("Esta liquidación no tiene recibos.")).toBeNull();
  });
});

// Uso de ejemplo: un ítem con HISTORIAL_PAGOS, ESTADO_CUENTA, NOTIFICACION y CONSTANCIA_CONSULTA muestra, aparte de los
// recibos de pago, el bloque «Documentos del portal» con sus aclaraciones (HU14960, impuestos.v1 1.8.0).
describe("HU14960 — documentos del portal y constancia de consulta", () => {
  const PORTAL = [
    { id: "R-1", tipo: "VIGENCIA", periodos: ["2025"], estado: "GUARDADO", motivo: null, razon: null },
    { id: "D-1", tipo: "HISTORIAL_PAGOS", periodos: [], estado: "GUARDADO", motivo: null, razon: null },
    { id: "D-2", tipo: "ESTADO_CUENTA", periodos: [], estado: "GUARDADO", motivo: null, razon: null },
    { id: "D-3", tipo: "NOTIFICACION", periodos: ["2024"], estado: "GUARDADO", motivo: null, razon: null },
    { id: "D-4", tipo: "CONSTANCIA_CONSULTA", periodos: [], estado: "GUARDADO", motivo: null, razon: null },
  ];

  it("los 4 tipos nuevos van en «Documentos del portal», aparte de los recibos, con etiquetas y aclaraciones", async () => {
    montar(detalle({ recibos: PORTAL }));
    const bloque = await screen.findByRole("region", { name: "Documentos del portal" });
    expect(within(bloque).getByText("Historial de pagos")).toBeInTheDocument();
    expect(within(bloque).getByText("Estado de cuenta")).toBeInTheDocument();
    expect(within(bloque).getByText("No es paz y salvo")).toBeInTheDocument();
    expect(within(bloque).getByText("Notificación 2024")).toBeInTheDocument();
    expect(within(bloque).getByText("Constancia de consulta (no es un documento oficial)")).toBeInTheDocument();
    expect(within(bloque).queryByText("Recibo de vigencia 2025")).toBeNull();
    expect(within(bloque).getAllByRole("button", { name: /^Descargar recibo: / })).toHaveLength(4);
    // El recibo de pago sigue en su lista, fuera del bloque.
    expect(screen.getByRole("button", { name: "Descargar recibo: Recibo de vigencia 2025" })).toBeInTheDocument();
  });

  it("estado de cuenta y constancia nunca se rotulan «Paz y salvo»", async () => {
    montar(detalle({ recibos: PORTAL }));
    await screen.findByRole("region", { name: "Documentos del portal" });
    expect(screen.queryByText("Paz y salvo")).toBeNull();
    expect(screen.queryByText("Al día. El portal no entregó documento de paz y salvo.")).toBeNull();
  });

  it("solo documentos del portal: los recibos dicen lo mismo que sin recibos (la constancia no acredita la vigencia)", async () => {
    montar(detalle({ estado: "EXITOSO", resultadoStatus: "con_deuda", recibos: PORTAL.slice(1) }));
    await screen.findByRole("region", { name: "Documentos del portal" });
    expect(screen.getByText("Esta liquidación no tiene recibos.")).toBeInTheDocument();
  });

  it("un ítem sin los tipos nuevos se ve como antes: sin el bloque", async () => {
    montar(detalle({ recibos: [{ id: "R-1", tipo: "VIGENCIA", periodos: ["2025"], estado: "GUARDADO", motivo: null, razon: null }] }));
    expect(await screen.findByRole("button", { name: "Descargar recibo: Recibo de vigencia 2025" })).toBeInTheDocument();
    expect(screen.queryByText("Documentos del portal")).toBeNull();
  });
});

describe("DetalleItem — cargando y error", () => {
  it("cargando: «Cargando la placa…»", () => {
    vi.stubGlobal("fetch", vi.fn(() => new Promise<Response>(() => {})));
    render(<DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin={false} />);
    expect(screen.getByRole("status", { name: "Cargando la placa…" })).toBeInTheDocument();
  });

  it("error: «No se pudo cargar la placa» + Reintentar", async () => {
    let n = 0;
    vi.stubGlobal("fetch", fetchPorRuta([[RUTA_ITEM, () => (++n === 1 ? new Response("", { status: 500 }) : Response.json(detalle()))]]));
    render(<DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin={false} />);
    expect(await screen.findByText("No se pudo cargar la placa")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Propietario Demo")).toBeInTheDocument();
  });
});

describe("DetalleItem — contrato 1.1.0 (delta 5: secretaría)", () => {
  const secretariaDe = () => within(screen.getByRole("region", { name: "Vehículo y propietario" })).getByText("Secretaría").nextElementSibling;

  it("con nombre y ciudad muestra ambos", async () => {
    montar(detalle({ secretaria: { nombre: "Secretaría Demo", ciudad: "Ciudad Demo" } }));
    await screen.findByText("Propietario Demo");
    expect(secretariaDe()).toHaveTextContent("Secretaría Demo, Ciudad Demo");
  });

  it("con nombre null (lo que hoy devuelve el backend) muestra solo la ciudad", async () => {
    montar(detalle({ secretaria: { nombre: null, ciudad: "Ciudad Demo" } }));
    await screen.findByText("Propietario Demo");
    expect(secretariaDe()).toHaveTextContent(/^Ciudad Demo$/);
  });

  it("sin secretaría (null) dice «Sin dato»", async () => {
    montar(detalle({ secretaria: null }));
    await screen.findByText("Propietario Demo");
    expect(secretariaDe()).toHaveTextContent("Sin dato");
  });
});

describe("DetalleItem — Super Admin y ?empresa", () => {
  it("el Super Admin sin compañía no pide nada y ve «Elige una compañía.»", () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
    render(<DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin />);
    expect(screen.getByText("Elige una compañía.")).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("el Super Admin con compañía la envía al pedir la placa", async () => {
    busqueda = new URLSearchParams("empresa=e-9");
    const fetchMock = montar(detalle(), { esSuperAdmin: true }, [[/^GET \/api\/v1\/impuestos\/liquidaciones\/L\?/, () => Response.json({})]]);
    await screen.findByText("Propietario Demo");
    const pedida = fetchMock.mock.calls.map(([u]) => new URL(String(u), "http://app")).find((u) => u.pathname.endsWith("/items/I"));
    expect(pedida?.searchParams.get("empresa")).toBe("e-9");
  });

  it("un 404 EMPRESA_NO_ENCONTRADA va en línea con su literal, no a la 404", async () => {
    busqueda = new URLSearchParams("empresa=e-9");
    vi.stubGlobal("fetch", fetchPorRuta([[/liquidaciones\/L/, () => errorRegla(404, "EMPRESA_NO_ENCONTRADA", "detalle interno")]]));
    render(<DetalleItem liquidacionId="L" itemId="I" puedeRelanzar puedeDescargar esSuperAdmin />);
    expect(await screen.findByText("No se pudo cargar la placa")).toBeInTheDocument();
    expect(screen.getByText("La compañía no existe o no tiene Impuestos.")).toBeInTheDocument();
  });
});

describe("DetalleItem — contrato 1.2.0: «Ver la original» (relanzadoDesdeLiquidacionId, H-17)", () => {
  const RELANZADO = { posibleDuplicado: true, relanzadoDesde: "I-0", relanzadoDesdeItemId: "I-0", relanzadoDesdeLiquidacionId: "L-0" };

  it("con los dos ids, el aviso de posible duplicado enlaza al ítem original", async () => {
    montar(detalle(RELANZADO));
    const texto = await screen.findByText(/Esta liquidación es un relanzamiento: puede estar duplicada en el proveedor\./);
    const enlace = screen.getByRole("link", { name: "Ver la original" });
    expect(enlace).toHaveAttribute("href", "/liquidaciones/L-0/items/I-0");
    // El enlace va dentro del mismo aviso que el texto del posible duplicado.
    expect(texto.closest("div")?.contains(enlace) || texto.contains(enlace)).toBe(true);
  });

  it("el Super Admin conserva ?empresa en el enlace", async () => {
    busqueda = new URLSearchParams("empresa=e-9");
    montar(detalle(RELANZADO), { esSuperAdmin: true }, [[/^GET \/api\/v1\/impuestos\/liquidaciones\/L\?/, () => Response.json({})]]);
    expect(await screen.findByRole("link", { name: "Ver la original" })).toHaveAttribute("href", "/liquidaciones/L-0/items/I-0?empresa=e-9");
  });

  it("los ids van codificados en la ruta", async () => {
    montar(detalle({ ...RELANZADO, relanzadoDesdeLiquidacionId: "L 0", relanzadoDesdeItemId: "I/0" }));
    expect(await screen.findByRole("link", { name: "Ver la original" })).toHaveAttribute("href", "/liquidaciones/L%200/items/I%2F0");
  });

  it.each([
    ["relanzadoDesdeLiquidacionId null", { relanzadoDesdeLiquidacionId: null }],
    ["relanzadoDesdeItemId null", { relanzadoDesdeItemId: null }],
    ["sin relanzadoDesdeLiquidacionId (respuesta 1.1.0)", { relanzadoDesdeLiquidacionId: undefined }],
  ])("%s: el aviso sigue y no hay enlace", async (_caso, cambio) => {
    montar(detalle({ ...RELANZADO, ...cambio }));
    expect(await screen.findByText(/Esta liquidación es un relanzamiento: puede estar duplicada en el proveedor\./)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Ver la original" })).toBeNull();
  });
});

describe("DetalleItem — contrato 1.3.0: NO_APLICA, intentos y relanzar en el mismo registro", () => {
  const LOTE = /^GET \/api\/v1\/impuestos\/liquidaciones\/L(\?|$)/;
  const NO_APLICA = {
    estado: "NO_APLICA",
    errorCodigo: "servicio_publico",
    errorMensaje: "El RUNT reporta el vehículo como de servicio público. Los vehículos de servicio público no pagan impuesto vehicular.",
    resultadoStatus: null,
    totalAPagar: null,
    periodos: [],
  };
  const INTENTOS = [
    {
      numero: 2,
      estado: "ERROR",
      errorCodigo: "timeout",
      errorMensaje: null,
      totalAPagar: null,
      registradoEn: "2026-11-25T15:30:00Z",
      relanzadoPor: "Usuaria Demo",
    },
    {
      numero: 1,
      estado: "INCIERTO_REQUIERE_DECISION",
      errorCodigo: null,
      errorMensaje: null,
      totalAPagar: 0,
      registradoEn: "2026-11-24T19:05:00Z",
      relanzadoPor: null,
    },
  ];

  it("NO_APLICA: aviso informativo «No aplica» con el cuerpo acordado, chip «No aplica» con su ayuda y sin «Relanzar»", async () => {
    montar(detalle({ ...NO_APLICA, numeroIntento: 1, intentos: [] }));
    expect(await screen.findByText("No aplica", { selector: "p" })).toBeInTheDocument();
    expect(
      screen.getByText(
        "El RUNT reporta el vehículo como de servicio público. Los vehículos de servicio público no pagan impuesto vehicular, por eso no se consultó al proveedor.",
      ),
    ).toBeInTheDocument();
    const chip = screen.getByRole("status", { name: "Estado: No aplica" });
    expect(chip).toHaveAttribute("title", "Vehículo de servicio público: no paga impuesto vehicular");
    expect(screen.queryByRole("button", { name: "Relanzar" })).toBeNull();
    // No es un error: no se pinta el título de la clase ni el respaldo genérico.
    expect(screen.queryByText("El proveedor no pudo liquidar esta placa")).toBeNull();
  });

  it("numeroIntento > 1 muestra «Intento N»; con 1 no se muestra", async () => {
    montar(detalle({ numeroIntento: 3, intentos: INTENTOS }));
    expect(await screen.findByText("Intento 3")).toBeInTheDocument();
  });

  it("numeroIntento 1 y sin intentos: ni «Intento» ni «Historial de intentos»", async () => {
    montar(detalle({ numeroIntento: 1, intentos: [] }));
    await screen.findByText("Propietario Demo");
    expect(screen.queryByText(/^Intento \d+$/)).toBeNull();
    expect(screen.queryByRole("region", { name: "Historial de intentos" })).toBeNull();
  });

  it("historial de intentos: una fila por intento con número, chip, mensaje, total, fecha y quién relanzó", async () => {
    montar(detalle({ numeroIntento: 3, intentos: INTENTOS }));
    const region = await screen.findByRole("region", { name: "Historial de intentos" });
    const tabla = within(region).getByRole("table", { name: "Historial de intentos" });
    const filas = within(tabla).getAllByRole("row").slice(1);
    expect(filas).toHaveLength(2);
    expect(within(filas[0]).getByText("2")).toBeInTheDocument();
    expect(within(filas[0]).getByText("Con error")).toBeInTheDocument();
    expect(within(filas[0]).getByText("El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.")).toBeInTheDocument();
    expect(within(filas[0]).getByText("Sin dato")).toBeInTheDocument();
    expect(within(filas[0]).getByText("25/11/2026 10:30")).toBeInTheDocument();
    expect(within(filas[0]).getByText("Usuaria Demo")).toBeInTheDocument();
    expect(within(filas[1]).getByText("Incierto — requiere decisión")).toBeInTheDocument();
    expect(within(filas[1]).getByText("$ 0")).toBeInTheDocument();
    // Sin error ni actor: «—» en la celda, nunca el respaldo de error.
    expect(within(filas[1]).queryByText("El proveedor no pudo liquidar esta placa.")).toBeNull();
    expect(within(filas[1]).getAllByText("—").length).toBe(2);
  });

  it("con el lote CERRADO_MANUALMENTE no se ofrece «Relanzar» aunque la placa sea relanzable", async () => {
    montar(detalle({ estado: "ERROR", errorClase: "REINTENTABLE", errorCodigo: "timeout", resultadoStatus: "error", totalAPagar: null }), {}, [
      [LOTE, () => Response.json({ id: "L", tipo: "MASIVA", estado: "CERRADO_MANUALMENTE" })],
    ]);
    await screen.findByText("Reintentable como nueva consulta");
    await waitFor(() => expect(screen.getByText("Lote L")).toBeInTheDocument());
    expect(screen.queryByRole("button", { name: "Relanzar" })).toBeNull();
  });

  it("relanzar con 200: no navega a otra liquidación, cierra el diálogo y vuelve a leer la misma placa", async () => {
    let relanzado = false;
    const fetchMock = montar(detalle({ estado: "ERROR", errorClase: "REINTENTABLE", errorCodigo: "timeout", resultadoStatus: "error", totalAPagar: null }), {}, [
      [
        /^POST \/api\/v1\/impuestos\/liquidaciones\/L\/items\/[^/]+\/relanzar$/,
        () => {
          relanzado = true;
          return Response.json({ id: "L", tipo: "INDIVIDUAL", estado: "EN_PROCESO", items: [] });
        },
      ],
    ]);
    await screen.findByRole("button", { name: "Relanzar" });
    const lecturasAntes = fetchMock.mock.calls.filter(([u]) => /\/items\/I(\?|$)/.test(String(u))).length;
    fireEvent.click(screen.getByRole("button", { name: "Relanzar" }));
    const dialogo = await screen.findByRole("dialog", { name: "Relanzar la placa ABC123" });
    fireEvent.click(within(dialogo).getByRole("button", { name: "Relanzar" }));

    await waitFor(() => expect(relanzado).toBe(true));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(fetchMock.mock.calls.filter(([u]) => /\/items\/I(\?|$)/.test(String(u))).length).toBeGreaterThan(lecturasAntes));
    expect(push).not.toHaveBeenCalled();
  });
});

const guardarBlobPdf = vi.hoisted(() => vi.fn());
vi.mock("@/lib/guardar-blob", () => ({ guardarBlob: guardarBlobPdf }));

describe("DetalleItem — PDF del historial de intentos (Feature B, oleada 4)", () => {
  const UN_INTENTO = [{ numero: 1, estado: "ERROR", errorCodigo: "timeout", errorMensaje: null, totalAPagar: null, registradoEn: "2026-11-25T15:30:00Z", relanzadoPor: null }];
  const RUTA_PDF = /^GET \/api\/v1\/impuestos\/liquidaciones\/L\/items\/I\/intentos\/pdf(\?|$)/;

  it("el botón va en el encabezado del historial y pide el PDF de esa placa con la compañía elegida", async () => {
    busqueda = new URLSearchParams("empresa=e-9");
    const f = montar(detalle({ numeroIntento: 2, intentos: UN_INTENTO }), { esSuperAdmin: true }, [
      [RUTA_PDF, () => new Response(new Blob(["%PDF"]), { headers: { "Content-Disposition": 'attachment; filename="intentos-ABC123.pdf"' } })],
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L(\?|$)/, () => Response.json(null)],
    ]);
    const region = await screen.findByRole("region", { name: "Historial de intentos" });
    fireEvent.click(within(region).getByRole("button", { name: /descargar pdf/i }));
    expect(await within(region).findByText("Descarga iniciada: intentos-ABC123.pdf")).toBeInTheDocument();
    const llamada = f.mock.calls.map(([u]) => String(u)).find((u) => u.includes("/intentos/pdf"));
    expect(llamada).toBe("/api/v1/impuestos/liquidaciones/L/items/I/intentos/pdf?empresa=e-9");
    expect(guardarBlobPdf).toHaveBeenCalledTimes(1);
  });

  it("sin intentos no hay historial ni botón; un 500 con detail (H-1) sale tal cual", async () => {
    montar(detalle({ numeroIntento: 1, intentos: [] }));
    await screen.findByRole("region", { name: "Totales" });
    expect(screen.queryByRole("button", { name: /descargar pdf/i })).toBeNull();
    cleanupPdf();
    montar(detalle({ numeroIntento: 2, intentos: UN_INTENTO }), {}, [
      [RUTA_PDF, () => Response.json({ detail: "No se pudo generar el PDF de los intentos de la placa: fallo al armar el archivo." }, { status: 500 })],
      [/^GET \/api\/v1\/impuestos\/liquidaciones\/L(\?|$)/, () => Response.json(null)],
    ]);
    fireEvent.click(await screen.findByRole("button", { name: /descargar pdf/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo generar el PDF de los intentos de la placa: fallo al armar el archivo."); // el del servidor, no el genérico
  });
});

// Contrato 1.4.0: `capa` reemplaza a `capaFallo` (deprecado) y la omisión por la regla del mismo día trae su literal.
describe("DetalleItem — contrato 1.4.0: capa y omisión", () => {
  it("lee la capa de `capa`, no de `capaFallo`", async () => {
    montar(detalle({ estado: "ERROR", errorCodigo: "captcha_blocked", errorClase: "REINTENTABLE", capa: "RUNT", capaFallo: "IMPUESTO" }));
    expect(await screen.findByText("Capa: RUNT")).toBeInTheDocument();
    expect(screen.queryByText("Capa: Impuesto")).toBeNull();
  });

  it("OMITIDA: aviso informativo con el literal «ya se consultó hoy y no tiene obligación»", async () => {
    montar(detalle({ estado: "OMITIDA", resultadoStatus: null, totalAPagar: null, periodos: [], errorMensaje: "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento" }));
    expect(await screen.findByText("Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento")).toBeInTheDocument();
  });
});
