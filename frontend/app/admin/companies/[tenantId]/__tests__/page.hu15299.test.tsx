// HU #15299 — la ficha de la compañía con la pestaña Servicio FLIT: acceso, conservar lo escrito y avisar al salir.
// Uso de ejemplo: <AdminCompanyDetailPage /> con la ruta /admin/companies/t1
import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  conValor,
  crearServidorFlit,
  json,
  pendiente,
  ruta,
} from "@/components/admin/companies/flit-service/__tests__/servidor-flit";
import AdminCompanyDetailPage from "../page";

vi.setConfig({ testTimeout: 15_000 });

const nav = vi.hoisted(() => ({ tenantId: "t1", router: { push: vi.fn(), replace: vi.fn() }, search: new URLSearchParams() }));
vi.mock("next/navigation", () => ({
  useRouter: () => nav.router,
  useSearchParams: () => nav.search,
  useParams: () => ({ tenantId: nav.tenantId }),
}));
const permisos = vi.hoisted(() => ({
  valor: { isSuperAdmin: true, isAdminCompany: false, isGroupParent: false, tenantId: null as string | null },
}));
vi.mock("@/hooks/usePermissions", () => ({ usePermissions: () => permisos.valor }));
vi.mock("@/lib/api/platform", () => ({ listTenantProducts: vi.fn().mockResolvedValue([]), setTenantProduct: vi.fn() }));
vi.mock("@/lib/api/admin-companies", async (importOriginal) => ({
  ...(await importOriginal<object>()),
  fetchCompany: vi.fn(async (id: string) => ({ id, razonSocial: `Gestora ${id}`, nit: "900", tenantType: "CONCESION", parentTenantId: null })),
  fetchCompanyChildren: vi.fn(async () => []),
  fetchTenantSettings: vi.fn(async () => null),
}));
vi.mock("@/components/admin/companies/CompanyChildrenSection", () => ({ CompanyChildrenSection: () => null }));
vi.mock("@/components/admin/companies/legal-representatives/RepresentativesAndVaultTab", () => ({
  RepresentativesAndVaultTab: () => <p>Representantes</p>,
}));

let servidor: ReturnType<typeof crearServidorFlit>;
let user: ReturnType<typeof userEvent.setup>;

beforeEach(() => {
  vi.clearAllMocks();
  nav.tenantId = "t1";
  permisos.valor = { isSuperAdmin: true, isAdminCompany: false, isGroupParent: false, tenantId: null };
  servidor = crearServidorFlit();
  user = userEvent.setup({ delay: null, pointerEventsCheck: 0 });
  sessionStorage.clear();
  vi.stubGlobal("fetch", servidor.fetch);
});
afterEach(() => vi.unstubAllGlobals());

const pestana = (name: string) => screen.getByRole("tab", { name });
const campo = () => screen.getByLabelText<HTMLInputElement>("Valor de Matrícula inicial, en pesos");
const aServicio = async () => {
  await user.click(await screen.findByRole("tab", { name: "Servicio FLIT" }));
  await screen.findByLabelText("Valor de Matrícula inicial, en pesos");
};
const escribir = async (valor: string) => {
  await user.clear(campo());
  await user.type(campo(), valor);
};
const llamadasFlit = () => servidor.llamadas.filter((l) => l.ruta.includes("flit-service-tariffs"));

describe("HU #15299 — pestaña Servicio FLIT en la ficha", () => {
  it("A-1: Super Admin la ve después de Integraciones externas y solo entonces se pide su información", async () => {
    render(<AdminCompanyDetailPage />);
    await screen.findByRole("tab", { name: "Servicio FLIT" });
    const nombres = screen.getAllByRole("tab").map((t) => t.textContent);
    expect(nombres.indexOf("Servicio FLIT")).toBe(nombres.indexOf("Integraciones externas") + 1);
    expect(llamadasFlit()).toHaveLength(0);
    await aServicio();
    expect(llamadasFlit()).toHaveLength(1);
  });

  it("A-1: un Administrador de Compañía no la ve y su ficha no llama a la API del servicio", async () => {
    permisos.valor = { isSuperAdmin: false, isAdminCompany: true, isGroupParent: false, tenantId: "t1" };
    render(<AdminCompanyDetailPage />);
    expect(await screen.findByRole("tab", { name: "Representantes legales" })).toBeInTheDocument();
    expect(screen.queryByRole("tab", { name: "Servicio FLIT" })).not.toBeInTheDocument();
    expect(servidor.llamadas).toHaveLength(0);
  });

  it("A-27: Guardar todo no aparece en esta pestaña y sigue en las de configuración", async () => {
    render(<AdminCompanyDetailPage />);
    await aServicio();
    expect(screen.queryByRole("button", { name: "Guardar todo" })).not.toBeInTheDocument();
    await user.click(pestana("Trámites"));
    expect(screen.getByRole("button", { name: "Guardar todo" })).toBeInTheDocument();
  });

  it("V-9: el aviso de compañía sin configuración, que pide Guardar todo, no sale en esta pestaña", async () => {
    render(<AdminCompanyDetailPage />);
    await screen.findByRole("tab", { name: "Servicio FLIT" });
    expect(screen.getByText(/Esta compañía aún no tiene configuración/)).toBeInTheDocument();
    await aServicio();
    expect(screen.queryByText(/Esta compañía aún no tiene configuración/)).not.toBeInTheDocument();
  });

  it("A-14: ir a otra pestaña y volver conserva lo escrito, sin preguntar ni volver a leer", async () => {
    render(<AdminCompanyDetailPage />);
    await aServicio();
    await escribir("222");
    await user.click(pestana("Trámites"));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(campo()).not.toBeVisible();
    await user.click(pestana("Servicio FLIT"));
    expect(campo()).toBeVisible();
    expect(campo()).toHaveValue("222");
    expect(llamadasFlit()).toHaveLength(1);
  });

  it("A-14: un guardado que falla con otra pestaña a la vista se avisa con un toast y se conserva", async () => {
    const espera = pendiente<Response>();
    servidor.fijas.set(`PUT ${ruta()}`, () => espera.promesa);
    render(<AdminCompanyDetailPage />);
    await aServicio();
    await escribir("222");
    await user.click(screen.getByRole("button", { name: "Guardar" }));
    await user.click(pestana("Trámites"));
    await act(async () => espera.resolver(json(500)));
    expect(pestana("Trámites")).toHaveFocus();
    expect(screen.getAllByText("No se pudieron guardar los valores. Inténtalo de nuevo.")).toHaveLength(2);
    await user.click(pestana("Servicio FLIT"));
    expect(campo()).toHaveValue("222");
  });

  it("A-15: Volver al listado y Panel de red preguntan con cambios; sin cambios, no", async () => {
    render(<AdminCompanyDetailPage />);
    await aServicio();
    await user.click(screen.getByRole("button", { name: "Volver al listado" }));
    expect(nav.router.push).toHaveBeenCalledWith("/admin/companies");
    nav.router.push.mockClear();
    await escribir("222");
    await user.click(screen.getByRole("button", { name: "Volver al listado" }));
    expect(screen.getByRole("dialog", { name: "Tienes cambios sin guardar" })).toHaveTextContent("Si sales se pierde 1 cambio.");
    expect(nav.router.push).not.toHaveBeenCalled();
    await user.click(screen.getByRole("button", { name: "Seguir editando" }));
    await user.click(screen.getByRole("link", { name: "Panel de red" }));
    expect(screen.getByRole("dialog", { name: "Tienes cambios sin guardar" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Seguir editando" }));
    expect(campo()).toHaveValue("222");
    await user.click(screen.getByRole("button", { name: "Volver al listado" }));
    await user.click(screen.getByRole("button", { name: "Descartar y salir" }));
    expect(nav.router.push).toHaveBeenCalledWith("/admin/companies");
  });

  it("A-16: al pasar a otra compañía no queda ningún valor de la anterior", async () => {
    servidor.estado.tipos["t2/2026"] = [conValor(777)];
    const { rerender } = render(<AdminCompanyDetailPage />);
    await aServicio();
    await escribir("222");
    nav.tenantId = "t2";
    rerender(<AdminCompanyDetailPage />);
    await waitFor(() => expect(screen.getByRole("tab", { name: "Productos" })).toHaveAttribute("aria-selected", "true"));
    await aServicio();
    expect(campo()).toHaveValue("777");
    await user.click(screen.getByRole("button", { name: "Volver al listado" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
