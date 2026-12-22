// Ola muro-gestor (F#15070 · F#15071) — HU #15076 (A5) · #15077 (A6) · #15081 (B4) · #15082 (B5).
// Tarjeta «Mensajes del trámite» por canal: pestañas por viewer desde `availableThreads` (A-1, SP-24),
// carga perezosa (A-5), literales cerrados de spec-ui §2 (A-6), siete estados (A-7..A-14), región viva y
// foco (A-16, A-17), tokens sin HEX (A-20), autor «Nombre · Entidad» (A-21), deep link (A-23..A-25),
// texto sin HTML (SP-23). Fixtures solo con placeholders (Ley 1581).
//
// Uso de ejemplo:
//   <TramiteMuroMensajesCard procedureInstanceId={id} viewer="gestor" initialHilo="gestor-plataforma" />
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { TramiteMuroMensajesCard } from "../TramiteMuroMensajesCard";
import {
  procedureMessagesApi,
  ProcedureMessagesApiError,
  type ProcedureMessageItem,
  type ProcedureMessageThreadCapability,
  type ProcedureMessageThreadId,
  type ProcedureMessageThreadResult,
} from "@/lib/api/procedure-messages";
import { formatFechaHora } from "@/lib/format/date";
import { contrastRatio } from "@/lib/brand/contrast";
import { readDesignCss } from "../../../../__tests__/helpers/read-design-css";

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

const ORG = "Organismo de ejemplo";
const EMP = "Empresa de ejemplo";
const PERSONA = "Usuario de ejemplo";

const scrollIntoView = vi.fn();
Element.prototype.scrollIntoView = scrollIntoView;

function cap(
  thread: ProcedureMessageThreadId,
  over: Partial<ProcedureMessageThreadCapability> = {},
): ProcedureMessageThreadCapability {
  return { thread, readOnly: false, canPublish: true, cannotPublishCode: null, ...over };
}

const CAPS_GESTOR = [cap("gestor-organismo"), cap("gestor-plataforma")];
const CAPS_OT = [cap("organismo-plataforma"), cap("gestor-organismo")];
const CAPS_SA = [
  cap("organismo-plataforma"),
  cap("gestor-plataforma"),
  cap("gestor-organismo", { readOnly: true, canPublish: false, cannotPublishCode: "hilo_solo_lectura" }),
];

function hilo(
  thread: ProcedureMessageThreadId,
  over: Partial<ProcedureMessageThreadResult> = {},
): ProcedureMessageThreadResult {
  return {
    procedureInstanceId: "proc-1",
    referenceNumber: "RAD-0001",
    thread,
    transitOfficeId: null,
    transitOfficeName: ORG,
    companyName: EMP,
    maxCharacters: 25,
    canPublish: true,
    readOnly: false,
    cannotPublishCode: null,
    cannotPublishReason: null,
    counterpartHasRecipients: true,
    counterpartRecipientsCount: null,
    availableThreads: CAPS_GESTOR,
    messages: [],
    ...over,
  };
}

function msg(id: string, over: Partial<ProcedureMessageItem> = {}): ProcedureMessageItem {
  return {
    id,
    procedureInstanceId: "proc-1",
    thread: "gestor-organismo",
    authorSide: "OT",
    authorDisplayName: PERSONA,
    authorEntityName: ORG,
    body: "Texto de ejemplo",
    isEdited: false,
    createdAt: "2026-12-14T10:15:00-05:00",
    editedAt: null,
    isOwnMessage: false,
    revisions: [],
    dispatchStatus: null,
    ...over,
  };
}

/** Responde `listMessages` por hilo; un hilo sin respuesta devuelve 404 (fail-closed). */
function servir(map: Partial<Record<ProcedureMessageThreadId, ProcedureMessageThreadResult | Error>>) {
  vi.mocked(procedureMessagesApi.listMessages).mockImplementation(async (_s, _id, opts) => {
    const r = opts?.thread ? map[opts.thread] : undefined;
    if (r instanceof Error) throw r;
    if (!r) throw new ProcedureMessagesApiError(404, "tramite_o_mensaje_no_encontrado", [], "x");
    return r;
  });
}

const llamadas = () => vi.mocked(procedureMessagesApi.listMessages).mock.calls;
const hilosPedidos = () => llamadas().map((c) => c[2]?.thread);
const nombresPestanas = () => screen.getAllByRole("tab").map((t) => t.textContent);
const panelActivo = () => screen.getByRole("tabpanel");

beforeEach(() => {
  vi.clearAllMocks();
});

describe("HU #15076 (A5) — gestor: pestaña Organismo", () => {
  it("A-1/A-6: pestañas Organismo y Plataforma, Organismo por defecto y literales de §2", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo"), "gestor-plataforma": hilo("gestor-plataforma") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const organismo = await screen.findByRole("tab", { name: "Organismo" });
    expect(organismo).toHaveAttribute("aria-selected", "true");
    expect(nombresPestanas()).toEqual(["Organismo", "Plataforma"]);
    expect(screen.getByRole("tablist", { name: "Canales de mensajes del trámite" })).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Mensajes del trámite" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 3, name: "Mensajes del trámite" })).toBeInTheDocument();
    expect(screen.getByText("Anclado al radicado RAD-0001")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Actualizar" })).toBeInTheDocument();

    const panel = panelActivo();
    expect(
      within(panel).getByText(
        "Canal escrito con Organismo de ejemplo, el organismo de tránsito que recibió el trámite.",
      ),
    ).toBeInTheDocument();
    expect(within(panel).getByTestId("muro-mensajes-empty")).toHaveTextContent(
      "Aún no hay mensajes con el organismo de tránsito. Escribe el primero en el cuadro de abajo.",
    );
    const textarea = within(panel).getByLabelText("Mensaje para el organismo de tránsito");
    expect(textarea).toHaveAttribute("placeholder", "Escribe tu mensaje…");
    expect(within(panel).getByTestId("muro-mensajes-counter")).toHaveTextContent("0 / 25 caracteres");
    expect(within(panel).getByText("Ctrl + Enter publica.")).toBeInTheDocument();
    expect(within(panel).getByTestId("muro-mensajes-franja")).toHaveTextContent(
      "Límite: 25 caracteres · Aviso por correo activo",
    );
    expect(within(panel).getByTestId("muro-mensajes-franja")).not.toHaveTextContent("destinatario");
    // G7/G8: ni conteo ni enlace de configuración fuera del SuperAdmin.
    expect(screen.queryByRole("link", { name: "Configuración de mensajes" })).toBeNull();

    expect(llamadas()).toHaveLength(1);
    expect(llamadas()[0][0]).toBe("gestor");
    expect(llamadas()[0][1]).toBe("proc-1");
    expect(hilosPedidos()).toEqual(["gestor-organismo"]);
  });

  it("franja sin avisos: literal de §2.9", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo", { counterpartHasRecipients: false }) });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    expect(await screen.findByTestId("muro-mensajes-franja")).toHaveTextContent(
      "Límite: 25 caracteres · Sin correo de aviso: el mensaje queda registrado en el trámite.",
    );
  });

  it("A5: publicar agrega «Nombre · Entidad» con fecha de Bogotá, anuncia y devuelve el foco (A-10, A-16, A-17)", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    vi.mocked(procedureMessagesApi.publishMessage).mockResolvedValueOnce(
      msg("m-nuevo", {
        authorSide: "GESTOR",
        authorEntityName: EMP,
        body: "Hola organismo",
        isOwnMessage: true,
        createdAt: "2026-12-14T11:00:00-05:00",
        dispatchStatus: "pendiente",
      }),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const textarea = await screen.findByLabelText("Mensaje para el organismo de tránsito");
    await user.type(textarea, "Hola organismo");
    await user.click(screen.getByRole("button", { name: "Publicar" }));

    await waitFor(() =>
      expect(procedureMessagesApi.publishMessage).toHaveBeenCalledWith(
        "gestor",
        "proc-1",
        "Hola organismo",
        expect.objectContaining({ thread: "gestor-organismo" }),
      ),
    );
    const item = await screen.findByTestId("muro-mensaje-m-nuevo");
    expect(item).toHaveTextContent(`${PERSONA} · ${EMP}`);
    expect(item).toHaveTextContent(formatFechaHora("2026-12-14T11:00:00-05:00"));
    expect(textarea).toHaveValue("");
    expect(screen.getByTestId("muro-mensajes-anuncio")).toHaveTextContent("Mensaje publicado.");
    expect(document.activeElement).toBe(textarea);
    expect(screen.queryByTestId("muro-mensajes-sin-destinatario")).toBeNull();
  });

  it("A5: editar el propio muestra (editado) y las versiones; solo el propio tiene «Editar»", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [
          msg("m-ot", { authorSide: "OT" }),
          msg("m-otro", { authorSide: "GESTOR", authorEntityName: EMP, isOwnMessage: false }),
          msg("m-mio", { authorSide: "GESTOR", authorEntityName: EMP, isOwnMessage: true, body: "Primera versión" }),
        ],
      }),
    });
    vi.mocked(procedureMessagesApi.editMessage).mockResolvedValueOnce(
      msg("m-mio", {
        authorSide: "GESTOR",
        authorEntityName: EMP,
        isOwnMessage: true,
        body: "Segunda versión",
        isEdited: true,
        editedAt: "2026-12-14T11:05:00-05:00",
        revisions: [
          {
            id: "rev-1",
            revisionNumber: 1,
            previousBody: "Primera versión",
            previousRecordedAt: "2026-12-14T10:15:00-05:00",
            editedAt: "2026-12-14T11:05:00-05:00",
          },
        ],
      }),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await screen.findByTestId("muro-mensaje-m-mio");
    // NEGATIVO A5: mensajes ajenos (organismo u otro usuario de la empresa) sin «Editar».
    expect(screen.getAllByRole("button", { name: "Editar" })).toHaveLength(1);
    expect(within(screen.getByTestId("muro-mensaje-m-ot")).queryByRole("button", { name: "Editar" })).toBeNull();
    expect(within(screen.getByTestId("muro-mensaje-m-otro")).queryByRole("button", { name: "Editar" })).toBeNull();

    await user.click(within(screen.getByTestId("muro-mensaje-m-mio")).getByRole("button", { name: "Editar" }));
    const caja = screen.getByLabelText("Editar mensaje");
    await user.clear(caja);
    await user.type(caja, "Segunda versión");
    await user.click(screen.getByRole("button", { name: "Guardar edición" }));

    await waitFor(() =>
      expect(procedureMessagesApi.editMessage).toHaveBeenCalledWith(
        "gestor",
        "proc-1",
        "m-mio",
        "Segunda versión",
        expect.objectContaining({ thread: "gestor-organismo" }),
      ),
    );
    const editado = await screen.findByTestId("muro-mensaje-m-mio");
    await waitFor(() => expect(editado).toHaveTextContent("Segunda versión"));
    expect(editado).toHaveTextContent("(editado)");
    expect(screen.getByTestId("muro-mensajes-anuncio")).toHaveTextContent("Edición guardada.");
    await user.click(within(editado).getByRole("button", { name: "ver original" }));
    expect(screen.getByTestId("muro-revisiones-m-mio")).toHaveTextContent("Primera versión");
  });

  it("A-17: Escape cancela la edición y devuelve el foco a su «Editar»", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-mio", { authorSide: "GESTOR", isOwnMessage: true })],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const editar = await screen.findByRole("button", { name: "Editar" });
    await user.click(editar);
    expect(screen.getByLabelText("Editar mensaje")).toHaveFocus();
    await user.keyboard("{Escape}");
    expect(screen.queryByLabelText("Editar mensaje")).toBeNull();
    expect(screen.getByRole("button", { name: "Editar" })).toHaveFocus();
  });

  it("A5 NEGATIVO: exceso de caracteres deshabilita Publicar y el contador lo señala", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const textarea = await screen.findByLabelText("Mensaje para el organismo de tránsito");
    await user.type(textarea, "abcdefghijklmnopqrstuvwxyz");
    expect(screen.getByRole("button", { name: "Publicar" })).toBeDisabled();
    expect(screen.getByTestId("muro-mensajes-counter")).toHaveTextContent(
      "26 / 25 caracteres · supera el límite",
    );
    expect(textarea).toHaveAttribute("aria-invalid", "true");
  });

  it("A-8 cargando: esqueletos y «Cargando mensajes…» con role=status", async () => {
    vi.mocked(procedureMessagesApi.listMessages).mockReturnValue(new Promise(() => undefined));
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    const cargando = await screen.findByTestId("muro-mensajes-loading");
    expect(cargando).toHaveAttribute("role", "status");
    expect(cargando).toHaveTextContent("Cargando mensajes…");
  });

  it("A-9 error: literales fijos (sin texto del servidor), Reintentar recarga solo ese hilo y enfoca el panel", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": new Error("detalle interno del servidor") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const error = await screen.findByTestId("muro-mensajes-error");
    expect(error).toHaveAttribute("role", "alert");
    expect(error).toHaveTextContent("No se pudieron cargar los mensajes");
    expect(error).toHaveTextContent("Revisa tu conexión e inténtalo de nuevo.");
    expect(screen.queryByText(/detalle interno del servidor/)).toBeNull();

    servir({ "gestor-organismo": hilo("gestor-organismo") });
    await user.click(within(error).getByRole("button", { name: "Reintentar" }));
    await screen.findByTestId("muro-mensajes-empty");
    expect(hilosPedidos()).toEqual(["gestor-organismo", "gestor-organismo"]);
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByTestId("muro-hilo-cuerpo")),
    );
  });

  it("A-11/A-14: gestor sin organismo ⇒ tarjeta compacta con el motivo, sin pestañas ni compositor", async () => {
    const noDisp = { canPublish: false, cannotPublishCode: "organismo_no_asignado" as const };
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        ...noDisp,
        transitOfficeName: null,
        availableThreads: [cap("gestor-organismo", noDisp), cap("gestor-plataforma", noDisp)],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const aviso = await screen.findByTestId("muro-mensajes-no-disponible");
    expect(aviso).toHaveAttribute("role", "status");
    expect(aviso).toHaveTextContent(
      "Los mensajes se habilitan cuando el trámite tenga un organismo de tránsito asignado.",
    );
    expect(screen.getByRole("heading", { level: 3, name: "Mensajes del trámite" })).toBeInTheDocument();
    expect(screen.queryByRole("tablist")).toBeNull();
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(screen.queryByRole("log")).toBeNull();
  });

  it("A-11: con organismo pero sin recibir ⇒ literal de estado anterior a RecibidosPorOrganismo", async () => {
    const noDisp = { canPublish: false, cannotPublishCode: "organismo_no_asignado" as const };
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        ...noDisp,
        availableThreads: [cap("gestor-organismo", noDisp), cap("gestor-plataforma", noDisp)],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    expect(await screen.findByTestId("muro-mensajes-no-disponible")).toHaveTextContent(
      "Los mensajes se habilitan cuando el organismo de tránsito reciba el trámite.",
    );
  });

  it("A-13: publicado sin destinatario ⇒ aviso informativo y el mensaje queda en la lista", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo", { counterpartHasRecipients: false }) });
    vi.mocked(procedureMessagesApi.publishMessage).mockResolvedValueOnce(
      msg("m-nuevo", { authorSide: "GESTOR", isOwnMessage: true, dispatchStatus: "omitido" }),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.type(await screen.findByLabelText("Mensaje para el organismo de tránsito"), "Texto");
    await user.click(screen.getByRole("button", { name: "Publicar" }));

    const literal =
      "Mensaje publicado. El organismo de tránsito no tiene correos de aviso configurados; verá el mensaje al abrir el trámite.";
    expect(await screen.findByTestId("muro-mensajes-sin-destinatario")).toHaveTextContent(literal);
    expect(screen.getByTestId("muro-mensaje-m-nuevo")).toBeInTheDocument();
    expect(screen.getByTestId("muro-mensajes-anuncio")).toHaveTextContent(literal);
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("error al publicar: literal fijo y el texto sigue en el cuadro", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    vi.mocked(procedureMessagesApi.publishMessage).mockRejectedValueOnce(
      new ProcedureMessagesApiError(500, null, [], "detalle interno"),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const textarea = await screen.findByLabelText("Mensaje para el organismo de tránsito");
    await user.type(textarea, "Texto");
    await user.click(screen.getByRole("button", { name: "Publicar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "No se pudo publicar el mensaje. Tu texto sigue en el cuadro; inténtalo de nuevo.",
    );
    expect(textarea).toHaveValue("Texto");
    expect(screen.queryByText(/detalle interno/)).toBeNull();
  });

  it("429 al publicar ⇒ literal de D-sec-1", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    vi.mocked(procedureMessagesApi.publishMessage).mockRejectedValueOnce(
      new ProcedureMessagesApiError(429, null, [], "Error HTTP 429"),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.type(await screen.findByLabelText("Mensaje para el organismo de tránsito"), "Texto");
    await user.click(screen.getByRole("button", { name: "Publicar" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Estás enviando mensajes muy rápido; espera un momento.",
    );
  });

  it("error al editar ⇒ literal fijo de §2.6", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-mio", { authorSide: "GESTOR", isOwnMessage: true })],
      }),
    });
    vi.mocked(procedureMessagesApi.editMessage).mockRejectedValueOnce(
      new ProcedureMessagesApiError(500, null, [], "detalle interno"),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.click(await screen.findByRole("button", { name: "Editar" }));
    const caja = screen.getByLabelText("Editar mensaje");
    await user.clear(caja);
    await user.type(caja, "Otro texto");
    await user.click(screen.getByRole("button", { name: "Guardar edición" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "No se pudo guardar la edición. Inténtalo de nuevo.",
    );
  });

  it("A5 NEGATIVO G3: sin Plataforma si el servidor no la ofrece; nunca organismo-plataforma ni rutas OT/SA", async () => {
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        // El servidor (por error) ofrece el hilo privado: la tarjeta lo descarta por superficie.
        availableThreads: [cap("gestor-organismo"), cap("organismo-plataforma")],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await screen.findByRole("tab", { name: "Organismo" });
    expect(nombresPestanas()).toEqual(["Organismo"]);
    expect(screen.queryByRole("tab", { name: "Plataforma" })).toBeNull();
    expect(hilosPedidos()).not.toContain("organismo-plataforma");
    expect(llamadas().every((c) => c[0] === "gestor")).toBe(true);
  });

  it("A-5: carga perezosa — cada pestaña se pide al abrirla una sola vez; «Actualizar» recarga la activa", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo"), "gestor-plataforma": hilo("gestor-plataforma") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await screen.findByRole("tab", { name: "Organismo" });
    expect(hilosPedidos()).toEqual(["gestor-organismo"]);
    await user.click(screen.getByRole("tab", { name: "Plataforma" }));
    expect(
      await screen.findByText(
        "Canal escrito con el equipo de la plataforma. El organismo de tránsito no lo ve.",
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole("tab", { name: "Organismo" }));
    expect(hilosPedidos()).toEqual(["gestor-organismo", "gestor-plataforma"]);
    await user.click(screen.getByRole("button", { name: "Actualizar" }));
    await waitFor(() =>
      expect(hilosPedidos()).toEqual(["gestor-organismo", "gestor-plataforma", "gestor-organismo"]),
    );
  });

  it("A-23/A-24: initialHilo válido selecciona la pestaña, pide ese hilo, desplaza y enfoca la pestaña", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo"), "gestor-plataforma": hilo("gestor-plataforma") });
    render(
      <TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" initialHilo="gestor-plataforma" />,
    );

    const plataforma = await screen.findByRole("tab", { name: "Plataforma" });
    expect(plataforma).toHaveAttribute("aria-selected", "true");
    expect(hilosPedidos()[0]).toBe("gestor-plataforma");
    await waitFor(() => expect(plataforma).toHaveFocus());
    expect(scrollIntoView).toHaveBeenCalled();
  });

  it.each(["organismo-plataforma", "GESTOR-PLATAFORMA", "cualquiera"])(
    "A-25: initialHilo %s (inválido o no visible) se ignora en silencio",
    async (raw) => {
      servir({ "gestor-organismo": hilo("gestor-organismo"), "gestor-plataforma": hilo("gestor-plataforma") });
      render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" initialHilo={raw} />);

      expect(await screen.findByRole("tab", { name: "Organismo" })).toHaveAttribute("aria-selected", "true");
      expect(hilosPedidos()).toEqual(["gestor-organismo"]);
      expect(screen.queryByTestId("muro-mensajes-error")).toBeNull();
    },
  );
});

describe("Tramo de corrección (CR-fe1-2, decisión 2026-12-14)", () => {
  it("CR-fe1-2 A-25 servidor: initialHilo gestor-plataforma con 404 ⇒ Organismo activa, ambos hilos pedidos y sin error", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    render(
      <TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" initialHilo="gestor-plataforma" />,
    );

    expect(await screen.findByRole("tab", { name: "Organismo" })).toHaveAttribute("aria-selected", "true");
    expect(hilosPedidos()).toEqual(["gestor-plataforma", "gestor-organismo"]);
    expect(screen.queryByTestId("muro-mensajes-error")).toBeNull();
  });

  it("decisión 2026-12-14: gestor en readOnly ⇒ aviso fijo de solo lectura, sin compositor ni «Editar»", async () => {
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-mio", { authorSide: "GESTOR", isOwnMessage: true, authorEntityName: EMP })],
      }),
      "gestor-plataforma": hilo("gestor-plataforma"),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" readOnly />);

    expect(await screen.findByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(
      "Solo lectura: abre el trámite para publicar mensajes.",
    );
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(screen.queryByRole("button", { name: "Publicar" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Editar" })).toBeNull();
  });
});

describe("HU #15077 (A6) — organismo: pestañas Plataforma y Empresa", () => {
  it("A-1/A-6: Plataforma por defecto, Empresa con su ayuda; ruta OT con transitOfficeId", async () => {
    const user = userEvent.setup();
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: CAPS_OT }),
      "gestor-organismo": hilo("gestor-organismo", { availableThreads: CAPS_OT }),
    });
    render(
      <TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" transitOfficeId="office-1" />,
    );

    expect(await screen.findByRole("tab", { name: "Plataforma" })).toHaveAttribute("aria-selected", "true");
    expect(nombresPestanas()).toEqual(["Plataforma", "Empresa"]);
    expect(screen.getByText("Canal privado con la plataforma. La empresa gestora no lo ve.")).toBeInTheDocument();
    expect(screen.getByLabelText("Mensaje para la plataforma")).toBeInTheDocument();
    expect(llamadas()[0]).toEqual([
      "ot",
      "proc-1",
      expect.objectContaining({ thread: "organismo-plataforma", transitOfficeId: "office-1" }),
    ]);

    await user.click(screen.getByRole("tab", { name: "Empresa" }));
    expect(
      await screen.findByText("Canal escrito con Empresa de ejemplo, la empresa gestora del trámite."),
    ).toBeInTheDocument();
    expect(screen.getByLabelText("Mensaje para la empresa gestora")).toBeInTheDocument();
    expect(within(panelActivo()).getByTestId("muro-mensajes-empty")).toHaveTextContent(
      "Aún no hay mensajes con la empresa gestora. Escribe el primero en el cuadro de abajo.",
    );
  });

  it("A6 G1: lo publicado en Empresa queda solo en Empresa, y lo de Plataforma solo en Plataforma", async () => {
    const user = userEvent.setup();
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: CAPS_OT }),
      "gestor-organismo": hilo("gestor-organismo", { availableThreads: CAPS_OT }),
    });
    vi.mocked(procedureMessagesApi.publishMessage)
      .mockResolvedValueOnce(msg("m-emp", { isOwnMessage: true, body: "Para la empresa" }))
      .mockResolvedValueOnce(
        msg("m-pla", { thread: "organismo-plataforma", isOwnMessage: true, body: "Para la plataforma" }),
      );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" />);

    await user.click(await screen.findByRole("tab", { name: "Empresa" }));
    await user.type(await screen.findByLabelText("Mensaje para la empresa gestora"), "Para la empresa");
    await user.click(within(panelActivo()).getByRole("button", { name: "Publicar" }));
    await within(panelActivo()).findByTestId("muro-mensaje-m-emp");
    expect(procedureMessagesApi.publishMessage).toHaveBeenLastCalledWith(
      "ot",
      "proc-1",
      "Para la empresa",
      expect.objectContaining({ thread: "gestor-organismo" }),
    );

    await user.click(screen.getByRole("tab", { name: "Plataforma" }));
    expect(within(panelActivo()).queryByTestId("muro-mensaje-m-emp")).toBeNull();
    await user.type(within(panelActivo()).getByLabelText("Mensaje para la plataforma"), "Para la plataforma");
    await user.click(within(panelActivo()).getByRole("button", { name: "Publicar" }));
    await within(panelActivo()).findByTestId("muro-mensaje-m-pla");

    await user.click(screen.getByRole("tab", { name: "Empresa" }));
    expect(within(panelActivo()).queryByTestId("muro-mensaje-m-pla")).toBeNull();
    expect(within(panelActivo()).getByTestId("muro-mensaje-m-emp")).toBeInTheDocument();
  });

  it("A6 NEGATIVO G5: el organismo no ve Gestor↔Plataforma aunque el servidor la liste", async () => {
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", {
        availableThreads: [...CAPS_OT, cap("gestor-plataforma")],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" />);
    await screen.findByRole("tab", { name: "Plataforma" });
    expect(nombresPestanas()).toEqual(["Plataforma", "Empresa"]);
    expect(hilosPedidos()).not.toContain("gestor-plataforma");
  });

  it("A6 CF-8: Empresa no disponible muestra el motivo sin compositor; Plataforma conserva el suyo", async () => {
    const user = userEvent.setup();
    const noDisp = { canPublish: false, cannotPublishCode: "organismo_no_asignado" as const };
    const caps = [cap("organismo-plataforma"), cap("gestor-organismo", noDisp)];
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: caps }),
      "gestor-organismo": hilo("gestor-organismo", { ...noDisp, availableThreads: caps }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" />);

    await user.click(await screen.findByRole("tab", { name: "Empresa" }));
    const aviso = await within(panelActivo()).findByTestId("muro-mensajes-no-disponible");
    expect(aviso).toHaveTextContent(
      "Los mensajes se habilitan cuando el organismo de tránsito reciba el trámite.",
    );
    expect(within(panelActivo()).queryByRole("textbox")).toBeNull();
    await user.click(screen.getByRole("tab", { name: "Plataforma" }));
    expect(within(panelActivo()).getByLabelText("Mensaje para la plataforma")).toBeInTheDocument();
  });

  it("A-11: no disponible con mensajes ⇒ la lista sigue visible", async () => {
    const noDisp = { canPublish: false, cannotPublishCode: "organismo_no_asignado" as const };
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", {
        ...noDisp,
        availableThreads: CAPS_OT,
        messages: [msg("m-1", { thread: "organismo-plataforma" })],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" />);
    await screen.findByTestId("muro-mensajes-no-disponible");
    expect(screen.getByTestId("muro-mensaje-m-1")).toBeInTheDocument();
    expect(screen.getByRole("tablist")).toBeInTheDocument();
  });

  it("A-12: OT con readOnly ⇒ aviso de solo lectura en lugar del compositor y sin «Editar»", async () => {
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", {
        availableThreads: CAPS_OT,
        messages: [msg("m-mio", { thread: "organismo-plataforma", isOwnMessage: true })],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" readOnly />);
    expect(await screen.findByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(
      "Solo lectura: no tienes permiso para publicar en este trámite.",
    );
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(screen.queryByRole("button", { name: "Editar" })).toBeNull();
  });

  it("A-23: initialHilo gestor-organismo abre la pestaña Empresa", async () => {
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: CAPS_OT }),
      "gestor-organismo": hilo("gestor-organismo", { availableThreads: CAPS_OT }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" initialHilo="gestor-organismo" />);
    expect(await screen.findByRole("tab", { name: "Empresa" })).toHaveAttribute("aria-selected", "true");
    expect(hilosPedidos()).toEqual(["gestor-organismo"]);
  });
});

describe("HU #15081 (B4) — Plataforma del gestor y solo lectura de la cabeza", () => {
  it("B4: lo publicado en Plataforma aparece solo en Plataforma", async () => {
    const user = userEvent.setup();
    servir({ "gestor-organismo": hilo("gestor-organismo"), "gestor-plataforma": hilo("gestor-plataforma") });
    vi.mocked(procedureMessagesApi.publishMessage).mockResolvedValueOnce(
      msg("m-pla", { thread: "gestor-plataforma", authorSide: "GESTOR", isOwnMessage: true }),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.click(await screen.findByRole("tab", { name: "Plataforma" }));
    await user.type(await screen.findByLabelText("Mensaje para la plataforma"), "Texto");
    await user.click(within(panelActivo()).getByRole("button", { name: "Publicar" }));
    await within(panelActivo()).findByTestId("muro-mensaje-m-pla");
    expect(procedureMessagesApi.publishMessage).toHaveBeenCalledWith(
      "gestor",
      "proc-1",
      "Texto",
      expect.objectContaining({ thread: "gestor-plataforma" }),
    );
    await user.click(screen.getByRole("tab", { name: "Organismo" }));
    expect(within(panelActivo()).queryByTestId("muro-mensaje-m-pla")).toBeNull();
  });

  it("B4 CF-7: cabeza ⇒ ambas pestañas en solo lectura por la ruta de red, sin compositor ni «Editar»", async () => {
    const user = userEvent.setup();
    const ro = { readOnly: true, canPublish: false, cannotPublishCode: "hilo_solo_lectura" as const };
    const caps = [cap("gestor-organismo", ro), cap("gestor-plataforma", ro)];
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        ...ro,
        availableThreads: caps,
        // Aunque llegara marcado como propio, la cabeza nunca edita.
        messages: [msg("m-1", { isOwnMessage: true })],
      }),
      "gestor-plataforma": hilo("gestor-plataforma", { ...ro, availableThreads: caps }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor-cabeza" />);

    expect(await screen.findByRole("tab", { name: "Organismo (solo lectura)" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    expect(screen.getByRole("tab", { name: "Plataforma (solo lectura)" })).toBeInTheDocument();
    expect(llamadas()[0][0]).toBe("red");
    const literalAyuda = "Consulta de los mensajes del trámite de Empresa de ejemplo.";
    const literalRo =
      "Solo lectura: tu empresa consulta este trámite de Empresa de ejemplo y no puede publicar mensajes.";
    expect(within(panelActivo()).getByText(literalAyuda)).toBeInTheDocument();
    expect(within(panelActivo()).getByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(literalRo);
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(screen.queryByRole("button", { name: "Editar" })).toBeNull();

    await user.click(screen.getByRole("tab", { name: "Plataforma (solo lectura)" }));
    expect(await within(panelActivo()).findByTestId("muro-mensajes-empty")).toHaveTextContent(
      "Aún no hay mensajes en este canal.",
    );
    expect(within(panelActivo()).getByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(literalRo);
    // NEGATIVO B4: la cabeza no dispara escrituras ni rutas fuera de la de red.
    expect(procedureMessagesApi.publishMessage).not.toHaveBeenCalled();
    expect(procedureMessagesApi.editMessage).not.toHaveBeenCalled();
    expect(llamadas().every((c) => c[0] === "red")).toBe(true);
    expect(hilosPedidos()).not.toContain("organismo-plataforma");
  });
});

describe("HU #15082 (B5) — SuperAdmin: hilos del gestor", () => {
  const servirSa = () =>
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", {
        availableThreads: CAPS_SA,
        counterpartRecipientsCount: 2,
      }),
      "gestor-plataforma": hilo("gestor-plataforma", { availableThreads: CAPS_SA }),
      "gestor-organismo": hilo("gestor-organismo", {
        availableThreads: CAPS_SA,
        readOnly: true,
        canPublish: false,
        cannotPublishCode: "hilo_solo_lectura",
        counterpartHasRecipients: false,
        messages: [msg("m-go", { isOwnMessage: true })],
      }),
    });

  it("B5/A-1: Organismo · Empresa · Empresa y organismo (candado), Organismo por defecto; conteo y enlace solo SA", async () => {
    servirSa();
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" />);

    expect(await screen.findByRole("tab", { name: "Organismo" })).toHaveAttribute("aria-selected", "true");
    expect(nombresPestanas()).toEqual(["Organismo", "Empresa", "Empresa y organismo (solo lectura)"]);
    expect(llamadas()[0][0]).toBe("superadmin");
    expect(screen.getByText("Canal privado con Organismo de ejemplo. La empresa gestora no lo ve.")).toBeInTheDocument();
    expect(screen.getByTestId("muro-mensajes-franja")).toHaveTextContent(
      "Límite: 25 caracteres · Aviso por correo activo (2 destinatarios)",
    );
    expect(screen.getByRole("link", { name: "Configuración de mensajes" })).toHaveAttribute(
      "href",
      "/admin/plataforma/configuracion-mensajes",
    );
  });

  it("B5: Empresa publica en gestor-plataforma con su ayuda", async () => {
    const user = userEvent.setup();
    servirSa();
    vi.mocked(procedureMessagesApi.publishMessage).mockResolvedValueOnce(
      msg("m-sa", { thread: "gestor-plataforma", authorSide: "SUPER_ADMIN", authorEntityName: null, isOwnMessage: true }),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" />);

    await user.click(await screen.findByRole("tab", { name: "Empresa" }));
    expect(
      await screen.findByText("Canal escrito con Empresa de ejemplo. El organismo de tránsito no lo ve."),
    ).toBeInTheDocument();
    await user.type(screen.getByLabelText("Mensaje para la empresa gestora"), "Texto");
    await user.click(within(panelActivo()).getByRole("button", { name: "Publicar" }));
    // A-21: el SuperAdmin firma como «Plataforma» (D-4).
    expect(await screen.findByTestId("muro-mensaje-m-sa")).toHaveTextContent(`${PERSONA} · Plataforma`);
    expect(procedureMessagesApi.publishMessage).toHaveBeenCalledWith(
      "superadmin",
      "proc-1",
      "Texto",
      expect.objectContaining({ thread: "gestor-plataforma" }),
    );
  });

  it("B5 NEGATIVO/A-4: Empresa y organismo sin compositor ni «Editar», con aviso y ayuda de §2", async () => {
    const user = userEvent.setup();
    servirSa();
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" />);

    await user.click(await screen.findByRole("tab", { name: "Empresa y organismo (solo lectura)" }));
    const panel = panelActivo();
    expect(await within(panel).findByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(
      "Solo lectura: la plataforma supervisa este canal, pero no publica ni recibe avisos en él.",
    );
    expect(within(panel).getByText("Conversación entre Empresa de ejemplo y Organismo de ejemplo.")).toBeInTheDocument();
    expect(within(panel).queryByRole("textbox")).toBeNull();
    expect(within(panel).queryByRole("button", { name: "Editar" })).toBeNull();
    expect(within(panel).queryByTestId("muro-mensajes-franja")).toBeNull();
    expect(procedureMessagesApi.publishMessage).not.toHaveBeenCalled();
    expect(procedureMessagesApi.editMessage).not.toHaveBeenCalled();
  });

  it("A-7: vacío de Empresa y organismo con su literal propio", async () => {
    const user = userEvent.setup();
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: CAPS_SA }),
      "gestor-organismo": hilo("gestor-organismo", {
        availableThreads: CAPS_SA,
        readOnly: true,
        canPublish: false,
        cannotPublishCode: "hilo_solo_lectura",
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" />);
    await user.click(await screen.findByRole("tab", { name: "Empresa y organismo (solo lectura)" }));
    expect(await within(panelActivo()).findByTestId("muro-mensajes-empty")).toHaveTextContent(
      "Aún no hay mensajes entre la empresa gestora y el organismo de tránsito.",
    );
  });

  it("B5 + decisión 2026-12-14: SA en readOnly ⇒ solo lectura en todos sus hilos, sin compositor ni «Editar»", async () => {
    const user = userEvent.setup();
    servir({
      "organismo-plataforma": hilo("organismo-plataforma", {
        availableThreads: CAPS_SA,
        messages: [msg("m-op", { thread: "organismo-plataforma", authorSide: "SUPER_ADMIN", isOwnMessage: true })],
      }),
      "gestor-plataforma": hilo("gestor-plataforma", {
        availableThreads: CAPS_SA,
        messages: [msg("m-gp", { thread: "gestor-plataforma", authorSide: "SUPER_ADMIN", isOwnMessage: true })],
      }),
      "gestor-organismo": hilo("gestor-organismo", {
        availableThreads: CAPS_SA,
        readOnly: true,
        canPublish: false,
        cannotPublishCode: "hilo_solo_lectura",
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" readOnly />);

    // UA-3: con readOnly de la superficie, todas las pestañas llevan candado y «(solo lectura)».
    for (const pestana of ["Organismo (solo lectura)", "Empresa (solo lectura)"]) {
      await user.click(await screen.findByRole("tab", { name: pestana }));
      const panel = panelActivo();
      expect(await within(panel).findByTestId("muro-mensajes-solo-lectura")).toHaveTextContent(
        "Solo lectura: abre el trámite para publicar mensajes.",
      );
      expect(within(panel).queryByRole("textbox")).toBeNull();
      expect(within(panel).queryByRole("button", { name: "Publicar" })).toBeNull();
      expect(within(panel).queryByRole("button", { name: "Editar" })).toBeNull();
    }
    await user.click(screen.getByRole("tab", { name: "Empresa y organismo (solo lectura)" }));
    const panelEo = panelActivo();
    expect(await within(panelEo).findByTestId("muro-mensajes-solo-lectura")).toBeInTheDocument();
    expect(within(panelEo).queryByRole("textbox")).toBeNull();
    expect(procedureMessagesApi.publishMessage).not.toHaveBeenCalled();
  });

  it("B5 deep link: initialHilo gestor-plataforma abre Empresa", async () => {
    servirSa();
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" initialHilo="gestor-plataforma" />);
    expect(await screen.findByRole("tab", { name: "Empresa" })).toHaveAttribute("aria-selected", "true");
    expect(hilosPedidos()[0]).toBe("gestor-plataforma");
  });

  it("SA en el hub OT (surface ot): rótulos de SA con los hilos que ofrece la ruta OT", async () => {
    const caps = [
      cap("organismo-plataforma"),
      cap("gestor-organismo", { readOnly: true, canPublish: false, cannotPublishCode: "hilo_solo_lectura" }),
    ];
    servir({ "organismo-plataforma": hilo("organismo-plataforma", { availableThreads: caps }) });
    render(
      <TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="superadmin" surface="ot" transitOfficeId="office-1" />,
    );
    await screen.findByRole("tab", { name: "Organismo" });
    expect(nombresPestanas()).toEqual(["Organismo", "Empresa y organismo (solo lectura)"]);
    expect(llamadas()[0][0]).toBe("ot");
  });
});

describe("Seguridad, accesibilidad y tokens (SP-23, SP-24, A-16, A-20, A-21)", () => {
  it("SP-23: el cuerpo con HTML o javascript: se pinta como texto literal", async () => {
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [
          msg("m-x", { body: "<img src=x onerror=alert(1)> javascript:alert(1)" }),
          msg("m-y", { authorDisplayName: "<b>x</b>" }),
        ],
      }),
    });
    const { container } = render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    const item = await screen.findByTestId("muro-mensaje-m-x");
    expect(item).toHaveTextContent("<img src=x onerror=alert(1)> javascript:alert(1)");
    expect(container.querySelector("img")).toBeNull();
    expect(container.querySelector("b")).toBeNull();
    expect(container.querySelector('a[href^="javascript:"]')).toBeNull();
  });

  it("A-16: una sola región viva atómica; la lista es role=log sin aria-live", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo", { messages: [msg("m-1")] }) });
    const { container } = render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    await screen.findByTestId("muro-mensaje-m-1");
    const vivas = container.querySelectorAll("[aria-live]");
    expect(vivas).toHaveLength(1);
    expect(vivas[0]).toHaveAttribute("aria-atomic", "true");
    expect(vivas[0]).toHaveAttribute("data-testid", "muro-mensajes-anuncio");
    const log = screen.getByRole("log", { name: "Historial de mensajes: Organismo" });
    expect(log).not.toHaveAttribute("aria-live");
  });

  it("A-21: entidad del autor en texto; sin nombre ⇒ «Usuario de {Entidad}»", async () => {
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-sin", { authorDisplayName: "" })],
      }),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);
    expect(await screen.findByTestId("muro-mensaje-m-sin")).toHaveTextContent(`Usuario de ${ORG}`);
  });

  it("A-20/SP-23/SP-24: sin HEX, sin paleta Tailwind, sin innerHTML ni almacenamiento local", () => {
    for (const f of ["TramiteMuroMensajesCard.tsx", "MuroHilo.tsx"]) {
      const src = readFileSync(join(__dirname, "..", f), "utf8");
      expect(src, f).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
      expect(src, f).not.toMatch(/\b(?:text|bg|border|ring)-(?:white|black)\b|-(?:red|amber|yellow|green|blue|slate|gray)-\d/);
      expect(src, f).not.toMatch(/dangerouslySetInnerHTML|localStorage|sessionStorage/);
    }
  });

  it("A-18 tema oscuro: el texto sobre --di-action usa --di-on-action-tinta con ≥ 4,5:1 en claro y oscuro", () => {
    const css = readDesignCss();
    const [claro, oscuro = ""] = css.split(/\.dark\s*\{/);
    const valor = (bloque: string, token: string) =>
      bloque.match(new RegExp(`${token}:\\s*(?:var\\(--brand-ink,\\s*)?(#[0-9a-fA-F]{6})`))?.[1];
    for (const bloque of [claro, oscuro]) {
      const fondo = valor(bloque, "--di-action");
      const texto = valor(bloque, "--di-on-action-tinta");
      expect(fondo, "--di-action").toBeTruthy();
      expect(texto, "--di-on-action-tinta").toBeTruthy();
      expect(contrastRatio(texto as string, fondo as string)).toBeGreaterThanOrEqual(4.5);
    }
    const src = readFileSync(join(__dirname, "..", "MuroHilo.tsx"), "utf8");
    expect(src).toMatch(/bg-\[var\(--di-action\)\] text-\[var\(--di-on-action-tinta\)\]/);
    expect(src).not.toMatch(/--di-on-action\)/);
  });
});

describe("Tramo de corrección por auditoría UI (UA-2, UA-3)", () => {
  it("UA-2/A-8: mientras carga el hilo por defecto, la barra de pestañas ya es operable con los hilos permitidos", async () => {
    const user = userEvent.setup();
    vi.mocked(procedureMessagesApi.listMessages).mockReturnValue(new Promise(() => undefined));
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    expect(screen.getByRole("tablist", { name: "Canales de mensajes del trámite" })).toBeInTheDocument();
    expect(nombresPestanas()).toEqual(["Organismo", "Plataforma"]);
    expect(screen.getByRole("tab", { name: "Organismo" })).toHaveAttribute("aria-selected", "true");
    expect(within(panelActivo()).getByTestId("muro-mensajes-loading")).toHaveTextContent("Cargando mensajes…");

    await user.click(screen.getByRole("tab", { name: "Plataforma" }));
    expect(screen.getByRole("tab", { name: "Plataforma" })).toHaveAttribute("aria-selected", "true");
    expect(hilosPedidos()).toEqual(["gestor-organismo", "gestor-plataforma"]);
  });

  it("UA-2/G5: durante la carga el organismo solo ve sus hilos permitidos (nunca Gestor↔Plataforma)", () => {
    vi.mocked(procedureMessagesApi.listMessages).mockReturnValue(new Promise(() => undefined));
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="ot" />);
    expect(nombresPestanas()).toEqual(["Plataforma", "Empresa"]);
    expect(hilosPedidos()).toEqual(["organismo-plataforma"]);
  });

  it("UA-2/A-9: si falla el hilo por defecto, las pestañas siguen y se puede abrir otro canal", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": new Error("detalle interno del servidor"),
      "gestor-plataforma": hilo("gestor-plataforma"),
    });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const error = await within(panelActivo()).findByTestId("muro-mensajes-error");
    expect(error).toHaveTextContent("No se pudieron cargar los mensajes");
    expect(nombresPestanas()).toEqual(["Organismo", "Plataforma"]);

    await user.click(screen.getByRole("tab", { name: "Plataforma" }));
    expect(
      await within(panelActivo()).findByText(
        "Canal escrito con el equipo de la plataforma. El organismo de tránsito no lo ve.",
      ),
    ).toBeInTheDocument();
    expect(hilosPedidos()).toEqual(["gestor-organismo", "gestor-plataforma"]);
  });

  it("UA-2/G3: al llegar availableThreads la intersección manda y retira la pestaña no ofrecida", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo", { availableThreads: [cap("gestor-organismo")] }) });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    expect(nombresPestanas()).toEqual(["Organismo", "Plataforma"]);
    await waitFor(() => expect(nombresPestanas()).toEqual(["Organismo"]));
    expect(screen.queryByRole("tab", { name: "Plataforma" })).toBeNull();
    expect(hilosPedidos()).toEqual(["gestor-organismo"]);
  });

  it.each([
    ["gestor", "gestor-organismo", ["Organismo (solo lectura)", "Plataforma (solo lectura)"], CAPS_GESTOR],
    ["ot", "organismo-plataforma", ["Plataforma (solo lectura)", "Empresa (solo lectura)"], CAPS_OT],
  ] as const)(
    "UA-3: %s con readOnly de la superficie ⇒ candado y «(solo lectura)» en cada pestaña",
    async (viewer, porDefecto, esperadas, caps) => {
      servir({ [porDefecto]: hilo(porDefecto, { availableThreads: [...caps] }) });
      render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer={viewer} readOnly />);

      await screen.findByTestId("muro-mensajes-solo-lectura");
      expect(nombresPestanas()).toEqual([...esperadas]);
      for (const nombre of esperadas) {
        const tab = screen.getByRole("tab", { name: nombre });
        expect(tab.querySelector("svg")).not.toBeNull();
      }
    },
  );
});

describe("Tanda de correcciones 2026-12-15 (SF-1, SP-19)", () => {
  const AVISO_DATOS = "No incluyas datos personales que no sean necesarios para el trámite.";
  const LIMITE_EDICIONES = "Este mensaje alcanzó el límite de ediciones; publica uno nuevo.";

  it("SF-1: aviso fijo bajo el compositor, 12 px con tokens y en el aria-describedby del cuadro", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    const caja = await screen.findByLabelText("Mensaje para el organismo de tránsito");
    const aviso = screen.getByTestId("muro-mensajes-aviso-datos");
    expect(aviso).toHaveTextContent(AVISO_DATOS);
    expect(aviso.className).toContain("text-xs");
    expect(aviso.className).toContain("text-[var(--di-text-secondary)]");
    const ids = (caja.getAttribute("aria-describedby") ?? "").split(/\s+/);
    expect(ids).toContain(aviso.id);
    expect(ids.every((id) => document.getElementById(id))).toBe(true);
    expect(ids.length).toBeGreaterThanOrEqual(3);
    // el aviso va debajo del cuadro
    expect(caja.compareDocumentPosition(aviso) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("SF-1 NEGATIVO: sin compositor (solo lectura) no hay aviso de datos personales", async () => {
    servir({ "gestor-organismo": hilo("gestor-organismo") });
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" readOnly />);

    await screen.findByTestId("muro-mensajes-solo-lectura");
    expect(screen.queryByTestId("muro-mensajes-aviso-datos")).toBeNull();
    expect(screen.queryByText(AVISO_DATOS)).toBeNull();
  });

  it("SP-19: 422 limite_revisiones_excedido ⇒ literal fijo, el editor sigue abierto con el texto", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-mio", { authorSide: "GESTOR", isOwnMessage: true })],
      }),
    });
    vi.mocked(procedureMessagesApi.editMessage).mockRejectedValueOnce(
      new ProcedureMessagesApiError(422, "limite_revisiones_excedido", [], "texto del servidor"),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.click(await screen.findByRole("button", { name: "Editar" }));
    const caja = screen.getByLabelText("Editar mensaje");
    await user.clear(caja);
    await user.type(caja, "Otro texto");
    await user.click(screen.getByRole("button", { name: "Guardar edición" }));

    const alerta = await screen.findByRole("alert");
    expect(alerta).toHaveTextContent(LIMITE_EDICIONES);
    expect(alerta).not.toHaveTextContent("texto del servidor");
    expect(screen.getByLabelText("Editar mensaje")).toHaveValue("Otro texto");
    expect(screen.getByRole("button", { name: "Guardar edición" })).toBeInTheDocument();
  });

  it("SP-19 NEGATIVO: otro 422 sin ese código conserva el literal genérico de §2.6", async () => {
    const user = userEvent.setup();
    servir({
      "gestor-organismo": hilo("gestor-organismo", {
        messages: [msg("m-mio", { authorSide: "GESTOR", isOwnMessage: true })],
      }),
    });
    vi.mocked(procedureMessagesApi.editMessage).mockRejectedValueOnce(
      new ProcedureMessagesApiError(422, "otro_codigo", [], "x"),
    );
    render(<TramiteMuroMensajesCard procedureInstanceId="proc-1" viewer="gestor" />);

    await user.click(await screen.findByRole("button", { name: "Editar" }));
    const caja = screen.getByLabelText("Editar mensaje");
    await user.clear(caja);
    await user.type(caja, "Otro texto");
    await user.click(screen.getByRole("button", { name: "Guardar edición" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "No se pudo guardar la edición. Inténtalo de nuevo.",
    );
  });
});
