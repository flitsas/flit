'use client';

import { Icono } from '@flit/ui/Icono';
import {
  TEXTO_LT_REVISA_TRAMITE,
  TEXTO_LT_SALVO_UN_CARACTER,
  type CotejoVehiculo,
} from '@/lib/tramites/cotejo-licencia';

/**
 * Bloques del cotejo placa/VIN de la Licencia de Tránsito, compartidos por la modal individual de aprobar (HU #12043) y por
 * la revisión de la carga en bloque (Épica #14676, HU #15067). El rojo siempre lleva texto (nunca solo color).
 */

/** Recuadro rojo: «Placa — el trámite es X y la licencia dice Y». Solo pinta si algún campo difiere. */
export function CotejoDifiere({ cotejo, textoRevisa = TEXTO_LT_REVISA_TRAMITE }: { cotejo: CotejoVehiculo; textoRevisa?: string | null }) {
  if (!cotejo.difiere) return null;
  return (
    <div
      data-testid="cotejo-difiere"
      className="mt-2 rounded-lg px-2 py-1.5"
      style={{ backgroundColor: 'var(--badge-danger-bg)' }}
    >
      {cotejo.campos
        .filter((c) => c.resultado === 'difiere')
        .map((c) => (
          <p key={c.label} className="m-0 text-[11px] leading-relaxed" style={{ color: 'var(--destructive)' }}>
            <span className="font-semibold">{c.label}</span> — el trámite es <span className="font-semibold">{c.esperado}</span> y la
            licencia dice <span className="font-semibold">{c.leido}</span>
          </p>
        ))}
      {textoRevisa ? (
        <p className="m-0 mt-1 text-[11px]" style={{ color: 'var(--destructive)' }}>
          {textoRevisa}
        </p>
      ) : null}
    </div>
  );
}

/** Aviso suave: todo cuadra salvo un carácter confundible. */
export function CotejoSalvoUnCaracter({ cotejo }: { cotejo: CotejoVehiculo }) {
  if (cotejo.difiere || !cotejo.dudas) return null;
  return (
    <p data-testid="cotejo-duda" className="m-0 mt-1 text-[11px] font-medium" style={{ color: 'var(--badge-warning-fg)' }}>
      {TEXTO_LT_SALVO_UN_CARACTER}
    </p>
  );
}

/** «Placa ABC123 · VIN …1234 coinciden con el trámite»: una sola línea cuando todo cuadra. */
export function textoCoincide(cotejo: CotejoVehiculo): string | null {
  const ok = cotejo.campos.filter((c) => c.resultado === 'coincide');
  if (ok.length === 0 || cotejo.difiere || cotejo.dudas) return null;
  const partes = ok.map((c) => (c.label === 'VIN' ? `VIN …${c.esperado.slice(-4)}` : `${c.label} ${c.esperado}`));
  return `${partes.join(' · ')} ${ok.length === 1 ? 'coincide' : 'coinciden'} con el trámite`;
}

export function CotejoCoincide({ cotejo }: { cotejo: CotejoVehiculo }) {
  const texto = textoCoincide(cotejo);
  if (!texto) return null;
  return (
    <p
      data-testid="cotejo-coincide"
      className="m-0 mt-0.5 flex items-center gap-1 text-xs text-[color:var(--di-text-tertiary)] [overflow-wrap:anywhere]"
    >
      <Icono nombre="check" className="h-3.5 w-3.5 shrink-0" />
      {texto}
    </p>
  );
}
