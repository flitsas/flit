"use client";

// «Programar envío» de una consulta guardada (Reportes 2.0, ronda 2): la consulta llega por correo cada semana o cada
// mes, a la hora de Colombia que se elija.
//
// Frente 7 (épica #15065): Para y CC, varios días de la semana, asunto, cuerpo editable con {{tabla}}, vista previa a la
// derecha con las filas reales, «Texto sugerido» (reglas fijas del servidor, sin IA), «Enviar ahora» (con confirmación:
// manda un correo de verdad) y «Guardar días».
//
// MISMO PATRÓN QUE TRÁMITES («Programación y alertas», `frontend/components/atom/modules/_reportes/scheduling/
// SchedulingPanel.tsx` + `ScheduleForm.tsx`): modal centrado con ícono de calendario, título y subtítulo; formulario en
// dos columnas desde `sm` (Periodicidad | Día · Hora | Formato), destinatarios en fichas («Presiona Enter o coma para
// agregar») y la casilla «Activo». Quien usa los dos productos encuentra la misma interacción para la misma tarea.
// Aquí se usa el `Modal` de `@flit/ui`: cuerpo con scroll propio y pie fijo, así «Guardar» sigue a la vista a 360 px.
//
// Como Trámites: la hora es un selector de horas en punto (00:00 … 23:00) y el máximo es de 10 destinatarios. Lo único
// distinto, aprobado por S0: el formato es siempre Excel (la consulta va como adjunto) y se puede pegar una lista
// entera de correos. Como en Trámites, un correo se valida al agregarlo (Enter, coma o salir del campo); si quedó uno inválido
// sin agregar, Guardar se apaga y el error está a la vista.

import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { ApiError } from "@/lib/api";
import { Icono } from "@flit/ui/Icono";
import { BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, ETIQUETA_CLS, INPUT_CLS, TEXTAREA_CLS } from "@/components/ui/estilos";
import {
  borrarProgramacion,
  enviarAhoraProgramacion,
  guardarProgramacion,
  listarProgramaciones,
  mensajeDeError,
  textoSugeridoProgramacion,
  vistaPreviaProgramacion,
  type VistaPreviaEnvio,
  type ConsultaProgramada,
  type GuardarProgramacion,
  type Periodicidad,
  type SavedQuery,
} from "@/lib/api/consultas-personalizadas";
import { formatoFechaHora } from "@/lib/format/date";

/** Día de la semana ISO, como el contrato §4: 1 = lunes … 7 = domingo. NO es el `DayOfWeek` de .NET (0 = domingo). */
export const DIAS_SEMANA: { valor: number; nombre: string; corto: string }[] = [
  { valor: 1, nombre: "Lunes", corto: "Lun" },
  { valor: 2, nombre: "Martes", corto: "Mar" },
  { valor: 3, nombre: "Miércoles", corto: "Mié" },
  { valor: 4, nombre: "Jueves", corto: "Jue" },
  { valor: 5, nombre: "Viernes", corto: "Vie" },
  { valor: 6, nombre: "Sábado", corto: "Sáb" },
  { valor: 7, nombre: "Domingo", corto: "Dom" },
];

const DIAS_MES = Array.from({ length: 28 }, (_, i) => i + 1);

export const MAX_DESTINATARIOS = 10;
/** El servidor acepta hasta 20.000 caracteres en el cuerpo (contrato §1). */
export const MAX_CUERPO = 20000;
/** Donde va la tabla en el cuerpo. */
export const MARCA_TABLA = "{{tabla}}";

/** Las variables que el servidor reemplaza en el cuerpo (contrato S3). */
export const VARIABLES_CUERPO: { marca: string; id: string; descripcion: string }[] = [
  { marca: MARCA_TABLA, id: "tabla", descripcion: "las primeras 10 filas; el resto va en el Excel adjunto. Úsala una sola vez" },
  { marca: "{{analisis}}", id: "analisis", descripcion: "el resumen de las filas de cada envío" },
  { marca: "{{empresa}}", id: "empresa", descripcion: "el nombre de la empresa elegida, por ejemplo Renting Colombia S.A.S" },
  { marca: "{{total}}", id: "total", descripcion: "cuántos comparendos trae el reporte" },
  { marca: "{{fecha}}", id: "fecha", descripcion: "la fecha del envío" },
];

/** Cómo se cuenta lo que contesta «Enviar ahora»: salió el correo (éxito), no había nada nuevo (neutro) o no salió (aviso). */
export type TonoAviso = "success" | "info" | "warning";
export function clasificarResultado(resultado: string): { texto: string; tono: TonoAviso } {
  const r = resultado.trim();
  if (/^Enviado/i.test(r)) return { texto: `Listo: ${r}`, tono: "success" };
  if (/^Sin novedades/i.test(r)) return { texto: r, tono: "info" };
  // Cualquier otro resultado es una frase de negocio de que no salió (p. ej. un problema temporal): se lee tal cual.
  return { texto: r, tono: "warning" };
}

/**
 * Una negativa de negocio del servidor a «Enviar ahora» (p. ej. el límite de 2 minutos entre envíos): trae su mensaje
 * en lenguaje de la empresa y se muestra tal cual, como aviso, no como falla. Los 401/403/404 sí son fallas.
 */
export const esNegativaDeNegocio = (e: unknown): boolean => e instanceof ApiError && e.status >= 400 && e.status < 500 && ![401, 403, 404].includes(e.status);

/** Con la empresa conocida, {{empresa}} se explica con su nombre real; sin ella, con el ejemplo. */
export function descripcionVariable(v: { id: string; descripcion: string }, empresaNombre: string | null | undefined): string {
  return v.id === "empresa" && empresaNombre ? `el nombre de la empresa elegida: ${empresaNombre}` : v.descripcion;
}

/** Cuando no hay nada nuevo desde el último envío, el servidor no manda el correo: no es una falla. */
export const esSinNovedades = (resultado: string | null | undefined): boolean => !!resultado && /^Sin novedades/i.test(resultado.trim());

/** Las horas que ofrece el selector, como en Trámites: en punto, de 00:00 a 23:00 («HH:mm», que es lo que guarda §4). */
export const HORAS: string[] = Array.from({ length: 24 }, (_, h) => `${String(h).padStart(2, "0")}:00`);

/**
 * Opciones de hora para un envío. Una programación vieja con minutos (p. ej. 11:20) conserva su hora como opción extra,
 * en su lugar del día: editarla por otra cosa no debe cambiarle la hora sin que nadie lo pida.
 */
export function opcionesHora(horaOriginal?: string | null): string[] {
  const extra = horaOriginal ? horaOriginal.slice(0, 5) : null;
  return extra && !HORAS.includes(extra) ? [...HORAS, extra].sort() : HORAS;
}

const CORREO = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;

/** Trocea lo pegado (coma, punto y coma, espacios o saltos de línea) en correos únicos, sin distinguir mayúsculas. */
export function separarCorreos(texto: string): { validos: string[]; invalidos: string[] } {
  const vistos = new Set<string>();
  const validos: string[] = [];
  const invalidos: string[] = [];
  for (const crudo of texto.split(/[\s,;]+/)) {
    const correo = crudo.trim().toLowerCase();
    if (!correo || vistos.has(correo)) continue;
    vistos.add(correo);
    (CORREO.test(correo) ? validos : invalidos).push(correo);
  }
  return { validos, invalidos };
}

const horaCorta = (hora: string) => hora.slice(0, 5);

/** Los días de un envío semanal: `diasSemana` del servidor, o el `diaSemana` de uno anterior al Frente 7. Ordenados y sin repetir. */
export function diasDe(p: Pick<ConsultaProgramada, "diaSemana"> & { diasSemana?: number[] }): number[] {
  const dias = p.diasSemana?.length ? p.diasSemana : p.diaSemana ? [p.diaSemana] : [];
  return [...new Set(dias)].filter((d) => d >= 1 && d <= 7).sort((a, b) => a - b);
}

/** «Cada lunes a las 07:00» / «Cada lunes y jueves a las 07:00» / «El día 5 de cada mes a las 07:00». */
export function describirFrecuencia(p: Pick<ConsultaProgramada, "periodicidad" | "diaSemana" | "diaMes" | "hora"> & { diasSemana?: number[] }): string {
  const hora = `a las ${horaCorta(p.hora)}`;
  if (p.periodicidad === "semanal") {
    const nombres = diasDe(p).map((v) => DIAS_SEMANA.find((d) => d.valor === v)!.nombre.toLowerCase());
    if (nombres.length === 0) return `Cada semana ${hora}`;
    const lista = nombres.length === 1 ? nombres[0] : `${nombres.slice(0, -1).join(", ")} y ${nombres[nombres.length - 1]}`;
    return `Cada ${lista} ${hora}`;
  }
  return `El día ${p.diaMes ?? 1} de cada mes ${hora}`;
}

interface Borrador {
  id?: string;
  periodicidad: Periodicidad;
  /** Varios días (ISO 1–7): el contrato §3 reemplaza al `diaSemana` único. */
  diasSemana: number[];
  diaMes: number;
  hora: string;
  /** La hora con la que llegó el envío al editarlo: si tiene minutos, sigue ofreciéndose. */
  horaOriginal?: string;
  destinatarios: string[];
  cc: string[];
  asunto: string;
  cuerpo: string;
  activa: boolean;
}

const BORRADOR_NUEVO: Borrador = { periodicidad: "semanal", diasSemana: [1], diaMes: 1, hora: "07:00", destinatarios: [], cc: [], asunto: "", cuerpo: "", activa: true };

function desde(p: ConsultaProgramada): Borrador {
  return {
    id: p.id,
    periodicidad: p.periodicidad,
    diasSemana: diasDe(p).length > 0 ? diasDe(p) : [1],
    diaMes: p.diaMes ?? 1,
    hora: horaCorta(p.hora),
    horaOriginal: horaCorta(p.hora),
    destinatarios: [...p.destinatarios],
    cc: [...(p.cc ?? [])],
    asunto: p.asunto ?? "",
    cuerpo: p.cuerpo ?? "",
    activa: p.activa,
  };
}

function aEntrada(consultaId: string, b: Borrador): GuardarProgramacion {
  return {
    id: b.id,
    consultaId,
    periodicidad: b.periodicidad,
    // Contrato §3: `diasSemana` reemplaza a `diaSemana`; el mensual no lleva días de la semana.
    diasSemana: b.periodicidad === "semanal" ? [...b.diasSemana].sort((x, y) => x - y) : [],
    diaMes: b.periodicidad === "mensual" ? b.diaMes : null,
    hora: b.hora,
    destinatarios: b.destinatarios,
    cc: b.cc,
    // Vacío = el servidor usa su asunto y su cuerpo de fábrica.
    asunto: b.asunto.trim() || null,
    cuerpo: b.cuerpo.trim() || null,
    // El Excel con todas las filas va siempre adjunto: no se puede quitar.
    adjuntarExcel: true,
    activa: b.activa,
  };
}

const PREFIJO = "cmp-query-programar";

/** «2 destinatarios» / «1 destinatario, con copia a 1». Lo que se lee en la confirmación de «Enviar ahora». */
function textoDestinatarios(b: Pick<Borrador, "destinatarios" | "cc">): string {
  const n = b.destinatarios.length;
  const para = n === 1 ? "1 destinatario" : `${n} destinatarios`;
  return b.cc.length > 0 ? `${para} (y ${b.cc.length} en copia)` : para;
}

/**
 * «Programar envío». El SuperAdmin arma y programa los reportes de cada empresa: con una empresa elegida usa el mismo
 * formulario que un admin de empresa (todas las llamadas llevan `?empresa=`); sin empresa no hay a quién programarle, y
 * el diálogo lo dice en vez de ofrecer un formulario que no podría guardar.
 */
export function ProgramarEnvio(props: {
  /** La consulta guardada (propia) cuyo envío se programa; `null` cierra el modal. */
  consulta: SavedQuery | null;
  empresa: string | null;
  /** Nombre de la empresa para la que se programa (cabecera del diálogo y explicación de {{empresa}}). */
  empresaNombre?: string | null;
  /** SuperAdmin sin empresa elegida. */
  sinEmpresa?: boolean;
  onCerrar: () => void;
}) {
  if (props.sinEmpresa)
    return (
      <Modal open={props.consulta !== null} onClose={props.onCerrar} title="Programar envío" icono="calendario" size="md">
        <div data-testid={`${PREFIJO}-sin-empresa`}>
          <InlineAlert tone="info">Elige una empresa para programar el envío</InlineAlert>
        </div>
      </Modal>
    );
  return <ProgramarEnvioDeEmpresa {...props} />;
}

function ProgramarEnvioDeEmpresa({
  consulta,
  empresa,
  empresaNombre = null,
  onCerrar,
}: {
  consulta: SavedQuery | null;
  empresa: string | null;
  empresaNombre?: string | null;
  onCerrar: () => void;
}) {
  const [todas, setTodas] = useState<ConsultaProgramada[] | null>(null);
  const [errorCarga, setErrorCarga] = useState<string | null>(null);
  const [recarga, setRecarga] = useState(0);
  const [borrador, setBorrador] = useState<Borrador | null>(null);
  const [guardando, setGuardando] = useState(false);
  // Quedó en el campo de destinatarios un correo que no se pudo agregar (inválido): bloquea Guardar, porque se leería
  // como incluido y no lo está. Solo se enciende tras un intento de agregar, que siempre deja su error a la vista.
  const [pendiente, setPendiente] = useState(false);
  const [errorGuardar, setErrorGuardar] = useState<string | null>(null);
  const [aviso, setAviso] = useState<string | null>(null);
  const [tonoAviso, setTonoAviso] = useState<TonoAviso>("success");
  const avisar = (texto: string | null, tono: TonoAviso = "success") => {
    setAviso(texto);
    setTonoAviso(tono);
  };
  // El mensaje del pie del formulario es una falla, o un aviso de negocio (p. ej. «espera 2 minutos»).
  const [pieEsAviso, setPieEsAviso] = useState(false);
  const [porBorrar, setPorBorrar] = useState<string | null>(null);
  // «Enviar ahora» manda un correo de verdad: se pide confirmación, en la tarjeta o en el pie del formulario.
  const [porEnviar, setPorEnviar] = useState<string | null>(null);
  const [confirmandoEnvio, setConfirmandoEnvio] = useState(false);
  const [errorTarjeta, setErrorTarjeta] = useState<{ id: string; mensaje: string; aviso?: boolean } | null>(null);
  // La tarjeta con una pausa o un borrado en vuelo: sus controles se apagan y el modal no se cierra.
  const [operando, setOperando] = useState<string | null>(null);
  const nuevoRef = useRef<HTMLButtonElement>(null);
  const enfocarNuevo = useRef(false);
  // Control de una tarjeta al que vuelve el foco tras pausar o borrar (se deshabilita mientras tanto y el foco se caía).
  const reenfocar = useRef<string | null>(null);

  const consultaId = consulta?.id ?? null;
  // La empresa vigente en cada momento y si el diálogo sigue vivo: una llamada que sigue a otra (guardar y luego enviar) no sale
  // con la empresa que había al empezar si ya cambió. Nada se guarda en un cierre viejo.
  const empresaRef = useRef(empresa);
  const vivo = useRef(true);
  useEffect(() => {
    empresaRef.current = empresa;
  });
  useEffect(() => {
    vivo.current = true;
    return () => {
      vivo.current = false;
    };
  }, []);
  // La consulta vigente, para descartar respuestas que lleguen de una consulta anterior.
  const vigente = useRef(consultaId);
  useEffect(() => {
    vigente.current = consultaId;
  }, [consultaId]);

  // Tras guardar, cancelar o borrar, el control que tenía el foco desaparece: el foco vuelve a «Nuevo envío».
  useEffect(() => {
    if (enfocarNuevo.current && nuevoRef.current) {
      enfocarNuevo.current = false;
      nuevoRef.current.focus();
      return;
    }
    if (reenfocar.current) {
      const control = document.querySelector<HTMLElement>(`[data-testid="${reenfocar.current}"]`);
      if (control && !(control as HTMLButtonElement).disabled) {
        reenfocar.current = null;
        control.focus();
      }
    }
  });

  useEffect(() => {
    if (!consultaId) return undefined;
    const controller = new AbortController();
    listarProgramaciones(empresa, controller.signal)
      .then((datos) => {
        if (controller.signal.aborted) return;
        setTodas(datos);
        setErrorCarga(null);
      })
      .catch((e: unknown) => {
        if (!controller.signal.aborted) setErrorCarga(mensajeDeError(e, "No se pudieron cargar los envíos programados."));
      });
    return () => controller.abort();
  }, [consultaId, empresa, recarga]);

  // Al cambiar de consulta, el modal arranca limpio.
  const [abiertaPara, setAbiertaPara] = useState(consultaId);
  if (abiertaPara !== consultaId) {
    setAbiertaPara(consultaId);
    setTodas(null);
    setErrorCarga(null);
    setBorrador(null);
    setAviso(null);
    setPorBorrar(null);
    setPorEnviar(null);
    setConfirmandoEnvio(false);
    setErrorTarjeta(null);
    setOperando(null);
    setPendiente(false);
    setErrorGuardar(null);
  }

  const deEsta = useMemo(() => (todas ?? []).filter((p) => p.consultaId === consultaId), [todas, consultaId]);

  const reemplazar = useCallback((p: ConsultaProgramada) => {
    setTodas((prev) => [...(prev ?? []).filter((x) => x.id !== p.id), p]);
  }, []);

  async function guardar(b: Borrador) {
    if (!consultaId) return;
    setGuardando(true);
    setErrorGuardar(null);
    try {
      const guardada = await guardarProgramacion(aEntrada(consultaId, b), empresa);
      if (vigente.current !== consultaId) return;
      reemplazar(guardada);
      setBorrador(null);
      setPendiente(false);
      enfocarNuevo.current = true;
      const n = b.destinatarios.length;
      avisar(`Listo: ${describirFrecuencia(guardada).toLowerCase()}, a ${n === 1 ? "1 destinatario" : `${n} destinatarios`}.`);
    } catch (e: unknown) {
      // El formulario se conserva: el error se lee junto a «Guardar» y se puede corregir sin volver a escribir.
      setPieEsAviso(false);
      setErrorGuardar(mensajeDeError(e, "No se pudo guardar el envío."));
    } finally {
      setGuardando(false);
    }
  }

  /** Guarda el formulario y manda el correo ya. Si guardar sale bien y enviar falla, el envío queda con su id: reintentar no lo duplica. */
  async function enviarDesdeFormulario(b: Borrador) {
    if (!consultaId) return;
    setGuardando(true);
    setErrorGuardar(null);
    setConfirmandoEnvio(false);
    // Un aviso de un envío anterior («Listo: Enviado…») no se queda junto al resultado de este.
    avisar(null);
    try {
      const guardada = await guardarProgramacion(aEntrada(consultaId, b), empresa);
      if (vigente.current !== consultaId) return;
      // Cambió la empresa mientras se guardaba: no se manda el correo (sería el envío de otra empresa).
      if (!vivo.current || empresaRef.current !== empresa) return;
      reemplazar(guardada);
      setBorrador({ ...b, id: guardada.id });
      const { resultado } = await enviarAhoraProgramacion(guardada.id, empresa);
      if (vigente.current !== consultaId) return;
      setBorrador(null);
      setPendiente(false);
      enfocarNuevo.current = true;
      const c = clasificarResultado(resultado);
      avisar(c.texto, c.tono);
      setRecarga((n) => n + 1);
    } catch (e: unknown) {
      setPieEsAviso(esNegativaDeNegocio(e));
      setErrorGuardar(mensajeDeError(e, "No se pudo enviar el correo."));
    } finally {
      setGuardando(false);
    }
  }

  async function enviarTarjeta(p: ConsultaProgramada) {
    if (operando) return;
    setErrorTarjeta(null);
    avisar(null);
    setOperando(p.id);
    reenfocar.current = `${PREFIJO}-enviar-ahora-${p.id}`;
    try {
      const { resultado } = await enviarAhoraProgramacion(p.id, empresa);
      if (vigente.current !== p.consultaId) return;
      setPorEnviar(null);
      const c = clasificarResultado(resultado);
      avisar(c.texto, c.tono);
      setRecarga((n) => n + 1);
    } catch (e: unknown) {
      if (vigente.current === p.consultaId) {
        // El mensaje reemplaza a la confirmación: «Sí, enviar ahora» no se queda abierta debajo de él.
        setPorEnviar(null);
        setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo enviar el correo."), aviso: esNegativaDeNegocio(e) });
      }
    } finally {
      setOperando(null);
    }
  }

  async function pausar(p: ConsultaProgramada, activa: boolean) {
    if (operando) return;
    setErrorTarjeta(null);
    setOperando(p.id);
    reenfocar.current = `${PREFIJO}-activo-${p.id}`;
    try {
      const guardada = await guardarProgramacion({ ...aEntrada(p.consultaId, desde(p)), activa }, empresa);
      if (vigente.current === p.consultaId) reemplazar(guardada);
    } catch (e: unknown) {
      if (vigente.current === p.consultaId) setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo cambiar el envío.") });
    } finally {
      setOperando(null);
    }
  }

  async function borrar(p: ConsultaProgramada) {
    if (operando) return;
    setErrorTarjeta(null);
    setOperando(p.id);
    // Si falla, el foco vuelve a «Borrar envío» (la confirmación sigue abierta y el error se lee en la tarjeta).
    reenfocar.current = `${PREFIJO}-borrar-si-${p.id}`;
    try {
      await borrarProgramacion(p.id, empresa);
      if (vigente.current !== p.consultaId) return;
      reenfocar.current = null;
      setTodas((prev) => (prev ?? []).filter((x) => x.id !== p.id));
      setPorBorrar(null);
      avisar("Envío borrado.");
      enfocarNuevo.current = true;
    } catch (e: unknown) {
      if (vigente.current === p.consultaId) setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo borrar el envío.") });
    } finally {
      setOperando(null);
    }
  }

  const puedeGuardar =
    !!borrador &&
    borrador.destinatarios.length > 0 &&
    // Semanal: al menos un día marcado, o no saldría nunca.
    (borrador.periodicidad === "mensual" || borrador.diasSemana.length > 0) &&
    borrador.cuerpo.length <= MAX_CUERPO &&
    !pendiente &&
    /^\d{2}:\d{2}$/.test(borrador.hora) &&
    !guardando;
  const cancelar = () => {
    setConfirmandoEnvio(false);
    setBorrador(null);
    setPendiente(false);
    setErrorGuardar(null);
    enfocarNuevo.current = true;
  };

  return (
    <Modal
      open={consulta !== null}
      onClose={onCerrar}
      title="Programar envío"
      icono="calendario"
      description={
        consulta ? (
          <>
            «{consulta.nombre}» llega por correo cuando tú digas, con el texto que tú escribas.
            {empresaNombre && (
              // Para quién se programa: el SuperAdmin arma reportes de varias empresas y no debe dudar de cuál es esta.
              <span
                className="mx-auto mt-2 block w-fit max-w-full rounded-[9px] bg-[var(--badge-info-bg)] px-3 py-1.5 text-base font-bold text-[color:var(--badge-info-fg)]"
                data-testid={`${PREFIJO}-para-empresa`}
              >
                Para: {empresaNombre}
              </span>
            )}
          </>
        ) : undefined
      }
      size="2xl"
      busy={guardando || operando !== null}
      footer={
        borrador ? (
          <div className="flex flex-col gap-2">
            {errorGuardar && (
              <div data-testid={`${PREFIJO}-error`} data-tono={pieEsAviso ? "aviso" : "error"}>
                <InlineAlert tone={pieEsAviso ? "warning" : "error"} compact>
                  {errorGuardar}
                </InlineAlert>
              </div>
            )}
            {confirmandoEnvio && (
              <div
                className="flex flex-wrap items-center gap-2 rounded-[9px] bg-[var(--badge-warning-bg)] p-2 text-xs text-[color:var(--badge-warning-fg)]"
                data-testid={`${PREFIJO}-confirmar-envio`}
                // Escape cancela la confirmación, no cierra el modal entero.
                onKeyDown={(e) => {
                  if (e.key !== "Escape") return;
                  e.stopPropagation();
                  setConfirmandoEnvio(false);
                }}
              >
                <span className="min-w-0 flex-1">
                  Se enviará ahora {empresaNombre ? `el reporte de ${empresaNombre}` : "el reporte"} a {textoDestinatarios(borrador)}, con las filas de este momento. Lo que cambiaste en el formulario se guarda.
                </span>
                <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold" onClick={() => setConfirmandoEnvio(false)}>
                  Cancelar
                </button>
                <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => void enviarDesdeFormulario(borrador)} data-testid={`${PREFIJO}-enviar-si`}>
                  Sí, enviar ahora
                </button>
              </div>
            )}
            <div className="flex flex-wrap justify-end gap-2">
              <button
                type="button"
                className="min-h-9 rounded-[9px] border border-[color:var(--di-border-control)] px-4 text-sm font-semibold text-flit-primary disabled:opacity-50"
                onClick={cancelar}
                disabled={guardando}
              >
                Cancelar
              </button>
              <button
                type="button"
                className="min-h-9 rounded-[9px] border border-[color:var(--di-border-control)] px-4 text-sm font-semibold text-flit-primary disabled:opacity-50"
                disabled={!puedeGuardar || confirmandoEnvio}
                onClick={() => setConfirmandoEnvio(true)}
                data-testid={`${PREFIJO}-enviar-ahora`}
              >
                Enviar ahora
              </button>
              <button
                type="button"
                className={BOTON_PRIMARIO_CLS}
                disabled={!puedeGuardar}
                aria-busy={guardando}
                onClick={() => borrador && void guardar(borrador)}
                data-testid={`${PREFIJO}-guardar`}
              >
                {guardando ? "Guardando…" : borrador.periodicidad === "semanal" ? "Guardar días" : "Guardar"}
              </button>
            </div>
          </div>
        ) : undefined
      }
    >
      <div className="flex flex-col gap-4" data-testid={PREFIJO}>
        {aviso && (
          // «Sin novedades» no es éxito ni error: el correo no salió porque no había nada nuevo (aviso neutro).
          <div data-testid={`${PREFIJO}-aviso`} data-tono={tonoAviso === "info" ? "neutro" : tonoAviso === "warning" ? "aviso" : "exito"}>
            <InlineAlert tone={tonoAviso} compact>
              {aviso}
            </InlineAlert>
          </div>
        )}

        {/* Arriba, lo que ya existe. */}
        <section aria-label="Envíos de esta consulta" className="flex flex-col gap-3">
          {errorCarga ? (
            <InlineAlert
              tone="error"
              title="No se pudieron cargar los envíos"
              action={
                <button type="button" className="font-semibold underline" onClick={() => setRecarga((n) => n + 1)}>
                  Reintentar
                </button>
              }
            >
              {errorCarga}
            </InlineAlert>
          ) : todas === null ? (
            <p className="min-h-16 text-sm text-[color:var(--di-text-tertiary)]" role="status">
              Cargando los envíos…
            </p>
          ) : deEsta.length === 0 ? (
            <p className="rounded-[9px] border border-dashed border-[color:var(--di-border)] px-4 py-4 text-sm text-[color:var(--di-text-tertiary)]" data-testid={`${PREFIJO}-vacio`}>
              Esta consulta todavía no se envía por correo.
            </p>
          ) : (
            <ul className="flex flex-col gap-3" data-testid={`${PREFIJO}-lista`}>
              {deEsta.map((p) => (
                <Tarjeta
                  key={p.id}
                  p={p}
                  confirmando={porBorrar === p.id}
                  ocupada={operando === p.id}
                  bloqueada={borrador !== null}
                  error={errorTarjeta?.id === p.id ? errorTarjeta.mensaje : null}
                  errorEsAviso={errorTarjeta?.id === p.id && !!errorTarjeta.aviso}
                  onEditar={() => {
                    setAviso(null);
                    setErrorGuardar(null);
                    setPendiente(false);
                    setBorrador(desde(p));
                  }}
                  confirmandoEnvio={porEnviar === p.id}
                  empresaNombre={empresaNombre}
                  onPausar={(activa) => void pausar(p, activa)}
                  onPedirEnvio={() => setPorEnviar(p.id)}
                  onCancelarEnvio={() => setPorEnviar(null)}
                  onEnviar={() => void enviarTarjeta(p)}
                  onPedirBorrado={() => setPorBorrar(p.id)}
                  onCancelarBorrado={() => setPorBorrar(null)}
                  onBorrar={() => void borrar(p)}
                />
              ))}
            </ul>
          )}
        </section>

        {/* Debajo, «Nuevo envío» o la edición en línea. */}
        {borrador ? (
            <Formulario borrador={borrador} onCambio={setBorrador} onPendiente={setPendiente} consultaId={consultaId} empresa={empresa} empresaNombre={empresaNombre} />
          ) : (
            <button
              ref={nuevoRef}
              type="button"
              className={`${BOTON_PRIMARIO_CLS} self-start`}
              // Sin la lista cargada no se ofrece crear: se podría duplicar un envío que ya existe sin verlo.
              disabled={todas === null}
              onClick={() => {
                setAviso(null);
                setErrorGuardar(null);
                setPendiente(false);
                setBorrador({ ...BORRADOR_NUEVO, destinatarios: [] });
              }}
              data-testid={`${PREFIJO}-nuevo`}
            >
              <Icono nombre="calendario" className="h-4 w-4" />
              Nuevo envío
            </button>
          )}
      </div>
    </Modal>
  );
}

function Formulario({
  borrador,
  onCambio,
  onPendiente,
  consultaId,
  empresa,
  empresaNombre = null,
}: {
  borrador: Borrador;
  onCambio: (b: Borrador) => void;
  onPendiente: (pendiente: boolean) => void;
  consultaId: string | null;
  empresa: string | null;
  empresaNombre?: string | null;
}) {
  const set = (parcial: Partial<Borrador>) => onCambio({ ...borrador, ...parcial });
  // Al abrir, el botón que tenía el foco («Nuevo envío» o «Editar») desaparece: el foco va al primer control.
  const raiz = useRef<HTMLFieldSetElement>(null);
  useEffect(() => {
    raiz.current?.querySelector<HTMLElement>("select, input, textarea, button")?.focus();
  }, []);
  // Para y CC pueden tener, cada uno, un correo inválido sin agregar: Guardar espera a que no quede ninguno.
  const [pendientes, setPendientes] = useState({ para: false, cc: false });
  const avisarPendiente = (campo: "para" | "cc") => (v: boolean) => setPendientes((p) => (p[campo] === v ? p : { ...p, [campo]: v }));
  const hayPendiente = pendientes.para || pendientes.cc;
  useEffect(() => onPendiente(hayPendiente), [hayPendiente, onPendiente]);
  // Al cerrar o cancelar el formulario, Guardar no queda apagado para la próxima vez.
  useEffect(() => () => onPendiente(false), [onPendiente]);
  const cuerpoRef = useRef<HTMLTextAreaElement>(null);
  const [sugiriendo, setSugiriendo] = useState(false);
  const [confirmarTexto, setConfirmarTexto] = useState(false);
  const [errorTexto, setErrorTexto] = useState<string | null>(null);

  const alternarDia = (valor: number) =>
    set({ diasSemana: borrador.diasSemana.includes(valor) ? borrador.diasSemana.filter((d) => d !== valor) : [...borrador.diasSemana, valor].sort((a, b) => a - b) });

  /** Pone una variable donde está el cursor (o al final), con el foco de vuelta en el cuerpo. */
  const insertar = (marca: string) => {
    const campo = cuerpoRef.current;
    const inicio = campo?.selectionStart ?? borrador.cuerpo.length;
    const fin = campo?.selectionEnd ?? inicio;
    const nuevo = `${borrador.cuerpo.slice(0, inicio)}${marca}${borrador.cuerpo.slice(fin)}`;
    set({ cuerpo: nuevo });
    requestAnimationFrame(() => {
      campo?.focus();
      campo?.setSelectionRange(inicio + marca.length, inicio + marca.length);
    });
  };

  async function pedirTextoSugerido() {
    if (!consultaId) return;
    setSugiriendo(true);
    setErrorTexto(null);
    setConfirmarTexto(false);
    try {
      const t = await textoSugeridoProgramacion(consultaId, empresa);
      set({ asunto: t.asunto, cuerpo: t.cuerpo });
    } catch (e: unknown) {
      setErrorTexto(mensajeDeError(e, "No se pudo armar el texto sugerido."));
    } finally {
      setSugiriendo(false);
    }
  }
  // Escribir algo y que un clic lo borre sería perder trabajo: si ya hay texto, se pregunta antes de reemplazar.
  const sugerir = () => (borrador.asunto.trim() || borrador.cuerpo.trim() ? setConfirmarTexto(true) : void pedirTextoSugerido());
  const sinTabla = borrador.cuerpo.trim().length > 0 && !borrador.cuerpo.includes(MARCA_TABLA);
  const tablaRepetida = borrador.cuerpo.split(MARCA_TABLA).length > 2;

  return (
    <fieldset
      ref={raiz}
      className="flex min-w-0 flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] p-4"
      data-testid={`${PREFIJO}-formulario`}
    >
      <legend className="px-1 text-sm font-semibold text-[color:var(--di-heading)]">{borrador.id ? "Editar envío" : "Nuevo envío"}</legend>

      <div className="grid grid-cols-1 gap-5 lg:grid-cols-2">
        <div className="flex min-w-0 flex-col gap-4">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <label className={ETIQUETA_CLS}>
              Periodicidad
              <select
                className={INPUT_CLS}
                value={borrador.periodicidad}
                onChange={(e) => set({ periodicidad: e.target.value as Periodicidad })}
                data-testid={`${PREFIJO}-periodicidad`}
              >
                <option value="semanal">Semanal</option>
                <option value="mensual">Mensual</option>
              </select>
            </label>

            <label className={ETIQUETA_CLS}>
              Hora (Colombia)
              <select className={INPUT_CLS} value={borrador.hora} onChange={(e) => set({ hora: e.target.value })} data-testid={`${PREFIJO}-hora`}>
                {opcionesHora(borrador.horaOriginal).map((h) => (
                  <option key={h} value={h}>
                    {h}
                  </option>
                ))}
              </select>
            </label>
          </div>

          {borrador.periodicidad === "semanal" ? (
            <fieldset className="flex min-w-0 flex-col gap-1.5 border-0 p-0" data-testid={`${PREFIJO}-dias`}>
              <legend className="p-0 text-[11px] font-semibold text-muted-foreground">Días de la semana</legend>
              <div className="flex flex-wrap gap-1.5">
                {DIAS_SEMANA.map((d) => {
                  const marcado = borrador.diasSemana.includes(d.valor);
                  return (
                    <label
                      key={d.valor}
                      className={`relative inline-flex min-h-10 min-w-[3.25rem] cursor-pointer items-center justify-center rounded-full border px-3 text-xs font-semibold transition focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-[var(--di-action)] ${
                        marcado
                          ? "border-[color:var(--di-action)] bg-[var(--di-accent-soft)] text-[color:var(--di-action)]"
                          : "border-[color:var(--di-border-control)] bg-card text-flit-primary hover:bg-secondary"
                      }`}
                    >
                      <input
                        type="checkbox"
                        className="absolute inset-0 cursor-pointer opacity-0"
                        checked={marcado}
                        onChange={() => alternarDia(d.valor)}
                        aria-label={d.nombre}
                        data-testid={`${PREFIJO}-dia-${d.valor}`}
                      />
                      <span aria-hidden>{d.corto}</span>
                    </label>
                  );
                })}
              </div>
              {borrador.diasSemana.length === 0 && (
                <p role="alert" className="text-xs font-medium text-destructive" data-testid={`${PREFIJO}-sin-dias`}>
                  Marca al menos un día: sin días el envío no saldría nunca.
                </p>
              )}
            </fieldset>
          ) : (
            <label className={ETIQUETA_CLS}>
              Día del mes (1-28)
              <select className={INPUT_CLS} value={borrador.diaMes} onChange={(e) => set({ diaMes: Number(e.target.value) })} data-testid={`${PREFIJO}-dia-mes`}>
                {DIAS_MES.map((d) => (
                  <option key={d} value={d}>
                    {d}
                  </option>
                ))}
              </select>
            </label>
          )}

          <Destinatarios campo="destinatarios" etiqueta="Para" valor={borrador.destinatarios} onCambio={(destinatarios) => set({ destinatarios })} onPendiente={avisarPendiente("para")} />
          <Destinatarios
            campo="cc"
            etiqueta="CC (opcional)"
            placeholder="copia@empresa.com"
            valor={borrador.cc}
            onCambio={(cc) => set({ cc })}
            onPendiente={avisarPendiente("cc")}
          />

          <label className={ETIQUETA_CLS}>
            Asunto
            <input
              type="text"
              className={INPUT_CLS}
              value={borrador.asunto}
              maxLength={200}
              placeholder="Reporte de comparendos — Mi empresa"
              onChange={(e) => set({ asunto: e.target.value })}
              data-testid={`${PREFIJO}-asunto`}
            />
          </label>

          <div className="flex min-w-0 flex-col gap-1.5">
            <div className="flex flex-wrap items-end justify-between gap-2">
              <label htmlFor={`${PREFIJO}-cuerpo`} className="text-[11px] font-semibold text-muted-foreground">
                Cuerpo del correo
              </label>
              <div className="flex flex-wrap gap-2">
                <button type="button" className={ACCION_TEXTO_CLS} onClick={sugerir} disabled={sugiriendo || !consultaId} aria-busy={sugiriendo} data-testid={`${PREFIJO}-texto-sugerido`}>
                  {sugiriendo ? "Armando…" : "Texto sugerido"}
                </button>
              </div>
            </div>
            {confirmarTexto && (
              <div
                className="flex flex-wrap items-center gap-2 rounded-[9px] bg-[var(--badge-warning-bg)] p-2 text-xs text-[color:var(--badge-warning-fg)]"
                data-testid={`${PREFIJO}-confirmar-texto`}
                onKeyDown={(e) => {
                  if (e.key !== "Escape") return;
                  e.stopPropagation();
                  setConfirmarTexto(false);
                }}
              >
                <span className="min-w-0 flex-1">El texto sugerido reemplaza el asunto y el cuerpo que escribiste.</span>
                <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold" onClick={() => setConfirmarTexto(false)}>
                  Conservar el mío
                </button>
                <button type="button" className="min-h-9 rounded-[9px] px-3 text-xs font-semibold underline" onClick={() => void pedirTextoSugerido()} data-testid={`${PREFIJO}-reemplazar-texto`}>
                  Reemplazar
                </button>
              </div>
            )}
            <textarea
              id={`${PREFIJO}-cuerpo`}
              ref={cuerpoRef}
              className={`${TEXTAREA_CLS} min-h-40`}
              rows={8}
              value={borrador.cuerpo}
              maxLength={MAX_CUERPO}
              placeholder={`Hola,\n\nEstos son los comparendos de la cuenta.\n\n${MARCA_TABLA}`}
              aria-describedby={`${PREFIJO}-cuerpo-ayuda`}
              onChange={(e) => set({ cuerpo: e.target.value })}
              data-testid={`${PREFIJO}-cuerpo`}
            />
            <div className="flex flex-col gap-1.5" data-testid={`${PREFIJO}-variables`}>
              <p id={`${PREFIJO}-cuerpo-ayuda`} className="text-[11px] text-muted-foreground">
                Toca una variable para ponerla donde está el cursor; el correo la reemplaza con el dato real. Sin texto, sale el cuerpo de siempre.
              </p>
              <ul className="m-0 flex list-none flex-wrap gap-1.5 p-0">
                {VARIABLES_CUERPO.map((v) => ({ ...v, descripcion: descripcionVariable(v, empresaNombre) })).map((v) => (
                  <li key={v.id}>
                    <button
                      type="button"
                      onClick={() => insertar(v.marca)}
                      title={`${v.marca}: ${v.descripcion}`}
                      aria-label={`Insertar ${v.marca}: ${v.descripcion}`}
                      className="min-h-9 rounded-full border border-[color:var(--di-border-control)] bg-card px-3 font-mono text-xs font-semibold text-[color:var(--di-action)] hover:bg-secondary focus-visible:outline-2 focus-visible:outline-[var(--di-action)]"
                      data-testid={`${PREFIJO}-insertar-${v.id}`}
                    >
                      {v.marca}
                    </button>
                  </li>
                ))}
              </ul>
              <dl className="m-0 grid grid-cols-1 gap-x-3 gap-y-0.5 text-[11px] text-muted-foreground sm:grid-cols-[auto_1fr]">
                {VARIABLES_CUERPO.map((v) => ({ ...v, descripcion: descripcionVariable(v, empresaNombre) })).map((v) => (
                  <div key={v.id} className="contents">
                    <dt className="font-mono font-semibold">{v.marca}</dt>
                    <dd className="m-0">{v.descripcion}</dd>
                  </div>
                ))}
              </dl>
            </div>
            {sinTabla && (
              <p role="status" className="text-xs font-medium text-[color:var(--badge-warning-fg)]" data-testid={`${PREFIJO}-sin-tabla`}>
                El cuerpo no tiene {MARCA_TABLA}: el correo saldría sin la tabla.
              </p>
            )}
            {tablaRepetida && (
              <p role="status" className="text-xs font-medium text-[color:var(--badge-warning-fg)]" data-testid={`${PREFIJO}-tabla-repetida`}>
                {MARCA_TABLA} va una sola vez: con más, la tabla saldría repetida.
              </p>
            )}
            {errorTexto && (
              <p role="alert" className="text-xs font-medium text-destructive" data-testid={`${PREFIJO}-error-texto`}>
                {errorTexto}
              </p>
            )}
          </div>

          <p className="m-0 text-sm text-flit-primary" data-testid={`${PREFIJO}-excel-fijo`}>
            Siempre va el Excel con todas las filas
          </p>

          <label className="flex min-h-9 items-center gap-2 text-sm text-flit-primary">
            <input
              type="checkbox"
              checked={borrador.activa}
              onChange={(e) => set({ activa: e.target.checked })}
              className="h-4 w-4 accent-flit-brand"
              data-testid={`${PREFIJO}-activo`}
            />
            Activo
          </label>
        </div>

        <VistaPrevia entrada={consultaId ? aEntrada(consultaId, borrador) : null} empresa={empresa} />
      </div>
    </fieldset>
  );
}

/** Los textos de acción dentro del formulario (como «Quitar este filtro» de la bandeja): enlace, no botón de relleno. */
const ACCION_TEXTO_CLS =
  "min-h-9 rounded-[9px] px-2 text-xs font-semibold text-[color:var(--di-action)] underline underline-offset-[3px] disabled:opacity-50 focus-visible:outline-2 focus-visible:outline-[var(--di-action)]";

/**
 * Vista previa a la derecha (a partir de `lg`; en celular va debajo): el correo tal como saldría, con las filas reales de
 * este momento. Lo arma el servidor (`POST …/vista-previa`, con el mismo cuerpo de guardar) 600 ms después de dejar de
 * escribir; mientras se actualiza se conserva lo anterior, atenuado, para que la pantalla no salte. El HTML va en un
 * `iframe` sin permisos: sus estilos no tocan los de la pantalla y nada de lo que traiga se ejecuta.
 */
/** El correo se arma a 600 px (más un margen): la vista previa lo escala para que quepa completo en la columna. */
const ANCHO_CORREO = 640;
const ALTO_VISTA = 416;

function VistaPrevia({ entrada, empresa }: { entrada: GuardarProgramacion | null; empresa: string | null }) {
  // Ancho que le queda a la vista previa; el correo se encoge a esa medida (nunca se agranda).
  const caja = useRef<HTMLDivElement>(null);
  const [anchoCaja, setAnchoCaja] = useState(0);
  useEffect(() => {
    const el = caja.current;
    if (!el || typeof ResizeObserver === "undefined") return undefined;
    const observador = new ResizeObserver(([e]) => setAnchoCaja(e.contentRect.width));
    observador.observe(el);
    return () => observador.disconnect();
  }, []);
  const escala = anchoCaja > 0 ? Math.min(1, anchoCaja / ANCHO_CORREO) : 1;
  const [vista, setVista] = useState<VistaPreviaEnvio | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [cargando, setCargando] = useState(false);
  const [reintento, setReintento] = useState(0);
  // La clave deja fuera `id`, `activa` y la hora: no cambian lo que se ve en el correo.
  const clave = entrada ? JSON.stringify({ ...entrada, id: undefined, activa: undefined, hora: undefined }) : null;
  // Lo último que hay en el formulario, para la petición diferida (sin leerlo ni escribirlo durante el render).
  const entradaRef = useRef(entrada);
  useEffect(() => {
    entradaRef.current = entrada;
  });

  useEffect(() => {
    if (!clave || !entradaRef.current) return undefined;
    const controller = new AbortController();
    setCargando(true);
    const espera = window.setTimeout(() => {
      vistaPreviaProgramacion(entradaRef.current as GuardarProgramacion, empresa, controller.signal)
        .then((v) => {
          if (controller.signal.aborted) return;
          setVista(v);
          setError(null);
        })
        .catch((e: unknown) => {
          if (!controller.signal.aborted) setError(mensajeDeError(e, "No se pudo armar la vista previa."));
        })
        .finally(() => {
          if (!controller.signal.aborted) setCargando(false);
        });
    }, 600);
    return () => {
      window.clearTimeout(espera);
      controller.abort();
    };
  }, [clave, empresa, reintento]);

  return (
    <section aria-label="Vista previa del correo" className="flex min-w-0 flex-col gap-2" data-testid={`${PREFIJO}-vista-previa`}>
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="m-0 text-sm font-semibold text-[color:var(--di-heading)]">Vista previa</h3>
        <span className="text-xs text-muted-foreground" role="status" data-testid={`${PREFIJO}-vista-filas`}>
          {cargando ? "Actualizando…" : vista ? `${vista.filas.toLocaleString("es-CO")} ${vista.filas === 1 ? "fila" : "filas"} de hoy` : ""}
        </span>
      </div>
      {error ? (
        <InlineAlert
          tone="error"
          compact
          action={
            <button type="button" className="font-semibold underline" onClick={() => setReintento((n) => n + 1)}>
              Reintentar
            </button>
          }
        >
          {error}
        </InlineAlert>
      ) : null}
      {/* Altura reservada: la vista previa no empuja el resto del formulario cuando llega. */}
      <div ref={caja} className={`flex min-h-[22rem] flex-col overflow-hidden rounded-[9px] border border-[color:var(--di-border)] bg-white transition-opacity lg:sticky lg:top-0 ${cargando ? "opacity-60" : ""}`}>
        {vista ? (
          <>
            <p className="m-0 border-b border-[color:var(--di-border)] bg-[#162744] px-3 py-2 text-sm font-semibold text-white" data-testid={`${PREFIJO}-vista-asunto`}>
              {vista.asunto}
            </p>
            {/* El marco mide lo que el correo (640 px) y se reduce con `scale`; su alto se agranda lo mismo para llenar el recuadro. */}
            <div className="relative overflow-hidden" style={{ height: ALTO_VISTA }}>
              <iframe
                title="Vista previa del correo"
                sandbox=""
                srcDoc={vista.html}
                className="absolute left-0 top-0 border-0 bg-white"
                style={{ width: ANCHO_CORREO, height: ALTO_VISTA / escala, transform: `scale(${escala})`, transformOrigin: "0 0" }}
                data-testid={`${PREFIJO}-vista-html`}
                data-escala={escala.toFixed(3)}
              />
            </div>
          </>
        ) : (
          <p className="m-auto px-4 py-8 text-center text-sm text-[color:var(--di-text-tertiary)]">
            {error ? "Sin vista previa por ahora." : "Armando la vista previa con las filas de hoy…"}
          </p>
        )}
      </div>
    </section>
  );
}

/**
 * Destinatarios en fichas, como `RecipientsInput` de Trámites: Enter, coma o salir del campo agregan; Backspace en
 * vacío quita la última. Además acepta pegar una lista entera (de Excel o de un correo) y nombra los inválidos.
 */
export function Destinatarios({
  prefijo = PREFIJO,
  campo,
  etiqueta,
  placeholder = "correo@empresa.com",
  valor,
  onCambio,
  onPendiente,
}: {
  /** Raíz de los data-testid; «Programar informe» (Frente 6) usa la suya. */
  prefijo?: string;
  /** «destinatarios» (Para) o «cc»: de ahí salen los data-testid. */
  campo: "destinatarios" | "cc";
  etiqueta: string;
  placeholder?: string;
  valor: string[];
  onCambio: (v: string[]) => void;
  onPendiente: (pendiente: boolean) => void;
}) {
  const [borrador, setBorrador] = useState("");
  // Al desmontarse (cerrar, cancelar o guardar) no deja Guardar bloqueado para la próxima vez.
  const pendienteRef = useRef(onPendiente);
  useEffect(() => {
    pendienteRef.current = onPendiente;
  }, [onPendiente]);
  useEffect(() => () => pendienteRef.current(false), []);
  const [error, setError] = useState<string | null>(null);
  const id = useId();

  function agregar(texto: string) {
    const { validos, invalidos } = separarCorreos(texto);
    const nuevos = validos.filter((c) => !valor.includes(c));
    const cupo = MAX_DESTINATARIOS - valor.length;
    const entran = nuevos.slice(0, Math.max(0, cupo));
    if (entran.length > 0) onCambio([...valor, ...entran]);
    const avisos: string[] = [];
    if (invalidos.length > 0)
      avisos.push(`${invalidos.length === 1 ? "Este correo no es válido" : "Estos correos no son válidos"}: ${invalidos.join(", ")}.`);
    if (nuevos.length > entran.length) avisos.push(`No puedes indicar más de ${MAX_DESTINATARIOS} destinatarios.`);
    setError(avisos.length > 0 ? avisos.join(" ") : null);
    // Lo inválido se queda en el campo para corregirlo, sin volver a escribir lo bueno; mientras tanto, Guardar no.
    setBorrador(invalidos.join(", "));
    onPendiente(invalidos.length > 0);
  }

  return (
    <div className="flex min-w-0 flex-col gap-1">
      <label htmlFor={id} className={ETIQUETA_CLS}>
        {etiqueta}
      </label>
      <div
        className={`flex min-h-[42px] flex-wrap items-center gap-1.5 rounded-[9px] border bg-card px-2 py-1.5 ${error ? "border-destructive" : "border-input"}`}
        data-testid={`${prefijo}-${campo}`}
      >
        {valor.map((correo) => (
          <span
            key={correo}
            data-testid={campo === "cc" ? `${prefijo}-cc-chip` : `${prefijo}-chip`}
            className="flex max-w-full items-center gap-1 rounded-full bg-[var(--badge-info-bg)] py-1 pl-2.5 pr-1 text-xs font-medium text-[color:var(--badge-info-fg)]"
          >
            <span className="break-all">{correo}</span>
            <button
              type="button"
              aria-label={`Quitar ${correo}`}
              onClick={() => onCambio(valor.filter((c) => c !== correo))}
              className="grid h-7 w-7 shrink-0 place-items-center rounded-full hover:bg-[color:var(--di-accent-soft)]"
            >
              <Icono nombre="cerrar" className="h-3 w-3" />
            </button>
          </span>
        ))}
        <input
          id={id}
          type="text"
          inputMode="email"
          value={borrador}
          aria-invalid={error ? true : undefined}
          aria-describedby={`${id}-ayuda${error ? ` ${id}-error` : ""}`}
          placeholder={valor.length === 0 ? placeholder : ""}
          className="min-w-[10rem] flex-1 bg-transparent py-1 text-base text-flit-primary outline-none placeholder:text-muted-foreground sm:text-sm"
          onChange={(e) => {
            setError(null);
            onPendiente(false);
            if (e.target.value.endsWith(",")) agregar(e.target.value);
            else setBorrador(e.target.value);
          }}
          onPaste={(e) => {
            const pegado = e.clipboardData.getData("text");
            if (!/[\s,;]/.test(pegado.trim())) return;
            e.preventDefault();
            agregar(`${borrador} ${pegado}`);
          }}
          onKeyDown={(e) => {
            if (e.key === "Enter") {
              e.preventDefault();
              agregar(borrador);
            } else if (e.key === "Backspace" && !borrador && valor.length > 0) {
              onCambio(valor.slice(0, -1));
            }
          }}
          onBlur={() => {
            if (borrador.trim()) agregar(borrador);
          }}
          data-testid={`${prefijo}-${campo}-input`}
        />
      </div>
      <p id={`${id}-ayuda`} className="text-[11px] text-muted-foreground">
        {campo === "cc" ? `Con copia visible. Máximo ${MAX_DESTINATARIOS}.` : `Presiona Enter o coma para agregar. Máximo ${MAX_DESTINATARIOS} destinatarios.`}
      </p>
      {error && (
        <p id={`${id}-error`} role="alert" className="text-xs font-medium text-destructive" data-testid={campo === "cc" ? `${prefijo}-cc-correos-invalidos` : `${prefijo}-correos-invalidos`}>
          {error}
        </p>
      )}
    </div>
  );
}

function Tarjeta({
  p,
  confirmando,
  ocupada,
  bloqueada,
  error,
  errorEsAviso,
  confirmandoEnvio,
  empresaNombre,
  onEditar,
  onPausar,
  onPedirEnvio,
  onCancelarEnvio,
  onEnviar,
  onPedirBorrado,
  onCancelarBorrado,
  onBorrar,
}: {
  p: ConsultaProgramada;
  confirmando: boolean;
  ocupada: boolean;
  /** Hay un envío abierto en el formulario: las demás tarjetas no se tocan mientras tanto. */
  bloqueada: boolean;
  error: string | null;
  /** El mensaje es una negativa de negocio del servidor (aviso), no una falla. */
  errorEsAviso: boolean;
  /** «Enviar ahora» pidió confirmación: manda un correo de verdad. */
  confirmandoEnvio: boolean;
  /** La confirmación dice de qué empresa es el reporte que va a salir. */
  empresaNombre: string | null;
  onEditar: () => void;
  onPausar: (activa: boolean) => void;
  onPedirEnvio: () => void;
  onCancelarEnvio: () => void;
  onEnviar: () => void;
  onPedirBorrado: () => void;
  onCancelarBorrado: () => void;
  onBorrar: () => void;
}) {
  const frecuencia = describirFrecuencia(p);
  const inactiva = ocupada || bloqueada;
  return (
    <li className="flex flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4" data-testid={`${PREFIJO}-envio-${p.id}`}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="text-sm font-semibold text-[color:var(--di-heading)]">{frecuencia}</p>
          <p className="break-all text-xs text-[color:var(--di-text-tertiary)]">{p.destinatarios.join(", ")}</p>
          {p.programadoPor && (
            // Si lo armó otra persona (p. ej. FLIT, el SuperAdmin), la empresa entiende de dónde salió el envío.
            <p className="text-xs font-medium text-[color:var(--di-text-tertiary)]" data-testid={`${PREFIJO}-programado-por-${p.id}`}>
              Programado por {p.programadoPor}
            </p>
          )}
          {(p.cc?.length ?? 0) > 0 && <p className="break-all text-xs text-[color:var(--di-text-tertiary)]" data-testid={`${PREFIJO}-cc-${p.id}`}>Copia: {p.cc!.join(", ")}</p>}
        </div>
        <label className="flex min-h-9 items-center gap-2 text-xs font-semibold text-flit-primary">
          <input
            type="checkbox"
            checked={p.activa}
            disabled={inactiva}
            onChange={(e) => onPausar(e.target.checked)}
            aria-label={`Envío activo: ${frecuencia}`}
            className="h-4 w-4 accent-flit-brand"
            data-testid={`${PREFIJO}-activo-${p.id}`}
          />
          {p.activa ? "Activo" : "En pausa"}
        </label>
      </div>

      <dl className="grid grid-cols-1 gap-x-4 gap-y-1 text-xs sm:grid-cols-[auto_1fr]">
        <dt className="font-semibold text-muted-foreground">Próximo envío</dt>
        <dd>{p.activa ? formatoFechaHora(p.proximaEjecucion) : "En pausa"}</dd>
        <dt className="font-semibold text-muted-foreground">Último envío</dt>
        <dd>{p.ultimaEjecucion ? formatoFechaHora(p.ultimaEjecucion) : "Todavía no ha salido"}</dd>
        {p.ultimoResultado && (
          <>
            <dt className="font-semibold text-muted-foreground">Resultado</dt>
            <dd data-testid={`${PREFIJO}-resultado-${p.id}`}>
              {esSinNovedades(p.ultimoResultado) ? (
                // Neutro: no se envió porque no había nada nuevo; no es una falla.
                <span className="inline-flex rounded-full bg-secondary px-2.5 py-0.5 font-medium text-muted-foreground" data-testid={`${PREFIJO}-sin-novedades-${p.id}`}>
                  {p.ultimoResultado}
                </span>
              ) : (
                p.ultimoResultado
              )}
            </dd>
          </>
        )}
      </dl>

      {error && (
        <div data-testid={`${PREFIJO}-error-tarjeta-${p.id}`} data-tono={errorEsAviso ? "aviso" : "error"}>
          <InlineAlert tone={errorEsAviso ? "warning" : "error"} compact>
            {error}
          </InlineAlert>
        </div>
      )}

      {confirmandoEnvio ? (
        <div
          className="flex flex-wrap items-center gap-2 rounded-[9px] bg-[var(--badge-warning-bg)] p-2 text-[color:var(--badge-warning-fg)]"
          data-testid={`${PREFIJO}-confirmar-envio-${p.id}`}
          onKeyDown={(e) => {
            if (e.key !== "Escape") return;
            e.stopPropagation();
            onCancelarEnvio();
          }}
        >
          <span className="min-w-0 flex-1 text-xs">
            Se enviará ahora {empresaNombre ? `el reporte de ${empresaNombre}` : "el reporte"} a {p.destinatarios.length === 1 ? "1 destinatario" : `${p.destinatarios.length} destinatarios`}, con las filas de este momento.
          </span>
          <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold" onClick={onCancelarEnvio}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onEnviar} disabled={ocupada} data-testid={`${PREFIJO}-enviar-si-${p.id}`}>
            {ocupada ? "Enviando…" : "Sí, enviar ahora"}
          </button>
        </div>
      ) : confirmando ? (
        <div
          className="flex flex-wrap items-center gap-2 rounded-[9px] bg-[var(--badge-danger-bg)] p-2"
          data-testid={`${PREFIJO}-confirmar-${p.id}`}
          // Escape cancela la confirmación, no cierra el modal entero.
          onKeyDown={(e) => {
            if (e.key !== "Escape") return;
            // Corta la propagación antes del `keydown` de `document` donde escucha la trampa de foco del Modal.
            e.stopPropagation();
            onCancelarBorrado();
          }}
        >
          <span className="min-w-0 flex-1 text-xs">Se borrará este envío. La consulta guardada no se toca.</span>
          <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold" onClick={onCancelarBorrado}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} onClick={onBorrar} disabled={ocupada} data-testid={`${PREFIJO}-borrar-si-${p.id}`}>
            {ocupada ? "Borrando…" : "Borrar envío"}
          </button>
        </div>
      ) : (
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className="min-h-9 rounded-[9px] px-3 text-xs font-semibold text-[color:var(--di-action)] underline underline-offset-[3px] disabled:opacity-50"
            onClick={onEditar}
            disabled={inactiva}
            aria-label={`Editar el envío ${frecuencia.toLowerCase()}`}
            data-testid={`${PREFIJO}-editar-${p.id}`}
          >
            Editar
          </button>
          <button
            type="button"
            className="min-h-9 rounded-[9px] px-3 text-xs font-semibold text-[color:var(--di-action)] underline underline-offset-[3px] disabled:opacity-50"
            onClick={onPedirEnvio}
            disabled={inactiva}
            aria-label={`Enviar ahora el envío ${frecuencia.toLowerCase()}`}
            data-testid={`${PREFIJO}-enviar-ahora-${p.id}`}
          >
            Enviar ahora
          </button>
          <button
            type="button"
            className="min-h-9 rounded-[9px] px-3 text-xs font-semibold text-muted-foreground hover:text-destructive disabled:opacity-50"
            onClick={onPedirBorrado}
            disabled={inactiva}
            aria-label={`Borrar el envío ${frecuencia.toLowerCase()}`}
            data-testid={`${PREFIJO}-borrar-${p.id}`}
          >
            Borrar
          </button>
        </div>
      )}
    </li>
  );
}
