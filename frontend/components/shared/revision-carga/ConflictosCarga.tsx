'use client';

import { useId, useMemo, useState } from 'react';
import { Modal } from '@/components/atom/Modal';
import { Button } from '@flit/ui/Button';
import { InlineAlert } from '@flit/ui/InlineAlert';
import {
  conflictosReemplazables,
  textoAvisoReemplazoMasivo,
  textoConfirmarReemplazoCuerpo,
  textoConfirmarReemplazoTitulo,
  textoConflictoPorDescarte,
  textoConsecuenciaConflicto,
  TEXTO_BOTON_CONSERVAR,
  TEXTO_BOTON_REEMPLAZAR,
  TEXTO_BOTON_REEMPLAZAR_TODOS,
  TEXTO_CANCELAR_REEMPLAZO,
  TEXTO_CONFLICTO_FLITO,
  TEXTO_CONFLICTO_PRIMERO,
  TEXTO_PRENDA_SIGNIFICA,
  TEXTO_TODOS_REEMPLAZADOS,
  type AvisoTramite,
  type ItemRevision,
  type TramiteRevision,
} from '@/lib/tramites/carga-documentos/revision';
import { textoSeReemplazaraLicencia, TEXTO_YA_TIENE_UNA_LICENCIA } from '@/lib/tramites/carga-documentos/licencias';

/**
 * Épica #14676 · HU 5.6 — conflictos «ya cargado» (opción C: sale desmarcado y el usuario decide) y avisos de prenda.
 * Lo cargado por FLITO nunca se reemplaza y las bolsas («otro», «anexos generales») nunca muestran conflicto: el
 * servidor no manda `conflicto` en esos casos y aquí también se descartan por si acaso.
 */

export interface AvisoReemplazoMasivoProps {
  items: Record<string, ItemRevision>;
  deshabilitado: boolean;
  /** Decide sobre varios archivos a la vez (un solo PATCH agrupado). */
  decidirVarios: (archivoIds: readonly string[], cambio: { incluir?: boolean; reemplazar?: boolean }) => void;
}

/** Aviso de arriba + «Reemplazar en todos» (con confirmación). Solo aparece con más de un conflicto reemplazable. */
export function AvisoReemplazoMasivo({ items, deshabilitado, decidirVarios }: AvisoReemplazoMasivoProps) {
  const [confirmando, setConfirmando] = useState(false);
  const todos = useMemo(() => conflictosReemplazables(items), [items]);
  const pendientes = useMemo(() => todos.filter((i) => !(i.marcado && i.reemplazar)), [todos]);
  const tramites = useMemo(() => new Set(todos.map((i) => i.instanceId ?? i.archivoId)).size, [todos]);

  if (todos.length < 2) return null;

  const aplicar = () => {
    decidirVarios(
      pendientes.map((i) => i.archivoId),
      { reemplazar: true },
    );
    setConfirmando(false);
  };

  return (
    <>
      <InlineAlert
        tone="warning"
        vivo={false}
        action={
          pendientes.length > 0 ? (
            <Button className="max-lg:min-h-11!" size="sm" variant="secondary" disabled={deshabilitado} onClick={() => setConfirmando(true)} data-testid="reemplazar-en-todos">
              {TEXTO_BOTON_REEMPLAZAR_TODOS}
            </Button>
          ) : undefined
        }
      >
        <span data-testid="aviso-reemplazo-masivo">{textoAvisoReemplazoMasivo(todos.length, tramites)}</span>
        {pendientes.length === 0 ? <span className="block text-xs">{TEXTO_TODOS_REEMPLAZADOS}</span> : null}
      </InlineAlert>

      {confirmando ? (
        <Modal
          open
          size="sm"
          icono="alerta"
          title={textoConfirmarReemplazoTitulo(pendientes.length)}
          description={textoConfirmarReemplazoCuerpo(pendientes.length)}
          onClose={() => setConfirmando(false)}
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <Button className="min-h-11!" variant="ghost" data-autofocus onClick={() => setConfirmando(false)}>
                {TEXTO_CANCELAR_REEMPLAZO}
              </Button>
              <Button className="min-h-11!" variant="alerta" onClick={aplicar}>
                {pendientes.length === 1 ? 'Reemplazar 1 documento' : `Reemplazar ${pendientes.length.toLocaleString('es-CO')} documentos`}
              </Button>
            </div>
          }
        >
          <span className="sr-only">Podrás volver a conservar cada uno antes de cargar.</span>
        </Modal>
      ) : null}
    </>
  );
}

export interface AccionConflictoFilaProps {
  item: ItemRevision;
  tramite: TramiteRevision | null;
  deshabilitado?: boolean;
  /** Marca o desmarca el archivo (en un «ya cargado» reemplazable, marcar es reemplazar). */
  onMarcar?: (archivoId: string, incluir: boolean) => void;
  /** El tipo no tiene evidencia (se asignó por descarte): pregunta antes de reemplazar y baja el peso del botón. */
  porDescarte?: boolean;
  /** Nombre legible del tipo asignado (para la pregunta de «por descarte»). */
  tipoLegible?: string | null;
  /** Licencias del OT: el botón «Reemplazar por este» va discreto (enlace) y el texto habla de «licencia». */
  discreto?: boolean;
}

/** Interacción propia de la fila con conflicto: qué hay cargado, qué pasará y la acción para decidir. */
export function AccionConflictoFila({ item, tramite, deshabilitado = false, onMarcar, porDescarte = false, tipoLegible = null, discreto = false }: AccionConflictoFilaProps) {
  const uid = useId();
  const c = item.conflicto;
  if (!c) return null;
  const esBolsa = !!tramite?.opcionesTipo.find((o) => o.docTipo === item.docTipo)?.esBolsa;
  if (esBolsa) return null;

  const actual = c.nombreArchivo || 'el documento actual';
  const reemplazable = c.reemplazable && !c.esFlito && item.motivoCodigo !== 'ya_cargado_flito';

  if (!reemplazable) {
    return (
      <p data-testid="conflicto-fila" className="m-0 mt-1.5 text-xs text-[color:var(--di-text-secondary,var(--di-text-tertiary))] [overflow-wrap:anywhere]">
        Ya tiene “{actual}”. {c.esFlito ? TEXTO_CONFLICTO_FLITO : TEXTO_CONFLICTO_PRIMERO}
      </p>
    );
  }

  const reemplazando = item.marcado && item.reemplazar;
  const consecuenciaId = `${uid}-cons`;
  return (
    <div data-testid="conflicto-fila" className="mt-1.5 flex flex-col gap-1.5 text-xs text-[color:var(--di-text-secondary,var(--di-text-tertiary))] [overflow-wrap:anywhere]">
      <p id={consecuenciaId} role="status" aria-live="polite" aria-atomic="true" className="m-0 font-medium text-[color:var(--di-text-primary)]">
        {item.licencia
          ? reemplazando
            ? textoSeReemplazaraLicencia(actual)
            : TEXTO_YA_TIENE_UNA_LICENCIA
          : porDescarte && !reemplazando && tipoLegible
            ? textoConflictoPorDescarte(tipoLegible, actual)
            : textoConsecuenciaConflicto(reemplazando, actual)}
      </p>
      {onMarcar ? (
        <button
          type="button"
          disabled={deshabilitado}
          aria-describedby={consecuenciaId}
          onClick={() => onMarcar(item.archivoId, !reemplazando)}
          data-discreto={porDescarte || discreto ? 'true' : undefined}
          className={
            porDescarte || discreto
              ? 'w-fit rounded-[7px] px-1 py-1 text-xs font-semibold text-[color:var(--di-action)] underline underline-offset-2 outline-none transition hover:no-underline focus-visible:shadow-[var(--kit-sombra)] disabled:cursor-not-allowed disabled:opacity-60 max-lg:min-h-11!'
              : 'w-fit rounded-lg border border-[var(--border-strong)] px-3 py-1.5 text-sm font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:cursor-not-allowed disabled:opacity-60 max-lg:min-h-11!'
          }
        >
          {reemplazando ? TEXTO_BOTON_CONSERVAR : TEXTO_BOTON_REEMPLAZAR}
        </button>
      ) : null}
    </div>
  );
}

/** Aviso del grupo del trámite. El de prenda lleva, además del texto del servidor, lo que significa para la carga. */
export function AvisoDeTramite({ aviso }: { aviso: AvisoTramite }) {
  return (
    <InlineAlert tone="warning" compact vivo={false}>
      {aviso.mensaje}
      {aviso.codigo === 'prenda_sin_decision' ? (
        <span className="block text-xs" data-testid="aviso-prenda-significa">
          {TEXTO_PRENDA_SIGNIFICA}
        </span>
      ) : null}
    </InlineAlert>
  );
}
