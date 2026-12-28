"use client";

import { useEffect, useRef, useState, type ReactNode } from "react";
import { EstadoVacio, InlineAlert, StatusBadge, VehicleLoader } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { useSesion } from "@/components/ComparendosShell";
import { Confirmar } from "@/components/membrete/Confirmar";
import { EditorMembrete } from "@/components/membrete/EditorMembrete";
import { mensajeDe, noSeDescarto } from "@/components/membrete/reglas";
import { VerVersion, VistaPrevia } from "@/components/membrete/VistaPrevia";
import { useToast } from "@/components/Toast";
import { BOTON_CONTORNO_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { formatoFecha } from "@/lib/format/date";
import { membrete, type EstadoMembrete, type Membrete } from "@/lib/membrete";
import { useCarga } from "@/lib/useCarga";

const TARJETA_CLS = "flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 md:p-5";

function Titulo({ children, detalle, acciones }: { children: ReactNode; detalle?: ReactNode; acciones?: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
      <div className="flex min-w-0 flex-col gap-1">
        <h2 className="flex flex-wrap items-center gap-2 text-base font-semibold">{children}</h2>
        {detalle && <p className="wrap-anywhere text-sm text-muted-foreground">{detalle}</p>}
      </div>
      {acciones && <div className="flex shrink-0 flex-wrap gap-2">{acciones}</div>}
    </div>
  );
}

const publicada = (m: Membrete) => `Publicada el ${formatoFecha(m.publicadoEn)}${m.publicadoPor ? ` por ${m.publicadoPor}` : ""}.`;

/** Lo que sale hoy, el borrador y las versiones anteriores del membrete de una empresa. */
export function MembreteEmpresa({ empresa }: { empresa: string | null }) {
  const toast = useToast();
  const { sesion } = useSesion();
  const esSuper = !!sesion?.usuario.esSuperAdmin;
  const carga = useCarga(esSuper && !empresa ? null : `membrete:${empresa ?? "propia"}`, (signal) => membrete.estado(empresa ?? undefined, signal));
  // Lo que respondió la última acción: evita volver a cargar toda la página y perder lo escrito.
  const [cambiado, setCambiado] = useState<EstadoMembrete | null>(null);
  const [viendo, setViendo] = useState<Membrete | null>(null);
  const [preguntando, setPreguntando] = useState<"retirar" | "descartar" | null>(null);
  const [creando, setCreando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Crear, publicar, retirar y descartar quitan el botón que se tocó: el foco va al inicio, donde se ve qué cambió.
  const inicio = useRef<HTMLDivElement>(null);
  const [pasos, setPasos] = useState(0);
  const listo = cambiado !== null || carga.estado === "ready";
  useEffect(() => {
    if (pasos > 0 && listo) inicio.current?.focus();
  }, [pasos, listo]);
  const pasarA = (e: EstadoMembrete, mensaje?: string) => {
    setCambiado(e);
    setError(null);
    setPreguntando(null);
    setPasos((n) => n + 1);
    if (mensaje) toast.show(mensaje, "success");
  };

  if (esSuper && !empresa) return <EstadoVacio titulo="Elige una empresa" mensaje="Selecciona una empresa para ver con qué membrete salen sus documentos y correos." />;
  const estado = cambiado ?? (carga.estado === "ready" ? carga.datos : null);
  if (!estado)
    return carga.estado === "error" ? (
      <InlineAlert tone="error" title="No se pudo cargar el membrete" action={<button type="button" className={controlCls(false)} onClick={carga.recargar}>Reintentar</button>}>
        {carga.error}
      </InlineAlert>
    ) : (
      <VehicleLoader label="Cargando el membrete…" />
    );

  const { publicado, borrador, esRenting, puedeEditar } = estado;
  const anteriores = estado.historial.filter((m) => m.id !== publicado?.id);
  const recargar = () => {
    setCambiado(null);
    setPreguntando(null);
    setPasos((n) => n + 1);
    carga.recargar();
  };
  const crear = async () => {
    setCreando(true);
    setError(null);
    try {
      pasarA({ ...estado, borrador: await membrete.crearBorrador() });
    } catch (e) {
      setError(mensajeDe(e));
      // Otra persona lo creó antes: se muestra el suyo.
      if (e instanceof ApiError && e.status === 409) recargar();
    } finally {
      setCreando(false);
    }
  };
  const botonCrear = (texto: string) => (
    <button key="crear" type="button" className={`${BOTON_PRIMARIO_CLS} max-sm:h-11`} disabled={creando} onClick={crear}>
      {creando ? "Un momento…" : texto}
    </button>
  );
  const ver = (m: Membrete, texto = "Ver") => (
    <button type="button" className={`${controlCls(false)} max-sm:h-11`} onClick={() => setViendo(m)}>
      <Icono nombre="ojo" className="h-3.5 w-3.5" />
      {texto}
      <span className="sr-only">: versión {m.numero}</span>
    </button>
  );
  const editando = !!borrador && puedeEditar && !esRenting;

  return (
    <div ref={inicio} tabIndex={-1} className="flex min-w-0 scroll-mt-24 flex-col gap-6 outline-none">
      {esRenting && <InlineAlert tone="info">Los documentos y correos de Renting conservan su propio diseño. No usan esta configuración.</InlineAlert>}

      {publicado && (
        <section aria-label="Lo que sale hoy" className={TARJETA_CLS}>
          <Titulo
            detalle={publicada(publicado)}
            acciones={
              <>
                {editando && ver(publicado)}
                {puedeEditar && (
                  <button type="button" className={`${BOTON_CONTORNO_PELIGRO_CLS} max-sm:h-11`} onClick={() => setPreguntando("retirar")}>
                    Dejar de usarlo
                  </button>
                )}
                {puedeEditar && !borrador && botonCrear("Preparar cambios")}
              </>
            }
          >
            Lo que sale hoy: versión {publicado.numero}
            <StatusBadge label="Vigente" tone="success" />
          </Titulo>
          {!editando && <VistaPrevia version={publicado} />}
        </section>
      )}

      {!publicado && !esRenting && !editando && (
        <EstadoVacio
          titulo={esSuper ? "La empresa no tiene un membrete propio" : "Todavía no tienes un membrete propio"}
          mensaje={`Los documentos y correos salen con el membrete de FLIT.${puedeEditar ? " Sube el de tu empresa, míralo en un documento y en un correo, y publícalo cuando esté listo." : ""}`}
          icono={<Icono nombre="documento" className="h-7 w-7" />}
          acciones={puedeEditar ? [botonCrear("Crear membrete")] : []}
        />
      )}
      {error && <InlineAlert tone="error">{error}</InlineAlert>}

      {borrador && !esRenting && (
        <section aria-label="Borrador" className={editando ? "flex min-w-0 flex-col gap-4" : TARJETA_CLS}>
          <Titulo
            detalle={publicado ? "Mientras lo preparas, sigue saliendo la versión vigente." : "Mientras lo preparas, los documentos y correos siguen saliendo con el membrete de FLIT."}
            acciones={
              editando ? (
                <button type="button" className={`${BOTON_CONTORNO_PELIGRO_CLS} max-sm:h-11`} onClick={() => setPreguntando("descartar")}>
                  Descartar borrador
                </button>
              ) : (
                ver(borrador, "Ver borrador")
              )
            }
          >
            Borrador: versión {borrador.numero}
            <StatusBadge label="Sin publicar" tone="neutral" />
          </Titulo>
          {editando && (
            <EditorMembrete
              key={borrador.id}
              borrador={borrador}
              onBorrador={(m) => setCambiado((c) => ({ ...(c ?? estado), borrador: m }))}
              onPublicado={(e) => pasarA(e, "Membrete publicado. Ya sale en los documentos y correos nuevos.")}
              onRecargar={recargar}
            />
          )}
        </section>
      )}

      {anteriores.length > 0 && (
        <section aria-label="Versiones anteriores" className={TARJETA_CLS}>
          <Titulo detalle="Lo que se envió con ellas conserva su membrete.">Versiones anteriores</Titulo>
          <ul className="flex flex-col divide-y divide-border">
            {anteriores.map((m) => (
              <li key={m.id} className="flex min-w-0 flex-wrap items-center justify-between gap-3 py-3 first:pt-0 last:pb-0">
                <div className="flex min-w-0 flex-col gap-0.5">
                  <p className="text-sm font-semibold">Versión {m.numero}</p>
                  <p className="wrap-anywhere text-xs text-muted-foreground">
                    {publicada(m)} {m.retiradoEn && `Se usó hasta el ${formatoFecha(m.retiradoEn)}.`}
                  </p>
                </div>
                {ver(m)}
              </li>
            ))}
          </ul>
        </section>
      )}

      {viendo && <VerVersion version={viendo} titulo={`Versión ${viendo.numero}`} onCerrar={() => setViendo(null)} />}
      {preguntando === "descartar" && borrador && (
        <Confirmar
          titulo="¿Descartar el borrador?"
          accion="Descartar borrador"
          onCerrar={() => setPreguntando(null)}
          onConfirmar={async () => {
            try {
              await membrete.descartarBorrador(borrador.revision);
              pasarA({ ...estado, borrador: null }, "Borrador descartado.");
            } catch (e) {
              const motivo = noSeDescarto(e, "publicó");
              if (!motivo) throw e;
              setError(motivo);
              recargar();
            }
          }}
        >
          Se pierden las imágenes y los textos que no has publicado. Lo que sale hoy no cambia.
        </Confirmar>
      )}
      {preguntando === "retirar" && (
        <Confirmar
          titulo="¿Dejar de usar este membrete?"
          accion="Dejar de usarlo"
          onCerrar={() => setPreguntando(null)}
          onConfirmar={async () => pasarA(await membrete.retirar(), "Los documentos y correos nuevos vuelven al diseño de siempre.")}
        >
          Los documentos y correos nuevos vuelven al diseño que tenían antes de tu membrete. Lo que ya se envió no cambia y esta versión queda entre las anteriores.
        </Confirmar>
      )}
    </div>
  );
}
