"use client";

import { useEffect, useRef, useState, type ReactNode } from "react";
import { InlineAlert, StatusBadge, VehicleLoader } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { Confirmar } from "@/components/membrete/Confirmar";
import { mensajeDe, noSeDescarto } from "@/components/membrete/reglas";
import { EditorTexto } from "@/components/textos/EditorTexto";
import { TipoDeFlota } from "@/components/textos/TipoDeFlota";
import { VerTexto } from "@/components/textos/VistaTexto";
import { useToast } from "@/components/Toast";
import { AVISO_CON_BOTON_CLS, BOTON_CONTORNO_PELIGRO_CLS, BOTON_PRIMARIO_CLS, controlCls } from "@/components/ui/estilos";
import { formatoFecha } from "@/lib/format/date";
import { textosDp, type AlcanceTexto, type EstadoTextos, type VersionTextoResumen } from "@/lib/textosDp";
import { anteriores, aprobada, nombreDeVersion } from "@/lib/textosVista";
import { useCarga } from "@/lib/useCarga";

const TARJETA_CLS = "flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 md:p-5";
const BOTON_CLS = `${controlCls(false)} max-sm:h-11`;

function Titulo({ children, detalle, acciones }: { children: ReactNode; detalle?: ReactNode; acciones?: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-wrap items-start justify-between gap-3">
      <div className="flex min-w-0 flex-1 basis-72 flex-col gap-1">
        <h2 className="flex flex-wrap items-center gap-2 text-base font-semibold">{children}</h2>
        {detalle && <div className="wrap-anywhere text-sm text-muted-foreground">{detalle}</div>}
      </div>
      {acciones && <div className="flex flex-wrap gap-2">{acciones}</div>}
    </div>
  );
}

/** El borrador con lo que hace falta para comparar: lo que sale hoy y el de FLIT. */
function Borrador({ alcance, estado, borrador, onAprobado, onRevision }: { alcance: AlcanceTexto; estado: EstadoTextos; borrador: VersionTextoResumen; onAprobado: (e: EstadoTextos) => void; onRevision: (revision: string) => void }) {
  const { vigente, flit } = estado;
  const carga = useCarga(`texto-borrador:${borrador.id}`, async (signal) => {
    const ver = (v: VersionTextoResumen | null) => (v ? textosDp.version(v.id, signal) : Promise.resolve(null));
    const [suyo, deHoy, deFlit] = await Promise.all([textosDp.version(borrador.id, signal), ver(vigente), alcance === "flit" || flit?.id === vigente?.id ? null : ver(flit)]);
    return { suyo, deHoy, deFlit: deFlit ?? deHoy };
  });
  if (carga.estado === "error")
    return (
      <InlineAlert tone="error" title="No se pudo abrir el borrador" action={<button type="button" className={BOTON_CLS} onClick={carga.recargar}>Reintentar</button>}>
        {carga.error}
      </InlineAlert>
    );
  if (!carga.datos) return <VehicleLoader label="Abriendo el borrador…" />;
  return <EditorTexto alcance={alcance} estado={estado} inicial={carga.datos.suyo} vigente={carga.datos.deHoy} flit={alcance === "flit" ? null : carga.datos.deFlit} onAprobado={onAprobado} onRevision={onRevision} />;
}

/**
 * El texto con que salen las cartas: lo que sale hoy, el borrador y las versiones anteriores. Con `alcance` «flit» es el de FLIT; con
 * «empresa», el de quien entra o, para el SuperAdmin, el de la empresa que eligió (solo para leerlo).
 */
export function TextosDp({ alcance, empresa = null }: { alcance: AlcanceTexto; empresa?: string | null }) {
  const toast = useToast();
  const carga = useCarga(`textos-dp:${alcance}:${empresa ?? "propia"}`, (signal) => textosDp.estado(alcance, signal, empresa ?? undefined));
  // Lo que respondió la última acción: evita volver a cargar toda la página.
  const [cambiado, setCambiado] = useState<EstadoTextos | null>(null);
  /** La del borrador después de guardarlo aquí; null = la que se cargó. */
  const [revision, setRevision] = useState<string | null>(null);
  const [viendo, setViendo] = useState<VersionTextoResumen | null>(null);
  const [preguntando, setPreguntando] = useState<"descartar" | "usarFlit" | null>(null);
  const [creando, setCreando] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Crear, aprobar, descartar y volver al de FLIT quitan el botón que se tocó: el foco va al inicio, donde se ve qué cambió.
  const inicio = useRef<HTMLDivElement>(null);
  const [pasos, setPasos] = useState(0);
  const listo = cambiado !== null || carga.estado === "ready";
  useEffect(() => {
    if (pasos > 0 && listo) inicio.current?.focus();
  }, [pasos, listo]);
  const pasarA = (e: EstadoTextos | null, mensaje?: string) => {
    setCambiado(e);
    setRevision(null);
    setError(null);
    setPreguntando(null);
    setPasos((n) => n + 1);
    if (mensaje) toast.show(mensaje, "success");
  };

  const estado = cambiado ?? (carga.estado === "ready" ? carga.datos : null);
  if (!estado)
    return carga.estado === "error" ? (
      <InlineAlert tone="error" title="No se pudo cargar el texto" action={<button type="button" className={BOTON_CLS} onClick={carga.recargar}>Reintentar</button>}>
        {carga.error}
      </InlineAlert>
    ) : (
      <VehicleLoader label="Cargando el texto…" />
    );

  const { vigente, borrador, flit, flitMejoro, puedeAprobar } = estado;
  const deFlit = alcance === "flit";
  const quien = deFlit ? "flit" : empresa ? "superAdmin" : "empresa";
  const editando = !!borrador && puedeAprobar;
  const viejas = anteriores(estado);

  const crear = async (desde: VersionTextoResumen | null) => {
    setCreando(true);
    setError(null);
    try {
      const { version } = await textosDp.crearBorrador(alcance, desde?.id ?? null);
      pasarA({ ...estado, borrador: version });
    } catch (e) {
      setError(mensajeDe(e));
    } finally {
      setCreando(false);
    }
  };
  const botonCrear = (texto: string, desde: VersionTextoResumen | null = null, primario = true) => (
    <button type="button" className={`${primario ? BOTON_PRIMARIO_CLS : controlCls(false)} max-sm:h-11`} disabled={creando} onClick={() => void crear(desde)}>
      {creando ? "Un momento…" : texto}
    </button>
  );
  const ver = (v: VersionTextoResumen, texto = "Ver") => (
    <button type="button" className={BOTON_CLS} onClick={() => setViendo(v)}>
      <Icono nombre="ojo" className="h-3.5 w-3.5" />
      {texto}
      <span className="sr-only">: versión {v.numero}</span>
    </button>
  );
  const nota = (v: VersionTextoResumen) => v.nota && <> «{v.nota}»</>;

  return (
    <div ref={inicio} tabIndex={-1} className="flex min-w-0 scroll-mt-24 flex-col gap-6 outline-none">
      {!vigente && (
        <InlineAlert tone="warning" title="Hoy no sale ninguna carta">
          {deFlit
            ? `Ninguna empresa sin un texto propio puede enviar cartas, ni a mano, hasta que haya uno aprobado aquí.${borrador ? " Revisa el borrador y apruébalo." : ""}`
            : `FLIT todavía no ha aprobado su texto${empresa ? " y la empresa no tiene uno propio" : " y tu empresa no tiene uno propio"}. Mientras tanto no se puede enviar ninguna carta, ni a mano.${editando ? " Puedes aprobar el tuyo." : ""}`}
        </InlineAlert>
      )}
      {flitMejoro && flit && (
        <InlineAlert
          tone="info"
          title="FLIT mejoró su texto"
          className={AVISO_CON_BOTON_CLS}
          action={
            <span className="flex flex-wrap gap-2">
              {ver(flit, "Ver el de FLIT")}
              {puedeAprobar && !borrador && botonCrear("Comparar con el mío")}
            </span>
          }
        >
          {aprobada(flit)}
          {nota(flit)} {empresa ? "El de la empresa" : "El tuyo"} sigue saliendo igual.
          {puedeAprobar && (borrador ? " En el borrador, cada parte distinta dice «Cambiada»." : " Al comparar se abre un borrador que marca cada parte distinta, y tú decides cuáles tomar.")}
        </InlineAlert>
      )}
      {error && <InlineAlert tone="error">{error}</InlineAlert>}

      {vigente && (
        <section aria-label="Lo que sale hoy" className={TARJETA_CLS}>
          <Titulo
            detalle={
              <>
                {aprobada(vigente)}
                {nota(vigente)}
              </>
            }
            acciones={
              <>
                {ver(vigente, "Ver la carta")}
                {puedeAprobar && !deFlit && !vigente.esDeFlit && flit && (
                  <button type="button" className={`${BOTON_CONTORNO_PELIGRO_CLS} max-sm:h-11`} onClick={() => setPreguntando("usarFlit")}>
                    Volver al de FLIT
                  </button>
                )}
                {puedeAprobar && !borrador && botonCrear(!deFlit && vigente.esDeFlit ? "Preparar un texto propio" : "Preparar cambios")}
              </>
            }
          >
            Lo que sale hoy: {nombreDeVersion(vigente, quien)}
            <StatusBadge label="Vigente" tone="success" />
          </Titulo>
        </section>
      )}
      {!vigente && !borrador && puedeAprobar && (deFlit || flit) && <div>{botonCrear("Crear borrador")}</div>}

      {borrador && (
        <section aria-label="Borrador" className={editando ? "flex min-w-0 flex-col gap-4" : TARJETA_CLS}>
          <Titulo
            detalle={vigente ? "Mientras lo preparas, las cartas siguen saliendo con la versión vigente." : "Las cartas salen con él desde que lo apruebes."}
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
            Borrador
            <StatusBadge label="Sin aprobar" tone="neutral" />
          </Titulo>
          {editando && (
            <Borrador
              alcance={alcance}
              estado={estado}
              borrador={borrador}
              onRevision={setRevision}
              onAprobado={(e) => pasarA(e, deFlit ? "Texto aprobado. Ya sale en las cartas de las empresas sin uno propio." : "Texto aprobado. Ya sale en las cartas nuevas.")}
            />
          )}
        </section>
      )}

      {!deFlit && <TipoDeFlota empresa={empresa} puedeEditar={puedeAprobar} />}

      {viejas.length > 0 && (
        <section aria-label="Versiones anteriores" className={TARJETA_CLS}>
          <Titulo detalle="Las cartas que salieron con ellas conservan su texto.">Versiones anteriores</Titulo>
          <ul className="m-0 flex list-none flex-col divide-y divide-border p-0">
            {viejas.map((v) => (
              <li key={v.id} className="flex min-w-0 flex-wrap items-center justify-between gap-3 py-3 first:pt-0 last:pb-0">
                <div className="flex min-w-0 flex-col gap-0.5">
                  <p className="text-sm font-semibold">Versión {v.numero}</p>
                  <p className="wrap-anywhere text-xs text-muted-foreground">
                    {aprobada(v)} {v.retiradaEn && `Se usó hasta el ${formatoFecha(v.retiradaEn)}.`}
                    {nota(v)}
                  </p>
                </div>
                <div className="flex flex-wrap gap-2">
                  {ver(v)}
                  {puedeAprobar && !borrador && botonCrear("Partir de esta", v, false)}
                </div>
              </li>
            ))}
          </ul>
        </section>
      )}

      {viendo && <VerTexto version={viendo} titulo={viendo.esDeFlit && !deFlit ? `Texto de FLIT, versión ${viendo.numero}` : `Versión ${viendo.numero}`} onCerrar={() => setViendo(null)} />}
      {preguntando === "descartar" && borrador && (
        <Confirmar
          titulo="¿Descartar el borrador?"
          accion="Descartar borrador"
          onCerrar={() => setPreguntando(null)}
          onConfirmar={async () => {
            try {
              await textosDp.descartarBorrador(alcance, revision ?? borrador.revision);
              pasarA({ ...estado, borrador: null }, "Borrador descartado.");
            } catch (e) {
              const motivo = noSeDescarto(e, "aprobó");
              if (!motivo) throw e;
              pasarA(null);
              setError(motivo);
              carga.recargar();
            }
          }}
        >
          Se pierde todo lo que cambiaste y no has aprobado. {vigente ? "Lo que sale hoy no cambia." : ""}
        </Confirmar>
      )}
      {preguntando === "usarFlit" && (
        <Confirmar
          titulo="¿Volver al texto de FLIT?"
          accion="Volver al de FLIT"
          onCerrar={() => setPreguntando(null)}
          onConfirmar={async () => pasarA(await textosDp.usarFlit(), "Las cartas nuevas salen con el texto de FLIT.")}
        >
          Las cartas e insistencias nuevas salen con el texto de FLIT, y las mejoras que FLIT haga después les llegan solas. Tu versión queda entre las anteriores, y las cartas que ya salieron no cambian.
        </Confirmar>
      )}
    </div>
  );
}
