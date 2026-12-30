import type { RespuestaValidacion } from "@/lib/identity/respuesta-validacion";
import { VIGENCIA_DIAS, type EstadoVigencia, type Vigencia } from "@/lib/identity/vigencia";

const COLOR: Record<EstadoVigencia, { fg: string; bg: string }> = {
  vigente: { fg: "var(--badge-success-fg)", bg: "var(--badge-success-bg)" },
  por_vencer: { fg: "var(--badge-warning-fg)", bg: "var(--badge-warning-bg)" },
  vence_hoy: { fg: "var(--badge-warning-fg)", bg: "var(--badge-warning-bg)" },
  vencida: { fg: "var(--badge-danger-fg)", bg: "var(--badge-danger-bg)" },
};

const TITULO: Record<Exclude<EstadoVigencia, "vencida">, string> = {
  vigente: "Vigente",
  por_vencer: "Por vencer",
  vence_hoy: "Vence hoy",
};

/** Bug #15224 — contador de vigencia de una identidad aprobada: anillo con los días que quedan. */
export function AnilloVigencia({
  vigencia,
  respuesta,
  vencioEn,
}: {
  vigencia: Vigencia;
  /** Bug #15279 — fecha y hora del vencimiento, la misma del hito «Identidad vencida» del historial. */
  vencioEn?: string | null;
  /** El aviso del estado: cuando ya venció, dice por qué y qué hacer. */
  respuesta: RespuestaValidacion;
}) {
  const { estado, dias, fecha } = vigencia;
  const { fg, bg } = COLOR[estado];
  const vencida = estado === "vencida";
  const porcentaje = vencida ? 0 : Math.min(100, Math.max(3, Math.round((dias / VIGENCIA_DIAS) * 100)));
  const titulo = vencida ? respuesta.titulo : TITULO[estado];
  const texto = vencida ? `${respuesta.texto} Venció el ${vencioEn || fecha}.` : `La identidad está validada. Sirve hasta el ${fecha}.`;

  return (
    <div
      className="flex items-center gap-4 rounded-2xl border px-4 py-3"
      style={{ background: bg, borderColor: fg }}
    >
      <div
        role="img"
        aria-label={vencida ? "Sin vigencia" : `Quedan ${dias} de ${VIGENCIA_DIAS} días de vigencia`}
        className="grid h-[4.5rem] w-[4.5rem] shrink-0 place-items-center rounded-full"
        style={{ background: `conic-gradient(${fg} ${porcentaje}%, var(--border) 0)` }}
      >
        <span aria-hidden="true" className="grid h-14 w-14 place-content-center rounded-full bg-card text-center leading-tight">
          <span className="block text-xl font-bold" style={{ color: fg }}>
            {vencida ? "—" : estado === "vence_hoy" ? "Hoy" : dias}
          </span>
          {vencida || estado === "vence_hoy" ? null : <span className="block text-[10px] text-muted-foreground">días</span>}
        </span>
      </div>
      <div className="min-w-0">
        <p className="text-sm font-bold" style={{ color: fg }}>
          {titulo}
        </p>
        <p className="mt-0.5 text-xs text-foreground">{texto}</p>
      </div>
    </div>
  );
}
