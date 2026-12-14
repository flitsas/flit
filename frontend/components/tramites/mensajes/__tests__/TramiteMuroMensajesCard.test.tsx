import { describe, expect, it, vi, beforeEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { TramiteMuroMensajesCard } from "../TramiteMuroMensajesCard";
import {
  procedureMessagesApi,
  type ProcedureMessageThreadResult,
} from "@/lib/api/procedure-messages";

vi.mock("@/lib/api/procedure-messages", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/lib/api/procedure-messages")>();
  return {
    ...actual,
    procedureMessagesApi: {
      ...actual.procedureMessagesApi,
      listMessages: vi.fn(),
      publishMessage: vi.fn(),
      editMessage: vi.fn(),
    },
  };
});

const BASE_THREAD: ProcedureMessageThreadResult = {
  procedureInstanceId: "proc-14775",
  referenceNumber: "FT1-00014775",
  transitOfficeId: "office-med",
  transitOfficeName: "Secretaría de Movilidad Medellín",
  maxCharacters: 25,
  canPublish: true,
  cannotPublishReason: null,
  counterpartHasRecipients: true,
  counterpartRecipientsCount: 2,
  messages: [
    {
      id: "msg-ot-1",
      procedureInstanceId: "proc-14775",
      authorSide: "OT",
      authorUserId: "user-ot",
      authorDisplayName: "Laura OT",
      body: "Falta poder autenticado",
      isEdited: false,
      createdAt: "2026-12-14T10:15:00-05:00",
      editedAt: null,
      isOwnMessage: false,
      revisions: [],
    },
    {
      id: "msg-sa-1",
      procedureInstanceId: "proc-14775",
      authorSide: "SUPER_ADMIN",
      authorUserId: "user-sa",
      authorDisplayName: "Carlos SuperAdmin",
      body: "Poder actualizado",
      isEdited: true,
      createdAt: "2026-12-14T10:20:00-05:00",
      editedAt: "2026-12-14T10:25:00-05:00",
      isOwnMessage: true,
      revisions: [
        {
          id: "rev-1",
          revisionNumber: 1,
          previousBody: "Subiendo poder",
          previousRecordedAt: "2026-12-14T10:20:00-05:00",
          editedAt: "2026-12-14T10:25:00-05:00",
          editedBy: "user-sa",
        },
      ],
    },
  ],
};

describe("TramiteMuroMensajesCard (Épica #14775 — HU 2.3 y HU 2.4)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("renderiza hilo cronológico, enlace de configuración solo para SuperAdmin, botón Editar solo en mensajes propios y desplegable ver original", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.listMessages).mockResolvedValueOnce(BASE_THREAD);

    render(
      <TramiteMuroMensajesCard
        procedureInstanceId="proc-14775"
        surface="superadmin"
        isSuperAdmin
      />,
    );

    await screen.findByText("Anclado al radicado FT1-00014775");
    expect(screen.getByRole("link", { name: /Configuración de mensajes/i })).toHaveAttribute(
      "href",
      "/admin/plataforma/configuracion-mensajes",
    );

    // Solo el mensaje propio muestra botón Editar
    const editButtons = screen.getAllByRole("button", { name: /^Editar$/i });
    expect(editButtons).toHaveLength(1);

    // Desplegable "ver original"
    const verOriginal = screen.getByRole("button", { name: /ver original/i });
    expect(screen.queryByText("Subiendo poder")).not.toBeInTheDocument();
    await user.click(verOriginal);
    expect(screen.getByText("Subiendo poder")).toBeInTheDocument();
  });

  it("oculta enlace a configuración de mensajes para usuario OT, valida límite de caracteres y publica", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.listMessages).mockResolvedValueOnce({
      ...BASE_THREAD,
      messages: [],
    });
    vi.mocked(procedureMessagesApi.publishMessage).mockResolvedValueOnce({
      id: "msg-new",
      procedureInstanceId: "proc-14775",
      authorSide: "OT",
      authorUserId: "user-ot",
      authorDisplayName: "Laura OT",
      body: "Mensaje válido",
      isEdited: false,
      createdAt: "2026-12-14T11:00:00-05:00",
      editedAt: null,
      isOwnMessage: true,
      revisions: [],
    });

    render(
      <TramiteMuroMensajesCard
        procedureInstanceId="proc-14775"
        surface="ot"
        isSuperAdmin={false}
      />,
    );

    await screen.findByTestId("muro-mensajes-empty");
    expect(screen.queryByRole("link", { name: /Configuración de mensajes/i })).not.toBeInTheDocument();

    const textarea = screen.getByLabelText(/Escribir un mensaje para este trámite/i);
    const publishBtn = screen.getByRole("button", { name: /Publicar/i });

    // Excede 25 caracteres
    await user.type(textarea, "Este mensaje supera veinticinco caracteres");
    expect(publishBtn).toBeDisabled();
    expect(screen.getByTestId("muro-mensajes-counter")).toHaveTextContent(/límite excedido/i);

    // Texto válido
    await user.clear(textarea);
    await user.type(textarea, "Mensaje válido");
    expect(publishBtn).toBeEnabled();
    await user.click(publishBtn);

    await waitFor(() => {
      expect(procedureMessagesApi.publishMessage).toHaveBeenCalledWith(
        "ot",
        "proc-14775",
        "Mensaje válido",
        undefined,
      );
    });
    expect(await screen.findByText("Mensaje válido")).toBeInTheDocument();
  });

  it("permite editar un mensaje propio inline y actualiza el hilo con nueva revisión", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.listMessages).mockResolvedValueOnce(BASE_THREAD);
    vi.mocked(procedureMessagesApi.editMessage).mockResolvedValueOnce({
      ...BASE_THREAD.messages[1],
      body: "Poder corregido",
      revisions: [
        ...BASE_THREAD.messages[1].revisions,
        {
          id: "rev-2",
          revisionNumber: 2,
          previousBody: "Poder actualizado",
          previousRecordedAt: "2026-12-14T10:25:00-05:00",
          editedAt: "2026-12-14T11:05:00-05:00",
          editedBy: "user-sa",
        },
      ],
    });

    render(
      <TramiteMuroMensajesCard
        procedureInstanceId="proc-14775"
        surface="superadmin"
        isSuperAdmin
      />,
    );

    await screen.findByText("Poder actualizado");
    await user.click(screen.getByRole("button", { name: /^Editar$/i }));

    const editBox = screen.getByLabelText(/Editar mensaje/i);
    await user.clear(editBox);
    await user.type(editBox, "Poder corregido");
    await user.click(screen.getByRole("button", { name: /Guardar edición/i }));

    await waitFor(() => {
      expect(procedureMessagesApi.editMessage).toHaveBeenCalledWith(
        "superadmin",
        "proc-14775",
        "msg-sa-1",
        "Poder corregido",
        undefined,
      );
    });
    expect(await screen.findByText("Poder corregido")).toBeInTheDocument();
  });

  it("muestra aviso informativo sin compositor cuando el trámite no tiene OT asignado", async () => {
    vi.mocked(procedureMessagesApi.listMessages).mockResolvedValueOnce({
      ...BASE_THREAD,
      canPublish: false,
      cannotPublishReason:
        "El muro de mensajes se habilita cuando el trámite ha sido radicado ante un organismo de tránsito.",
      messages: [],
    });

    render(
      <TramiteMuroMensajesCard
        procedureInstanceId="proc-borrador"
        surface="superadmin"
        isSuperAdmin
      />,
    );

    await screen.findByTestId("muro-mensajes-no-ot");
    expect(screen.queryByRole("button", { name: /Publicar/i })).not.toBeInTheDocument();
  });
});
