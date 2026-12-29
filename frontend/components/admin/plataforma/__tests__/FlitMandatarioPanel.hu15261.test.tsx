import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { FlitMandatarioPanel } from "@/components/admin/plataforma/flit-mandatario/FlitMandatarioPanel";
import { ToastProvider } from "@/components/admin/Toast";
import { ApiError } from "@/lib/api/types";
import { pulsarAccion } from "@/lib/test-acciones";

const api = vi.hoisted(() => ({
  list: vi.fn(),
  get: vi.fn(),
  create: vi.fn(),
  update: vi.fn(),
  inactivate: vi.fn(),
  reactivate: vi.fn(),
  resend: vi.fn(),
}));

vi.mock("@/lib/api/admin-flit-mandate-signers", () => ({
  listFlitMandateSigners: api.list,
  getFlitMandateSigner: api.get,
  createFlitMandateSigner: api.create,
  updateFlitMandateSigner: api.update,
  inactivateFlitMandateSigner: api.inactivate,
  reactivateFlitMandateSigner: api.reactivate,
  resendFlitMandateSignerIdentity: api.resend,
  // La ficha carga también sus compañías (HU #15265).
  listFlitAssignments: () => Promise.resolve([]),
}));

vi.mock("@/lib/api/admin-companies", () => ({ fetchAllCompanies: () => Promise.resolve([]) }));

const ana = (identityStatus = "none") => ({
  id: "1",
  isFlit: true,
  fullName: "Ana Alba",
  documentType: "CC",
  documentNumber: "1000000001",
  email: "ana.alba@ejemplo.test",
  validityKind: "fixed",
  isActive: true,
  identityStatus,
});

const renderPanel = () =>
  render(
    <ToastProvider>
      <FlitMandatarioPanel />
    </ToastProvider>,
  );

async function abrirFicha(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByText("Ana Alba");
  await pulsarAccion(user, /ver ficha/i);
  return screen.findByTestId("flit-mandatario-ficha");
}

describe("Mandatario de FLIT (HU #15261)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    api.list.mockResolvedValue([]);
    api.get.mockRejectedValue(new Error("sin detalle"));
  });

  it("AC1: crea la ficha sin organismo, identificada como de FLIT y pendiente de validación", async () => {
    const user = userEvent.setup();
    api.create.mockResolvedValue(ana());
    renderPanel();

    await user.click(await screen.findByRole("button", { name: "Crear Mandatario de FLIT" }));
    expect(screen.queryByText(/organismo/i)).not.toBeInTheDocument();
    await user.type(screen.getByLabelText("Nombre completo"), "Ana Alba");
    await user.type(screen.getByLabelText("Número de documento"), "1000000001");
    await user.type(screen.getByLabelText("Correo (obligatorio)"), "ana.alba@ejemplo.test");
    await user.click(screen.getByRole("button", { name: "Guardar" }));

    expect(api.create).toHaveBeenCalledWith(
      expect.objectContaining({ signerModel: "natural", signatureMethod: "biometria", validityKind: "fixed" }),
    );
    const ficha = await screen.findByTestId("flit-mandatario-ficha");
    expect(within(ficha).getByText("Mandatario de FLIT")).toBeInTheDocument();
    expect(within(ficha).getByText("Pendiente de validación")).toBeInTheDocument();
    expect(
      within(ficha).getByText("Sin firma válida hasta que la persona valide su identidad."),
    ).toBeInTheDocument();
    expect(screen.getAllByTestId("flit-identidad")).toHaveLength(1);
    expect(ficha).not.toHaveTextContent(/organismo/i);
  });

  it("AC2: un solo reenvío, aviso con las compañías y estado En curso", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([ana()]);
    api.resend.mockResolvedValue({
      identity: "sent",
      identityStatus: "pending",
      companies: ["Flota del Alba", "Taller Alba", "Logística Alba"].map((name, i) => ({
        companyTenantId: String(i),
        name,
      })),
    });
    renderPanel();
    const ficha = await abrirFicha(user);

    expect(within(ficha).getAllByRole("button", { name: "Reenviar validación" })).toHaveLength(1);
    await user.click(within(ficha).getByRole("button", { name: "Reenviar validación" }));

    expect(
      await within(ficha).findByText(
        "Enviamos el enlace de validación a ana.alba@ejemplo.test. Vale para Flota del Alba, Taller Alba, Logística Alba.",
      ),
    ).toBeInTheDocument();
    expect(within(ficha).getByText("En curso")).toBeInTheDocument();
    expect(
      within(ficha).getByText("Enviamos el enlace. Falta que la persona complete la validación."),
    ).toBeInTheDocument();
    expect(
      within(ficha).getByText("El enlace es uno solo y vale para las compañías asociadas."),
    ).toBeInTheDocument();
    expect(api.resend).toHaveBeenCalledTimes(1);
  });

  it("AC3: aprobada no ofrece reenvío y toma el estado consultado al abrir", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([ana("pending")]);
    api.get.mockResolvedValue(ana("valid"));
    renderPanel();
    const ficha = await abrirFicha(user);

    expect(await within(ficha).findByText("Aprobada")).toBeInTheDocument();
    expect(within(ficha).getByText("La persona validó su identidad.")).toBeInTheDocument();
    expect(within(ficha).getByText("Esa validación vale para las compañías asociadas.")).toBeInTheDocument();
    expect(within(ficha).queryByRole("button", { name: "Reenviar validación" })).not.toBeInTheDocument();
  });

  it("AC4: vacío con la acción de crear", async () => {
    renderPanel();
    expect(await screen.findByTestId("ui-empty")).toHaveTextContent("Aún no hay un Mandatario de FLIT.");
    expect(screen.getByRole("button", { name: "Crear Mandatario de FLIT" })).toBeInTheDocument();
  });

  it("AC4: cargador, error y reintento", async () => {
    const user = userEvent.setup();
    let fallar: (e: Error) => void = () => undefined;
    api.list.mockReturnValueOnce(new Promise((_, reject) => (fallar = reject)));
    renderPanel();
    expect(screen.getByText("Cargando…")).toBeInTheDocument();

    fallar(new Error("x"));
    expect(await screen.findByTestId("ui-error")).toHaveTextContent("No se pudo cargar el Mandatario de FLIT.");

    api.list.mockResolvedValue([ana()]);
    await user.click(screen.getByRole("button", { name: /reintentar/i }));
    expect(await screen.findByText("Ana Alba")).toBeInTheDocument();
  });

  it("AC4: un fallo al reenviar conserva el estado y muestra el motivo", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([ana()]);
    api.resend.mockRejectedValue(new ApiError(502, "x", { code: "proveedor_error" }));
    renderPanel();
    const ficha = await abrirFicha(user);

    await user.click(within(ficha).getByRole("button", { name: "Reenviar validación" }));

    expect(await within(ficha).findByRole("alert")).toHaveTextContent(
      "No pudimos enviar el enlace. Intenta de nuevo en unos minutos.",
    );
    expect(within(ficha).getByText("Pendiente de validación")).toBeInTheDocument();
  });

  it("un documento repetido no crea otra ficha", async () => {
    const user = userEvent.setup();
    api.create.mockRejectedValue(new ApiError(409, "x", { code: "mandatario_flit_duplicado" }));
    renderPanel();

    await user.click(await screen.findByRole("button", { name: "Crear Mandatario de FLIT" }));
    await user.type(screen.getByLabelText("Nombre completo"), "Ana Alba");
    await user.type(screen.getByLabelText("Número de documento"), "1000000001");
    await user.type(screen.getByLabelText("Correo (obligatorio)"), "ana.alba@ejemplo.test");
    await user.click(screen.getByRole("button", { name: "Guardar" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Ya existe un Mandatario de FLIT");
  });

  it("una ficha inactiva se puede activar y avisa que los mandatos se actualizan", async () => {
    const user = userEvent.setup();
    api.list.mockResolvedValue([{ ...ana("valid"), isActive: false }]);
    api.reactivate.mockResolvedValue(undefined);
    renderPanel();
    await screen.findByText("Inactivo");

    await pulsarAccion(user, /^activar$/i);
    const dialogo = await screen.findByRole("dialog");
    expect(dialogo).toHaveTextContent("Los contratos de mandato de los trámites sin entregar");
    await user.click(within(dialogo).getByRole("button", { name: "Activar" }));

    expect(api.reactivate).toHaveBeenCalledWith("1");
    expect(await screen.findByText("Se activó a Ana Alba.")).toBeInTheDocument();
    expect(screen.queryByText("Inactivo")).not.toBeInTheDocument();
  });
});
