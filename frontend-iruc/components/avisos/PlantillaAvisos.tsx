"use client";

import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { avisos as avisosPorDefecto } from "@/lib/avisos/muestra";
import type { AvisosRepositorio } from "@/lib/avisos/repositorio";
import { PLANTILLA_VACIA, VARIABLES_AVISO, type CampoPlantilla, type ErroresPlantilla, type PlantillaAviso } from "@/lib/avisos/tipos";
import { partirCorreos, reemplazarConMuestra, validarPlantilla, variablesDesconocidas } from "@/lib/avisos/validacion";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";

const ERROR_CLS = "text-xs font-medium text-flit-alert";

function Campo({ id, etiqueta, ayuda, error, children }: { id: string; etiqueta: string; ayuda?: string; error?: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className={WIZARD_LABEL}>
        {etiqueta}
      </label>
      {children}
      {ayuda ? (
        <span id={`${id}-ayuda`} className="text-xs text-[color:var(--di-text-tertiary)]">
          {ayuda}
        </span>
      ) : null}
      {error ? (
        <span id={`${id}-error`} role="alert" className={ERROR_CLS}>
          {error}
        </span>
      ) : null}
    </div>
  );
}

/** Plantilla de avisos de cupo: destinatarios, CC, asunto y cuerpo con variables, y vista previa con datos de muestra. */
export function PlantillaAvisos({ repo = avisosPorDefecto }: { repo?: AvisosRepositorio }) {
  const base = useId();
  const [plantilla, setPlantilla] = useState<PlantillaAviso>(PLANTILLA_VACIA);
  const [carga, setCarga] = useState<"cargando" | "listo" | "error">("cargando");
  const [intento, setIntento] = useState(0);
  const [errores, setErrores] = useState<ErroresPlantilla>({});
  const [guardando, setGuardando] = useState(false);
  const [resultado, setResultado] = useState<"guardado" | "fallo" | null>(null);
  const [previa, setPrevia] = useState(false);

  useEffect(() => {
    let vigente = true;
    repo
      .obtener()
      .then((p) => {
        if (!vigente) return;
        setPlantilla(p);
        setCarga("listo");
      })
      .catch(() => vigente && setCarga("error"));
    return () => {
      vigente = false;
    };
  }, [repo, intento]);

  const reintentar = useCallback(() => {
    setCarga("cargando");
    setIntento((n) => n + 1);
  }, []);

  const cambiar = (campo: CampoPlantilla, valor: string) => {
    setPlantilla((p) => ({ ...p, [campo]: valor }));
    setErrores((e) => ({ ...e, [campo]: undefined }));
    setResultado(null);
  };

  const guardar = async () => {
    const e = validarPlantilla(plantilla);
    setErrores(e);
    setResultado(null);
    if (Object.keys(e).length > 0) return;
    setGuardando(true);
    try {
      await repo.guardar(plantilla);
      setResultado("guardado");
    } catch {
      setResultado("fallo");
    } finally {
      setGuardando(false);
    }
  };

  const desconocidas = [...new Set([...variablesDesconocidas(plantilla.asunto), ...variablesDesconocidas(plantilla.cuerpo)])];
  const status: UiStatus = carga === "cargando" ? "loading" : carga === "error" ? "error" : "ready";
  const hayErrores = Object.values(errores).some(Boolean);
  const campoProps = (c: CampoPlantilla) => ({
    id: `${base}-${c}`,
    "aria-invalid": errores[c] ? true : undefined,
    "aria-describedby": errores[c] ? `${base}-${c}-error` : undefined,
  });

  return (
    <section aria-labelledby="titulo-avisos" className="flex flex-col gap-4">
      <CabeceraModulo
        as="section"
        tituloId="titulo-avisos"
        aria-labelledby="titulo-avisos"
        titulo="Plantilla de avisos"
        descripcion="Mensaje que se envía al llegar al 80% y al 100% del cupo"
        icono="notificaciones"
      />

      <UiStateBoundary status={status} errorMessage="No se pudo cargar la plantilla de avisos." onRetry={reintentar}>
        <form
          noValidate
          className="flex flex-col gap-4"
          onSubmit={(ev) => {
            ev.preventDefault();
            void guardar();
          }}
        >
          {hayErrores ? (
            <InlineAlert tone="error" title="No se guardó la plantilla">
              Corrige los campos marcados e intenta de nuevo.
            </InlineAlert>
          ) : null}
          {resultado === "guardado" ? <InlineAlert tone="success">La plantilla de avisos se guardó.</InlineAlert> : null}
          {resultado === "fallo" ? <InlineAlert tone="error">No se pudo guardar la plantilla. Intenta de nuevo.</InlineAlert> : null}

          <div className="grid gap-4 md:grid-cols-2">
            <Campo id={`${base}-destinatarios`} etiqueta="Destinatarios" ayuda="Correos separados por coma." error={errores.destinatarios}>
              <input {...campoProps("destinatarios")} className={WIZARD_INPUT} value={plantilla.destinatarios} onChange={(e) => cambiar("destinatarios", e.target.value)} />
            </Campo>
            <Campo id={`${base}-cc`} etiqueta="Con copia (CC)" ayuda="Opcional, separados por coma." error={errores.cc}>
              <input {...campoProps("cc")} className={WIZARD_INPUT} value={plantilla.cc} onChange={(e) => cambiar("cc", e.target.value)} />
            </Campo>
          </div>
          <Campo id={`${base}-asunto`} etiqueta="Asunto" error={errores.asunto}>
            <input {...campoProps("asunto")} className={WIZARD_INPUT} value={plantilla.asunto} onChange={(e) => cambiar("asunto", e.target.value)} />
          </Campo>
          <Campo id={`${base}-cuerpo`} etiqueta="Cuerpo" error={errores.cuerpo}>
            <textarea {...campoProps("cuerpo")} rows={6} className={WIZARD_INPUT} value={plantilla.cuerpo} onChange={(e) => cambiar("cuerpo", e.target.value)} />
          </Campo>

          <div className="flex flex-col gap-1">
            <p className={WIZARD_LABEL}>Variables disponibles</p>
            <ul className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-[color:var(--di-text-tertiary)]">
              {VARIABLES_AVISO.map((v) => (
                <li key={v.nombre}>
                  <code>{`{{${v.nombre}}}`}</code> · {v.ayuda}
                </li>
              ))}
            </ul>
          </div>

          {desconocidas.length > 0 ? (
            <InlineAlert tone="warning" title="Variables desconocidas">
              {desconocidas.map((d) => `{{${d}}}`).join(", ")}. Con ellas la plantilla no se puede guardar.
            </InlineAlert>
          ) : null}

          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" onClick={() => setPrevia((v) => !v)} aria-expanded={previa}>
              {previa ? "Ocultar vista previa" : "Vista previa"}
            </Button>
            <Button type="submit" variant="primary" cargando={guardando}>
              Guardar plantilla
            </Button>
          </div>
        </form>

        {previa ? (
          <section aria-labelledby={`${base}-previa`} className="flex flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4">
            <h2 id={`${base}-previa`} className="text-base font-semibold text-[color:var(--di-text-primary)]">
              Vista previa con datos de muestra
            </h2>
            <dl className="flex flex-col gap-1 text-sm text-[color:var(--di-text-primary)]">
              <div>
                <dt className="inline font-semibold">Para: </dt>
                <dd className="inline">{partirCorreos(plantilla.destinatarios).join(", ") || "—"}</dd>
              </div>
              {partirCorreos(plantilla.cc).length > 0 ? (
                <div>
                  <dt className="inline font-semibold">CC: </dt>
                  <dd className="inline">{partirCorreos(plantilla.cc).join(", ")}</dd>
                </div>
              ) : null}
              <div>
                <dt className="inline font-semibold">Asunto: </dt>
                <dd className="inline" data-testid="previa-asunto">
                  {reemplazarConMuestra(plantilla.asunto) || "—"}
                </dd>
              </div>
            </dl>
            <p className="whitespace-pre-wrap text-sm text-[color:var(--di-text-primary)]" data-testid="previa-cuerpo">
              {reemplazarConMuestra(plantilla.cuerpo) || "—"}
            </p>
          </section>
        ) : null}
      </UiStateBoundary>
    </section>
  );
}
