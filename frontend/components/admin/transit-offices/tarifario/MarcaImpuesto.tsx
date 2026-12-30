"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { Interruptor } from "@flit/ui/Interruptor";
import { useToast } from "@/components/admin/Toast";
import type { UiStatus } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { codigoError, guardarMarcaImpuesto, mensajeErrorTarifario } from "@/lib/api/admin-ot-tarifario";

const TEXTO_CONFLICTO =
  "Otra persona cambió este tarifario al mismo tiempo. Revisa el valor actual e inténtalo de nuevo.";

/** Marca «cobra impuesto o semaforización» del organismo en el año; se guarda al pulsar (HU #15296 §5). */
export function MarcaImpuesto({
  transitOfficeId,
  anio,
  status,
  cobra,
  ocupado,
  onRecargar,
  onGuardando,
  onGuardada,
}: {
  transitOfficeId: string;
  anio: number;
  /** Estado del GET de filas, que trae la marca. `cobra` solo vale con «ready». */
  status: Exclude<UiStatus, "empty">;
  cobra: boolean;
  /** Se está leyendo el archivo: la marca no se puede cambiar. */
  ocupado: boolean;
  /** Repite el GET de filas. */
  onRecargar: () => void;
  onGuardando: (guardando: boolean) => void;
  onGuardada: (cobra: boolean) => void;
}) {
  const id = useId();
  const { show } = useToast();
  /** Valor pedido mientras se guarda. */
  const [pedido, setPedido] = useState<boolean | null>(null);
  const [error, setError] = useState<string | null>(null);
  const devolverFocoRef = useRef(false);
  const guardando = pedido !== null;
  const valor = pedido ?? cobra;

  // El interruptor pierde el foco al deshabilitarse mientras guarda, y desaparece si hay que releer: cuando vuelve a
  // estar disponible lo recupera, salvo que otro control lo haya tomado.
  useEffect(() => {
    if (!devolverFocoRef.current || guardando || status !== "ready") return;
    devolverFocoRef.current = false;
    if (document.activeElement === document.body) document.getElementById(`${id}-marca`)?.focus();
  }, [guardando, status, id]);

  async function guardar(siguiente: boolean) {
    setPedido(siguiente);
    setError(null);
    onGuardando(true);
    try {
      const ajustes = await guardarMarcaImpuesto(transitOfficeId, anio, siguiente);
      onGuardada(ajustes.chargesTaxOrSemaforizacion);
      show("Marca de impuesto actualizada.");
    } catch (err) {
      const conflicto = codigoError(err) === "conflicto_concurrencia";
      setError(
        conflicto
          ? TEXTO_CONFLICTO
          : mensajeErrorTarifario(err, "No se pudo guardar la marca de impuesto. Inténtalo de nuevo."),
      );
      if (conflicto) onRecargar();
    } finally {
      devolverFocoRef.current = true;
      setPedido(null);
      onGuardando(false);
    }
  }

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex min-w-0 flex-col gap-3">
      <h2 id={`${id}-titulo`} className="text-lg font-semibold text-[color:var(--di-heading)]">
        Impuesto o semaforización
      </h2>
      {status === "loading" && (
        <p aria-live="polite" className="text-sm text-muted-foreground">
          Cargando la marca de impuesto…
        </p>
      )}
      {status === "error" && (
        <div className="flex flex-col items-start gap-3">
          <InlineAlert tone="error">No se pudo cargar la marca de impuesto.</InlineAlert>
          <Button size="sm" variant="secondary" onClick={onRecargar}>
            Reintentar
          </Button>
        </div>
      )}
      {status === "ready" && (
        <div className="flex items-start justify-between gap-4 rounded-2xl border p-4">
          <div className="min-w-0">
            <label htmlFor={`${id}-marca`} className="block text-sm font-semibold">
              {`Este organismo cobra impuesto o semaforización en ${anio}`}
            </label>
            <p id={`${id}-descripcion`} className={HINT_CLS}>
              La cotización lo mostrará como aviso. No se suma al total.
            </p>
          </div>
          <div className="flex shrink-0 flex-col items-end gap-1">
            <Interruptor
              id={`${id}-marca`}
              checked={valor}
              onChange={(v) => void guardar(v)}
              disabled={guardando || ocupado}
              aria-busy={guardando}
              aria-describedby={`${id}-descripcion`}
            />
            <span aria-live="polite" className="text-xs font-medium">
              {guardando ? "Guardando…" : valor ? "Sí cobra" : "No cobra"}
            </span>
          </div>
        </div>
      )}
      {/* Fuera del bloque anterior: el aviso de un conflicto sigue visible mientras se releen las filas. */}
      {error && status !== "error" && <InlineAlert tone="error">{error}</InlineAlert>}
    </section>
  );
}
