"use client";

import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { VehicleLoader } from "@flit/ui/Loader";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { UiStateBoundary, type UiStatus } from "@flit/ui/UiStateBoundary";
import { ApiError } from "@/lib/api";
import { consulta as consultaPorDefecto } from "@/lib/consulta/api";
import type { ConsultaRepositorio } from "@/lib/consulta/repositorio";
import type { Cupo, ServicioHabilitado } from "@/lib/consulta/tipos";
import { WIZARD_INPUT, WIZARD_LABEL } from "../catalogo/wizard-field-styles";
import { ToastProvider, useToast } from "@/components/Toast";
import { descargarBlob } from "@/lib/exportar/descarga";
import { formatearFechaHora, formatearNumero } from "@/lib/formato";
import { filasParaPdf, ResultadoConsulta } from "./ResultadoConsulta";

type Salida = { tipo: "ok"; datos: string | null; servicio: string; fecha: string } | { tipo: "fallo-proveedor" } | { tipo: "error" } | null;

const PANEL = "rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-4";

interface Props {
  repo?: ConsultaRepositorio;
  /** Super Admin: prueba los servicios de su catálogo. No descuenta cupo, no cobra y no entra al historial. */
  modoPrueba?: boolean;
}

/** Consulta rápida: elige el servicio, escribe el dato y mira el resultado al lado, sin desplazarse. */
export function ConsultaRapida(props: Props) {
  return (
    <ToastProvider>
      <PantallaConsulta {...props} />
    </ToastProvider>
  );
}

/** Nombre del archivo del PDF: `resumen-<servicio>.pdf`, legible y sin caracteres que el sistema de archivos rechace. */
export function nombreArchivoPdf(servicio: string): string {
  const base = servicio
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "");
  return `resumen-${base || "consulta"}.pdf`;
}

function PantallaConsulta({ repo = consultaPorDefecto, modoPrueba = false }: Props) {
  const avisar = useToast().show;
  const idDato = useId();
  const [servicios, setServicios] = useState<ServicioHabilitado[]>([]);
  const [cupo, setCupo] = useState<Cupo | null>(null);
  const [carga, setCarga] = useState<"cargando" | "listo" | "error">("cargando");
  const [intento, setIntento] = useState(0);
  const [servicioId, setServicioId] = useState("");
  const [dato, setDato] = useState("");
  const [falta, setFalta] = useState<string | null>(null);
  const [consultando, setConsultando] = useState(false);
  const [salida, setSalida] = useState<Salida>(null);
  const [generandoPdf, setGenerandoPdf] = useState(false);
  const [falloPdf, setFalloPdf] = useState(false);

  useEffect(() => {
    let vigente = true;
    const lista = modoPrueba ? repo.serviciosDePrueba() : repo.servicios();
    Promise.all([lista, modoPrueba ? Promise.resolve(null) : repo.cupo()])
      .then(([s, c]) => {
        if (!vigente) return;
        setServicios(s);
        setCupo(c);
        setCarga("listo");
      })
      .catch(() => vigente && setCarga("error"));
    return () => {
      vigente = false;
    };
  }, [repo, intento, modoPrueba]);

  const reintentarCarga = useCallback(() => {
    setCarga("cargando");
    setIntento((n) => n + 1);
  }, []);

  const opciones = useMemo(() => servicios.map((s) => ({ value: s.id, label: s.nombre })), [servicios]);
  const servicio = servicios.find((s) => s.id === servicioId);
  const agotado = !modoPrueba && cupo !== null && cupo.usado >= cupo.total;
  const porcentaje = cupo && cupo.total > 0 ? Math.min(100, Math.round((cupo.usado / cupo.total) * 100)) : 0;

  const consultar = async () => {
    if (consultando) return;
    setSalida(null);
    if (!servicio) return setFalta("Elige el servicio que vas a consultar.");
    if (!dato.trim()) return setFalta(`Escribe el dato a consultar (${servicio.campo.toLowerCase()}).`);
    setFalta(null);
    setFalloPdf(false);
    setConsultando(true);
    try {
      const r = await repo.consultar(servicio.id, dato.trim());
      if (!modoPrueba) setCupo(r.cupo);
      if (r.estado === "ok") {
        avisar(r.resumen);
        setSalida({ tipo: "ok", datos: r.datos, servicio: servicio.nombre, fecha: formatearFechaHora(new Date().toISOString()) });
        setDato("");
      } else if (r.estado === "fallo-proveedor") {
        setSalida({ tipo: "fallo-proveedor" });
      }
    } catch {
      setSalida({ tipo: "error" });
    } finally {
      setConsultando(false);
    }
  };

  const descargarPdf = async () => {
    if (salida?.tipo !== "ok" || generandoPdf) return;
    setFalloPdf(false);
    const filas = filasParaPdf(salida.datos);
    if (filas.length === 0) {
      avisar("No hay resumen para descargar.", "error");
      return;
    }
    setGenerandoPdf(true);
    try {
      const pdf = await repo.resumenPdf({ servicio: salida.servicio, fecha: salida.fecha, filas });
      descargarBlob(nombreArchivoPdf(salida.servicio), pdf);
      avisar("Se descargó el PDF del resumen.");
    } catch (error) {
      if (error instanceof ApiError && error.code === "resumen_invalido") avisar("No hay resumen para descargar.", "error");
      else setFalloPdf(true);
    } finally {
      setGenerandoPdf(false);
    }
  };

  const status: UiStatus = carga === "cargando" ? "loading" : carga === "error" ? "error" : "ready";

  return (
    <section aria-labelledby="titulo-consulta" className="flex min-w-0 flex-col gap-4 pb-28">
      <CabeceraModulo
        as="section"
        tituloId="titulo-consulta"
        aria-labelledby="titulo-consulta"
        titulo="Consulta rápida"
        descripcion={modoPrueba ? "Prueba los servicios de tu catálogo antes de habilitarlos a un cliente" : "Elige un servicio, escribe el dato y consulta"}
        icono="consulta-placa"
      />

      <UiStateBoundary status={status} errorMessage="No se pudo cargar la consulta." onRetry={reintentarCarga}>
        {servicios.length === 0 ? (
          <EstadoVacio
            titulo={modoPrueba ? "No hay servicios activos para probar" : "No tienes servicios habilitados"}
            mensaje={modoPrueba ? "Crea un servicio en el catálogo y déjalo Activo para probarlo aquí." : "Cuando se habilite un servicio para tu compañía, podrás consultarlo aquí."}
          />
        ) : (
          <div className="grid min-w-0 items-start gap-4 lg:grid-cols-[minmax(0,360px)_minmax(0,1fr)]">
            <form
              noValidate
              className={`flex min-w-0 flex-col gap-4 ${PANEL}`}
              onSubmit={(ev) => {
                ev.preventDefault();
                void consultar();
              }}
            >
              {modoPrueba ? (
                <InlineAlert tone="info" title="Modo prueba">
                  No descuenta cupo, no cobra y no aparece en el historial.
                </InlineAlert>
              ) : cupo ? (
                <div className="flex flex-col gap-1.5" data-testid="cupo">
                  <div className="flex items-baseline justify-between gap-2">
                    <span className={WIZARD_LABEL}>Tu cupo</span>
                    <span className="text-sm text-[color:var(--di-text-secondary)]">
                      Usado: <strong className="text-[color:var(--di-text-primary)]">{formatearNumero(cupo.usado)}</strong> de {formatearNumero(cupo.total)}
                    </span>
                  </div>
                  <div className="h-2 overflow-hidden rounded-full bg-[color:var(--di-surface-sunken)]" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={porcentaje}>
                    <div className="h-full rounded-full bg-[color:var(--di-action)]" style={{ width: `${porcentaje}%` }} />
                  </div>
                </div>
              ) : null}

              {agotado ? (
                <InlineAlert tone="warning" title="Cupo agotado">
                  Llegaste al límite de consultas de tu plan. Comunícate con operaciones para ampliarlo.
                </InlineAlert>
              ) : null}

              <SearchableSelect
                label="Servicio"
                options={opciones}
                value={servicioId}
                placeholder="Elige un servicio"
                onChange={(v) => {
                  setServicioId(v);
                  setFalta(null);
                  setSalida(null);
                }}
              />

              <div className="flex flex-col gap-1.5">
                <label htmlFor={idDato} className={WIZARD_LABEL}>
                  {servicio ? servicio.campo : "Dato a consultar"}
                </label>
                <input
                  id={idDato}
                  className={WIZARD_INPUT}
                  value={dato}
                  autoComplete="off"
                  disabled={agotado}
                  aria-invalid={falta ? true : undefined}
                  aria-describedby={falta ? `${idDato}-error` : undefined}
                  onChange={(e) => {
                    setDato(e.target.value);
                    setFalta(null);
                  }}
                />
                {falta ? (
                  <span id={`${idDato}-error`} role="alert" className="text-xs font-medium text-flit-alert">
                    {falta}
                  </span>
                ) : (
                  <span className="text-xs text-[color:var(--di-text-tertiary)]">
                    {modoPrueba ? "Escribe un dato real o de prueba del proveedor." : "Cada consulta exitosa descuenta una del cupo."}
                  </span>
                )}
              </div>

              <Button
                type="submit"
                variant="primary"
                disabled={agotado}
                aria-disabled={consultando || undefined}
                aria-busy={consultando || undefined}
                className="aria-disabled:cursor-progress aria-disabled:opacity-60"
              >
                Consultar
              </Button>
            </form>

            <div className="flex min-w-0 flex-col gap-3">
              {salida?.tipo === "fallo-proveedor" ? (
                <InlineAlert tone="error" title="El proveedor no respondió">
                  {modoPrueba
                    ? "La prueba no se pudo completar. Revisa la conexión del servicio y la credencial de tu cuenta."
                    : "La consulta no se pudo completar y no se descontó de tu cupo. Intenta de nuevo en unos minutos."}
                </InlineAlert>
              ) : null}
              {salida?.tipo === "error" ? <InlineAlert tone="error">No se pudo realizar la consulta. Intenta de nuevo.</InlineAlert> : null}
              {salida?.tipo === "ok" && falloPdf ? (
                <InlineAlert
                  tone="error"
                  title="No se pudo generar el PDF"
                  action={
                    <Button variant="secondary" size="sm" onClick={() => void descargarPdf()}>
                      Reintentar
                    </Button>
                  }
                >
                  No se descargó ningún archivo. Intenta de nuevo.
                </InlineAlert>
              ) : null}
              {consultando ? (
                <VehicleLoader label="Consultando…" />
              ) : salida?.tipo === "ok" ? (
                <ResultadoConsulta datos={salida.datos} onDescargarPdf={() => void descargarPdf()} descargandoPdf={generandoPdf} />
              ) : (
                <div className="flex min-h-40 items-center justify-center rounded-[9px] border border-dashed border-[color:var(--di-border)] p-6 text-center text-sm text-[color:var(--di-text-tertiary)]">
                  El resultado de la consulta aparecerá aquí.
                </div>
              )}
            </div>
          </div>
        )}
      </UiStateBoundary>
    </section>
  );
}
