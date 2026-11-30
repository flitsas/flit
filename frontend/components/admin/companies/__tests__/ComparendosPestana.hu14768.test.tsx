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
    const tabla = await screen.findByRole("table", { name: /nits monitoreados de la compañía/i });
    expect(within(tabla).getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Razón social",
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
    await screen.findByRole("table", { name: /nits monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /agregar nit/i }));
    const dialog = await screen.findByRole("dialog", { name: /agregar nit/i });
    await ue.type(within(dialog).getByLabelText(/número de documento/i), "901.000.002-5");
    await ue.type(within(dialog).getByLabelText(/razón social/i), "Nueva");
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));

    expect(createComparendosNit).toHaveBeenCalledWith(TENANT, { tipoDocumento: "NIT", numero: "901.000.002-5", nombreTitular: "Nueva" });
    expect(await screen.findByText("NIT agregado.")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("dialog", { name: /agregar nit/i })).not.toBeInTheDocument());
    expect(listComparendosNits).toHaveBeenCalledTimes(2);
  });

  it("HU14768 AC3: NIT repetido o dígito inválido muestran un mensaje claro y conservan lo escrito", async () => {
    const ue = userEvent.setup();
    renderTab();
    await screen.findByRole("table", { name: /nits monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /agregar nit/i }));
    const dialog = await screen.findByRole("dialog", { name: /agregar nit/i });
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
    await screen.findByRole("table", { name: /nits monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /editar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /editar nit/i });
    expect(within(dialog).queryByLabelText(/número de documento/i)).not.toBeInTheDocument();
    const razon = within(dialog).getByLabelText(/razón social/i);
    await ue.clear(razon);
    await ue.type(razon, "Andes SAS");
    await ue.click(within(dialog).getByRole("checkbox", { name: /activo/i }));
    await ue.click(within(dialog).getByRole("button", { name: /^guardar$/i }));

    expect(updateComparendosNit).toHaveBeenCalledWith(TENANT, "n1", { activo: false, nombreTitular: "Andes SAS" });
    expect(await screen.findByText("NIT actualizado.")).toBeInTheDocument();
  });

  it("al editar, «Guardar» solo se habilita si hay cambios", async () => {
    const ue = userEvent.setup();
    renderTab();
    await screen.findByRole("table", { name: /nits monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /editar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /editar nit/i });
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
    await screen.findByRole("table", { name: /nits monitoreados/i });

    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /eliminar 900\.123\.456-8/i }));
    const dialog = await screen.findByRole("dialog", { name: /eliminar nit/i });
    expect(within(dialog).getByText(/historial se conserva/i)).toBeInTheDocument();
    expect(deleteComparendosNit).not.toHaveBeenCalled();

    vi.mocked(listComparendosNits).mockResolvedValue([NITS[1]]);
    await ue.click(within(dialog).getByRole("button", { name: /^eliminar$/i }));

    expect(deleteComparendosNit).toHaveBeenCalledWith(TENANT, "n1");
    expect(await screen.findByText("NIT eliminado.")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole("row", { name: /900\.123\.456-8/ })).not.toBeInTheDocument());
    expect(screen.getByRole("row", { name: /800\.000\.001-1/ })).toBeInTheDocument();
  });

  it("HU14768 AC4: si falla, deja el NIT y explica el motivo", async () => {
    const ue = userEvent.setup();
    vi.mocked(deleteComparendosNit).mockRejectedValue(apiError(404, "NO_ENCONTRADO", "El NIT ya no existe."));
    renderTab();
    await screen.findByRole("table", { name: /nits monitoreados/i });
    await ue.click(screen.getByRole("button", { name: /acciones de 900\.123\.456-8/i }));
    await ue.click(await screen.findByRole("menuitem", { name: /eliminar/i }));
    const dialog = await screen.findByRole("dialog", { name: /eliminar nit/i });
    await ue.click(within(dialog).getByRole("button", { name: /^eliminar$/i }));
    expect(await within(dialog).findByText(/ya no existe/i)).toBeInTheDocument();
  });
});

describe("HU14768 AC5 frecuencia de consulta", () => {
  it("HU14768 AC5: sin configuración no hay valor por defecto: sin horas no se puede guardar y no se puede activar", async () => {
    const ue = userEvent.setup();
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await within(frecuencia).findByText("Consulta por NIT");
    expect(within(frecuencia).getByText("Sin activar")).toBeInTheDocument();
    expect(within(frecuencia).getByRole("button", { name: /activar consultas/i })).toBeDisabled();

    // Elegir proveedor y encender sin horas: avisa y no deja guardar.
    await ue.selectOptions(within(frecuencia).getByLabelText(/proveedor/i), "verifik");
    await ue.click(within(frecuencia).getByRole("switch", { name: /consultar este canal/i }));
    expect(within(frecuencia).getByText(/agrega al menos una hora/i)).toBeInTheDocument();
    expect(within(frecuencia).getByRole("button", { name: /guardar canal/i })).toBeDisabled();
    expect(saveComparendosCanal).not.toHaveBeenCalled();
  });

  it("HU14768 AC5: valida el formato HH:mm de la hora", async () => {
    const ue = userEvent.setup();
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await within(frecuencia).findByText("Consulta por NIT");
    await ue.type(within(frecuencia).getByLabelText(/nueva hora/i), "25:99");
    await ue.click(within(frecuencia).getByRole("button", { name: /agregar hora/i }));
    expect(within(frecuencia).getByText(/escribe la hora como hh:mm/i)).toBeInTheDocument();
  });

  it("HU14768 AC5: guarda el canal con su agenda y, tras confirmar, activa las consultas", async () => {
    const ue = userEvent.setup();
    vi.mocked(saveComparendosCanal).mockResolvedValue({});
    vi.mocked(changeComparendosConsultas).mockResolvedValue({});
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await within(frecuencia).findByText("Consulta por NIT");

    await ue.selectOptions(within(frecuencia).getByLabelText(/proveedor/i), "verifik");
    await ue.type(within(frecuencia).getByLabelText(/nueva hora/i), "7:00");
    await ue.click(within(frecuencia).getByRole("button", { name: /agregar hora/i }));
    expect(within(frecuencia).getByText("07:00")).toBeInTheDocument();
    await ue.click(within(frecuencia).getByRole("switch", { name: /consultar este canal/i }));

    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({
        canales: [
          canal({ configurado: true, encendido: true, horas: ["07:00"], proveedor: "verifik", proximaConsulta: "2026-12-01T07:00:00" }),
        ],
      }),
    );
    await ue.click(within(frecuencia).getByRole("button", { name: /guardar canal/i }));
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
    expect(await screen.findByText("Consulta por NIT: guardado.")).toBeInTheDocument();
    expect(await within(frecuencia).findByText(/01\/12\/2026 07:00/)).toBeInTheDocument();

    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({ estado: "Activa", activadaEn: "2026-11-30T10:00:00Z", canales: [canal({ configurado: true, encendido: true, horas: ["07:00"], proveedor: "verifik" })] }),
    );
    await ue.click(within(frecuencia).getByRole("button", { name: /activar consultas/i }));
    const dialog = await screen.findByRole("dialog", { name: /¿activar las consultas\?/i });
    expect(within(dialog).getByText(/1 canal encendido/i)).toBeInTheDocument();
    expect(changeComparendosConsultas).not.toHaveBeenCalled();
    await ue.click(within(dialog).getByRole("button", { name: /sí, activar/i }));
    expect(changeComparendosConsultas).toHaveBeenCalledWith(TENANT, "activar");
    expect(await within(frecuencia).findByText("Activa")).toBeInTheDocument();
    expect(within(frecuencia).getByRole("button", { name: /pausar consultas/i })).toBeInTheDocument();
  });

  it("HU14768 AC5: se puede pausar con confirmación", async () => {
    const ue = userEvent.setup();
    vi.mocked(changeComparendosConsultas).mockResolvedValue({});
    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({ estado: "Activa", canales: [canal({ configurado: true, encendido: true, horas: ["07:00"], proveedor: "verifik" })] }),
    );
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await ue.click(await within(frecuencia).findByRole("button", { name: /pausar consultas/i }));
    const dialog = await screen.findByRole("dialog", { name: /¿pausar las consultas\?/i });
    await ue.click(within(dialog).getByRole("button", { name: /sí, pausar/i }));
    expect(changeComparendosConsultas).toHaveBeenCalledWith(TENANT, "pausar");
  });

  it("«Última» es «nunca» si solo hubo un ciclo manual, y con consulta muestra fecha y resultado", async () => {
    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({ canales: [canal({ ultimaConsulta: null, ultimoResultado: "Exitoso" })] }),
    );
    const { unmount } = renderTab();
    const f1 = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(f1).findByText(/Última: nunca · Próxima: —/)).toBeInTheDocument();
    unmount();

    vi.mocked(getComparendosConsultas).mockResolvedValue(
      vista({
        canales: [
          canal({ ultimaConsulta: "2026-11-30T13:00:00+00:00", ultimoResultado: "Exitoso", proximaConsulta: "2026-12-01T08:00:00-05:00" }),
        ],
      }),
    );
    renderTab();
    const f2 = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    expect(await within(f2).findByText(/Última: 30\/11\/2026 08:00 · Exitosa · Próxima: 01\/12\/2026 08:00/)).toBeInTheDocument();
  });

  it("HU14768 AC5: un proveedor no conectado no se puede elegir y se explica por qué", async () => {
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await within(frecuencia).findByText("Consulta por NIT");
    expect(within(frecuencia).getByRole("option", { name: /otro \(no conectado\)/i })).toBeDisabled();
    expect(within(frecuencia).getByText(/sin credenciales/i)).toBeInTheDocument();
  });
});

describe("HU14768 AC6 estados de UI", () => {
  it("HU14768 AC6: mientras carga muestra el indicador de cada sección", () => {
    vi.mocked(listComparendosNits).mockReturnValue(new Promise(() => {}));
    vi.mocked(getComparendosConsultas).mockReturnValue(new Promise(() => {}));
    renderTab();
    expect(screen.getByText(/cargando nits/i)).toBeInTheDocument();
    expect(screen.getByText(/cargando frecuencia de consulta/i)).toBeInTheDocument();
  });

  it("HU14768 AC6: vacío en NITs", async () => {
    vi.mocked(listComparendosNits).mockResolvedValue([]);
    renderTab();
    expect(await screen.findByText(/no tiene nits monitoreados/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /agregar nit/i })).toBeInTheDocument();
  });

  it("HU14768 AC6: error con «Reintentar» si Comparendos no responde (503), sin romper la otra sección", async () => {
    const ue = userEvent.setup();
    vi.mocked(listComparendosNits).mockRejectedValueOnce(apiError(503, "comparendos_unavailable"));
    renderTab();
    const nits = await screen.findByRole("region", { name: /nits monitoreados/i });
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

  it("«Guardar canal» está deshabilitado mientras no haya cambios en ese canal", async () => {
    const ue = userEvent.setup();
    renderTab();
    const frecuencia = await screen.findByRole("region", { name: /frecuencia de consulta/i });
    await within(frecuencia).findByText("Consulta por NIT");
    const guardar = within(frecuencia).getByRole("button", { name: /guardar canal/i });
    expect(guardar).toBeDisabled();
    await ue.selectOptions(within(frecuencia).getByLabelText(/proveedor/i), "verifik");
    await ue.click(within(frecuencia).getByRole("switch", { name: /consultar este canal/i }));
    // Con cambios pero incompletos (sin horas) sigue sin dejar guardar; el aviso explica por qué.
    expect(within(frecuencia).getByText(/agrega al menos una hora/i)).toBeInTheDocument();
    expect(guardar).toBeDisabled();
  });
});
