"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { Modal } from "@flit/ui/Modal";
import { SelectorSegmentado } from "@flit/ui/SelectorSegmentado";
import { FichasCorreo } from "./FichasCorreo";
import { useToast } from "../Toast";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { ApiError } from "@/lib/api";
import { formatearFechaHora } from "@/lib/formato";
import type { ConsultaGuardada } from "@/lib/reportes/consulta-personalizada";
import {
  DEMASIADOS_ENVIOS,
  DIAS_MES,
  DIAS_SEMANA,
  HORAS,
  MAX_ASUNTO,
  MAX_CUERPO,
  SIN_DIA,
  describirCalendario,
  erroresDelServidor,
  programacionEnvio,
  sinCorreos,
  validarMensaje,
  type CampoCorreos,
  type ErroresEnvio,
  type MensajeEnvio,
  type Periodicidad,
  type Programacion,
  type ProgramacionRepositorio,
  type ResultadoEnvio,
} from "@/lib/reportes/programacion";

const TEXTO_REEMPLAZADO = "El texto sugerido reemplazó el asunto y el cuerpo.";
const ERROR_TEXTO = "text-sm font-semibold text-[color:var(--kit-rojo)]";
const AYUDA = "text-xs text-[color:var(--di-text-tertiary)]";

interface Formulario {
  periodicidad: Periodicidad;
  diasSemana: number[];
  diaMes: number;
  hora: string;
  para: CampoCorreos;
  cc: CampoCorreos;
  asunto: string;
  cuerpo: string;
}

const NUEVO: Formulario = { periodicidad: "semanal", diasSemana: [], diaMes: 1, hora: "08:00", para: sinCorreos, cc: sinCorreos, asunto: "", cuerpo: "" };

function desde(p: Programacion): Formulario {
  return {
    periodicidad: p.periodicidad,
    diasSemana: p.diasSemana,
    diaMes: p.diaMes ?? 1,
    hora: p.hora,
    para: { correos: p.para, texto: "" },
    cc: { correos: p.cc, texto: "" },
    asunto: p.asunto,
    cuerpo: p.cuerpo ?? "",
  };
}

/** Lo que se le dice a la persona cuando el servidor no lo explica por campo. */
function mensajeGeneral(error: unknown, generico: string): string {
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) {
    const primero = Object.values(error.errores ?? {})[0]?.[0];
    if (primero) return primero;
    if (error.status === 429) return DEMASIADOS_ENVIOS;
  }
  return generico;
}

export interface ProgramarEnvioProps {
  /** Consulta propia ya guardada: se programa lo que ella tiene, no lo que haya en pantalla. */
  consulta: ConsultaGuardada;
  superAdmin?: boolean;
  repo?: ProgramacionRepositorio;
  onCerrar: () => void;
}

/** Modal «Programar envío» (HU #15175) con «Enviar ahora» (HU #15176). Se monta al abrirlo y se desmonta al cerrarlo. */
export function ProgramarEnvio({ consulta, superAdmin = false, repo = programacionEnvio, onCerrar }: ProgramarEnvioProps) {
  const base = useId();
  const avisar = useToast().show;
  const cuerpoRef = useRef<HTMLDivElement>(null);
  const [carga, setCarga] = useState<{ actual: Programacion | null } | "error" | null>(null);
  const [intento, setIntento] = useState(0);
  const [form, setForm] = useState<Formulario>(NUEVO);
  const [errores, setErrores] = useState<ErroresEnvio>({});
  const [fallo, setFallo] = useState("");
  const [nota, setNota] = useState("");
  const [guardando, setGuardando] = useState(false);
  const [sugiriendo, setSugiriendo] = useState(false);
  const [revision, setRevision] = useState(0);
  const [porEnviar, setPorEnviar] = useState<MensajeEnvio | null>(null);
  const [enviando, setEnviando] = useState(false);
  const [resultado, setResultado] = useState<ResultadoEnvio | null>(null);

  useEffect(() => {
    let vigente = true;
    repo
      .obtener(consulta.id)
      .then((actual) => {
        if (!vigente) return;
        if (actual) setForm(desde(actual));
        setCarga({ actual });
      })
      .catch(() => vigente && setCarga("error"));
    return () => {
      vigente = false;
    };
  }, [repo, consulta.id, intento]);

  // Tras un intento con errores, el foco va al primer campo marcado (y el scroll del modal lo deja a la vista).
  useEffect(() => {
    if (revision) cuerpoRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
  }, [revision]);

  const cambiar = (parcial: Partial<Formulario>) => {
    setForm((f) => ({ ...f, ...parcial }));
    setErrores((e) => {
      const quedan = { ...e };
      for (const campo of Object.keys(parcial)) delete quedan[campo as keyof ErroresEnvio];
      return quedan;
    });
    setFallo("");
    setResultado(null);
  };

  const marcar = (nuevos: ErroresEnvio) => {
    setErrores(nuevos);
    setRevision((n) => n + 1);
  };

  const guardar = async () => {
    if (guardando) return;
    const { errores: malos, mensaje } = validarMensaje(form.para, form.cc, form.asunto, form.cuerpo);
    if (form.periodicidad === "semanal" && form.diasSemana.length === 0) malos.diasSemana = SIN_DIA;
    setFallo("");
    setNota("");
    setResultado(null);
    if (Object.keys(malos).length) return marcar(malos);
    setErrores({});
    setGuardando(true);
    try {
      const guardada = await repo.guardar(consulta.id, {
        ...mensaje,
        periodicidad: form.periodicidad,
        diasSemana: form.periodicidad === "semanal" ? form.diasSemana : [],
        diaMes: form.periodicidad === "mensual" ? form.diaMes : null,
        hora: form.hora,
      });
      const copia = guardada.cc.length ? ` Con copia a ${guardada.cc.join(", ")} (aparece en «Para»).` : "";
      avisar(`Envío programado: ${describirCalendario(guardada)} (hora de Colombia).${copia}`);
      onCerrar();
    } catch (e) {
      const porCampo = erroresDelServidor(e);
      if (Object.keys(porCampo).length) marcar(porCampo);
      else setFallo(mensajeGeneral(e, "No se pudo guardar el envío. Intente de nuevo."));
      setGuardando(false);
    }
  };

  /** El calendario no cuenta para enviar ya: solo destinatarios y asunto. */
  const pedirEnvio = () => {
    const { errores: malos, mensaje } = validarMensaje(form.para, form.cc, form.asunto, form.cuerpo);
    setFallo("");
    setNota("");
    setResultado(null);
    if (Object.keys(malos).length) return marcar(malos);
    setErrores({});
    setPorEnviar(mensaje);
  };

  const enviar = async () => {
    if (!porEnviar || enviando) return;
    setEnviando(true);
    try {
      setResultado(await repo.enviarAhora(consulta.id, porEnviar));
    } catch (e) {
      const porCampo = erroresDelServidor(e);
      if (Object.keys(porCampo).length) marcar(porCampo);
      else setFallo(mensajeGeneral(e, "No se pudo enviar el correo. Intente de nuevo."));
    } finally {
      setEnviando(false);
      setPorEnviar(null);
    }
  };

  const sugerir = async () => {
    setSugiriendo(true);
    setFallo("");
    setNota("");
    try {
      const texto = await repo.textoSugerido();
      cambiar({ asunto: texto.asunto, cuerpo: texto.cuerpo });
      setNota(TEXTO_REEMPLAZADO);
    } catch {
      setFallo("No se pudo traer el texto sugerido. Intente de nuevo.");
    } finally {
      setSugiriendo(false);
    }
  };

  const listo = carga !== null && carga !== "error";
  const actual = listo ? carga.actual : null;
  const alcance = !superAdmin
    ? ""
    : consulta.filtros.tenantId
      ? "El correo lleva datos solo de la compañía elegida en la consulta guardada."
      : "El correo lleva datos de todas las compañías.";

  return (
    <>
    <Modal
      open
      title="Programar envío"
      icono="calendario"
      description={`«${consulta.nombre}» llegará por correo.`}
      size="lg"
      busy={guardando || enviando}
      onClose={onCerrar}
      footer={
        <div className="flex flex-col gap-2">
          {fallo ? <InlineAlert tone="error">{fallo}</InlineAlert> : null}
          {resultado ? (
            <InlineAlert tone={resultado.enviado ? "success" : "info"}>
              {resultado.mensaje}
              {resultado.cc.length ? " La copia aparece en «Para»." : ""}
            </InlineAlert>
          ) : null}
          {guardando ? <VehicleLoader label="Guardando…" /> : null}
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={onCerrar} disabled={guardando}>
              Cancelar
            </Button>
            <Button variant="secondary" onClick={pedirEnvio} disabled={!listo || guardando}>
              Enviar ahora
            </Button>
            <Button onClick={() => void guardar()} disabled={!listo} cargando={guardando}>
              Guardar envío
            </Button>
          </div>
        </div>
      }
    >
      {carga === null ? <VehicleLoader label="Cargando la programación…" /> : null}
      {carga === "error" ? (
        <div className="flex flex-col items-start gap-3">
          <InlineAlert tone="error">No se pudo cargar la programación de esta consulta.</InlineAlert>
          <Button
            variant="secondary"
            size="sm"
            onClick={() => {
              setCarga(null);
              setIntento((n) => n + 1);
            }}
          >
            Reintentar
          </Button>
        </div>
      ) : null}
      {listo ? (
        <div ref={cuerpoRef} className="flex flex-col gap-4 pb-1">
          <p className="text-sm text-[color:var(--di-text-secondary)]">
            Se programa la consulta tal como está guardada: los cambios de la pantalla que no haya guardado no van. El correo lleva la tabla en el
            cuerpo, hasta 200 filas, sin Excel adjunto. {alcance}
          </p>
          <p className="text-sm font-semibold text-[color:var(--di-text-primary)]">
            {!actual
              ? "Esta consulta todavía no se envía por correo."
              : `Se envía ${describirCalendario(actual)} (hora de Colombia).${actual.proximaEjecucion ? ` Próximo envío: ${formatearFechaHora(actual.proximaEjecucion)}.` : ""}${
                  actual.ultimoEnvio ? ` Último envío: ${formatearFechaHora(actual.ultimoEnvio)}.` : ""
                }`}
          </p>

          <div className="grid gap-3 sm:grid-cols-2">
            <div className="flex flex-col gap-1">
              <span className={WIZARD_LABEL}>Periodicidad</span>
              <SelectorSegmentado<Periodicidad>
                etiqueta="Periodicidad"
                valor={form.periodicidad}
                onCambio={(periodicidad) => cambiar({ periodicidad })}
                opciones={[
                  { valor: "semanal", label: "Semanal" },
                  { valor: "mensual", label: "Mensual" },
                ]}
                className="self-start"
              />
              {errores.periodicidad ? (
                <p role="alert" className={ERROR_TEXTO}>
                  {errores.periodicidad}
                </p>
              ) : null}
            </div>
            <div className="flex flex-col gap-1">
              <label htmlFor={`${base}-hora`} className={WIZARD_LABEL}>
                Hora (Colombia)
              </label>
              <select
                id={`${base}-hora`}
                className={WIZARD_INPUT}
                value={form.hora}
                aria-invalid={errores.hora ? true : undefined}
                onChange={(e) => cambiar({ hora: e.target.value })}
              >
                {HORAS.map((h) => (
                  <option key={h} value={h}>
                    {h}
                  </option>
                ))}
              </select>
              {errores.hora ? (
                <p role="alert" className={ERROR_TEXTO}>
                  {errores.hora}
                </p>
              ) : null}
            </div>
          </div>

          {form.periodicidad === "semanal" ? (
            <fieldset className="flex min-w-0 flex-col gap-1 border-0 p-0" aria-describedby={errores.diasSemana ? `${base}-dias-error` : undefined}>
              <legend className={`${WIZARD_LABEL} mb-1 p-0`}>Días de la semana</legend>
              <div className="flex flex-wrap gap-1.5">
                {DIAS_SEMANA.map((d) => {
                  const marcado = form.diasSemana.includes(d.valor);
                  return (
                    <label
                      key={d.valor}
                      className={`relative inline-flex min-h-11 min-w-[3.25rem] cursor-pointer items-center justify-center rounded-full border px-3 text-sm font-semibold focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[var(--di-action)] ${
                        marcado
                          ? "border-[color:var(--kit-tinta)] bg-[color:var(--kit-tinta)] text-[color:var(--di-on-accent)]"
                          : "border-[color:var(--di-border-control)] text-[color:var(--di-text-primary)] hover:bg-[color:var(--kit-hover)]"
                      }`}
                    >
                      <input
                        type="checkbox"
                        className="absolute inset-0 cursor-pointer opacity-0"
                        aria-label={d.nombre}
                        aria-invalid={errores.diasSemana ? true : undefined}
                        checked={marcado}
                        onChange={() =>
                          cambiar({ diasSemana: marcado ? form.diasSemana.filter((x) => x !== d.valor) : [...form.diasSemana, d.valor].sort((a, b) => a - b) })
                        }
                      />
                      <span aria-hidden="true">{d.corto}</span>
                    </label>
                  );
                })}
              </div>
              {errores.diasSemana ? (
                <p id={`${base}-dias-error`} role="alert" className={ERROR_TEXTO}>
                  {errores.diasSemana}
                </p>
              ) : null}
            </fieldset>
          ) : (
            <div className="flex flex-col gap-1">
              <label htmlFor={`${base}-dia`} className={WIZARD_LABEL}>
                Día del mes
              </label>
              <select
                id={`${base}-dia`}
                className={WIZARD_INPUT}
                value={form.diaMes}
                aria-invalid={errores.diaMes ? true : undefined}
                onChange={(e) => cambiar({ diaMes: Number(e.target.value) })}
              >
                {DIAS_MES.map((d) => (
                  <option key={d} value={d}>
                    {d}
                  </option>
                ))}
              </select>
              {errores.diaMes ? (
                <p role="alert" className={ERROR_TEXTO}>
                  {errores.diaMes}
                </p>
              ) : null}
            </div>
          )}

          <FichasCorreo etiqueta="Para" ayuda="Enter o coma para agregar. Máximo 10 correos entre Para y CC." valor={form.para} error={errores.para} onCambio={(para) => cambiar({ para })} />
          <FichasCorreo
            etiqueta="CC (opcional)"
            ayuda="Reciben el mismo correo, pero no como copia aparte: aparecen en «Para», a la vista de todos."
            valor={form.cc}
            error={errores.cc}
            onCambio={(cc) => cambiar({ cc })}
          />
          <p className={AYUDA}>Los correos que escriba son datos personales: solo se usan para este envío.</p>

          <div className="flex flex-wrap items-center justify-between gap-2">
            <p role="status" className="text-sm font-semibold text-[color:var(--di-text-primary)]">
              {nota}
            </p>
            <Button variant="ghost" size="sm" onClick={() => void sugerir()} cargando={sugiriendo}>
              Texto sugerido
            </Button>
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-asunto`} className={WIZARD_LABEL}>
              Asunto
            </label>
            <input
              id={`${base}-asunto`}
              className={WIZARD_INPUT}
              value={form.asunto}
              maxLength={MAX_ASUNTO}
              aria-invalid={errores.asunto ? true : undefined}
              aria-describedby={errores.asunto ? `${base}-asunto-error` : undefined}
              onChange={(e) => cambiar({ asunto: e.target.value })}
            />
            {errores.asunto ? (
              <p id={`${base}-asunto-error`} role="alert" className={ERROR_TEXTO}>
                {errores.asunto}
              </p>
            ) : null}
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={`${base}-cuerpo`} className={WIZARD_LABEL}>
              Cuerpo del correo
            </label>
            <textarea
              id={`${base}-cuerpo`}
              className={`${WIZARD_INPUT} min-h-40`}
              rows={7}
              value={form.cuerpo}
              maxLength={MAX_CUERPO}
              aria-invalid={errores.cuerpo ? true : undefined}
              aria-describedby={`${base}-variables${errores.cuerpo ? ` ${base}-cuerpo-error` : ""}`}
              onChange={(e) => cambiar({ cuerpo: e.target.value })}
            />
            <p id={`${base}-variables`} className={AYUDA}>
              Puede usar {"{{consulta}}"}, {"{{fecha}}"}, {"{{total}}"} y {"{{tabla}}"}. Sin {"{{tabla}}"}, la tabla va al final.
            </p>
            {errores.cuerpo ? (
              <p id={`${base}-cuerpo-error`} role="alert" className={ERROR_TEXTO}>
                {errores.cuerpo}
              </p>
            ) : null}
          </div>
          <p className={AYUDA}>Para detener el envío, borre esta consulta en «Acciones».</p>
        </div>
      ) : null}
    </Modal>

    <Modal
      open={porEnviar !== null}
      title="Enviar ahora"
      size="sm"
      busy={enviando}
      onClose={() => setPorEnviar(null)}
      footer={
        <div className="flex flex-col gap-2">
          {enviando ? <VehicleLoader label="Enviando…" /> : null}
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setPorEnviar(null)} disabled={enviando}>
              No enviar
            </Button>
            <Button onClick={() => void enviar()} cargando={enviando}>
              Sí, enviar ahora
            </Button>
          </div>
        </div>
      }
    >
      {porEnviar ? (
        <div className="flex flex-col gap-2 text-sm text-[color:var(--di-text-secondary)]">
          <p>Se enviará un correo de verdad, con las filas de este momento, a:</p>
          <p className="break-all font-semibold text-[color:var(--di-text-primary)]">{porEnviar.para.join(", ")}</p>
          {porEnviar.cc.length ? <p className="break-all">Con copia a {porEnviar.cc.join(", ")} (aparece en «Para», no como copia aparte).</p> : null}
          <p>No guarda ni cambia la programación.</p>
        </div>
      ) : null}
    </Modal>
    </>
  );
}
