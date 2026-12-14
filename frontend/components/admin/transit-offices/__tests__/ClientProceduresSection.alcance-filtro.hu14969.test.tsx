// HU #14969 (Feature #14961, Épica #14724) — filtro Empresa acotado al alcance y vacío por alcance.
// El valor de Empresa solo se rehidrata hoy desde el enlace (?empresa=); no hay persistencia por usuario.
import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { ToastProvider } from "@/components/admin/Toast";
import { ClientProceduresSection } from "../ClientProceduresSection";
import type { QueryField } from "@/lib/api/queries";

vi.mock("@/lib/api/admin-ot", () => ({
  fetchOtClientProcedures: vi.fn(),
  searchOtClientProcedures: vi.fn(),
  fetchOtBandejaFilterFields: vi.fn(),
  fetchOtBandejaHealth: vi.fn(),
  fetchOtProfile: vi.fn(),
  searchOtBandejaCounters: vi.fn(),
  approveOtClientProcedure: vi.fn(),
  rejectOtClientProcedure: vi.fn(),
  generarOtConsolidadoMaestro: vi.fn(),
  fetchOtDocuments: vi.fn(),
  fetchOtAttachmentPreviewUrl: vi.fn(),
  adjuntarOtLicenciaTransito: vi.fn(),
}));
vi.mock("@/lib/api/tramites-client", () => ({
  tramitesClient: { listPublishedProcedureTypes: vi.fn().mockResolvedValue([]) },
}));

import {
  fetchOtBandejaHealth,
  searchOtClientProcedures,
  fetchOtBandejaFilterFields,
  fetchOtProfile,
  searchOtBandejaCounters,
} from "@/lib/api/admin-ot";

const OT_ID = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
const AVISO = "Se quitó el filtro de empresa: ese cliente ya no está en tu alcance.";

function campoEmpresa(opciones: { value: string; label: string }[]): QueryField {
  return {
    id: "empresa",
    label: "Empresa",
    kind: "seleccion",
    group: "Trámite",
    operators: ["es_alguno", "no_es_ninguno"],
    options: opciones,
    hint: null,
    admiteLista: false,
  } as unknown as QueryField;
}

function renderSection() {
  return render(
    <ToastProvider>
      <ClientProceduresSection transitOfficeId={OT_ID} />
    </ToastProvider>,
  );
}

function conQueryString(query: string) {
  const original = window.location;
  Object.defineProperty(window, "location", {
    configurable: true,
    writable: true,
    value: { ...original, search: query },
  });
  return () =>
    Object.defineProperty(window, "location", { configurable: true, writable: true, value: original });
}

function condicionesDeLaUltimaBusqueda() {
  return vi.mocked(searchOtClientProcedures).mock.calls.at(-1)?.[0]?.condiciones;
}

describe("ClientProceduresSection — alcance de clientes (HU #14969)", () => {
  let restaurar: (() => void) | null = null;

  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(fetchOtProfile).mockResolvedValue({
      operationMode: "dashboard",
      quipuxReadOnly: false,
      transitOfficeId: OT_ID,
      featureFlags: [],
      revocationWindowBusinessDays: null,
    });
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([]);
    vi.mocked(searchOtClientProcedures).mockResolvedValue({ data: [], totalCount: 0, page: 1, pageSize: 20 });
    vi.mocked(searchOtBandejaCounters).mockResolvedValue({} as never);
    vi.mocked(fetchOtBandejaHealth).mockResolvedValue({
      transitOfficeResolved: true,
      transitOfficeId: OT_ID,
      deliveredTotal: 0,
      deliveredWithGrant: 0,
      deliveredWithoutGrant: 0,
      hasDeliveredWithoutGrant: false,
    });
  });

  afterEach(() => {
    restaurar?.();
    restaurar = null;
    vi.useRealTimers();
  });

  it("AC2 — un cliente fuera de alcance se quita, la tabla se recarga y se avisa con role=status", async () => {
    restaurar = conQueryString("?empresa=cliente-ajeno");
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([
      campoEmpresa([{ value: "cliente-mio", label: "Mi cliente" }]),
    ]);
    renderSection();

    expect(await screen.findByText(AVISO)).toBeInTheDocument();
    expect(screen.getByTestId("ot-aviso-empresa-quitada")).toHaveAttribute("role", "status");
    // No nombra al cliente ni roba el foco.
    expect(screen.queryByText(/cliente-ajeno/)).not.toBeInTheDocument();
    expect(screen.getByTestId("ot-aviso-empresa-quitada")).not.toHaveFocus();
    await waitFor(() => expect(condicionesDeLaUltimaBusqueda()).toBeUndefined());
  });

  it("AC2 — el aviso se cierra a mano", async () => {
    restaurar = conQueryString("?empresa=cliente-ajeno");
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([campoEmpresa([])]);
    renderSection();
    const user = userEvent.setup();
    await screen.findByText(AVISO);
    await user.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
  });

  it("AC2 — el aviso se cierra solo a los 6 segundos", async () => {
    restaurar = conQueryString("?empresa=cliente-ajeno");
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([campoEmpresa([])]);
    renderSection();
    await screen.findByText(AVISO);
    await waitFor(() => expect(screen.queryByText(AVISO)).not.toBeInTheDocument(), { timeout: 9000 });
  }, 20000);

  it("AC3 — un cliente dentro del alcance se conserva y no hay aviso", async () => {
    restaurar = conQueryString("?empresa=cliente-mio");
    vi.mocked(fetchOtBandejaFilterFields).mockResolvedValue([
      campoEmpresa([{ value: "cliente-mio", label: "Mi cliente" }]),
    ]);
    renderSection();

    await waitFor(() => expect(fetchOtBandejaFilterFields).toHaveBeenCalled());
    await screen.findByText("No hay trámites pendientes de tus clientes.");
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
    expect(condicionesDeLaUltimaBusqueda()).toEqual([
      { fieldId: "empresa", operator: "es_alguno", values: ["cliente-mio"] },
    ]);
  });

  it("AC4 — sin filtros activos y sin trámites: «No hay trámites en tu alcance.»", async () => {
    restaurar = conQueryString("");
    renderSection();
    expect(await screen.findByText("No hay trámites en tu alcance.")).toBeInTheDocument();
  });

  it("AC4 — sin entregados pero con trámites en otros estados NO dice «en tu alcance»", async () => {
    // Hallazgo de la validación en vivo (2026-12-11): la bandeja abre en «Entregado» (por defecto,
    // no cuenta como filtro); con 0 entregados y 1 en Preasignación decía «No hay trámites en tu
    // alcance.», que es falso.
    vi.mocked(searchOtBandejaCounters).mockResolvedValue({
      transitOfficeResolved: true,
      preasignacion: 1,
      asignados: 0,
      porDecidir: 0,
      aprobados: 0,
      rechazados: 0,
      revocados: 1,
      solicitudesRevocatoria: 0,
    });
    restaurar = conQueryString("");
    renderSection();
    expect(await screen.findByText("No hay trámites pendientes de tus clientes.")).toBeInTheDocument();
    expect(screen.queryByText("No hay trámites en tu alcance.")).not.toBeInTheDocument();
  });

  it("AC4 — si la tira de contadores no carga no se afirma que el alcance esté vacío", async () => {
    vi.mocked(searchOtBandejaCounters).mockRejectedValue(new Error("boom"));
    restaurar = conQueryString("");
    renderSection();
    expect(await screen.findByText("No hay trámites pendientes de tus clientes.")).toBeInTheDocument();
    expect(screen.queryByText("No hay trámites en tu alcance.")).not.toBeInTheDocument();
  });

  it("AC5 — con filtros activos el vacío existente se mantiene, sin «en tu alcance»", async () => {
    restaurar = conQueryString("?placa=ABC123");
    renderSection();
    expect(await screen.findByText("No hay trámites pendientes de tus clientes.")).toBeInTheDocument();
    expect(screen.queryByText("No hay trámites en tu alcance.")).not.toBeInTheDocument();
  });

  it("AC7 — si el catálogo no carga no se valida ni se quita nada, y la tabla no se bloquea", async () => {
    restaurar = conQueryString("?empresa=cliente-ajeno");
    vi.mocked(fetchOtBandejaFilterFields).mockRejectedValue(new Error("boom"));
    renderSection();

    await screen.findByText("No hay trámites pendientes de tus clientes.");
    expect(screen.queryByText(AVISO)).not.toBeInTheDocument();
    expect(searchOtClientProcedures).toHaveBeenCalled();
  });

  it("AC5 — el vacío con filtros ofrece «Limpiar filtros» y al pulsarlo quita los filtros", async () => {
    const user = userEvent.setup();
    restaurar = conQueryString("?placa=ABC123");
    renderSection();

    await screen.findByText("No hay trámites pendientes de tus clientes.");
    await user.click(screen.getByRole("button", { name: "Limpiar filtros" }));

    await waitFor(() => expect(condicionesDeLaUltimaBusqueda() ?? []).toEqual([]));
  });

  it("AC4 — el vacío sin filtros no ofrece «Limpiar filtros»", async () => {
    restaurar = conQueryString("");
    renderSection();
    await screen.findByText("No hay trámites en tu alcance.");
    expect(screen.queryByRole("button", { name: "Limpiar filtros" })).not.toBeInTheDocument();
  });

  it("AC2 — mientras el catálogo carga, el chip de Empresa no muestra el identificador crudo", async () => {
    // Hallazgo de la validación en vivo (2026-12-11): durante ~3 s se veía «empresa es 019f975a-…».
    restaurar = conQueryString("?empresa=019f975a-0c16-7f7f-9597-df7aace10bae");
    let liberar: (v: QueryField[]) => void = () => {};
    vi.mocked(fetchOtBandejaFilterFields).mockReturnValue(new Promise((r) => (liberar = r)));
    renderSection();

    await waitFor(() => expect(searchOtClientProcedures).toHaveBeenCalled());
    expect(screen.queryByText(/019f975a/)).not.toBeInTheDocument();

    // Al llegar el catálogo con el cliente en alcance, el chip aparece con su nombre.
    liberar([campoEmpresa([{ value: "019f975a-0c16-7f7f-9597-df7aace10bae", label: "Empresa Demo S.A.S" }])]);
    expect(await screen.findByText(/Empresa Demo S\.A\.S/)).toBeInTheDocument();
    expect(screen.queryByText(/019f975a/)).not.toBeInTheDocument();
  });

  it("AC2 — al llegar el catálogo sin ese cliente, el identificador no se ve ni un instante antes de quitarse", async () => {
    // Re-validación en vivo (2026-12-11): un render entre la llegada del catálogo y el efecto que quita
    // el filtro pintaba «Empresa cliente es 019f975a-…» (~50 ms). Se registra cada mutación del DOM.
    restaurar = conQueryString("?empresa=019f975a-0c16-7f7f-9597-df7aace10bae");
    let liberar: (v: QueryField[]) => void = () => {};
    vi.mocked(fetchOtBandejaFilterFields).mockReturnValue(new Promise((r) => (liberar = r)));
    let visto = false;
    const observador = new MutationObserver(() => {
      if (document.body.textContent?.includes("019f975a")) visto = true;
    });
    observador.observe(document.body, { childList: true, subtree: true, characterData: true });
    renderSection();
    await waitFor(() => expect(searchOtClientProcedures).toHaveBeenCalled());

    liberar([campoEmpresa([{ value: "otro-cliente", label: "Otra Empresa" }])]);
    expect(await screen.findByText(AVISO)).toBeInTheDocument();
    observador.disconnect();
    expect(visto).toBe(false);
  });
});
