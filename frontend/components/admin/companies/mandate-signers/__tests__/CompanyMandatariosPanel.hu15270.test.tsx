// HU #15270 (Épica #15144) — mandatario creado por el organismo en la lista de la compañía.
import { describe, expect, it, vi, beforeEach, afterEach } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { hayAccion } from "@/lib/test-acciones";
import { ToastProvider } from "@/components/admin/Toast";
import { ApiError } from "@/lib/api/types";
import { mensajeErrorAccion } from "@/lib/plataforma/mandatario-baja";
import { mensajeConflictoOrganismo } from "@/lib/plataforma/mandatario-organismo";
import type { MandateSigner, OrganismMandateSigner } from "@/lib/api/admin-mandate-signers";
import { TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";

const fetchSigners = vi.fn();
const fetchOffices = vi.fn();

// HU #15266 — sin asignación del Mandatario de FLIT en estas pruebas.
vi.mock("@/lib/api/flit-mandatario-lectura", () => ({
  fetchAsignacionFlitDeCompania: () => Promise.resolve(null),
  fetchCompaniasFlitDelOrganismo: () => Promise.resolve([]),
}));
vi.mock("@/lib/api/admin-mandate-signers", async (original) => ({
  ...(await original<typeof import("@/lib/api/admin-mandate-signers")>()),
  fetchCompanyMandateSigners: (...a: unknown[]) => fetchSigners(...a),
  fetchCompanyTransitOffices: (...a: unknown[]) => fetchOffices(...a),
  fetchCompanyAssociableCompanies: vi
    .fn()
    .mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 0, aplicaSoloASuCompania: true }),
}));

import { CompanyMandatariosPanel } from "../CompanyMandatariosPanel";

const ALBA = { transitOfficeId: "ot-alba", code: "1", name: "Tránsito del Alba" };
const SOL = { transitOfficeId: "ot-sol", code: "2", name: "Tránsito del Sol" };
const ANA: OrganismMandateSigner = {
  id: "org-1",
  transitOfficeId: "ot-alba",
  transitOfficeName: "Tránsito del Alba",
  fullName: "Ana Alba",
  origin: "organismo",
  readOnly: true,
};
const AVISO =
  "Para Tránsito del Alba ya hay un mandatario. Prevalece el del organismo, así que la compañía no puede configurar otro.";

function respuesta(propios: MandateSigner[], delOrganismo: OrganismMandateSigner[]) {
  fetchSigners.mockImplementation(
    async (_t: unknown, _s: unknown, _n: unknown, cb?: (l: OrganismMandateSigner[]) => void) => {
      cb?.(delOrganismo);
      return propios;
    },
  );
}

function renderPanel() {
  return render(
    <ToastProvider>
      <CompanyMandatariosPanel tenantId="t-1" />
    </ToastProvider>,
  );
}
const boton = () => screen.getByRole("button", { name: "Nuevo mandatario" });

beforeEach(() => {
  const b64 = (o: object) => Buffer.from(JSON.stringify(o)).toString("base64url");
  window.localStorage.setItem(
    TOKEN_STORAGE_KEY,
    `${b64({ alg: "none" })}.${b64({
      sub: "u",
      exp: Math.floor(Date.now() / 1000) + 3600,
      role: "AdminCompany",
      roles: [{ id: "r", code: "AdminCompany" }],
    })}.`,
  );
  fetchSigners.mockReset();
  fetchOffices.mockReset();
  fetchOffices.mockResolvedValue([ALBA]);
});
afterEach(() => window.localStorage.clear());

describe("HU #15270 — mandatario del organismo", () => {
  it("AC1: fila con nombre, organismo, origen, sin acciones, y el aviso de prevalencia", async () => {
    const user = userEvent.setup();
    respuesta([], [ANA]);
    renderPanel();
    const fila = (await screen.findByText("Ana Alba")).closest("tr") as HTMLElement;
    expect(within(fila).getByText("Tránsito del Alba")).toBeInTheDocument();
    expect(within(fila).getByText("Creado por el organismo")).toBeInTheDocument();
    expect(within(fila).queryByRole("button")).not.toBeInTheDocument();
    expect(await hayAccion(user, /Editar|Eliminar/, fila, false)).toBe(false);
    expect(screen.getByText(AVISO)).toBeInTheDocument();
  });

  it("AC2: con su único organismo ocupado, «Nuevo mandatario» queda deshabilitado con motivo", async () => {
    respuesta([], [ANA]);
    renderPanel();
    await screen.findByText("Ana Alba");
    expect(boton()).toBeDisabled();
    expect(boton()).toHaveAccessibleDescription(/No puedes crear otro mandatario/);
  });

  it("AC2: con otro organismo libre sigue activo y el ocupado no se puede elegir", async () => {
    const user = userEvent.setup();
    fetchOffices.mockResolvedValue([ALBA, SOL]);
    respuesta([], [ANA]);
    renderPanel();
    await screen.findByText("Ana Alba");
    expect(boton()).toBeEnabled();
    await user.click(boton());
    const dialogo = await screen.findByRole("dialog");
    expect(within(dialogo).getByRole("checkbox", { name: "Tránsito del Sol" })).toBeInTheDocument();
    expect(
      within(dialogo).queryByRole("checkbox", { name: "Tránsito del Alba" }),
    ).not.toBeInTheDocument();
    expect(within(dialogo).getByTestId("mandatario-organismos-ocupados")).toHaveTextContent(
      "Tránsito del Alba",
    );
  });

  it("AC3: sin mandatario del organismo no hay aviso y el alta está disponible", async () => {
    respuesta([], []);
    renderPanel();
    await screen.findByText("Esta compañía no tiene mandatarios registrados.");
    expect(boton()).toBeEnabled();
    expect(screen.queryByText(/Prevalece el del organismo/)).not.toBeInTheDocument();
  });

  it("AC4: cargando no habilita el alta; con error hay reintento y tampoco", async () => {
    const user = userEvent.setup();
    fetchSigners.mockRejectedValueOnce(new Error("x"));
    renderPanel();
    // Mientras carga, el cargador de la aplicación tapa la pantalla.
    expect(screen.getByRole("button", { name: "Nuevo mandatario", hidden: true })).toBeDisabled();
    const reintentar = await screen.findByRole("button", { name: /Reintentar/ });
    expect(boton()).toBeDisabled();
    respuesta([], []);
    await user.click(reintentar);
    await waitFor(() => expect(boton()).toBeEnabled());
  });

  it("409 del organismo: mensaje claro al guardar o reactivar", () => {
    const err = new ApiError(409, "x", {
      code: "mandatario_del_organismo_existente",
      transitOffices: [{ transitOfficeId: "ot-alba", name: "Tránsito del Alba" }],
    });
    expect(mensajeConflictoOrganismo(err)).toBe(AVISO);
    expect(mensajeErrorAccion(err)).toBe(AVISO);
    expect(mensajeConflictoOrganismo(new ApiError(409, "x", { code: "otro" }))).toBeNull();
  });
});
