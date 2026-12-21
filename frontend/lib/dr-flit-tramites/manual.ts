/**
 * Puerto de manual de Trámites para DR. FLIT (Épica #14791). Liviano: el catálogo se importa en diferido la
 * primera vez que se abre el panel.
 */
import type { DrFlitManualPort, DrFlitManualRuntime } from "@flit/dr-flit/ports";
import type { DrFlitRole } from "./context";

export function createTramitesManual(role: () => DrFlitRole): DrFlitManualPort {
  let runtime: Promise<DrFlitManualRuntime> | null = null;
  const load = () => (runtime ??= import("./manual-runtime").then((m) => m.createTramitesManualRuntime(role)));
  return {
    load,
    async search(query, limit) {
      return (await load()).search(query, limit).map(({ slug, title, href }) => ({ slug, title, href }));
    },
  };
}
