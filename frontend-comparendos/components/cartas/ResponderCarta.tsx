"use client";

import { useState } from "react";
import { InlineAlert, Modal, Pagination } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { SearchInput } from "@/components/SearchInput";
import { useToast } from "@/components/Toast";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { SelectorArchivo } from "@/components/ui/SelectorArchivo";
import { apiDownload, ApiError } from "@/lib/api";
import { textoComparendos } from "@/lib/armarCarta";
import type { CorreoOrganismo } from "@/lib/buzon";
import { cartasDp, type CartaDetalle } from "@/lib/cartasDp";
import { SENTIDOS_RESPUESTA, type SentidoRespuesta } from "@/lib/dp";
import { resultadoDp } from "@/lib/etiquetas";
import { diaColombia } from "@/lib/format/date";
import {
  admiteRespuesta, buscarRenglones, erroresRespuestaCarta, marcar, marcasIniciales, respuestasMarcadas, resumenMarcas, type FormRespuestaCarta, type Marcas,
} from "@/lib/gestionCarta";

const POR_PAGINA = 10;
const OTRO_PDF = "otro";

/**
 * Lo que respondió el organismo, comparendo por comparendo: un solo documento puede dar la razón en unos y no en otros. Con
 * `correo` se propone el PDF que llegó al buzón, y se puede subir otro. Lo que no se marca sigue esperando.
 */
export function ResponderCarta({ d, correo, onHecho, onCerrar }: { d: CartaDetalle; correo?: CorreoOrganismo; onHecho: () => void; onCerrar: () => void }) {
  const toast = useToast();
  const { carta } = d;
  const hoy = diaColombia();
  const desde = carta.fechaRadicacion?.slice(0, 10) ?? null;
  const renglones = d.comparendos.filter(admiteRespuesta);
  const uno = renglones.length === 1 ? renglones[0] : null;
  // Lo que se propone sale del correo solo mientras el PDF también sea el suyo.
  const fechaPropuesta = (delCorreo: boolean) => (delCorreo && correo ? diaColombia(correo.recibidoEn) : hoy);
  const marcasPropuestas = (delCorreo: boolean) => marcasIniciales(renglones, delCorreo ? correo?.sentidoSugerido : null);
  const [archivoId, setArchivoId] = useState(correo?.adjuntos[0]?.archivoId ?? OTRO_PDF);
  const adjunto = correo?.adjuntos.find((a) => a.archivoId === archivoId);
  const [f, setF] = useState<FormRespuestaCarta>({ radicadoOt: "", fecha: fechaPropuesta(!!adjunto), archivo: null });
  const [marcas, setMarcas] = useState<Marcas>(() => marcasPropuestas(!!adjunto));
  const [buscar, setBuscar] = useState("");
  const [pagina, setPagina] = useState(1);
  const [ocupado, setOcupado] = useState(false);
  const [intentos, setIntentos] = useState(0);
  const [error, setError] = useState<{ mensaje: string; otraVez: boolean } | null>(null);
  const [saliendo, setSaliendo] = useState(false);

  const respuestas = respuestasMarcadas(renglones, marcas);
  const errores = erroresRespuestaCarta(f, respuestas.length, desde, hoy, !!adjunto);
  const { encontrados, faltan, repetidos } = buscarRenglones(renglones, buscar, d.comparendos);
  const paginas = Math.max(1, Math.ceil(encontrados.length / POR_PAGINA));
  const actual = Math.min(pagina, paginas);
  const visibles = encontrados.slice((actual - 1) * POR_PAGINA, actual * POR_PAGINA);
  const poner = (ids: string[], s: SentidoRespuesta | null) => setMarcas((m) => marcar(m, ids, s));
  const sinTocar = (m: Marcas, delCorreo: boolean) => JSON.stringify(m) === JSON.stringify(marcasPropuestas(delCorreo));

  const elegirPdf = (id: string) => {
    const [era, es] = [!!adjunto, id !== OTRO_PDF];
    setArchivoId(id);
    if (era === es) return;
    if (f.fecha === fechaPropuesta(era)) setF({ ...f, fecha: fechaPropuesta(es) });
    if (sinTocar(marcas, era)) setMarcas(marcasPropuestas(es));
  };

  // Escape, la X y el clic fuera también pasan por aquí. Si se perdió la conexión, el aviso pide cerrar: no se pregunta.
  const cerrar = () => (respuestas.length > 0 && !sinTocar(marcas, !!adjunto) && error?.otraVez !== false ? setSaliendo(true) : onCerrar());

  const guardar = async () => {
    setIntentos((n) => n + 1);
    if (errores.length > 0) return;
    setOcupado(true);
    setError(null);
    try {
      if (correo && adjunto) await cartasDp.responderDesdeCorreo(carta.id, { correoId: correo.id, archivoId, radicadoOt: f.radicadoOt.trim(), fecha: f.fecha, renglones: respuestas });
      else await cartasDp.responder(carta.id, { ...f, renglones: respuestas });
      toast.show(`Respuesta registrada para ${textoComparendos(respuestas.length)}.`, "success");
      onHecho();
      onCerrar();
    } catch (e) {
      setError(e instanceof ApiError ? { mensaje: e.message, otraVez: true } : { mensaje: "Se perdió la conexión. Cierra y mira si la respuesta quedó registrada antes de intentar de nuevo.", otraVez: false });
      onHecho();
    } finally {
      setOcupado(false);
    }
  };

  return (
    <>
    <Modal
      icono="log-mensajes"
      open
      onClose={cerrar}
      busy={ocupado}
      size={uno ? "lg" : "2xl"}
      title="Respuesta del organismo"
      description={<>{carta.organismo} · carta <span className="whitespace-nowrap">{carta.radicado}</span></>}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <p className="min-w-0 flex-[1_1_16rem] text-sm" role="status">
            {uno && respuestas.length === 0 ? "" : resumenMarcas(renglones, marcas)}
          </p>
          <button type="button" className={controlCls(false)} onClick={cerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={guardar} disabled={ocupado || error?.otraVez === false}>
            {ocupado ? "Guardando…" : "Registrar respuesta"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-4">
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <label className={ETIQUETA_CLS}>
            Radicado de la respuesta
            <input className={INPUT_CLS} value={f.radicadoOt} maxLength={60} autoComplete="off" onChange={(e) => setF({ ...f, radicadoOt: e.target.value })} />
          </label>
          <label className={ETIQUETA_CLS}>
            Fecha de la respuesta
            <input className={FECHA_CLS} type="date" min={desde ?? undefined} max={hoy} value={f.fecha} onChange={(e) => setF({ ...f, fecha: e.target.value })} />
          </label>
          <div className={`${ETIQUETA_CLS} sm:col-span-2`}>
            {correo ? (
              <label className="flex flex-col gap-1">
                PDF de la respuesta
                <select className={INPUT_CLS} value={archivoId} onChange={(e) => elegirPdf(e.target.value)}>
                  {correo.adjuntos.map((a) => (
                    <option key={a.archivoId} value={a.archivoId}>
                      {a.nombre} (del correo)
                    </option>
                  ))}
                  <option value={OTRO_PDF}>Subir otro PDF</option>
                </select>
              </label>
            ) : (
              "PDF de la respuesta"
            )}
            {!adjunto && <SelectorArchivo archivo={f.archivo} accept="application/pdf" texto="Elegir PDF" onCambio={(archivo) => setF({ ...f, archivo })} />}
            {adjunto && (
              // Se lee mientras se marca: baja aparte para no tapar el formulario.
              <button
                type="button"
                className="inline-flex min-h-9 items-center gap-1.5 self-start text-left text-sm font-semibold text-flit-brand-ink hover:underline"
                onClick={() => void apiDownload(`/archivos/${adjunto.archivoId}`, adjunto.nombre).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo descargar.", "error"))}
              >
                <Icono nombre="nube-bajar" className="h-4 w-4 shrink-0" />
                <span>Descargar para leerlo</span>
              </button>
            )}
          </div>
        </div>

        {uno ? (
          <fieldset className="flex flex-col gap-1">
            <legend className="mb-1 text-sm font-semibold">Qué respondió del comparendo {uno.numero}</legend>
            {SENTIDOS_RESPUESTA.map((s) => (
              <label key={s.valor} className="flex min-h-9 cursor-pointer items-center gap-2 text-sm">
                <input type="radio" name="sentido" className="h-4 w-4" checked={marcas[uno.comparendoId] === s.valor} onChange={() => poner([uno.comparendoId], s.valor)} />
                {s.texto}
              </label>
            ))}
          </fieldset>
        ) : (
          <section aria-label="Qué respondió de cada comparendo" className="flex min-w-0 flex-col gap-3">
            <h3 className="m-0 text-sm font-semibold">Qué respondió de cada comparendo</h3>
            <SearchInput
              value={buscar}
              onChange={(v) => {
                setBuscar(v);
                setPagina(1);
              }}
              label="Buscar comparendos de la carta"
              placeholder="Busca o pega varios números o placas"
              className="w-full"
            />
            {faltan.length > 0 && (
              <InlineAlert tone="warning" compact>
                <span className="wrap-anywhere">
                  {faltan.length} no {faltan.length === 1 ? "está" : "están"} por responder en esta carta: {faltan.join(", ")}.
                </span>
              </InlineAlert>
            )}
            {repetidos.length > 0 && (
              <InlineAlert tone="warning" compact>
                <span className="wrap-anywhere">
                  Más de un comparendo de esta carta termina en {new Intl.ListFormat("es", { type: "disjunction" }).format(repetidos)}. No se eligió ninguno: escribe el número completo.
                </span>
              </InlineAlert>
            )}
            {encontrados.length === 0 ? (
              <p className="text-sm text-muted-foreground">Ningún comparendo por responder coincide con la búsqueda.</p>
            ) : (
              <>
                <div role="group" aria-label={`Marcar ${textoComparendos(encontrados.length)} a la vez`} className="flex flex-wrap items-center gap-2">
                  <span className="text-sm">{encontrados.length === renglones.length ? `Marcar los ${renglones.length} como` : `Marcar ${encontrados.length === 1 ? "el encontrado" : `los ${encontrados.length} encontrados`} como`}</span>
                  {SENTIDOS_RESPUESTA.map((s) => (
                    <button key={s.valor} type="button" className={controlCls(false)} onClick={() => poner(encontrados.map((r) => r.comparendoId), s.valor)}>
                      {s.texto}
                    </button>
                  ))}
                  {encontrados.some((r) => marcas[r.comparendoId]) && (
                    <button type="button" className="min-h-9 px-1 text-sm font-semibold text-flit-brand-ink hover:underline" onClick={() => poner(encontrados.map((r) => r.comparendoId), null)}>
                      Quitar marcas
                    </button>
                  )}
                </div>
                <ul className="m-0 flex list-none flex-col divide-y divide-border rounded-[9px] border border-[color:var(--di-border)] p-0">
                  {visibles.map((r) => (
                    <li key={r.comparendoId} className="flex flex-col gap-2 px-3 py-2 sm:flex-row sm:items-center sm:justify-between">
                      <span className="flex min-w-0 flex-col">
                        <span className="wrap-anywhere font-mono text-sm font-semibold">{r.numero}</span>
                        <span className="text-xs text-muted-foreground">{[r.placa, r.sentido && resultadoDp(r.sentido).texto].filter(Boolean).join(" · ")}</span>
                      </span>
                      <select
                        className={`${INPUT_CLS} sm:w-60 sm:shrink-0`}
                        aria-label={`Respuesta para ${r.numero}`}
                        value={marcas[r.comparendoId] ?? ""}
                        onChange={(e) => poner([r.comparendoId], (e.target.value || null) as SentidoRespuesta | null)}
                      >
                        <option value="">{r.sentido === "FavorablePorConfirmar" ? "Sigue por confirmar" : r.respuestaAutomatica ? "Sigue como está" : "Sigue esperando"}</option>
                        {SENTIDOS_RESPUESTA.map((s) => (
                          <option key={s.valor} value={s.valor}>
                            {s.texto}
                          </option>
                        ))}
                      </select>
                    </li>
                  ))}
                </ul>
                {paginas > 1 && <Pagination page={actual} pageSize={POR_PAGINA} totalCount={encontrados.length} onPageChange={setPagina} />}
              </>
            )}
          </section>
        )}

        <p className="text-xs text-muted-foreground">
          «Sin respuesta de fondo» es cuando contestaron sin resolver: el comparendo sigue esperando y luego puedes insistir. Favorable y desfavorable no se pueden modificar después.
          {adjunto && correo?.sentidoSugerido && ` La lectura automática del correo sugiere «${resultadoDp(correo.sentidoSugerido).texto}»: confírmalo con el PDF.`}
        </p>
        {intentos > 0 && errores.length > 0 && (
          <AvisoVisible vez={intentos}>
            <InlineAlert tone="warning" compact>
              {errores.join(" ")}
            </InlineAlert>
          </AvisoVisible>
        )}
        {error && (
          <AvisoVisible>
            <InlineAlert tone="error" compact>
              <span className="break-words">{error.mensaje}</span>
            </InlineAlert>
          </AvisoVisible>
        )}
      </div>
    </Modal>
    {saliendo && (
      <Modal
        icono="alerta"
        open
        onClose={() => setSaliendo(false)}
        size="sm"
        title="¿Cerrar sin registrar?"
        footer={
          <div className="flex flex-wrap justify-end gap-2">
            <button type="button" className={BOTON_CONTORNO_PELIGRO_CLS} onClick={onCerrar}>
              Cerrar sin registrar
            </button>
            <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => setSaliendo(false)}>
              Seguir marcando
            </button>
          </div>
        }
      >
        <p className="text-sm">Se pierde lo que marcaste en {textoComparendos(respuestas.length)}.</p>
      </Modal>
    )}
    </>
  );
}
