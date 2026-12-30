// HU #15291 AC2 — «Clases de tarifario» cuelga de Plataforma, solo SuperAdmin, sin permiso nuevo.
import { describe, expect, it } from "vitest";
import { buildDock, type NavViewer } from "@flit/shell/nav";
import { tramitesNav, type TramitesNavContext } from "../tramitesNav";

const base: TramitesNavContext = {
  isOtUser: false,
  isOtAdmin: false,
  isAdminCompany: false,
  isGroupParent: false,
  tenantId: null,
  otTransitOfficeId: null,
};
const viewer = (over: Partial<NavViewer> = {}): NavViewer => ({ permissions: [], isSuperAdmin: false, modules: [], ...over });
const keys = (ctx: Partial<TramitesNavContext>, v: Partial<NavViewer>) =>
  buildDock(tramitesNav({ ...base, ...ctx }), viewer(v), "/", "").flatMap((g) =>
    g.items.flatMap((i) => [i.key, ...(i.children?.map((c) => c.key) ?? [])]),
  );

describe("HU15291 — entrada «Clases de tarifario» de Plataforma", () => {
  it("el SuperAdmin la ve después de Tipos de trámites; le siguen Tarifas SOAT, Simulador de cotización y Confirmación RUNT", () => {
    const plataforma = buildDock(tramitesNav(base), viewer({ isSuperAdmin: true }), "/", "")
      .find((g) => g.id === "administradores")
      ?.items.find((i) => i.key === "admin-plataforma");
    const hijos = plataforma?.children ?? [];
    const entrada = hijos.find((c) => c.key === "admin-clases-tarifario");
    expect(entrada?.label).toBe("Clases de tarifario");
    expect(entrada?.href).toBe("/admin/plataforma/clases-tarifario");
    const iTipos = hijos.findIndex((c) => c.key === "admin-tipos-tramite");
    const iClases = hijos.findIndex((c) => c.key === "admin-clases-tarifario");
    const iSoat = hijos.findIndex((c) => c.key === "admin-tarifas-soat");
    const iSimulador = hijos.findIndex((c) => c.key === "admin-simulador-cotizacion");
    const iRunt = hijos.findIndex((c) => c.key === "admin-confirmacion-runt");
    expect(iClases).toBe(iTipos + 1);
    expect(iSoat).toBe(iClases + 1);
    expect(iSimulador).toBe(iSoat + 1);
    expect(iRunt).toBe(iSimulador + 1);
  });

  it("se declara solo para SuperAdmin y no pide ningún permiso", () => {
    const entrada = tramitesNav(base)
      .items.flatMap((i) => [i, ...(i.children ?? [])])
      .find((i) => i.key === "admin-clases-tarifario");
    expect(entrada?.superAdminOnly).toBe(true);
    expect(entrada?.permission).toBeUndefined();
  });

  it("quien solo consulta trámites no ve la entrada, aunque tenga permisos de consulta", () => {
    expect(keys({}, { modules: ["tramites", "usuarios"], permissions: ["tramites.read"] })).not.toContain(
      "admin-clases-tarifario",
    );
    expect(
      keys({ isAdminCompany: true }, { roles: ["AdminCompany"], permissions: ["tramites.read"] }),
    ).not.toContain("admin-clases-tarifario");
    expect(
      keys({ isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" }, { roles: ["ot_admin"], modules: ["tramites"] }),
    ).not.toContain("admin-clases-tarifario");
  });
});

describe("HU15300 — entrada «Tarifas SOAT» de Plataforma", () => {
  it("lleva a la pantalla, solo para SuperAdmin y sin permiso nuevo", () => {
    const entrada = tramitesNav(base)
      .items.flatMap((i) => [i, ...(i.children ?? [])])
      .find((i) => i.key === "admin-tarifas-soat");
    expect(entrada?.label).toBe("Tarifas SOAT");
    expect(entrada?.href).toBe("/admin/plataforma/tarifas-soat");
    expect(entrada?.superAdminOnly).toBe(true);
    expect(entrada?.permission).toBeUndefined();
  });

  it("otro rol no la ve", () => {
    expect(keys({}, { modules: ["tramites"], permissions: ["tramites.read"] })).not.toContain("admin-tarifas-soat");
    expect(keys({ isAdminCompany: true }, { roles: ["AdminCompany"] })).not.toContain("admin-tarifas-soat");
  });
});

describe("HU15311 — entrada «Simulador de cotización» de Plataforma", () => {
  it("lleva a la pantalla, solo para SuperAdmin y sin permiso nuevo", () => {
    const entrada = tramitesNav(base)
      .items.flatMap((i) => [i, ...(i.children ?? [])])
      .find((i) => i.key === "admin-simulador-cotizacion");
    expect(entrada?.label).toBe("Simulador de cotización");
    expect(entrada?.href).toBe("/admin/plataforma/simulador-cotizacion");
    expect(entrada?.superAdminOnly).toBe(true);
    expect(entrada?.permission).toBeUndefined();
  });

  it("otro rol no la ve y el SuperAdmin sí", () => {
    const clave = "admin-simulador-cotizacion";
    expect(keys({}, { isSuperAdmin: true })).toContain(clave);
    expect(keys({}, { modules: ["tramites"], permissions: ["tramites.read"] })).not.toContain(clave);
    expect(keys({ isAdminCompany: true }, { roles: ["AdminCompany"] })).not.toContain(clave);
  });
});
