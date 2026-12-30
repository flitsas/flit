// HU #15291 — Plataforma → Clases de tarifario: Super Admin consulta y mantiene clases canónicas,
// mapeos RUNT y mapeos por organismo (AC1); quien solo consulta trámites no carga ni guarda (AC2).
// La API (HU #15289) es un doble; la spec de UI es docs/ado-drafts/epic-15203/spec-ui-hu-15291.md.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { flushSync } from "react-dom";
import { ApiError } from "@/lib/api/types";
import AdminClasesTarifarioPage from "../page";
import {
  createVehicleTariffClass,
  listRuntVehicleClassMaps,
  listTransitOfficeVehicleClassMaps,
  listVehicleTariffClasses,
  patchVehicleTariffClass,
  upsertRuntVehicleClassMaps,
  upsertTransitOfficeVehicleClassMaps,
  type RuntVehicleClassMap,
  type TransitOfficeVehicleClassMap,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import { fetchTransitOffices } from "@/lib/api/admin-companies";

vi.setConfig({ testTimeout: 15_000 });

vi.mock("@/lib/api/admin-plataforma-clases-tarifario", async (importOriginal) => {
  const real = await importOriginal<typeof import("@/lib/api/admin-plataforma-clases-tarifario")>();
  return {
    ...real,
    listVehicleTariffClasses: vi.fn(),
    createVehicleTariffClass: vi.fn(),
    patchVehicleTariffClass: vi.fn(),
    listRuntVehicleClassMaps: vi.fn(),
    upsertRuntVehicleClassMaps: vi.fn(),
    listTransitOfficeVehicleClassMaps: vi.fn(),
    upsertTransitOfficeVehicleClassMaps: vi.fn(),
  };
});
vi.mock("@/lib/api/admin-companies", async (importOriginal) => {
  const real = await importOriginal<typeof import("@/lib/api/admin-companies")>();
  return { ...real, fetchTransitOffices: vi.fn() };
});

const permisos = vi.hoisted(() => ({ isSuperAdmin: true, permissions: [] as string[] }));
vi.mock("@/hooks/usePermissions", () => ({
  usePermissions: () => ({ isSuperAdmin: permisos.isSuperAdmin, permissions: permisos.permissions }),
}));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn(), replace: vi.fn() }) }));

const CLASES: VehicleTariffClass[] = [
  { id: "c-carro", code: "CARRO", name: "Carro", isActive: true },
  { id: "c-moto", code: "MOTO", name: "Moto", isActive: true },
  { id: "c-motocarro", code: "MOTOCARRO", name: "Motocarro", isActive: true },
  { id: "c-remolque", code: "REMOLQUE", name: "Remolque", isActive: true },
  { id: "c-maq", code: "MAQUINARIA", name: "Maquinaria", isActive: true },
];

const RUNT: RuntVehicleClassMap[] = [
  {
    id: "r1",
    runtClassNormalized: "AUTOMOVIL",
    vehicleTariffClassId: "c-carro",
    vehicleTariffClassCode: "CARRO",
    isActive: true,
  },
  {
    id: "r2",
    runtClassNormalized: "MOTOCICLETA",
    vehicleTariffClassId: "c-moto",
    vehicleTariffClassCode: "MOTO",
    isActive: true,
  },
];

const OT_ID = "ot-bogota";
const OT_NOMBRE = "Secretaría de Movilidad de Bogotá";
const MAPAS_OT: TransitOfficeVehicleClassMap[] = [
  {
    id: "m1",
    transitOfficeId: OT_ID,
    otClassNormalized: "AUTO",
    vehicleTariffClassId: "c-carro",
    vehicleTariffClassCode: "CARRO",
    isActive: true,
  },
];

function apiError(status: number, error: string) {
  return new ApiError(status, error, { error });
}

function renderPage() {
  return render(<AdminClasesTarifarioPage />);
}

async function abrirPestana(nombre: string) {
  await userEvent.click(screen.getByRole("tab", { name: nombre }));
}

async function elegirOrganismo() {
  const combo = await screen.findByRole("combobox", { name: "Organismo" });
  await userEvent.click(combo);
  await userEvent.click(await screen.findByRole("option", { name: new RegExp(OT_NOMBRE, "i") }));
}

describe("HU15291 AC1 — Super Admin administra clases y mapeos", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    permisos.isSuperAdmin = true;
    permisos.permissions = [];
    vi.mocked(listVehicleTariffClasses).mockResolvedValue(CLASES);
    vi.mocked(listRuntVehicleClassMaps).mockResolvedValue(RUNT);
    vi.mocked(fetchTransitOffices).mockResolvedValue([
      { id: OT_ID, code: "BOG", name: OT_NOMBRE, departmentCode: "11", cityCode: "11001" },
    ]);
    vi.mocked(listTransitOfficeVehicleClassMaps).mockResolvedValue(MAPAS_OT);
    vi.mocked(createVehicleTariffClass).mockResolvedValue({
      id: "c-nueva",
      code: "CAMION",
      name: "Camión",
      isActive: true,
    });
    vi.mocked(patchVehicleTariffClass).mockResolvedValue({ ...CLASES[0], name: "Automóvil" });
    vi.mocked(upsertRuntVehicleClassMaps).mockResolvedValue(RUNT);
    vi.mocked(upsertTransitOfficeVehicleClassMaps).mockResolvedValue(MAPAS_OT);
  });

  it("muestra el título, el aviso de alcance y las tres pestañas; la semilla de clases es estado lleno", async () => {
    renderPage();

    expect(screen.getByRole("heading", { level: 1, name: "Clases de tarifario" })).toBeInTheDocument();
    expect(screen.getByRole("tablist", { name: "Secciones de clases y mapeos" })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Clases canónicas" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tab", { name: "Mapeos RUNT" })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Mapeos por organismo" })).toBeInTheDocument();

    expect(await screen.findByRole("table")).toBeInTheDocument();
    expect(screen.getByText("CARRO")).toBeInTheDocument();
    expect(screen.getByText("MOTO")).toBeInTheDocument();
    expect(screen.getByText("MOTOCARRO")).toBeInTheDocument();
    expect(screen.getByText("REMOLQUE")).toBeInTheDocument();
    expect(screen.getByText("MAQUINARIA")).toBeInTheDocument();
    expect(screen.queryByText(/aún no hay clases canónicas/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/\$/)).not.toBeInTheDocument();
    expect(screen.queryByText(/persona natural/i)).toBeInTheDocument();
  });

  it("las tablas llevan filtro por columna en las columnas con datos, no en Acciones", async () => {
    renderPage();
    await screen.findByRole("table");

    expect(screen.getByRole("button", { name: /Filtrar por Código/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Filtrar por Nombre/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Filtrar por Estado/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Filtrar por Acciones/ })).not.toBeInTheDocument();

    await abrirPestana("Mapeos RUNT");
    expect(await screen.findByRole("button", { name: /Filtrar por Clase RUNT/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Filtrar por Clase canónica/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Filtrar por Estado/ })).toBeInTheDocument();
    expect(screen.getByText("AUTOMOVIL")).toBeInTheDocument();
    expect(screen.getByText(/CARRO · Carro/)).toBeInTheDocument();
  });

  it("el filtro de columna deja solo las filas que coinciden y, si ninguna, muestra TablaFiltrosVacio", async () => {
    const ue = userEvent.setup();
    renderPage();
    await screen.findByRole("table");

    await ue.click(screen.getByRole("button", { name: /Filtrar por Código/ }));
    await ue.type(screen.getByPlaceholderText("Varios separados por coma"), "MOTO");
    await ue.click(screen.getByRole("button", { name: "Aplicar" }));

    expect(screen.getByText("MOTO")).toBeInTheDocument();
    expect(screen.queryByText("CARRO")).not.toBeInTheDocument();

    await ue.click(screen.getByRole("button", { name: /Filtrar por Código/ }));
    await ue.clear(screen.getByPlaceholderText("Varios separados por coma"));
    await ue.type(screen.getByPlaceholderText("Varios separados por coma"), "ZZZ");
    await ue.click(screen.getByRole("button", { name: "Aplicar" }));
    expect(await screen.findByText("Ningún registro coincide con los filtros")).toBeInTheDocument();
  });

  it("cubre carga, vacío y error de clases canónicas, con reintento", async () => {
    const ue = userEvent.setup();
    vi.mocked(listVehicleTariffClasses).mockReturnValue(new Promise(() => {}));
    const carga = renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Clases de tarifario" })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Clases canónicas" })).toBeInTheDocument();
    expect(screen.getByRole("status", { busy: true })).toHaveAttribute("aria-busy", "true");
    carga.unmount();

    vi.mocked(listVehicleTariffClasses).mockResolvedValueOnce([]);
    const vacio = renderPage();
    expect(
      await screen.findByText("Aún no hay clases canónicas. Crea la primera para armar el tarifario de compañía."),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Nueva clase" })).toBeInTheDocument();
    vacio.unmount();

    vi.mocked(listVehicleTariffClasses).mockRejectedValueOnce(new Error("caído"));
    renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudieron cargar las clases canónicas.");
    vi.mocked(listVehicleTariffClasses).mockResolvedValueOnce(CLASES);
    await ue.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("CARRO")).toBeInTheDocument();
  });

  it("cubre vacío y error de mapeos RUNT sin tumbar la pestaña de clases", async () => {
    const ue = userEvent.setup();
    vi.mocked(listRuntVehicleClassMaps).mockResolvedValueOnce([]);
    renderPage();
    await screen.findByText("CARRO");
    await abrirPestana("Mapeos RUNT");
    expect(
      await screen.findByText("Aún no hay mapeos RUNT. Sin mapa, la cotización no puede resolver la clase."),
    ).toBeInTheDocument();

    await abrirPestana("Clases canónicas");
    expect(screen.getByText("CARRO")).toBeInTheDocument();
    expect(screen.queryByText("No se pudieron cargar las clases canónicas.")).not.toBeInTheDocument();
    void ue;
  });

  it("error de mapeos RUNT muestra el mensaje de esa pestaña y Reintentar", async () => {
    const ue = userEvent.setup();
    vi.mocked(listRuntVehicleClassMaps).mockRejectedValueOnce(new Error("caído"));
    renderPage();
    await abrirPestana("Mapeos RUNT");
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudieron cargar los mapeos RUNT.");
    vi.mocked(listRuntVehicleClassMaps).mockResolvedValueOnce(RUNT);
    await ue.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("AUTOMOVIL")).toBeInTheDocument();
  });

  it("mapeos por organismo: sin organismo no llama al GET de mapas; vacío y error son propios", async () => {
    const ue = userEvent.setup();
    renderPage();
    await abrirPestana("Mapeos por organismo");

    expect(await screen.findByText("Elige un organismo para ver y mantener sus mapeos de clase.")).toBeInTheDocument();
    expect(listTransitOfficeVehicleClassMaps).not.toHaveBeenCalled();
    expect(screen.getByRole("button", { name: /Nuevo mapeo/ })).toBeDisabled();

    vi.mocked(listTransitOfficeVehicleClassMaps).mockResolvedValueOnce([]);
    await elegirOrganismo();
    expect(listTransitOfficeVehicleClassMaps).toHaveBeenCalledWith(OT_ID, expect.anything());
    expect(
      await screen.findByText(`${OT_NOMBRE} aún no tiene mapeos de clase. Créalos solo si ese organismo nombra distinto.`),
    ).toBeInTheDocument();

    await ue.click(screen.getByRole("combobox", { name: "Organismo" }));
  });

  it("al elegir organismo muestra el loader y no el vacío ni TablaFiltrosVacio hasta que termina el GET", async () => {
    let resolver: (value: TransitOfficeVehicleClassMap[]) => void = () => {};
    vi.mocked(listTransitOfficeVehicleClassMaps).mockReturnValue(
      new Promise((resolve) => {
        resolver = resolve;
      }),
    );
    renderPage();
    await abrirPestana("Mapeos por organismo");
    expect(await screen.findByText("Elige un organismo para ver y mantener sus mapeos de clase.")).toBeInTheDocument();

    const vacioOrganismo = `${OT_NOMBRE} aún no tiene mapeos de clase. Créalos solo si ese organismo nombra distinto.`;
    const combo = await screen.findByRole("combobox", { name: "Organismo" });
    await userEvent.click(combo);
    const opcion = await screen.findByRole("option", { name: new RegExp(OT_NOMBRE, "i") });

    // El gesto de elegir debe dejar loading en el mismo commit; no esperar al GET ni pintar vacío.
    flushSync(() => {
      opcion.click();
    });
    expect(screen.queryByText(vacioOrganismo)).not.toBeInTheDocument();
    expect(screen.queryByText("Ningún registro coincide con los filtros")).not.toBeInTheDocument();
    expect(screen.getByRole("status", { busy: true })).toHaveAttribute("aria-busy", "true");

    resolver([]);
    expect(await screen.findByText(vacioOrganismo)).toBeInTheDocument();
  });

  it("error al cargar organismos y error al cargar mapeos del organismo elegido", async () => {
    const ue = userEvent.setup();
    vi.mocked(fetchTransitOffices).mockRejectedValueOnce(new Error("caído"));
    const primero = renderPage();
    await abrirPestana("Mapeos por organismo");
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudieron cargar los organismos.");
    vi.mocked(fetchTransitOffices).mockResolvedValueOnce([
      { id: OT_ID, code: "BOG", name: OT_NOMBRE, departmentCode: "11", cityCode: "11001" },
    ]);
    await ue.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByRole("combobox", { name: "Organismo" })).toBeInTheDocument();
    primero.unmount();

    vi.mocked(listTransitOfficeVehicleClassMaps).mockRejectedValueOnce(new Error("caído"));
    renderPage();
    await abrirPestana("Mapeos por organismo");
    await elegirOrganismo();
    expect(await screen.findByRole("alert")).toHaveTextContent(`No se pudieron cargar los mapeos de ${OT_NOMBRE}.`);
  });

  it("permite crear una clase, editar el nombre y desactivar con confirmación", async () => {
    const ue = userEvent.setup();
    renderPage();
    await screen.findByText("CARRO");

    await ue.click(screen.getByRole("button", { name: "Nueva clase" }));
    const alta = await screen.findByRole("dialog", { name: /nueva clase/i });
    await ue.type(within(alta).getByLabelText("Código"), "camion");
    await ue.type(within(alta).getByLabelText("Nombre"), "Camión");
    await ue.click(within(alta).getByRole("button", { name: "Guardar" }));
    await waitFor(() => expect(createVehicleTariffClass).toHaveBeenCalled());
    expect(vi.mocked(createVehicleTariffClass).mock.calls[0][0]).toMatchObject({ code: "CAMION", name: "Camión" });
    expect(await screen.findByText("Clase guardada.")).toBeInTheDocument();

    await ue.click(screen.getByRole("button", { name: "Editar clase CARRO" }));
    const edicion = await screen.findByRole("dialog", { name: /editar clase/i });
    expect(within(edicion).getByLabelText("Código")).toHaveAttribute("readonly");
    await ue.clear(within(edicion).getByLabelText("Nombre"));
    await ue.type(within(edicion).getByLabelText("Nombre"), "Automóvil");
    await ue.click(within(edicion).getByRole("button", { name: "Guardar" }));
    await waitFor(() =>
      expect(patchVehicleTariffClass).toHaveBeenCalledWith("c-carro", expect.objectContaining({ name: "Automóvil" })),
    );

    await ue.click(screen.getByRole("button", { name: "Desactivar clase CARRO" }));
    const baja = await screen.findByRole("dialog", { name: "Desactivar clase" });
    expect(baja).toHaveTextContent(/No disponible/);
    await ue.click(within(baja).getByRole("button", { name: "Desactivar" }));
    await waitFor(() =>
      expect(patchVehicleTariffClass).toHaveBeenCalledWith("c-carro", expect.objectContaining({ isActive: false })),
    );
  });

  it("permite crear un mapeo RUNT y un mapeo del organismo elegido", async () => {
    const ue = userEvent.setup();
    renderPage();
    await abrirPestana("Mapeos RUNT");
    await screen.findByText("AUTOMOVIL");

    await ue.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
    const runt = await screen.findByRole("dialog", { name: /nuevo mapeo runt/i });
    await ue.type(within(runt).getByLabelText("Clase RUNT"), "camioneta");
    await ue.click(within(runt).getByRole("combobox", { name: "Clase canónica" }));
    await ue.click(await screen.findByRole("option", { name: "CARRO · Carro" }));
    await ue.click(within(runt).getByRole("button", { name: "Guardar" }));
    await waitFor(() => expect(upsertRuntVehicleClassMaps).toHaveBeenCalled());
    expect(vi.mocked(upsertRuntVehicleClassMaps).mock.calls[0][0]).toEqual(
      expect.arrayContaining([expect.objectContaining({ runtClass: "camioneta", vehicleTariffClassId: "c-carro" })]),
    );

    await abrirPestana("Mapeos por organismo");
    await elegirOrganismo();
    expect(await screen.findByText("AUTO")).toBeInTheDocument();
    await ue.click(screen.getByRole("button", { name: `Nuevo mapeo del organismo ${OT_NOMBRE}` }));
    const ot = await screen.findByRole("dialog", { name: /nuevo mapeo/i });
    await ue.type(within(ot).getByLabelText("Etiqueta del organismo"), "carro particular");
    await ue.click(within(ot).getByRole("combobox", { name: "Clase canónica" }));
    await ue.click(await screen.findByRole("option", { name: "CARRO · Carro" }));
    await ue.click(within(ot).getByRole("button", { name: "Guardar" }));
    await waitFor(() => expect(upsertTransitOfficeVehicleClassMaps).toHaveBeenCalled());
    expect(vi.mocked(upsertTransitOfficeVehicleClassMaps).mock.calls[0][0]).toBe(OT_ID);
  });
});

describe("HU15291 AC2 — quien solo consulta trámites no carga ni edita", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    permisos.isSuperAdmin = false;
    permisos.permissions = ["tramites.read"];
    vi.mocked(listVehicleTariffClasses).mockResolvedValue(CLASES);
    vi.mocked(listRuntVehicleClassMaps).mockResolvedValue(RUNT);
    vi.mocked(fetchTransitOffices).mockResolvedValue([]);
  });

  it("no monta las tablas ni dispara las APIs de catálogo y mapeos", async () => {
    renderPage();

    expect(screen.getByText("No tienes permiso para administrar las clases de tarifario.")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Clases de tarifario" })).not.toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Nueva clase" })).not.toBeInTheDocument();
    expect(listVehicleTariffClasses).not.toHaveBeenCalled();
    expect(listRuntVehicleClassMaps).not.toHaveBeenCalled();
    expect(listTransitOfficeVehicleClassMaps).not.toHaveBeenCalled();
    expect(fetchTransitOffices).not.toHaveBeenCalled();
  });

  it("un 403 al guardar no finge éxito y no aparece un permiso nuevo en la pantalla", async () => {
    permisos.isSuperAdmin = true;
    vi.mocked(createVehicleTariffClass).mockRejectedValueOnce(apiError(403, "forbidden"));
    const ue = userEvent.setup();
    renderPage();
    await screen.findByText("CARRO");

    await ue.click(screen.getByRole("button", { name: "Nueva clase" }));
    const alta = await screen.findByRole("dialog", { name: /nueva clase/i });
    await ue.type(within(alta).getByLabelText("Código"), "CAMION");
    await ue.type(within(alta).getByLabelText("Nombre"), "Camión");
    await ue.click(within(alta).getByRole("button", { name: "Guardar" }));

    expect(await screen.findByText("No tienes permiso para guardar este cambio.")).toBeInTheDocument();
    expect(screen.queryByText("Clase guardada.")).not.toBeInTheDocument();
    expect(screen.getByRole("dialog", { name: /nueva clase/i })).toBeInTheDocument();
    expect(screen.queryByText(/platform\./)).not.toBeInTheDocument();
    expect(screen.queryByText(/clases.tarifario.manage/)).not.toBeInTheDocument();
  });
});
