import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ConfiguracionMensajesView } from "../ConfiguracionMensajesView";
import { procedureMessagesApi } from "@/lib/api/procedure-messages";

vi.mock("@/lib/api/procedure-messages", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/lib/api/procedure-messages")>();
  return {
    ...actual,
    procedureMessagesApi: {
      ...actual.procedureMessagesApi,
      getSettings: vi.fn(),
      updateSettings: vi.fn(),
    },
  };
});

const SAMPLE_SNAPSHOT = {
  superAdminEmails: ["ops@flit.co"],
  maxCharacters: 1000,
  rowVersion: 2,
  updatedAt: "2026-12-14T15:00:00-05:00",
  updatedBy: "00000000-0000-0000-0000-000000000001",
  transitOffices: [
    {
      transitOfficeId: "office-med",
      code: "05001",
      name: "Secretaría de Movilidad Medellín",
      cityName: "Medellín",
      departmentName: "Antioquia",
      emails: ["ot@medellin.gov.co"],
      updatedAt: null,
    },
    {
      transitOfficeId: "office-bog",
      code: "11001",
      name: "Secretaría de Movilidad Bogotá",
      cityName: "Bogotá",
      departmentName: "Cundinamarca",
      emails: [],
      updatedAt: null,
    },
  ],
};

describe("ConfiguracionMensajesView (Épica #14775 — HU 1.3)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("muestra estado de carga y luego la configuración con tabla filtrable", async () => {
    vi.mocked(procedureMessagesApi.getSettings).mockResolvedValueOnce(SAMPLE_SNAPSHOT);

    render(
      <ToastProvider>
        <ConfiguracionMensajesView />
      </ToastProvider>,
    );

    expect(screen.getByTestId("config-mensajes-loading")).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId("config-mensajes-view")).toBeInTheDocument();
    });

    expect(screen.getByLabelText(/Correos de notificación del Super Administrador/i)).toHaveValue(
      "ops@flit.co",
    );
    expect(screen.getByLabelText(/Límite de caracteres por mensaje/i)).toHaveValue(1000);
    expect(screen.getByText("Secretaría de Movilidad Medellín")).toBeInTheDocument();
    expect(screen.getByText("Secretaría de Movilidad Bogotá")).toBeInTheDocument();
  });

  it("valida correos inválidos y guarda cambios preservando ediciones tras filtrar", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.getSettings).mockResolvedValueOnce(SAMPLE_SNAPSHOT);
    vi.mocked(procedureMessagesApi.updateSettings).mockResolvedValueOnce({
      ...SAMPLE_SNAPSHOT,
      maxCharacters: 1200,
      rowVersion: 3,
      transitOffices: [
        SAMPLE_SNAPSHOT.transitOffices[0],
        { ...SAMPLE_SNAPSHOT.transitOffices[1], emails: ["bogota@movilidad.gov.co"] },
      ],
    });

    render(
      <ToastProvider>
        <ConfiguracionMensajesView />
      </ToastProvider>,
    );

    await screen.findByTestId("config-mensajes-view");

    // Editar límite de caracteres y correo de Bogotá
    const limitInput = screen.getByLabelText(/Límite de caracteres por mensaje/i);
    await user.clear(limitInput);
    await user.type(limitInput, "1200");

    const bogotaInput = screen.getByLabelText(/Correos para Secretaría de Movilidad Bogotá/i);
    await user.type(bogotaInput, "no-es-valido");

    const saveBtn = screen.getByRole("button", { name: /Guardar cambios/i });
    expect(saveBtn).toBeDisabled();
    expect(screen.getByText(/Inválido: no-es-valido/i)).toBeInTheDocument();

    await user.clear(bogotaInput);
    await user.type(bogotaInput, "bogota@movilidad.gov.co");

    // Filtrar por Medellín y volver a limpiar: el borrador de Bogotá debe mantenerse
    const search = screen.getByPlaceholderText(/Buscar por código/i);
    await user.type(search, "Medellín");
    expect(screen.queryByText("Secretaría de Movilidad Bogotá")).not.toBeInTheDocument();
    await user.clear(search);
    expect(screen.getByLabelText(/Correos para Secretaría de Movilidad Bogotá/i)).toHaveValue(
      "bogota@movilidad.gov.co",
    );

    expect(saveBtn).toBeEnabled();
    await user.click(saveBtn);

    await waitFor(() => {
      expect(procedureMessagesApi.updateSettings).toHaveBeenCalledWith({
        superAdminEmails: ["ops@flit.co"],
        maxCharacters: 1200,
        transitOffices: [
          {
            transitOfficeId: "office-bog",
            emails: ["bogota@movilidad.gov.co"],
          },
        ],
        rowVersion: 2,
      });
    });
  });

  it("muestra estado de error y permite reintentar", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.getSettings)
      .mockRejectedValueOnce(new Error("Error de red"))
      .mockResolvedValueOnce(SAMPLE_SNAPSHOT);

    render(
      <ToastProvider>
        <ConfiguracionMensajesView />
      </ToastProvider>,
    );

    await screen.findByTestId("config-mensajes-error");
    await user.click(screen.getByRole("button", { name: /Reintentar/i }));
    await screen.findByTestId("config-mensajes-view");
  });
});
