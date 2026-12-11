import { Icono } from "@flit/ui/Icono";
import type { LinkTerminalKind, ManualCaptureClient } from "@/lib/captura-manual/types";
import { CorreoSoporte, SolicitarAyuda } from "./SolicitarAyuda";

const COPY: Record<LinkTerminalKind, { title: string; body: string }> = {
  expirada: {
    title: "Este enlace venció",
    body: "Solicita ayuda y te enviaremos uno nuevo para continuar.",
  },
  reemplazado: {
    title: "Este enlace fue reemplazado",
    body: "Te enviamos uno más reciente. Usa el último correo que recibiste. Si no lo encuentras, escríbenos a:",
  },
  estado_invalido: {
    title: "Este enlace ya no se puede usar",
    body: "Ya se usó o no está disponible. Si necesitas repetir el proceso, solicita ayuda para recibir un enlace nuevo.",
  },
  not_found: {
    title: "No encontramos este enlace",
    body: "Revisa que lo hayas copiado completo. Si el problema sigue, escríbenos a:",
  },
};

/** Estado terminal del enlace: mensaje corto, sin datos personales y sin pasos. */
export function LinkTerminal({
  kind,
  token,
  client,
}: {
  kind: LinkTerminalKind;
  token: string;
  client: ManualCaptureClient;
}) {
  const { title, body } = COPY[kind];
  return (
    <div role="alert" className="flex flex-col items-center gap-3 py-6 text-center" data-testid={`terminal-${kind}`}>
      <Icono nombre="alerta" className="size-10 text-flit-alert" />
      <h1 className="text-xl font-bold text-flit-primary">{title}</h1>
      <p className="text-base text-muted-foreground">{body}</p>
      {/* not_found y reemplazado: el hash del token ya no existe en BD (al regenerar se sobrescribe), así que el
          backend respondería 404 y no hay a qué asociar la solicitud; se ofrece el correo como texto. */}
      {kind === "not_found" || kind === "reemplazado" ? (
        <CorreoSoporte />
      ) : (
        <SolicitarAyuda token={token} client={client} paso="terminal" className="mt-1" />
      )}
    </div>
  );
}
