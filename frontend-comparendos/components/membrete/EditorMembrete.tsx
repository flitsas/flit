"use client";

import { useId, useState, type ReactNode } from "react";
import { InlineAlert, SelectorSegmentado } from "@flit/ui";
import { DialogoAprobar } from "@/components/documentos/DialogoAprobar";
import { CampoImagen } from "@/components/membrete/CampoImagen";
import {
  aDatos, aForm, erroresDe, estaVacio, haCambiado, imagenDe, MARGEN_INFERIOR_USUAL, MARGEN_MAXIMO, MARGEN_MINIMO, MARGEN_SUPERIOR_USUAL,
  MAXIMO_TEXTO_CORREO, MAXIMO_TEXTO_DOCUMENTO, mensajeDe, revisarImagen, type FormMembrete,
} from "@/components/membrete/reglas";
import { VistaPrevia, VistaPreviaDoble, type VistaMembrete } from "@/components/membrete/VistaPrevia";
import { useToast } from "@/components/Toast";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { SalidaConCambios } from "@/components/ui/SalidaConCambios";
import { AVISO_CON_BOTON_CLS, BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS, TEXTAREA_CLS } from "@/components/ui/estilos";
import { ApiError } from "@/lib/api";
import { membrete, type EstadoMembrete, type Membrete, type PiezaMembrete } from "@/lib/membrete";

const AYUDA_CLS = "font-normal text-muted-foreground";
const ERROR_CLS = "font-semibold text-destructive";
/** El azul de FLIT, solo para que el selector de color tenga por dónde empezar. */
const COLOR_INICIAL = "#557eff";

function Bloque({ titulo, proposito, children }: { titulo: string; proposito: string; children: ReactNode }) {
  return (
    <section aria-label={titulo} className="flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 md:p-5">
      <div className="flex flex-col gap-0.5">
        <h3 className="text-base font-semibold">{titulo}</h3>
        <p className="text-sm text-muted-foreground">{proposito}</p>
      </div>
      {children}
    </section>
  );
}

/** Un campo con su ayuda o su error, unidos para el lector de pantalla. */
function Campo({ etiqueta, ayuda, error, children }: { etiqueta: string; ayuda: ReactNode; error?: string; children: (props: { id: string; "aria-describedby": string; "aria-invalid": boolean }) => ReactNode }) {
  const id = useId();
  return (
    <div className={`${ETIQUETA_CLS} min-w-0`}>
      <label htmlFor={id}>{etiqueta}</label>
      {children({ id, "aria-describedby": `${id}-ayuda`, "aria-invalid": !!error })}
      <span id={`${id}-ayuda`} className={error ? ERROR_CLS : AYUDA_CLS}>{error ?? ayuda}</span>
    </div>
  );
}

function Publicar({ borrador, onPublicado, onDevuelto, onCerrar }: {
  borrador: Membrete;
  onPublicado: (e: EstadoMembrete) => void;
  /** Se resuelve en el borrador, no aquí: otra persona lo cambió, lo publicó o lo descartó. */
  onDevuelto: (e: ApiError) => void;
  onCerrar: () => void;
}) {
  const [vistas, setVistas] = useState<Record<VistaMembrete, boolean>>({ documento: false, correo: false });
  return (
    <DialogoAprobar
      titulo="Publicar el membrete"
      aviso="Desde que lo publiques, los documentos y correos nuevos de Comparendos salen así. Lo que ya se envió no cambia, y las imágenes siguen visibles en esos correos aunque después dejes de usarlas."
      accion="Publicar membrete"
      accionOcupada="Publicando…"
      bloqueo={vistas.documento && vistas.correo ? null : "Para publicar tienes que poder ver el documento y el correo."}
      onAprobar={async () => {
        try {
          onPublicado(await membrete.publicar(borrador.revision));
        } catch (e) {
          if (e instanceof ApiError && e.status === 409) onDevuelto(e);
          else throw new Error(mensajeDe(e));
        }
      }}
      onCerrar={onCerrar}
    >
      <VistaPreviaDoble version={borrador} onCargada={(vista) => setVistas((v) => ({ ...v, [vista]: true }))} />
    </DialogoAprobar>
  );
}

/**
 * El borrador: las imágenes se guardan al elegirlas; los textos, el color y los márgenes, con «Guardar cambios» o al revisar para
 * publicar. Nada sale hacia afuera hasta publicarlo.
 */
export function EditorMembrete({ borrador, onBorrador, onPublicado, onRecargar }: {
  borrador: Membrete;
  onBorrador: (m: Membrete) => void;
  onPublicado: (e: EstadoMembrete) => void;
  onRecargar: () => void;
}) {
  const toast = useToast();
  const [form, setForm] = useState<FormMembrete>(() => aForm(borrador));
  const [hoja, setHoja] = useState<"bandas" | "completa">(imagenDe(borrador, "fondo") ? "completa" : "bandas");
  const [ocupado, setOcupado] = useState<PiezaMembrete | "guardar" | null>(null);
  const [errorPieza, setErrorPieza] = useState<Partial<Record<PiezaMembrete, string>>>({});
  const [error, setError] = useState<{ mensaje: string; yaNoEsta: boolean } | null>(null);
  const [publicando, setPublicando] = useState(false);

  const errores = erroresDe(form);
  const conErrores = Object.keys(errores).length > 0;
  const sucio = haCambiado(form, borrador);
  const vacio = estaVacio(borrador, form);
  const completa = hoja === "completa";
  const cambiar = (parcial: Partial<FormMembrete>) => setForm((f) => ({ ...f, ...parcial }));
  const fallo = (e: unknown) => setError({ mensaje: mensajeDe(e), yaNoEsta: e instanceof ApiError && e.status === 409 });

  const conImagen = async (pieza: PiezaMembrete, accion: () => Promise<Membrete>) => {
    setOcupado(pieza);
    setErrorPieza((p) => ({ ...p, [pieza]: undefined }));
    setError(null);
    try {
      onBorrador(await accion());
    } catch (e) {
      if (e instanceof ApiError && e.status === 409) fallo(e);
      else setErrorPieza((p) => ({ ...p, [pieza]: mensajeDe(e) }));
    } finally {
      setOcupado(null);
    }
  };

  const elegir = (pieza: PiezaMembrete, archivo: File) => {
    const motivo = revisarImagen(archivo);
    if (motivo) setErrorPieza((p) => ({ ...p, [pieza]: motivo }));
    else void conImagen(pieza, () => membrete.subirImagen(pieza, archivo));
  };

  const guardar = async (): Promise<boolean> => {
    const enviado = form;
    setOcupado("guardar");
    setError(null);
    try {
      const guardado = await membrete.guardarBorrador(aDatos(enviado));
      onBorrador(guardado);
      // Lo que se haya escrito mientras se guardaba no se pierde.
      setForm((f) => (f === enviado ? aForm(guardado) : f));
      return true;
    } catch (e) {
      fallo(e);
      return false;
    } finally {
      setOcupado(null);
    }
  };

  const revisar = async () => {
    if (!sucio || (await guardar())) setPublicando(true);
  };

  const campoImagen = (pieza: PiezaMembrete) => (
    <CampoImagen
      key={pieza}
      pieza={pieza}
      imagen={imagenDe(borrador, pieza)}
      ocupada={ocupado === pieza}
      bloqueado={ocupado !== null}
      error={errorPieza[pieza]}
      onElegir={(archivo) => elegir(pieza, archivo)}
      onQuitar={() => void conImagen(pieza, () => membrete.quitarImagen(pieza))}
    />
  );
  const tieneBandas = !!imagenDe(borrador, "encabezado") || !!imagenDe(borrador, "pie");
  const tieneFondo = !!imagenDe(borrador, "fondo");
  const razon = conErrores ? "Corrige los campos marcados para continuar." : vacio ? "Carga al menos una imagen, un color o un texto para publicar." : null;

  return (
    <div className="flex min-w-0 flex-col gap-4">
      {/* Arriba y en su sitio: pegada al borde de abajo tapaba el formulario y competía con el menú. El aviso va con los botones que lo causan. */}
      <div className="flex min-w-0 flex-col gap-3 rounded-xl border border-border bg-card p-3">
        {error && (
          <AvisoVisible enPagina>
            <InlineAlert tone="error" className={AVISO_CON_BOTON_CLS} action={error.yaNoEsta ? <button type="button" className={controlCls(false)} onClick={onRecargar}>Actualizar</button> : undefined}>
              {error.mensaje}
            </InlineAlert>
          </AvisoVisible>
        )}
        <div className="flex min-w-0 flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
          <p id="estado-borrador" role="status" className="text-xs font-semibold text-muted-foreground sm:mr-auto">
            {razon ?? (sucio ? "Tienes cambios sin guardar." : "Todo guardado. Nada cambia hasta que lo publiques.")}
          </p>
          <div className="grid grid-cols-2 gap-2 sm:flex">
            <button
              type="button"
              className={`${controlCls(false)} justify-center max-sm:h-11 max-sm:px-2`}
              disabled={!sucio || conErrores || ocupado !== null}
              onClick={async () => {
                if (await guardar()) toast.show("Cambios guardados en el borrador.", "success");
              }}
            >
              {ocupado === "guardar" ? "Guardando…" : "Guardar cambios"}
            </button>
            <button type="button" className={`${BOTON_PRIMARIO_CLS} justify-center max-sm:h-11 max-sm:px-2`} disabled={razon !== null || ocupado !== null} aria-describedby="estado-borrador" onClick={revisar}>
              Revisar y publicar
            </button>
          </div>
        </div>
      </div>
      <p className="text-xs text-muted-foreground">Las imágenes van en PNG o JPG, de máximo 400 KB y 5.000 píxeles por lado.</p>
      <div className="grid min-w-0 grid-cols-1 items-start gap-4 lg:grid-cols-2">
        <div className="flex min-w-0 flex-col gap-4">
          <Bloque titulo="Documentos" proposito="Cartas, solicitudes, informes y demás PDF. Si dejas todo esto vacío, salen con el diseño de siempre.">
            <SelectorSegmentado
              etiqueta="Cómo va el membrete en la hoja"
              className="self-start max-sm:rounded-[22px]!"
              opciones={[{ valor: "bandas", label: "Encabezado y pie" }, { valor: "completa", label: "Página completa" }]}
              valor={hoja}
              onCambio={setHoja}
            />
            {completa && tieneBandas && <InlineAlert tone="info" compact>Al cargar una página completa se quitan el encabezado y el pie de este borrador.</InlineAlert>}
            {!completa && tieneFondo && <InlineAlert tone="info" compact>Al cargar un encabezado o un pie se quita la página completa de este borrador.</InlineAlert>}
            <div className={`grid min-w-0 grid-cols-1 gap-5 ${completa ? "" : "sm:grid-cols-2"}`}>{(completa ? (["fondo"] as const) : (["encabezado", "pie"] as const)).map(campoImagen)}</div>
            {completa && (
              <div className="grid min-w-0 grid-cols-1 gap-4 sm:grid-cols-2">
                <Campo etiqueta="Espacio libre arriba (milímetros)" ayuda={`De ${MARGEN_MINIMO} a ${MARGEN_MAXIMO}. Vacío, ${MARGEN_SUPERIOR_USUAL}.`} error={errores.margenSuperiorMm}>
                  {(p) => <input {...p} className={INPUT_CLS} inputMode="numeric" maxLength={3} value={form.margenSuperiorMm} onChange={(e) => cambiar({ margenSuperiorMm: e.target.value })} />}
                </Campo>
                <Campo etiqueta="Espacio libre abajo (milímetros)" ayuda={`De ${MARGEN_MINIMO} a ${MARGEN_MAXIMO}. Vacío, ${MARGEN_INFERIOR_USUAL}.`} error={errores.margenInferiorMm}>
                  {(p) => <input {...p} className={INPUT_CLS} inputMode="numeric" maxLength={3} value={form.margenInferiorMm} onChange={(e) => cambiar({ margenInferiorMm: e.target.value })} />}
                </Campo>
              </div>
            )}
            <Campo
              etiqueta="Texto de pie del documento"
              ayuda={completa ? <strong className="text-foreground">Con página completa este texto no sale. Inclúyelo dentro de la imagen.</strong> : `Dirección, teléfono o sitio web. Sale encima del pie de página. ${form.textoPieDocumento.length} de ${MAXIMO_TEXTO_DOCUMENTO}.`}
            >
              {(p) => <textarea {...p} className={TEXTAREA_CLS} rows={2} maxLength={MAXIMO_TEXTO_DOCUMENTO} value={form.textoPieDocumento} onChange={(e) => cambiar({ textoPieDocumento: e.target.value })} />}
            </Campo>
          </Bloque>

          <Bloque titulo="Correos" proposito="Avisos, reportes y demás correos. Si dejas todo esto vacío, salen con el diseño de siempre.">
            <div className="grid min-w-0 grid-cols-1 gap-5 sm:grid-cols-2">{(["encabezado-correo", "pie-correo"] as const).map(campoImagen)}</div>
            <Campo etiqueta="Color de títulos y botones" ayuda="Si es muy claro, los títulos salen en azul oscuro para que se lean." error={errores.colorCorreo}>
              {(p) => (
                <span className="flex min-w-0 flex-wrap items-center gap-2">
                  <input
                    type="color"
                    aria-label="Elegir el color en una paleta"
                    className="h-10 w-12 shrink-0 cursor-pointer rounded-[9px] border border-input bg-card p-1"
                    value={!errores.colorCorreo ? (aDatos(form).colorCorreo?.toLowerCase() ?? COLOR_INICIAL) : COLOR_INICIAL}
                    onChange={(e) => cambiar({ colorCorreo: e.target.value.toUpperCase() })}
                  />
                  <input {...p} className={`${INPUT_CLS} min-w-0 max-w-40`} maxLength={7} placeholder="#1A5FB4" value={form.colorCorreo} onChange={(e) => cambiar({ colorCorreo: e.target.value })} />
                  {form.colorCorreo && (
                    <button type="button" className="h-10 rounded-full px-2 text-sm font-semibold text-flit-brand-ink underline-offset-2 hover:underline" onClick={() => cambiar({ colorCorreo: "" })}>
                      Sin color propio
                    </button>
                  )}
                </span>
              )}
            </Campo>
            <Campo etiqueta="Texto de pie del correo" ayuda={`Dirección, teléfono o sitio web. ${form.textoPieCorreo.length} de ${MAXIMO_TEXTO_CORREO}.`}>
              {(p) => <textarea {...p} className={TEXTAREA_CLS} rows={3} maxLength={MAXIMO_TEXTO_CORREO} value={form.textoPieCorreo} onChange={(e) => cambiar({ textoPieCorreo: e.target.value })} />}
            </Campo>
          </Bloque>
        </div>

        <section aria-label="Vista previa" className="flex min-w-0 flex-col gap-3 rounded-xl border border-border bg-card p-4 md:p-5 lg:sticky lg:top-4">
          <div className="flex flex-col gap-0.5">
            <h3 className="text-base font-semibold">Vista previa</h3>
            <p className="text-sm text-muted-foreground">{sucio ? "Muestra lo último que guardaste. Guarda los cambios para verlos." : "Un documento y un correo de ejemplo con este borrador."}</p>
          </div>
          <VistaPrevia version={borrador} />
        </section>
      </div>

      {publicando && (
        <Publicar
          borrador={borrador}
          onPublicado={onPublicado}
          onDevuelto={(e) => {
            setPublicando(false);
            fallo(e);
          }}
          onCerrar={() => setPublicando(false)}
        />
      )}
      {/* Con un campo mal escrito no se guarda: se queda, y el campo dice qué corregir. */}
      <SalidaConCambios sucio={sucio} onGuardar={async () => !conErrores && (await guardar())} />
    </div>
  );
}
