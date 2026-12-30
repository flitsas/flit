"use client";

import { useId, useRef, useState } from "react";
import { InlineAlert } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import { ETIQUETA_CLS, INPUT_CLS, TEXTAREA_CLS } from "@/components/ui/estilos";
import { Interruptor } from "@/components/ui/Interruptor";
import type { VersionTexto } from "@/lib/textosDp";
import { conParteDe, diferencias, esLetra, igualParte, insertar, nombreDeDato, problemasDe, type FormArgumento, type FormTexto } from "@/lib/textosVista";

const ENLACE_CLS = "inline-flex min-h-11 items-center gap-1.5 self-start text-left text-sm font-semibold text-flit-brand-ink hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 sm:min-h-9";
const LARGO_LINEA = 300;

/** Un texto largo y los datos que FLIT puede llenar en él. */
function Caja({ etiqueta, ayuda, valor, datos, onCambio }: { etiqueta: string; ayuda?: string | null; valor: string; datos: string[]; onCambio: (v: string) => void }) {
  const id = useId();
  const caja = useRef<HTMLTextAreaElement>(null);
  const [abierta, setAbierta] = useState(false);
  const poner = (dato: string) => {
    const t = caja.current;
    if (!t) return;
    // La caja recuerda dónde estaba el cursor aunque ya no tenga el foco.
    const r = insertar(valor, t.selectionStart, t.selectionEnd, dato);
    onCambio(r.texto);
    requestAnimationFrame(() => {
      t.focus();
      t.setSelectionRange(r.cursor, r.cursor);
    });
  };
  return (
    <div className="flex min-w-0 flex-col gap-1">
      <label className={ETIQUETA_CLS} htmlFor={id}>
        {etiqueta}
      </label>
      {ayuda && <p id={`${id}-ayuda`} className="text-xs text-muted-foreground">{ayuda}</p>}
      <textarea
        id={id}
        ref={caja}
        className={`${TEXTAREA_CLS} field-sizing-content max-h-[60dvh] leading-relaxed`}
        rows={Math.min(14, Math.max(3, Math.ceil(valor.length / 90) + 1))}
        aria-describedby={ayuda ? `${id}-ayuda` : undefined}
        value={valor}
        onChange={(e) => onCambio(e.target.value)}
      />
      {datos.length > 0 && (
        <>
          <button type="button" className={ENLACE_CLS} aria-expanded={abierta} aria-controls={`${id}-datos`} onClick={() => setAbierta((v) => !v)}>
            <Icono nombre="abajo" className={`h-4 w-4 transition motion-reduce:transition-none ${abierta ? "rotate-180" : ""}`} />
            Insertar un dato{" "}<span className="sr-only">en {etiqueta}</span>
          </button>
          <ul id={`${id}-datos`} hidden={!abierta} className={abierta ? "m-0 grid list-none grid-cols-1 gap-1 p-0 sm:grid-cols-2 xl:grid-cols-3" : undefined}>
            {abierta &&
              datos.map((d) => (
                <li key={d} className="min-w-0">
                  <button
                    type="button"
                    className="flex min-h-11 w-full min-w-0 flex-col justify-center rounded-[9px] border border-border px-3 py-1 text-left hover:border-[color:var(--di-action)] focus-visible:outline-2 focus-visible:outline-offset-2"
                    onClick={() => poner(d)}
                  >
                    <span className="text-sm">{nombreDeDato(d)}</span>
                    <span className="wrap-anywhere font-mono text-[11px] text-muted-foreground">{d}</span>
                  </button>
                </li>
              ))}
          </ul>
        </>
      )}
    </div>
  );
}

function Linea({ etiqueta, valor, onCambio }: { etiqueta: string; valor: string; onCambio: (v: string) => void }) {
  return (
    <label className={ETIQUETA_CLS}>
      {etiqueta}
      <input className={INPUT_CLS} maxLength={LARGO_LINEA} value={valor} onChange={(e) => onCambio(e.target.value)} />
    </label>
  );
}

/** Lo que dice la versión con que se compara, solo donde no coinciden. */
function Comparado({ filas }: { filas: [string, string][] }) {
  return (
    <dl className="m-0 flex max-h-96 min-w-0 flex-col gap-3 overflow-y-auto rounded-[9px] border border-border bg-secondary/40 p-3 text-sm">
      {filas.map(([nombre, texto]) => (
        <div key={nombre} className="flex min-w-0 flex-col gap-0.5">
          {nombre && <dt className="text-xs font-semibold text-muted-foreground">{nombre}</dt>}
          <dd className="m-0 whitespace-pre-line wrap-anywhere leading-relaxed">{texto || "Vacío"}</dd>
        </div>
      ))}
    </dl>
  );
}

/** Una parte del texto: un argumento completo o un bloque de la carta, la insistencia o el correo. */
export function ParteTexto({ clave, form, leido, version, base, nombreBase, onForm }: {
  clave: string;
  form: FormTexto;
  /** Lo último que se guardó. */
  leido: FormTexto;
  version: VersionTexto;
  /** Con qué se compara: el texto de FLIT o, si se edita el de FLIT, lo que sale hoy. */
  base: FormTexto | null;
  nombreBase: string;
  onForm: (f: FormTexto) => void;
}) {
  const [comparando, setComparando] = useState(false);
  const bloque = version.bloques.find((b) => b.clave === clave);
  const argumento = version.argumentos.find((a) => a.letra === clave);
  const problemas = problemasDe(form, version, clave);
  const cambiar = (parcial: Partial<FormArgumento>) => esLetra(clave) && onForm({ ...form, argumentos: { ...form.argumentos, [clave]: { ...form.argumentos[clave], ...parcial } } });
  const sinGuardar = !igualParte(form, leido, clave);
  const distinta = !!base && !igualParte(form, base, clave);

  return (
    <div className="flex min-w-0 flex-col gap-4">
      {argumento && esLetra(clave) && (
        <>
          <div className="flex min-w-0 flex-col gap-1 rounded-[9px] border border-border bg-secondary/40 p-3 text-sm">
            <span className="text-xs font-semibold text-muted-foreground">Cuándo se usa (lo decide FLIT y no se edita)</span>
            {argumento.condicion}
          </div>
          <Interruptor
            activo={form.argumentos[clave].activo}
            onCambio={(activo) => cambiar({ activo })}
            etiqueta="Usar este argumento"
            ayuda="Si lo apagas, ninguna carta lo alega aunque aplique. Un comparendo que solo tenga este argumento se queda sin carta."
          />
          <div className="grid min-w-0 grid-cols-1 gap-4 sm:grid-cols-2">
            <Linea etiqueta="Nombre corto (sale en la relación de comparendos)" valor={form.argumentos[clave].corto} onCambio={(corto) => cambiar({ corto })} />
            <Linea etiqueta="Norma" valor={form.argumentos[clave].norma} onCambio={(norma) => cambiar({ norma })} />
          </div>
          <Linea etiqueta="Título" valor={form.argumentos[clave].titulo} onCambio={(titulo) => cambiar({ titulo })} />
          <Caja etiqueta="Fundamento" ayuda="Un párrafo por renglón." valor={form.argumentos[clave].fundamento} datos={version.variablesArgumento} onCambio={(fundamento) => cambiar({ fundamento })} />
          <Caja etiqueta="Petición" valor={form.argumentos[clave].peticion} datos={version.variablesArgumento} onCambio={(peticion) => cambiar({ peticion })} />
          <Caja etiqueta="Documentos que se piden" ayuda="Uno por renglón." valor={form.argumentos[clave].pruebas} datos={version.variablesArgumento} onCambio={(pruebas) => cambiar({ pruebas })} />
        </>
      )}
      {bloque && (
        <Caja etiqueta="Texto" ayuda={[bloque.ayuda, bloque.opcional && "Puede quedar vacía: ese párrafo no sale."].filter(Boolean).join(" ") || null} valor={form.bloques[clave] ?? ""} datos={bloque.variables} onCambio={(texto) => onForm({ ...form, bloques: { ...form.bloques, [clave]: texto } })} />
      )}
      {problemas.length > 0 && (
        <InlineAlert tone="warning" compact vivo={false}>
          <ul className="m-0 flex list-none flex-col gap-0.5 p-0">
            {problemas.map((p) => (
              <li key={p} className="wrap-anywhere">{p}</li>
            ))}
          </ul>
        </InlineAlert>
      )}
      {(sinGuardar || distinta) && (
        <div className="flex min-w-0 flex-col gap-2">
          <div className="flex min-w-0 flex-wrap gap-x-5">
            {sinGuardar && (
              <button type="button" className={ENLACE_CLS} onClick={() => onForm(conParteDe(form, leido, clave))}>
                Deshacer lo que no he guardado
              </button>
            )}
            {distinta && (
              <button type="button" className={ENLACE_CLS} aria-expanded={comparando} onClick={() => setComparando((v) => !v)}>
                {comparando ? "Ocultar" : "Comparar con"} {nombreBase}
              </button>
            )}
          </div>
          {distinta && comparando && (
            <>
              <Comparado filas={diferencias(form, base, clave)} />
              <button type="button" className={ENLACE_CLS} onClick={() => onForm(conParteDe(form, base, clave))}>
                Poner aquí {nombreBase}
              </button>
            </>
          )}
        </div>
      )}
    </div>
  );
}
