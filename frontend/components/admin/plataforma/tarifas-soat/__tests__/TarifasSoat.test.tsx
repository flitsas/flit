// HU #15300 — tarifas SOAT por clase, tramo y año, y sus tramos, contra un servidor simulado (spec-ui-hu-15300).
// Uso de ejemplo: <AdminTarifasSoatPage /> en /admin/plataforma/tarifas-soat
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import AdminTarifasSoatPage from "@/app/admin/plataforma/tarifas-soat/page";
import { alto, crearServidorSoat, json, pendiente, RUTA_ANIOS, RUTA_TRAMOS, rutaTarifas, tarifa, tramo } from "./servidor-soat";

vi.setConfig({ testTimeout: 15_000 });

const nav = vi.hoisted(() => ({ search: "", router: { replace: vi.fn(), push: vi.fn() } }));
vi.mock("next/navigation", () => ({
  useRouter: () => nav.router,
  useSearchParams: () => new URLSearchParams(nav.search),
}));
const permisos = vi.hoisted(() => ({ isSuperAdmin: true }));
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => permisos }));

const CARRO_BAJO = "CARRO · Carro, Tramo bajo";
const CARRO_ALTO = "CARRO · Carro, Tramo alto";
const MOTO_BAJO = "MOTO · Moto, Tramo bajo";
const MINIMO = "El valor mínimo es 1. Si no hay tarifa, deja el campo vacío.";
const CON_TARIFAS = "Este tramo tiene tarifas y sus límites no se pueden cambiar. Inactívalo y crea otro.";
const NOMBRE_INVALIDO = "Usa máximo 80 caracteres, sin tabulaciones ni saltos de línea.";
const ACTOR = "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.";

let servidor: ReturnType<typeof crearServidorSoat>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  servidor = crearServidorSoat();
  user = userEvent.setup({ delay: null, pointerEventsCheck: 0 });
  nav.search = "";
  permisos.isSuperAdmin = true;
  vi.clearAllMocks();
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const montar = () => render(<AdminTarifasSoatPage />);
const campo = (nombre: string) => screen.getByLabelText<HTMLInputElement>(`Valor de ${nombre}, en pesos`);
const esperarCampo = (nombre = CARRO_BAJO) => screen.findByLabelText<HTMLInputElement>(`Valor de ${nombre}, en pesos`);
const boton = (name: string | RegExp) => screen.getByRole("button", { name });
const pestana = (name: RegExp) => screen.getByRole("tab", { name });
const barra = () => screen.getByRole("group", { name: "Cambios sin guardar" });
const texto = (el: HTMLElement) => el.textContent!.replace(/\s/g, " ");
const escribir = async (campoTexto: HTMLElement, valor: string) => {
  await user.clear(campoTexto);
  if (valor) await user.type(campoTexto, valor);
};
const filtrar = async (columna: string, opcion: string) => {
  await user.click(within(screen.getByRole("tabpanel")).getByLabelText(`Filtrar por ${columna}`));
  const panel = screen.getByLabelText(`Filtro de ${columna}`);
  await user.click(within(panel).getByRole("checkbox", { name: opcion }));
  await user.click(within(panel).getByRole("button", { name: "Aplicar" }));
};
const filas = () => [...screen.getByRole("table").querySelectorAll("tbody tr")] as HTMLTableRowElement[];
const abrirTramos = async () => {
  await user.click(await screen.findByRole("tab", { name: "Tramos" }));
  await screen.findByRole("table", { name: "Tramos de cilindraje" });
};
const dialogo = () => screen.getByRole("dialog");
const enModal = () => within(dialogo());
const rellenar = async (valores: Partial<Record<"Código" | "Nombre" | "Desde (cc)" | "Hasta (cc)", string>>) => {
  for (const [etiqueta, valor] of Object.entries(valores)) {
    await escribir(enModal().getByLabelText(new RegExp(`^${etiqueta.replace(/[()]/g, "\\$&")}`)), valor);
  }
};
const enviar = () => user.click(enModal().getByRole("button", { name: "Guardar" }));

describe("Acceso", () => {
  it("A-2: otro rol ve que no tiene permiso y no se llama a ninguna API", async () => {
    permisos.isSuperAdmin = false;
    montar();
    expect(await screen.findByText("No tienes permiso para administrar las tarifas SOAT.")).toBeInTheDocument();
    expect(screen.queryByRole("tab")).not.toBeInTheDocument();
    expect(servidor.llamadas).toHaveLength(0);
  });

  it("A-1: abre en Tarifas con su aviso de alcance; Tramos no se pide hasta visitarla", async () => {
    montar();
    await esperarCampo();
    expect(screen.getByRole("heading", { name: "Tarifas SOAT", level: 1 })).toBeInTheDocument();
    expect(
      screen.getByText("Estos valores se usan al cotizar cuando el SOAT está vencido. No son las tarifas de Persona Natural."),
    ).toBeInTheDocument();
    expect(servidor.contar("GET", RUTA_TRAMOS)).toBe(0);
  });
});

describe("Pestaña Tarifas", () => {
  it("A-4: un año sin valores muestra el aviso y todas las combinaciones activas, vacías, por clase y cilindraje", async () => {
    nav.search = "year=2025";
    servidor.estado.tramos.push(tramo({ id: "b9", code: "VIEJO", name: "Tramo viejo", isActive: false }));
    montar();
    await esperarCampo();
    expect(screen.getByLabelText("Año tarifario")).toHaveValue("2025");
    expect(
      screen.getByText("Aún no hay tarifas SOAT para 2025. La renovación saldrá como No disponible."),
    ).toBeInTheDocument();
    expect(filas().map((f) => [f.cells[0].textContent, within(f.cells[1]).getByText(/^Tramo (bajo|alto)$/).firstChild!.textContent])).toEqual([
      ["CARRO · Carro", "Tramo bajo"],
      ["CARRO · Carro", "Tramo alto"],
      ["MOTO · Moto", "Tramo bajo"],
      ["MOTO · Moto", "Tramo alto"],
    ]);
    expect(filas()[0].cells[1]).toHaveTextContent("0 a 7 cc");
    expect(filas()[1].cells[1]).toHaveTextContent("8 cc en adelante");
    for (const input of screen.getByRole("table").querySelectorAll("input")) expect(input).toHaveValue("");
  });

  it("A-5: un solo PUT con las celdas cambiadas y su rowVersion; lo guardado queda en pantalla", async () => {
    montar();
    await escribir(await esperarCampo(), "222");
    await escribir(campo(MOTO_BAJO), "1");
    await user.click(boton("Guardar"));
    expect(await screen.findByText("Tarifas SOAT guardadas.")).toBeInTheDocument();
    expect(servidor.cuerpos("PUT", rutaTarifas())).toEqual([
      {
        items: [
          { vehicleTariffClassId: "c1", soatDisplacementBandId: "b1", amountCop: 222, rowVersion: 1 },
          { vehicleTariffClassId: "c2", soatDisplacementBandId: "b1", amountCop: 1, rowVersion: null },
        ],
      },
    ]);
    expect(campo(CARRO_BAJO)).toHaveValue("222");
    expect(boton("Guardar")).toHaveFocus();
  });

  it("A-6: 0 se rechaza al salir del campo, se conserva y no se envía; no existe Sin costo", async () => {
    montar();
    await escribir(await esperarCampo(MOTO_BAJO), "0");
    expect(screen.queryByText("Sin costo")).not.toBeInTheDocument();
    await user.clear(campo(MOTO_BAJO));
    await escribir(campo(CARRO_BAJO), "0");
    await user.tab();
    expect(campo(CARRO_BAJO)).toHaveAccessibleDescription(MINIMO);
    expect(campo(CARRO_BAJO)).toHaveValue("0");
    await user.click(boton("Guardar"));
    expect(campo(CARRO_BAJO)).toHaveFocus();
    expect(servidor.contar("PUT", rutaTarifas())).toBe(0);
    await user.click(screen.getByLabelText("Filtrar por Valor (pesos)"));
    expect(screen.queryByRole("checkbox", { name: "Sin costo" })).not.toBeInTheDocument();
  });

  it("A-7: vaciar un valor guardado lo advierte y envía null", async () => {
    montar();
    await escribir(await esperarCampo(), "");
    expect(texto(campo(CARRO_BAJO).closest("tr")!)).toContain("Se retirará al guardar. Antes: $ 111.");
    await user.click(boton("Guardar"));
    await waitFor(() =>
      expect(servidor.cuerpos("PUT", rutaTarifas())).toEqual([
        { items: [{ vehicleTariffClassId: "c1", soatDisplacementBandId: "b1", amountCop: null, rowVersion: 1 }] },
      ]),
    );
  });

  it("A-8: Clase, Tramo y Valor tienen filtro; Sin valor lista lo que falta", async () => {
    montar();
    await esperarCampo();
    await filtrar("Valor (pesos)", "Sin valor");
    expect(filas()).toHaveLength(3);
    await filtrar("Tramo", "Tramo bajo");
    expect(filas()).toHaveLength(1);
    await filtrar("Clase", "CARRO · Carro");
    expect(screen.getByText("Ningún registro coincide con los filtros")).toBeInTheDocument();
  });

  it("A-9: una celda inválida bajo un filtro impide guardar todo y se lleva el foco", async () => {
    montar();
    await escribir(await esperarCampo(), "0");
    await escribir(campo(MOTO_BAJO), "5");
    await filtrar("Clase", "MOTO · Moto");
    await user.click(boton("Guardar"));
    expect(barra()).toHaveTextContent(
      "Hay 1 valor por corregir. No se guardó ningún cambio. Se quitaron los filtros para mostrarlo.",
    );
    expect(campo(CARRO_BAJO)).toHaveFocus();
    expect(campo(MOTO_BAJO)).toHaveValue("5");
    expect(servidor.contar("PUT", rutaTarifas())).toBe(0);
  });

  it("A-10: un 409 conserva lo escrito y Recargar muestra el valor actual donde choca", async () => {
    montar();
    await escribir(await esperarCampo(), "222");
    servidor.estado.tarifas[2026] = [tarifa({ amountCop: 999, rowVersion: 5 })];
    await user.click(boton("Guardar"));
    await waitFor(() =>
      expect(barra()).toHaveTextContent(
        "Otra persona cambió estas tarifas. Recarga para ver las actuales. Lo que escribiste se conserva.",
      ),
    );
    await user.click(boton("Recargar"));
    await waitFor(() => expect(texto(campo(CARRO_BAJO).closest("tr")!)).toContain("Otra persona lo cambió. Valor actual: $ 999."));
    expect(campo(CARRO_BAJO)).toHaveValue("222");
    expect(boton("Guardar")).toHaveFocus();
  });

  it("A-11: cambiar de año pregunta y va a la URL; cambiar de pestaña conserva y cuenta; salir pregunta", async () => {
    montar();
    await escribir(await esperarCampo(), "222");
    await user.selectOptions(screen.getByLabelText("Año tarifario"), "2025");
    expect(dialogo()).toHaveTextContent("Si cambias de año se pierde 1 cambio de 2026.");
    await user.click(boton("Seguir editando"));
    await user.click(pestana(/^Tramos/));
    expect(pestana(/^Tarifas/)).toHaveTextContent("Tarifas· 1 sin guardar");
    await user.click(pestana(/^Tarifas/));
    expect(campo(CARRO_BAJO)).toHaveValue("222");
    await user.click(boton("Volver al inicio"));
    expect(dialogo()).toHaveTextContent("Si sales se pierde 1 cambio.");
    await user.click(boton("Seguir editando"));
    expect(nav.router.push).not.toHaveBeenCalled();
    await user.selectOptions(screen.getByLabelText("Año tarifario"), "2025");
    await user.click(boton("Descartar y cambiar"));
    expect(nav.router.replace).toHaveBeenCalledWith(expect.stringContaining("year=2025"), { scroll: false });
    await waitFor(() => expect(pestana(/^Tarifas/)).toHaveTextContent(/^Tarifas$/));
    await user.click(boton("Volver al inicio"));
    expect(nav.router.push).toHaveBeenCalledWith("/");
  });

  it.each([
    ["con lo escrito sin guardar", false],
    ["con un guardado en curso", true],
  ])("CR-1: si la URL pierde el año, %s, el año y lo escrito siguen y la URL lo recupera", async (_, guardando) => {
    const espera = pendiente<Response>();
    servidor.fijas.set(`PUT ${rutaTarifas(2025)}`, () => espera.promesa);
    nav.search = "year=2025";
    const { rerender } = montar();
    await escribir(await esperarCampo(), "222");
    if (guardando) await user.click(boton("Guardar"));
    nav.router.replace.mockClear();
    nav.search = "";
    rerender(<AdminTarifasSoatPage />);
    expect(screen.getByLabelText("Año tarifario")).toHaveValue("2025");
    expect(campo(CARRO_BAJO)).toHaveValue("222");
    expect(servidor.contar("GET", rutaTarifas(2026))).toBe(0);
    expect(nav.router.replace).toHaveBeenCalledTimes(1);
    expect(nav.router.replace).toHaveBeenCalledWith(expect.stringContaining("year=2025"), { scroll: false });
    if (!guardando) return;
    await act(async () => espera.resolver(json(500)));
    await waitFor(() => expect(barra()).toHaveTextContent("No se pudieron guardar las tarifas. Inténtalo de nuevo."));
    expect(campo(CARRO_BAJO)).toHaveValue("222");
  });

  it("A-12: sin años enlaza a Organismos y Tramos sigue usable", async () => {
    servidor.estado.anios = [];
    montar();
    expect(await screen.findByText("Primero crea el año en el tarifario de un organismo.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ir a Organismos" })).toBeInTheDocument();
    await abrirTramos();
    expect(boton("Nuevo tramo")).toBeEnabled();
  });

  it("A-12, A-13: sin tramos, Ir a Tramos cambia de pestaña y enfoca Nuevo tramo", async () => {
    servidor.estado.tramos = [];
    servidor.estado.tarifas = {};
    montar();
    expect(await screen.findByText("Crea primero los tramos de cilindraje.")).toBeInTheDocument();
    await user.click(boton("Ir a Tramos"));
    expect(pestana(/^Tramos/)).toHaveAttribute("aria-selected", "true");
    expect(boton("Nuevo tramo")).toHaveFocus();
  });

  it("A-12: con todos los tramos inactivos y sin clases activas los textos son distintos", async () => {
    servidor.estado.tarifas = {};
    servidor.estado.tramos = [tramo({ isActive: false })];
    const { unmount } = montar();
    expect(await screen.findByText("No hay tramos activos. Crea uno o reactívalo.")).toBeInTheDocument();
    expect(boton("Ir a Tramos")).toBeInTheDocument();
    unmount();
    servidor.estado.tramos = [tramo()];
    servidor.estado.clases.forEach((c) => (c.isActive = false));
    montar();
    expect(
      await screen.findByText("No hay clases activas. Revísalas en Plataforma, Clases de tarifario."),
    ).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ir a Clases de tarifario" })).toHaveAttribute(
      "href",
      "/admin/plataforma/clases-tarifario",
    );
  });

  it.each([
    ["el tramo", "Inactivo", CARRO_ALTO],
    ["la clase", "Inactiva", MOTO_BAJO],
  ])("A-14: un valor con %s en estado %s se ve y solo se puede retirar", async (que, estado, editable) => {
    if (que === "el tramo") servidor.estado.tramos[0].isActive = false;
    else servidor.estado.clases[0].isActive = false;
    montar();
    await esperarCampo(editable);
    expect(screen.queryByLabelText(`Valor de ${CARRO_BAJO}, en pesos`)).not.toBeInTheDocument();
    const fila = boton(`Retirar el valor de ${CARRO_BAJO}`).closest("tr")!;
    expect(within(fila).getByText(estado)).toBeInTheDocument();
    await user.click(boton(`Retirar el valor de ${CARRO_BAJO}`));
    await user.click(boton("Guardar"));
    await waitFor(() => expect(servidor.estado.tarifas[2026]).toEqual([]));
  });

  it("con todos los tramos inactivos y valores guardados, la tabla sigue y el aviso va encima", async () => {
    servidor.estado.tramos.forEach((t) => (t.isActive = false));
    montar();
    expect(await screen.findByText("No hay tramos activos. Crea uno o reactívalo.")).toBeInTheDocument();
    expect(filas()).toHaveLength(1);
  });

  it.each([
    [422, "clase_inactiva", "Una de las clases ya no está disponible. Recarga para ver las actuales."],
    [422, "clase_no_encontrada", "Una de las clases ya no está disponible. Recarga para ver las actuales."],
    [422, "tramo_inactivo", "Uno de los tramos ya no está disponible. Recarga para ver los actuales."],
    [422, "tramo_no_encontrado", "Uno de los tramos ya no está disponible. Recarga para ver los actuales."],
    [422, "monto_invalido", "Hay un valor que no es válido. Usa pesos enteros de 1 a 999.999.999.999."],
    [401, "actor_requerido", ACTOR],
    [401, "", "Tu sesión expiró. Vuelve a iniciar sesión."],
    [403, "", "No tienes permiso para administrar las tarifas SOAT."],
    [404, "anio_no_encontrado", "Ese año tarifario ya no existe. Elige otro."],
    [422, "celda_duplicada", "No se pudieron guardar las tarifas. Inténtalo de nuevo."],
    [500, "", "No se pudieron guardar las tarifas. Inténtalo de nuevo."],
  ])("A-26: al guardar tarifas, %i %s muestra su texto", async (status, error, mensaje) => {
    servidor.fijas.set(`PUT ${rutaTarifas()}`, () => json(status, { error }));
    montar();
    await escribir(await esperarCampo(), "222");
    await user.click(boton("Guardar"));
    await waitFor(() => expect(within(barra()).getByRole("alert")).toHaveTextContent(mensaje));
    expect(campo(CARRO_BAJO)).toHaveValue("222");
  });

  it("A-28: si fallan las tarifas, Tramos sigue usable, y al revés", async () => {
    servidor.fijas.set(`GET ${rutaTarifas()}`, () => json(500));
    const { unmount } = montar();
    expect(await screen.findByText("No se pudieron cargar las tarifas SOAT.")).toBeInTheDocument();
    await abrirTramos();
    unmount();
    servidor.fijas.clear();
    servidor.fijas.set(`GET ${RUTA_TRAMOS}`, () => json(500));
    montar();
    await esperarCampo();
    await user.click(pestana(/^Tramos/));
    expect(await screen.findByText("No se pudieron cargar los tramos de cilindraje.")).toBeInTheDocument();
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    expect(await screen.findByRole("table", { name: "Tramos de cilindraje" })).toBeInTheDocument();
    expect(document.body).not.toHaveFocus();
  });
});

describe("Pestaña Tramos", () => {
  it("lista por cilindraje con rango, tarifas y estado; cada columna de datos tiene filtro y no se ofrece borrar", async () => {
    servidor.estado.tramos = [alto(), tramo({ isActive: false })];
    montar();
    await abrirTramos();
    const lineas = filas().map((f) => [...f.cells].slice(0, 5).map((c) => c.lastChild!.textContent));
    expect(lineas).toEqual([
      ["BAJO", "Tramo bajo", "0 a 7 cc", "Con tarifas", "Inactivo"],
      ["ALTO", "Tramo alto", "8 cc en adelante", "Sin tarifas", "Activo"],
    ]);
    const tabla = within(screen.getByRole("table"));
    for (const c of ["Código", "Nombre", "Rango", "Tarifas", "Estado"]) {
      expect(tabla.getByLabelText(`Filtrar por ${c}`).closest(".max-lg\\:hidden")).not.toBeNull();
    }
    expect(boton("Reactivar tramo Tramo bajo")).toBeInTheDocument();
    expect(boton("Inactivar tramo Tramo alto")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /eliminar|borrar/i })).not.toBeInTheDocument();
  });

  it("vacía: el texto no sugiere cortes y el botón es el del encabezado", async () => {
    servidor.estado.tramos = [];
    montar();
    await user.click(await screen.findByRole("tab", { name: "Tramos" }));
    expect(
      await screen.findByText("Aún no hay tramos de cilindraje. Crea el primero con los cortes confirmados."),
    ).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Nuevo tramo" })).toHaveLength(1);
  });

  it("A-15: crea un tramo con límites y otro sin tope, y devuelve el foco a Nuevo tramo", async () => {
    servidor.estado.tramos = [];
    servidor.estado.tarifas = {};
    montar();
    await user.click(await screen.findByRole("tab", { name: "Tramos" }));
    await user.click(await screen.findByRole("button", { name: "Nuevo tramo" }));
    expect(enModal().getByLabelText(/^Código/)).toHaveFocus();
    for (const input of dialogo().querySelectorAll("input")) {
      expect(input).not.toHaveAttribute("placeholder");
      expect(input).not.toHaveAttribute("maxlength");
      if (input.type === "checkbox") expect(input).not.toBeChecked();
      else expect(input).toHaveValue("");
    }
    await rellenar({ "Código": "uno_a", Nombre: " Uno ", "Desde (cc)": "0", "Hasta (cc)": "3" });
    expect(enModal().getByLabelText(/^Código/)).toHaveValue("UNO_A");
    await enviar();
    expect(await screen.findByText("Tramo creado.")).toBeInTheDocument();
    expect(boton("Nuevo tramo")).toHaveFocus();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "DOS", Nombre: "Dos", "Desde (cc)": "4", "Hasta (cc)": "9" });
    await user.click(enModal().getByLabelText("Sin tope"));
    expect(enModal().getByLabelText(/^Hasta/)).toBeDisabled();
    await user.click(enModal().getByLabelText("Sin tope"));
    expect(enModal().getByLabelText(/^Hasta/)).toHaveValue("9");
    await user.click(enModal().getByLabelText("Sin tope"));
    await enviar();
    await waitFor(() => expect(filas()).toHaveLength(2));
    expect(filas().map((f) => f.cells[2].lastChild!.textContent)).toEqual(["0 a 3 cc", "4 cc en adelante"]);
    expect(servidor.cuerpos("POST", RUTA_TRAMOS)).toEqual([
      { code: "UNO_A", name: "Uno", minCc: 0, maxCc: 3 },
      { code: "DOS", name: "Dos", minCc: 4, maxCc: null },
    ]);
  });

  it("valida junto a cada campo, lleva el foco al primero y no envía", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await enviar();
    const modal = enModal();
    expect(modal.getByLabelText(/^Código/)).toHaveFocus();
    expect(modal.getByLabelText(/^Código/)).toHaveAccessibleDescription(/Escribe el código\./);
    expect(modal.getByLabelText(/^Nombre/)).toHaveAccessibleDescription("Escribe el nombre.");
    expect(modal.getByLabelText(/^Desde/)).toHaveAccessibleDescription(/Escribe desde qué cilindraje aplica\./);
    expect(modal.getByLabelText(/^Hasta/)).toHaveAccessibleDescription("Escribe hasta qué cilindraje aplica o marca Sin tope.");
    await rellenar({ "Código": "con espacio", Nombre: "x".repeat(81), "Desde (cc)": "9", "Hasta (cc)": "3" });
    await enviar();
    expect(modal.getByLabelText(/^Código/)).toHaveAccessibleDescription(/Usa solo mayúsculas, números y guion bajo, máximo 40\./);
    expect(modal.getByLabelText(/^Nombre/)).toHaveAccessibleDescription("El nombre admite máximo 80 caracteres.");
    expect(modal.getByLabelText(/^Hasta/)).toHaveAccessibleDescription("Debe ser igual o mayor que Desde.");
    expect(servidor.contar("POST", RUTA_TRAMOS)).toBe(0);
  });

  it("V-4: un nombre con un tabulador interno se rechaza antes de enviar, sin alterar lo escrito", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "X", "Desde (cc)": "1", "Hasta (cc)": "2" });
    fireEvent.change(enModal().getByLabelText(/^Nombre/), { target: { value: "Uno\tdos" } });
    await enviar();
    expect(enModal().getByLabelText(/^Nombre/)).toHaveAccessibleDescription(NOMBRE_INVALIDO);
    expect(enModal().getByLabelText(/^Nombre/)).toHaveValue("Uno\tdos");
    expect(servidor.contar("POST", RUTA_TRAMOS)).toBe(0);
  });

  it("V-6: el campo con error se lleva a la vista con su etiqueta y su mensaje", async () => {
    const llevar = vi.fn();
    Element.prototype.scrollIntoView = llevar;
    try {
      montar();
      await abrirTramos();
      await user.click(boton("Nuevo tramo"));
      await rellenar({ "Código": "X", Nombre: "X", "Desde (cc)": "1" });
      await enviar();
      const hasta = enModal().getByLabelText(/^Hasta/);
      expect(hasta).toHaveFocus();
      expect(llevar.mock.contexts).toContain(hasta.parentElement);
      expect(llevar).toHaveBeenCalledWith({ block: "nearest" });
    } finally {
      delete (Element.prototype as Partial<Element>).scrollIntoView;
    }
  });

  it.each(["1.200", "1,5", "-1", "12cc", "123456"])("A-17: el límite %s se rechaza sin alterar lo escrito", async (escrito) => {
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "X", Nombre: "X", "Desde (cc)": escrito, "Hasta (cc)": escrito });
    await enviar();
    for (const c of [/^Desde/, /^Hasta/]) {
      expect(enModal().getByLabelText(c)).toHaveValue(escrito);
      expect(enModal().getByLabelText(c)).toHaveAccessibleDescription(
        /Escribe un número entero de 0 a 99\.999, sin puntos ni comas\./,
      );
    }
    expect(servidor.contar("POST", RUTA_TRAMOS)).toBe(0);
  });

  it("A-18: un cruce nombra el otro tramo, lleva el foco a Desde y conserva el formulario; un hueco se permite", async () => {
    servidor.estado.tramos = [tramo(), alto({ minCc: 50 })];
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "MEDIO", Nombre: "Medio", "Desde (cc)": "7", "Hasta (cc)": "12" });
    await enviar();
    expect(await enModal().findByRole("alert")).toHaveTextContent(
      "El rango se cruza con otro tramo activo. Cambia los límites o inactiva el otro tramo. Se cruza con Tramo bajo, 0 a 7 cc.",
    );
    expect(enModal().getByLabelText(/^Desde/)).toHaveFocus();
    expect(enModal().getByLabelText(/^Nombre/)).toHaveValue("Medio");
    await rellenar({ "Desde (cc)": "10" });
    await enviar();
    expect(await screen.findByText("Tramo creado.")).toBeInTheDocument();
  });

  it("A-19: un código repetido, también de un tramo inactivo, se avisa junto al campo", async () => {
    servidor.estado.tramos[0].isActive = false;
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "BAJO", Nombre: "Otro", "Desde (cc)": "1", "Hasta (cc)": "2" });
    await enviar();
    await waitFor(() =>
      expect(enModal().getByLabelText(/^Código/)).toHaveAccessibleDescription(
        /Ya existe un tramo con ese código, activo o inactivo\./,
      ),
    );
    expect(enModal().getByLabelText(/^Código/)).toHaveFocus();
  });

  it("A-20: un tramo con tarifas deja editar el nombre y no los límites; el PUT lleva todos los campos", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Editar tramo Tramo bajo"));
    expect(enModal().getByLabelText(/^Nombre/)).toHaveFocus();
    expect(enModal().getByLabelText(/^Código/)).toHaveAttribute("readonly");
    expect(enModal().getByLabelText(/^Desde/)).toHaveAttribute("readonly");
    expect(enModal().getByLabelText(/^Hasta/)).toHaveAttribute("readonly");
    expect(enModal().getByLabelText("Sin tope")).toBeDisabled();
    expect(enModal().getByText(CON_TARIFAS)).toBeInTheDocument();
    await enviar();
    expect(enModal().getByRole("alert")).toHaveTextContent("No hay cambios por guardar.");
    await rellenar({ Nombre: "Pequeños" });
    await enviar();
    expect(await screen.findByText("Tramo actualizado.")).toBeInTheDocument();
    expect(servidor.cuerpos("PUT", RUTA_TRAMOS)).toEqual([
      { name: "Pequeños", minCc: 0, maxCc: 7, isActive: true, rowVersion: 1 },
    ]);
    expect(boton("Editar tramo Pequeños")).toHaveFocus();
    expect(servidor.contar("GET", RUTA_TRAMOS)).toBe(1);
  });

  it("tramo_con_tarifas del servidor: los límites vuelven a los guardados y el nombre escrito se conserva", async () => {
    montar();
    await abrirTramos();
    servidor.estado.tarifas[2026].push(tarifa({ soatDisplacementBandId: "b2" }));
    await user.click(boton("Editar tramo Tramo alto"));
    await rellenar({ Nombre: "Grandes", "Desde (cc)": "9" });
    await enviar();
    expect(await enModal().findByRole("alert")).toHaveTextContent(CON_TARIFAS);
    expect(enModal().getByLabelText(/^Desde/)).toHaveValue("8");
    expect(enModal().getByLabelText(/^Desde/)).toHaveAttribute("readonly");
    expect(enModal().getByLabelText(/^Nombre/)).toHaveValue("Grandes");
  });

  it("A-21: un 409 conserva lo escrito; Recargar no cierra, muestra lo que cambió y deja guardar", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Editar tramo Tramo alto"));
    await rellenar({ Nombre: "Grandes" });
    servidor.estado.tramos[1] = alto({ name: "Nombre ajeno", minCc: 10, rowVersion: 6 });
    await enviar();
    expect(await enModal().findByRole("alert")).toHaveTextContent(
      "Otra persona cambió este tramo. Recarga para ver los datos actuales. Lo que escribiste se conserva.",
    );
    expect(enModal().queryByRole("button", { name: "Guardar" })).not.toBeInTheDocument();
    await user.click(enModal().getByRole("button", { name: "Recargar" }));
    expect(await enModal().findByText("Valor actual: Nombre ajeno")).toBeInTheDocument();
    expect(enModal().getByText("Valor actual: 10")).toBeInTheDocument();
    expect(enModal().queryByText("Valor actual: Sin tope")).not.toBeInTheDocument();
    expect(enModal().getByLabelText(/^Nombre/)).toHaveValue("Grandes");
    expect(enModal().getByRole("button", { name: "Guardar" })).toHaveFocus();
    await enviar();
    await waitFor(() => expect(servidor.cuerpos("PUT", RUTA_TRAMOS)).toHaveLength(2));
    expect(servidor.cuerpos("PUT", RUTA_TRAMOS)[1]).toMatchObject({ name: "Grandes", rowVersion: 6 });
  });

  it("si el tramo ya no existe solo deja cerrar y recargar, con el foco en el título", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Editar tramo Tramo alto"));
    await rellenar({ Nombre: "Grandes" });
    servidor.estado.tramos.pop();
    await enviar();
    expect(await enModal().findByRole("alert")).toHaveTextContent("Este tramo ya no existe.");
    await user.click(enModal().getByRole("button", { name: "Cerrar y recargar" }));
    await waitFor(() => expect(filas()).toHaveLength(1));
    expect(screen.getByRole("heading", { name: "Tramos de cilindraje" })).toHaveFocus();
  });

  it.each([
    [422, "codigo_invalido", "Usa solo mayúsculas, números y guion bajo, máximo 40."],
    [422, "nombre_obligatorio", "Escribe el nombre."],
    [422, "nombre_invalido", NOMBRE_INVALIDO],
    [422, "rango_invalido", "Debe ser igual o mayor que Desde."],
    [401, "actor_requerido", ACTOR],
    [401, "", "Tu sesión expiró. Vuelve a iniciar sesión."],
    [403, "", "No tienes permiso para administrar las tarifas SOAT."],
    [500, "", "No se pudo guardar el tramo. Inténtalo de nuevo."],
  ])("A-26: al guardar un tramo, %i %s muestra su texto y conserva lo escrito", async (status, error, mensaje) => {
    servidor.fijas.set(`POST ${RUTA_TRAMOS}`, () => json(status, { error }));
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "X", Nombre: "Equis", "Desde (cc)": "1", "Hasta (cc)": "2" });
    await enviar();
    expect(await enModal().findByText(mensaje)).toBeInTheDocument();
    expect(enModal().getByLabelText(/^Nombre/)).toHaveValue("Equis");
    expect(dialogo()).toContainElement(document.activeElement as HTMLElement);
  });

  it("cancelar con cambios pregunta en el pie; Seguir editando y Descartar cambios conservan el foco", async () => {
    montar();
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ Nombre: "Algo" });
    await user.keyboard("{Escape}");
    expect(enModal().getByText("Tienes cambios sin guardar.")).toBeInTheDocument();
    expect(enModal().getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await user.click(enModal().getByRole("button", { name: "Seguir editando" }));
    expect(enModal().getByLabelText(/^Nombre/)).toHaveFocus();
    await user.click(enModal().getByRole("button", { name: "Cancelar" }));
    await user.click(enModal().getByRole("button", { name: "Seguir editando" }));
    expect(enModal().getByRole("button", { name: "Cancelar" })).toHaveFocus();
    await user.click(enModal().getByRole("button", { name: "Cancelar" }));
    await user.click(enModal().getByRole("button", { name: "Descartar cambios" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(boton("Nuevo tramo")).toHaveFocus();
  });

  it("A-22: inactivar avisa de los valores sin guardar que se pierden y el foco queda en la acción nueva", async () => {
    montar();
    await escribir(await esperarCampo(MOTO_BAJO), "5");
    await escribir(campo(CARRO_ALTO), "6");
    await abrirTramos();
    await user.click(boton("Inactivar tramo Tramo bajo"));
    expect(dialogo()).toHaveTextContent("Tramo bajo · 0 a 7 cc");
    expect(dialogo()).toHaveTextContent(
      "Los vehículos de ese cilindraje quedarán sin tarifa SOAT al cotizar, hasta que otro tramo activo los cubra.",
    );
    expect(dialogo()).toHaveTextContent("Hay 1 valor sin guardar de este tramo en Tarifas. Se perderá.");
    expect(enModal().getByRole("button", { name: "Cancelar" })).toHaveFocus();
    await user.click(enModal().getByRole("button", { name: "Inactivar" }));
    expect(await screen.findByText("Tramo inactivado.")).toBeInTheDocument();
    expect(boton("Reactivar tramo Tramo bajo")).toHaveFocus();
    // A-23: Tarifas se pone al día sola, conserva el otro borrador y nombra el que se perdió.
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas())).toBe(2));
    await user.click(pestana(/^Tarifas/));
    expect(await screen.findByLabelText(`Valor de ${CARRO_ALTO}, en pesos`)).toHaveValue("6");
    expect(screen.queryByLabelText(`Valor de ${MOTO_BAJO}, en pesos`)).not.toBeInTheDocument();
    expect(barra()).toHaveTextContent(`Se descartaron los cambios de ${MOTO_BAJO}, porque ya no se pueden editar.`);
  });

  it("A-22: reactivar pide confirmación; si se cruza lo explica y nombra el otro tramo", async () => {
    servidor.estado.tramos = [tramo(), tramo({ id: "b3", code: "VIEJO", name: "Tramo viejo", minCc: 5, maxCc: 6, isActive: false })];
    montar();
    await abrirTramos();
    await user.click(boton("Reactivar tramo Tramo viejo"));
    expect(dialogo()).toHaveTextContent("Volverá a usarse al cotizar, con las tarifas que tenga guardadas.");
    await user.click(enModal().getByRole("button", { name: "Reactivar" }));
    expect(await enModal().findByRole("alert")).toHaveTextContent(
      "No se puede reactivar porque se cruza con otro tramo activo. Se cruza con Tramo bajo, 0 a 7 cc.",
    );
    servidor.fijas.set(`PUT ${RUTA_TRAMOS}/b3`, () => json(409, { error: "conflicto_concurrencia" }));
    await user.click(enModal().getByRole("button", { name: "Reactivar" }));
    await user.click(await enModal().findByRole("button", { name: "Cerrar y recargar" }));
    await waitFor(() => expect(servidor.contar("GET", RUTA_TRAMOS)).toBe(2));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(document.body).not.toHaveFocus();
  });

  it("si un filtro oculta el tramo que cambió, el foco va al título y el aviso lo dice", async () => {
    montar();
    await abrirTramos();
    await filtrar("Estado", "Activo");
    await user.click(boton("Inactivar tramo Tramo alto"));
    await user.click(enModal().getByRole("button", { name: "Inactivar" }));
    expect(await screen.findByText("Tramo inactivado. Los filtros activos lo ocultan.")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Tramos de cilindraje" })).toHaveFocus();
  });

  it("A-23: crear un tramo aparece en Tarifas sin perder los borradores", async () => {
    servidor.estado.tramos = [tramo()];
    montar();
    await escribir(await esperarCampo(), "222");
    await abrirTramos();
    await user.click(boton("Nuevo tramo"));
    await rellenar({ "Código": "NUEVO", Nombre: "Tramo nuevo", "Desde (cc)": "8", "Hasta (cc)": "9" });
    await enviar();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas())).toBe(2));
    await user.click(pestana(/^Tarifas/));
    expect(await esperarCampo("CARRO · Carro, Tramo nuevo")).toHaveValue("");
    expect(campo(CARRO_BAJO)).toHaveValue("222");
  });

  it("§5.6: guardar tarifas pone al día Con tarifas; mientras guarda, los tramos no se pueden cambiar", async () => {
    const espera = pendiente<void>();
    montar();
    await abrirTramos();
    await user.click(pestana(/^Tarifas/));
    await escribir(await esperarCampo(CARRO_ALTO), "5");
    const real = servidor.fetch.getMockImplementation()!;
    servidor.fetch.mockImplementation(async (url, init) => {
      if (init?.method === "PUT") await espera.promesa;
      return real(url, init);
    });
    await user.click(boton("Guardar"));
    await user.click(pestana(/^Tramos/));
    expect(boton("Nuevo tramo")).toBeDisabled();
    expect(boton("Editar tramo Tramo alto")).toBeDisabled();
    expect(boton("Editar tramo Tramo alto")).toHaveAttribute("title", "Espera a que terminen de guardarse las tarifas.");
    await act(async () => espera.resolver());
    await waitFor(() => expect(boton("Nuevo tramo")).toBeEnabled());
    await waitFor(() => expect(screen.getAllByText("Con tarifas")).toHaveLength(2));
  });

  it("§5.6: si la relectura de Tarifas falla, avisa al abrirla sin perder lo escrito y Reintentar la recupera", async () => {
    montar();
    await escribir(await esperarCampo(CARRO_ALTO), "6");
    await abrirTramos();
    servidor.fijas.set(`GET ${rutaTarifas()}`, () => json(500));
    await user.click(boton("Inactivar tramo Tramo bajo"));
    await user.click(enModal().getByRole("button", { name: "Inactivar" }));
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas())).toBe(2));
    await user.click(pestana(/^Tarifas/));
    expect(await screen.findByText("No se pudieron recargar los valores. Inténtalo de nuevo.")).toBeInTheDocument();
    expect(campo(CARRO_ALTO)).toHaveValue("6");
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    await waitFor(() => expect(screen.queryByText(/No se pudieron recargar/)).not.toBeInTheDocument());
    expect(campo(CARRO_ALTO)).toHaveValue("6");
    expect(document.body).not.toHaveFocus();
  });

  it("§5.6: si la relectura falla con Tarifas aún vacía, también avisa y deja reintentar", async () => {
    servidor.estado.tramos = [];
    servidor.estado.tarifas = {};
    montar();
    await user.click(await screen.findByRole("button", { name: "Ir a Tramos" }));
    servidor.fijas.set(`GET ${rutaTarifas()}`, () => json(500));
    await user.click(await screen.findByRole("button", { name: "Nuevo tramo" }));
    await rellenar({ "Código": "UNO", Nombre: "Uno", "Desde (cc)": "0", "Hasta (cc)": "3" });
    await enviar();
    await waitFor(() => expect(servidor.contar("GET", rutaTarifas())).toBe(2));
    await user.click(pestana(/^Tarifas/));
    expect(await screen.findByText("No se pudieron recargar los valores. Inténtalo de nuevo.")).toBeInTheDocument();
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    expect(await esperarCampo("CARRO · Carro, Uno")).toHaveValue("");
  });

  it("los años solo se piden una vez al cambiar de pestaña", async () => {
    montar();
    await abrirTramos();
    await user.click(pestana(/^Tarifas/));
    expect(servidor.contar("GET", RUTA_ANIOS)).toBe(1);
  });
});
