import { describe, expect, it } from "vitest";

import { createTramitesManual } from "../manual";
import { createTramitesManualRuntime } from "../manual-runtime";
import { buildHelpValuePrompt } from "../copy";
import { resolveAffectedModule } from "../support-module";

/**
 * Manual de Trámites como puerto de DR. FLIT (Épica #14791). Estas aserciones vivían en la prueba de la
 * conversación cuando el núcleo importaba el catálogo; ahora el núcleo recibe el manual ya filtrado.
 */
describe("manual de Trámites para DR. FLIT", () => {
  // HU12851 — se prueba con "validar impronta", exclusivo del Organismo de Tránsito.
  it("HU-F — la búsqueda respeta las audiencias del perfil", () => {
    const gestor = createTramitesManualRuntime(() => "gestor").search("validar impronta", 5);
    expect(gestor.some((h) => h.audience === "Organismo de Tránsito")).toBe(false);

    const ot = createTramitesManualRuntime(() => "ot_admin").search("validar impronta", 5);
    expect(ot.some((h) => h.slug === "2-ot/11-validar-impronta")).toBe(true);
  });

  it("HU-G — artículo del módulo actual con href al manual; sin artículo para el lugar, nada", () => {
    const runtime = createTramitesManualRuntime(() => "gestor");
    const article = runtime.contextArticle!("/tramites/nuevo|tramites");
    expect(article?.href).toBe("/manual/1-gestor/2-crear-tramite");
    expect(runtime.contextArticle!("/|log-qx")).toBeNull();
  });

  it("Normativa — la resolución como fuente principal con su PDF", () => {
    const normativa = createTramitesManualRuntime(() => "gestor").normativa!;
    expect(normativa.label).toBe("Normativa");
    expect(normativa.description).toBe("La resolución que avala los trámites virtuales");
    expect(normativa.intro).toContain("20233040017145");
    const r = normativa.article!;
    expect(r.slug).toBe("5-normativa/1-resolucion-20233040017145-2023");
    expect(r.primarySource).toBe(true);
    expect(r.sourceHref).toBe("/legal/resolucion-20233040017145-2023-mintransporte.pdf");
    expect(r.sourceLabel).toBe("Abrir la norma (PDF)");
  });

  it("Normativa — una pregunta normativa trae la norma con su PDF; una operativa no", () => {
    const runtime = createTramitesManualRuntime(() => "gestor");
    expect(runtime.search("qué dice la norma sobre la preasignación de placa", 5)[0]!.sourceHref).toBe(
      "/legal/resolucion-20233040017145-2023-mintransporte.pdf",
    );
    const howto = runtime.search("cómo creo un trámite", 5);
    expect(howto[0]!.slug).toBe("1-gestor/2-crear-tramite");
    expect(howto[0]!.sourceHref).toBeUndefined();
  });

  it("citas: resumen y audiencia salen del catálogo; un slug desconocido no", () => {
    const runtime = createTramitesManualRuntime(() => "gestor");
    expect(runtime.getBySlug("1-gestor/2-crear-tramite")?.summary.length).toBeGreaterThan(0);
    expect(runtime.getBySlug("9-nuevo/articulo")).toBeNull();
  });

  it("pregunta de ejemplo y Centro de Ayuda de siempre", () => {
    const runtime = createTramitesManualRuntime(() => "gestor");
    expect(runtime.helpPrompt).toBe(buildHelpValuePrompt());
    expect(runtime.homeHref).toBe("/manual");
  });

  it("el puerto declara la opción Normativa antes de cargar y carga el catálogo una sola vez", async () => {
    const port = createTramitesManual(() => "gestor");
    expect(port.menu?.normativa?.label).toBe("Normativa");
    const [a, b] = await Promise.all([port.load(), port.load()]);
    expect(a).toBe(b);
    expect((await port.search("cómo creo un trámite", 3))[0]).toEqual({
      slug: "1-gestor/2-crear-tramite",
      title: expect.any(String),
      href: "/manual/1-gestor/2-crear-tramite",
    });
  });
});

describe("módulo afectado del caso de soporte en Trámites", () => {
  it("mejor esfuerzo por el módulo activo; sin coincidencia lo decide el backend", () => {
    expect(resolveAffectedModule("/|validaciones")).toBe("Validación de Identidad");
    expect(resolveAffectedModule("/|reportes")).toBe("Reportes");
    expect(resolveAffectedModule("/admin/companies|admin-companies")).toBe("Administradores");
    expect(resolveAffectedModule("/|tramites")).toBeNull();
    expect(resolveAffectedModule(undefined)).toBeNull();
  });
});
