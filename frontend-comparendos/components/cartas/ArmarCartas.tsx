"use client";

import Link from "next/link";
import { useState } from "react";
import { Cargador, InlineAlert, Modal } from "@flit/ui";
import { ListaBloqueos } from "@/components/cartas/ListaBloqueos";
import { ListaFuera } from "@/components/cartas/ListaFuera";
import { TarjetaCartaPreparada } from "@/components/cartas/TarjetaCartaPreparada";
import { VistaPreviaCarta } from "@/components/cartas/VistaPreviaCarta";
import { useSesion } from "@/components/ComparendosShell";
import { Chip } from "@/components/ui/Chip";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { accionEnvio, bloqueosComunes, crearClaveDeSolicitud, MAXIMO_SELECCION, permisoDeEnvio, resumirEnvio, textoCartas, textoComparendos, textoValor } from "@/lib/armarCarta";
import { cartasDp, type CartaPreparada, type EnvioCartas } from "@/lib/cartasDp";
import { ESTADO_CARTA } from "@/lib/etiquetas";
import { tienePermiso } from "@/lib/sesion";
import { useCarga } from "@/lib/useCarga";

/**
 * Armar la carta (S4.1): con qué comparendos sale cada una, quién queda por fuera y por qué, cómo llegaría y el envío. Se
 * usa desde la selección de la bandeja y desde el detalle. Va en un modal para no perder lo elegido.
 */
export function ArmarCartas({ comparendoIds, tipologia, zClassName = "z-[100]", zEncima = "z-[110]", onCerrar }: {
  comparendoIds: string[];
  /** Un escrito a mano (audiencia, notificación o acto), de un solo comparendo. */
  tipologia?: { id: string; nombre: string };
  zClassName?: string;
  /** Para la vista previa y la confirmación, que van sobre este modal. */
  zEncima?: string;
  /** `true` si se crearon cartas: quien llama vuelve a pedir sus datos. */
  onCerrar: (creadas: boolean) => void;
}) {
  const { sesion } = useSesion();
  const demasiados = comparendoIds.length > MAXIMO_SELECCION;
  const tipologiaId = tipologia?.id ?? null;
  const preparacion = useCarga(demasiados ? null : `cartas-preparar:${tipologiaId}:${comparendoIds.join(",")}`, (signal) => cartasDp.preparar({ comparendoIds, tipologiaId }, signal));
  // Se guarda lo que se quitó, no lo elegido: al volver a revisar, una carta nueva entra marcada.
  const [quitadas, setQuitadas] = useState<ReadonlySet<string>>(new Set());
  const [viendo, setViendo] = useState<CartaPreparada | null>(null);
  const [confirmando, setConfirmando] = useState(false);
  const [resultado, setResultado] = useState<{ envio: EnvioCartas; porRadicar: number } | null>(null);
  const [claveDeSolicitud] = useState(() => crearClaveDeSolicitud());

  const revisando = preparacion.estado === "loading";
  const cartas = preparacion.datos?.cartas ?? [];
  const fuera = preparacion.datos?.fuera ?? [];
  const comunes = bloqueosComunes(cartas);
  const elegidas = cartas.filter((c) => c.bloqueos.length === 0 && !quitadas.has(c.clave));
  const resumen = resumirEnvio(elegidas);
  const puedeEnviar = tienePermiso(sesion, permisoDeEnvio(resumen.comparendos));
  const cerrar = () => onCerrar(resultado !== null);

  // Solo viajan los comparendos de las cartas elegidas: lo que vuelva en `fuera` es lo que cambió desde la revisión.
  const enviar = async () => {
    const claves = elegidas.map((c) => c.clave);
    const envio = await cartasDp.enviar({
      claveSolicitud: claveDeSolicitud(claves),
      comparendoIds: elegidas.flatMap((c) => c.comparendos.map((r) => r.comparendoId)),
      claves,
      tipologiaId,
    });
    setConfirmando(false);
    setResultado({ envio, porRadicar: resumen.porRadicar });
  };

  if (resultado) return <Resultado {...resultado} zClassName={zClassName} onCerrar={cerrar} />;

  return (
    <>
      <Modal
        icono="radicacion"
        open
        onClose={cerrar}
        size="xl"
        zClassName={zClassName}
        title={tipologia ? tipologia.nombre : comparendoIds.length === 1 ? "Armar la carta" : "Armar cartas a organismos"}
        description={
          comparendoIds.length === 1
            ? "Revisa con qué sale antes de enviarla."
            : `${textoComparendos(comparendoIds.length)}. Cada carta reúne los de un mismo propietario ante un mismo organismo.`
        }
        footer={
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <p className="text-sm text-muted-foreground" aria-live="polite">
              {elegidas.length > 0 && !revisando && (
                <>
                  <span className="font-semibold text-foreground">{textoCartas(resumen.cartas)}</span> con {textoComparendos(resumen.comparendos)} · {textoValor({ valor: resumen.valor, sinValor: resumen.sinValor, total: resumen.comparendos })}
                  {!puedeEnviar && ". Tu rol puede revisarlas, pero no enviarlas."}
                </>
              )}
            </p>
            <div className="flex shrink-0 justify-end gap-2">
              <button type="button" className={controlCls(false)} onClick={cerrar}>
                Cancelar
              </button>
              {puedeEnviar && (
                <button type="button" className={BOTON_PRIMARIO_CLS} disabled={revisando || elegidas.length === 0} onClick={() => setConfirmando(true)}>
                  {elegidas.length === 0 ? "Enviar" : accionEnvio(resumen)}
                </button>
              )}
            </div>
          </div>
        }
      >
        <div className="flex min-w-0 flex-col gap-4">
          {demasiados && (
            <InlineAlert tone="warning">
              Elegiste {textoComparendos(comparendoIds.length)}. Se pueden armar hasta {MAXIMO_SELECCION.toLocaleString("es-CO")} a la vez: quita algunos y vuelve a intentar.
            </InlineAlert>
          )}
          {revisando && (
            <div className="flex flex-col items-center gap-2 py-10" role="status">
              <Cargador />
              <p className="text-sm text-muted-foreground">{tipologia ? "Revisando el comparendo…" : `Revisando qué se puede alegar en ${comparendoIds.length === 1 ? "el comparendo" : "cada comparendo"}…`}</p>
            </div>
          )}
          {preparacion.estado === "error" && (
            <InlineAlert tone="error" title="No se pudo armar la carta" action={<button type="button" className="text-sm font-semibold underline" onClick={preparacion.recargar}>Reintentar</button>}>
              {preparacion.error}
            </InlineAlert>
          )}
          {preparacion.estado === "ready" && preparacion.datos && (
            <>
              {cartas.length === 0 && (
                <InlineAlert tone="info" title="No sale ninguna carta">
                  {comparendoIds.length === 1 ? fuera[0]?.motivo : "Ninguno de los comparendos que elegiste puede ir en una carta hoy. Abajo está el motivo de cada uno."}
                </InlineAlert>
              )}
              <ListaBloqueos titulo="Ninguna carta puede salir todavía" bloqueos={comunes} onRevisar={preparacion.recargar} />
              {cartas.length > 0 && (
                <ul className="flex min-w-0 flex-col gap-3" aria-label="Cartas que saldrían">
                  {cartas.map((c) => (
                    <TarjetaCartaPreparada
                      key={c.clave}
                      carta={c}
                      elegible={cartas.length > 1}
                      incluida={!quitadas.has(c.clave)}
                      onIncluir={(incluir) =>
                        setQuitadas((antes) => {
                          const nuevas = new Set(antes);
                          if (incluir) nuevas.delete(c.clave);
                          else nuevas.add(c.clave);
                          return nuevas;
                        })
                      }
                      bloqueosDeTodas={comunes}
                      onVer={() => setViendo(c)}
                      onRevisar={preparacion.recargar}
                    />
                  ))}
                </ul>
              )}
              {comparendoIds.length > 1 && <ListaFuera titulo={`Quedan por fuera (${fuera.length.toLocaleString("es-CO")})`} fuera={fuera} />}
            </>
          )}
        </div>
      </Modal>
      {viendo && (
        <VistaPreviaCarta
          carta={viendo}
          pedido={{ comparendoIds: viendo.comparendos.map((c) => c.comparendoId), clave: viendo.clave, tipologiaId }}
          zClassName={zEncima}
          onCerrar={() => setViendo(null)}
        />
      )}
      {confirmando && (
        <Confirmar
          cartas={elegidas}
          zClassName={zEncima}
          onEnviar={enviar}
          onRevisar={() => {
            setConfirmando(false);
            preparacion.recargar();
          }}
          onCerrar={() => setConfirmando(false)}
        />
      )}
    </>
  );
}

/** El último paso antes de algo que no se deshace: dice qué sale, qué queda por radicar y qué implica. */
function Confirmar({ cartas, zClassName, onEnviar, onRevisar, onCerrar }: {
  cartas: CartaPreparada[];
  zClassName: string;
  onEnviar: () => Promise<void>;
  onRevisar: () => void;
  onCerrar: () => void;
}) {
  const [ocupado, setOcupado] = useState(false);
  const [error, setError] = useState<{ mensaje: string; cambio: boolean; disponible: boolean } | null>(null);
  const r = resumirEnvio(cartas);
  const accion = accionEnvio(r);
  const enviar = async () => {
    setOcupado(true);
    setError(null);
    try {
      await onEnviar();
    } catch (e) {
      const estado = e instanceof ApiError ? e.status : 0;
      setError({
        // Sin respuesta del servidor no se sabe si alcanzó a crearlas; la clave de la solicitud evita el doble envío.
        mensaje: e instanceof ApiError ? e.message : "Se perdió la conexión. Puedes intentar de nuevo: las cartas no se envían dos veces.",
        cambio: estado === 409 || estado === 422,
        disponible: estado !== 501,
      });
      setOcupado(false);
    }
  };
  return (
    <Modal
      icono="radicacion"
      open
      onClose={onCerrar}
      busy={ocupado}
      zClassName={zClassName}
      title={r.porCorreo > 0 && r.porRadicar > 0 ? `¿Crear estas ${textoCartas(r.cartas)}?` : `¿${accion}?`}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Volver
          </button>
          {error?.cambio ? (
            <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onRevisar}>
              Revisar de nuevo
            </button>
          ) : (
            <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || error?.disponible === false} onClick={enviar}>
              {ocupado ? "Creando las cartas…" : accion}
            </button>
          )}
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        {r.porCorreo > 0 && (
          <p>
            {r.porCorreo === 1 ? "Una carta sale" : `${textoCartas(r.porCorreo)} salen`} por correo a{" "}
            {r.cartas === 1 ? <span className="break-all font-semibold">{cartas[0].correosDestino.join(", ")}</span> : r.porCorreo === 1 ? "su organismo" : "sus organismos"}.
          </p>
        )}
        {r.porRadicar > 0 && (
          <p>{r.porRadicar === 1 ? "Una carta queda" : `${textoCartas(r.porRadicar)} quedan`} por radicar: generamos el PDF y tú lo radicas por el medio que recibe el organismo.</p>
        )}
        <p>
          Cada comparendo admite un solo derecho de petición. Después de este paso no podrás armar otro para {r.comparendos === 1 ? "este comparendo" : `estos ${textoComparendos(r.comparendos)}`}.
        </p>
        {error && (
          <AvisoVisible>
            <InlineAlert tone={error.disponible ? "error" : "info"} compact>
              {error.mensaje}
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
    </Modal>
  );
}

/** Lo que quedó creado. El PDF y el correo salen después, en segundo plano: no dice «enviadas». */
function Resultado({ envio, porRadicar, zClassName, onCerrar }: { envio: EnvioCartas; porRadicar: number; zClassName: string; onCerrar: () => void }) {
  const n = envio.cartas.length;
  return (
    <Modal
      icono="radicacion"
      open
      onClose={onCerrar}
      size="lg"
      zClassName={zClassName}
      title={n === 0 ? "No se creó ninguna carta" : n === 1 ? "La carta quedó creada" : `Quedaron creadas ${textoCartas(n)}`}
      description={n > 0 ? "Estamos preparando los PDF. En cada carta puedes ver cuándo sale." : undefined}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          {n > 1 && (
            <Link href="/cartas" className={controlCls(false)}>
              Ver todas las cartas
            </Link>
          )}
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onCerrar}>
            Listo
          </button>
        </div>
      }
    >
      <div className="flex min-w-0 flex-col gap-4">
        {porRadicar > 0 && n > 0 && (
          <InlineAlert tone="warning" compact vivo={false}>
            {porRadicar === 1 ? "Una queda" : `${porRadicar.toLocaleString("es-CO")} quedan`} por radicar: ábrela cuando el PDF esté listo, radícala y registra el número que te dé el organismo.
          </InlineAlert>
        )}
        {n > 0 && (
          <ul className="flex max-h-80 flex-col divide-y divide-border overflow-y-auto rounded-[9px] border border-border">
            {envio.cartas.map((c) => (
              <li key={c.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 px-3 py-2 text-sm">
                <Link href={`/cartas/${c.id}`} className="break-all font-mono font-semibold text-flit-brand-ink hover:underline">
                  {c.radicado}
                </Link>
                <span className="flex flex-wrap items-center gap-x-3 gap-y-1">
                  <span className="whitespace-nowrap text-muted-foreground">{textoComparendos(c.total)}</span>
                  <Chip e={ESTADO_CARTA[c.estado] ?? { texto: c.estado, tono: "neutral" }} />
                </span>
              </li>
            ))}
          </ul>
        )}
        <ListaFuera titulo="Cambiaron mientras revisabas y no salieron" fuera={envio.fuera} />
      </div>
    </Modal>
  );
}
