"use client";

import { useCallback, useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { Cargador, InlineAlert, ListaDefinicion, METRICAS_GRID_CLS, TarjetaMetrica, type ItemDefinicion } from "@flit/ui";
import { Button } from "@flit/ui/Button";
import { Icono } from "@flit/ui/Icono";
import { ArmarCartas } from "@/components/cartas/ArmarCartas";
import { AvisoDesactualizado } from "@/components/cartas/AvisoDesactualizado";
import { ComparendosCarta } from "@/components/cartas/ComparendosCarta";
import { AnularRadicacion, DescartarEnvio } from "@/components/cartas/PedirMotivo";
import { ANULAR_CLS, CorreosCarta, InsistenciasCarta } from "@/components/cartas/EnviosCarta";
import { InsistirCarta } from "@/components/cartas/InsistirCarta";
import { RadicarEnvio } from "@/components/cartas/RadicarEnvio";
import { accionReintento, ReintentarEnvio } from "@/components/cartas/ReintentarEnvio";
import { ResponderCarta } from "@/components/cartas/ResponderCarta";
import { VerDocumento } from "@/components/cartas/VerDocumento";
import { useSesion } from "@/components/ComparendosShell";
import { CorreosOrganismo } from "@/components/detalle/CorreosOrganismo";
import { Estado } from "@/components/detalle/EstadoTexto";
import { Encabezado } from "@/components/Pantalla";
import { useToast } from "@/components/Toast";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { apiDownload, ApiError } from "@/lib/api";
import { permisoDeEnvio, textoComparendos, textoValor } from "@/lib/armarCarta";
import type { CorreoOrganismo } from "@/lib/buzon";
import { cartasDp, type CartaDetalle, type Insistencia } from "@/lib/cartasDp";
import { avisosDeCarta, conPlazo, debeDescartarse, enCurso, insistenciaPendiente, respuestasDe, seInsiste, siguenEnInsistencia, sinPlazo, type AvisoCarta } from "@/lib/cartasVista";
import { ESTADO_CARTA, MEDIO_RADICACION } from "@/lib/etiquetas";
import { formatoFecha, formatoPesos } from "@/lib/format/date";
import { admiteRespuesta, seDescarta } from "@/lib/gestionCarta";
import { guardarBlob } from "@/lib/guardar-blob";
import { P } from "@/lib/nav";
import { tienePermiso } from "@/lib/sesion";
import { useCarga } from "@/lib/useCarga";
import { useSondeo } from "@/lib/useSondeo";
import { useUltimaBuena } from "@/lib/useUltimaBuena";

const TARJETA_CLS = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)]";
const ENLACE_CLS = "text-left font-semibold text-flit-brand-ink hover:underline";

/** `suelta`: por debajo de lg cada fila de su tabla ya es una tarjeta, y una dentro de otra no deja espacio para leer. */
function Seccion({ titulo, suelta = false, children }: { titulo: string; suelta?: boolean; children: ReactNode }) {
  return (
    <section aria-label={titulo} className={`${TARJETA_CLS} flex min-w-0 flex-col gap-3 p-4 ${suelta ? "max-lg:border-0 max-lg:bg-transparent max-lg:p-0" : ""}`}>
      <h2 className="m-0 text-base font-semibold">{titulo}</h2>
      {children}
    </section>
  );
}

/** El aviso de la descarga va en un mensaje flotante: aquí la cabecera tiene dos botones y uno debajo los correría de sitio. */
function DescargarCarta({ nombre, cargar }: { nombre: string; cargar: () => Promise<Blob> }) {
  const toast = useToast();
  const [ocupado, setOcupado] = useState(false);
  const descargar = async () => {
    setOcupado(true);
    try {
      guardarBlob(await cargar(), nombre);
      toast.show(`Descarga iniciada: ${nombre}`, "success");
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo descargar la carta. Revisa tu conexión e inténtalo de nuevo.", "error");
    } finally {
      setOcupado(false);
    }
  };
  return (
    <Button variant="navy" size="sm" onClick={() => void descargar()} cargando={ocupado} aria-label="Descargar PDF de la carta" className="shrink-0 rounded-full">
      {!ocupado && <Icono nombre="nube-bajar" className="h-3.5 w-3.5 shrink-0" />}
      Descargar PDF
    </Button>
  );
}

/** Un archivo de la carta (anexo, soporte) que se descarga al tocarlo. */
function Archivo({ id, nombre, children }: { id: string; nombre: string; children: ReactNode }) {
  const toast = useToast();
  return (
    <button type="button" className={`${ENLACE_CLS} min-h-6 break-words`} onClick={() => void apiDownload(`/archivos/${id}`, nombre).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo descargar.", "error"))}>
      {children}
    </button>
  );
}

function datosDe(d: CartaDetalle, conEmpresa: boolean, onAnular: (() => void) | null): ItemDefinicion[] {
  const { carta } = d;
  const porCorreo = carta.canal === "Correo";
  const correos = (lista: string[]) => (lista.length > 0 ? <span className="wrap-anywhere">{lista.join(", ")}</span> : null);
  return [
    ...(conEmpresa ? [{ termino: "Empresa", valor: carta.empresa }] : []),
    { termino: "Propietario", valor: [carta.propietarioNombre, carta.propietarioDocumento].filter(Boolean).join(" · ") },
    { termino: "Por dónde se radica", valor: MEDIO_RADICACION[carta.canal] ?? carta.canal },
    ...(porCorreo ? [{ termino: "Se envía a", valor: correos(d.correosDestino) }] : []),
    ...(d.correosCopia.length > 0 ? [{ termino: "Con copia a", valor: correos(d.correosCopia) }] : []),
    { termino: "Firma", valor: d.representante },
    {
      termino: porCorreo ? "Enviada el" : "Radicada el",
      valor: carta.fechaRadicacion && (
        <span className="flex flex-col items-start">
          {formatoFecha(carta.fechaRadicacion)}
          {onAnular && (
            <button type="button" className={ANULAR_CLS} onClick={onAnular}>
              Anular la radicación
            </button>
          )}
        </span>
      ),
      vacio: "Todavía no",
    },
    { termino: "Radicado del organismo", valor: d.radicadoOrganismo },
    ...(d.soporteRadicacionId ? [{ termino: "Soporte de radicación", valor: <Archivo id={d.soporteRadicacionId} nombre={`soporte-${carta.radicado}.pdf`}>Descargar el soporte</Archivo> }] : []),
    ...(d.tipologia ? [{ termino: "Escrito", valor: d.tipologia }] : []),
    ...(d.textoVersion ? [{ termino: "Texto usado", valor: d.textoVersion }] : []),
    ...(d.anexos.length > 0
      ? [{ termino: "Anexos", valor: <span className="flex flex-col items-start gap-1">{d.anexos.map((a) => <Archivo key={a.archivoId} id={a.archivoId} nombre={a.nombre}>{a.nombre}</Archivo>)}</span> }]
      : []),
    { termino: "Creada", valor: `${formatoFecha(carta.creadaEn)}${carta.envioAutomatico ? " · Envío automático" : ""}` },
  ];
}

/** La ficha de una carta: qué pasa con ella y qué sigue, sus comparendos, sus insistencias y sus correos. */
export function FichaCarta({ id, onCargada }: { id: string; onCargada?: (radicado: string) => void }) {
  const { sesion } = useSesion();
  const superAdmin = !!sesion?.usuario.esSuperAdmin;
  const carga = useCarga(`carta:${id}`, (signal) => cartasDp.detalle(id, signal));
  // Se refresca sola mientras sale: un tropiezo de la red no borra lo que ya se estaba leyendo.
  const { datos: d, desactualizada } = useUltimaBuena(`carta:${id}`, carga);
  const radicado = d?.carta.radicado;
  useEffect(() => {
    if (radicado) onCargada?.(radicado);
  }, [radicado, onCargada]);
  const { recargar } = carga;
  useSondeo(carga.estado !== "loading" && !!d && (enCurso(d.carta.estado) || d.insistencias.some((i) => enCurso(i.estado))), recargar, 5000);
  const [viendo, setViendo] = useState(false);
  const [reintentando, setReintentando] = useState(false);
  const [radicando, setRadicando] = useState(false);
  const [descartando, setDescartando] = useState(false);
  const [anulando, setAnulando] = useState(false);
  const [insistiendo, setInsistiendo] = useState(false);
  // Lo que se hace con una insistencia que no llegó: se guarda cuál, porque la ficha se refresca con el diálogo abierto.
  const [deInsistencia, setDeInsistencia] = useState<{ que: "reintentar" | "radicar" | "ver" | "descartar" | "anular"; i: Insistencia } | null>(null);
  // No se dejó descartar: puede haber llegado un correo después de abrir la ficha, y hay que mostrarlo.
  const [rechazos, setRechazos] = useState(0);
  // true = formulario en blanco; un correo = con el PDF que llegó al buzón.
  const [respondiendo, setRespondiendo] = useState<boolean | CorreoOrganismo>(false);
  const [correo, setCorreo] = useState<CorreoOrganismo | null>(null);
  // Al descartarla la carta se queda sin comparendos: se recuerdan para poder armar otra con los mismos.
  const [sueltos, setSueltos] = useState<string[]>([]);
  const [armando, setArmando] = useState(false);
  const cargarPdf = useCallback((signal?: AbortSignal) => cartasDp.documento(id, signal), [id]);

  if (!d)
    return carga.estado === "error" ? (
      <InlineAlert tone="error" title="No se pudo abrir la carta" action={<button type="button" className={controlCls(false)} onClick={recargar}>Reintentar</button>}>
        {carga.error}{" "}
        <Link href="/cartas" className="font-semibold underline">
          Ver todas las cartas
        </Link>
      </InlineAlert>
    ) : (
      <div className="flex flex-col items-center gap-2 py-16" role="status">
        <Cargador />
        <p className="text-sm text-muted-foreground">Cargando la carta…</p>
      </div>
    );

  const { carta } = d;
  const enviada = carta.estado === "Enviada";
  const respuestas = respuestasDe(carta);
  const limite = carta.limiteVigente;
  // El SuperAdmin solo mira: las cartas son de la empresa.
  const puede = (permiso: string) => !superAdmin && tienePermiso(sesion, permiso);
  const puedeResponder = enviada && puede(P.dpResponder) && d.comparendos.some(admiteRespuesta);
  const insistencia = insistenciaPendiente(d);
  const portal = d.enlacePortal && (
    <a href={d.enlacePortal} target="_blank" rel="noreferrer" className={controlCls(false)}>
      Abrir el portal
    </a>
  );
  const descartar = seDescarta(carta.estado) && puede(P.dpEnviar) && (
    <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={() => setDescartando(true)}>
      Descartar
    </button>
  );
  const descartarInsistencia = insistencia && seDescarta(insistencia.estado) && puede(P.dpEnviar) && (
    <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={() => setDeInsistencia({ que: "descartar", i: insistencia })}>
      Descartar
    </button>
  );
  const acciones: Partial<Record<AvisoCarta["id"], ReactNode>> = {
    fallida: (
      <>
        {puede(permisoDeEnvio(carta.total)) && !debeDescartarse(d) && (
          <button type="button" className={controlCls(false)} onClick={() => setReintentando(true)}>
            {accionReintento(carta.canal)}
          </button>
        )}
        {descartar}
      </>
    ),
    porRadicar: (
      <>
        {portal}
        {puede(P.dpEnviar) && (
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setRadicando(true)}>
            Ya la radiqué
          </button>
        )}
        {descartar}
      </>
    ),
    porRegistrar: puedeResponder && (
      <button type="button" className={controlCls(false)} onClick={() => setRespondiendo(correo ?? true)}>
        Registrar la respuesta
      </button>
    ),
    insistenciaFallida: (
      <>
        {insistencia?.reintentable && puede(permisoDeEnvio(insistencia.total)) && (
          <button type="button" className={controlCls(false)} onClick={() => setDeInsistencia({ que: "reintentar", i: insistencia })}>
            {accionReintento(insistencia.canal)}
          </button>
        )}
        {descartarInsistencia}
      </>
    ),
    insistenciaPorRadicar: (
      <>
        {portal}
        {/* El «Ver el PDF» de arriba es el de la carta: aquí se radica el de la insistencia. */}
        {insistencia?.documentoId && (
          <button type="button" className={controlCls(false)} onClick={() => setDeInsistencia({ que: "ver", i: insistencia })}>
            Ver el PDF de la insistencia
          </button>
        )}
        {insistencia && puede(P.dpEnviar) && (
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setDeInsistencia({ que: "radicar", i: insistencia })}>
            Ya la radiqué
          </button>
        )}
        {descartarInsistencia}
      </>
    ),
    insistenciaContestada: insistencia && puede(P.dpEnviar) && (
      <>
        {/* Pudo radicarse antes de que contestaran y faltar solo el registro. */}
        <button type="button" className={controlCls(false)} onClick={() => setDeInsistencia({ que: "radicar", i: insistencia })}>
          Ya la radiqué
        </button>
        {descartarInsistencia}
      </>
    ),
    vencida: seInsiste(carta) && puede(permisoDeEnvio(d.comparendos.filter(conPlazo).length)) && (
      <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setInsistiendo(true)}>
        Insistir
      </button>
    ),
    descartada: sueltos.length > 0 && puede(P.dpGenerar) && (
      <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setArmando(true)}>
        {sueltos.length === 1 ? "Armar otra con ese comparendo" : `Armar otra con esos ${textoComparendos(sueltos.length)}`}
      </button>
    ),
  };

  return (
    <div className="flex min-w-0 flex-col gap-4">
      <Encabezado
        titulo={carta.radicado}
        // Entero en un renglón, para que no se parta en el guion cuando los botones le quitan ancho.
        tituloClassName="max-lg:text-[1.625rem] sm:whitespace-nowrap"
        ilustracion="generacion-documental"
        descripcion={
          <span className="flex flex-col items-start gap-2">
            <span className="break-words font-semibold">{carta.organismo}</span>
            <Estado e={ESTADO_CARTA[carta.estado] ?? { texto: carta.estado, tono: "neutral" }} />
          </span>
        }
        acciones={
          <>
            {d.documentoId && (
              <>
                <Button variant="navy" size="sm" className="shrink-0 rounded-full" onClick={() => setViendo(true)}>
                  Ver el PDF
                </Button>
                <DescargarCarta nombre={`${carta.radicado}.pdf`} cargar={cargarPdf} />
              </>
            )}
            {/* Con una respuesta por registrar, el botón va en ese aviso. */}
            {puedeResponder && !carta.porConfirmar && (
              <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setRespondiendo(correo ?? true)}>
                Registrar respuesta
              </button>
            )}
          </>
        }
      />

      {desactualizada && <AvisoDesactualizado texto="No se pudo actualizar la carta: lo que ves puede haber cambiado." onActualizar={recargar} />}
      {avisosDeCarta(d).map((a) => (
        <InlineAlert key={a.id} tone={a.tono} title={a.titulo}>
          <span className="flex flex-col items-start gap-2 lg:flex-row lg:items-center lg:justify-between lg:gap-4">
            <span className="min-w-0 wrap-anywhere">{a.texto}</span>
            {acciones[a.id] && <span className="flex flex-wrap items-center gap-2 lg:shrink-0 lg:justify-end">{acciones[a.id]}</span>}
          </span>
        </InlineAlert>
      ))}

      <div className={METRICAS_GRID_CLS}>
        <TarjetaMetrica etiqueta="Comparendos" cifra={carta.total.toLocaleString("es-CO")} icono="comparendos" pie={enviada ? textoValor({ valor: carta.valorTotal, sinValor: carta.sinValor, total: carta.total }) : undefined} />
        {/* Antes de llegar al organismo no hay respuestas ni plazo que contar. */}
        {!enviada ? (
          <TarjetaMetrica
            etiqueta="Valor"
            cifra={carta.sinValor < carta.total ? formatoPesos(carta.valorTotal) : "—"}
            icono="pagos"
            pie={carta.sinValor === 0 ? undefined : carta.sinValor < carta.total ? `${textoComparendos(carta.sinValor)} sin valor` : "Sin valor en la fuente"}
          />
        ) : (
          <>
            <TarjetaMetrica
              etiqueta="Con respuesta"
              cifra={`${respuestas.contestados.toLocaleString("es-CO")} de ${carta.total.toLocaleString("es-CO")}`}
              icono="finalizados"
              pie={respuestas.detalle.join(" · ") || "El organismo no ha respondido"}
            />
            <TarjetaMetrica
              etiqueta="Plazo para responder"
              cifra={limite ? formatoFecha(limite) : "—"}
              icono="tiempo"
              pendiente={carta.plazoVencido}
              pie={sinPlazo(carta, d.comparendos) ?? (carta.plazoVencido ? "Vencido" : "Último día del organismo")}
            />
          </>
        )}
      </div>

      {/* Un correo asociado a una carta que falló o sigue por radicar impide descartarla: hay que verlo para poder quitarlo. */}
      {(enviada || seDescarta(carta.estado)) && (
        <CorreosOrganismo
          // Al registrar o anular una respuesta cambia cuáles correos siguen sin registrar.
          key={`${carta.porConfirmar}:${rechazos}:${d.comparendos.map((r) => r.soporteRespuestaId).join()}`}
          origen={{ tipo: "carta", id }}
          puedeRegistrar={puedeResponder}
          puedeDesasociar={puede(P.dpResponder)}
          soloSiHay={!enviada}
          onConfirmar={setRespondiendo}
          onConfirmable={setCorreo}
          onDesasociado={recargar}
        />
      )}
      {d.comparendos.length > 0 && (
        <Seccion suelta titulo={d.comparendos.length === 1 ? "El comparendo de la carta" : `Los ${textoComparendos(d.comparendos.length)} de la carta`}>
          <ComparendosCarta cartaId={id} comparendos={d.comparendos} argumentos={d.argumentos} enviada={enviada} />
        </Seccion>
      )}
      {d.insistencias.length > 0 && (
        <Seccion titulo="Insistencias">
          <InsistenciasCarta cartaId={id} insistencias={d.insistencias} onAnularRadicacion={puede(P.dpEnviar) ? (i) => setDeInsistencia({ que: "anular", i }) : undefined} />
        </Seccion>
      )}
      <Seccion titulo="Datos de la carta">
        <ListaDefinicion columnas={2} className="xl:grid-cols-3" items={datosDe(d, superAdmin, d.puedeAnularRadicacion && puede(P.dpEnviar) ? () => setAnulando(true) : null)} />
      </Seccion>
      {d.correos.length > 0 && (
        <Seccion titulo="Correos enviados al organismo">
          <CorreosCarta correos={d.correos} />
        </Seccion>
      )}

      {viendo && <VerDocumento titulo={`Carta ${carta.radicado}`} clave={`carta-pdf:${id}:${d.documentoId}`} cargar={cargarPdf} onCerrar={() => setViendo(false)} />}
      {reintentando && (
        <ReintentarEnvio que="carta" envio={carta} organismo={carta.organismo} correosAnteriores={d.correosDestino} reintentar={() => cartasDp.reintentar(id)} onHecho={recargar} onCerrar={() => setReintentando(false)} />
      )}
      {insistiendo && <InsistirCarta carta={carta} onHecho={recargar} onCerrar={() => setInsistiendo(false)} />}
      {deInsistencia?.que === "ver" && (
        <VerDocumento
          titulo={`Insistencia ${deInsistencia.i.radicado}`}
          clave={`insistencia-pdf:${deInsistencia.i.id}`}
          cargar={(signal) => cartasDp.documentoInsistencia(id, deInsistencia.i.id, signal)}
          onCerrar={() => setDeInsistencia(null)}
        />
      )}
      {deInsistencia?.que === "reintentar" && (
        <ReintentarEnvio
          que="insistencia"
          envio={deInsistencia.i}
          organismo={carta.organismo}
          siguen={siguenEnInsistencia(d, deInsistencia.i)}
          reintentar={() => cartasDp.reintentarInsistencia(id, deInsistencia.i.id)}
          onHecho={recargar}
          onCerrar={() => setDeInsistencia(null)}
        />
      )}
      {deInsistencia?.que === "descartar" && (
        <DescartarEnvio
          que="insistencia"
          envio={deInsistencia.i}
          quedaPorQuien={carta.limiteVigente !== null}
          descartar={(motivo) => cartasDp.descartarInsistencia(id, deInsistencia.i.id, motivo)}
          onHecho={recargar}
          onCerrar={() => setDeInsistencia(null)}
        />
      )}
      {deInsistencia?.que === "anular" && (
        <AnularRadicacion radicado={deInsistencia.i.radicado} anular={(motivo) => cartasDp.anularRadicacionInsistencia(id, deInsistencia.i.id, motivo)} onHecho={recargar} onCerrar={() => setDeInsistencia(null)} />
      )}
      {anulando && (
        <AnularRadicacion
          radicado={carta.radicado}
          anular={(motivo) => cartasDp.anularRadicacion(id, motivo)}
          onHecho={(anulada) => {
            // Puede haberlo impedido un correo del organismo que llegó después de abrir la ficha.
            if (!anulada) setRechazos((n) => n + 1);
            recargar();
          }}
          onCerrar={() => setAnulando(false)}
        />
      )}
      {deInsistencia?.que === "radicar" && (
        <RadicarEnvio
          envio={deInsistencia.i}
          organismo={carta.organismo}
          radicar={(datos) => cartasDp.radicarInsistencia(id, deInsistencia.i.id, datos)}
          onHecho={recargar}
          onCerrar={() => setDeInsistencia(null)}
        />
      )}
      {radicando && (
        <RadicarEnvio envio={carta} organismo={carta.organismo} radicar={(datos) => cartasDp.radicar(id, datos)} onHecho={recargar} onCerrar={() => setRadicando(false)} />
      )}
      {descartando && (
        <DescartarEnvio
          que="carta"
          envio={carta}
          descartar={(motivo) => cartasDp.descartar(id, motivo)}
          onHecho={(descartada) => {
            if (descartada) setSueltos(d.comparendos.map((r) => r.comparendoId));
            else setRechazos((n) => n + 1);
            recargar();
          }}
          onCerrar={() => setDescartando(false)}
        />
      )}
      {respondiendo && <ResponderCarta d={d} correo={respondiendo === true ? undefined : respondiendo} onHecho={recargar} onCerrar={() => setRespondiendo(false)} />}
      {armando && (
        <ArmarCartas
          comparendoIds={sueltos}
          onCerrar={(creadas) => {
            setArmando(false);
            if (creadas) setSueltos([]);
          }}
        />
      )}
    </div>
  );
}
