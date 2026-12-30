import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { FlitMandatarioCompanias } from "@/components/admin/plataforma/flit-mandatario/FlitMandatarioCompanias";
import type { FlitAssignmentPreview, FlitMandateSigner } from "@/lib/api/admin-flit-mandate-signers";
import { ApiError } from "@/lib/api/types";

const api = vi.hoisted(() => ({ list: vi.fn(), preview: vi.fn(), assign: vi.fn(), remove: vi.fn(), companies: vi.fn() }));

vi.mock("@/lib/api/admin-flit-mandate-signers", () => ({
  listFlitAssignments: api.list,
  previewFlitAssignment: api.preview,
  assignFlitCompany: api.assign,
  removeFlitCompany: api.remove,
}));
vi.mock("@/lib/api/admin-companies", () => ({ fetchAllCompanies: api.companies }));

const ana = { id: "1", isFlit: true, fullName: "Ana Alba", isActive: true } as FlitMandateSigner;
const persona = (fullName: string) => ({ status: "resolved" as const, fullName, isFlit: false });

const vista = (extra: Partial<FlitAssignmentPreview> = {}): FlitAssignmentPreview => ({
  companyTenantId: "c1",
  companyName: "Repuestos Alba",
  mandateSignerId: "1",
  operation: "assign",
  identityStatus: "pending",
  identityApproved: false,
  fingerprint: "h1",
  offices: [
    {
      transitOfficeId: "t1",
      transitOfficeName: "Tránsito del Alba",
      assignmentMode: "signer",
      replaced: true,
      current: persona("Bruno Prueba"),
      next: persona("Ana Alba"),
    },
    {
      transitOfficeId: "t2",
      transitOfficeName: "Tránsito Institucional",
      assignmentMode: "institutional",
      replaced: false,
      current: { status: "not_applicable", fullName: "Unión Temporal", isFlit: false },
      next: { status: "not_applicable", fullName: "Unión Temporal", isFlit: false },
    },
  ],
  ...extra,
});

const asociada = { companyTenantId: "c1", name: "Repuestos Alba", assignedAt: "2026-12-28T00:00:00Z" };

async function elegir(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole("combobox", { name: "Asociar compañía" }));
  await user.click(await screen.findByRole("option", { name: /Repuestos Alba/ }));
  return screen.findByTestId("flit-vista-previa");
}

describe("Compañías del Mandatario de FLIT (HU #15265)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.list.mockResolvedValue([]);
    api.companies.mockResolvedValue([
      { id: "c1", razonSocial: "Repuestos Alba", nit: "900", estadoActivo: true, isTransitOffice: false },
    ]);
    api.preview.mockResolvedValue(vista());
    api.assign.mockResolvedValue(undefined);
    api.remove.mockResolvedValue(undefined);
  });

  it("AC1: muestra quién firma hoy y quién firmará y no guarda sin confirmar", async () => {
    const user = userEvent.setup();
    render(<FlitMandatarioCompanias signer={ana} />);
    const dialogo = await elegir(user);

    for (const texto of ["Compañía y organismo", "Firma hoy", "Firmará", "Bruno Prueba", "Tránsito del Alba"]) {
      expect(within(dialogo).getByText(texto)).toBeInTheDocument();
    }
    expect(within(dialogo).getByText("No se reemplaza: institucional")).toBeInTheDocument();
    expect(api.preview).toHaveBeenCalledWith("1", "c1", "assign");

    await user.click(within(dialogo).getByRole("button", { name: "Cancelar" }));
    expect(api.assign).not.toHaveBeenCalled();
  });

  it.each([
    ["pending", false, "Repuestos Alba quedó asociada. No se envía otra validación de identidad."],
    ["valid", true, "Ana Alba ya validó su identidad. No se envía otro enlace."],
  ] as const)("AC2: aviso con validación %s", async (identityStatus, identityApproved, esperado) => {
    const user = userEvent.setup();
    api.preview.mockResolvedValue(vista({ identityStatus, identityApproved }));
    render(<FlitMandatarioCompanias signer={ana} />);
    const dialogo = await elegir(user);

    expect(within(dialogo).queryByText(/seguirá firmando el anterior/) !== null).toBe(!identityApproved);
    await user.click(within(dialogo).getByRole("button", { name: "Confirmar" }));

    expect(api.assign).toHaveBeenCalledWith("1", "c1", "h1");
    expect(await screen.findByText(esperado, { exact: false })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Quitar Repuestos Alba" })).toBeInTheDocument();
  });

  it("AC3: el reemplazo nombra al que sale y al que queda", async () => {
    const user = userEvent.setup();
    api.preview.mockResolvedValue(
      vista({ operation: "replace", replaces: { mandateSignerId: "2", fullName: "Carla Ensayo" } }),
    );
    render(<FlitMandatarioCompanias signer={ana} />);
    const dialogo = await elegir(user);

    expect(dialogo).toHaveTextContent("Se cambiará a Carla Ensayo por Ana Alba como Mandatario de FLIT de Repuestos Alba.");
  });

  it("AC3: el retiro nombra al que sale y al que queda antes de quitar", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([asociada]);
    api.preview.mockResolvedValue(
      vista({ operation: "remove", offices: [{ ...vista().offices[0], next: persona("Bruno Prueba") }] }),
    );
    render(<FlitMandatarioCompanias signer={ana} />);
    await user.click(await screen.findByRole("button", { name: "Quitar Repuestos Alba" }));
    const dialogo = await screen.findByTestId("flit-vista-previa");

    expect(dialogo).toHaveTextContent(
      "Ana Alba dejará de firmar como Mandatario de FLIT de Repuestos Alba. Quedará: Bruno Prueba.",
    );
    expect(api.remove).not.toHaveBeenCalled();
    await user.click(within(dialogo).getByRole("button", { name: "Quitar" }));
    expect(api.remove).toHaveBeenCalledWith("1", "c1", "h1");
    expect(await screen.findByTestId("flit-companias-vacio")).toBeInTheDocument();
  });

  it("Bug #15347: sin organismos, quitar no muestra el texto de asociar", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([asociada]);
    api.preview.mockResolvedValue(vista({ operation: "remove", offices: [] }));
    render(<FlitMandatarioCompanias signer={ana} />);
    await user.click(await screen.findByRole("button", { name: "Quitar Repuestos Alba" }));
    const dialogo = await screen.findByTestId("flit-vista-previa");

    expect(dialogo).toHaveTextContent(
      "Repuestos Alba no tiene organismos hoy. Si se le agregan, el Mandatario de FLIT ya no firmará allí.",
    );
    expect(dialogo).not.toHaveTextContent("La asignación valdrá");
  });

  it("Bug #15347: sin organismos, asociar conserva su texto", async () => {
    const user = userEvent.setup();
    api.preview.mockResolvedValue(vista({ offices: [] }));
    render(<FlitMandatarioCompanias signer={ana} />);

    expect(await elegir(user)).toHaveTextContent("La asignación valdrá para los que se agreguen.");
  });

  it("Bug #15346: la etiqueta «No se reemplaza» se parte en líneas en vez de cortarse", async () => {
    const user = userEvent.setup();
    render(<FlitMandatarioCompanias signer={ana} />);
    const dialogo = await elegir(user);

    const etiqueta = within(dialogo).getByRole("status", { name: "Estado: No se reemplaza: institucional" });
    expect(etiqueta).toHaveClass("whitespace-normal", "max-w-full");
    expect(etiqueta).not.toHaveClass("whitespace-nowrap");
  });

  it("AC3: un 409 informa, muestra la vista actualizada y no guarda", async () => {
    const user = userEvent.setup();
    const actual = vista({ fingerprint: "h2", offices: [{ ...vista().offices[0], current: persona("Dora Demo") }] });
    api.assign.mockRejectedValueOnce(
      new ApiError(409, "x", { code: "vista_previa_desactualizada", preview: actual }),
    );
    render(<FlitMandatarioCompanias signer={ana} />);
    const dialogo = await elegir(user);
    await user.click(within(dialogo).getByRole("button", { name: "Confirmar" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("La vista previa cambió");
    expect(screen.getByText("Dora Demo")).toBeInTheDocument();
    expect(screen.getByTestId("flit-companias-vacio")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Confirmar" }));
    expect(api.assign).toHaveBeenLastCalledWith("1", "c1", "h2");
  });

  it("AC4: cargador, error con reintento, vacío y datos", async () => {
    const user = userEvent.setup();
    api.list.mockRejectedValueOnce(new Error("x"));
    render(<FlitMandatarioCompanias signer={ana} />);
    expect(screen.getByText("Cargando…")).toBeInTheDocument();
    expect(await screen.findByTestId("ui-error")).toHaveTextContent("No se pudieron cargar las compañías.");

    await user.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByTestId("flit-companias-vacio")).toBeInTheDocument();
  });

  it("AC4: los fallos de consulta y de guardado conservan la selección", async () => {
    const user = userEvent.setup();
    api.preview.mockRejectedValueOnce(new Error("x"));
    api.assign.mockRejectedValueOnce(new Error("x"));
    render(<FlitMandatarioCompanias signer={ana} />);
    await user.click(await screen.findByRole("combobox", { name: "Asociar compañía" }));
    await user.click(await screen.findByRole("option", { name: /Repuestos Alba/ }));

    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo consultar quién firma.");
    expect(screen.getByRole("combobox", { name: "Asociar compañía" })).toHaveValue("Repuestos Alba");
    await user.click(screen.getByRole("button", { name: "Reintentar" }));

    const dialogo = await screen.findByTestId("flit-vista-previa");
    await user.click(within(dialogo).getByRole("button", { name: "Confirmar" }));
    expect(await within(dialogo).findByRole("alert")).toHaveTextContent("No se pudo guardar.");
  });
});
