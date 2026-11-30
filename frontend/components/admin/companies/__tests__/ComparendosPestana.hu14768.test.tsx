// HU #14768 (Feature #14766, Épica #12553) AC2-AC6 — pestaña «Comparendos» de la ficha: NITs monitoreados (listado, alta,
// edición, baja) y frecuencia de consulta. La API de core-api (que replica la de core-comparendos) es un doble.
//
// Uso de ejemplo:
//   pnpm exec vitest run components/admin/companies/__tests__/ComparendosPestana.hu14768.test.tsx
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ComparendosTab } from "../comparendos/ComparendosTab";
import { ApiError, type ComparendosConsultasVista, type ComparendosNit } from "@/lib/api/types";
import {
  changeComparendosConsultas,
  createComparendosNit,
  deleteComparendosNit,
  getComparendosConsultas,
  listComparendosNits,
  saveComparendosCanal,
  updateComparendosNit,
} from "@/lib/api/admin-comparendos";

vi.mock("@/lib/api/admin-comparendos", async (importOriginal) => {
  const real = await importOriginal<typeof import("@/lib/api/admin-comparendos")>();
  return {
    ...real,
    listComparendosNits: vi.fn(),
    createComparendosNit: vi.fn(),
    updateComparendosNit: vi.fn(),
    deleteComparendosNit: vi.fn(),
    getComparendosConsultas: vi.fn(),
    saveComparendosCanal: vi.fn(),
    changeComparendosConsultas: vi.fn(),
  };
});

const TENANT = "22222222-2222-2222-2222-222222222222";

const nit = (id: string, numero: string, titular: string | null, activo = true): ComparendosNit => ({
  id,
  tipoDocumento: "NIT",
  numeroBase: numero.split("-")[0].replace(/\./g, ""),
  digitoVerificacion: numero.split("-")[1] ?? null,
  numero,
  nombreTitular: titular,
  activo,
  creadoEn: "2026-11-01T10:00:00Z",
  comparendosActivos: 0,
  consultaContratoApi: false,
  consultaAutomatica: true,
});

const NITS = [nit("n1", "900.123.456-8", "Transportes Andes"), nit("n2", "800.000.001-1", null, false)];

const canal = (extra: Partial<ComparendosConsultasVista["canales"][number]> = {}): ComparendosConsultasVista["canales"][number] => ({
  canal: "nit",
  etiqueta: "Consulta por NIT",
  configurado: false,
  encendido: false,
  modo: "HorasFijas",
  horas: [],
  intervaloMinutos: null,
  desde: null,
  hasta: null,
  soloDiasHabiles: true,
  descripcion: null,
  ultimaConsulta: null,
  ultimoResultado: null,
  proximaConsulta: null,
  proveedor: null,
  ...extra,
});

const vista = (extra: Partial<ComparendosConsultasVista> = {}): ComparendosConsultasVista => ({
  estado: "Borrador",
  activadaEn: null,
  canales: [canal()],
  productoHabilitado: true,
  proveedores: [
    { clave: "verifik", nombre: "Verifik", canales: ["nit"], conectado: true, motivo: null },
    { clave: "otro", nombre: "Otro", canales: ["nit"], conectado: false, motivo: "Sin credenciales" },
  ],
  ...extra,
});

function apiError(status: number, code: string, error = "x") {
  return new ApiError(status, error, { code, error });
}

function renderTab() {
  return render(
    <ToastProvider>
      <ComparendosTab tenantId={TENANT} />
    </ToastProvider>,
  );
}

const seccion = (nombre: RegExp) => screen.getByRole("region", { name: nombre });

beforeEach(() => {
  vi.clearAllMocks();
  window.localStorage.clear();
  vi.mocked(listComparendosNits).mockResolvedValue(NITS);
  vi.mocked(getComparendosConsultas).mockResolvedValue(vista());
});

describe("HU14768 AC2 listado de NITs", () => {
  it("HU14768 AC2: tabla con razón social, tipo, número, estado y botón «Acciones», con «Filas por página»", async () => {
    renderTab();
    const tabla = await screen.findByRole("table", { name: /documentos monitoreados de la compañía/i });
    expect(within(tabla).getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Nombre o razón social",
      "Tipo",
      "Número",
      "Estado",
      "Acciones",
    ]);
    expect(listComparendosNits).toHaveBeenCalledWith(TENANT, {}, expect.anything());
    const fila = screen.getByRole("row", { name: /900\.123\.456-8/ });
    expect(within(fila).getByText("Transportes Andes")).toBeInTheDocument();
    expect(within(fila).getByText("Activo")).toBeInTheDocument();
    expect(within(screen.getByRole("row", { name: /800\.000\.001-1/ })).getByText("Inactivo")).toBeInTheDocument();
    expect(within(fila).getByRole("button", { name: /acciones de 900\.123\.456-8/i })).toBeInTheDocument();
    expect(screen.getAllByText(/filas por página/i).length).toBeGreaterThan(0);
  });
});

describe("HU14768 AC3 agregar y editar NIT", () => {
  it("HU14768 AC3: guarda un NIT válido y confirma", async () => {
    const ue = userEvent.setup();
    vi.mocked(createComparendosNit).mockResolvedValue(nit("n3", "901.000.002-5", "Nueva"));
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /agregar documento/i }));
    const dialog = await screen.findByRole("dialog", { name: /agregar documento/i });
    await ue.type(within(dialog).getByLabelText(/número de documento/i), "901.000.002-5");
    await ue.type(within(dialog).getByLabelText(/razón social/i), "Nueva");
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));

    expect(createComparendosNit).toHaveBeenCalledWith(TENANT, { tipoDocumento: "NIT", numero: "901.000.002-5", nombreTitular: "Nueva" });
    expect(await screen.findByText("Documento agregado.")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("dialog", { name: /agregar documento/i })).not.toBeInTheDocument());
    expect(listComparendosNits).toHaveBeenCalledTimes(2);
  });

  it("HU14768 AC3: NIT repetido o dígito inválido muestran un mensaje claro y conservan lo escrito", async () => {
    const ue = userEvent.setup();
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /agregar documento/i }));
    const dialog = await screen.findByRole("dialog", { name: /agregar documento/i });
    const numero = within(dialog).getByLabelText(/número de documento/i);
    await ue.type(numero, "900.123.456-8");

    vi.mocked(createComparendosNit).mockRejectedValueOnce(apiError(409, "YA_MONITOREADO"));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));
    expect(await within(dialog).findByText(/ya está monitoreado/i)).toBeInTheDocument();

    vi.mocked(createComparendosNit).mockRejectedValueOnce(apiError(422, "DV_INVALIDO"));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));
    expect(await within(dialog).findByText(/dígito de verificación no es válido/i)).toBeInTheDocument();
    expect(numero).toHaveValue("900.123.456-8");
  });

  it("HU14768 AC3: edita razón social y estado; el número no se edita", async () => {
    const ue = userEvent.setup();
    vi.mocked(updateComparendosNit).mockResolvedValue(nit("n1", "900.123.456-8", "Andes SAS", false));
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /editar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /editar documento/i });
    expect(within(dialog).queryByLabelText(/número de documento/i)).not.toBeInTheDocument();
    const razon = within(dialog).getByLabelText(/razón social/i);
    await ue.clear(razon);
    await ue.type(razon, "Andes SAS");
    await ue.click(within(dialog).getByRole("checkbox", { name: /activo/i }));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));

    expect(updateComparendosNit).toHaveBeenCalledWith(TENANT, "n1", { activo: false, nombreTitular: "Andes SAS" });
    expect(await screen.findByText("Documento actualizado.")).toBeInTheDocument();
  });

  it("al editar, «Guardar» solo se habilita si hay cambios", async () => {
    const ue = userEvent.setup();
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /editar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /editar documento/i });
    const guardar = within(dialog).getByRole("button", { name: /^guardar$/i });
    expect(guardar).toBeDisabled();
    await ue.type(within(dialog).getByLabelText(/razón social/i), "X");
    expect(guardar).toBeEnabled();
  });
});

describe("HU14768 AC4 eliminar NIT", () => {
  it("HU14768 AC4: pide confirmación, elimina y recarga la tabla", async () => {
    const ue = userEvent.setup();
    vi.mocked(deleteComparendosNit).mockResolvedValue(undefined);
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /eliminar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /eliminar documento/i });
    expect(within(dialog).getByText(/historial se conserva/i)).toBeInTheDocument();
    expect(deleteComparendosNit).not.toHaveBeenCalled();

    vi.mocked(listComparendosNits).mockResolvedValue([NITS[1]]);
    await ue.click(within(dialog).getByRole("button", { name: /^eliminar$/i }));

    expect(deleteComparendosNit).toHaveBeenCalledWith(TENANT, "n1");
    expect(await screen.findByText("Documento eliminado.")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("row", { name: /900\.123\.456-8/ })).not.toBeInTheDocument());
    expect(screen.getByRole("row", { name: /800\.000\.001-1/ })).toBeInTheDocument();
  });

  it("HU14768 AC4: si falla, deja el NIT y explica el motivo", async () => {
    const ue = userEvent.setup();
    vi.mocked(deleteComparendosNit).mockRejectedValue(apiError(404, "NO_ENCONTRADO", "El NIT ya no existe."));
    renderTab();
    await screen.findByRole("table", { name: /documentos monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /eliminar/i }));
    const dialog = await screen.findByRole("dialog", { name: /eliminar documento/i });
    await ue.click(within(dialog).getByRole("button", { name: /^eliminar$/i }));
    expect(await within(dialog).findByText(/ya no existe/i)).toBeInTheDocument();
  });
});

describe("HU14768 AC5 frecuencia de consulta", () => {
  const configurado = (extra: Partial<ComparendosConsultasVista["canales"][number]> = {}) =>
    canal({ configurado: true, encendido: true, horas: ["07:00"], proveedor: "verifik", ...extra });
  const abrir = async (ue: ReturnType<typeof userEvent.setup>, nombre: RegExp) => {
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await ue.click(await within(frecuencia).findByRole("button", { name: nombre }));
    return screen.findByRole("dialog");
  };

  it("sin configurar: estado general «Sin configurar», tarjeta con «Configurar» y sin botón de pausa", async () => {
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(frecuencia).findAllByText("Sin configurar")).toHaveLength(2);
    expect(within(frecuencia).getByRole("button", { name: /configurar consulta por nit/i })).toBeInTheDocument();
    expect(within(frecuencia).queryByRole("button", { name: /^(pausar|reanudar)$/i })).not.toBeInTheDocument();
  });

  it("resumen general y por canal: «Consultas activas», horario legible, Última y Próxima", async () => {
    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({
        estado: "Activa",
        canales: [
          configurado({ horas: ["07:00", "13:00"], ultimaConsulta: "2026-11-30T13:00:00+00:00", ultimoResultado: "Exitoso", proximaConsulta: "2026-12-01T07:00:00" }),
          canal({ canal: "placa", etiqueta: "Consulta por placa", configurado: true, encendido: false, modo: "Intervalo", intervaloMinutos: 60, desde: "07:00", hasta: "18:00", soloDiasHabiles: false, proveedor: "verifik" }),
        ],
      }),
    );
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(frecuencia).findByText("Consultas activas")).toBeInTheDocument();
    expect(within(frecuencia).getByText(/^Consulta por NIT a las 07:00 y 13:00, solo días hábiles$/)).toBeInTheDocument();
    expect(within(frecuencia).getByText(/A las 07:00 y 13:00 · solo días hábiles/)).toBeInTheDocument();
    expect(within(frecuencia).getByText(/Última: 30\/11\/2026 08:00 · Exitosa · Próxima: 01\/12\/2026 07:00/)).toBeInTheDocument();
    expect(within(frecuencia).getByText("Encendido")).toBeInTheDocument();
    expect(within(frecuencia).getByText("Apagado")).toBeInTheDocument();
    expect(within(frecuencia).getByText(/Cada 60 min de 07:00 a 18:00 · todos los días/)).toBeInTheDocument();
    expect(within(frecuencia).getByText(/Última: nunca · Próxima: —/)).toBeInTheDocument();
  });

  it("el modal abre con «Guardar» deshabilitado sin cambios y sin horas no deja guardar", async () => {
    const ue = userEvent.setup();
    renderTab();
    const dialog = await abrir(ue, /configurar consulta por nit/i);
    const guardar = within(dialog).getByRole("button", { name: /^guardar$/i });
    expect(guardar).toBeDisabled();
    await ue.selectOptions(within(dialog).getByLabelText(/proveedor/i), "verifik");
    await ue.click(within(dialog).getByRole("switch", { name: /consultar este canal/i }));
    expect(within(dialog).getByText(/agrega al menos una hora/i)).toBeInTheDocument();
    expect(guardar).toBeDisabled();
    expect(saveComparendosCanal).not.toHaveBeenCalled();
  });

  it("la hora se elige con selectores (sin texto libre): se agrega, no se duplica y los chips quedan ordenados", async () => {
    const ue = userEvent.setup();
    renderTab();
    const dialog = await abrir(ue, /configurar consulta por nit/i);
    expect(within(dialog).queryByRole("textbox", { name: /hora/i })).not.toBeInTheDocument();
    const agregar = async (h: string, m: string) => {
      await ue.selectOptions(within(dialog).getByLabelText(/^hora$/i), h);
      await ue.selectOptions(within(dialog).getByLabelText(/^minutos$/i), m);
      await ue.click(within(dialog).getByRole("button", { name: `Agregar ${h}:${m}` }));
    };
    await agregar("13", "30");
    await agregar("07", "00");
    await agregar("09", "15");
    const chips = within(within(dialog).getByRole("list", { name: /horas elegidas/i })).getAllByRole("listitem");
    expect(chips.map((c) => c.textContent)).toEqual(["07:00", "09:15", "13:30"]);
    // 13:30 sigue elegida: el botón se deshabilita y avisa
    await ue.selectOptions(within(dialog).getByLabelText(/^hora$/i), "13");
    await ue.selectOptions(within(dialog).getByLabelText(/^minutos$/i), "30");
    expect(within(dialog).getByRole("button", { name: "Agregar 13:30" })).toBeDisabled();
    expect(within(dialog).getByText(/13:30 ya está en la lista/i)).toBeInTheDocument();
    await ue.click(within(dialog).getByRole("button", { name: "Quitar 09:15" }));
    expect(within(dialog).queryByText("09:15")).not.toBeInTheDocument();
  });

  it("intervalo: «Desde» igual o posterior a «Hasta» muestra el mensaje y no deja guardar", async () => {
    const ue = userEvent.setup();
    renderTab();
    const dialog = await abrir(ue, /configurar consulta por nit/i);
    await ue.selectOptions(within(dialog).getByLabelText(/proveedor/i), "verifik");
    await ue.selectOptions(within(dialog).getByLabelText(/^agenda$/i), "Intervalo");
    await ue.selectOptions(within(dialog).getByLabelText(/^cada$/i), "120");
    await ue.selectOptions(within(dialog).getByLabelText(/^desde$/i), "10:00");
    await ue.selectOptions(within(dialog).getByLabelText(/^hasta$/i), "09:30");
    expect(within(dialog).getByText("«Hasta» debe ser posterior a «Desde».")).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: /^guardar$/i })).toBeDisabled();
    await ue.selectOptions(within(dialog).getByLabelText(/^hasta$/i), "18:00");
    expect(within(dialog).queryByText(/debe ser posterior/)).not.toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: /^guardar$/i })).toBeEnabled();
  });

  it("guardar un canal encendido con las consultas sin activar las activa en el mismo paso", async () => {
    const ue = userEvent.setup();
    vi.mocked(saveComparendosCanal).mockResolvedValue({});
    vi.mocked(changeComparendosConsultas).mockResolvedValue({});
    renderTab();
    const dialog = await abrir(ue, /configurar consulta por nit/i);
    await ue.selectOptions(within(dialog).getByLabelText(/proveedor/i), "verifik");
    await ue.click(within(dialog).getByRole("button", { name: "Agregar 07:00" }));
    await ue.click(within(dialog).getByRole("switch", { name: /consultar este canal/i }));
    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Activa", canales: [configurado()] }));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));

    await waitFor(() => expect(changeComparendosConsultas).toHaveBeenCalledWith(TENANT, "activar"));
    expect(saveComparendosCanal).toHaveBeenCalledWith(TENANT, "nit", {
      encendido: true,
      proveedor: "verifik",
      modo: "HorasFijas",
      horas: ["07:00"],
      intervaloMinutos: null,
      desde: null,
      hasta: null,
      soloDiasHabiles: true,
    });
    expect(await screen.findByText("Canal guardado y consultas activadas.")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(await screen.findByText("Consultas activas")).toBeInTheDocument();
  });

  it("guardar con las consultas ya activas no vuelve a activarlas", async () => {
    const ue = userEvent.setup();
    vi.mocked(saveComparendosCanal).mockResolvedValue({});
    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Activa", canales: [configurado()] }));
    renderTab();
    const dialog = await abrir(ue, /editar consulta por nit/i);
    await ue.selectOptions(within(dialog).getByLabelText(/^hora$/i), "09");
    await ue.click(within(dialog).getByRole("button", { name: "Agregar 09:00" }));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));
    expect(await screen.findByText("Canal guardado.")).toBeInTheDocument();
    expect(changeComparendosConsultas).not.toHaveBeenCalled();
  });

  it("si no queda ningún canal encendido con las consultas activas, sugiere pausar", async () => {
    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Activa", canales: [configurado({ encendido: false })] }));
    renderTab();
    expect(await screen.findByText(/no queda ningún canal encendido/i)).toBeInTheDocument();
  });

  it("se puede pausar y reanudar desde el estado general", async () => {
    const ue = userEvent.setup();
    vi.mocked(changeComparendosConsultas).mockResolvedValue({});
    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Activa", canales: [configurado()] }));
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    const pausar = await within(frecuencia).findByRole("button", { name: /^pausar$/i });
    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Pausada", canales: [configurado()] }));
    await ue.click(pausar);
    expect(changeComparendosConsultas).toHaveBeenCalledWith(TENANT, "pausar");
    expect(await within(frecuencia).findByText("Consultas pausadas")).toBeInTheDocument();

    vi.mocked(getComparendosConsultas).mockResolvedValue(vista({ estado: "Activa", canales: [configurado()] }));
    await ue.click(within(frecuencia).getByRole("button", { name: /^reanudar$/i }));
    expect(changeComparendosConsultas).toHaveBeenCalledWith(TENANT, "activar");
    expect(await within(frecuencia).findByText("Consultas activas")).toBeInTheDocument();
  });

  it("«Última» es «nunca» si solo hubo un ciclo manual", async () => {
    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({ canales: [configurado({ ultimaConsulta: null, ultimoResultado: "Exitoso" })] }),
    );
    renderTab();
    const f1 = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(f1).findByText(/Última: nunca · Próxima: —/)).toBeInTheDocument();
  });

  it("proveedor no conectado: no se elige y se explica por qué; el simulado se ve como «Simulado (pruebas)»", async () => {
    const ue = userEvent.setup();
    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({
        proveedores: [
          { clave: "sim", nombre: "Verifik Simulado", canales: ["nit"], conectado: true, motivo: null },
          { clave: "otro", nombre: "Otro", canales: ["nit"], conectado: false, motivo: "Sin credenciales" },
        ],
      }),
    );
    renderTab();
    const dialog = await abrir(ue, /configurar consulta por nit/i);
    expect(within(dialog).getByRole("option", { name: "Simulado (pruebas)" })).toBeEnabled();
    expect(within(dialog).getByRole("option", { name: /otro \(no conectado\)/i })).toBeDisabled();
    expect(within(dialog).getByText(/sin credenciales/i)).toBeInTheDocument();
  });
});

describe("HU14768 AC6 estados de UI", () => {
  it("HU14768 AC6: mientras carga muestra el indicador de cada sección", () => {
    vi.mocked(listComparendosNits).mockReturnValue(new Promise(() => {}));
    vi.mocked(getComparendosConsultas).mockReturnValue(new Promise(() => {}));
    renderTab();
    expect(screen.getByText(/cargando documentos/i)).toBeInTheDocument();
    expect(screen.getByText(/cargando frecuencia de consulta/i)).toBeInTheDocument();
  });

  it("HU14768 AC6: vacío en NITs", async () => {
    vi.mocked(listComparendosNits).mockResolvedValue([]);
    renderTab();
    expect(await screen.findByText(/no tiene documentos monitoreados/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /agregar documento/i })).toBeInTheDocument();
  });

  it("HU14768 AC6: error con «Reintentar» si Comparendos no responde (503), sin romper la otra sección", async () => {
    const ue = userEvent.setup();
    vi.mocked(listComparendosNits).mockRejectedValueOnce(apiError(503, "comparendos_unavailable"));
    renderTab();
    const nits = await screen.findByRole("region", { name: /documentos monitoreados/i });
    expect(await within(nits).findByText(/comparendos no responde/i)).toBeInTheDocument();
    // La frecuencia sigue funcionando.
    expect(await within(seccion(/frecuencia de consulta/i)).findByText("Consulta por NIT")).toBeInTheDocument();
    await ue.click(within(nits).getByRole("button", { name: /reintentar/i }));
    expect(await within(nits).findByRole("table")).toBeInTheDocument();
  });

  it("HU14768 AC6: error con «Reintentar» en la frecuencia de consulta", async () => {
    const ue = userEvent.setup();
    vi.mocked(getComparendosConsultas).mockRejectedValueOnce(apiError(503, "comparendos_unavailable"));
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(frecuencia).findByText(/comparendos no responde/i)).toBeInTheDocument();
    await ue.click(within(frecuencia).getByRole("button", { name: /reintentar/i }));
    expect(await within(frecuencia).findByText("Consulta por NIT")).toBeInTheDocument();
  });
});
