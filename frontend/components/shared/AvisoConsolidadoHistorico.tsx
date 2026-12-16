'use client';

import { Clock } from 'lucide-react';

/**
 * HU #15125 — aviso de consolidado histórico: la devolución de estado fue aprobada y el
 * trámite volvió a un estado anterior. El archivo se conserva pero ya no corresponde al trámite vigente.
 *
 * Patrón visual: fondo azul suave (informativo, no error) con icono de reloj para distinguirlo
 * del "documento final" (verde) y del "fallo de regeneración" (naranja/rojo).
 */
export function AvisoConsolidadoHistorico({ className }: { className?: string }) {
  return (
    <div
      className={`flex items-start gap-2 rounded-xl px-3 py-2 ${className ?? ''}`}
      style={{
        background: 'var(--badge-info-bg, rgba(85,126,255,0.10))',
        border: '1px solid var(--badge-info-border, rgba(85,126,255,0.35))',
      }}
      role="status"
      data-testid="aviso-consolidado-historico"
    >
      <Clock
        className="mt-0.5 h-4 w-4 shrink-0"
        style={{ color: 'var(--badge-info-fg, #557EFF)' }}
        aria-hidden="true"
      />
      <p className="text-xs" style={{ color: 'var(--badge-info-fg, #557EFF)' }}>
        <span className="font-bold">Documento histórico</span> — no corresponde al trámite vigente.
        El archivo se conserva.
      </p>
    </div>
  );
}
