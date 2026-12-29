// HU #15291 — correcciones de la revisión F1-F2: CR-1 (mapeos bajo otro organismo), CR-5 (catálogo al día),
// CR-6 (cambiar el estado no reenvía la clase), CR-11 (foco y errores asociados) y alta inactiva en una llamada.
// La API es un doble con el contrato de `.claude/state/epica-15203/decisiones.md`.
import { beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ApiError } from "@/lib/api/types";
import AdminClasesTarifarioPage from "@/app/admin/plataforma/clases-tarifario/page";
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
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => ({ isSuperAdmin: true, permissions: [] }) }));
vi.mock("next/navigation", () => ({ useRouter: () => ({ push: vi.fn(), replace: vi.fn() }) }));

const CARRO: VehicleTariffClass = { id: "c-carro", code: "CARRO", name: "Carro", isActive: true };
const MOTO: VehicleTariffClass = { id: "c-moto", code: "MOTO", name: "Moto", isActive: true };
const CAMION: VehicleTariffClass = { id: "c-camion", code: "CAMION", name: "Camión", isActive: true };
const CLASES = [CARRO, MOTO];

const RUNT: RuntVehicleClassMap[] = [
  { id: "r1", runtClassNormalized: "AUTOMOVIL", vehicleTariffClassId: "c-carro", vehicleTariffClassCode: "CARRO", isActive: true },
  { id: "r2", runtClassNormalized: "MOTOCICLETA", vehicleTariffClassId: "c-moto", vehicleTariffClassCode: "MOTO", isActive: false },
];

function mapaOt(ot: string, etiqueta: string, isActive = true): TransitOfficeVehicleClassMap {
  return {
    id: `${ot}-${etiqueta}`,
    transitOfficeId: ot,
    otClassNormalized: etiqueta,
    vehicleTariffClassId: "c-carro",
    vehicleTariffClassCode: "CARRO",
    isActive,
  };
}
const MAPAS_A = [mapaOt("ot-a", "AUTO DE A")];
const MAPAS_B = [mapaOt("ot-b", "AUTO DE B")];

function diferida<T>() {
  let resolver!: (v: T) => void;
  let rechazar!: (e: unknown) => void;
  const promesa = new Promise<T>((res, rej) => {
    resolver = res;
    rechazar = rej;
  });
  return { promesa, resolver, rechazar };
}

const abrir = (nombre: string) => userEvent.click(screen.getByRole("tab", { name: nombre }));

async function elegirOrganismo(nombre: string) {
  await userEvent.click(await screen.findByRole("combobox", { name: "Organismo" }));
  await userEvent.click(await screen.findByRole("option", { name: new RegExp(nombre) }));
}

async function elegirClase(dialogo: HTMLElement, opcion: string) {
  await userEvent.click(within(dialogo).getByRole("combobox", { name: "Clase canónica" }));
  await userEvent.click(await screen.findByRole("option", { name: opcion }));
}

const guardar = (dialogo: HTMLElement) => userEvent.click(within(dialogo).getByRole("button", { name: "Guardar" }));

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(listVehicleTariffClasses).mockResolvedValue(CLASES);
  vi.mocked(listRuntVehicleClassMaps).mockResolvedValue(RUNT);
  vi.mocked(fetchTransitOffices).mockResolvedValue([
    { id: "ot-a", code: "A", name: "Organismo A", departmentCode: "11", cityCode: "11001" },
    { id: "ot-b", code: "B", name: "Organismo B", departmentCode: "05", cityCode: "05001" },
  ]);
  vi.mocked(listTransitOfficeVehicleClassMaps).mockImplementation(async (id) => (id === "ot-a" ? MAPAS_A : MAPAS_B));
  vi.mocked(createVehicleTariffClass).mockResolvedValue(CAMION);
  vi.mocked(patchVehicleTariffClass).mockResolvedValue(CARRO);
  vi.mocked(upsertRuntVehicleClassMaps).mockResolvedValue(RUNT);
  vi.mocked(upsertTransitOfficeVehicleClassMaps).mockResolvedValue(MAPAS_A);
});

describe("CR-1 — nunca se ven los mapeos de un organismo bajo otro", () => {
  // La recarga de A queda pendiente, se elige B, B responde y después llega A.
  async function llegaTarde(lanzarRecargaDeA: () => Promise<void>) {
    const recargaA = diferida<TransitOfficeVehicleClassMap[]>();
    vi.mocked(listTransitOfficeVehicleClassMaps).mockImplementation((id) =>
      id === "ot-a" ? recargaA.promesa : Promise.resolve(MAPAS_B),
    );
    const llamadas = vi.mocked(listTransitOfficeVehicleClassMaps).mock.calls.length;
    await lanzarRecargaDeA();
    await waitFor(() => expect(vi.mocked(listTransitOfficeVehicleClassMaps).mock.calls.length).toBe(llamadas + 1));

    await elegirOrganismo("Organismo B");
    expect(await screen.findByText("AUTO DE B")).toBeInTheDocument();
    await act(async () => recargaA.resolver(MAPAS_A));

    expect(screen.getByRole("combobox", { name: "Organismo" })).toHaveValue("Organismo B");
    expect(screen.getByText("AUTO DE B")).toBeInTheDocument();
    expect(screen.queryByText("AUTO DE A")).not.toBeInTheDocument();
  }

  it("tras guardar en A y pasar a B", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await userEvent.click(await screen.findByRole("button", { name: "Editar mapeo AUTO DE A" }));
    const dialogo = await screen.findByRole("dialog", { name: "Editar mapeo" });
    await llegaTarde(() => guardar(dialogo));
  });

  it("tras desactivar en A y pasar a B", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await userEvent.click(await screen.findByRole("button", { name: "Desactivar mapeo AUTO DE A" }));
    const dialogo = await screen.findByRole("dialog", { name: "Desactivar mapeo" });
    await llegaTarde(() => userEvent.click(within(dialogo).getByRole("button", { name: "Desactivar" })));
  });

  it("tras Reintentar en A y pasar a B", async () => {
    vi.mocked(listTransitOfficeVehicleClassMaps).mockRejectedValueOnce(new Error("caído"));
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    const reintentar = await screen.findByRole("button", { name: /reintentar/i });
    await llegaTarde(() => userEvent.click(reintentar));
  });

  it("si el guardado de A termina con B ya elegido, no recarga A ni corta la carga de B", async () => {
    const put = diferida<TransitOfficeVehicleClassMap[]>();
    const cargaB = diferida<TransitOfficeVehicleClassMap[]>();
    vi.mocked(upsertTransitOfficeVehicleClassMaps).mockReturnValue(put.promesa);
    vi.mocked(listTransitOfficeVehicleClassMaps).mockImplementation((id) =>
      id === "ot-a" ? Promise.resolve(MAPAS_A) : cargaB.promesa,
    );
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await userEvent.click(await screen.findByRole("button", { name: "Editar mapeo AUTO DE A" }));
    await guardar(await screen.findByRole("dialog", { name: "Editar mapeo" }));

    await elegirOrganismo("Organismo B");
    await act(async () => put.resolver(MAPAS_A));
    await act(async () => cargaB.resolver(MAPAS_B));

    expect(await screen.findByText("AUTO DE B")).toBeInTheDocument();
    expect(screen.queryByText("AUTO DE A")).not.toBeInTheDocument();
    expect(vi.mocked(listTransitOfficeVehicleClassMaps).mock.calls.map((c) => c[0])).toEqual(["ot-a", "ot-b"]);
  });
});

describe("CR-5 — catálogo de clases al día en las pestañas de mapeo", () => {
  it("una clase recién creada se ofrece en el mapeo RUNT y en el del organismo", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("AUTOMOVIL");
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await screen.findByText("AUTO DE A");

    await abrir("Clases canónicas");
    await userEvent.click(screen.getByRole("button", { name: "Nueva clase" }));
    const alta = await screen.findByRole("dialog", { name: "Nueva clase" });
    await userEvent.type(within(alta).getByLabelText("Código"), "CAMION");
    await userEvent.type(within(alta).getByLabelText("Nombre"), "Camión");
    vi.mocked(listVehicleTariffClasses).mockResolvedValue([...CLASES, CAMION]);
    await guardar(alta);
    expect(await screen.findByText("CAMION")).toBeInTheDocument();

    await abrir("Mapeos RUNT");
    await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
    const runt = await screen.findByRole("dialog", { name: "Nuevo mapeo RUNT" });
    await elegirClase(runt, "CAMION · Camión");
    await userEvent.click(within(runt).getByRole("button", { name: "Cancelar" }));

    await abrir("Mapeos por organismo");
    await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo del organismo Organismo A" }));
    await elegirClase(await screen.findByRole("dialog", { name: "Nuevo mapeo" }), "CAMION · Camión");
  });

  it("una clase recién desactivada deja de ofrecerse", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("AUTOMOVIL");
    await abrir("Clases canónicas");
    await userEvent.click(screen.getByRole("button", { name: "Desactivar clase MOTO" }));
    vi.mocked(listVehicleTariffClasses).mockResolvedValue([CARRO, { ...MOTO, isActive: false }]);
    await userEvent.click(
      within(await screen.findByRole("dialog", { name: "Desactivar clase" })).getByRole("button", { name: "Desactivar" }),
    );
    await screen.findByRole("button", { name: "Reactivar clase MOTO" });

    await abrir("Mapeos RUNT");
    await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
    const runt = await screen.findByRole("dialog", { name: "Nuevo mapeo RUNT" });
    await userEvent.click(within(runt).getByRole("combobox", { name: "Clase canónica" }));
    expect(await screen.findByRole("option", { name: "CARRO · Carro" })).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: /MOTO/ })).not.toBeInTheDocument();
  });

  it.each(["Mapeos RUNT", "Mapeos por organismo"])("%s: si el catálogo falla hay Reintentar y el alta se desbloquea", async (pestana) => {
    vi.mocked(listVehicleTariffClasses).mockRejectedValue(new Error("caído"));
    render(<AdminClasesTarifarioPage />);
    await abrir(pestana);
    if (pestana === "Mapeos por organismo") await elegirOrganismo("Organismo A");
    expect(
      await screen.findByText("No se pudieron cargar las clases canónicas para el formulario."),
    ).toBeInTheDocument();

    vi.mocked(listVehicleTariffClasses).mockResolvedValue(CLASES);
    await userEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await waitFor(() =>
      expect(screen.queryByText("No se pudieron cargar las clases canónicas para el formulario.")).not.toBeInTheDocument(),
    );
    await userEvent.click(screen.getByRole("button", { name: /^Nuevo mapeo/ }));
    await elegirClase(await screen.findByRole("dialog", { name: /^Nuevo mapeo/ }), "CARRO · Carro");
  });

  it("editar con el catálogo caído muestra la clase actual y permite reintentar dentro del modal", async () => {
    vi.mocked(listVehicleTariffClasses).mockRejectedValue(new Error("caído"));
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await userEvent.click(await screen.findByRole("button", { name: "Editar mapeo RUNT AUTOMOVIL" }));
    const dialogo = await screen.findByRole("dialog", { name: "Editar mapeo RUNT" });
    expect(within(dialogo).getByRole("combobox", { name: "Clase canónica" })).toHaveValue("CARRO");

    const reintento = diferida<VehicleTariffClass[]>();
    vi.mocked(listVehicleTariffClasses).mockReturnValue(reintento.promesa);
    await userEvent.click(within(dialogo).getByRole("button", { name: "Reintentar" }));
    expect(within(dialogo).getByRole("button", { name: "Reintentar" })).toHaveAttribute("aria-busy", "true");
    // La pestaña «Clases canónicas» está oculta: su velo de pantalla completa no debe tapar el modal.
    expect(screen.queryByText("Cargando clases canónicas…")).not.toBeInTheDocument();
    await act(async () => reintento.resolver(CLASES));
    await waitFor(() =>
      expect(within(dialogo).getByRole("combobox", { name: "Clase canónica" })).toHaveValue("CARRO · Carro"),
    );
  });

  it("con el catálogo caído, un cambio solo de estado sí se envía", async () => {
    vi.mocked(listVehicleTariffClasses).mockRejectedValue(new Error("caído"));
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await userEvent.click(await screen.findByRole("button", { name: "Editar mapeo RUNT AUTOMOVIL" }));
    const dialogo = await screen.findByRole("dialog", { name: "Editar mapeo RUNT" });
    await userEvent.click(within(dialogo).getByRole("checkbox", { name: "Activa" }));
    await guardar(dialogo);
    expect(upsertRuntVehicleClassMaps).toHaveBeenCalledWith([{ runtClass: "AUTOMOVIL", isActive: false }]);
  });

  it("con el catálogo caído tras una recarga, un cambio de clase no se envía", async () => {
    render(<AdminClasesTarifarioPage />);
    await screen.findByText("CARRO");
    vi.mocked(listVehicleTariffClasses).mockRejectedValue(new Error("caído"));
    await userEvent.click(screen.getByRole("button", { name: "Desactivar clase MOTO" }));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Desactivar" }));
    await screen.findByText("No se pudieron cargar las clases canónicas.");

    await abrir("Mapeos RUNT");
    await userEvent.click(await screen.findByRole("button", { name: "Editar mapeo RUNT AUTOMOVIL" }));
    const dialogo = await screen.findByRole("dialog", { name: "Editar mapeo RUNT" });
    await elegirClase(dialogo, "MOTO · Moto");
    await guardar(dialogo);
    expect(upsertRuntVehicleClassMaps).not.toHaveBeenCalled();
    expect(within(dialogo).getByRole("button", { name: "Reintentar" })).toBeInTheDocument();
  });

  it("RUNT: con dos guardados seguidos queda la lista del último, aunque la primera recarga llegue después", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("AUTOMOVIL");
    const primera = diferida<RuntVehicleClassMap[]>();
    const segunda = diferida<RuntVehicleClassMap[]>();
    vi.mocked(listRuntVehicleClassMaps).mockReturnValueOnce(primera.promesa).mockReturnValueOnce(segunda.promesa);

    for (const clave of ["CAMIONETA", "CAMPERO"]) {
      await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
      const dialogo = await screen.findByRole("dialog", { name: "Nuevo mapeo RUNT" });
      await userEvent.type(within(dialogo).getByLabelText("Clase RUNT"), clave);
      await elegirClase(dialogo, "CARRO · Carro");
      await guardar(dialogo);
      await waitFor(() => expect(dialogo).not.toBeInTheDocument());
    }
    const nuevo = (clave: string): RuntVehicleClassMap => ({ ...RUNT[0], id: clave, runtClassNormalized: clave });
    await act(async () => segunda.resolver([...RUNT, nuevo("CAMIONETA"), nuevo("CAMPERO")]));
    expect(await screen.findByText("CAMPERO")).toBeInTheDocument();
    await act(async () => primera.resolver([...RUNT, nuevo("CAMIONETA")]));
    expect(screen.getByText("CAMPERO")).toBeInTheDocument();
  });

  describe("editar un mapeo cuya clase está inactiva", () => {
    async function abrirEdicion() {
      vi.mocked(listVehicleTariffClasses).mockResolvedValue([{ ...CARRO, isActive: false }, MOTO]);
      render(<AdminClasesTarifarioPage />);
      await abrir("Mapeos RUNT");
      await screen.findByText("CARRO · Carro");
      await userEvent.click(screen.getByRole("button", { name: "Editar mapeo RUNT AUTOMOVIL" }));
      return screen.findByRole("dialog", { name: "Editar mapeo RUNT" });
    }

    it("dice cuál es y no la envía: pide una clase activa", async () => {
      const dialogo = await abrirEdicion();
      const combo = within(dialogo).getByRole("combobox", { name: "Clase canónica" });
      expect(within(dialogo).getByText(/La clase actual, CARRO · Carro, está inactiva/)).toBeInTheDocument();
      expect(combo).toHaveAccessibleDescription(/CARRO · Carro, está inactiva/);

      await guardar(dialogo);
      expect(upsertRuntVehicleClassMaps).not.toHaveBeenCalled();
      expect(combo).toHaveFocus();
      // La lista se abre hacia abajo al enfocar: el aviso y el error van encima para que no los tape.
      for (const texto of [/La clase actual, CARRO/, /^Elige una clase activa, o desmarca/]) {
        const nodo = within(dialogo).getByText(texto);
        expect(nodo.compareDocumentPosition(combo) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      }
      expect(combo).toHaveAccessibleDescription(/está inactiva.*Elige una clase activa, o desmarca/);

      await userEvent.click(await screen.findByRole("option", { name: "MOTO · Moto" }));
      await guardar(dialogo);
      expect(upsertRuntVehicleClassMaps).toHaveBeenCalledWith([
        { runtClass: "AUTOMOVIL", vehicleTariffClassId: "c-moto", isActive: true },
      ]);
    });

    it("permite dejar el mapeo inactivo sin enviar la clase", async () => {
      const dialogo = await abrirEdicion();
      await userEvent.click(within(dialogo).getByRole("checkbox", { name: "Activa" }));
      await guardar(dialogo);
      expect(upsertRuntVehicleClassMaps).toHaveBeenCalledWith([{ runtClass: "AUTOMOVIL", isActive: false }]);
    });
  });

  it("si el servidor responde clase_inactiva, avisa y vuelve a pedir el catálogo", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("CARRO · Carro");
    await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
    const dialogo = await screen.findByRole("dialog", { name: "Nuevo mapeo RUNT" });
    await userEvent.type(within(dialogo).getByLabelText("Clase RUNT"), "motoneta");
    await elegirClase(dialogo, "MOTO · Moto");
    vi.mocked(upsertRuntVehicleClassMaps).mockRejectedValue(
      new ApiError(422, "clase_inactiva", { error: "clase_inactiva" }),
    );
    vi.mocked(listVehicleTariffClasses).mockResolvedValue([CARRO, { ...MOTO, isActive: false }]);
    await guardar(dialogo);

    expect(
      await within(dialogo).findByText(
        "La clase canónica está inactiva. Elige una clase activa o reactívala en «Clases canónicas».",
      ),
    ).toBeInTheDocument();
    await waitFor(() => expect(within(dialogo).getByRole("combobox", { name: "Clase canónica" })).toHaveValue(""));
  });
});

describe("CR-6 — cambiar el estado de un mapeo no reenvía la clase", () => {
  it("RUNT: desactivar y reactivar envían solo la clave y isActive", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await userEvent.click(await screen.findByRole("button", { name: "Desactivar mapeo RUNT AUTOMOVIL" }));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Desactivar" }));
    expect(upsertRuntVehicleClassMaps).toHaveBeenLastCalledWith([{ runtClass: "AUTOMOVIL", isActive: false }]);

    await userEvent.click(await screen.findByRole("button", { name: "Reactivar mapeo RUNT MOTOCICLETA" }));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Reactivar" }));
    expect(upsertRuntVehicleClassMaps).toHaveBeenLastCalledWith([{ runtClass: "MOTOCICLETA", isActive: true }]);
  });

  it("organismo: desactivar envía solo la clave y isActive", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await userEvent.click(await screen.findByRole("button", { name: "Desactivar mapeo AUTO DE A" }));
    await userEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Desactivar" }));
    expect(upsertTransitOfficeVehicleClassMaps).toHaveBeenLastCalledWith("ot-a", [
      { otClass: "AUTO DE A", isActive: false },
    ]);
  });

  it("desde el modal de edición, cambiar solo el estado tampoco reenvía la clase", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("CARRO · Carro");
    await userEvent.click(screen.getByRole("button", { name: "Editar mapeo RUNT AUTOMOVIL" }));
    const dialogo = await screen.findByRole("dialog", { name: "Editar mapeo RUNT" });
    await userEvent.click(within(dialogo).getByRole("checkbox", { name: "Activa" }));
    await guardar(dialogo);
    expect(upsertRuntVehicleClassMaps).toHaveBeenLastCalledWith([{ runtClass: "AUTOMOVIL", isActive: false }]);
  });
});

describe("CR-11 — foco y errores asociados a su campo", () => {
  it("mapeo: el foco va a la clave y, si solo falta la clase, al selector", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos RUNT");
    await screen.findByText("CARRO · Carro");
    await userEvent.click(screen.getByRole("button", { name: "Nuevo mapeo RUNT" }));
    const dialogo = await screen.findByRole("dialog", { name: "Nuevo mapeo RUNT" });
    const clave = within(dialogo).getByLabelText("Clase RUNT");
    const combo = within(dialogo).getByRole("combobox", { name: "Clase canónica" });
    expect(combo).not.toHaveAttribute("aria-invalid", "true");

    await guardar(dialogo);
    expect(clave).toHaveFocus();
    expect(clave).toHaveAttribute("aria-invalid", "true");
    expect(clave).toHaveAccessibleDescription(/Se guarda normalizada.*La clase RUNT es obligatoria\./);
    expect(combo).toHaveAttribute("aria-invalid", "true");
    expect(combo).toHaveAccessibleDescription("La clase canónica es obligatoria.");

    await userEvent.type(clave, "CAMIONETA");
    await guardar(dialogo);
    expect(combo).toHaveFocus();
    expect(clave).toHaveAttribute("aria-invalid", "false");
  });

  it("mapeo del organismo: la etiqueta vacía se nombra en femenino", async () => {
    render(<AdminClasesTarifarioPage />);
    await abrir("Mapeos por organismo");
    await elegirOrganismo("Organismo A");
    await userEvent.click(await screen.findByRole("button", { name: "Nuevo mapeo del organismo Organismo A" }));
    const dialogo = await screen.findByRole("dialog", { name: "Nuevo mapeo" });
    await guardar(dialogo);
    expect(within(dialogo).getByLabelText("Etiqueta del organismo")).toHaveAccessibleDescription(
      /La etiqueta del organismo es obligatoria\./,
    );
  });

  it("clase: cada error se asocia a su campo y el foco va al primero", async () => {
    render(<AdminClasesTarifarioPage />);
    await screen.findByText("CARRO");
    await userEvent.click(screen.getByRole("button", { name: "Nueva clase" }));
    const dialogo = await screen.findByRole("dialog", { name: "Nueva clase" });
    await guardar(dialogo);
    const codigo = within(dialogo).getByLabelText("Código");
    expect(codigo).toHaveFocus();
    expect(codigo).toHaveAccessibleDescription("El código es obligatorio.");
    expect(within(dialogo).getByLabelText("Nombre")).toHaveAccessibleDescription("El nombre es obligatorio.");

    await userEvent.type(codigo, "CAMION");
    await guardar(dialogo);
    expect(within(dialogo).getByLabelText("Nombre")).toHaveFocus();
    expect(codigo).not.toHaveAttribute("aria-describedby");
  });
});

describe("Alta de clase inactiva", () => {
  it("se hace en una sola llamada, sin PATCH posterior", async () => {
    render(<AdminClasesTarifarioPage />);
    await screen.findByText("CARRO");
    await userEvent.click(screen.getByRole("button", { name: "Nueva clase" }));
    const dialogo = await screen.findByRole("dialog", { name: "Nueva clase" });
    await userEvent.type(within(dialogo).getByLabelText("Código"), "CAMION");
    await userEvent.type(within(dialogo).getByLabelText("Nombre"), "Camión");
    await userEvent.click(within(dialogo).getByRole("checkbox", { name: "Activa" }));
    await guardar(dialogo);
    expect(await screen.findByText("Clase guardada.")).toBeInTheDocument();
    expect(createVehicleTariffClass).toHaveBeenCalledWith({ code: "CAMION", name: "Camión", isActive: false });
    expect(patchVehicleTariffClass).not.toHaveBeenCalled();
  });
});
