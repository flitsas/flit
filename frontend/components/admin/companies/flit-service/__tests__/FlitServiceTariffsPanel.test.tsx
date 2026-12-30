// HU #15299 — servicio FLIT por tipo de trámite y año, contra un servidor simulado (spec-ui-hu-15299 §3 a §8).
// Uso de ejemplo: <ToastProvider><FlitServiceTariffsPanel tenantId="t1" visible /></ToastProvider>
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ToastProvider } from "@/components/admin/Toast";
import { FlitServiceTariffsPanel } from "../FlitServiceTariffsPanel";
import { conValor, crearServidorFlit, json, pendiente, ruta, RUTA_ANIOS, tipo } from "./servidor-flit";

// Flujos completos: con el equipo o el CI cargados superan los 5 s por defecto.
vi.setConfig({ testTimeout: 15_000 });

const GET = `GET ${ruta()}`;
const PUT = `PUT ${ruta()}`;
const FORMATO = "No se reconoce el valor. Escribe solo pesos enteros, sin centavos ni signos.";
const CONFLICTO = /Otra persona cambió estos valores\. Recarga para ver los actuales\./;

let servidor: ReturnType<typeof crearServidorFlit>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  servidor = crearServidorFlit();
  user = userEvent.setup({ delay: null, pointerEventsCheck: 0 });
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const vista = (visible = true) => (
  <ToastProvider>
    <FlitServiceTariffsPanel tenantId="t1" visible={visible} />
  </ToastProvider>
);
const montar = () => render(vista());
const campo = (nombre: string) => screen.getByLabelText<HTMLInputElement>(`Valor de ${nombre}, en pesos`);
const esperarCampo = (nombre = "Matrícula inicial") => screen.findByLabelText<HTMLInputElement>(`Valor de ${nombre}, en pesos`);
const boton = (name: string | RegExp) => screen.getByRole("button", { name });
const guardar = () => user.click(boton("Guardar"));
const filaDe = (el: HTMLElement) => el.closest("tr")!;
/** Texto con los espacios de `formatCOP` normalizados. */
const texto = (el: HTMLElement) => el.textContent!.replace(/\s/g, " ");
const barra = () => screen.getByRole("group", { name: "Cambios sin guardar" });
const barraDice = (esperado: string | RegExp) =>
  waitFor(() => {
    if (typeof esperado === "string") expect(texto(barra())).toContain(esperado);
    else expect(texto(barra())).toMatch(esperado);
  });
const escribir = async (nombre: string, valor: string) => {
  const c = campo(nombre);
  await user.clear(c);
  if (valor) await user.type(c, valor);
};
const nombres = () =>
  [...screen.getByRole("table").querySelectorAll("tbody tr")].map((r) => (r as HTMLTableRowElement).cells[0].textContent);
const filtrar = async (columna: string, opcion: string) => {
  await user.click(screen.getByLabelText(`Filtrar por ${columna}`));
  const panel = screen.getByLabelText(`Filtro de ${columna}`);
  await user.click(within(panel).getByRole("checkbox", { name: opcion }));
  await user.click(within(panel).getByRole("button", { name: "Aplicar" }));
};
/** Doce tipos sin valor: una página de diez y dos en la segunda. */
const doceTipos = () =>
  Array.from({ length: 12 }, (_, i) => tipo({ procedureTypeId: `p${i + 1}`, code: `T${i + 1}`, name: `Tipo ${i + 1}` }));
const guardarConFallo = async (status: number, error: string) => {
  servidor.fijas.set(PUT, () => json(status, { error }));
  await escribir("Matrícula inicial", "222");
  await guardar();
};

describe("§4 — qué se ve", () => {
  it("A-2: lista los tipos de las tres familias, en el orden del servidor y sin nada del organismo en la tabla", async () => {
    montar();
    await esperarCampo();
    expect(nombres()).toEqual(["Matrícula inicial", "Inscripción de prenda", "Traspaso estándar"]);
    const tabla = screen.getByRole("table", { name: "Servicio FLIT 2026" });
    expect(within(tabla).getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Tipo",
      "Familia",
      "Valor (pesos)",
      "Actualizado",
    ]);
    expect(tabla).not.toHaveTextContent(/organismo/i);
    expect(filaDe(campo("Inscripción de prenda"))).toHaveTextContent("Otros trámites");
    expect(filaDe(campo("Matrícula inicial"))).toHaveTextContent("01/03/2026 10:00");
    expect(screen.getByText("Vacío: No disponible en la cotización. 0: sin costo.")).toBeInTheDocument();
    expect(
      screen.getByText("Lo que FLIT cobra a esta compañía por cada tipo de trámite en el año. No cambia según el organismo."),
    ).toBeInTheDocument();
  });

  it("A-4: 0 se lee Sin costo y vacío se lee Sin valor, sin placeholder", async () => {
    montar();
    await esperarCampo();
    expect(campo("Traspaso estándar")).toHaveValue("0");
    expect(filaDe(campo("Traspaso estándar"))).toHaveTextContent("Sin costo");
    expect(campo("Inscripción de prenda")).toHaveValue("");
    expect(campo("Inscripción de prenda")).not.toHaveAttribute("placeholder");
    expect(campo("Inscripción de prenda")).toHaveAccessibleDescription("Sin valor");
  });

  it("abre en el año en curso; si no existe, en el más reciente", async () => {
    servidor.estado.anioEnCurso = 2030;
    montar();
    expect(await screen.findByLabelText("Año tarifario")).toHaveValue("2026");
    expect(servidor.contar("GET", ruta(2026))).toBe(1);
  });

  it("A-6: un año sin valores muestra su aviso y la tabla editable, también con borradores", async () => {
    servidor.estado.tipos["t1/2026"] = [tipo()];
    montar();
    await esperarCampo();
    const aviso =
      "Aún no hay valores para 2026. Los trámites de esta compañía mostrarán el servicio FLIT como No disponible.";
    expect(screen.getByText(aviso)).toBeInTheDocument();
    await escribir("Matrícula inicial", "5");
    expect(screen.getByText(aviso)).toBeInTheDocument();
    await guardar();
    await waitFor(() => expect(screen.queryByText(aviso)).not.toBeInTheDocument());
  });

  it("A-7: sin años enlaza a Organismos y no hay selector ni tabla", async () => {
    servidor.estado.anios = [];
    montar();
    expect(await screen.findByText("Primero crea el año en el tarifario de un organismo.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ir a Organismos" })).toHaveAttribute("href", "/admin/transit-offices");
    expect(screen.queryByLabelText("Año tarifario")).not.toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
  });

  it("sin tipos activos lo dice", async () => {
    servidor.estado.tipos["t1/2026"] = [];
    montar();
    expect(await screen.findByText("No hay tipos de trámite activos.")).toBeInTheDocument();
  });

  it("A-24: distingue cargando, error de años y error de valores; reintentar recupera sin perder el foco", async () => {
    servidor.fijas.set(`GET ${RUTA_ANIOS}`, () => json(500));
    montar();
    expect(screen.getByTestId("ui-loading")).toBeInTheDocument();
    expect(await screen.findByText("No se pudieron cargar los años tarifarios.")).toBeInTheDocument();
    servidor.fijas.clear();
    servidor.fijas.set(GET, () => json(500));
    await user.click(boton("Reintentar"));
    expect(await screen.findByText("No se pudieron cargar los valores del servicio FLIT.")).toBeInTheDocument();
    expect(screen.getByLabelText("Año tarifario")).toBeEnabled();
    servidor.fijas.clear();
    await user.click(boton("Reintentar"));
    expect(screen.getByRole("heading", { name: "Servicio FLIT" })).toHaveFocus();
    expect(await esperarCampo()).toHaveValue("111");
  });

  it("A-22: cada dato lleva su rótulo de tarjeta y los embudos se ocultan por debajo de 1024 px", async () => {
    montar();
    const fila = filaDe(await esperarCampo());
    for (const rotulo of ["Familia", "Valor (pesos)", "Actualizado"]) {
      expect(within(fila).getByText(rotulo)).toHaveClass("lg:hidden");
    }
    for (const c of ["Tipo", "Familia", "Valor (pesos)", "Actualizado"]) {
      expect(screen.getByLabelText(`Filtrar por ${c}`).closest(".max-lg\\:hidden")).not.toBeNull();
    }
  });
});

describe("§3.5 — guardar", () => {
  it("A-3: un solo PUT con las filas cambiadas; la respuesta queda en pantalla y el foco en Guardar", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "2.500");
    await escribir("Inscripción de prenda", "0");
    await barraDice("2 cambios sin guardar.");
    await guardar();
    expect(await screen.findByText("Valores del servicio FLIT guardados.")).toBeInTheDocument();
    expect(servidor.envios()).toEqual([
      [
        { procedureTypeId: "p1", amountCop: 2500, rowVersion: 1 },
        { procedureTypeId: "p2", amountCop: 0, rowVersion: null },
      ],
    ]);
    expect(campo("Matrícula inicial")).toHaveValue("2.500");
    expect(filaDe(campo("Inscripción de prenda"))).toHaveTextContent("Sin costo");
    expect(servidor.contar("GET", ruta())).toBe(1);
    await barraDice("No hay cambios por guardar.");
    expect(boton("Guardar")).toHaveFocus();
  });

  it("el segundo guardado lleva el rowVersion de la respuesta anterior", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await guardar();
    await barraDice("No hay cambios por guardar.");
    await escribir("Matrícula inicial", "333");
    await guardar();
    await waitFor(() => expect(servidor.envios()).toHaveLength(2));
    expect(servidor.envios()[1][0].rowVersion).toBe(2);
  });

  it("sin cambios, Guardar recibe el foco, explica por qué y no llama a la API", async () => {
    montar();
    await esperarCampo();
    const b = boton("Guardar");
    expect(b).toHaveAttribute("aria-disabled", "true");
    expect(b).toBeEnabled();
    expect(b).toHaveAccessibleDescription("No hay cambios por guardar.");
    await user.click(b);
    expect(servidor.envios()).toHaveLength(0);
    expect(screen.queryByRole("button", { name: "Descartar cambios" })).not.toBeInTheDocument();
  });

  it("escribir lo mismo con otro formato no es un cambio y Enter no guarda", async () => {
    servidor.estado.tipos["t1/2026"] = [conValor(2500)];
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "$ 2.500{Enter}");
    await user.tab();
    expect(boton("Guardar")).toHaveAttribute("aria-disabled", "true");
    await escribir("Matrícula inicial", "9{Enter}");
    expect(servidor.envios()).toHaveLength(0);
  });

  it("A-5: vaciar un valor guardado lo advierte en la celda y la barra, y envía null", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "");
    expect(texto(filaDe(campo("Matrícula inicial")))).toContain("Se retirará al guardar. Antes: $ 111.");
    await barraDice("1 cambio sin guardar. 1 se retira.");
    await guardar();
    await waitFor(() => expect(servidor.envios()).toEqual([[{ procedureTypeId: "p1", amountCop: null, rowVersion: 1 }]]));
    await waitFor(() => expect(filaDe(campo("Matrícula inicial"))).toHaveTextContent("Sin valor"));
  });

  it("cambiar un valor guardado muestra el anterior", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    expect(texto(filaDe(campo("Matrícula inicial")))).toContain("Antes: $ 111.");
  });

  it("A-8: una inválida en otra página impide guardar todo, recibe el foco y las demás conservan lo escrito", async () => {
    servidor.estado.tipos["t1/2026"] = doceTipos();
    montar();
    await esperarCampo("Tipo 1");
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    await escribir("Tipo 12", "1,5");
    await user.click(screen.getAllByLabelText("Página anterior")[0]);
    await escribir("Tipo 1", "700");
    await barraDice("2 cambios sin guardar. 1 está en otra página o fuera del filtro.");
    await guardar();
    expect(servidor.envios()).toHaveLength(0);
    expect(campo("Tipo 12")).toHaveFocus();
    expect(campo("Tipo 12")).toHaveValue("1,5");
    expect(campo("Tipo 12")).toBeInvalid();
    expect(barra()).toHaveTextContent("Hay 1 valor por corregir. No se guardó ningún cambio.");
    await escribir("Tipo 12", "800");
    await waitFor(() => expect(screen.queryByRole("button", { name: "Ir al siguiente" })).not.toBeInTheDocument());
    expect(barra()).not.toHaveTextContent("por corregir");
    await guardar();
    await waitFor(() => expect(servidor.envios()).toHaveLength(1));
    expect(servidor.envios()[0].map((i) => i.amountCop)).toEqual([700, 800]);
  });

  it("A-9: si un filtro la oculta, se quita, el aviso lo dice; Ir al siguiente repite la búsqueda", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "abc");
    await escribir("Traspaso estándar", "x");
    await filtrar("Familia", "Otros trámites");
    expect(nombres()).toEqual(["Inscripción de prenda"]);
    await guardar();
    expect(barra()).toHaveTextContent(
      "Hay 2 valores por corregir. No se guardó ningún cambio. Se quitaron los filtros para mostrarlo.",
    );
    expect(nombres()).toHaveLength(3);
    expect(campo("Matrícula inicial")).toHaveFocus();
    await escribir("Matrícula inicial", "5");
    await user.click(boton("Ir al siguiente"));
    expect(campo("Traspaso estándar")).toHaveFocus();
  });

  it("V-2: con varias inválidas en otra página, al guardar solo se anuncia el resumen de la barra", async () => {
    servidor.estado.tipos["t1/2026"] = doceTipos();
    montar();
    await esperarCampo("Tipo 1");
    await user.click(screen.getAllByLabelText("Página siguiente")[0]);
    await escribir("Tipo 11", "1,5");
    await escribir("Tipo 12", "x");
    await user.tab();
    // Al salir de cada campo su error sí se anuncia.
    expect(within(screen.getByRole("table")).getAllByRole("alert")).toHaveLength(2);
    await user.click(screen.getAllByLabelText("Página anterior")[0]);
    await guardar();
    expect(campo("Tipo 11")).toHaveFocus();
    expect(campo("Tipo 12")).toBeInvalid();
    expect(campo("Tipo 12")).toHaveAccessibleDescription(FORMATO);
    expect(screen.getAllByRole("alert")).toEqual([within(barra()).getByRole("alert")]);
  });

  it("V-1, V-7: el aviso se desplaza aparte de los botones y la celda inválida se lleva a la vista", async () => {
    const llevar = vi.fn();
    Element.prototype.scrollIntoView = llevar;
    try {
      montar();
      await esperarCampo();
      await escribir("Matrícula inicial", "abc");
      await guardar();
      expect(llevar.mock.contexts).toContain(campo("Matrícula inicial").closest("td"));
      expect(llevar).toHaveBeenCalledWith({ block: "nearest" });
      const zona = within(barra()).getByRole("alert").closest(".overflow-y-auto");
      expect(barra()).not.toHaveClass("overflow-y-auto");
      expect(zona).toContainElement(boton("Ir al siguiente"));
      expect(zona).not.toContainElement(boton("Guardar"));
    } finally {
      delete (Element.prototype as Partial<Element>).scrollIntoView;
    }
  });

  it.each([
    ["279000,50", "Tiene centavos. Escribe pesos enteros."],
    ["279.00", FORMATO],
    ["-5", FORMATO],
    ["1234567890123", "El valor máximo es 999.999.999.999."],
  ])("A-10: %s se rechaza sin alterar lo escrito", async (escrito, mensaje) => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", escrito);
    expect(campo("Matrícula inicial")).toBeValid();
    await user.tab();
    expect(campo("Matrícula inicial")).toHaveValue(escrito);
    expect(campo("Matrícula inicial")).toBeInvalid();
    expect(campo("Matrícula inicial")).toHaveAccessibleDescription(mensaje);
    await guardar();
    expect(servidor.envios()).toHaveLength(0);
  });

  it("A-10: pegar dos celdas se rechaza con el texto sin monto de ejemplo", async () => {
    montar();
    fireEvent.paste(await esperarCampo(), { clipboardData: { getData: () => "100\n200" } });
    expect(campo("Matrícula inicial")).toHaveAccessibleDescription(FORMATO);
    expect(campo("Matrícula inicial")).toHaveValue("111");
    expect(document.body).not.toHaveTextContent("279.000");
  });

  it("A-17: mientras guarda no se edita, no se cambia de año y no se envía dos veces; los filtros siguen", async () => {
    const espera = pendiente<Response>();
    servidor.fijas.set(PUT, () => espera.promesa);
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await guardar();
    await barraDice("Guardando…");
    expect(campo("Matrícula inicial")).toHaveAttribute("readonly");
    expect(screen.getByLabelText("Año tarifario")).toBeDisabled();
    expect(boton("Descartar cambios")).toBeDisabled();
    expect(boton("Guardar")).toHaveFocus();
    await user.click(boton("Guardar"));
    expect(servidor.envios()).toHaveLength(1);
    await filtrar("Familia", "Otros trámites");
    expect(nombres()).toEqual(["Inscripción de prenda"]);
    await act(async () => espera.resolver(json(500)));
    await barraDice("No se pudieron guardar los valores. Inténtalo de nuevo.");
    expect(screen.getByLabelText("Año tarifario")).toBeEnabled();
  });

  it("si falla con la pestaña oculta avisa con un toast y no mueve el foco", async () => {
    const espera = pendiente<Response>();
    servidor.fijas.set(PUT, () => espera.promesa);
    const { rerender } = montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await guardar();
    rerender(vista(false));
    boton("Guardar").blur();
    await act(async () => espera.resolver(json(409, { error: "conflicto_concurrencia" })));
    expect(screen.getAllByText(CONFLICTO)).toHaveLength(2);
    expect(document.body).toHaveFocus();
  });
});

describe("§3.7 y §4.3 — conflicto y errores", () => {
  it("A-11, A-18: un 409 conserva lo escrito; Recargar muestra el valor actual y el PUT lleva el rowVersion nuevo", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await escribir("Inscripción de prenda", "333");
    servidor.estado.tipos["t1/2026"][0] = conValor(999, { rowVersion: 7 });
    await guardar();
    await waitFor(() => expect(barra()).toHaveTextContent(CONFLICTO));
    expect(barra()).toHaveTextContent("Lo que escribiste se conserva.");
    expect(screen.queryByRole("button", { name: "Guardar" })).not.toBeInTheDocument();
    expect(boton("Recargar")).toHaveFocus();
    await user.click(boton("Recargar"));
    await waitFor(() =>
      expect(barra()).toHaveTextContent("Datos actualizados. 1 valor cambió mientras editabas. Revísalo antes de guardar."),
    );
    expect(boton("Guardar")).toHaveFocus();
    expect(campo("Matrícula inicial")).toHaveValue("222");
    expect(texto(filaDe(campo("Matrícula inicial")))).toContain("Otra persona lo cambió. Valor actual: $ 999.");
    await guardar();
    await waitFor(() => expect(servidor.envios()).toHaveLength(2));
    expect(servidor.envios()[1]).toEqual([
      { procedureTypeId: "p1", amountCop: 222, rowVersion: 7 },
      { procedureTypeId: "p2", amountCop: 333, rowVersion: null },
    ]);
  });

  it("si el servidor ya tiene lo escrito, no queda nada pendiente", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    servidor.estado.tipos["t1/2026"][0] = conValor(222, { rowVersion: 2 });
    await guardar();
    await user.click(await screen.findByRole("button", { name: "Recargar" }));
    await waitFor(() => expect(barra()).toHaveTextContent("Datos actualizados. No quedan cambios por guardar."));
    expect(boton("Guardar")).toHaveAttribute("aria-disabled", "true");
  });

  it("tipo_inactivo: al recargar, descarta y nombra el tipo que ya no se puede editar", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await escribir("Inscripción de prenda", "333");
    servidor.fijas.set(PUT, () => json(422, { error: "tipo_inactivo" }));
    await guardar();
    await waitFor(() =>
      expect(barra()).toHaveTextContent("Uno de los tipos de trámite ya no está disponible. Recarga para ver los actuales."),
    );
    servidor.estado.tipos["t1/2026"].splice(1, 1);
    await user.click(boton("Recargar"));
    await waitFor(() =>
      expect(barra()).toHaveTextContent(
        "Datos actualizados. Tus cambios siguen sin guardar. Se descartaron los cambios de Inscripción de prenda, porque ya no se pueden editar.",
      ),
    );
    expect(campo("Matrícula inicial")).toHaveValue("222");
  });

  it("CR-2: si al recargar no queda ninguna fila, se dice qué se descartó y el foco va al título", async () => {
    montar();
    await esperarCampo();
    await guardarConFallo(409, "conflicto_concurrencia");
    await screen.findByRole("button", { name: "Recargar" });
    servidor.estado.tipos["t1/2026"] = [];
    await user.click(boton("Recargar"));
    expect(await screen.findByText("No hay tipos de trámite activos.")).toBeInTheDocument();
    expect(
      screen.getByText(
        "Datos actualizados. No quedan cambios por guardar. Se descartaron los cambios de Matrícula inicial, porque ya no se pueden editar.",
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Servicio FLIT" })).toHaveFocus();
  });

  it("CR-2: abrir un año sin filas no mueve el foco", async () => {
    servidor.estado.tipos["t1/2026"] = [];
    montar();
    expect(await screen.findByText("No hay tipos de trámite activos.")).toBeInTheDocument();
    // Los efectos pendientes corren antes de comprobar.
    await act(async () => {});
    expect(document.body).toHaveFocus();
  });

  it("si la recarga falla, siguen la tabla, lo escrito y Recargar", async () => {
    montar();
    await esperarCampo();
    await guardarConFallo(409, "conflicto_concurrencia");
    await screen.findByRole("button", { name: "Recargar" });
    servidor.fijas.set(GET, () => json(500));
    await user.click(boton("Recargar"));
    await waitFor(() => expect(barra()).toHaveTextContent("No se pudieron recargar los valores. Inténtalo de nuevo."));
    expect(campo("Matrícula inicial")).toHaveValue("222");
    expect(boton("Recargar")).toHaveFocus();
  });

  it.each([
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
    [401, "otro", "Tu sesión expiró. Vuelve a iniciar sesión."],
    [403, "", "No tienes permiso para administrar el servicio FLIT."],
    [404, "compania_no_encontrada", "No se encontró la compañía."],
    [422, "compania_no_aplica", "Esta compañía es de Persona Natural. Sus tarifas se administran en Plataforma, Persona Natural."],
    [404, "anio_no_encontrado", "Ese año tarifario ya no existe. Elige otro."],
    [422, "anio_invalido", "El año tarifario no es válido."],
    [422, "tipo_no_encontrado", "Uno de los tipos de trámite ya no está disponible. Recarga para ver los actuales."],
    [422, "monto_invalido", "Hay un valor que no es válido. Usa pesos enteros de 0 a 999.999.999.999."],
    [422, "sin_cambios", "No hay cambios por guardar."],
    [422, "tipo_duplicado", "No se pudieron guardar los valores. Inténtalo de nuevo."],
    [500, "", "No se pudieron guardar los valores. Inténtalo de nuevo."],
  ])("A-12: al guardar, %i %s muestra su texto y conserva lo escrito", async (status, codigo, mensaje) => {
    montar();
    await esperarCampo();
    await guardarConFallo(status, codigo);
    await waitFor(() => expect(within(barra()).getByRole("alert")).toHaveTextContent(mensaje));
    expect(campo("Matrícula inicial")).toHaveValue("222");
  });

  it("anio_no_encontrado al guardar relee los años y conserva lo escrito aunque el año ya no esté", async () => {
    montar();
    await esperarCampo();
    servidor.estado.anios = [2025];
    await guardarConFallo(404, "anio_no_encontrado");
    await waitFor(() => expect(servidor.contar("GET", RUTA_ANIOS)).toBe(2));
    expect(campo("Matrícula inicial")).toHaveValue("222");
    expect(screen.getByLabelText("Año tarifario")).toHaveValue("2026");
  });

  it.each([
    [404, "compania_no_encontrada", "No se encontró la compañía.", false],
    [422, "compania_no_aplica", "Esta compañía es de Persona Natural. Sus tarifas se administran en Plataforma, Persona Natural.", false],
    [404, "anio_no_encontrado", "Ese año tarifario ya no existe. Elige otro.", false],
    [403, "", "No tienes permiso para administrar el servicio FLIT.", true],
  ])("A-12: al leer, %i %s muestra su texto sin tabla", async (status, codigo, mensaje, reintenta) => {
    servidor.fijas.set(GET, () => json(status, { error: codigo }));
    montar();
    expect(await screen.findByText(mensaje)).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
    expect(Boolean(screen.queryByRole("button", { name: "Reintentar" }))).toBe(reintenta);
  });
});

describe("§3.6 — no perder lo escrito", () => {
  it("A-13: cambiar de año con cambios pregunta; Seguir editando deja todo igual; Descartar y cambiar cambia", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    const selector = screen.getByLabelText("Año tarifario");
    selector.focus();
    await user.selectOptions(selector, "2025");
    const dialogo = screen.getByRole("dialog", { name: "Tienes cambios sin guardar" });
    expect(dialogo).toHaveTextContent("Si cambias de año se pierde 1 cambio de 2026.");
    expect(within(dialogo).getByRole("button", { name: "Seguir editando" })).toHaveFocus();
    await user.keyboard("{Escape}");
    expect(selector).toHaveValue("2026");
    expect(selector).toHaveFocus();
    expect(campo("Matrícula inicial")).toHaveValue("222");
    await user.selectOptions(selector, "2025");
    await user.click(boton("Descartar y cambiar"));
    expect(selector).toHaveValue("2025");
    expect(selector).toHaveFocus();
    expect(await esperarCampo()).toHaveValue("");
    await barraDice("No hay cambios por guardar.");
  });

  it("una lectura del año anterior que llega tarde no se muestra", async () => {
    const lenta = pendiente<Response>();
    servidor.fijas.set(GET, () => lenta.promesa);
    montar();
    await user.selectOptions(await screen.findByLabelText("Año tarifario"), "2025");
    expect(await esperarCampo()).toHaveValue("");
    await act(async () => lenta.resolver(json(200, { items: [conValor(999)] })));
    expect(campo("Matrícula inicial")).toHaveValue("");
  });

  it("A-18: Deshacer vuelve al valor guardado y lleva el foco al campo", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await user.click(boton("Deshacer el cambio de Matrícula inicial"));
    expect(campo("Matrícula inicial")).toHaveFocus();
    expect(campo("Matrícula inicial")).toHaveValue("111");
    expect(screen.queryByRole("button", { name: /^Deshacer/ })).not.toBeInTheDocument();
  });

  it("A-18: Descartar cambios confirma, limpia todo y deja el foco en Guardar", async () => {
    montar();
    await esperarCampo();
    await escribir("Matrícula inicial", "222");
    await escribir("Inscripción de prenda", "x");
    await user.click(boton("Descartar cambios"));
    const dialogo = screen.getByRole("dialog", { name: "Descartar cambios" });
    expect(dialogo).toHaveTextContent("Se pierden 2 cambios sin guardar.");
    await user.click(within(dialogo).getByRole("button", { name: "Descartar cambios" }));
    expect(campo("Matrícula inicial")).toHaveValue("111");
    expect(campo("Inscripción de prenda")).toHaveValue("");
    expect(campo("Inscripción de prenda")).toBeValid();
    expect(boton("Guardar")).toHaveFocus();
  });
});

describe("§4.1 — tipos inactivos y filtros", () => {
  it("A-19: un tipo inactivo con valor solo se puede retirar, con el foco siempre en un control", async () => {
    servidor.estado.tipos["t1/2026"].push(
      conValor(444, { procedureTypeId: "p9", name: "Tipo viejo", isActive: false, rowVersion: 3 }),
    );
    montar();
    await esperarCampo();
    expect(screen.queryByLabelText("Valor de Tipo viejo, en pesos")).not.toBeInTheDocument();
    const fila = filaDe(boton("Retirar el valor de Tipo viejo"));
    expect(texto(fila)).toContain("$ 444");
    expect(fila).toHaveTextContent("Inactivo");
    await user.click(boton("Retirar el valor de Tipo viejo"));
    expect(texto(fila)).toContain("Se retirará al guardar. Antes: $ 444.");
    expect(boton("Deshacer el cambio de Tipo viejo")).toHaveFocus();
    await user.click(boton("Deshacer el cambio de Tipo viejo"));
    expect(boton("Retirar el valor de Tipo viejo")).toHaveFocus();
    await user.click(boton("Retirar el valor de Tipo viejo"));
    await guardar();
    await waitFor(() => expect(servidor.envios()).toEqual([[{ procedureTypeId: "p9", amountCop: null, rowVersion: 3 }]]));
    await waitFor(() => expect(nombres()).not.toContain("Tipo viejoInactivo"));
  });

  it("A-20: Sin valor lista lo que falta y escribir en una de esas filas no la saca de la vista", async () => {
    montar();
    await esperarCampo();
    await filtrar("Valor (pesos)", "Sin valor");
    expect(nombres()).toEqual(["Inscripción de prenda"]);
    expect(screen.getByText("Se muestran 1 de 3.")).toBeInTheDocument();
    await escribir("Inscripción de prenda", "5");
    expect(nombres()).toEqual(["Inscripción de prenda"]);
    await user.click(boton("Limpiar filtros"));
    expect(screen.getByRole("heading", { name: "Servicio FLIT" })).toHaveFocus();
    expect(nombres()).toHaveLength(3);
  });

  it("A-21: un filtro sin coincidencias conserva la cabecera y se ve sin desplazar", async () => {
    servidor.estado.tipos["t1/2026"] = [tipo()];
    montar();
    await esperarCampo();
    await filtrar("Valor (pesos)", "Con valor");
    const vacio = screen.getByText("Ningún registro coincide con los filtros");
    expect(vacio.closest(".lg\\:sticky")).toHaveClass("lg:left-0", "lg:w-fit");
    expect(screen.getAllByRole("columnheader")).toHaveLength(4);
  });
});
