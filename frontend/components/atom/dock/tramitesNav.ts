// Catálogo de navegación de Trámites para @flit/shell (B-13, HU #12989; guía del dock, Contrato A). Dice QUÉ existe y
// QUIÉN lo ve; el dock de la suite lo filtra y lo dibuja. Las reglas son las del Shell anterior, entrada por entrada:
// - módulos de la SPA (`/?m=…`): por módulo RBAC accesible (`/api/v1/security/modules`);
// - administración de plataforma (incluye Banners, HU #13439): solo SuperAdmin;
// - Confirmación RUNT, LOG QX, Trazabilidad ICT y Reportes ICT: por permiso del token (el SuperAdmin pasa
//   siempre); Log ICT es solo del SuperAdmin (Bug #13445);
// - las entradas que dependen del tipo de empresa (organismo de tránsito, cabeza de grupo, AdminCompany) solo se
//   declaran para quien corresponde, porque el SuperAdmin las vería todas.
import { iconoComo } from "@flit/ui/iconoComo";
import type { NavCatalog, NavIcon, NavItem } from "@flit/shell/nav";
import { OT_ADM_DOCK, otHubListPath, otHubModulePath } from "@/components/admin/transit-offices/ot-nav";
import { CONFIRMACION_RUNT_BASE_PATH } from "@/components/admin/plataforma/confirmacion-runt/confirmacion-runt-nav";
import { GENERACION_DOCUMENTAL_BASE_PATH } from "@/components/admin/generacion-documental/generacion-documental-nav";
import { OT_ADMIN_SPA_OMIT } from "@/lib/nav/modules";
import { navGatingFor, otHubNavGating, type OtHubDelegableTab } from "@/lib/nav/module-access";
import { COPY } from "@/lib/copy/copy-catalog";
import { OT_ADMIN_ROLE, OT_CAJA_ROLE } from "@/lib/auth/jwt";
import {
  DOCK_GROUP_ICON,
  DOCK_GROUP_LABEL,
  DOCK_GROUP_ORDER,
  DOCK_GROUP_SIDE,
  DOCK_ITEM_DESCRIPCION,
  DOCK_ITEM_GROUP,
  SPA_DOCK_ITEM_LABEL,
  dockIlustracion,
} from "./dockGroups";

/** Lo que el token no dice por sí solo y cambia qué entradas existen. */
export interface TramitesNavContext {
  /** Cualquier rol de un organismo de tránsito: opera la superficie del organismo. */
  isOtUser: boolean;
  /** `ot_admin`: ve todas las pestañas del organismo; los demás roles OT, solo las de sus permisos OT (HU #13655). */
  isOtAdmin: boolean;
  isAdminCompany: boolean;
  isGroupParent: boolean;
  tenantId: string | null;
  /** Organismo del usuario OT. Sin él, las entradas del organismo no se declaran (aún no hay a dónde llevarlas). */
  otTransitOfficeId: string | null;
  /** Su único rol es `ot_caja`: el dock le muestra solo «Portal Persona Natural» (pestaña Caja). */
  isSoloCaja?: boolean;
}

type Entry = Omit<NavItem, "section" | "children"> & { children?: Entry[] };

/**
 * Los hijos van en la sección del padre; solo el padre necesita grupo en DOCK_ITEM_GROUP. Cada entrada lleva además su
 * ilustración y su descripción corta (HU #14479), solo presentación: ni la ruta ni quién la ve cambian.
 */
function withSection(entry: Entry, section: string): NavItem {
  const descripcion = DOCK_ITEM_DESCRIPCION[entry.key];
  return {
    ...entry,
    section,
    ilustracion: entry.ilustracion ?? dockIlustracion(entry.key),
    ...(descripcion ? { descripcion } : {}),
    children: entry.children?.map((c) => withSection(c, section)),
  };
}

function inSection(entry: Entry): NavItem {
  const section = DOCK_ITEM_GROUP[entry.key];
  if (!section) throw new Error(`La entrada «${entry.key}» del dock no tiene grupo en DOCK_ITEM_GROUP.`);
  return withSection(entry, section);
}

const spa = (id: keyof typeof SPA_DOCK_ITEM_LABEL, icon: NavIcon, href = `/?m=${id}`): Entry => ({
  key: id,
  label: SPA_DOCK_ITEM_LABEL[id],
  href,
  icon,
  // Quién lo ve sale de la tabla de acceso (ADR-0074), no de una regla propia del dock.
  ...navGatingFor(id),
});

export function tramitesNav(ctx: TramitesNavContext): NavCatalog {
  const entries: Entry[] = [];

  // Dashboard no va en el dock: el botón central (Inicio) abre el mismo módulo. Trámites vive en su ruta.
  // Usuario OT: las pestañas de su organismo reemplazan a los módulos homónimos (invariante dock ≡ URL).
  const spaEntries = [
    spa("tramites", iconoComo("archivo"), "/tramites"),
    spa("reportes", iconoComo("reportes")),
    spa("validaciones", iconoComo("escudo")),
    // HU #12194 — el id coincide con el `code` del módulo RBAC `historial-placa`.
    spa("historial-placa", iconoComo("reloj")),
    spa("usuarios", iconoComo("usuarios")),
  ];
  entries.push(...spaEntries.filter((e) => !(ctx.isOtUser && OT_ADMIN_SPA_OMIT.has(e.key))));

  const superAdmin = (key: string, label: string, href: string, icon: NavIcon): Entry => ({ key, label, href, icon, superAdminOnly: true });
  entries.push(
    // HU #14479 (UI kit «Diseño Inteligente»): Administradores se ordena en cuatro secciones con nombre en vez de una
    // lista plana. Cada entrada conserva su ruta y su regla de visibilidad; una sección sin entradas visibles para el
    // rol no aparece (buildDock descarta contenedores vacíos).
    {
      // El catálogo de causales alimenta el modal de rechazo del organismo.
      key: "admin-transit",
      label: "Compañías y tránsito",
      href: "",
      icon: iconoComo("banco"),
      superAdminOnly: true,
      children: [
        superAdmin("admin-companies", "Compañías", "/admin/companies", iconoComo("empresas")),
        superAdmin("admin-transit-offices", "Organismos", otHubListPath(), iconoComo("banco")),
        superAdmin("admin-rejection-reasons", "Causales de rechazo", "/admin/causales-rechazo", iconoComo("portapapeles")),
      ],
    },
    {
      key: "admin-documentos",
      label: "Documentos",
      href: "",
      icon: iconoComo("documento"),
      children: [
        superAdmin("admin-documents", "Documental", "/admin/documents", iconoComo("documento")),
        superAdmin("admin-improntas", "Improntas", "/admin/improntas", iconoComo("impronta")),
        // Generación documental (Feature #12201, R12): por módulo accesible, no por rol.
        {
          key: "admin-generacion-documental",
          label: "Generación documental",
          href: GENERACION_DOCUMENTAL_BASE_PATH,
          icon: iconoComo("documento"),
          ...navGatingFor("admin-generacion-documental"),
        },
        superAdmin("admin-quipux", "Quipux", "/admin/quipux", iconoComo("radicacion")),
      ],
    },
    {
      // Plataforma es contenedor: lo núcleo es del SuperAdmin; Confirmación RUNT (HU #12313, justo después de Tipos de
      // trámites) va por permiso, así que un rol con solo ese permiso ve Plataforma con esa entrada. Banners es solo SuperAdmin.
      key: "admin-plataforma",
      label: "Plataforma",
      href: "",
      icon: iconoComo("ajustes"),
      children: [
        superAdmin("admin-tipos-tramite", "Tipos de trámites", "/admin/plataforma/tipos-tramite", iconoComo("tipos-tramite")),
        // HU #15291 (Épica #15203) — catálogo canónico y mapeos del tarifario de compañía. Solo SuperAdmin; sin permiso nuevo.
        superAdmin("admin-clases-tarifario", "Clases de tarifario", "/admin/plataforma/clases-tarifario", iconoComo("tipos-tramite")),
        // HU #15300 (Épica #15203) — prima de renovación del SOAT y sus tramos. Solo SuperAdmin; sin permiso nuevo.
        superAdmin("admin-tarifas-soat", "Tarifas SOAT", "/admin/plataforma/tarifas-soat", iconoComo("pesos")),
        // HU #15311 (Épica #15203) — costo de un trámite sin crearlo. Solo SuperAdmin; sin permiso nuevo.
        superAdmin("admin-simulador-cotizacion", "Simulador de cotización", "/admin/plataforma/simulador-cotizacion", iconoComo("pesos")),
        {
          key: "admin-confirmacion-runt",
          label: "Confirmación RUNT",
          href: CONFIRMACION_RUNT_BASE_PATH,
          icon: iconoComo("check"),
          ...navGatingFor("admin-confirmacion-runt"),
        },
        // Épica #14644 (HU #14649) — por permiso (`runt_contingency.manage`); hijo de Plataforma, hereda su grupo del dock.
        {
          key: "admin-contingencia-runt",
          label: "Contingencia RUNT",
          href: "/admin/plataforma/contingencia-runt",
          icon: iconoComo("alerta"),
          ...navGatingFor("admin-contingencia-runt"),
        },
        // Épica #14676 (HU #15010) — por permiso (`carga_documentos_ocr.manage`); hijo de Plataforma.
        {
          key: "admin-carga-documentos-ocr",
          label: "Carga masiva (OCR)",
          href: "/admin/plataforma/carga-documentos-ocr",
          icon: iconoComo("documento"),
          ...navGatingFor("admin-carga-documentos-ocr"),
        },
        superAdmin("admin-mandatos", "Mandatos", "/admin/plataforma/mandatos", iconoComo("firma")),
        superAdmin("admin-fur", "FUR", "/admin/plataforma/fur", iconoComo("documento")),
        superAdmin("admin-notificaciones", "Notificaciones", "/admin/plataforma/notificaciones", iconoComo("campana")),
        // Épica #14775 (HU 1.3) — configuración general del muro de mensajes por trámite (solo SuperAdmin).
        superAdmin("admin-configuracion-mensajes", "Configuración de mensajes", "/admin/plataforma/configuracion-mensajes", iconoComo("correo")),
        // Feature #13508 / HU #13511 — multi-proveedor OCR y DR. FLIT (solo SuperAdmin).
        superAdmin("admin-configuracion-ia", "Configuración de IA", "/admin/plataforma/configuracion-ia", iconoComo("asistente")),
        // HU #14772 (Feature #14769) — visibilidad UI del asistente (solo SuperAdmin).
        superAdmin("admin-dr-flit", "Asistente DR. FLIT", "/admin/plataforma/dr-flit", iconoComo("asistente")),
        // Epic #13316 (HU #13358): correos y webhooks que agotaron sus reintentos.
        superAdmin("admin-mensajes-muertos", "Mensajes muertos", "/admin/plataforma/mensajes-muertos", iconoComo("correo")),
        // HU #13420 — parámetros del motor de descarga masiva de consolidados (solo SuperAdmin).
        superAdmin("admin-descarga-masiva", "Descarga masiva", "/admin/plataforma/descarga-masiva", iconoComo("archivo")),
        // HU #14835 (Épica #14492) — minutos de inactividad y de aviso de la sesión (solo SuperAdmin).
        superAdmin("admin-sesion", "Sesión", "/admin/plataforma/sesion", iconoComo("reloj")),
        // Configuración GLOBAL de rondas de validación de identidad y alerta a operación (solo SuperAdmin de FLIT).
        superAdmin("admin-rondas-identidad", "Rondas de identidad", "/admin/plataforma/rondas-identidad", iconoComo("identidad")),
        superAdmin("admin-banners", "Banners", "/admin/banners", iconoComo("megafono")),
        // HU #14074 (Épica #14021) — tarifas, organismos y tipos, parámetros y contenido del portal de Persona Natural.
        // Solo SuperAdmin: la API exige el rol y el permiso `platform.persona_natural.manage` (el SuperAdmin pasa todo);
        // un rol con el permiso pero sin el rol de SuperAdmin no lo ve, igual que la ruta (regla `admin`).
        {
          ...superAdmin("admin-persona-natural", "Persona Natural", "/admin/plataforma/persona-natural", iconoComo("persona")),
          permission: ["platform.persona_natural.manage"],
        },
      ],
    },
    {
      key: "admin-seguridad",
      label: "Seguridad y operación",
      href: "",
      icon: iconoComo("candado"),
      children: [
        { key: "rbac", label: "RBAC Admin", href: "/?m=rbac", icon: iconoComo("candado"), ...navGatingFor("rbac") },
        { key: "auditoria", label: "Auditoría", href: "/?m=auditoria", icon: iconoComo("portapapeles"), ...navGatingFor("auditoria") },
        superAdmin("admin-jobs", "Procesos periódicos", "/admin/jobs", iconoComo("cronometro")),
      ],
    },
  );

  // Usuario OT: pestañas del hub del organismo en el dock. El ot_admin las ve todas. Cualquier otro rol del organismo
  // (p. ej. Gestor OT, HU #13655) ve cada pestaña solo con su permiso OT, que el Admin OT le puede otorgar por usuario.
  // Reglas, Requisitos y Configuración son del SuperAdmin (HU #12856) y Preasignación ya no existe.
  const officeId = ctx.otTransitOfficeId;
  if (ctx.isOtUser && officeId) {
    // La regla de cada pestaña vive en la tabla de acceso (`OT_HUB_TAB_PERMISSION`), la misma que gobierna la ruta.
    const ot = (key: string, label: string, tab: OtHubDelegableTab, icon: NavIcon): Entry => ({
      key,
      label,
      href: otHubModulePath(officeId, tab),
      icon,
      ...otHubNavGating(tab, ctx.isOtAdmin),
    });
    entries.push(
      ot(OT_ADM_DOCK.tramites, COPY.B21Tramites, "client-procedures", iconoComo("archivo")),
      ot(OT_ADM_DOCK.documents, "Documentos", "documents", iconoComo("documento")),
      ot(OT_ADM_DOCK.usuarios, COPY.B21Usuarios, "usuarios", iconoComo("usuarios")),
      ot(OT_ADM_DOCK.reportes, COPY.B21Reportes, "reportes", iconoComo("reportes")),
      ot(OT_ADM_DOCK.mandatos, "Mandatos", "mandatos", iconoComo("firma")),
      ot(OT_ADM_DOCK.imprintValidation, "Validar impronta", "imprint-validation", iconoComo("identidad")),
      ot(OT_ADM_DOCK.webhooks, "Webhooks", "webhooks", iconoComo("integraciones")),
    );
    // Épica #14297 / HU #14377 — Portal Persona Natural: submenú desplegable dentro de Administración con sus cuatro secciones.
    // El ot_admin las ve todas; la persona de caja (solo `ot_caja`) solo ve Caja. La caja ya no es un ítem suelto del menú.
    if (ctx.isOtAdmin || ctx.isSoloCaja) {
      const portal = otHubModulePath(officeId, "portal-persona-natural");
      const seccion = (tab: string, label: string, icon: NavIcon, roles: string[]): Entry => ({
        key: `${OT_ADM_DOCK.portalPersonaNatural}-${tab}`,
        label,
        href: `${portal}?tab=${tab}`,
        icon,
        roles,
      });
      entries.push({
        key: OT_ADM_DOCK.portalPersonaNatural,
        label: "Portal Persona Natural",
        href: "",
        icon: iconoComo("persona"),
        roles: [OT_ADMIN_ROLE, OT_CAJA_ROLE],
        desplegable: true,
        children: [
          seccion("reportes", "Reportes", iconoComo("reportes"), [OT_ADMIN_ROLE]),
          seccion("cobro", "Cobro", iconoComo("pago"), [OT_ADMIN_ROLE]),
          seccion("caja", "Caja", iconoComo("pago"), [OT_ADMIN_ROLE, OT_CAJA_ROLE]),
          seccion("diseno", "Diseño", iconoComo("lapiz"), [OT_ADMIN_ROLE]),
        ],
      });
    }
  }

  // (La tabla de acceso declara el requisito de rol de «mi-empresa» / «admin-network» —AdminCompany—; aquí se decide con
  // `ctx.isAdminCompany`, que sale del mismo claim, porque además dependen de `isGroupParent` y `tenantId`.)
  // Gestor: una sola entrada «Administración» a la consola de su compañía (/admin/companies lleva a su empresa).
  if (ctx.isAdminCompany) {
    entries.push({ key: "mi-empresa", label: "Administración", href: "/admin/companies", icon: iconoComo("empresas") });
    if (ctx.isGroupParent && ctx.tenantId) {
      entries.push({ key: "admin-network", label: "Red de clientes", href: `/admin/companies/${ctx.tenantId}/children`, icon: iconoComo("empresas") });
    }
  }

  entries.push(
    { key: "log-qx", label: "Log QX", href: "/?m=log-qx", icon: iconoComo("log-mensajes"), ...navGatingFor("log-qx") },
    {
      // ICT es contenedor: nombra el sistema y luego qué se quiere de él (HU #11619). Sin permiso propio, como
      // Plataforma: `buildDock` lo muestra solo si le queda algún hijo visible. Log ICT es solo del SuperAdmin;
      // Trazabilidad y Reportes van por su permiso, que tiene el Admin Company (Bug #13445, D10).
      key: "ict",
      label: "ICT",
      href: "",
      icon: iconoComo("integraciones"),
      children: [
        { key: "ict-logs", label: "Log ICT", href: "/?m=ict-logs", icon: iconoComo("log-llamadas"), ...navGatingFor("ict-logs") },
        { key: "ict-trazabilidad", label: "Trazabilidad ICT", href: "/?m=ict-trazabilidad", icon: iconoComo("ruta"), ...navGatingFor("ict-trazabilidad") },
        { key: "ict-reportes", label: "Reportes ICT", href: "/?m=ict-reportes", icon: iconoComo("reporte-ict"), ...navGatingFor("ict-reportes") },
      ],
    },
  );

  return {
    sections: DOCK_GROUP_ORDER.map((id) => ({
      id,
      label: DOCK_GROUP_LABEL[id],
      icon: DOCK_GROUP_ICON[id],
      side: DOCK_GROUP_SIDE[id],
      ilustracion: dockIlustracion(id),
    })),
    items: entries.map(inSection),
  };
}
