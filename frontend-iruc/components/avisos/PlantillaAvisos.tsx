"use client";

import { useCallback, useEffect, useId, useRef, useState, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { avisos as avisosPorDefecto } from "@/lib/avisos/api";
import type { AvisosRepositorio } from "@/lib/avisos/repositorio";
import { parrafos } from "@/lib/avisos/texto";
import { AVISOS, PLANTILLA_VACIA, VARIABLES_AVISO, type CampoPlantilla, type ErroresPlantilla, type PlantillaAviso } from "@/lib/avisos/tipos";
import { partirCorreos, reemplazarConMuestra, validarPlantilla } from "@/lib/avisos/validacion";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";

const ERROR_CLS = "text-xs font-medium text-flit-alert";
const AYUDA_CLS = "text-xs text-[color:var(--di-text-tertiary)]";
const PANEL = "flex flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] bg-white p-4";

function Bloque({ titulo, ayuda, children }: { titulo: string; ayuda?: string; children: ReactNode }) {
  return (
    <fieldset className={PANEL}>
      <legend className="px-1 text-sm font-bold text-[color:var(--di-text-primary)]">{titulo}</legend>
      {ayuda ? <p className={AYUDA_CLS}>{ayuda}</p> : null}
      {children}
    </fieldset>
  );
}

function Campo({ id, etiqueta, ayuda, error, children }: { id: string; etiqueta: string; ayuda?: string; error?: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={id} className={WIZARD_LABEL}>
        {etiqueta}
      </label>
      {children}
      {error ? (
        <span id={`${id}-error`} role="alert" className={ERROR_CLS}>
          {error}
        </span>
      ) : ayuda ? (
        <span id={`${id}-ayuda`} className={AYUDA_CLS}>
          {ayuda}
        </span>
      ) : null}
    </div>
  );
}

/** Aviso de cupo: a quién llega, qué dice (con datos que se insertan con un clic) y cómo se ve para el cliente. */
export function PlantillaAvisos({ repo = avisosPorDefecto }: { repo?: AvisosRepositorio }) {
  const base = useId();
  const [umbral, setUmbral] = useState<number>(AVISOS[0].umbral);
  const [plantilla, setPlantilla] = useState<PlantillaAviso>(PLANTILLA_VACIA);
  const [carga, setCarga] = useState<"cargando" | "listo" | "error">("cargando");
  const [intento, setIntento] = useState(0);
  const [errores, setErrores] = useState<ErroresPlantilla>({});
  const [guardando, setGuardando] = useState(false);
  const [resultado, setResultado] = useState<"guardado" | "fallo" | null>(null);
  const asuntoRef = useRef<HTMLInputElement>(null);
  const cuerpoRef = useRef<HTMLTextAreaElement>(null);
  const ultimoCampo = useRef<"asunto" | "cuerpo">("cuerpo");

  useEffect(() => {
    let vigente = true;
    repo
      .obtener(umbral)
      .then((p) => {
        if (!vigente) return;
        setPlantilla(p);
        setErrores({});
        setCarga("listo");
      })
      .catch(() => vigente && setCarga("error"));
    return () => {
      vigente = false;
    };
  }, [repo, umbral, intento]);

  const reintentar = useCallback(() => {
    setCarga("cargando");
    setIntento((n) => n + 1);
  }, []);

  const cambiar = (campo: CampoPlantilla, valor: string) => {
    setPlantilla((p) => ({ ...p, [campo]: valor }));
    setErrores((e) => ({ ...e, [campo]: undefined }));
    setResultado(null);
  };

  /** Inserta el dato donde está el cursor del último campo que se editó. */
  const insertar = (nombre: string) => {
    const campo = ultimoCampo.current;
    const el = campo === "asunto" ? asuntoRef.current : cuerpoRef.current;
    const token = `{{${nombre}}}`;
    const valor = plantilla[campo];
    const ini = el?.selectionStart ?? valor.length;
    const fin = el?.selectionEnd ?? ini;
    cambiar(campo, valor.slice(0, ini) + token + valor.slice(fin));
    requestAnimationFrame(() => {
      el?.focus();
      el?.setSelectionRange(ini + token.length, ini + token.length);
    });
  };

  const guardar = async () => {
    const e = validarPlantilla(plantilla);
    setErrores(e);
    setResultado(null);
    if (Object.keys(e).length > 0) return;
    setGuardando(true);
    try {
      await repo.guardar(plantilla, umbral);
      setResultado("guardado");
    } catch {
      setResultado("fallo");
    } finally {
      setGuardando(false);
    }
  };

  const status: UiStatus = carga === "cargando" ? "loading" : carga === "error" ? "error" : "ready";
  const hayErrores = Object.values(errores).some(Boolean);
  const avisoActual = AVISOS.find((a) => a.umbral === umbral) ?? AVISOS[0];
  const copias = partirCorreos(plantilla.cc);
  const errorDe = (c: CampoPlantilla) => errores[c];

  return (
    <section aria-labelledby="titulo-avisos" className="flex min-w-0 flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-avisos"
        aria-labelledby="titulo-avisos"
        titulo="Avisos de cupo"
        descripcion="Correo que se envía cuando un cliente se acerca a agotar su cupo"
        icono="notificaciones"
      />

      <div role="group" aria-label="¿Cuál aviso quieres editar?" className="grid gap-2 sm:grid-cols-2">
        {AVISOS.map((a) => (
          <button
            key={a.umbral}
            type="button"
            aria-pressed={umbral === a.umbral}
            onClick={() => {
              setCarga("cargando");
              setUmbral(a.umbral);
            }}
            className={`flex flex-col items-start gap-0.5 rounded-[9px] border p-3 text-left transition-colors ${
              umbral === a.umbral
                ? "border-[color:var(--di-action)] bg-white shadow-[inset_0_0_0_1px_var(--di-action)]"
                : "border-[color:var(--di-border)] bg-white hover:border-[color:var(--di-action)]"
            }`}
          >
            <span className="text-sm font-bold text-[color:var(--di-text-primary)]">{a.titulo}</span>
            <span className={AYUDA_CLS}>{a.descripcion}</span>
          </button>
        ))}
      </div>

      <UiStateBoundary status={status} errorMessage="No se pudo cargar el aviso." onRetry={reintentar}>
        <div className="grid min-w-0 gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(18rem,24rem)]">
          <form
            noValidate
            className="flex min-w-0 flex-col gap-4"
            onSubmit={(ev) => {
              ev.preventDefault();
              void guardar();
            }}
          >
            {hayErrores ? (
              <InlineAlert tone="error" title="No se guardó el aviso">
                Revisa los campos marcados en rojo.
              </InlineAlert>
            ) : null}
            {resultado === "guardado" ? <InlineAlert tone="success">Listo: el aviso se guardó.</InlineAlert> : null}
            {resultado === "fallo" ? <InlineAlert tone="error">No se pudo guardar el aviso. Intenta de nuevo.</InlineAlert> : null}

            <Bloque titulo="1. ¿Quién recibe el correo?" ayuda="Escribe uno o varios correos separados por coma.">
              <Campo id={`${base}-destinatarios`} etiqueta="Para" error={errorDe("destinatarios")}>
                <input
                  id={`${base}-destinatarios`}
                  className={WIZARD_INPUT}
                  placeholder="operaciones@tuempresa.com"
                  value={plantilla.destinatarios}
                  aria-invalid={errorDe("destinatarios") ? true : undefined}
                  onChange={(e) => cambiar("destinatarios", e.target.value)}
                />
              </Campo>
              <Campo id={`${base}-cc`} etiqueta="Copia (opcional)" ayuda="Otros correos que también lo reciben." error={errorDe("cc")}>
                <input
                  id={`${base}-cc`}
                  className={WIZARD_INPUT}
                  placeholder="gerencia@tuempresa.com"
                  value={plantilla.cc}
                  aria-invalid={errorDe("cc") ? true : undefined}
                  onChange={(e) => cambiar("cc", e.target.value)}
                />
              </Campo>
            </Bloque>

            <Bloque
              titulo="2. ¿Qué dice el correo?"
              ayuda={`${avisoActual.titulo}: ${avisoActual.descripcion} Escribe el texto normal y usa los botones para poner datos que cambian solos, como el nombre del cliente.`}
            >
              <Campo id={`${base}-asunto`} etiqueta="Asunto" error={errorDe("asunto")}>
                <input
                  id={`${base}-asunto`}
                  ref={asuntoRef}
                  className={WIZARD_INPUT}
                  value={plantilla.asunto}
                  aria-invalid={errorDe("asunto") ? true : undefined}
                  onFocus={() => (ultimoCampo.current = "asunto")}
                  onChange={(e) => cambiar("asunto", e.target.value)}
                />
              </Campo>
              <Campo id={`${base}-cuerpo`} etiqueta="Mensaje" error={errorDe("cuerpo")}>
                <textarea
                  id={`${base}-cuerpo`}
                  ref={cuerpoRef}
                  rows={7}
                  className={WIZARD_INPUT}
                  value={plantilla.cuerpo}
                  aria-invalid={errorDe("cuerpo") ? true : undefined}
                  onFocus={() => (ultimoCampo.current = "cuerpo")}
                  onChange={(e) => cambiar("cuerpo", e.target.value)}
                />
              </Campo>
              <div className="flex flex-col gap-2">
                <p className="text-xs font-semibold text-[color:var(--di-text-secondary)]">Insertar un dato en el texto:</p>
                <div className="flex flex-wrap gap-2">
                  {VARIABLES_AVISO.map((v) => (
                    <button
                      key={v.nombre}
                      type="button"
                      title={v.ayuda}
                      onClick={() => insertar(v.nombre)}
                      className="rounded-full border border-[color:var(--di-border)] bg-[var(--di-surface-sunken)] px-3 py-1 text-xs font-semibold text-[color:var(--di-text-primary)] hover:border-[color:var(--di-action)]"
                    >
                      + {v.etiqueta}
                    </button>
                  ))}
                </div>
              </div>
            </Bloque>

            <div className="flex flex-wrap items-center gap-3">
              <Button type="submit" variant="primary" cargando={guardando}>
                Guardar aviso
              </Button>
              <span className={AYUDA_CLS}>Los cambios aplican a los próximos avisos que se envíen.</span>
            </div>
          </form>

          <aside aria-labelledby={`${base}-previa`} className="flex min-w-0 flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-white p-4 lg:sticky lg:top-4 lg:self-start">
            <div>
              <h2 id={`${base}-previa`} className="text-sm font-bold text-[color:var(--di-text-primary)]">
                Así lo recibe el cliente
              </h2>
              <p className={AYUDA_CLS}>Vista previa con datos de ejemplo.</p>
            </div>
            <div className="flex flex-col gap-2 rounded-[9px] bg-[var(--di-surface-sunken)] p-3 text-sm" data-testid="previa">
              <p>
                <span className="font-semibold">Para: </span>
                <span>{partirCorreos(plantilla.destinatarios).join(", ") || "—"}</span>
              </p>
              {copias.length > 0 ? (
                <p>
                  <span className="font-semibold">Copia: </span>
                  <span>{copias.join(", ")}</span>
                </p>
              ) : null}
              <p>
                <span className="font-semibold">Asunto: </span>
                <span data-testid="previa-asunto">{reemplazarConMuestra(plantilla.asunto) || "—"}</span>
              </p>
              <div className="mt-1 flex flex-col gap-2 border-t border-[color:var(--di-border)] pt-2" data-testid="previa-cuerpo">
                {parrafos(plantilla.cuerpo).length > 0 ? (
                  parrafos(plantilla.cuerpo).map((l, i) => <p key={i}>{reemplazarConMuestra(l)}</p>)
                ) : (
                  <p className="text-[color:var(--di-text-tertiary)]">Aquí aparecerá el mensaje.</p>
                )}
              </div>
            </div>
          </aside>
        </div>
      </UiStateBoundary>
    </section>
  );
}
