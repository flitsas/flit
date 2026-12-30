"use client";

import { useId, useState, type ReactNode } from "react";
import { Cargador, InlineAlert, Modal } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { Advertencias } from "@/components/cartas/Advertencias";
import { ListaBloqueos } from "@/components/cartas/ListaBloqueos";
import { VerDocumento } from "@/components/cartas/VerDocumento";
import { useToast } from "@/components/Toast";
import { Datos } from "@/components/ui/Acordeon";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { crearClaveDeSolicitud, MAXIMO_SIN_DESPLAZAR, textoComparendos } from "@/lib/armarCarta";
import { cartasDp, type CartaFila, type PreparacionInsistencia, type RenglonCarta } from "@/lib/cartasDp";
import { situacionRenglon } from "@/lib/cartasVista";
import { MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha } from "@/lib/format/date";
import { haceHabiles } from "@/lib/gestionCarta";
import { useCarga } from "@/lib/useCarga";

const ENLACE_CLS = "inline-flex min-h-11 items-center gap-1.5 text-sm sm:min-h-9 font-semibold text-flit-brand-ink hover:underline focus-visible:outline-2 focus-visible:outline-offset-2";

/** Por dónde sale, igual que al armar la carta: a quién le llega, o cómo se radica si no recibe por correo. */
function PorDonde({ p }: { p: PreparacionInsistencia }) {
  if (p.canal === "Correo")
    return (
      <Datos
        filas={[
          ["Sale por correo a", <span key="d" className="wrap-anywhere">{p.correosDestino.join(", ") || "—"}</span>],
          ...(p.correosCopia.length > 0 ? [["Con copia a", <span key="c" className="wrap-anywhere">{p.correosCopia.join(", ")}</span>] as [string, ReactNode]] : []),
        ]}
      />
    );
  return (
    <>
      <Datos filas={[["Se radica a mano por", MEDIO_RADICACION[p.canal] ?? p.canal]]} />
      {(p.instrucciones || p.enlacePortal) && (
        <p className="break-words text-sm">
          {p.instrucciones}{" "}
          {p.enlacePortal && (
            <a href={p.enlacePortal} target="_blank" rel="noreferrer" className="font-semibold text-flit-brand-ink underline">
              Abrir el portal
            </a>
          )}
        </p>
      )}
    </>
  );
}

/** Por cuáles se insiste: todos los que siguen esperando, y se puede quitar alguno. */
function Renglones({ renglones, quitados, onQuitados }: { renglones: RenglonCarta[]; quitados: ReadonlySet<string>; onQuitados: (q: ReadonlySet<string>) => void }) {
  const id = useId();
  const [abierta, setAbierta] = useState(false);
  const alternar = (comparendoId: string, incluir: boolean) => {
    const nuevos = new Set(quitados);
    if (incluir) nuevos.delete(comparendoId);
    else nuevos.add(comparendoId);
    onQuitados(nuevos);
  };
  return (
    <div className="flex min-w-0 flex-col">
      <button type="button" className={`${ENLACE_CLS} self-start`} aria-expanded={abierta} aria-controls={id} onClick={() => setAbierta((v) => !v)}>
        <Icono nombre="abajo" className={`h-4 w-4 transition motion-reduce:transition-none ${abierta ? "rotate-180" : ""}`} />
        {renglones.length === 1 ? `${abierta ? "Ocultar" : "Ver"} el comparendo` : `${abierta ? "Ocultar" : "Ver o quitar"} comparendos`}
      </button>
      <div id={id} hidden={!abierta}>
        {abierta && (
          <ul className={`flex flex-col divide-y divide-border border-y border-border ${renglones.length > MAXIMO_SIN_DESPLAZAR ? "max-h-80 overflow-y-auto" : ""}`}>
            {renglones.map((r) => {
              const datos = (
                <span className="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-0.5">
                  <span className="break-all font-mono">{r.numero}</span>
                  {r.placa && <span className="font-semibold">{r.placa}</span>}
                  <span className="text-muted-foreground">{formatoFecha(r.fecha)}</span>
                  {/* Los demás no han respondido nada: solo se dice lo que se sale de eso. */}
                  {r.sentido && <span className="text-muted-foreground">{situacionRenglon(r).texto}</span>}
                </span>
              );
              return (
                <li key={r.comparendoId} className="text-sm">
                  {renglones.length === 1 ? (
                    <span className="flex py-2">{datos}</span>
                  ) : (
                    <label className="flex min-h-11 cursor-pointer items-center gap-3 py-1 pr-2">
                      <input type="checkbox" className="h-4 w-4 shrink-0" aria-label={`Insistir por ${r.numero}`} checked={!quitados.has(r.comparendoId)} onChange={(e) => alternar(r.comparendoId, e.target.checked)} />
                      {datos}
                    </label>
                  )}
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </div>
  );
}

/**
 * Insistir (S4.5): el plazo venció y el organismo no respondió de fondo. Es el único paso antes de enviar, así que dice a quién
 * sale, por cuáles comparendos y qué cambia. La vista previa y el envío llevan los mismos comparendos que se ven aquí.
 */
export function InsistirCarta({ carta, onHecho, onCerrar }: { carta: CartaFila; onHecho: () => void; onCerrar: () => void }) {
  const toast = useToast();
  const [quitados, setQuitados] = useState<ReadonlySet<string>>(new Set());
  const [viendo, setViendo] = useState(false);
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; cambio: boolean } | null>(null);
  const [claveDeSolicitud] = useState(() => crearClaveDeSolicitud());

  const todos = useCarga(`insistir:${carta.id}`, (signal) => cartasDp.prepararInsistencia(carta.id, {}, signal));
  const renglones = todos.datos?.comparendos ?? [];
  const ids = renglones.filter((r) => !quitados.has(r.comparendoId)).map((r) => r.comparendoId);
  const algunos = ids.length > 0 && ids.length < renglones.length;
  // Al quitar alguno se vuelve a revisar: lo que impedía enviar podía ser de ese comparendo.
  const parcial = useCarga(algunos ? `insistir:${carta.id}:${ids.join(",")}` : null, (signal) => cartasDp.prepararInsistencia(carta.id, { comparendoIds: ids }, signal));
  const revision = algunos ? parcial : todos;
  const p = revision.estado === "ready" ? revision.datos : null;
  const base = todos.datos;
  const porCorreo = base?.canal === "Correo";
  const accion = porCorreo ? "Enviar la insistencia" : "Generar la insistencia";

  const revisar = () => {
    // Lo que se quitó sigue quitado: volver a marcarlo solo insistiría por un comparendo que se decidió dejar por fuera.
    setError(null);
    todos.recargar();
    if (algunos) parcial.recargar();
  };

  const enviar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await cartasDp.insistir(carta.id, { claveSolicitud: claveDeSolicitud(ids), comparendoIds: ids });
      toast.show(porCorreo ? "La insistencia va en camino." : "Estamos armando el PDF de la insistencia.", "success");
      onHecho();
      onCerrar();
    } catch (e) {
      // La carta pudo cambiar, o la insistencia alcanzar a salir: la ficha de atrás se pone al día.
      onHecho();
      setError(
        e instanceof ApiError
          ? { mensaje: e.message, cambio: e.status === 409 || e.status === 422 }
          : { mensaje: "Se perdió la conexión. Puedes intentar de nuevo: la insistencia no se envía dos veces.", cambio: false },
      );
      setOcupado(false);
    }
  };

  return (
    <>
      <Modal
        icono="radicacion"
        open
        onClose={onCerrar}
        busy={ocupado}
        size="lg"
        title="Insistir ante el organismo"
        description={
          <>
            {carta.organismo} · <span className="whitespace-nowrap">{carta.radicado}</span>
          </>
        }
        footer={
          <div className="flex flex-wrap justify-end gap-2">
            <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
              Cancelar
            </button>
            {error?.cambio ? (
              <button type="button" className={BOTON_PRIMARIO_CLS} onClick={revisar}>
                Revisar de nuevo
              </button>
            ) : (
              base && (
                <button type="button" className={BOTON_PRIMARIO_CLS} onClick={enviar} disabled={ocupado || !p || ids.length === 0 || p.bloqueos.length > 0}>
                  {ocupado ? "Un momento…" : revision.estado === "loading" ? "Revisando…" : accion}
                </button>
              )
            )}
          </div>
        }
      >
        {todos.estado === "loading" && (
          <div className="flex flex-col items-center gap-2 py-8" role="status">
            <Cargador />
            <p className="text-sm text-muted-foreground">Revisando por cuáles comparendos se puede insistir…</p>
          </div>
        )}
        {todos.estado === "error" && (
          <InlineAlert tone="error" title="No se pudo preparar la insistencia" action={<button type="button" className="text-sm font-semibold underline" onClick={todos.recargar}>Reintentar</button>}>
            {todos.error}
          </InlineAlert>
        )}
        {todos.estado === "ready" && base && (
          <div className="flex min-w-0 flex-col gap-3 text-sm">
            <p>
              El plazo venció el {formatoFecha(base.vencioEl)}
              {haceHabiles(base.habilesVencidos)}. {base.numero > 1 && `Sería la insistencia ${base.numero} de esta carta. `}
              {renglones.length === 0 ? (
                "Ningún comparendo sigue esperando respuesta."
              ) : (
                <>
                  Se insiste por <span className="font-semibold">{algunos || ids.length === 0 ? `${ids.length.toLocaleString("es-CO")} de los ${textoComparendos(renglones.length)}` : textoComparendos(renglones.length)}</span>{" "}
                  sin respuesta de fondo.
                </>
              )}
            </p>
            <PorDonde p={base} />
            <ListaBloqueos titulo="Todavía no se puede insistir" bloqueos={(p ?? base).bloqueos} onRevisar={revision.recargar} />
            <Advertencias textos={(p ?? base).advertencias} />
            {renglones.length > 0 && (
              <div className="flex min-w-0 flex-col gap-x-6 gap-y-1">
                <button type="button" className={`${ENLACE_CLS} self-start disabled:cursor-not-allowed disabled:opacity-60`} disabled={ids.length === 0} onClick={() => setViendo(true)}>
                  <Icono nombre="documento" className="h-4 w-4" />
                  Ver cómo llegaría
                </button>
                <Renglones renglones={renglones} quitados={quitados} onQuitados={setQuitados} />
              </div>
            )}
            {ids.length === 0 && renglones.length > 0 && (
              <InlineAlert tone="warning" compact>
                Marca al menos un comparendo.
              </InlineAlert>
            )}
            <p className="text-muted-foreground">
              {porCorreo ? "Al enviarla, el organismo tiene" : "Generamos el PDF y tú lo radicas. Desde esa fecha el organismo tiene"} un plazo nuevo para responder {ids.length === 1 ? "por ese comparendo" : "por esos comparendos"}.
            </p>
            {parcial.estado === "error" && algunos && (
              <InlineAlert tone="error" compact action={<button type="button" className="text-sm font-semibold underline" onClick={parcial.recargar}>Reintentar</button>}>
                {parcial.error}
              </InlineAlert>
            )}
            {error && (
              <AvisoVisible>
                <InlineAlert tone="error" compact>
                  <span className="break-words">{error.mensaje}</span>
                </InlineAlert>
              </AvisoVisible>
            )}
          </div>
        )}
      </Modal>
      {viendo && (
        <VerDocumento
          titulo="Así llegaría la insistencia"
          descripcion="Es una vista previa: no se envía nada ni se reserva radicado."
          clave={`insistencia-previa:${carta.id}:${ids.join(",")}`}
          cargar={(signal) => cartasDp.vistaPreviaInsistencia(carta.id, { comparendoIds: ids }, signal)}
          zClassName="z-[110]"
          onCerrar={() => setViendo(false)}
        />
      )}
    </>
  );
}
