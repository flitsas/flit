"use client";

import Link from "next/link";
import { useEffect, useId, useState, type ReactNode } from "react";
import { Button, buttonClass } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { VehicleLoader } from "@flit/ui/Loader";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { formatearEntradaPesos, formatearNumero, formatearPesos, soloDigitos } from "@/lib/formato";
import { habilitaciones as repoPorDefecto, type HabilitacionesRepositorio } from "@/lib/habilitaciones/repositorio";
import { calcularRecarga, leyendaCupo, MAX_DESTINATARIOS } from "@/lib/habilitaciones/recarga";
import { ApiError } from "@/lib/api";
import { ToastProvider, useToast } from "@/components/Toast";
import { DestinatariosAviso, useDestinatariosAviso } from "./DestinatariosAviso";
import { ESTADO_TEXTO, type Habilitacion, type ResultadoRecarga } from "@/lib/habilitaciones/tipos";

const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5";
const ETIQUETA = "text-xs font-semibold uppercase tracking-wide text-[color:var(--di-text-tertiary)]";

function Dato({ etiqueta, children }: { etiqueta: string; children: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col gap-1">
      <dt className={ETIQUETA}>{etiqueta}</dt>
      <dd className="break-words text-base font-semibold text-[color:var(--di-text-primary)]">{children}</dd>
    </div>
  );
}

function Fila({ etiqueta, valor, destacado = false }: { etiqueta: string; valor: string; destacado?: boolean }) {
  return (
    <div className="flex items-baseline justify-between gap-4 border-b border-[color:var(--di-border)] pb-3 last:border-b-0 last:pb-0">
      <dt className="text-sm text-[color:var(--di-text-secondary)]">{etiqueta}</dt>
      <dd className={`text-right font-semibold ${destacado ? "text-xl text-[color:var(--di-action)]" : "text-sm text-[color:var(--di-text-primary)]"}`}>{valor}</dd>
    </div>
  );
}

interface Props {
  habilitacionId: string;
  repo?: HabilitacionesRepositorio;
}

/** Recarga del cupo por valor pagado: el valor se convierte en consultas al precio pactado. */
export function RecargaHabilitacion(props: Props) {
  return (
    <ToastProvider>
      <Recarga {...props} />
    </ToastProvider>
  );
}

function Recarga({ habilitacionId, repo = repoPorDefecto }: Props) {
  const id = useId();
  const toast = useToast();
  const aviso = useDestinatariosAviso(repo, habilitacionId);
  const [errorAviso, setErrorAviso] = useState<string | null>(null);
  const [habilitacion, setHabilitacion] = useState<Habilitacion | null>(null);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [intento, setIntento] = useState(0);
  const [valor, setValor] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [enviando, setEnviando] = useState(false);
  const [resultado, setResultado] = useState<ResultadoRecarga | null>(null);

  useEffect(() => {
    let vigente = true;
    repo
      .listar()
      .then((lista) => {
        if (!vigente) return;
        setHabilitacion(lista.find((h) => h.id === habilitacionId) ?? null);
        setStatus("ready");
      })
      .catch(() => vigente && setStatus("error"));
    return () => {
      vigente = false;
    };
  }, [repo, habilitacionId, intento]);

  const numero = Number(valor);
  const calculo = habilitacion ? calcularRecarga(numero, habilitacion.precio) : null;
  const consultas = calculo?.consultas ?? 0;
  const sobrante = calculo?.sobrante ?? 0;

  const marcados = aviso.lista.filter((d) => d.marcado).map((d) => d.correo);

  const reiniciar = () => {
    setResultado(null);
    setValor("");
    setIntento((n) => n + 1);
    aviso.recargar();
  };

  const aplicar = async () => {
    if (enviando) return;
    setError(null);
    setErrorAviso(null);
    if (!habilitacion) return;
    if (!calculo || calculo.consultas <= 0) {
      setError(`El valor debe alcanzar para al menos una consulta (${formatearPesos(habilitacion.precio)}).`);
      return;
    }
    if (marcados.length === 0) {
      setErrorAviso("Elige al menos un destinatario.");
      return;
    }
    if (marcados.length > MAX_DESTINATARIOS) {
      setErrorAviso(`Máximo ${MAX_DESTINATARIOS} destinatarios.`);
      return;
    }
    setEnviando(true);
    try {
      const respuesta = await repo.recargar(habilitacion.id, numero, marcados);
      setResultado(respuesta);
      toast.show(respuesta.mensaje);
    } catch (e) {
      // Ante un error de validación el backend no recarga ni avisa: se muestra su mensaje junto a lo que hay que corregir.
      const errores = e instanceof ApiError && e.status === 400 ? e.errores : undefined;
      if (errores?.destinatarios?.[0]) setErrorAviso(errores.destinatarios[0]);
      else setError(errores?.valor?.[0] ?? "No se pudo aplicar la recarga. Intenta de nuevo; no se cobró ni se sumó nada.");
    } finally {
      setEnviando(false);
    }
  };

  return (
    <section aria-labelledby="titulo-recarga" className="flex min-w-0 flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-recarga"
        aria-labelledby="titulo-recarga"
        titulo="Recargar cupo"
        descripcion="Escribe lo que pagó el cliente y se convierte en consultas al precio pactado"
        icono="empresas"
      />

      {status === "loading" ? (
        <VehicleLoader label="Cargando la habilitación…" />
      ) : (
        <UiStateBoundary
          status={status}
          errorMessage="No se pudo cargar la habilitación."
          onRetry={() => {
            setStatus("loading");
            setIntento((n) => n + 1);
          }}
        >
          {!habilitacion ? (
            <EstadoVacio
              titulo="No encontramos esta habilitación"
              mensaje="Puede que ya no exista. Vuelve a la lista de clientes habilitados."
              acciones={[
                <Link key="volver" href="/habilitaciones" className={buttonClass({ size: "sm" })}>
                  Volver a clientes
                </Link>,
              ]}
            />

          ) : (
            <div className="grid min-w-0 items-start gap-4 lg:grid-cols-[minmax(0,1fr)_320px]">
              <div className="flex min-w-0 flex-col gap-4">
                <section className={PANEL} aria-label="Habilitación">
                  <dl className="grid gap-x-6 gap-y-5 sm:grid-cols-2">
                    <Dato etiqueta="Cliente">{habilitacion.cliente}</Dato>
                    <Dato etiqueta="Servicio">{habilitacion.servicioNombre}</Dato>
                    <Dato etiqueta="Precio por consulta">{formatearPesos(habilitacion.precio)}</Dato>
                    <Dato etiqueta="Estado">{ESTADO_TEXTO[habilitacion.estado]}</Dato>
                  </dl>
                </section>

                <section className={PANEL}>
                  <label htmlFor={`${id}-valor`} className="block text-base font-bold text-[color:var(--di-text-primary)]">
                    ¿Cuánto pagó el cliente?
                  </label>
                  <p className="mt-1 text-sm text-[color:var(--di-text-secondary)]">Escribe el valor en pesos, sin puntos ni comas.</p>
                  <div className="relative mt-4">
                    <span aria-hidden="true" className="pointer-events-none absolute inset-y-0 left-4 flex items-center text-2xl font-semibold text-[color:var(--di-text-tertiary)]">
                      $
                    </span>
                    <input
                      id={`${id}-valor`}
                      inputMode="numeric"
                      placeholder="0"
                      autoComplete="off"
                      value={formatearEntradaPesos(valor)}
                      aria-describedby={`${id}-calculo`}
                      onChange={(e) => {
                        setValor(soloDigitos(e.target.value));
                        setError(null);
                      }}
                      className="w-full rounded-[9px] border border-[color:var(--di-border)] bg-white py-3 pl-10 pr-4 text-2xl font-semibold text-[color:var(--di-text-primary)] placeholder:text-[color:var(--di-text-tertiary)] focus-visible:border-[color:var(--di-action)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
                    />
                  </div>
                </section>

                <DestinatariosAviso
                  aviso={aviso}
                  error={errorAviso}
                  onCambio={() => setErrorAviso(null)}
                  deshabilitado={enviando}
                />

                {error ? <InlineAlert tone="error">{error}</InlineAlert> : null}
              </div>

              <aside aria-label="Así quedará" className={`${PANEL} lg:sticky lg:top-4`}>
                <h2 className="text-base font-bold text-[color:var(--di-text-primary)]">Así quedará</h2>
                <div id={`${id}-calculo`} aria-live="polite" className="mt-4">
                  <dl className="flex flex-col gap-3">
                    <Fila etiqueta="Cupo ahora" valor={leyendaCupo(habilitacion.restante, habilitacion.cupoTotal)} />
                    <Fila etiqueta="Consultas que se suman" valor={consultas > 0 ? `+${formatearNumero(consultas)}` : "—"} destacado={consultas > 0} />
                    <Fila
                      etiqueta="Cupo después"
                      valor={consultas > 0 ? leyendaCupo(habilitacion.restante + consultas, habilitacion.cupoTotal + consultas) : "—"}
                    />
                    {sobrante > 0 ? <Fila etiqueta="Queda a favor del cliente" valor={formatearPesos(sobrante)} /> : null}
                  </dl>
                  <p className="mt-4 text-xs leading-relaxed text-[color:var(--di-text-tertiary)]">
                    {consultas > 0
                      ? `${formatearPesos(numero)} ÷ ${formatearPesos(habilitacion.precio)} por consulta.`
                      : "Escribe el valor pagado para ver cuántas consultas se suman."}
                  </p>
                  <p className="mt-3 border-t border-[color:var(--di-border)] pt-3 text-sm font-semibold text-[color:var(--di-text-primary)]">
                    Aviso a {marcados.length} {marcados.length === 1 ? "destinatario" : "destinatarios"}
                  </p>
                </div>

                <Button
                  variant="primary"
                  className="mt-5 w-full aria-disabled:cursor-progress aria-disabled:opacity-60"
                  onClick={() => void aplicar()}
                  aria-disabled={enviando || undefined}
                  aria-busy={enviando || undefined}
                  disabled={!enviando && (aviso.estado === "cargando" || !calculo || calculo.consultas <= 0)}
                >
                  Aplicar recarga al cupo
                </Button>
                {enviando ? <VehicleLoader label="Aplicando la recarga…" /> : null}
                <Link href="/habilitaciones" className="mt-3 block text-center text-sm font-semibold text-[color:var(--di-action)] hover:underline">
                  Cancelar
                </Link>
              </aside>
            </div>
          )}
        </UiStateBoundary>
      )}

      {resultado ? (
        <Modal
          open
          onClose={reiniciar}
          title="Cupo recargado"
          icono="empresas"
          size="sm"
          footer={
            <div className="flex flex-wrap justify-end gap-3">
              <Link href="/habilitaciones" className={buttonClass({ size: "sm" })}>
                Volver a clientes
              </Link>
              <Button variant="secondary" onClick={reiniciar}>
                Hacer otra recarga
              </Button>
            </div>
          }
        >
          <InlineAlert tone="success">
            {resultado.cuposSumados === 1 ? "Se sumó 1 consulta." : `Se sumaron ${formatearNumero(resultado.cuposSumados)} consultas.`} El cupo quedó en {formatearNumero(resultado.cupoTotal)}.
            {resultado.saldoAFavor > 0 ? ` Quedó ${formatearPesos(resultado.saldoAFavor)} a favor del cliente.` : ""}
          </InlineAlert>
        </Modal>
      ) : null}
    </section>
  );
}
