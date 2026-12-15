import { describe, expect, it } from "vitest";
import { buildDock, type NavViewer } from "@flit/shell/nav";
import {
  DOCK_GROUP_ICON,
  DOCK_GROUP_LABEL,
  DOCK_GROUP_ORDER,
  DOCK_GROUP_SIDE,
  DOCK_ITEM_GROUP,
} from "../dockGroups";
import { tramitesNav, type TramitesNavContext } from "../tramitesNav";
import { OT_ADM_DOCK } from "@/components/admin/transit-offices/ot-nav";

// B-13 (HU #12989) — el catálogo de Trámites pasado por el mismo `buildDock` que usa la barra de la suite. Antes estas
// pruebas armaban entradas a mano con `buildDockGroups`; ahora prueban el catálogo real.

const base: TramitesNavContext = {
  isOtUser: false,
  isOtAdmin: false,
  isAdminCompany: false,
  isGroupParent: false,
  tenantId: null,
  otTransitOfficeId: null,
};
const viewer = (over: Partial<NavViewer> = {}): NavViewer => ({ permissions: [], isSuperAdmin: false, modules: [], ...over });
const dock = (ctx: Partial<TramitesNavContext>, v: Partial<NavViewer>, pathname = "/", search = "") =>
  buildDock(tramitesNav({ ...base, ...ctx }), viewer(v), pathname, search);

describe("catálogo de Trámites", () => {
  it("expone Trámites e Identidad como píldoras de una entrada (sin submenú Operación)", () => {
    const groups = dock({}, { modules: ["tramites", "validaciones", "reportes"] });
    expect(groups.map((g) => g.label)).toEqual(["Trámites", "Identidad", "Reportes"]);
    expect(groups[0].items.map((i) => i.label)).toEqual(["Trámites"]);
    expect(groups[1].items.map((i) => i.label)).toEqual(["Identidad"]);
  });

  it("no hay entrada de dashboard: el botón central es el inicio", () => {
    const keys = dock({}, { modules: ["dashboard", "tramites"] }).flatMap((g) => g.items.map((i) => i.key));
    expect(keys).toEqual(["tramites"]);
  });

  // HU #12850, #12856 — Admin OT: Administración agrupa Documentos, Mandatos y Validar impronta; sin Reglas,
  // Requisitos, Configuración ni Preasignación.
  it("Admin OT: pestañas del organismo repartidas en Trámites, Reportes, Usuarios y Administración", () => {
    const groups = dock(
      { isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" },
      { roles: ["ot_admin"], modules: ["tramites", "reportes", "usuarios"] },
    );
    // La Caja ya no es un grupo suelto del menú: vive en Portal Persona Natural → Caja.
    expect(groups.map((g) => g.label)).toEqual(["Trámites", "Reportes", "Usuarios", "Administración"]);
    expect(groups.find((g) => g.id === "administracion")?.items.map((i) => i.label)).toEqual([
      "Documentos",
      "Mandatos",
      "Validar impronta",
      "Webhooks",
      // Épica #14297 / HU #14377 — solo el ot_admin, por rol.
      "Portal Persona Natural",
    ]);
    // Los módulos homónimos de la SPA se omiten: el único Trámites es el del organismo.
    expect(groups[0].items.map((i) => i.href)).toEqual(["/admin/transit-offices/ot-1/client-procedures"]);
  });

  it("HU14377 — Portal Persona Natural solo lo ve el ot_admin, no otro rol del organismo, y apunta a su organismo", () => {
    const admin = dock({ isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" }, { roles: ["ot_admin"], modules: ["tramites", "reportes", "usuarios"] });
    const entrada = admin.flatMap((g) => g.items).find((i) => i.key === OT_ADM_DOCK.portalPersonaNatural);
    expect(entrada?.children?.map((c) => c.label)).toEqual(["Reportes", "Cobro", "Caja", "Diseño"]);
    expect(DOCK_ITEM_GROUP[OT_ADM_DOCK.portalPersonaNatural]).toBe("administracion");

    const gestor = dock({ isOtUser: true, isOtAdmin: false, otTransitOfficeId: "ot-1" }, { roles: ["gestor_ot"], modules: ["tramites"] });
    expect(gestor.flatMap((g) => g.items).map((i) => i.key)).not.toContain(OT_ADM_DOCK.portalPersonaNatural);
  });

  // Feature #14453 — la Caja no es ítem del menú: la persona de caja entra por Portal Persona Natural (pestaña Caja).
  describe("Caja dentro de Portal Persona Natural", () => {
    const ot = { isOtUser: true, otTransitOfficeId: "ot-1" };
    const llaves = (groups: ReturnType<typeof dock>) => groups.flatMap((g) => g.items.map((i) => i.key));

    it("no existe el grupo ni el ítem «Caja» en el dock", () => {
      expect(DOCK_GROUP_ORDER).not.toContain("caja");
      expect(DOCK_ITEM_GROUP).not.toHaveProperty("caja");
      expect(DOCK_GROUP_SIDE).not.toHaveProperty("caja");
      expect(DOCK_GROUP_LABEL).not.toHaveProperty("caja");
      expect(DOCK_GROUP_ICON).not.toHaveProperty("caja");
      const admin = dock({ ...ot, isOtAdmin: true }, { roles: ["ot_admin"], modules: ["tramites"] });
      expect(llaves(admin)).not.toContain("caja");
    });

    const portal = (groups: ReturnType<typeof dock>) =>
      groups.flatMap((g) => g.items).find((i) => i.key === OT_ADM_DOCK.portalPersonaNatural);

    it("la persona de caja (solo ot_caja) ve SOLO Administración → Portal Persona Natural ▸ Caja, con acceso directo a su pestaña", () => {
      const groups = dock({ ...ot, isSoloCaja: true }, { roles: ["ot_caja"], modules: [] });
      expect(groups.map((g) => g.label)).toEqual(["Administración"]);
      expect(groups.flatMap((g) => g.items.map((i) => i.label))).toEqual(["Portal Persona Natural"]);
      expect(portal(groups)?.desplegable).toBe(true);
      expect(portal(groups)?.children?.map((c) => c.label)).toEqual(["Caja"]);
      expect(portal(groups)?.children?.[0].href).toBe("/admin/transit-offices/ot-1/portal-persona-natural?tab=caja");
    });

    it("el Admin OT ve el submenú con Reportes, Cobro, Caja y Diseño, cada uno con su sección en la ruta", () => {
      const admin = dock({ ...ot, isOtAdmin: true }, { roles: ["ot_admin"], modules: ["tramites"] });
      expect(portal(admin)?.desplegable).toBe(true);
      expect(portal(admin)?.children?.map((c) => [c.label, c.href])).toEqual([
        ["Reportes", "/admin/transit-offices/ot-1/portal-persona-natural?tab=reportes"],
        ["Cobro", "/admin/transit-offices/ot-1/portal-persona-natural?tab=cobro"],
        ["Caja", "/admin/transit-offices/ot-1/portal-persona-natural?tab=caja"],
        ["Diseño", "/admin/transit-offices/ot-1/portal-persona-natural?tab=diseno"],
      ]);
    });

    it("estando en una sección (?tab=), esa opción queda activa y su grupo también; sub= no estorba", () => {
      const ruta = "/admin/transit-offices/ot-1/portal-persona-natural";
      const admin = dock({ ...ot, isOtAdmin: true }, { roles: ["ot_admin"], modules: ["tramites"] }, ruta, "tab=cobro");
      expect(portal(admin)?.children?.filter((c) => c.active).map((c) => c.label)).toEqual(["Cobro"]);
      const cajero = dock({ ...ot, isSoloCaja: true }, { roles: ["ot_caja"], modules: [] }, ruta, "tab=caja&sub=cobrar");
      expect(portal(cajero)?.children?.filter((c) => c.active).map((c) => c.label)).toEqual(["Caja"]);
      expect(cajero[0].active).toBe(true);
    });

    it("otro rol del organismo no ve el submenú", () => {
      expect(llaves(dock(ot, { roles: ["gestor_ot"], modules: ["tramites"] }))).not.toContain(OT_ADM_DOCK.portalPersonaNatural);
    });
  });

  it("usuario OT sin organismo resuelto todavía: sus pestañas esperan (no hay a dónde llevarlas)", () => {
    const keys = dock({ isOtUser: true, isOtAdmin: true }, { modules: ["tramites"] }).flatMap((g) => g.items.map((i) => i.key));
    expect(keys).not.toContain(OT_ADM_DOCK.tramites);
    expect(keys).not.toContain("tramites");
  });

  it("HU12856 AC1 — DOCK_ITEM_GROUP no conserva las claves de Reglas/Requisitos/Configuración", () => {
    expect(Object.keys(DOCK_ITEM_GROUP)).not.toContain(OT_ADM_DOCK.rules);
    expect(Object.keys(DOCK_ITEM_GROUP)).not.toContain(OT_ADM_DOCK.requirements);
    expect(Object.keys(DOCK_ITEM_GROUP)).not.toContain(OT_ADM_DOCK.configuracion);
  });

  it("toda entrada del catálogo tiene grupo: ninguna se descarta en silencio", () => {
    const everything = tramitesNav({ ...base, isOtUser: true, isOtAdmin: true, isAdminCompany: true, isGroupParent: true, tenantId: "t", otTransitOfficeId: "o" });
    for (const item of everything.items) expect(DOCK_ITEM_GROUP[item.key], item.key).toBe(item.section);
  });

  // HU12850 AC3 — `preasignacion` no aparece en ninguno de los mapas.
  it("HU12850 AC3 — ningún mapa del dock conserva la clave 'preasignacion'", () => {
    expect(DOCK_GROUP_ORDER).not.toContain("preasignacion");
    expect(Object.keys(DOCK_GROUP_SIDE)).not.toContain("preasignacion");
    expect(Object.keys(DOCK_GROUP_LABEL)).not.toContain("preasignacion");
    expect(Object.keys(DOCK_GROUP_ICON)).not.toContain("preasignacion");
    expect(Object.values(DOCK_ITEM_GROUP)).not.toContain("preasignacion");
    expect(Object.keys(OT_ADM_DOCK)).not.toContain("preasignacion");
  });

  it("SuperAdmin: Administradores en cuatro secciones con nombre (HU #14479), con las mismas entradas", () => {
    const groups = dock({}, { isSuperAdmin: true });
    const admin = groups.find((g) => g.id === "administradores")!;
    expect(admin.items.map((i) => i.label)).toEqual([
      "Compañías y tránsito",
      "Documentos",
      "Plataforma",
      "Seguridad y operación",
    ]);
    const hijos = (key: string) => admin.items.find((i) => i.key === key)?.children?.map((c) => c.label);
    expect(hijos("admin-transit")).toEqual(["Compañías", "Organismos", "Causales de rechazo"]);
    expect(hijos("admin-documentos")).toEqual(["Documental", "Improntas", "Generación documental", "Quipux"]);
    expect(hijos("admin-seguridad")).toEqual(["RBAC Admin", "Auditoría", "Procesos periódicos"]);
    const plataforma = admin.items.find((i) => i.key === "admin-plataforma");
    expect(plataforma?.children?.map((c) => c.label)).toEqual([
      "Tipos de trámites",
      "Confirmación RUNT",
      "Contingencia RUNT",
      "Carga masiva (OCR)",
      "Mandatos",
      "FUR",
      "Notificaciones",
      "Configuración de mensajes",
      "Configuración de IA",
      "Asistente DR. FLIT",
      "Mensajes muertos",
      "Descarga masiva",
      "Sesión",
      "Overrides persona RUNT",
      "Rondas de identidad",
      "Banners",
      "Persona Natural",
    ]);
  });

  // HU #13511 AC3 — Configuración de IA solo SuperAdmin (menú oculto para el resto).
  it("HU13511 AC3 — «Configuración de IA» solo con SuperAdmin: apunta a su pantalla y no aparece sin el rol", () => {
    const keys = (v: Partial<NavViewer>, ctx: Partial<TramitesNavContext> = {}) =>
      dock(ctx, v).flatMap((g) => g.items.flatMap((i) => [i.key, ...(i.children?.map((c) => c.key) ?? [])]));
    const plataforma = dock({}, { isSuperAdmin: true })
      .find((g) => g.id === "administradores")
      ?.items.find((i) => i.key === "admin-plataforma");
    expect(plataforma?.children?.find((c) => c.key === "admin-configuracion-ia")?.href).toBe(
      "/admin/plataforma/configuracion-ia",
    );
    expect(keys({ roles: ["AdminCompany"], permissions: ["banners.manage"] }, { isAdminCompany: true })).not.toContain(
      "admin-configuracion-ia",
    );
    expect(keys({ roles: ["ot_admin"], modules: ["tramites"] }, { isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" })).not.toContain(
      "admin-configuracion-ia",
    );
  });

  // HU #13420 AC5 — la entrada de los parámetros del motor de descarga masiva es solo del SuperAdmin.
  it("HU13420 AC5 — «Descarga masiva» solo con SuperAdmin: apunta a su pantalla y no aparece sin el rol", () => {
    const keys = (v: Partial<NavViewer>, ctx: Partial<TramitesNavContext> = {}) =>
      dock(ctx, v).flatMap((g) => g.items.flatMap((i) => [i.key, ...(i.children?.map((c) => c.key) ?? [])]));
    const plataforma = dock({}, { isSuperAdmin: true })
      .find((g) => g.id === "administradores")
      ?.items.find((i) => i.key === "admin-plataforma");
    expect(plataforma?.children?.find((c) => c.key === "admin-descarga-masiva")?.href).toBe(
      "/admin/plataforma/descarga-masiva",
    );
    expect(keys({ roles: ["AdminCompany"], permissions: ["banners.manage", "consolidados.lote.crear"] }, { isAdminCompany: true })).not.toContain(
      "admin-descarga-masiva",
    );
    expect(keys({ roles: ["ot_admin"], modules: ["tramites"] }, { isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" })).not.toContain(
      "admin-descarga-masiva",
    );
  });

  it("HU #13439 — Banners es solo SuperAdmin: un AdminCompany con banners.manage no ve Banners", () => {
    const groups = dock({ isAdminCompany: true }, { roles: ["AdminCompany"], permissions: ["banners.manage"] });
    const plataforma = groups.find((g) => g.id === "administradores")?.items.find((i) => i.key === "admin-plataforma");
    expect(plataforma?.children?.map((c) => c.label) ?? []).not.toContain("Banners");
  });

  it("HU #12723 — cada agrupador declara lado izquierdo o derecho del inicio", () => {
    expect(DOCK_GROUP_SIDE).toEqual({
      tramites: "left",
      identidad: "left",
      reportes: "left",
      usuarios: "right",
      administracion: "right",
      administradores: "right",
      integraciones: "right",
    });
    expect(dock({}, { modules: ["tramites", "usuarios"] }).map((g) => g.side)).toEqual(["left", "right"]);
  });

  it("HU #12723 — Ayuda no está en el dock", () => {
    expect(DOCK_GROUP_ORDER).not.toContain("ayuda");
    const keys = dock({}, { isSuperAdmin: true }).flatMap((g) => g.items.map((i) => i.key));
    expect(keys).not.toContain("ayuda");
  });

  it("Integraciones agrupa Log QX e ICT; el Admin Company ve Trazabilidad ICT y Reportes ICT bajo ICT", () => {
    const groups = dock({}, { permissions: ["logqx.read", "ict.trazabilidad.read", "ict.reportes.read"] });
    expect(groups.map((g) => g.label)).toEqual(["Integraciones"]);
    expect(groups[0].items.map((i) => i.label)).toEqual(["Log QX", "ICT"]);
    expect(groups[0].items[1].children?.map((c) => c.label)).toEqual(["Trazabilidad ICT", "Reportes ICT"]);
  });

  it("la entrada activa sale de la URL: /?m=ict-trazabilidad marca Trazabilidad ICT y su grupo", () => {
    const [integraciones] = dock({}, { permissions: ["ict.trazabilidad.read"] }, "/", "m=ict-trazabilidad");
    expect(integraciones.active).toBe(true);
    expect(integraciones.items[0].children?.find((c) => c.active)?.key).toBe("ict-trazabilidad");
  });
});

// Uso de ejemplo: dock({}, { permissions: ["ict.reportes.read"] }) → Integraciones > ICT > [Reportes ICT].
describe("Bug #13445 — permisos del contenedor ICT", () => {
  const ictChildren = (v: Partial<NavViewer>) =>
    dock({}, v)
      .flatMap((g) => g.items)
      .find((i) => i.key === "ict")
      ?.children?.map((c) => c.key);

  it("Admin Company con ict.trazabilidad.read + ict.reportes.read ve ICT con Trazabilidad y Reportes, sin Log", () => {
    expect(ictChildren({ permissions: ["ict.trazabilidad.read", "ict.reportes.read"] })).toEqual([
      "ict-trazabilidad",
      "ict-reportes",
    ]);
  });

  it("con un solo slug el contenedor aparece con ese único hijo", () => {
    expect(ictChildren({ permissions: ["ict.reportes.read"] })).toEqual(["ict-reportes"]);
  });

  it("solo ict.logs.read (no SuperAdmin) no ve Log ICT ni el contenedor", () => {
    expect(ictChildren({ permissions: ["ict.logs.read"] })).toBeUndefined();
  });

  it("SuperAdmin ve los tres: Log, Trazabilidad y Reportes", () => {
    expect(ictChildren({ isSuperAdmin: true })).toEqual(["ict-logs", "ict-trazabilidad", "ict-reportes"]);
  });

  it("sin slugs no hay contenedor ICT", () => {
    expect(ictChildren({})).toBeUndefined();
  });
});

describe("Rondas de identidad (configuración global)", () => {
  it("solo SuperAdmin ve «Rondas de identidad» y apunta a su pantalla; AdminCompany y OT no la ven", () => {
    const keys = (v: Partial<NavViewer>, ctx: Partial<TramitesNavContext> = {}) =>
      dock(ctx, v).flatMap((g) => g.items.flatMap((i) => [i.key, ...(i.children?.map((c) => c.key) ?? [])]));
    const plataforma = dock({}, { isSuperAdmin: true })
      .find((g) => g.id === "administradores")
      ?.items.find((i) => i.key === "admin-plataforma");
    expect(plataforma?.children?.find((c) => c.key === "admin-rondas-identidad")?.href).toBe(
      "/admin/plataforma/rondas-identidad",
    );
    expect(keys({ roles: ["AdminCompany"], permissions: ["banners.manage"] }, { isAdminCompany: true })).not.toContain(
      "admin-rondas-identidad",
    );
    expect(
      keys({ roles: ["ot_admin"], modules: ["tramites"] }, { isOtUser: true, isOtAdmin: true, otTransitOfficeId: "ot-1" }),
    ).not.toContain("admin-rondas-identidad");
  });
});
