"use client";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { useSesion } from "@/components/ComparendosShell";
import { VerDocumento } from "@/components/cartas/VerDocumento";
import { Estado } from "@/components/detalle/EstadoTexto";
import { controlCls } from "@/components/ui/estilos";
import { textoComparendos } from "@/lib/armarCarta";
import { cartasDp, type CorreoEnviado, type Insistencia } from "@/lib/cartasDp";
import { comoFrase } from "@/lib/cartasVista";
import { ESTADO_CARTA, estadoComunicacion, MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha, formatoFechaHora } from "@/lib/format/date";
import { P } from "@/lib/nav";
import { tienePermiso } from "@/lib/sesion";

const LISTA_CLS = "flex min-w-0 flex-col divide-y divide-[color:var(--di-divider)]";
/** Corregir una radicación es raro: va como texto, para no competir con lo de todos los días. */
export const ANULAR_CLS = "inline-flex min-h-9 items-center text-left text-sm font-semibold text-destructive hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 max-sm:min-h-11";
const FILA_CLS = "flex min-w-0 flex-col gap-2 py-3 first:pt-0 last:pb-0 sm:flex-row sm:items-start sm:justify-between sm:gap-4";

function Renglon({ titulo, estado, lineas, nota, error, accion }: { titulo: ReactNode; estado: ReactNode; lineas: (string | null | false)[]; nota?: string | null; error?: string | null; accion?: ReactNode }) {
  return (
    <li className={FILA_CLS}>
      <div className="flex min-w-0 flex-col gap-1">
        <p className="flex flex-wrap items-center gap-2 text-sm font-semibold">
          <span className="min-w-0 break-words">{titulo}</span>
          {estado}
        </p>
        <p className="wrap-anywhere text-sm text-muted-foreground">{lineas.filter(Boolean).join(" · ")}</p>
        {nota && <p className="wrap-anywhere text-sm text-muted-foreground">{nota}</p>}
        {error && <p className="break-words text-sm text-destructive">{error}</p>}
      </div>
      {accion && <div className="shrink-0">{accion}</div>}
    </li>
  );
}

/** Las insistencias de la carta: cuándo salieron, por qué comparendos y hasta cuándo tiene plazo el organismo. */
export function InsistenciasCarta({ cartaId, insistencias, onAnularRadicacion }: {
  cartaId: string;
  insistencias: Insistencia[];
  /** Sin él, no se ofrece: la persona no puede. */
  onAnularRadicacion?: (i: Insistencia) => void;
}) {
  const [viendo, setViendo] = useState<Insistencia | null>(null);
  return (
    <>
      <ul className={LISTA_CLS}>
        {insistencias.map((i) => (
          <Renglon
            key={i.id}
            titulo={
              <>
                Insistencia {i.numero} <span className="whitespace-nowrap font-mono">{i.radicado}</span>
              </>
            }
            estado={<Estado e={ESTADO_CARTA[i.estado] ?? { texto: i.estado, tono: "neutral" }} />}
            lineas={[
              i.fechaRadicacion ? `${i.canal === "Correo" ? "Enviada" : "Radicada"} el ${formatoFecha(i.fechaRadicacion)}` : `Creada el ${formatoFecha(i.creadaEn)}`,
              i.envioAutomatico && "Envío automático",
              MEDIO_RADICACION[i.canal] ?? i.canal,
              textoComparendos(i.total),
              i.fechaLimiteRespuesta && `Plazo hasta el ${formatoFecha(i.fechaLimiteRespuesta)}`,
              i.radicadoOrganismo && `Radicado del organismo ${i.radicadoOrganismo}`,
            ]}
            // Al descartarla, la API guarda ahí el motivo que escribió la persona: ya no es un fallo por atender.
            nota={i.estado === "Descartada" && i.motivoFallo ? `Motivo: ${i.motivoFallo}` : null}
            error={i.estado !== "Descartada" && i.motivoFallo ? comoFrase(i.motivoFallo) : null}
            accion={
              <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
                {i.puedeAnularRadicacion && onAnularRadicacion && (
                  <button type="button" className={ANULAR_CLS} onClick={() => onAnularRadicacion(i)} aria-label={`Anular la radicación de la insistencia ${i.numero}`}>
                    Anular la radicación
                  </button>
                )}
                {i.documentoId && (
                  <button type="button" className={controlCls(false)} onClick={() => setViendo(i)} aria-label={`Ver el PDF de la insistencia ${i.numero}`}>
                    Ver el PDF
                  </button>
                )}
              </div>
            }
          />
        ))}
      </ul>
      {viendo && (
        <VerDocumento titulo={`Insistencia ${viendo.radicado}`} clave={`insistencia-pdf:${viendo.id}`} cargar={(signal) => cartasDp.documentoInsistencia(cartaId, viendo.id, signal)} onCerrar={() => setViendo(null)} />
      )}
    </>
  );
}

/** Los correos que FLIT le mandó al organismo por esta carta, con su estado de entrega. */
export function CorreosCarta({ correos }: { correos: CorreoEnviado[] }) {
  const { sesion } = useSesion();
  const puedeVer = tienePermiso(sesion, P.mensajesVer);
  return (
    <ul className={LISTA_CLS}>
      {correos.map((m) => (
        <Renglon
          key={m.id}
          titulo={m.asunto}
          estado={<Estado e={estadoComunicacion(m.estado)} />}
          lineas={[m.enviadoEn ? formatoFechaHora(m.enviadoEn) : "Sin enviar", m.destinatarios.length > 0 && `Para ${m.destinatarios.join(", ")}`]}
          error={m.error}
          accion={
            puedeVer && (
              <Link href={`/mensajes?mensaje=${m.id}`} className="inline-flex min-h-9 items-center text-sm font-semibold text-flit-brand-ink hover:underline" aria-label={`Ver el correo «${m.asunto}»`}>
                Ver el correo
              </Link>
            )
          }
        />
      ))}
    </ul>
  );
}
