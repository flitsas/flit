// HU #15311 — Plataforma → Simulador de cotización: el Super Admin ve cuánto costaría un trámite sin crearlo.
// Servidor simulado según contrato-f5-f7 §3; placas, documentos y empresas ficticios. Criterios A-n de
// docs/ado-drafts/epic-15203/spec-ui-f6-simulador.md §11.
import { act, configure, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  crearServidorCotizacion,
  json,
  pendiente,
  rubro,
  RUTA_SIMULACION,
  simulacion,
} from "@/components/cotizacion/__tests__/servidor-cotizacion";
import AdminSimuladorCotizacionPage from "../page";

// Con el equipo cargado, la primera pintura y los casos largos superan los tiempos por defecto.
vi.setConfig({ testTimeout: 30_000 });
configure({ asyncUtilTimeout: 5_000 });

const permisos = vi.hoisted(() => ({ isSuperAdmin: true }));
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => permisos }));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn(), replace: vi.fn() }) }));

const RUTA_TIPOS = "/api/v1/superadmin/procedure-types";
const RUTA_GESTORAS = "/api/v1/admin/companies/index";
const POST = `POST ${RUTA_SIMULACION}`;
const PLACA = "XYZ000";
const DOCUMENTO = "000111222";
const OTRO_DOCUMENTO = "000333444";
const QUITADOS = "Quitamos los datos que no corresponden a este trámite. Revisa el formulario antes de simular.";

const tipo = (id: string, name: string, family: string, isActive = true) => ({ id, name, family, isActive, code: id });
const TIPOS = [
  tipo("t1", "Traspaso", "TRASPASO"),
  tipo("t2", "Matrícula inicial", "MATRICULAS"),
  tipo("t3", "Cambio de color", "OTROS"),
  tipo("t4", "Trámite retirado", "OTROS", false),
];
const gestora = (id: string, razonSocial: string, over = {}) => ({
  id,
  razonSocial,
  nit: `90000000${id.slice(1)}`,
  isTransitOffice: false,
  estadoActivo: true,
  ...over,
});
const GESTORAS = [
  gestora("g1", "Gestora de Prueba"),
  gestora("g2", "Gestora Inactiva", { estadoActivo: false }),
  gestora("g3", "Organismo de Prueba", { isTransitOffice: true }),
];
const pagina = (data: unknown[]) => json(200, { data, totalCount: data.length, page: 1, pageSize: 100 });

let servidor: ReturnType<typeof crearServidorCotizacion>;
let user: UserEvent;

beforeEach(() => {
  permisos.isSuperAdmin = true;
  servidor = crearServidorCotizacion();
  servidor.fijas.set(`GET ${RUTA_TIPOS}`, () => json(200, TIPOS));
  servidor.fijas.set(`GET ${RUTA_GESTORAS}`, () => pagina(GESTORAS));
  vi.stubGlobal("fetch", servidor.fetch);
  user = userEvent.setup({ delay: null });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const texto = (el: Element | null = document.body) => el?.textContent?.replace(/\s/g, " ") ?? "";
const placa = () => screen.getByLabelText<HTMLInputElement>("Placa");
const selector = (name: string) => screen.getByRole<HTMLInputElement>("combobox", { name });
const venta = () => screen.getByLabelText<HTMLInputElement>("Valor de venta");
const documento = (name: string) => within(screen.getByRole("group", { name }));
const numero = (name: string) => documento(name).getByLabelText<HTMLInputElement>("Número de documento");
const tipoDoc = (name: string) => documento(name).getByLabelText<HTMLSelectElement>("Tipo de documento");
const opciones = () => within(screen.getByRole("listbox")).getAllByRole("option").map((o) => texto(o));
const opcion = (name: string) => screen.getByRole("radio", { name });
const simular = () => screen.getByRole("button", { name: "Simular" });
const limpiar = () => screen.getByRole("button", { name: "Limpiar" });
const titulo = () => screen.findByRole("heading", { name: "Resultado de la simulación" });
const hayTitulo = () => screen.queryByRole("heading", { name: "Resultado de la simulación" });
const envios = () => servidor.contar("POST", RUTA_SIMULACION);
const cuerpo = () => servidor.llamadas.filter((l) => l.metodo === "POST").at(-1)?.cuerpo;
const responder = (status: number, error?: string, extra = {}) =>
  servidor.fijas.set(POST, () => json(status, error ? { error, ...extra } : undefined));

async function abrir() {
  const vista = render(<AdminSimuladorCotizacionPage />);
  // Sin buscar por rol: la primera búsqueda es lenta y con el equipo cargado agota la espera.
  await waitFor(() => expect(document.querySelector('[role="combobox"]:disabled')).toBeNull());
  return vista;
}
async function elegir(campo: string, nombre: string) {
  await user.click(selector(campo));
  await user.click(screen.getByRole("option", { name: new RegExp(nombre) }));
}
async function llenar(tramite = "Traspaso") {
  await user.type(placa(), PLACA);
  await elegir("Tipo de trámite", tramite);
  await elegir("Gestora", "Gestora de Prueba");
}
async function escribirDocumento(grupo: string, tipoDocumento = "CC", valor = DOCUMENTO) {
  await user.selectOptions(tipoDoc(grupo), tipoDocumento);
  await user.type(numero(grupo), valor);
}
const descripcion = (el: Element) =>
  (el.getAttribute("aria-describedby") ?? "")
    .split(" ")
    .map((id) => texto(document.getElementById(id)))
    .join(" ");

describe("Acceso", () => {
  it("sin ser Super Admin: acceso denegado y cero llamadas (A-1)", async () => {
    permisos.isSuperAdmin = false;
    render(<AdminSimuladorCotizacionPage />);
    expect(screen.getByText("No tienes permiso para usar el simulador de cotización.")).toBeInTheDocument();
    expect(screen.queryByLabelText("Placa")).toBeNull();
    await act(async () => {});
    expect(servidor.llamadas).toHaveLength(0);
  });

  it.each([
    ["al simular", POST],
    ["al leer los tipos", `GET ${RUTA_TIPOS}`],
    ["al leer las gestoras", `GET ${RUTA_GESTORAS}`],
  ])("un 403 %s reemplaza la consola y lleva el foco al título (§3)", async (_, ruta) => {
    servidor.fijas.set(ruta, () => json(403));
    if (ruta === POST) {
      await abrir();
      await llenar();
      await user.click(simular());
    } else {
      render(<AdminSimuladorCotizacionPage />);
    }
    const sinPermiso = await screen.findByRole("heading", { name: "No tienes permiso para usar el simulador de cotización." });
    expect(sinPermiso).toHaveFocus();
    expect(screen.queryByLabelText("Placa")).toBeNull();
  });
});

describe("Formulario", () => {
  it("muestra título, textos fijos y el estado vacío", async () => {
    await abrir();
    expect(screen.getByRole("heading", { level: 1, name: "Simulador de cotización" })).toBeInTheDocument();
    expect(screen.getByText("Calcula el costo de un trámite sin crearlo.")).toBeInTheDocument();
    expect(screen.getByText("Simulación. No crea trámite ni guarda la cotización.")).toBeInTheDocument();
    expect(texto()).toContain(
      "Los documentos se usan para consultar comparendos. Escríbelos solo si cuentas con autorización de la persona.",
    );
    expect(screen.getByRole("heading", { name: "Aún no hay simulación." })).toBeInTheDocument();
    expect(screen.getByText("Completa los datos y pulsa Simular.")).toBeInTheDocument();
    expect(placa().closest("form")).toHaveAttribute("autocomplete", "off");
  });

  it("ofrece tipos activos con su familia y gestoras activas que no son organismos (regla 1)", async () => {
    await abrir();
    await user.click(selector("Tipo de trámite"));
    expect(opciones()).toEqual([
      "Cambio de colorOtros trámites",
      "Matrícula inicialMatrículas",
      "TraspasoTraspaso",
    ]);
    await user.click(selector("Gestora"));
    expect(opciones()).toEqual(["Gestora de Prueba900000001"]);
  });

  it("sin placa no hay petición, se informa y el foco va a Placa (A-3)", async () => {
    await abrir();
    await user.click(simular());
    expect(placa()).toHaveFocus();
    expect(placa()).toBeInvalid();
    expect(descripcion(placa())).toBe("La simulación requiere placa.");
    expect(descripcion(selector("Tipo de trámite"))).toContain("Elige un tipo de trámite.");
    expect(descripcion(selector("Gestora"))).toContain("Elige una gestora.");
    expect(envios()).toBe(0);
    // El foco ya lee el error del campo: anunciarlo además como alerta lo repetiría (A-21).
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("Enter con el foco ya en Placa: como no se mueve, el error se anuncia una vez por envío (A-21, H-2)", async () => {
    await abrir();
    await user.click(placa());
    await user.keyboard("{Enter}");
    const primero = screen.getByRole("alert");
    expect(texto(primero)).toBe("La simulación requiere placa.");
    expect(placa()).toHaveFocus();
    await user.keyboard("{Enter}");
    // Otro elemento: el lector vuelve a anunciarlo.
    expect(screen.getByRole("alert")).not.toBe(primero);
    await user.type(placa(), "X");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("si la lista no cargó, el selector no recibe el foco y su error se anuncia (H-2)", async () => {
    servidor.fijas.set(`GET ${RUTA_TIPOS}`, () => new Promise<Response>(() => {}));
    render(<AdminSimuladorCotizacionPage />);
    await user.type(placa(), PLACA);
    await user.click(simular());
    expect(texto(screen.getByRole("alert"))).toBe("Elige un tipo de trámite.");
    expect(simular()).toHaveFocus();
  });

  it("el error de Tipo queda a la vista: la lista no se abre al recibir el foco (H-1)", async () => {
    await abrir();
    await user.type(placa(), PLACA);
    await user.click(simular());
    expect(selector("Tipo de trámite")).toHaveFocus();
    expect(screen.queryByRole("listbox")).toBeNull();
    await user.keyboard("{ArrowDown}");
    expect(opciones()).toHaveLength(3);
    await user.keyboard("{Escape}trasp");
    expect(opciones()).toEqual(["TraspasoTraspaso"]);
  });

  it("matrícula sin placa: su texto propio y ninguna petición (A-3, A-4)", async () => {
    await abrir();
    await elegir("Tipo de trámite", "Matrícula inicial");
    await elegir("Gestora", "Gestora de Prueba");
    expect(descripcion(placa())).toBe("Solo se puede simular una matrícula si el vehículo ya tiene placa.");
    await user.click(simular());
    expect(descripcion(placa())).toContain("La simulación requiere placa.");
    expect(envios()).toBe(0);
  });

  it("no hay campo VIN en ninguna familia y 17 caracteres no se envían (A-4)", async () => {
    await abrir();
    await llenar();
    for (const nombre of ["Traspaso", "Matrícula inicial", "Cambio de color"]) {
      await elegir("Tipo de trámite", nombre);
      expect(screen.queryByLabelText(/vin/i)).toBeNull();
    }
    await user.clear(placa());
    await user.type(placa(), "ABCDEFGH123456789");
    await user.click(simular());
    expect(descripcion(placa())).toContain("Eso parece un VIN. La simulación requiere placa.");
    expect(placa()).toHaveValue("ABCDEFGH123456789");
    expect(envios()).toBe(0);
  });

  it("venta y vendedor solo existen en Traspaso; al cambiar se borran, no viajan y se avisa (A-5)", async () => {
    await abrir();
    expect(screen.queryByLabelText("Valor de venta")).toBeNull();
    await llenar();
    await user.type(venta(), "30000000");
    await escribirDocumento("Documento del vendedor");
    await elegir("Tipo de trámite", "Cambio de color");
    expect(screen.queryByLabelText("Valor de venta")).toBeNull();
    expect(screen.queryByRole("radiogroup", { name: "Vendedor" })).toBeNull();
    expect(screen.queryByRole("group", { name: "Documento del vendedor" })).toBeNull();
    expect(screen.getByText(QUITADOS).closest('[role="status"]')).not.toBeNull();

    await user.click(simular());
    await titulo();
    expect(cuerpo()).toEqual({ plate: PLACA, procedureTypeId: "t3", companyTenantId: "g1", buyerDocument: null });
    await elegir("Tipo de trámite", "Traspaso");
    expect(venta()).toHaveValue("");
    expect(numero("Documento del vendedor")).toHaveValue("");
  });

  it.each([
    ["Traspaso", "Documento del comprador", "Cambio de color", "Documento del propietario"],
    ["Cambio de color", "Documento del propietario", "Traspaso", "Documento del comprador"],
  ])("de %s con %s a %s: el documento era de otra persona y se borra (A-5, CR-2)", async (desde, grupo, hacia, nuevo) => {
    await abrir();
    await llenar(desde);
    await escribirDocumento(grupo, "CC", "12");
    await user.click(simular());
    expect(descripcion(numero(grupo))).toContain("El número no es válido.");
    await elegir("Tipo de trámite", hacia);
    expect(numero(nuevo)).toHaveValue("");
    expect(tipoDoc(nuevo)).toHaveValue("");
    expect(numero(nuevo)).toBeValid();
    expect(screen.getByText(QUITADOS).closest('[role="status"]')).not.toBeNull();
    await user.click(simular());
    await titulo();
    expect(cuerpo()).toMatchObject({ buyerDocument: null });
    expect(texto()).not.toContain(QUITADOS);
  });

  it("entre matrículas y otros trámites el propietario se conserva (CR-2)", async () => {
    await abrir();
    await llenar("Matrícula inicial");
    await escribirDocumento("Documento del propietario");
    await elegir("Tipo de trámite", "Cambio de color");
    expect(numero("Documento del propietario")).toHaveValue(DOCUMENTO);
    expect(texto()).not.toContain(QUITADOS);
  });

  it.each(["Documento del vendedor", "Documento del comprador"])(
    "%s: cambiar el tipo o el número quita los errores de los dos (CR-1)",
    async (grupo) => {
      await abrir();
      await llenar();
      await user.selectOptions(tipoDoc(grupo), "CC");
      await user.click(simular());
      expect(numero(grupo)).toBeInvalid();
      await user.selectOptions(tipoDoc(grupo), "");
      expect(numero(grupo)).toBeValid();
      await user.type(numero(grupo), DOCUMENTO);
      await user.click(simular());
      expect(tipoDoc(grupo)).toBeInvalid();
      await user.clear(numero(grupo));
      expect(tipoDoc(grupo)).toBeValid();
    },
  );

  it("NIT: la ayuda dice cómo escribirlo y el error la reemplaza (D-5)", async () => {
    await abrir();
    await llenar();
    const campo = () => numero("Documento del vendedor");
    await escribirDocumento("Documento del vendedor", "NIT", "9000000001");
    expect(descripcion(campo())).toBe("Sin puntos, guion ni dígito de verificación.");
    await user.click(simular());
    expect(descripcion(campo())).toBe("Escribe el NIT sin puntos, guion ni dígito de verificación.");
    expect(envios()).toBe(0);
    await user.selectOptions(tipoDoc("Documento del vendedor"), "CC");
    expect(descripcion(campo())).toBe("");
  });

  it("cambiar de familia sin nada escrito no avisa (A-5)", async () => {
    await abrir();
    await elegir("Tipo de trámite", "Traspaso");
    await elegir("Tipo de trámite", "Cambio de color");
    expect(texto()).not.toContain("Quitamos los datos");
  });

  it("el documento fija y bloquea al vendedor; al borrarlo vuelve la elección (A-6)", async () => {
    await abrir();
    await llenar();
    expect(opcion("No lo sé")).toBeChecked();
    expect(texto()).toContain("Sin este dato, la retención queda como No disponible.");
    await user.click(opcion("Persona natural"));
    await escribirDocumento("Documento del vendedor", "NIT");
    expect(opcion("Persona jurídica")).toBeChecked();
    expect(screen.getByRole("radiogroup", { name: "Vendedor" })).toHaveAttribute("aria-disabled", "true");
    expect(descripcion(screen.getByRole("radiogroup", { name: "Vendedor" }))).toBe("Se toma del tipo de documento.");
    await user.selectOptions(tipoDoc("Documento del vendedor"), "CE");
    expect(opcion("Persona natural")).toBeChecked();
    await user.selectOptions(tipoDoc("Documento del vendedor"), "NIT");
    await user.clear(numero("Documento del vendedor"));
    expect(opcion("Persona natural")).toBeChecked();
    expect(screen.getByRole("radiogroup", { name: "Vendedor" })).not.toHaveAttribute("aria-disabled");
  });

  it("«No lo sé» y la venta vacía viajan null (A-6, A-7)", async () => {
    await abrir();
    await llenar();
    await user.click(simular());
    await titulo();
    expect(cuerpo()).toEqual({
      plate: PLACA,
      procedureTypeId: "t1",
      companyTenantId: "g1",
      saleCop: null,
      sellerIsNaturalPerson: null,
      buyerDocument: null,
      sellerDocument: null,
    });
  });

  it("una venta con centavos se rechaza sin alterarla (A-7)", async () => {
    await abrir();
    await llenar();
    await user.type(venta(), "279.000,50");
    await user.click(simular());
    expect(venta()).toHaveFocus();
    expect(venta()).toHaveValue("279.000,50");
    expect(descripcion(venta())).toContain("Tiene centavos. Escribe pesos enteros.");
    expect(envios()).toBe(0);
    // Lo leyó el foco: al salir sin corregirlo no se anuncia otra vez (A-21).
    await user.tab();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("la advertencia del documento del propietario va donde corresponde a la familia", async () => {
    const aviso = "En algunas gestoras el RUNT pide el documento del propietario. Sin él, no se podrá simular.";
    await abrir();
    await elegir("Tipo de trámite", "Traspaso");
    expect(texto(screen.getByRole("group", { name: "Documento del vendedor" }))).toContain(aviso);
    expect(texto(screen.getByRole("group", { name: "Documento del comprador" }))).not.toContain(aviso);
    await elegir("Tipo de trámite", "Cambio de color");
    expect(texto(screen.getByRole("group", { name: "Documento del propietario" }))).toContain(aviso);
  });
});

describe("Listas", () => {
  it("mientras cargan, los selectores están deshabilitados y Placa se puede escribir (§7)", async () => {
    servidor.fijas.set(`GET ${RUTA_TIPOS}`, () => new Promise<Response>(() => {}));
    render(<AdminSimuladorCotizacionPage />);
    expect(selector("Tipo de trámite")).toBeDisabled();
    expect(selector("Tipo de trámite")).toHaveAttribute("placeholder", "Cargando…");
    await user.type(placa(), PLACA);
    expect(placa()).toHaveValue(PLACA);
  });

  it.each([
    ["Tipo de trámite", "Gestora", RUTA_TIPOS, "No pudimos cargar los tipos de trámite."],
    ["Gestora", "Tipo de trámite", RUTA_GESTORAS, "No pudimos cargar las gestoras."],
  ])("si falla %s, %s sigue y lo escrito se conserva (A-18)", async (falla, otra, ruta, mensaje) => {
    const buena = servidor.fijas.get(`GET ${ruta}`)!;
    servidor.fijas.set(`GET ${ruta}`, () => json(500));
    render(<AdminSimuladorCotizacionPage />);
    await user.type(placa(), PLACA);
    expect(await screen.findByText(mensaje)).toHaveAttribute("role", "alert");
    await waitFor(() => expect(selector(otra)).toBeEnabled());

    const espera = pendiente<Response>();
    servidor.fijas.set(`GET ${ruta}`, () => espera.promesa);
    await user.click(screen.getByRole("button", { name: /Reintentar/ }));
    // Durante la relectura el botón sigue ahí: conserva el foco (A-21).
    expect(screen.getByRole("button", { name: /Reintentar/ })).toHaveFocus();
    await act(async () => espera.resolver(await buena()));
    await waitFor(() => expect(selector(falla)).toBeEnabled());
    expect(selector(falla)).toHaveFocus();
    expect(placa()).toHaveValue(PLACA);
    expect(screen.queryByText(mensaje)).toBeNull();
  });

  it("listas vacías: lo dicen y Simular queda deshabilitado (§7)", async () => {
    servidor.fijas.set(`GET ${RUTA_TIPOS}`, () => json(200, [TIPOS[3]]));
    servidor.fijas.set(`GET ${RUTA_GESTORAS}`, () => pagina([]));
    render(<AdminSimuladorCotizacionPage />);
    expect(await screen.findByText("No hay tipos de trámite activos.")).toBeInTheDocument();
    expect(await screen.findByText("No hay gestoras activas.")).toBeInTheDocument();
    expect(simular()).toBeDisabled();
  });
});

describe("Simular", () => {
  it("dos clics seguidos, o clic y Enter, hacen un POST (A-8)", async () => {
    const espera = pendiente<Response>();
    servidor.fijas.set(POST, () => espera.promesa);
    await abrir();
    await llenar();
    const formulario = placa().closest("form")!;
    act(() => {
      fireEvent.submit(formulario);
      fireEvent.submit(formulario);
    });
    expect(envios()).toBe(1);
    await user.click(screen.getByRole("button", { name: "Simulando…" }));
    await user.type(placa(), "{Enter}");
    expect(envios()).toBe(1);
    await act(async () => espera.resolver(json(200, simulacion())));
    expect(envios()).toBe(1);
  });

  it("durante la espera informa, retira el resultado anterior y no pierde lo escrito (A-9)", async () => {
    await abrir();
    await llenar();
    await user.click(simular());
    await titulo();
    const espera = pendiente<Response>();
    servidor.fijas.set(POST, () => espera.promesa);
    await user.click(simular());

    const aviso = screen.getByText(/Consultando RUNT, avalúo y comparendos\. Puede tardar hasta un minuto\./);
    expect(aviso.closest('[role="status"]')).toHaveAttribute("aria-atomic", "true");
    expect(hayTitulo()).toBeNull();
    expect(texto()).not.toContain("Total estimado");
    expect(document.querySelector('[data-parte="esqueleto"]')).toHaveAttribute("aria-hidden", "true");
    expect(screen.getByRole("button", { name: "Simulando…" })).toHaveFocus();
    expect(placa()).toHaveAttribute("readonly");
    expect(placa()).toHaveValue(PLACA);
    expect(screen.getByLabelText("Tipo de trámite")).toHaveValue("Traspaso");
    expect(screen.getByLabelText("Gestora")).toHaveValue("Gestora de Prueba");
    expect(screen.getByLabelText("Tipo de trámite")).toHaveAttribute("readonly");
    expect(tipoDoc("Documento del vendedor")).toHaveValue("Sin elegir");
    expect(document.querySelectorAll("form :disabled")).toHaveLength(0);

    await user.click(limpiar());
    expect(placa()).toHaveValue(PLACA);
    await act(async () => espera.resolver(json(200, simulacion())));
    expect(await titulo()).toHaveFocus();
  });

  it("a los 25 segundos agrega que sigue en proceso (§6)", async () => {
    await abrir();
    await llenar();
    servidor.fijas.set(POST, () => new Promise<Response>(() => {}));
    vi.useFakeTimers();
    fireEvent.submit(placa().closest("form")!);
    act(() => void vi.advanceTimersByTime(24_900));
    expect(texto()).not.toContain("Sigue en proceso.");
    act(() => void vi.advanceTimersByTime(200));
    expect(texto()).toContain("Sigue en proceso. No cierres esta ventana.");
  });

  it("al terminar muestra total, rubros y motivos, con el foco en el título (A-10)", async () => {
    servidor.estado.proximaSimulacion = {
      lines: [
        rubro("organism", { amountCop: 250_000 }),
        rubro("retention", { status: "unavailable", amountCop: null, reasonCode: "vendedor_no_informado" }),
      ],
    };
    await abrir();
    await llenar();
    await user.click(simular());
    const h = await titulo();
    expect(h).toHaveFocus();
    const region = screen.getByRole("region", { name: "Resultado de la simulación" });
    expect(texto(region)).toMatch(/Traspaso · Gestora de Prueba · .*2026/);
    expect(texto(region)).toContain("Simulación. No crea trámite ni guarda la cotización.");
    expect(texto(region)).toContain("$ 777.777");
    expect(texto(region)).toContain("$ 250.000");
    expect(texto(region)).toContain("No disponible");
    expect(texto(region)).toContain("No se indicó si el vendedor es persona natural o jurídica.");
    expect(texto(region)).toContain("Simulado el");
    expect(within(region).getByRole("heading", { level: 3, name: "Total estimado" })).toBeInTheDocument();
    expect(texto()).not.toMatch(/Estimación hasta conciliar|Recotizar|Aún no hay simulación/);
    expect(texto(region)).not.toContain(PLACA);
  });

  it("comparendos por fuente con cantidad y valor, sin números ni botón para verlos (A-11)", async () => {
    servidor.estado.proximaSimulacion = {
      hasFines: true,
      lines: [rubro("fines", { amountCop: 900_000 })],
      finesSources: [
        { kind: "vehicle", status: "answered", reasonCode: null, count: 2, amountCop: 900_000 },
        { kind: "seller", status: "not_requested", reasonCode: "documento_no_informado", count: null, amountCop: null },
      ],
    };
    await abrir();
    await llenar();
    await user.click(simular());
    await titulo();
    expect(texto()).toContain("Vehículo: 2 comparendos por $ 900.000");
    expect(texto()).toContain("Vendedor: no se indicó su documento");
    expect(screen.queryByRole("button", { name: /números de comparendo/ })).toBeNull();
  });

  it.each([
    ["Traspaso", "Cambio de color", "Comprador"],
    ["Cambio de color", "Traspaso", "Propietario"],
    ["Matrícula inicial", "Traspaso", "Propietario"],
  ])("en %s el resultado llama a la persona como el formulario, aunque luego se elija %s (D-6)", async (tramite, otro, rotulo) => {
    await abrir();
    await llenar(tramite);
    await user.click(simular());
    await titulo();
    const ajeno = rotulo === "Comprador" ? "Propietario: " : "Comprador: ";
    expect(texto()).toContain(`${rotulo}: sin comparendos`);
    expect(texto()).not.toContain(ajeno);
    // El resultado sigue siendo el de lo que se simuló.
    await elegir("Tipo de trámite", otro);
    expect(texto()).toContain(`${rotulo}: sin comparendos`);
    expect(texto()).not.toContain(ajeno);
  });

  it("todo No disponible es un resultado, no un error (A-22)", async () => {
    servidor.estado.proximaSimulacion = {
      totalCop: 0,
      transitOffice: null,
      runtClass: null,
      canonicalClass: null,
      matrix: null,
      lines: ["organism", "retention", "flit_service", "soat", "fines"].map((c) =>
        rubro(c, { status: "unavailable", amountCop: null }),
      ),
    };
    await abrir();
    await llenar();
    await user.click(simular());
    expect(await titulo()).toHaveFocus();
    expect(texto()).toContain("No se pudo calcular ningún valor.");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("editar después de simular lo avisa y conserva el resultado; deshacer lo quita (A-12)", async () => {
    const aviso = "Cambiaste los datos. Vuelve a simular para actualizar el resultado.";
    await abrir();
    await llenar();
    await user.type(venta(), "30.000.000{Enter}");
    await titulo();
    // Al salir del campo solo cambia el formato de la venta: no es un cambio de datos.
    expect(texto()).not.toContain(aviso);
    await user.type(placa(), "1");
    expect(screen.getByText(aviso).closest('[role="status"]')).not.toBeNull();
    expect(texto()).toContain("Total estimado");
    await user.type(placa(), "{Backspace}");
    expect(texto()).not.toContain(aviso);
  });

  it("Limpiar vacía todo sin preguntar y lleva el foco a Placa (§6)", async () => {
    await abrir();
    await llenar();
    await escribirDocumento("Documento del comprador");
    await user.click(simular());
    await titulo();
    await user.click(limpiar());
    expect(placa()).toHaveFocus();
    expect(placa()).toHaveValue("");
    expect(selector("Tipo de trámite")).toHaveValue("");
    expect(selector("Gestora")).toHaveValue("");
    expect(numero("Documento del propietario")).toHaveValue("");
    expect(hayTitulo()).toBeNull();
    expect(screen.getByText("Aún no hay simulación.")).toBeInTheDocument();
  });
});

describe("Errores del servidor", () => {
  it.each([
    [422, "placa_invalida", "La placa no es válida. Usa entre 5 y 7 letras y números.", () => placa()],
    [422, "compania_no_aplica", "Esa empresa no admite cotizaciones de trámites. Elige otra.", () => selector("Gestora")],
    [422, "monto_invalido", "Revisa el valor de venta. El máximo es 999.999.999.999.", () => venta()],
  ])("%s %s va en su campo, con el foco y el formulario conservado (A-13)", async (status, codigo, mensaje, campo) => {
    responder(status, codigo);
    await abrir();
    await llenar();
    await user.click(simular());
    await waitFor(() => expect(descripcion(campo())).toContain(mensaje));
    expect(campo()).toHaveFocus();
    expect(campo()).toBeInvalid();
    expect(screen.queryByRole("alert")).toBeNull();
    expect(placa()).toHaveValue(PLACA);
    expect(selector("Gestora")).toBeEnabled();
  });

  it("vendedor inconsistente va en Vendedor y se enfoca la opción marcada (A-13)", async () => {
    responder(422, "vendedor_inconsistente");
    await abrir();
    await llenar();
    await user.click(simular());
    await waitFor(() => expect(opcion("No lo sé")).toHaveFocus());
    const grupo = screen.getByRole("radiogroup", { name: "Vendedor" });
    expect(descripcion(grupo)).toContain("El tipo de vendedor no coincide con su documento.");
    expect(grupo).toHaveAttribute("aria-invalid", "true");
    await user.click(opcion("Persona natural"));
    expect(descripcion(grupo)).not.toContain("no coincide");
    expect(grupo).not.toHaveAttribute("aria-invalid", "true");
  });

  it("un tipo inactivo vuelve a leer la lista y hay que elegir otro (A-13)", async () => {
    responder(422, "tipo_inactivo");
    await abrir();
    await llenar();
    servidor.fijas.set(`GET ${RUTA_TIPOS}`, () => json(200, TIPOS.slice(1)));
    await user.click(simular());
    await waitFor(() =>
      expect(descripcion(selector("Tipo de trámite"))).toContain("Ese tipo de trámite está inactivo. Elige otro."),
    );
    await waitFor(() => expect(servidor.contar("GET", RUTA_TIPOS)).toBe(2));
    expect(servidor.contar("GET", RUTA_GESTORAS)).toBe(1);
    expect(selector("Tipo de trámite")).toHaveFocus();
    expect(screen.queryByRole("listbox")).toBeNull();
    await waitFor(() => expect(selector("Tipo de trámite")).toHaveValue(""));
    await user.click(simular());
    expect(envios()).toBe(1);
    expect(descripcion(selector("Tipo de trámite"))).toContain("Elige un tipo de trámite.");
  });

  it.each([
    [409, "cotizacion_en_curso", "Ya tienes una simulación en curso para esta placa. Espera a que termine."],
    [422, "vehiculo_no_encontrado", "El vehículo no aparece en el RUNT. No se puede simular."],
    [503, "runt_no_disponible", "El RUNT no respondió. Intenta de nuevo en unos minutos."],
    [504, undefined, "No recibimos la respuesta. Inténtalo de nuevo en unos minutos."],
    [500, "interno_desconocido", "No pudimos simular la cotización. Inténtalo de nuevo."],
  ])("%s %s va en un solo aviso, el foco no se pierde y se puede repetir (A-13, A-21)", async (status, codigo, mensaje) => {
    responder(status, codigo);
    await abrir();
    await llenar();
    await user.click(simular());
    expect(texto(await screen.findByRole("alert"))).toBe(mensaje);
    expect(simular()).toHaveFocus();
    expect(texto()).not.toContain("interno_desconocido");
    expect(hayTitulo()).toBeNull();
    expect(placa()).toHaveValue(PLACA);
    expect(selector("Tipo de trámite")).toHaveValue("Traspaso");
    servidor.fijas.delete(POST);
    await user.click(simular());
    expect(await titulo()).toHaveFocus();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("no habilitada es informativa y no ofrece reintentar (A-13)", async () => {
    servidor.estado.habilitada = false;
    await abrir();
    await llenar();
    await user.click(simular());
    const aviso = await screen.findByText("La cotización aún no está habilitada.");
    expect(aviso.closest('[role="status"]')).not.toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
    expect(screen.queryByRole("button", { name: /Reintentar/ })).toBeNull();
  });

  it("documento inválido: aviso y foco en el que indica el servidor (A-13)", async () => {
    responder(422, "documento_invalido", { field: "buyerDocument" });
    await abrir();
    await llenar();
    await escribirDocumento("Documento del vendedor");
    await escribirDocumento("Documento del comprador");
    await user.click(simular());
    expect(texto(await screen.findByRole("alert"))).toBe("Revisa el tipo y el número de los documentos.");
    expect(numero("Documento del comprador")).toHaveFocus();
    expect(numero("Documento del vendedor")).toHaveValue(DOCUMENTO);
  });

  it.each([
    ["Traspaso", "Documento del vendedor", "El RUNT pide el documento del vendedor, que es el propietario."],
    ["Cambio de color", "Documento del propietario", "El RUNT pide el documento del propietario."],
  ])("documento requerido por el RUNT en %s: error y foco en %s (A-19)", async (tramite, grupo, mensaje) => {
    responder(422, "documento_propietario_requerido");
    await abrir();
    await llenar(tramite);
    await user.click(simular());
    await waitFor(() => expect(descripcion(tipoDoc(grupo))).toContain(mensaje));
    expect(tipoDoc(grupo)).toHaveFocus();
  });

  const LIMITE = "Llegaste al límite de simulaciones. Inténtalo de nuevo en";
  async function llegarAlLimite(retryAfterSeconds: number) {
    responder(429, "limite_cotizaciones", { retryAfterSeconds });
    await abrir();
    await llenar();
    vi.useFakeTimers();
    await act(async () => {
      fireEvent.submit(placa().closest("form")!);
      await vi.advanceTimersByTimeAsync(10);
    });
  }

  it("429: el tiempo se actualiza sin volver a anunciarse y sigue tras Limpiar (A-14, CR-4, D-3)", async () => {
    await llegarAlLimite(90);
    const visible = () => descripcion(simular());
    const anuncio = screen.getByRole("alert");
    expect(texto(anuncio)).toBe(`${LIMITE} 2 minutos.`);
    expect(visible()).toBe(`${LIMITE} 2 minutos.`);
    act(() => void vi.advanceTimersByTime(80_000));
    expect(visible()).toBe(`${LIMITE} 10 segundos.`);
    expect(screen.getByRole("alert")).toBe(anuncio);
    expect(texto(anuncio)).toBe(`${LIMITE} 2 minutos.`);
    fireEvent.click(limpiar());
    expect(visible()).toBe(`${LIMITE} 10 segundos.`);
    expect(screen.queryByRole("alert")).toBeNull();
    act(() => void vi.advanceTimersByTime(4_000));
    expect(visible()).toBe(`${LIMITE} 6 segundos.`);
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it.each([
    ["volver a la pestaña", () => document.dispatchEvent(new Event("visibilitychange"))],
    ["volver con Atrás", () => window.dispatchEvent(new Event("pageshow"))],
  ])("429: al %s cuenta el tiempo que pasó con los temporizadores detenidos (CR-4)", async (_, volver) => {
    await llegarAlLimite(30);
    vi.setSystemTime(Date.now() + 20_000);
    act(() => void volver());
    expect(descripcion(simular())).toBe(`${LIMITE} 10 segundos.`);
    vi.setSystemTime(Date.now() + 10_000);
    act(() => void volver());
    expect(simular()).not.toHaveAttribute("aria-disabled");
    expect(texto()).not.toContain(LIMITE);
  });

  it("429 con tiempo bloquea el botón ese tiempo, también tras Limpiar (A-14)", async () => {
    await llegarAlLimite(30);
    const mensaje = `${LIMITE} 30 segundos.`;
    expect(texto(screen.getByRole("alert"))).toBe(mensaje);
    expect(simular()).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(simular());
    fireEvent.submit(placa().closest("form")!);
    expect(envios()).toBe(1);
    fireEvent.click(limpiar());
    expect(simular()).toHaveAttribute("aria-disabled", "true");
    expect(texto()).toContain(mensaje);
    act(() => void vi.advanceTimersByTime(30_000));
    expect(simular()).not.toHaveAttribute("aria-disabled");
    expect(texto()).not.toContain(mensaje);
  });

  it("429 sin tiempo no bloquea ni inventa uno (A-14)", async () => {
    responder(429, "limite_cotizaciones");
    await abrir();
    await llenar();
    await user.click(simular());
    expect(texto(await screen.findByRole("alert"))).toBe("Llegaste al límite de simulaciones. Inténtalo más tarde.");
    expect(simular()).not.toHaveAttribute("aria-disabled");
  });
});

describe("Datos personales y salida", () => {
  it("placa y documentos no quedan en URL, título, consola ni almacenamiento (A-15)", async () => {
    const consola = (["log", "info", "warn", "error", "debug"] as const).map((m) =>
      vi.spyOn(console, m).mockImplementation(() => {}),
    );
    const guardado = [vi.spyOn(localStorage, "setItem"), vi.spyOn(sessionStorage, "setItem")];
    const url = window.location.href;
    await abrir();
    await llenar();
    await escribirDocumento("Documento del vendedor");
    await escribirDocumento("Documento del comprador", "CC", OTRO_DOCUMENTO);
    await user.click(simular());
    await titulo();
    expect(cuerpo()).toMatchObject({ buyerDocument: { number: OTRO_DOCUMENTO }, sellerDocument: { number: DOCUMENTO } });
    const repetidos = `${PLACA} ${DOCUMENTO} ${OTRO_DOCUMENTO}`;
    responder(500, "interno", { detail: repetidos, message: repetidos });
    await user.click(simular());
    expect(texto(await screen.findByRole("alert"))).toBe("No pudimos simular la cotización. Inténtalo de nuevo.");
    const legible = (v: unknown) => {
      if (typeof v === "string") return v;
      if (v instanceof Error) return `${v.message} ${v.stack} ${JSON.stringify(v)}`;
      return JSON.stringify(v) ?? String(v);
    };
    const visto = [...consola, ...guardado].flatMap((s) => s.mock.calls.flat().map(legible)).join("\n");
    for (const dato of [PLACA, DOCUMENTO, OTRO_DOCUMENTO]) {
      expect(visto).not.toContain(dato);
      expect(document.title).not.toContain(dato);
      expect(servidor.llamadas.map((l) => l.ruta).join()).not.toContain(dato);
      expect(servidor.fetch.mock.calls.map((c) => String(c[0])).join()).not.toContain(dato);
    }
    expect(window.location.href).toBe(url);
    [...consola, ...guardado].forEach((s) => s.mockRestore());
  });

  it("salir y volver muestra el formulario vacío (A-16)", async () => {
    const vista = await abrir();
    await llenar();
    await user.click(simular());
    await titulo();
    vista.unmount();
    await abrir();
    expect(placa()).toHaveValue("");
    expect(hayTitulo()).toBeNull();
  });

  it("al guardar la página para el botón Atrás ya no quedan datos (A-16)", async () => {
    await abrir();
    await llenar();
    await user.click(simular());
    await titulo();
    window.dispatchEvent(new Event("pagehide"));
    // Sin esperar: el navegador congela la página al terminar el evento.
    expect(placa()).toHaveValue("");
    expect(selector("Tipo de trámite")).toHaveValue("");
    expect(hayTitulo()).toBeNull();
    // Las listas no tienen datos personales y siguen listas al volver.
    expect(selector("Tipo de trámite")).toBeEnabled();
  });

  it.each([
    ["desmontar", (vista: { unmount: () => void }) => vista.unmount()],
    ["ir a otra página", () => void window.dispatchEvent(new Event("pagehide"))],
  ])("%s durante la espera aborta la petición y no pinta nada después (A-17)", async (_, salir) => {
    const vista = await abrir();
    await llenar();
    const espera = pendiente<Response>();
    servidor.fijas.set(POST, () => espera.promesa);
    await user.click(simular());
    const senal = servidor.fetch.mock.calls.at(-1)![1]!.signal!;
    expect(senal.aborted).toBe(false);
    salir(vista);
    expect(senal.aborted).toBe(true);
    await act(async () => espera.resolver(json(200, simulacion())));
    expect(hayTitulo()).toBeNull();
    expect(texto()).not.toContain("Total estimado");
  });
});
