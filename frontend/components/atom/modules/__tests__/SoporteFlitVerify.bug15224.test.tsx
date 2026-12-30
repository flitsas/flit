/**
 * Bug #15224 — «Soporte: FLIT y Verify»: cuatro estados, filtro, botones del diagnóstico y recarga sin saltos.
 * En el detalle: solo Super Admin, un solo «Descargar PDF» y sin «Refrescar».
 */
import { beforeEach, describe, expect, it, vi } from "vitest";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

const mocks = vi.hoisted(() => ({
  listPersonBiometricValidations: vi.fn(),
  getBiometricAuditByValidation: vi.fn(),
  reconcileBiometricValidation: vi.fn(),
  getPrevalidacionDetail: vi.fn(),
  isSuperAdmin: vi.fn(),
}));

vi.mock("@/lib/api/tramites-client", () => ({ tramitesClient: mocks }));
vi.mock("@/lib/api/client", () => ({ getToken: () => "token" }));
vi.mock("@/lib/auth/jwt", async (original) => ({
  isAdminCompany: () => false,
  ...(await original<typeof import("@/lib/auth/jwt")>()),
  decodeJwtPayload: () => ({}),
  isSuperAdmin: () => mocks.isSuperAdmin(),
}));

import { PersonIdentityDetailDrawer } from "@/components/atom/modules/PersonIdentityDetailDrawer";
import { SoporteFlitVerify } from "@/components/atom/modules/SoporteFlitVerify";
import type {
  BiometricValidation,
  IdentityAuditSoporte,
  SoportePaso,
} from "@/lib/api/types/procedure-runtime";

function paso(o: Partial<SoportePaso> = {}): SoportePaso {
  return {
    desde: "2026-12-22T15:00:00Z",
    hasta: "2026-12-22T15:00:00Z",
    veces: 1,
    quien: "FLIT envió a Verify",
    descripcion: "FLIT creó la validación y envió el enlace.",
    estado: "bien",
    detalleTecnico: "send · ok",
    ...o,
  };
}

const FALLO = paso({
  desde: "2026-12-22T16:00:00Z",
  hasta: "2026-12-22T16:10:00Z",
  veces: 3,
  quien: "FLIT preguntó a Verify",
  descripcion: "FLIT no pudo consultar a Verify.",
  estado: "fallo",
  detalleTecnico: "reconcile · error · HTTP 503",
});

function soporte(
  o: Partial<IdentityAuditSoporte["diagnostico"]> = {},
  pasos = [FALLO, paso()],
): IdentityAuditSoporte {
  return {
    diagnostico: {
      titulo: "No hay respuesta de Verify",
      explicacion: "FLIT intentó consultar y no obtuvo respuesta.",
      responsable: "Verify o la conexión",
      tono: "fallo",
      acciones: ["actualizar_estado"],
      ...o,
    },
    pasos,
  };
}

const respuestaAudit = (s: IdentityAuditSoporte | null) => ({
  validationId: "v-1",
  events: [],
  soporte: s,
});

function validacion(o: Partial<BiometricValidation> = {}): BiometricValidation {
  return {
    id: "v-1",
    partyRole: null,
    name: "Persona de prueba",
    documentType: "CC",
    documentNumber: "1000000001",
    email: "prueba@example.com",
    status: "enviado",
    intentos: 0,
    maxIntentos: 5,
    score: null,
    expiresAt: "2026-12-30T10:00:00Z",
    validatedAt: null,
    expired: false,
    provider: "kyverum",
    captureUrl: null,
    createdAt: "2026-12-20T09:00:00Z",
    ...o,
  };
}

const persona = (v = validacion()) => ({
  documentType: "CC",
  documentNumber: "1000000001",
  name: "Persona de prueba",
  validations: [v],
  page: 1,
  pageSize: 50,
  total: 1,
  allTerminal: true,
});

beforeEach(() => {
  vi.clearAllMocks();
  sessionStorage.clear();
  mocks.getPrevalidacionDetail.mockResolvedValue({});
  mocks.isSuperAdmin.mockReturnValue(true);
  mocks.listPersonBiometricValidations.mockResolvedValue(persona());
  mocks.getBiometricAuditByValidation.mockResolvedValue(respuestaAudit(soporte()));
});

describe("SoporteFlitVerify — estados", () => {
  it("cargando: avisa solo mientras no hay datos; la recarga no vuelve a mostrarlo ni cierra la lista", async () => {
    const user = userEvent.setup();
    const { rerender } = render(<SoporteFlitVerify validationId="v-1" refreshKey={1} />);
    expect(screen.getByText("Cargando la vista de soporte…")).toBeInTheDocument();
    expect(await screen.findByText("No hay respuesta de Verify")).toBeInTheDocument();

    mocks.getBiometricAuditByValidation.mockReturnValue(new Promise(() => {}));
    rerender(<SoporteFlitVerify validationId="v-1" refreshKey={2} />);
    expect(screen.queryByText("Cargando la vista de soporte…")).not.toBeInTheDocument();
    expect(screen.getByText("FLIT no pudo consultar a Verify.")).toBeInTheDocument();
  });

  it("vacío: sin campo soporte y sin pasos", async () => {
    mocks.getBiometricAuditByValidation.mockResolvedValue(respuestaAudit(null));
    const { unmount } = render(<SoporteFlitVerify validationId="v-1" />);
    expect(
      await screen.findByText("Todavía no hay información de soporte para esta validación."),
    ).toBeInTheDocument();
    unmount();
    mocks.getBiometricAuditByValidation.mockResolvedValue(
      respuestaAudit(soporte({ acciones: [] }, [])),
    );
    render(<SoporteFlitVerify validationId="v-1" />);
    expect(await screen.findByText("Sin pasos registrados todavía.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Ver paso a paso" })).not.toBeInTheDocument();
  });

  it("error: alerta con reintento", async () => {
    const user = userEvent.setup();
    mocks.getBiometricAuditByValidation.mockRejectedValueOnce(new Error("Sin conexión"));
    render(<SoporteFlitVerify validationId="v-1" />);
    expect(await screen.findByRole("alert")).toHaveTextContent("Sin conexión");
    await user.click(screen.getByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("No hay respuesta de Verify")).toBeInTheDocument();
  });

  it("lleno: lista abierta, filas, detalle técnico plegado y filtro de problemas; sin PDF ni Refrescar", async () => {
    const user = userEvent.setup();
    render(<SoporteFlitVerify validationId="v-1" />);
    const toggle = await screen.findByRole("button", { name: "Ver paso a paso" });
    expect(toggle).toHaveAttribute("aria-expanded", "true");

    const lista = screen.getByRole("list", { name: /pasos entre flit y verify/i });
    expect(
      within(lista).getByText("11:00 a. m. a 11:10 a. m. · FLIT preguntó a Verify"),
    ).toBeInTheDocument();
    expect(within(lista).getByText("(3 veces)")).toBeInTheDocument();
    expect(within(lista).getByText("Falló")).toBeInTheDocument();
    expect(within(lista).getByText("Bien")).toBeInTheDocument();
    expect(
      within(lista).getByText("reconcile · error · HTTP 503").closest("details"),
    ).not.toHaveAttribute("open");

    await user.click(screen.getByRole("button", { name: "Ver solo problemas" }));
    expect(
      screen.queryByText("FLIT creó la validación y envió el enlace."),
    ).not.toBeInTheDocument();
    expect(screen.getByText("FLIT no pudo consultar a Verify.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /pdf|refrescar/i })).not.toBeInTheDocument();
    expect(
      screen.queryByRole("navigation", { name: "Paginación del paso a paso" }),
    ).not.toBeInTheDocument();
  });

  it("con muchas filas pagina", async () => {
    const pasos = Array.from({ length: 12 }, (_, i) =>
      paso({
        desde: `2026-12-22T15:${String(59 - i).padStart(2, "0")}:00Z`,
        descripcion: `Paso ${i + 1}`,
      }),
    );
    mocks.getBiometricAuditByValidation.mockResolvedValue(respuestaAudit(soporte({}, pasos)));
    render(<SoporteFlitVerify validationId="v-1" />);
    expect(await screen.findByText("Paso 10")).toBeInTheDocument();
    expect(screen.queryByText("Paso 11")).not.toBeInTheDocument();
  });

  it("no repite los botones de acción del Resumen", async () => {
    mocks.getBiometricAuditByValidation.mockResolvedValue(
      respuestaAudit(soporte({ acciones: ["enviar_enlace", "activar_manual"] })),
    );
    render(<SoporteFlitVerify validationId="v-1" />);
    await screen.findByText("No hay respuesta de Verify");
    expect(
      screen.queryByRole("button", { name: /enlace|manual|actualizar/i }),
    ).not.toBeInTheDocument();
  });
});

describe("detalle de la persona: pestañas", () => {
  const montar = (props: Partial<React.ComponentProps<typeof PersonIdentityDetailDrawer>> = {}) =>
    render(
      <PersonIdentityDetailDrawer
        documentType="CC"
        documentNumber="1000000001"
        onClose={() => {}}
        canManage
        {...props}
      />,
    );
  const pestanas = () => screen.getAllByRole("tab").map((t) => t.textContent);

  it("Super Admin: Resumen abierto y Soporte; las flechas cambian de pestaña", async () => {
    const user = userEvent.setup();
    montar();
    await screen.findByRole("tablist");
    expect(pestanas()).toEqual(["Resumen", "Soporte"]);
    const resumen = screen.getByRole("tab", { name: "Resumen" });
    expect(resumen).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tabpanel")).toHaveTextContent("Esperando a la persona");
    resumen.focus();
    await user.keyboard("{ArrowRight}");
    expect(screen.getByRole("tab", { name: "Soporte" })).toHaveFocus();
    await user.keyboard("{End}");
    expect(screen.getByRole("tabpanel")).toHaveTextContent("Soporte: FLIT y Verify");
    expect(screen.getAllByLabelText(/^Estado de la última validación/)).toHaveLength(1);
  });

  it("no Super Admin: el resumen con el tracking, sin pestañas", async () => {
    mocks.isSuperAdmin.mockReturnValue(false);
    montar();
    await screen.findByText("Tracking de la validación");
    expect(screen.queryByRole("tablist")).not.toBeInTheDocument();
    expect(screen.queryByText("Soporte: FLIT y Verify")).not.toBeInTheDocument();
  });

  it("un solo «Descargar PDF», en el Resumen, y sin «Refrescar»", async () => {
    const user = userEvent.setup();
    mocks.getBiometricAuditByValidation.mockResolvedValue({
      ...respuestaAudit(soporte()),
      events: [{ occurredAt: "2026-12-22T15:00:00Z", stage: "send", outcome: "ok" }],
    });
    montar();
    await screen.findByRole("tablist");
    expect(await screen.findAllByRole("button", { name: /descargar pdf/i })).toHaveLength(1);
    expect(screen.queryByRole("button", { name: /refrescar/i })).not.toBeInTheDocument();
  });

  it.each([
    [
      { status: "aprobado" as const, validatedAt: new Date().toISOString() },
      "La identidad está validada",
    ],
    [{ status: "enviado" as const, expired: true }, "El enlace venció o se canceló"],
    [{ status: "rechazado" as const }, "No pasó la validación"],
    [
      { status: "pendiente_revision_manual" as const, provider: "manual" },
      "Falta revisar las fotos",
    ],
  ])("Resumen responde qué pasa (%o)", async (extra, titulo) => {
    mocks.listPersonBiometricValidations.mockResolvedValue(persona(validacion(extra)));
    montar();
    expect(await screen.findByText(titulo)).toBeInTheDocument();
  });

  it("con varias validaciones se puede elegir una anterior", async () => {
    const user = userEvent.setup();
    mocks.listPersonBiometricValidations.mockResolvedValue({
      ...persona(),
      validations: [
        validacion(),
        validacion({ id: "v-0", status: "rechazado", createdAt: "2026-11-01T09:00:00Z" }),
      ],
      total: 2,
    });
    montar();
    await user.selectOptions(await screen.findByRole("combobox", { name: "Validación" }), "v-0");
    expect(screen.getByLabelText("Estado de la validación: Rechazado")).toBeInTheDocument();
    expect(screen.getByText("No pasó la validación")).toBeInTheDocument();
  });
});
