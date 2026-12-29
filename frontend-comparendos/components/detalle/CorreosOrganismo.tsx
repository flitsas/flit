"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert, ListaDefinicion, Modal } from "@flit/ui";
import { Estado } from "@/components/detalle/EstadoTexto";
import { useToast } from "@/components/Toast";
import { BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { apiDownload, apiFetch } from "@/lib/api";
import { clasificacionCorreo, ordenarCorreos, puedeConfirmarDesdeCorreo, textoAsociacion, type CorreoOrganismo, type CorreosOrganismo as Respuesta } from "@/lib/buzon";
import { resultadoDp } from "@/lib/etiquetas";
import { formatoFechaHora } from "@/lib/format/date";
import { useCarga } from "@/lib/useCarga";

const Z = "z-[120]";
const TARJETA_CLS = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]";

function Adjuntos({ correo }: { correo: CorreoOrganismo }) {
  const toast = useToast();
  if (correo.adjuntos.length === 0) return <span className="text-muted-foreground">Sin PDF</span>;
  return (
    <span className="flex flex-col gap-0.5">
      {correo.adjuntos.map((a) => (
        <button
          key={a.archivoId}
          type="button"
          className="min-h-6 break-all text-left text-sm font-semibold text-flit-brand-ink hover:underline"
          onClick={() => apiDownload(`/archivos/${a.archivoId}`, a.nombre).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo descargar.", "error"))}
        >
          {a.nombre}
        </button>
      ))}
    </span>
  );
}

function filas(c: CorreoOrganismo) {
  return [
    { termino: "De", valor: <span className="break-all">{c.remitente}</span> },
    { termino: "Recibido", valor: formatoFechaHora(c.recibidoEn) },
    { termino: "Tipo", valor: <Estado e={clasificacionCorreo(c.clasificacion)} /> },
    { termino: "Asociado por", valor: textoAsociacion(c.metodoAsociacion, c.confianza) },
    { termino: c.adjuntos.length > 1 ? "Adjuntos" : "Adjunto", valor: <Adjuntos correo={c} /> },
    { termino: "Sugerencia automática", valor: c.sentidoSugerido ? <Estado e={resultadoDp(c.sentidoSugerido)} /> : null },
  ];
}

/**
 * El texto del correo tal cual llegó, en texto plano: React lo escapa (nunca se interpreta como HTML) y se respetan los
 * saltos de línea. Si es largo, se desplaza dentro de su caja.
 */
export function CuerpoCorreo({ cuerpo }: { cuerpo: string | null }) {
  return (
    <div className="flex flex-col gap-1">
      <span className="text-[11px] font-semibold text-muted-foreground">Texto del correo</span>
      {cuerpo?.trim() ? (
        <div
          className="max-h-72 overflow-y-auto whitespace-pre-wrap break-words rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-3 text-sm"
          data-testid="cuerpo-correo"
          tabIndex={0}
          aria-label="Texto del correo"
        >
          {cuerpo}
        </div>
      ) : (
        <span className="text-sm text-muted-foreground">El correo no trae texto.</span>
      )}
    </div>
  );
}

/** «Ver correo»: los datos del correo, sus adjuntos y su texto. */
function VerCorreo({ correo, onCerrar }: { correo: CorreoOrganismo; onCerrar: () => void }) {
  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      zClassName={Z}
      size="lg"
      title="Correo del organismo"
      description={correo.asunto || "(sin asunto)"}
      footer={
        <div className="flex justify-end">
          <button type="button" className={controlCls(false)} onClick={onCerrar}>
            Cerrar
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-4">
        <ListaDefinicion columnas={2} vacio="—" items={filas(correo)} />
        <CuerpoCorreo cuerpo={correo.cuerpo} />
      </div>
    </Modal>
  );
}

/** De quién son los correos: de un comparendo o, desde DP 2.0, de una carta entera. Las rutas cuelgan igual de los dos. */
export interface OrigenCorreos {
  tipo: "comparendo" | "carta";
  id: string;
}

const DE_ESTE: Record<OrigenCorreos["tipo"], string> = { comparendo: "de este comparendo", carta: "de esta carta" };
const rutaDe = (o: OrigenCorreos) => `${o.tipo === "carta" ? "/cartas-dp" : "/comparendos"}/${o.id}/correos-organismo`;

/** «No es de este comparendo»: desasocia el correo; vuelve a la lista de correos sin asociar del administrador. */
function Desasociar({ origen, correo, onCerrar, onHecho }: { origen: OrigenCorreos; correo: CorreoOrganismo; onCerrar: () => void; onHecho: () => void }) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const confirmar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await apiFetch(`${rutaDe(origen)}/${correo.id}/desasociar`, { method: "POST" });
      toast.show(`El correo ya no está asociado a ${origen.tipo === "carta" ? "esta carta" : "este comparendo"}.`, "success");
      onHecho();
      onCerrar();
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo desasociar el correo.");
    } finally {
      setOcupado(false);
    }
  };
  return (
    <Modal icono="log-mensajes"
      open
      onClose={onCerrar}
      busy={ocupado}
      zClassName={Z}
      title={`¿El correo no es ${DE_ESTE[origen.tipo]}?`}
      description="Deja de verse aquí y FLIT lo revisa para asignarlo al derecho de petición correcto. No se borra."
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} disabled={ocupado} onClick={confirmar}>
            {ocupado ? "Quitando…" : `No es ${DE_ESTE[origen.tipo]}`}
          </button>
        </div>
      }
    >
      <p className="text-sm">
        {correo.remitente} · {formatoFechaHora(correo.recibidoEn)}
      </p>
      {error && (
        <InlineAlert tone="error" compact className="mt-3">
          {error}
        </InlineAlert>
      )}
    </Modal>
  );
}

/**
 * Épica #14915 · «Respuesta del organismo por correo» en el panel del DP: los correos que el organismo mandó al buzón de
 * respuestas y que quedaron asociados a este DP. El sentido solo se sugiere: la gestora lo confirma con
 * `onConfirmar`, que abre el formulario de respuesta con el PDF del correo ya adjunto. Si la ruta todavía no responde
 * (o falla), el bloque no se muestra: el resto del panel sigue igual.
 */
export function CorreosOrganismo({
  origen,
  puedeRegistrar,
  puedeDesasociar,
  hrefCarta,
  soloSiHay = false,
  onConfirmar,
  onConfirmable,
  onDesasociado,
}: {
  origen: OrigenCorreos;
  /** Hay permiso y el DP admite registrar la respuesta (sin respuesta o con una automática). */
  puedeRegistrar: boolean;
  puedeDesasociar: boolean;
  /** El correo es de una carta con varios comparendos: quitarlo los cambia a todos, así que se hace en su ficha. */
  hrefCarta?: string;
  /** Sin correos no se muestra nada: antes de llegar al organismo no se espera ninguno. */
  soloSiHay?: boolean;
  onConfirmar: (correo: CorreoOrganismo) => void;
  /** El primer correo que se puede confirmar con un clic (o ninguno): quien llama decide su acción principal. */
  onConfirmable?: (correo: CorreoOrganismo | null) => void;
  /** Se quitó un correo: puede cambiar lo que quedaba por registrar. */
  onDesasociado?: () => void;
}) {
  const carga = useCarga(`correos-organismo:${origen.tipo}:${origen.id}`, (signal) => apiFetch<Respuesta>(rutaDe(origen), { signal }));
  const [viendo, setViendo] = useState<CorreoOrganismo | null>(null);
  const [quitando, setQuitando] = useState<CorreoOrganismo | null>(null);
  const r = carga.datos;
  const confirmable = (puedeRegistrar && r && ordenarCorreos(r.correos).find(puedeConfirmarDesdeCorreo)) || null;
  useEffect(() => onConfirmable?.(confirmable), [confirmable, onConfirmable]);
  if (!r || (r.correos.length === 0 && (soloSiHay || !r.buzonConectado))) return null;
  const correos = ordenarCorreos(r.correos);
  const lectura = r.ultimaLecturaBuzon ? `Última lectura del buzón: ${formatoFechaHora(r.ultimaLecturaBuzon)}` : null;

  return (
    <section className={`${TARJETA_CLS} flex flex-col gap-3 p-3`} aria-labelledby={`correos-org-${origen.id}`} data-testid="correos-organismo">
      <div className="flex flex-col gap-0.5">
        <h3 id={`correos-org-${origen.id}`} className="text-sm font-semibold">
          Respuesta del organismo por correo
        </h3>
        {lectura && <p className="text-xs text-muted-foreground">{lectura}</p>}
      </div>
      {correos.length === 0 && <p className="text-sm text-muted-foreground">Todavía no ha llegado ningún correo del organismo para este derecho de petición.</p>}
      {correos.map((c, i) => (
        <div key={c.id} className={`flex flex-col gap-3 ${i > 0 ? "border-t border-border pt-3" : ""}`}>
          <ListaDefinicion columnas={2} vacio="—" items={filas(c)} />
          <div className="flex flex-wrap gap-2">
            {puedeRegistrar && puedeConfirmarDesdeCorreo(c) && (
              <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => onConfirmar(c)}>
                <Icono nombre="check" className="h-3.5 w-3.5" />
                Confirmar y registrar respuesta
              </button>
            )}
            <button type="button" className={controlCls(false)} onClick={() => setViendo(c)}>
              <Icono nombre="log-mensajes" className="h-3.5 w-3.5" />
              Ver correo
            </button>
            {puedeDesasociar && hrefCarta && (
              <Link href={hrefCarta} className={controlCls(false)}>
                Quitarlo desde la carta
              </Link>
            )}
            {puedeDesasociar && !hrefCarta && (
              <button type="button" className={controlCls(false)} onClick={() => setQuitando(c)}>
                No es {DE_ESTE[origen.tipo]}
              </button>
            )}
          </div>
          {c.clasificacion === "EnEstudio" && <p className="text-xs text-muted-foreground">El organismo dice que la solicitud está en estudio: todavía no hay respuesta de fondo.</p>}
        </div>
      ))}
      {confirmable && (
        <p className="text-xs text-muted-foreground">
          {origen.tipo === "carta"
            ? "Al confirmar se abre el formulario de respuesta con el PDF del correo: ahí dices qué respondió de cada comparendo."
            : "Al confirmar se abre el formulario de respuesta con el PDF del correo y, si lo hay, el sentido sugerido. Revísalo antes de guardar."}
        </p>
      )}
      {viendo && <VerCorreo correo={viendo} onCerrar={() => setViendo(null)} />}
      {quitando && <Desasociar origen={origen} correo={quitando} onCerrar={() => setQuitando(null)} onHecho={() => { carga.recargar(); onDesasociado?.(); }} />}
    </section>
  );
}
