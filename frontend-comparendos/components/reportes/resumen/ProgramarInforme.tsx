"use client";

// «Programar informe» (Frente 6): el informe gerencial en PDF llega por correo los días y a la hora que se elija. Mismo
// patrón que «Programar envío» de Consultas (`ProgramarEnvio`), del que toma el campo de correos, las horas y los días;
// aquí no hay consulta, tabla, Excel ni vista previa. El NIT y las fechas aplicadas en el Resumen NO viajan: el periodo lo
// pone la regla de la programación y el informe es de toda la empresa.

import { useCallback, useEffect, useRef, useState } from "react";
import { InlineAlert, Modal } from "@flit/ui";
import { Icono } from "@flit/ui/Icono";
import {
  Destinatarios,
  DIAS_SEMANA,
  MAX_CUERPO,
  clasificarResultado,
  describirFrecuencia,
  esNegativaDeNegocio,
  opcionesHora,
  type TonoAviso,
} from "@/components/consultas-personalizadas/ProgramarEnvio";
import { BOTON_PELIGRO_CLS, BOTON_PRIMARIO_CLS, ETIQUETA_CLS, INPUT_CLS, TEXTAREA_CLS } from "@/components/ui/estilos";
import { mensajeDeError } from "@/lib/api/consultas-personalizadas";
import { borrarInformeProgramado, enviarAhoraInformeProgramado, guardarInformeProgramado, listarInformesProgramados } from "@/lib/api/informes-programados";
import { formatoFechaHora } from "@/lib/format/date";
import type { GuardarInformeProgramado, InformeProgramado, PeriodicidadInforme } from "@/lib/informesProgramados";
import { CampoAsunto, type DatoAsunto } from "./CampoAsunto";

/** Tope del servidor: programaciones de informe por empresa (contrato F6). */
export const MAX_PROGRAMACIONES = 10;

const DIAS_MES = Array.from({ length: 28 }, (_, i) => i + 1);
const PREFIJO = "cmp-informe-programar";

export const ASUNTO_POR_DEFECTO = "Informe gerencial · {{empresa}} · {{fecha}}";
export const CUERPO_POR_DEFECTO = "Adjuntamos el informe gerencial de {{empresa}} ({{periodo}}).";

const VARIABLES: { marca: string; id: string; descripcion: string }[] = [
  { marca: "{{empresa}}", id: "empresa", descripcion: "el nombre de la empresa" },
  { marca: "{{fecha}}", id: "fecha", descripcion: "la fecha del envío" },
  { marca: "{{periodo}}", id: "periodo", descripcion: "las fechas que cubre el informe" },
];

/** Regla 2 del contrato: semanal con un solo día cubre los últimos 7 días; con varios días o mensual, los últimos 30. */
export function periodoDelInforme(periodicidad: PeriodicidadInforme, diasSemana: number[]): string {
  return periodicidad === "semanal" && diasSemana.length === 1 ? "Los últimos 7 días" : "Los últimos 30 días";
}

/** Lo que cambia entre un envío programado y otro (informe gerencial o seguimiento diario): textos, opciones y llamadas. */
export interface VarianteProgramar {
  titulo: string;
  descripcion: string;
  /** Lo que va antes del nombre de la empresa: «Para» si el correo es para ella. */
  etiquetaEmpresa: string;
  /** Correos de ejemplo en los campos «Para» y «Con copia». */
  ejemplos: { para: string; cc: string };
  /** Cómo se nombra en las confirmaciones: «el informe». */
  nombre: string;
  sinEmpresa: string;
  etiquetaLista: string;
  vacio: string;
  alBorrar: string;
  etiquetaPeriodo: string;
  ayudaPeriodo: string;
  periodo: (periodicidad: PeriodicidadInforme, diasSemana: number[]) => string;
  asuntoPorDefecto: string;
  /** Con ellos, el asunto se arma con botones y se ve cómo llega. Sin ellos es un campo de texto. */
  datosAsunto?: (empresaNombre: string) => DatoAsunto[];
  /** Sin él, el correo lleva un texto fijo y no se pide mensaje. */
  cuerpoPorDefecto: string | null;
  nota: string;
  /** Sin mensual solo se eligen los días de la semana. */
  conMensual: boolean;
  inicial: { diasSemana: number[]; hora: string };
  listar: (empresa: string | null, signal?: AbortSignal) => Promise<InformeProgramado[]>;
  guardar: (entrada: GuardarInformeProgramado, empresa: string | null) => Promise<InformeProgramado>;
  borrar: (id: string, empresa: string | null) => Promise<void>;
  enviarAhora: (id: string, empresa: string | null) => Promise<{ resultado: string }>;
}

const GERENCIAL: VarianteProgramar = {
  titulo: "Programar informe gerencial",
  descripcion: "El informe gerencial en PDF llega por correo cuando tú digas.",
  etiquetaEmpresa: "Para",
  ejemplos: { para: "correo@empresa.com", cc: "copia@empresa.com" },
  nombre: "el informe",
  sinEmpresa: "Elige una empresa para programar el informe",
  etiquetaLista: "Informes programados",
  vacio: "Todavía no hay envíos programados de este informe.",
  alBorrar: "Se borrará esta programación. El informe dejará de llegar por correo en estos días.",
  etiquetaPeriodo: "Periodo del informe",
  ayudaPeriodo: "Con un solo día a la semana cubre los últimos 7 días; con varios días o cada mes, los últimos 30 días. Siempre hasta el día del envío. Incluye todos los NIT de la empresa.",
  periodo: periodoDelInforme,
  asuntoPorDefecto: ASUNTO_POR_DEFECTO,
  cuerpoPorDefecto: CUERPO_POR_DEFECTO,
  nota: "Cada envío lleva el informe en PDF. Si el informe no se puede generar, el correo no sale y queda el aviso en la programación.",
  conMensual: true,
  inicial: { diasSemana: [1], hora: "07:00" },
  listar: listarInformesProgramados,
  guardar: guardarInformeProgramado,
  borrar: borrarInformeProgramado,
  enviarAhora: enviarAhoraInformeProgramado,
};

interface Borrador {
  id?: string;
  periodicidad: PeriodicidadInforme;
  diasSemana: number[];
  diaMes: number;
  hora: string;
  /** La hora con la que llegó al editarla: si tiene minutos, sigue ofreciéndose. */
  horaOriginal?: string;
  destinatarios: string[];
  cc: string[];
  asunto: string;
  cuerpo: string;
  activa: boolean;
}

const borradorNuevo = ({ inicial }: VarianteProgramar): Borrador => ({ periodicidad: "semanal", diasSemana: [...inicial.diasSemana], diaMes: 1, hora: inicial.hora, destinatarios: [], cc: [], asunto: "", cuerpo: "", activa: true });

function desde(p: InformeProgramado): Borrador {
  const hora = p.hora.slice(0, 5);
  return {
    id: p.id,
    periodicidad: p.periodicidad,
    diasSemana: p.diasSemana.length > 0 ? [...p.diasSemana] : [1],
    diaMes: p.diaMes ?? 1,
    hora,
    horaOriginal: hora,
    destinatarios: [...p.destinatarios],
    cc: [...p.cc],
    asunto: p.asunto ?? "",
    cuerpo: p.cuerpo ?? "",
    activa: p.activa,
  };
}

function aEntrada(b: Borrador): GuardarInformeProgramado {
  return {
    id: b.id,
    periodicidad: b.periodicidad,
    diasSemana: b.periodicidad === "semanal" ? [...b.diasSemana].sort((x, y) => x - y) : [],
    diaMes: b.periodicidad === "mensual" ? b.diaMes : null,
    hora: b.hora,
    destinatarios: b.destinatarios,
    cc: b.cc,
    // Vacío = el servidor usa su asunto y su mensaje de fábrica.
    asunto: b.asunto.trim() || null,
    cuerpo: b.cuerpo.trim() || null,
    activa: b.activa,
  };
}

const frecuenciaDe = (p: { periodicidad: PeriodicidadInforme; diasSemana: number[]; diaMes: number | null; hora: string }) => describirFrecuencia({ ...p, diaSemana: null });
const nDestinatarios = (n: number) => (n === 1 ? "1 destinatario" : `${n} destinatarios`);

/**
 * El diálogo. Quien lo usa lo monta solo mientras está abierto y con `key` por empresa: otra empresa es otro diálogo, sin
 * nada de lo escrito para la anterior.
 */
export function ProgramarInforme({ variante = GERENCIAL, ...props }: {
  variante?: VarianteProgramar;
  empresa: string | null;
  empresaNombre: string | null;
  /** SuperAdmin sin empresa elegida. */
  sinEmpresa: boolean;
  onCerrar: () => void;
}) {
  if (props.sinEmpresa)
    return (
      <Modal open onClose={props.onCerrar} title={variante.titulo} icono="calendario" size="md">
        <div data-testid={`${PREFIJO}-sin-empresa`}>
          <InlineAlert tone="info">{variante.sinEmpresa}</InlineAlert>
        </div>
      </Modal>
    );
  return <DeEmpresa v={variante} {...props} />;
}

function DeEmpresa({ v, empresa, empresaNombre, onCerrar }: { v: VarianteProgramar; empresa: string | null; empresaNombre: string | null; onCerrar: () => void }) {
  const [todas, setTodas] = useState<InformeProgramado[] | null>(null);
  const [errorCarga, setErrorCarga] = useState<string | null>(null);
  const [recarga, setRecarga] = useState(0);
  const [borrador, setBorrador] = useState<Borrador | null>(null);
  const [guardando, setGuardando] = useState(false);
  // Quedó un correo inválido sin agregar en Para o en Copia: se leería como incluido y no lo está.
  const [pendiente, setPendiente] = useState(false);
  const [pie, setPie] = useState<{ mensaje: string; aviso: boolean } | null>(null);
  const [aviso, setAviso] = useState<{ texto: string; tono: TonoAviso } | null>(null);
  const [porBorrar, setPorBorrar] = useState<string | null>(null);
  const [porEnviar, setPorEnviar] = useState<string | null>(null);
  const [confirmandoEnvio, setConfirmandoEnvio] = useState(false);
  const [errorTarjeta, setErrorTarjeta] = useState<{ id: string; mensaje: string; aviso: boolean } | null>(null);
  const [operando, setOperando] = useState<string | null>(null);
  const nuevoRef = useRef<HTMLButtonElement>(null);
  const enfocarNuevo = useRef(false);
  // Control de una tarjeta al que vuelve el foco cuando termina la operación que lo tenía deshabilitado.
  const reenfocar = useRef<string | null>(null);

  // Guardar y enviar son dos llamadas. Si entre una y otra el diálogo se cerró o la empresa cambió, el correo no sale.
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

  useEffect(() => {
    if (enfocarNuevo.current && nuevoRef.current && !nuevoRef.current.disabled) {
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
    const controller = new AbortController();
    v.listar(empresa, controller.signal)
      .then((datos) => {
        if (controller.signal.aborted) return;
        setTodas(datos);
        setErrorCarga(null);
      })
      .catch((e: unknown) => {
        if (!controller.signal.aborted) setErrorCarga(mensajeDeError(e, "No se pudieron cargar los envíos programados."));
      });
    return () => controller.abort();
  }, [v, empresa, recarga]);

  const reemplazar = (p: InformeProgramado) =>
    setTodas((prev) => ((prev ?? []).some((x) => x.id === p.id) ? (prev ?? []).map((x) => (x.id === p.id ? p : x)) : [...(prev ?? []), p]));

  function abrirFormulario(b: Borrador) {
    setAviso(null);
    setPie(null);
    setPendiente(false);
    setErrorTarjeta(null);
    setPorBorrar(null);
    setPorEnviar(null);
    setBorrador(b);
  }

  function cerrarFormulario() {
    setConfirmandoEnvio(false);
    setBorrador(null);
    setPendiente(false);
    setPie(null);
    enfocarNuevo.current = true;
  }

  async function guardar(b: Borrador) {
    setGuardando(true);
    setPie(null);
    try {
      const guardada = await v.guardar(aEntrada(b), empresa);
      if (!vivo.current) return;
      reemplazar(guardada);
      cerrarFormulario();
      setAviso({ texto: `Listo: ${frecuenciaDe(guardada).toLowerCase()}, a ${nDestinatarios(guardada.destinatarios.length)}.`, tono: "success" });
    } catch (e: unknown) {
      // El formulario se conserva: se corrige y se reintenta sin volver a escribir.
      setPie({ mensaje: mensajeDeError(e, "No se pudo guardar la programación."), aviso: false });
    } finally {
      setGuardando(false);
    }
  }

  async function enviarDesdeFormulario(b: Borrador) {
    setGuardando(true);
    setPie(null);
    setConfirmandoEnvio(false);
    setAviso(null);
    let guardada: InformeProgramado;
    try {
      guardada = await v.guardar(aEntrada(b), empresa);
    } catch (e: unknown) {
      setPie({ mensaje: mensajeDeError(e, "No se pudo guardar la programación. El correo no salió."), aviso: false });
      setGuardando(false);
      return;
    }
    if (!vivo.current || empresaRef.current !== empresa) return;
    reemplazar(guardada);
    // Con su id: si el envío falla, reintentar edita esta programación en vez de crear otra.
    setBorrador({ ...b, id: guardada.id });
    try {
      const { resultado } = await v.enviarAhora(guardada.id, empresa);
      if (!vivo.current) return;
      cerrarFormulario();
      setAviso(clasificarResultado(resultado));
      setRecarga((n) => n + 1);
    } catch (e: unknown) {
      setPie({ mensaje: `La programación quedó guardada, pero el correo no salió. ${mensajeDeError(e, "Intenta de nuevo en unos minutos.")}`, aviso: esNegativaDeNegocio(e) });
    } finally {
      setGuardando(false);
    }
  }

  async function enviarTarjeta(p: InformeProgramado) {
    if (operando) return;
    setErrorTarjeta(null);
    setAviso(null);
    setOperando(p.id);
    reenfocar.current = `${PREFIJO}-enviar-ahora-${p.id}`;
    try {
      const { resultado } = await v.enviarAhora(p.id, empresa);
      setAviso(clasificarResultado(resultado));
      setRecarga((n) => n + 1);
    } catch (e: unknown) {
      setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo enviar el correo."), aviso: esNegativaDeNegocio(e) });
    } finally {
      setPorEnviar(null);
      setOperando(null);
    }
  }

  async function activar(p: InformeProgramado, activa: boolean) {
    if (operando) return;
    setErrorTarjeta(null);
    setAviso(null);
    setOperando(p.id);
    reenfocar.current = `${PREFIJO}-activo-${p.id}`;
    try {
      reemplazar(await v.guardar({ ...aEntrada(desde(p)), activa }, empresa));
    } catch (e: unknown) {
      setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo cambiar la programación."), aviso: false });
    } finally {
      setOperando(null);
    }
  }

  async function borrar(p: InformeProgramado) {
    if (operando) return;
    setErrorTarjeta(null);
    setAviso(null);
    setOperando(p.id);
    reenfocar.current = `${PREFIJO}-borrar-si-${p.id}`;
    try {
      await v.borrar(p.id, empresa);
      reenfocar.current = null;
      setTodas((prev) => (prev ?? []).filter((x) => x.id !== p.id));
      setPorBorrar(null);
      setAviso({ texto: "Programación borrada.", tono: "success" });
      enfocarNuevo.current = true;
    } catch (e: unknown) {
      setErrorTarjeta({ id: p.id, mensaje: mensajeDeError(e, "No se pudo borrar la programación."), aviso: false });
    } finally {
      setOperando(null);
    }
  }

  const alPendiente = useCallback((v: boolean) => setPendiente(v), []);
  const puedeGuardar =
    !!borrador &&
    borrador.destinatarios.length > 0 &&
    (borrador.periodicidad === "mensual" || borrador.diasSemana.length > 0) &&
    borrador.cuerpo.length <= MAX_CUERPO &&
    !pendiente &&
    !guardando;
  const lleno = (todas?.length ?? 0) >= MAX_PROGRAMACIONES;

  return (
    <Modal
      open
      onClose={onCerrar}
      title={v.titulo}
      icono="calendario"
      description={
        <>
          {v.descripcion}
          {empresaNombre && (
            <span className="mx-auto mt-2 block w-fit max-w-full break-words rounded-[9px] bg-[var(--badge-info-bg)] px-3 py-1.5 text-base font-bold text-[color:var(--badge-info-fg)]" data-testid={`${PREFIJO}-para-empresa`}>
              {v.etiquetaEmpresa}: {empresaNombre}
            </span>
          )}
        </>
      }
      size="lg"
      busy={guardando || operando !== null}
      footer={
        borrador ? (
          <div className="flex flex-col gap-2">
            {pie && (
              <div data-testid={`${PREFIJO}-error`} data-tono={pie.aviso ? "aviso" : "error"}>
                <InlineAlert tone={pie.aviso ? "warning" : "error"} compact>
                  {pie.mensaje}
                </InlineAlert>
              </div>
            )}
            {confirmandoEnvio ? (
              <div
                className="flex flex-wrap items-center justify-end gap-2 rounded-[9px] bg-[var(--badge-warning-bg)] p-2 text-xs text-[color:var(--badge-warning-fg)]"
                data-testid={`${PREFIJO}-confirmar-envio`}
                // Escape cancela la confirmación, no cierra el diálogo entero.
                onKeyDown={(e) => {
                  if (e.key !== "Escape") return;
                  e.stopPropagation();
                  setConfirmandoEnvio(false);
                }}
              >
                <span className="min-w-0 basis-full sm:basis-0 sm:flex-1">
                  Se enviará ahora {empresaNombre ? `${v.nombre} de ${empresaNombre}` : v.nombre} a {nDestinatarios(borrador.destinatarios.length)}
                  {borrador.cc.length > 0 ? ` (y ${borrador.cc.length} en copia)` : ""}. La programación queda guardada{borrador.activa ? `: ${frecuenciaDe(borrador).toLowerCase()}.` : ", en pausa."}
                </span>
                <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold" onClick={() => setConfirmandoEnvio(false)}>
                  Cancelar
                </button>
                <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => void enviarDesdeFormulario(borrador)} data-testid={`${PREFIJO}-enviar-si`}>
                  Sí, enviar ahora
                </button>
              </div>
            ) : (
              <div className="flex flex-wrap justify-end gap-2">
                <button type="button" className={BOTON_SECUNDARIO_CLS} onClick={cerrarFormulario} disabled={guardando}>
                  Cancelar
                </button>
                <button type="button" className={BOTON_SECUNDARIO_CLS} disabled={!puedeGuardar} onClick={() => setConfirmandoEnvio(true)} data-testid={`${PREFIJO}-enviar-ahora`}>
                  Enviar ahora
                </button>
                <button type="button" className={BOTON_PRIMARIO_CLS} disabled={!puedeGuardar} aria-busy={guardando} onClick={() => void guardar(borrador)} data-testid={`${PREFIJO}-guardar`}>
                  {guardando ? "Guardando…" : "Guardar programación"}
                </button>
              </div>
            )}
          </div>
        ) : undefined
      }
    >
      <div className="flex flex-col gap-4" data-testid={PREFIJO}>
        {aviso && (
          <div data-testid={`${PREFIJO}-aviso`} data-tono={aviso.tono}>
            <InlineAlert tone={aviso.tono} compact>
              {aviso.texto}
            </InlineAlert>
          </div>
        )}

        {borrador ? (
          // Con el formulario abierto la lista se quita: en celular empujaba los campos fuera de la vista.
          <Formulario v={v} empresaNombre={empresaNombre} borrador={borrador} onCambio={setBorrador} onPendiente={alPendiente} bloqueado={guardando || confirmandoEnvio} />
        ) : (
          <>
            <section aria-label={v.etiquetaLista} className="flex flex-col gap-3">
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
              ) : todas.length === 0 ? (
                <p className="rounded-[9px] border border-dashed border-[color:var(--di-border)] px-4 py-4 text-sm text-[color:var(--di-text-tertiary)]" data-testid={`${PREFIJO}-vacio`}>
                  {v.vacio}
                </p>
              ) : (
                <ul className="m-0 flex list-none flex-col gap-3 p-0" data-testid={`${PREFIJO}-lista`}>
                  {todas.map((p) => (
                    <Tarjeta
                      v={v}
                      key={p.id}
                      p={p}
                      empresaNombre={empresaNombre}
                      ocupada={operando !== null}
                      confirmandoBorrado={porBorrar === p.id}
                      confirmandoEnvio={porEnviar === p.id}
                      error={errorTarjeta?.id === p.id ? errorTarjeta : null}
                      onEditar={() => abrirFormulario(desde(p))}
                      onActivar={(activa) => void activar(p, activa)}
                      onPedirEnvio={() => {
                        setPorBorrar(null);
                        setPorEnviar(p.id);
                      }}
                      onCancelarEnvio={() => {
                        reenfocar.current = `${PREFIJO}-enviar-ahora-${p.id}`;
                        setPorEnviar(null);
                      }}
                      onEnviar={() => void enviarTarjeta(p)}
                      onPedirBorrado={() => {
                        setPorEnviar(null);
                        setPorBorrar(p.id);
                      }}
                      onCancelarBorrado={() => {
                        reenfocar.current = `${PREFIJO}-borrar-${p.id}`;
                        setPorBorrar(null);
                      }}
                      onBorrar={() => void borrar(p)}
                    />
                  ))}
                </ul>
              )}
            </section>
            <button
              ref={nuevoRef}
              type="button"
              className={`${BOTON_PRIMARIO_CLS} self-start`}
              // Sin la lista no se ofrece crear (se podría duplicar lo que ya existe) y con el tope lleno tampoco.
              disabled={todas === null || !!errorCarga || lleno || operando !== null}
              onClick={() => abrirFormulario(borradorNuevo(v))}
              data-testid={`${PREFIJO}-nuevo`}
            >
              <Icono nombre="calendario" className="h-4 w-4" />
              Nuevo envío
            </button>
            {lleno && (
              <p className="m-0 text-xs text-[color:var(--di-text-tertiary)]" data-testid={`${PREFIJO}-lleno`}>
                Ya hay {MAX_PROGRAMACIONES} envíos programados, que es el máximo. Borra uno para crear otro.
              </p>
            )}
          </>
        )}
      </div>
    </Modal>
  );
}

const BOTON_SECUNDARIO_CLS = "min-h-9 rounded-[9px] border border-[color:var(--di-border-control)] px-4 text-sm font-semibold text-flit-primary disabled:opacity-50";

function Formulario({ v, empresaNombre, borrador, onCambio, onPendiente, bloqueado }: { v: VarianteProgramar; empresaNombre: string | null; borrador: Borrador; onCambio: (b: Borrador) => void; onPendiente: (pendiente: boolean) => void; bloqueado: boolean }) {
  const set = (parcial: Partial<Borrador>) => onCambio({ ...borrador, ...parcial });
  // Al abrir, el botón que tenía el foco («Nuevo envío» o «Editar») desaparece: el foco va al primer control.
  const raiz = useRef<HTMLFieldSetElement>(null);
  useEffect(() => {
    raiz.current?.querySelector<HTMLElement>("select")?.focus();
  }, []);
  const [pendientes, setPendientes] = useState({ para: false, cc: false, asunto: false });
  const avisarPendiente = (campo: "para" | "cc" | "asunto") => (v: boolean) => setPendientes((p) => (p[campo] === v ? p : { ...p, [campo]: v }));
  const hayPendiente = pendientes.para || pendientes.cc || pendientes.asunto;
  useEffect(() => onPendiente(hayPendiente), [hayPendiente, onPendiente]);
  useEffect(() => () => onPendiente(false), [onPendiente]);

  const cuerpoRef = useRef<HTMLTextAreaElement>(null);
  const insertar = (marca: string) => {
    const campo = cuerpoRef.current;
    const inicio = campo?.selectionStart ?? borrador.cuerpo.length;
    const fin = campo?.selectionEnd ?? inicio;
    set({ cuerpo: `${borrador.cuerpo.slice(0, inicio)}${marca}${borrador.cuerpo.slice(fin)}` });
    requestAnimationFrame(() => {
      campo?.focus();
      campo?.setSelectionRange(inicio + marca.length, inicio + marca.length);
    });
  };
  const alternarDia = (valor: number) =>
    set({ diasSemana: borrador.diasSemana.includes(valor) ? borrador.diasSemana.filter((d) => d !== valor) : [...borrador.diasSemana, valor].sort((a, b) => a - b) });

  return (
    <fieldset ref={raiz} disabled={bloqueado} className="m-0 flex min-w-0 flex-col gap-4 rounded-[9px] border border-[color:var(--di-border)] p-3 sm:p-4" data-testid={`${PREFIJO}-formulario`}>
      <legend className="px-1 text-sm font-semibold text-[color:var(--di-heading)]">{borrador.id ? "Editar envío" : "Nuevo envío"}</legend>

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        {v.conMensual && (
          <label className={ETIQUETA_CLS}>
            Periodicidad
            <select className={INPUT_CLS} value={borrador.periodicidad} onChange={(e) => set({ periodicidad: e.target.value as PeriodicidadInforme })} data-testid={`${PREFIJO}-periodicidad`}>
              <option value="semanal">Semanal</option>
              <option value="mensual">Mensual</option>
            </select>
          </label>
        )}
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
        <fieldset className="m-0 flex min-w-0 flex-col gap-1.5 border-0 p-0" data-testid={`${PREFIJO}-dias`}>
          <legend className="p-0 text-[11px] font-semibold text-muted-foreground">Días</legend>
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
                  <input type="checkbox" className="absolute inset-0 cursor-pointer opacity-0" checked={marcado} onChange={() => alternarDia(d.valor)} aria-label={d.nombre} data-testid={`${PREFIJO}-dia-${d.valor}`} />
                  <span aria-hidden>{d.corto}</span>
                </label>
              );
            })}
          </div>
          {borrador.diasSemana.length === 0 && (
            <p role="alert" className="m-0 text-xs font-medium text-destructive" data-testid={`${PREFIJO}-sin-dias`}>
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

      <div className="flex flex-col gap-1 rounded-[9px] bg-secondary px-3 py-2" data-testid={`${PREFIJO}-periodo`}>
        <span className="text-[11px] font-semibold text-muted-foreground">{v.etiquetaPeriodo}</span>
        {(borrador.periodicidad === "mensual" || borrador.diasSemana.length > 0) && (
          <span className="text-sm font-semibold text-flit-primary" data-testid={`${PREFIJO}-periodo-texto`}>
            {v.periodo(borrador.periodicidad, borrador.diasSemana)}
          </span>
        )}
        <span className="text-[11px] text-muted-foreground">{v.ayudaPeriodo}</span>
      </div>

      <Destinatarios prefijo={PREFIJO} campo="destinatarios" etiqueta="Para" placeholder={v.ejemplos.para} valor={borrador.destinatarios} onCambio={(destinatarios) => set({ destinatarios })} onPendiente={avisarPendiente("para")} />
      <Destinatarios prefijo={PREFIJO} campo="cc" etiqueta="Con copia (opcional)" placeholder={v.ejemplos.cc} valor={borrador.cc} onCambio={(cc) => set({ cc })} onPendiente={avisarPendiente("cc")} />

      {v.datosAsunto ? (
        <CampoAsunto prefijo={PREFIJO} valor={borrador.asunto} porDefecto={v.asuntoPorDefecto} datos={v.datosAsunto(empresaNombre ?? "")} onCambio={(asunto) => set({ asunto })} onError={avisarPendiente("asunto")} />
      ) : (
        <label className={ETIQUETA_CLS}>
          Asunto
          <input type="text" className={INPUT_CLS} value={borrador.asunto} maxLength={200} placeholder={v.asuntoPorDefecto} onChange={(e) => set({ asunto: e.target.value })} data-testid={`${PREFIJO}-asunto`} />
        </label>
      )}

      {v.cuerpoPorDefecto !== null && (
        <div className="flex min-w-0 flex-col gap-1.5">
          <label htmlFor={`${PREFIJO}-cuerpo`} className="text-[11px] font-semibold text-muted-foreground">
            Mensaje
          </label>
          <textarea
            id={`${PREFIJO}-cuerpo`}
            ref={cuerpoRef}
            className={`${TEXTAREA_CLS} min-h-28`}
            rows={4}
            value={borrador.cuerpo}
            maxLength={MAX_CUERPO}
            placeholder={v.cuerpoPorDefecto}
            aria-describedby={`${PREFIJO}-cuerpo-ayuda`}
            onChange={(e) => set({ cuerpo: e.target.value })}
            data-testid={`${PREFIJO}-cuerpo`}
          />
          <p id={`${PREFIJO}-cuerpo-ayuda`} className="m-0 text-[11px] text-muted-foreground">
            Toca una variable para ponerla en el mensaje. Si dejas vacíos el asunto o el mensaje, sale el texto de ejemplo.
          </p>
          <ul className="m-0 flex list-none flex-col gap-1.5 p-0">
            {VARIABLES.map((x) => (
              <li key={x.id} className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                <button
                  type="button"
                  onClick={() => insertar(x.marca)}
                  aria-label={`Insertar ${x.marca}: ${x.descripcion}`}
                  className="min-h-9 rounded-full border border-[color:var(--di-border-control)] bg-card px-3 font-mono text-xs font-semibold text-[color:var(--di-action)] hover:bg-secondary focus-visible:outline-2 focus-visible:outline-[var(--di-action)]"
                  data-testid={`${PREFIJO}-insertar-${x.id}`}
                >
                  {x.marca}
                </button>
                <span className="text-[11px] text-muted-foreground">{x.descripcion}</span>
              </li>
            ))}
          </ul>
        </div>
      )}

      <p className="m-0 text-xs text-muted-foreground">{v.nota}</p>

      <label className="flex min-h-9 items-center gap-2 text-sm text-flit-primary">
        <input type="checkbox" checked={borrador.activa} onChange={(e) => set({ activa: e.target.checked })} className="h-4 w-4 accent-flit-brand" data-testid={`${PREFIJO}-activo`} />
        Activo
      </label>
    </fieldset>
  );
}

function Tarjeta({
  v,
  p,
  empresaNombre,
  ocupada,
  confirmandoBorrado,
  confirmandoEnvio,
  error,
  onEditar,
  onActivar,
  onPedirEnvio,
  onCancelarEnvio,
  onEnviar,
  onPedirBorrado,
  onCancelarBorrado,
  onBorrar,
}: {
  v: VarianteProgramar;
  p: InformeProgramado;
  empresaNombre: string | null;
  ocupada: boolean;
  confirmandoBorrado: boolean;
  confirmandoEnvio: boolean;
  error: { mensaje: string; aviso: boolean } | null;
  onEditar: () => void;
  onActivar: (activa: boolean) => void;
  onPedirEnvio: () => void;
  onCancelarEnvio: () => void;
  onEnviar: () => void;
  onPedirBorrado: () => void;
  onCancelarBorrado: () => void;
  onBorrar: () => void;
}) {
  const frecuencia = frecuenciaDe(p);
  const enlace = "min-h-9 rounded-[9px] px-3 text-xs font-semibold text-[color:var(--di-action)] underline underline-offset-[3px] disabled:opacity-50";
  return (
    <li className="flex flex-col gap-2 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4" data-testid={`${PREFIJO}-envio-${p.id}`}>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="m-0 text-sm font-semibold text-[color:var(--di-heading)]">{frecuencia}</p>
          <p className="m-0 break-all text-xs text-[color:var(--di-text-tertiary)]">{p.destinatarios.join(", ")}</p>
          {p.cc.length > 0 && <p className="m-0 break-all text-xs text-[color:var(--di-text-tertiary)]">Copia: {p.cc.join(", ")}</p>}
          {p.programadoPor && <p className="m-0 text-xs font-medium text-[color:var(--di-text-tertiary)]">Programado por {p.programadoPor}</p>}
        </div>
        <label className="flex min-h-9 items-center gap-2 text-xs font-semibold text-flit-primary">
          <input type="checkbox" checked={p.activa} disabled={ocupada} onChange={(e) => onActivar(e.target.checked)} aria-label={`Envío activo: ${frecuencia}`} className="h-4 w-4 accent-flit-brand" data-testid={`${PREFIJO}-activo-${p.id}`} />
          {p.activa ? "Activo" : "En pausa"}
        </label>
      </div>

      <dl className="m-0 grid grid-cols-1 gap-x-4 gap-y-1 text-xs sm:grid-cols-[auto_1fr]">
        <dt className="font-semibold text-muted-foreground">{v.etiquetaPeriodo}</dt>
        <dd className="m-0">{p.periodoTexto}</dd>
        <dt className="font-semibold text-muted-foreground">Próximo envío</dt>
        <dd className="m-0">{p.activa ? formatoFechaHora(p.proximaEjecucion) : "En pausa"}</dd>
        <dt className="font-semibold text-muted-foreground">Último envío</dt>
        <dd className="m-0">{p.ultimaEjecucion ? formatoFechaHora(p.ultimaEjecucion) : "Todavía no ha salido"}</dd>
        {p.ultimoResultado && (
          <>
            <dt className="font-semibold text-muted-foreground">Resultado</dt>
            <dd className="m-0" data-testid={`${PREFIJO}-resultado-${p.id}`}>
              {p.ultimoResultado}
            </dd>
          </>
        )}
      </dl>

      {error && (
        <div data-testid={`${PREFIJO}-error-tarjeta-${p.id}`} data-tono={error.aviso ? "aviso" : "error"}>
          <InlineAlert tone={error.aviso ? "warning" : "error"} compact>
            {error.mensaje}
          </InlineAlert>
        </div>
      )}

      {confirmandoEnvio ? (
        <div
          className="flex flex-wrap items-center justify-end gap-2 rounded-[9px] bg-[var(--badge-warning-bg)] p-2 text-[color:var(--badge-warning-fg)]"
          data-testid={`${PREFIJO}-confirmar-envio-${p.id}`}
          onKeyDown={(e) => {
            if (e.key !== "Escape") return;
            e.stopPropagation();
            if (!ocupada) onCancelarEnvio();
          }}
        >
          <span className="min-w-0 basis-full text-xs sm:basis-0 sm:flex-1">
            Se enviará ahora {empresaNombre ? `${v.nombre} de ${empresaNombre}` : v.nombre} a {nDestinatarios(p.destinatarios.length)}
            {p.cc.length > 0 ? ` (y ${p.cc.length} en copia)` : ""}.
          </span>
          <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold disabled:opacity-50" onClick={onCancelarEnvio} disabled={ocupada}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} onClick={onEnviar} disabled={ocupada} data-testid={`${PREFIJO}-enviar-si-${p.id}`}>
            {ocupada ? "Enviando…" : "Sí, enviar ahora"}
          </button>
        </div>
      ) : confirmandoBorrado ? (
        <div
          className="flex flex-wrap items-center justify-end gap-2 rounded-[9px] bg-[var(--badge-danger-bg)] p-2"
          data-testid={`${PREFIJO}-confirmar-${p.id}`}
          onKeyDown={(e) => {
            if (e.key !== "Escape") return;
            e.stopPropagation();
            if (!ocupada) onCancelarBorrado();
          }}
        >
          <span className="min-w-0 basis-full text-xs sm:basis-0 sm:flex-1">{v.alBorrar}</span>
          <button type="button" autoFocus className="min-h-9 rounded-[9px] px-3 text-xs font-semibold disabled:opacity-50" onClick={onCancelarBorrado} disabled={ocupada}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PELIGRO_CLS} onClick={onBorrar} disabled={ocupada} data-testid={`${PREFIJO}-borrar-si-${p.id}`}>
            {ocupada ? "Borrando…" : "Borrar programación"}
          </button>
        </div>
      ) : (
        <div className="flex flex-wrap gap-2">
          <button type="button" className={enlace} onClick={onEditar} disabled={ocupada} aria-label={`Editar el envío ${frecuencia.toLowerCase()}`} data-testid={`${PREFIJO}-editar-${p.id}`}>
            Editar
          </button>
          <button type="button" className={enlace} onClick={onPedirEnvio} disabled={ocupada} aria-label={`Enviar ahora el envío ${frecuencia.toLowerCase()}`} data-testid={`${PREFIJO}-enviar-ahora-${p.id}`}>
            Enviar ahora
          </button>
          <button type="button" className="min-h-9 rounded-[9px] px-3 text-xs font-semibold text-muted-foreground hover:text-destructive disabled:opacity-50" onClick={onPedirBorrado} disabled={ocupada} aria-label={`Borrar el envío ${frecuencia.toLowerCase()}`} data-testid={`${PREFIJO}-borrar-${p.id}`}>
            Borrar
          </button>
        </div>
      )}
    </li>
  );
}
