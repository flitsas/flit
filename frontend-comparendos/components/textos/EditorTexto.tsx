"use client";

import { useMemo, useRef, useState } from "react";
import { InlineAlert } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { mensajeDe } from "@/components/membrete/reglas";
import { AprobarTexto } from "@/components/textos/AprobarTexto";
import { ParteTexto } from "@/components/textos/ParteTexto";
import { VerTexto } from "@/components/textos/VistaTexto";
import { useToast } from "@/components/Toast";
import { AVISO_CON_BOTON_CLS, BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { AvisoVisible } from "@/components/ui/AvisoVisible";
import { SalidaConCambios } from "@/components/ui/SalidaConCambios";
import { ApiError } from "@/lib/api";
import { textosDp, type AlcanceTexto, type EstadoTextos, type VersionTexto } from "@/lib/textosDp";
import { aContenido, aForm, distintas, igualParte, nombreDeParte, partesDe, problemasDe, unir, vistaDeParte, type Parte } from "@/lib/textosVista";

interface Fallo {
  mensaje: string;
  problemas: string[];
  /** Otra persona lo guardó, lo aprobó o lo descartó. */
  cambio: boolean;
}

const falloDe = (e: unknown): Fallo => {
  const problemas = e instanceof ApiError ? (e.data as { problemas?: unknown } | null | undefined)?.problemas : null;
  return { mensaje: mensajeDe(e), problemas: Array.isArray(problemas) ? problemas.map(String) : [], cambio: e instanceof ApiError && e.status === 409 };
};

const TONO_MARCA = { corregir: "text-[color:var(--badge-warning-fg)]", sinGuardar: "text-flit-brand-ink", gris: "text-muted-foreground" };

/**
 * El borrador, una parte a la vez: son 34 y juntas no se pueden leer, menos en un celular. Se guarda todo junto y nada sale hasta aprobarlo.
 */
export function EditorTexto({ alcance, estado, inicial, vigente, flit, onAprobado, onRevision }: {
  alcance: AlcanceTexto;
  estado: EstadoTextos;
  inicial: VersionTexto;
  /** Lo que sale hoy, para decir qué cambia. */
  vigente: VersionTexto | null;
  /** El de FLIT, cuando se edita el de una empresa. */
  flit: VersionTexto | null;
  onAprobado: (e: EstadoTextos) => void;
  /** La revisión que quedó a la vista al guardar o al traer lo último: con ella se descarta. */
  onRevision: (revision: string) => void;
}) {
  const toast = useToast();
  const [version, setVersion] = useState(inicial);
  const [form, setForm] = useState(() => aForm(inicial));
  const [clave, setClave] = useState("A");
  const [ocupado, setOcupado] = useState<"guardar" | "traer" | null>(null);
  const [fallo, setFallo] = useState<Fallo | null>(null);
  const [chocan, setChocan] = useState<Parte[]>([]);
  const [abierto, setAbierto] = useState<"ver" | "aprobar" | null>(null);
  const titulo = useRef<HTMLHeadingElement>(null);

  const leido = useMemo(() => aForm(version), [version]);
  const deHoy = useMemo(() => (vigente ? aForm(vigente) : null), [vigente]);
  const deFlit = useMemo(() => (flit ? aForm(flit) : null), [flit]);
  const partes = useMemo(() => partesDe(version), [version]);
  const base = alcance === "flit" ? deHoy : deFlit;
  const nombreBase = alcance === "flit" ? "lo que sale hoy" : "el texto de FLIT";

  const sucio = distintas(form, leido, partes).length > 0;
  const porCorregir = partes.filter((p) => problemasDe(form, version, p.clave).length > 0);
  // Si el borrador ya es otro, lo que sale hoy también pudo cambiar: no se compara con algo viejo.
  const cambian = deHoy && version.version.id === inicial.version.id ? distintas(form, deHoy, partes) : null;
  // Volver a aprobar el mismo texto propio sirve para decir que ya se revisó lo que FLIT mejoró.
  const nadaQueAprobar = cambian?.length === 0 && !estado.flitMejoro;

  const indice = partes.findIndex((p) => p.clave === clave);
  const parte = partes[indice];
  const grupos = [...new Set(partes.map((p) => p.grupo))];
  const ir = (destino: string) => {
    setClave(destino);
    requestAnimationFrame(() => {
      titulo.current?.scrollIntoView?.({ block: "nearest" });
      titulo.current?.focus({ preventScroll: true });
    });
  };
  const marcaDe = (p: Parte): { texto: string; cls: string } | null => {
    if (porCorregir.includes(p)) return { texto: "Por corregir", cls: TONO_MARCA.corregir };
    if (!igualParte(form, leido, p.clave)) return { texto: "Sin guardar", cls: TONO_MARCA.sinGuardar };
    if (form.argumentos[p.clave as "A"]?.activo === false) return { texto: "Apagado", cls: TONO_MARCA.gris };
    return base && !igualParte(form, base, p.clave) ? { texto: "Cambiada", cls: TONO_MARCA.gris } : null;
  };

  const fallar = (e: unknown) => setFallo(falloDe(e));
  const guardar = async (): Promise<boolean> => {
    if (!sucio) return true;
    const enviado = form;
    setOcupado("guardar");
    setFallo(null);
    setChocan([]);
    try {
      const guardada = await textosDp.guardarBorrador(alcance, { contenido: aContenido(enviado), nota: version.version.nota, revision: version.version.revision });
      setVersion(guardada);
      onRevision(guardada.version.revision);
      // Lo que se haya escrito mientras se guardaba no se pierde.
      setForm((f) => unir(enviado, f, aForm(guardada), partes).form);
      return true;
    } catch (e) {
      fallar(e);
      return false;
    } finally {
      setOcupado(null);
    }
  };
  /** Trae el borrador como está ahora (o empieza otro, si ya no hay) y le pone encima lo que se escribió aquí. */
  const traerUltimo = async () => {
    setOcupado("traer");
    try {
      const ultima = await textosDp.crearBorrador(alcance, null);
      const r = unir(leido, form, aForm(ultima), partes);
      setVersion(ultima);
      onRevision(ultima.version.revision);
      setForm(r.form);
      setChocan(r.chocan);
      setFallo(null);
      toast.show("Ya tienes lo último, con tus cambios encima.", "success");
    } catch (e) {
      fallar(e);
    } finally {
      setOcupado(null);
    }
  };
  const abrir = async (que: "ver" | "aprobar") => {
    if (await guardar()) setAbierto(que);
  };

  const estadoTexto =
    ocupado === "guardar" ? "Guardando…"
    : porCorregir.length > 0 ? `${porCorregir.length === 1 ? "1 parte por corregir" : `${porCorregir.length} partes por corregir`}${sucio ? " y cambios sin guardar" : ""}.`
    : sucio ? "Tienes cambios sin guardar."
    : nadaQueAprobar ? "Es igual a lo que sale hoy: todavía no hay nada que aprobar."
    : "Todo guardado. Nada cambia hasta que lo apruebes.";
  const vecina = (p: Parte | undefined, antes: boolean) =>
    p ? (
      <button type="button" className={`${controlCls(false)} min-w-0 max-w-full shrink max-sm:h-11`} onClick={() => ir(p.clave)}>
        {antes && <Icono nombre="abajo" className="h-3.5 w-3.5 shrink-0 rotate-90" />}
        <span className="truncate">
          <span className="sr-only">{antes ? "Anterior: " : "Siguiente: "}</span>
          {p.nombre}
        </span>
        {!antes && <Icono nombre="abajo" className="h-3.5 w-3.5 shrink-0 -rotate-90" />}
      </button>
    ) : (
      <span />
    );

  return (
    <div className="flex min-w-0 flex-col gap-4">
      {/* Arriba y en su sitio: pegada al borde de abajo tapaba el texto y competía con el menú. Los avisos van con los botones que los causan. */}
      <div className="flex min-w-0 flex-col gap-3 rounded-xl border border-border bg-card p-3">
        {fallo && (
          <AvisoVisible enPagina>
            <InlineAlert
              tone="error"
              className={`${AVISO_CON_BOTON_CLS} max-h-[35dvh] overflow-y-auto`}
              action={
                fallo.cambio ? (
                  <button type="button" className={`${controlCls(false)} max-sm:h-11`} disabled={ocupado !== null} onClick={traerUltimo}>
                    {ocupado === "traer" ? "Un momento…" : "Traer lo último y conservar lo mío"}
                  </button>
                ) : undefined
              }
            >
              {fallo.problemas.length > 0 ? (
                <>
                  Antes de aprobar, corrige esto:
                  <ul className="m-0 mt-1 flex list-disc flex-col gap-0.5 pl-4">
                    {fallo.problemas.map((p) => (
                      <li key={p} className="wrap-anywhere">{p}</li>
                    ))}
                  </ul>
                </>
              ) : fallo.cambio ? (
                "Otra persona cambió, aprobó o descartó este borrador mientras lo tenías abierto. Lo que escribiste sigue aquí."
              ) : (
                <span className="wrap-anywhere">{fallo.mensaje}</span>
              )}
            </InlineAlert>
          </AvisoVisible>
        )}
        {chocan.length > 0 && (
          <InlineAlert tone="warning">
            Otra persona también cambió {chocan.length === 1 ? "esta parte" : "estas partes"}, y aquí quedó lo tuyo: {chocan.map(nombreDeParte).join(", ")}.
          </InlineAlert>
        )}
        <div className="flex min-w-0 flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
          <p className="flex flex-wrap items-center gap-x-2 text-xs font-semibold text-muted-foreground sm:mr-auto">
            <span id="estado-texto" role="status">{estadoTexto}</span>
            {porCorregir.length > 0 && !(porCorregir.length === 1 && porCorregir[0].clave === clave) && (
              <button type="button" className="min-h-6 font-semibold text-flit-brand-ink underline" onClick={() => ir((porCorregir.find((p) => p.clave !== clave) ?? porCorregir[0]).clave)}>
                Ir a {porCorregir.length === 1 ? "corregirla" : "la siguiente"}
              </button>
            )}
          </p>
          <div className="grid grid-cols-2 gap-2 sm:flex">
            <button type="button" className={`${controlCls(false)} justify-center max-sm:h-11 max-sm:px-2`} disabled={ocupado !== null} onClick={() => void abrir("ver")}>
              {sucio ? "Guardar y ver" : "Ver cómo queda"}
            </button>
            <button
              type="button"
              className={`${controlCls(false)} justify-center max-sm:h-11 max-sm:px-2`}
              disabled={!sucio || ocupado !== null}
              onClick={async () => {
                if (await guardar()) toast.show("Cambios guardados en el borrador.", "success");
              }}
            >
              {ocupado === "guardar" ? "Guardando…" : "Guardar cambios"}
            </button>
            <button
              type="button"
              className={`${BOTON_PRIMARIO_CLS} justify-center max-sm:col-span-2 max-sm:h-11`}
              disabled={ocupado !== null || porCorregir.length > 0 || nadaQueAprobar}
              aria-describedby="estado-texto"
              onClick={() => void abrir("aprobar")}
            >
              Revisar y aprobar
            </button>
          </div>
        </div>
      </div>
      <details className="rounded-xl border border-border bg-card px-4 py-1 text-sm">
        <summary className="flex min-h-11 cursor-pointer items-center font-semibold text-flit-brand-ink sm:min-h-9">Cómo se lee lo que está entre llaves</summary>
        <ul className="m-0 flex list-disc flex-col gap-1.5 pb-3 pl-5 leading-relaxed">
          <li>
            <code className="font-mono text-xs">{"{{empresa.nombre}}"}</code> es un dato que FLIT llena en cada carta. Se agregan con «Insertar un dato».
          </li>
          <li>
            Lo que está entre <code className="font-mono text-xs">{"{{#si …}}"}</code> y <code className="font-mono text-xs">{"{{/si}}"}</code> solo sale cuando ese dato existe. Después de{" "}
            <code className="font-mono text-xs">{"{{#sino}}"}</code> va lo que sale cuando no.
          </li>
          <li>Así una misma frase sirve para uno o varios comparendos, y la carta no afirma algo que no consta.</li>
        </ul>
      </details>

      <div className="grid min-w-0 grid-cols-1 items-start gap-4 lg:grid-cols-[17rem_minmax(0,1fr)]">
        <label className={`${ETIQUETA_CLS} lg:hidden`}>
          Parte del texto
          <select className={`${INPUT_CLS} h-11`} value={clave} onChange={(e) => setClave(e.target.value)}>
            {grupos.map((g) => (
              <optgroup key={g} label={g}>
                {partes.filter((p) => p.grupo === g).map((p) => (
                  <option key={p.clave} value={p.clave}>
                    {[p.nombre, marcaDe(p)?.texto.toLowerCase()].filter(Boolean).join(" — ")}
                  </option>
                ))}
              </optgroup>
            ))}
          </select>
        </label>
        <nav aria-label="Partes del texto" className="hidden max-h-[calc(100dvh-18rem)] flex-col gap-3 overflow-y-auto rounded-xl border border-border bg-card p-3 [scrollbar-color:var(--di-border)_transparent] [scrollbar-width:thin] lg:sticky lg:top-4 lg:flex">
          {grupos.map((g) => (
            <div key={g} className="flex flex-col gap-0.5">
              <p className="px-2 text-xs font-semibold text-muted-foreground">{g}</p>
              {partes.filter((p) => p.grupo === g).map((p) => {
                const marca = marcaDe(p);
                const actual = p.clave === clave;
                return (
                  <button
                    key={p.clave}
                    type="button"
                    aria-current={actual || undefined}
                    className={`flex min-h-9 items-center justify-between gap-2 rounded-[9px] px-2 py-1 text-left text-sm focus-visible:outline-2 focus-visible:outline-[var(--di-action)] ${actual ? "bg-secondary font-semibold text-flit-brand-ink" : "hover:bg-[color:var(--kit-hover)]"}`}
                    onClick={() => ir(p.clave)}
                  >
                    <span className="min-w-0">{p.nombre}</span>
                    {marca && <span className={`shrink-0 text-[11px] font-semibold ${marca.cls}`}>{marca.texto}</span>}
                  </button>
                );
              })}
            </div>
          ))}
        </nav>

        <section aria-label={nombreDeParte(parte)} className="flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 md:p-5">
          <div className="flex min-w-0 flex-col gap-0.5">
            <h3 ref={titulo} tabIndex={-1} className="scroll-mt-24 text-base font-semibold outline-none">
              {parte.nombre}
            </h3>
            <p className="text-xs text-muted-foreground">
              {parte.grupo} · parte {indice + 1} de {partes.length}
            </p>
          </div>
          <ParteTexto key={clave} clave={clave} form={form} leido={leido} version={version} base={base} nombreBase={nombreBase} onForm={setForm} />
          <div className="grid min-w-0 grid-cols-2 items-center justify-between gap-2 border-t border-border pt-4 sm:flex">
            {vecina(partes[indice - 1], true)}
            {vecina(partes[indice + 1], false)}
          </div>
        </section>
      </div>

      {abierto === "ver" && <VerTexto version={version.version} titulo="Así queda el borrador" inicial={vistaDeParte(clave)} onCerrar={() => setAbierto(null)} />}
      {abierto === "aprobar" && (
        <AprobarTexto
          alcance={alcance}
          estado={estado}
          version={version.version}
          cambian={cambian}
          onAprobado={onAprobado}
          onDevuelto={(e) => {
            setAbierto(null);
            fallar(e);
          }}
          onCerrar={() => setAbierto(null)}
        />
      )}
      <SalidaConCambios sucio={sucio} onGuardar={guardar} />
    </div>
  );
}
