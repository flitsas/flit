"use client";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { EstadoVacio, InlineAlert, Modal, StatusBadge, VehicleLoader } from "@flit/ui";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { VerTexto } from "@/components/textos/VistaTexto";
import { useToast } from "@/components/Toast";
import { BOTON_PRIMARIO_CLS, controlCls, INPUT_CLS } from "@/components/ui/estilos";
import { Interruptor } from "@/components/ui/Interruptor";
import { apiFetch } from "@/lib/api";
import { errorTope, mensajeError, TOPE_MAXIMO, TOPE_MINIMO, TOPE_POR_DEFECTO } from "@/lib/envioAutomaticoDp";
import { textosDp, type EstadoTextos } from "@/lib/textosDp";
import { aprobada, nombreDeVersion } from "@/lib/textosVista";
import type { ConfiguracionEmpresa } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

interface Datos {
  config: ConfiguracionEmpresa;
  textos: EstadoTextos;
}

async function cargarDatos(empresaId: string, signal: AbortSignal): Promise<Datos> {
  const [config, textos] = await Promise.all([apiFetch<ConfiguracionEmpresa>(`/admin/empresas/${empresaId}/configuracion`, { signal }), textosDp.estado("empresa", signal, empresaId)]);
  return { config, textos };
}

const SIN_TEXTO = "No hay un texto aprobado para esta empresa: aunque el envío esté encendido, no sale ninguna carta.";

/** Panel de la pantalla: misma receta que la bandeja (`rounded-2xl border border-border bg-card`), con título, descripción y estado. */
function Panel({ titulo, descripcion, estado, children }: { titulo: string; descripcion: string; estado?: ReactNode; children: ReactNode }) {
  return (
    <section aria-label={titulo} className="min-w-0 rounded-2xl border border-border bg-card">
      <header className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2 border-b border-border px-4 py-3 sm:px-5">
        <div className="min-w-0">
          <h3 className="text-sm font-semibold text-flit-primary">{titulo}</h3>
          <p className="mt-0.5 text-xs text-muted-foreground">{descripcion}</p>
        </div>
        {estado}
      </header>
      <div className="flex min-w-0 flex-col gap-4 px-4 py-4 sm:px-5">{children}</div>
    </section>
  );
}

/** Sub-bloque del panel: título pequeño y contenido alineado arriba, con fondo suave; las celdas de una fila miden lo mismo. */
function Celda({ titulo, children, ancha = false }: { titulo: string; children: ReactNode; ancha?: boolean }) {
  return (
    <div className={`flex min-w-0 flex-col gap-2 rounded-xl border border-border bg-secondary/40 p-3 ${ancha ? "md:col-span-2 xl:col-span-1" : ""}`}>
      <h4 className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">{titulo}</h4>
      {children}
    </div>
  );
}

/**
 * Enciende o apaga el envío automático de la empresa y fija el tope diario (1 a 500). Apagado es el estado por defecto.
 * El interruptor se guarda solo: nada queda encendido o apagado «sin guardar». Encenderlo se confirma, porque desde ahí salen cartas sin
 * que nadie las mire. Guardar es del tope.
 */
function Interruptores({ datos, empresaId, onGuardado }: { datos: Datos; empresaId: string; onGuardado: (config: ConfiguracionEmpresa) => void }) {
  const toast = useToast();
  const { config, textos } = datos;
  const activoGuardado = config.dpAutomaticoActivo ?? false;
  const topeGuardado = config.dpAutomaticoTopeDiario ?? TOPE_POR_DEFECTO;
  const [confirmando, setConfirmando] = useState(false);
  const [tope, setTope] = useState(String(topeGuardado));
  const [error, setError] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState(false);
  const sinModulo = !config.hasRightPetitionModule;
  const numero = Number(tope);
  const invalido = tope.trim() === "" ? errorTope(Number.NaN) : errorTope(numero);
  const sinCambios = numero === topeGuardado;

  /** Cada acción manda solo lo suyo: lo que no va, el servidor no lo toca. Lo otro pudo cambiarlo otra persona desde que se abrió. */
  const guardar = async (cambio: { activo?: boolean; topeDiario?: number }, aviso: string) => {
    setOcupado(true);
    setError(null);
    try {
      const queda = await apiFetch<ConfiguracionEmpresa>(`/admin/empresas/${empresaId}/envio-automatico-dp`, { method: "PUT", body: cambio });
      toast.show(aviso, "success");
      setConfirmando(false);
      onGuardado(queda);
    } catch (e) {
      setError(mensajeError(e, "No se pudo guardar el envío automático."));
    } finally {
      setOcupado(false);
    }
  };

  const alternar = (v: boolean) => {
    setError(null);
    if (v) setConfirmando(true);
    else void guardar({ activo: false }, "Envío automático apagado.");
  };

  const encendido = activoGuardado && !sinModulo;
  return (
    <Panel
      titulo="Envío automático de la empresa"
      descripcion="Cada día hábil salen solas las cartas de los comparendos que tienen algún argumento, hasta el tope diario."
      estado={<StatusBadge label={encendido ? "Encendido" : "Apagado"} tone={encendido ? "success" : "neutral"} />}
    >
      {sinModulo && (
        <InlineAlert tone="warning" compact>
          Esta empresa no tiene el módulo de derechos de petición, así que el envío automático no puede encenderse.
        </InlineAlert>
      )}
      <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-3">
        <Celda titulo="Estado">
          <Interruptor
            soloControl
            activo={encendido}
            onCambio={alternar}
            deshabilitado={sinModulo || ocupado}
            etiqueta="Enviar las cartas sin que nadie las revise"
            ayuda="Quedó apagado en todas las empresas al pasar a cartas. Se enciende una por una."
          />
        </Celda>
        <Celda titulo="Tope diario de cartas">
          <div className="flex flex-wrap items-stretch gap-2">
            <input
              id="tope-diario"
              aria-label="Tope diario de cartas"
              className={`${INPUT_CLS} !w-40 shrink-0`}
              type="number"
              inputMode="numeric"
              min={TOPE_MINIMO}
              max={TOPE_MAXIMO}
              step={1}
              value={tope}
              disabled={sinModulo}
              aria-invalid={invalido !== null}
              onChange={(e) => setTope(e.target.value)}
            />
            <button
              type="button"
              className={`${BOTON_PRIMARIO_CLS} h-10`}
              disabled={ocupado || sinModulo || invalido !== null || sinCambios}
              onClick={() => guardar({ topeDiario: numero }, "Tope diario guardado.")}
            >
              {ocupado ? "Guardando…" : "Guardar"}
            </button>
          </div>
          <span className="text-xs text-muted-foreground">De {TOPE_MINIMO} a {TOPE_MAXIMO} cartas por día. Cada una lleva hasta 250 comparendos.</span>
        </Celda>
        <Celda titulo="Cómo funciona" ancha>
          <ul className="flex list-disc flex-col gap-1 pl-4 text-xs text-muted-foreground">
            <li>Reúne en una carta los comparendos de un mismo propietario ante un mismo organismo.</li>
            <li>
              Solo escribe a organismos que reciben por correo y tienen encendido «Admite derechos de petición por correo» en el{" "}
              <Link href="/admin/organismos" className="font-semibold underline">Catálogo de organismos</Link>. Si ninguno lo tiene, no sale nada.
            </li>
            <li>Las de portal las arma y radica una persona.</li>
            <li>No toca comparendos pagados ni inactivos, y espera mientras una fotomulta tenga el 50 % de descuento.</li>
            <li>Lo que pase del tope sigue el siguiente día hábil.</li>
          </ul>
        </Celda>
      </div>
      {invalido && !sinModulo && <InlineAlert tone="warning" compact>{invalido}</InlineAlert>}
      {error && !confirmando && <InlineAlert tone="error" compact>{error}</InlineAlert>}
      {confirmando && (
        <Modal
          icono="alerta"
          open
          onClose={() => setConfirmando(false)}
          busy={ocupado}
          title="¿Encender el envío automático?"
          footer={
            <div className="flex flex-wrap justify-end gap-2">
              <button type="button" className={controlCls(false)} onClick={() => setConfirmando(false)} disabled={ocupado}>
                Volver
              </button>
              <button type="button" className={BOTON_PRIMARIO_CLS} onClick={() => void guardar({ activo: true, topeDiario: topeGuardado }, "Envío automático encendido.")} disabled={ocupado}>
                {ocupado ? "Encendiendo…" : "Encender"}
              </button>
            </div>
          }
        >
          <div className="flex flex-col gap-3 text-sm">
            <p>
              Desde el próximo día hábil salen correos a los organismos en nombre de esta empresa, hasta {topeGuardado === 1 ? "1 carta" : `${topeGuardado} cartas`} por día y sin que una persona las revise.
            </p>
            {!textos.vigente && <InlineAlert tone="warning" compact>{SIN_TEXTO} Empezarán a salir el día en que se apruebe uno.</InlineAlert>}
            {error && <InlineAlert tone="error" compact>{error}</InlineAlert>}
          </div>
        </Modal>
      )}
    </Panel>
  );
}

/** Con qué texto salen. Sin uno aprobado no sale nada, aunque esté encendido. */
function TextoDeLaEmpresa({ textos }: { textos: EstadoTextos }) {
  const [viendo, setViendo] = useState(false);
  const { vigente } = textos;
  return (
    <Panel
      titulo="Texto con que salen sus cartas"
      descripcion="El propio de la empresa, si su abogado aprobó uno, o el de FLIT."
      estado={<StatusBadge label={vigente ? "Aprobado" : "Sin aprobar"} tone={vigente ? "success" : "warning"} />}
    >
      {vigente ? (
        <div className="flex min-w-0 flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex min-w-0 flex-col gap-0.5">
            <p className="text-sm font-semibold first-letter:uppercase">{nombreDeVersion(vigente, "superAdmin")}</p>
            <p className="wrap-anywhere text-xs text-muted-foreground">
              {aprobada(vigente)}
              {vigente.nota && ` «${vigente.nota}»`}
            </p>
          </div>
          <button type="button" className={`${controlCls(false)} self-start max-sm:h-11 sm:self-auto`} onClick={() => setViendo(true)}>
            Ver la carta
          </button>
        </div>
      ) : (
        <InlineAlert tone="warning" compact>
          {SIN_TEXTO}{" "}
          <Link href="/admin/textos-dp" className="font-semibold underline">
            Ir al texto de FLIT
          </Link>
        </InlineAlert>
      )}
      {viendo && vigente && <VerTexto version={vigente} titulo={`Versión ${vigente.numero}`} onCerrar={() => setViendo(false)} />}
    </Panel>
  );
}

/** Lo de una empresa. Va con `key`: al elegir otra empieza de cero, y nunca se ven los datos de una con los botones de la otra. */
function EnvioDeEmpresa({ empresaId }: { empresaId: string }) {
  const carga = useCarga(`envio-automatico-dp:${empresaId}`, (signal) => cargarDatos(empresaId, signal));
  // Después de guardar se ve lo que respondió el servidor.
  const [config, setConfig] = useState<ConfiguracionEmpresa | null>(null);
  const datos = carga.datos && { ...carga.datos, config: config ?? carga.datos.config };
  return (
    <>
      {carga.estado === "loading" && <VehicleLoader label="Cargando el envío automático…" />}
      {carga.estado === "error" && (
        <InlineAlert tone="error">
          {carga.error}{" "}
          <button type="button" className="underline" onClick={carga.recargar}>
            Reintentar
          </button>
        </InlineAlert>
      )}
      {datos && (
        <>
          <Interruptores key={`${datos.config.dpAutomaticoActivo}:${datos.config.dpAutomaticoTopeDiario}`} datos={datos} empresaId={empresaId} onGuardado={setConfig} />
          <TextoDeLaEmpresa textos={datos.textos} />
        </>
      )}
    </>
  );
}

/** Pantalla del SuperAdmin para el envío automático de derechos de petición (Epic #14606, HU #14614). */
export default function EnvioAutomaticoDp() {
  const [empresaId, setEmpresaId] = useState<string | null>(null);

  return (
    <Requiere superAdmin>
      <section className="flex min-w-0 flex-col gap-6">
        <Encabezado
          titulo="Envío automático de derechos de petición"
          descripcion="Elige una empresa para encenderle o apagarle el envío automático de cartas y fijar el tope diario."
        />
        <SelectorEmpresa valor={empresaId} onCambio={setEmpresaId} />
        {empresaId ? (
          <EnvioDeEmpresa key={empresaId} empresaId={empresaId} />
        ) : (
          <EstadoVacio titulo="Elige una empresa" mensaje="Selecciona una empresa para ver y cambiar su envío automático de derechos de petición." />
        )}
      </section>
    </Requiere>
  );
}
