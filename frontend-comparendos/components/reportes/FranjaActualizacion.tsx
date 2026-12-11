import { textoActualizacion } from "@/lib/reportes";

/**
 * Epic #14971: «Actualizado a las 9:42 a. m.», la misma franja en el Inicio y en Reportes. Sale de la última consulta
 * exitosa a las fuentes de la empresa. Sutil, como el prototipo (decisión de Samuel): un punto de color y texto gris, sin
 * etiqueta. Verde si está al día; ámbar si tiene más de 7 días, y el texto lo dice. Sin dato no se muestra nada.
 */
export function FranjaActualizacion({ datosAl, extra }: { datosAl: string | null | undefined; extra?: string | null }) {
  const t = textoActualizacion(datosAl);
  if (!t) return null;
  const partes = [t.texto, t.nota, extra].filter(Boolean).join(" · ");
  return (
    <p className="m-0 flex items-baseline gap-2 text-[0.8125rem] text-[color:var(--di-text-tertiary)]" data-testid="franja-actualizacion" data-viejo={t.viejo || undefined}>
      <span
        aria-hidden="true"
        className="inline-block h-2 w-2 shrink-0 translate-y-[-1px] rounded-full"
        style={{ background: t.viejo ? "var(--kit-amarillo)" : "var(--badge-success-fg)" }}
      />
      <span className="min-w-0">{partes}</span>
    </p>
  );
}
