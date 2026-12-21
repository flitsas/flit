/**
 * Manual de Trámites para DR. FLIT, ya cargado (chunk diferido: el catálogo pesa ~450 KB de fuente y no va
 * en el bundle inicial). HU-F — todo sale filtrado por las audiencias del perfil de quien pregunta.
 */
import type { DrFlitHelpResult, DrFlitManualRuntime } from "@flit/dr-flit/ports";
import {
  getArticleBySlug,
  NORMATIVA_RESOLUCION_SLUG,
  resolveContextArticle,
  searchManualArticles,
  visibleAudiences,
  type ManualArticle,
  type ManualSource,
} from "@/lib/manual/catalog";
import type { DrFlitRole } from "./context";
import { buildHelpValuePrompt, buildNormativaIntro, DR_FLIT_MANUAL_HOME_HREF } from "./copy";

function withSource(
  base: DrFlitHelpResult,
  sources: ManualSource[] | undefined,
  primarySource: boolean | undefined,
): DrFlitHelpResult {
  const pdf = sources?.find((s) => s.kind === "pdf") ?? sources?.[0];
  return {
    ...base,
    ...(pdf ? { sourceHref: pdf.href, sourceLabel: pdf.kind === "pdf" ? "Abrir la norma (PDF)" : "Abrir la fuente" } : {}),
    ...(primarySource ? { primarySource: true } : {}),
  };
}

export function toHelpResult(article: ManualArticle): DrFlitHelpResult {
  return withSource(
    { slug: article.slug, title: article.title, audience: article.audience, summary: article.summary, href: `/manual/${article.slug}` },
    article.sources,
    article.primarySource,
  );
}

export function createTramitesManualRuntime(role: () => DrFlitRole): DrFlitManualRuntime {
  return {
    search(query, limit) {
      return searchManualArticles(query, limit, { audiences: visibleAudiences(role()) }).map((h) =>
        withSource(
          { slug: h.slug, title: h.title, audience: h.audience, summary: h.summary, href: h.href },
          h.sources,
          h.primarySource,
        ),
      );
    },
    getBySlug(slug) {
      const article = getArticleBySlug(slug);
      return article ? toHelpResult(article) : null;
    },
    contextArticle(routeScope) {
      const article = resolveContextArticle(routeScope, visibleAudiences(role()));
      return article ? toHelpResult(article) : null;
    },
    get normativa() {
      // Fuente principal: la norma que avala la plataforma (resumen por temas y, en la tarjeta, el PDF).
      const article = getArticleBySlug(NORMATIVA_RESOLUCION_SLUG);
      return {
        label: "Normativa",
        description: "La resolución que avala los trámites virtuales",
        intro: buildNormativaIntro(),
        article: article ? toHelpResult(article) : null,
      };
    },
    helpPrompt: buildHelpValuePrompt(),
    homeHref: DR_FLIT_MANUAL_HOME_HREF,
  };
}
