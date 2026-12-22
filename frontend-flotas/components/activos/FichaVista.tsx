"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { INLINE_ALERT_TONES } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { Pestanas } from "@flit/ui/Pestanas";
import { Placa } from "@flit/ui/Placa";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { useToast } from "@/components/Toast";
import { DescriptorAyuda } from "@/components/ui/DescriptorAyuda";
import { ApiError } from "@/lib/api";
import {
  cargarFicha, cargarHistorialVehiculo, cargarRuntTecnicos, enlaceFicha360Pdf, quitarMantenimiento, quitarSiniestro, revalidarVehiculo,
  type CambioVehiculo, type EventoHistorial, type Ficha, type MantenimientoFila, type RespuestaRuntTecnicos, type ResultadoRevalidacion, type SiniestroFila,
} from "@/lib/activos/api";
import { ESTADO_ACTIVO_TEXTO, RECLAMO_TEXTO, TIPO_SINIESTRO_TEXTO } from "@/lib/activos/catalogos";
import { enlaceConstanciaPlaca } from "@/lib/flota/archivos";
import {
  cargarDetalleComparendoVivo, cargarImpuestosPlaca, cargarMultasPlaca,
  type DetalleComparendoVivoResponse, type ImpuestoDetalladoPlaca, type MultaDetallada,
} from "@/lib/flota/oleada3";
import { textoComparendos, textoImpuesto } from "@/lib/flota/pilares";
import { textoVencimiento } from "@/lib/flota/vencimientos";
import { ConciliarModal, DatosActivoModal, MantenimientoModal, SiniestroModal } from "./FormulariosFicha";
import { FichaExtensionesTab } from "./FichaExtensionesTab";
import { BadgeNivel, fecha, numero, pesos } from "./utiles";

type ModalTipo = "estado" | "datos" | "siniestro" | "mantenimiento" | null;
type TabFicha = "resumen" | "runt" | "multas" | "impuestos" | "inspeccion" | "historial" | "hoja";

const ORIGENES: Record<string, { etiqueta: string; href: string }> = {
  gerencial: { etiqueta: "Monitor Gerencial", href: "/monitores" },
  flota360: { etiqueta: "Flota 360°", href: "/monitores?vista=flota360" },
  soat: { etiqueta: "Monitor Seguros (SOAT)", href: "/monitores?vista=soat" },
  rtm: { etiqueta: "Monitor RTM", href: "/monitores?vista=rtm" },
  impuestos: { etiqueta: "Monitor Impuestos", href: "/monitores?vista=impuestos" },
  multas: { etiqueta: "Monitor Multas", href: "/monitores?vista=multas" },
  conciliacion: { etiqueta: "Conciliación", href: "/activos/conciliacion" },
  activos: { etiqueta: "Activos", href: "/activos" },
};

function normalizarTab(raw: string | null): TabFicha {
  if (raw === "runt" || raw === "documentos" || raw === "soat" || raw === "rtm") return "runt";
  if (raw === "multas" || raw === "comparendos") return "multas";
  if (raw === "impuestos") return "impuestos";
  if (raw === "inspeccion" || raw === "fotos" || raw === "manual") return "inspeccion";
  if (raw === "historial") return "historial";
  if (raw === "hoja" || raw === "siniestros" || raw === "mantenimientos") return "hoja";
  return "resumen";
}

const Dato = ({ k, v }: { k: string; v: React.ReactNode }) => (
  <div className="flex flex-col">
    <dt className="text-xs text-[color:var(--di-text-tertiary)]">{k}</dt>
    <dd className="text-sm font-medium text-[color:var(--di-text-primary)]">{v ?? "—"}</dd>
  </div>
);

const ETIQUETA_ACCION: Record<string, string> = {
  "flota.vehiculo.revalidado": "Revalidación en RUNT",
  "flota.vehiculo.runt_tecnicos": "Captura de ficha técnica RUNT",
  "flota.comparendo.detalle_vivo": "Consulta de detalle en vivo (Comparendos)",
  "flota.vencimientos.editados": "Edición manual de vencimientos",
  "flota.agregada": "Vehículo incorporado a la flota",
};

function parsearCambios(detalle: string): CambioVehiculo[] {
  try {
    const parsed = JSON.parse(detalle) as { cambios?: CambioVehiculo[] };
    return Array.isArray(parsed.cambios) ? parsed.cambios : [];
  } catch {
    return [];
  }
}

/** Ficha 360° contextual del vehículo: respeta ?tab= y ?desde= para no perder el monitor de origen al volver atrás. */
export function FichaVista({ placa, puedeGestionar }: { placa: string; puedeGestionar: boolean }) {
  const router = useRouter();
  const searchParams = useSearchParams();
  const toast = useToast();

  const desdeKey = searchParams?.get("desde") ?? "activos";
  const origen = ORIGENES[desdeKey] ?? ORIGENES.activos;
  const [tab, setTab] = useState<TabFicha>(() => normalizarTab(searchParams?.get("tab") ?? null));

  const [ficha, setFicha] = useState<Ficha | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  const [modal, setModal] = useState<ModalTipo>(null);
  const [editSiniestro, setEditSiniestro] = useState<SiniestroFila | null>(null);
  const [editMant, setEditMant] = useState<MantenimientoFila | null>(null);
  const [revalidando, setRevalidando] = useState(false);
  const [diff, setDiff] = useState<ResultadoRevalidacion | null>(null);
  const [runt, setRunt] = useState<RespuestaRuntTecnicos | null>(null);
  const [historial, setHistorial] = useState<EventoHistorial[]>([]);
  const [multas, setMultas] = useState<MultaDetallada[] | null>(null);
  const [impuestoDet, setImpuestoDet] = useState<ImpuestoDetalladoPlaca | null>(null);
  const [vivo, setVivo] = useState<DetalleComparendoVivoResponse | null>(null);
  const [cargandoVivo, setCargandoVivo] = useState<string | null>(null);

  const tabParam = searchParams?.get("tab") ?? null;
  const [tabParamVisto, setTabParamVisto] = useState(tabParam);
  if (tabParam !== tabParamVisto) {
    setTabParamVisto(tabParam);
    if (tabParam) setTab(normalizarTab(tabParam));
  }

  useEffect(() => {
    const control = new AbortController();
    cargarFicha(placa, control.signal)
      .then((f) => { setFicha(f); setError(null); })
      .catch((e: unknown) => { if (!control.signal.aborted) setError(e instanceof ApiError ? e.message : "No se pudo cargar la ficha."); });
    cargarRuntTecnicos(placa, control.signal).then(setRunt).catch(() => setRunt(null));
    cargarHistorialVehiculo(placa, control.signal).then((h) => setHistorial(h.eventos)).catch(() => undefined);
    cargarMultasPlaca(placa, control.signal).then((m) => setMultas(m.filas)).catch(() => setMultas([]));
    cargarImpuestosPlaca(placa, control.signal).then(setImpuestoDet).catch(() => setImpuestoDet(null));
    return () => control.abort();
  }, [placa, version]);

  const recargar = useCallback(() => setVersion((v) => v + 1), []);
  const cerrar = () => { setModal(null); setEditSiniestro(null); setEditMant(null); };

  const revalidar = async () => {
    setRevalidando(true);
    try {
      const r = await revalidarVehiculo(placa);
      setDiff(r);
      recargar();
      toast.show(r.huboCambios ? `Se detectaron ${r.cambios.length} cambios en RUNT.` : "Revalidado en RUNT: sin cambios.");
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo revalidar en el RUNT.", "error");
    } finally {
      setRevalidando(false);
    }
  };

  const consultarVivo = async (numeroComp: string) => {
    setCargandoVivo(numeroComp);
    try {
      setVivo(await cargarDetalleComparendoVivo(numeroComp, placa));
    } finally {
      setCargandoVivo(null);
    }
  };

  const borrar = async (que: "siniestro" | "mantenimiento", id: string) => {
    if (!window.confirm(`¿Quitar este ${que} de la hoja de vida?`)) return;
    try {
      await (que === "siniestro" ? quitarSiniestro(id) : quitarMantenimiento(id));
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo quitar.", "error");
    }
  };

  if (error) {
    return (
      <div className="flex flex-col gap-3">
        <p role="alert" className="text-sm">{error}</p>
        <div><Button size="sm" variant="secondary" onClick={() => router.push(origen.href)}>← Volver a {origen.etiqueta}</Button></div>
      </div>
    );
  }
  if (!ficha) return <p className="text-sm" aria-busy="true">Cargando la ficha 360°…</p>;

  const compTexto = textoComparendos(ficha.comparendos);
  const impTexto = textoImpuesto(ficha.impuesto);
  const tonoBanner = ficha.riesgo.nivel === "alto" ? INLINE_ALERT_TONES.error : ficha.riesgo.nivel === "medio" ? INLINE_ALERT_TONES.warning : INLINE_ALERT_TONES.success;
  const tec = runt?.tecnicos;

  return (
    <div className="flex w-full flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo={<span className="flex items-center gap-3"><Placa placa={ficha.placa} size="lg" /> {ficha.marca ?? tec?.marca ?? ""} {ficha.linea ?? tec?.linea ?? ""}</span>}
        miga={[{ etiqueta: origen.etiqueta, href: origen.href }, { etiqueta: ficha.placa }]}
        acciones={
          <div className="flex flex-wrap items-center gap-2">
            <Button size="sm" variant="ghost" onClick={() => router.push(origen.href)}>
              ← Volver a {origen.etiqueta}
            </Button>
            <Button size="sm" variant="secondary" onClick={() => window.open(enlaceFicha360Pdf(ficha.placa), "_blank", "noopener,noreferrer")}>
              Ficha 360° (PDF)
            </Button>
            <Button size="sm" variant="secondary" onClick={() => window.open(enlaceConstanciaPlaca(ficha.placa), "_blank", "noopener,noreferrer")}>
              Constancia PDF
            </Button>
            <Button size="sm" variant="secondary" onClick={() => router.push(`/contratos/recobro?q=${encodeURIComponent(ficha.placa)}`)}>
              Ver en Recobro
            </Button>
            {puedeGestionar && (
              <>
                <Button size="sm" cargando={revalidando} onClick={() => void revalidar()}>
                  Revalidar RUNT
                </Button>
                <Button size="sm" variant="secondary" onClick={() => setModal("estado")}>Conciliar</Button>
                <Button size="sm" variant="secondary" onClick={() => setModal("datos")}>Editar datos</Button>
              </>
            )}
            <DescriptorAyuda clave="origenDatos" alineacion="right" />
          </div>
        }
      />

      {/* Banner semafórico con tokens oficiales */}
      <section
        aria-label="Riesgo de hoy"
        className="flex flex-wrap items-center justify-between gap-3 rounded-[9px] border px-5 py-4"
        style={{ background: tonoBanner.background, borderColor: tonoBanner.border, color: tonoBanner.color }}
      >
        <div className="flex flex-wrap items-center gap-3">
          <BadgeNivel nivel={ficha.riesgo.nivel} />
          <span className="text-sm font-semibold">
            {ficha.riesgo.motivos.length > 0 ? "Riesgo de hoy · Lo que hay que atender:" : "Sin alertas activas en este vehículo"}
          </span>
          {ficha.riesgo.motivos.map((m) => (
            <span key={m.clave} className="rounded-full bg-[var(--di-surface-elevated)] px-2.5 py-0.5 text-xs font-medium text-[color:var(--di-text-primary)]">
              {m.texto}
            </span>
          ))}
        </div>
        {ficha.otroPropietario && <StatusBadge tone="danger" label="Ya no figura a nombre de la empresa" />}
      </section>

      <Pestanas
        ariaLabel="Secciones de la ficha del vehículo"
        active={tab}
        onChange={setTab}
        tabs={[
          {
            id: "resumen",
            label: "Resumen 360°",
            content: (
              <div className="grid w-full gap-5 lg:grid-cols-3">
                <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="mb-3 flex items-center gap-2">
                    <h2 className="text-sm font-semibold">Propiedad e Inventario</h2>
                    <DescriptorAyuda clave="conciliacion" />
                  </div>
                  <dl className="grid grid-cols-2 gap-3">
                    <Dato k="Estado" v={ESTADO_ACTIVO_TEXTO[ficha.estado.clave]} />
                    <Dato k="Desde" v={fecha(ficha.estado.desde)} />
                    <Dato k="Marca / Línea" v={[ficha.marca ?? tec?.marca, ficha.linea ?? tec?.linea].filter(Boolean).join(" ") || "—"} />
                    <Dato k="Modelo / Año" v={tec?.modelo ?? "—"} />
                    <Dato k="VIN / Chasis" v={ficha.vin ?? tec?.vin ?? tec?.noChasis} />
                    <Dato k="Valor activo" v={pesos(ficha.valor)} />
                    <Dato k="Ingreso a flota" v={fecha(ficha.entregado)} />
                    <Dato k="Secretaría RUNT" v={tec?.organismoTransito ?? "—"} />
                    {ficha.estado.nota && <div className="col-span-2"><Dato k="Nota de conciliación" v={ficha.estado.nota} /></div>}
                  </dl>
                </section>

                <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="mb-3 flex items-center gap-2">
                    <h2 className="text-sm font-semibold">Documentos y Obligaciones</h2>
                    <DescriptorAyuda clave="rtmPrimeraRevision" />
                  </div>
                  <dl className="grid gap-3">
                    <Dato
                      k="SOAT"
                      v={
                        <span className="flex items-center gap-2">
                          <StatusBadge tone={ficha.soat.clave === "vencido" ? "danger" : ficha.soat.clave === "por_vencer" ? "warning" : ficha.soat.clave === "vigente" ? "success" : "neutral"} label={textoVencimiento(ficha.soat)} />
                          <span className="text-xs text-[color:var(--di-text-tertiary)]">{fecha(ficha.soatVence)}</span>
                        </span>
                      }
                    />
                    <Dato
                      k="Revisión técnico-mecánica"
                      v={
                        <span className="flex flex-wrap items-center gap-2">
                          <StatusBadge tone={ficha.rtm.clave === "vencido" ? "danger" : ficha.rtm.clave === "por_vencer" ? "warning" : ficha.rtm.clave === "vigente" ? "success" : "neutral"} label={textoVencimiento(ficha.rtm)} />
                          <span className="text-xs text-[color:var(--di-text-tertiary)]">
                            {ficha.rtm.clave === "no_aplica_aun" && ficha.rtmAplicaDesde
                              ? `Aplica desde ${fecha(ficha.rtmAplicaDesde)}`
                              : fecha(ficha.rtmVence)}
                          </span>
                        </span>
                      }
                    />
                    <Dato k="Comparendos" v={<StatusBadge tone={compTexto.tono} label={`${compTexto.texto}${compTexto.detalle ? ` · ${compTexto.detalle}` : ""}`} />} />
                    <Dato k="Impuesto vehicular" v={<StatusBadge tone={impTexto.tono} label={`${impTexto.texto}${impTexto.detalle ? ` · ${impTexto.detalle}` : ""}`} />} />
                  </dl>
                </section>

                <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="mb-3 flex items-center gap-2">
                    <h2 className="text-sm font-semibold">Costo conocido (12 meses)</h2>
                    <DescriptorAyuda clave="costo12m" />
                  </div>
                  <dl className="grid grid-cols-2 gap-3">
                    <div className="col-span-2"><Dato k="Total acumulado 12m" v={<span className="text-lg font-bold tabular-nums">{pesos(ficha.costo12m?.total ?? 0)}</span>} /></div>
                    <Dato k="Comparendos" v={pesos(ficha.costo12m?.comparendos ?? 0)} />
                    <Dato k="Impuestos" v={pesos(ficha.costo12m?.impuesto ?? 0)} />
                    <Dato k="Siniestros neto" v={pesos(ficha.costo12m?.siniestrosNeto ?? 0)} />
                    <Dato k="Mantenimientos" v={pesos(ficha.costo12m?.mantenimiento ?? 0)} />
                  </dl>
                </section>
              </div>
            ),
          },
          {
            id: "runt",
            label: "Ficha Técnica RUNT y Documentos",
            content: (
              <div className="flex w-full flex-col gap-5">
                <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="mb-4 flex flex-wrap items-center justify-between gap-2">
                    <div className="flex items-center gap-2">
                      <h2 className="text-sm font-semibold">Datos Técnicos del RUNT</h2>
                      <DescriptorAyuda clave="origenDatos" />
                      {runt?.consultadoEn && <span className="text-xs text-[color:var(--di-text-tertiary)]">· Consultado {fecha(runt.consultadoEn.slice(0, 10))}</span>}
                    </div>
                    {puedeGestionar && (
                      <Button size="sm" variant="secondary" cargando={revalidando} onClick={() => void revalidar()}>
                        Consultar / Actualizar RUNT
                      </Button>
                    )}
                  </div>
                  {!tec ? (
                    <EstadoVacio
                      titulo="Sin ficha técnica RUNT capturada aún"
                      mensaje="Pulsa «Consultar / Actualizar RUNT» para traer marca, tipo, modelo, cilindraje, secretaría, VIN/chasis, prendas, blindaje y año de matrícula."
                      nivelTitulo={3}
                      acciones={puedeGestionar ? [<Button key="runt" size="sm" cargando={revalidando} onClick={() => void revalidar()}>Consultar RUNT ahora</Button>] : undefined}
                    />
                  ) : (
                    <dl className="grid gap-4 sm:grid-cols-3 lg:grid-cols-4">
                      <Dato k="Marca" v={tec.marca} />
                      <Dato k="Línea" v={tec.linea} />
                      <Dato k="Tipo / Clase" v={tec.claseVehiculo} />
                      <Dato k="Modelo" v={tec.modelo} />
                      <Dato k="Servicio" v={tec.tipoServicio} />
                      <Dato k="Cilindraje" v={tec.cilindraje} />
                      <Dato k="Combustible" v={tec.combustible} />
                      <Dato k="Color" v={tec.color} />
                      <Dato k="Secretaría / Organismo" v={tec.organismoTransito} />
                      <Dato k="Fecha / Año de matrícula" v={tec.fechaMatricula ? `${fecha(tec.fechaMatricula)} (${tec.fechaMatricula.slice(0, 4)})` : "—"} />
                      <Dato k="VIN" v={tec.vin ?? ficha.vin} />
                      <Dato k="N.º Chasis" v={tec.noChasis} />
                      <Dato k="Prendas" v={tec.prendas} />
                      <Dato k="Gravámenes" v={tec.tieneGravamenes} />
                      <Dato k="Blindaje" v={tec.blindado ? `${tec.blindado}${tec.nivelBlindaje ? ` · Nivel ${tec.nivelBlindaje}` : ""}` : "No reportado"} />
                      <Dato k="Estado en RUNT" v={tec.estadoVehiculo} />
                    </dl>
                  )}
                </section>

                <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <h2 className="mb-3 text-sm font-semibold">Vigencia de SOAT y Revisión Técnico-Mecánica</h2>
                  <dl className="grid gap-4 sm:grid-cols-2">
                    <Dato
                      k="SOAT"
                      v={
                        <span className="flex items-center gap-2">
                          <StatusBadge tone={ficha.soat.clave === "vencido" ? "danger" : ficha.soat.clave === "por_vencer" ? "warning" : ficha.soat.clave === "vigente" ? "success" : "neutral"} label={textoVencimiento(ficha.soat)} />
                          <span>Vence: {fecha(ficha.soatVence)}</span>
                        </span>
                      }
                    />
                    <Dato
                      k="Revisión Técnico-Mecánica (RTM)"
                      v={
                        <span className="flex flex-wrap items-center gap-2">
                          <StatusBadge tone={ficha.rtm.clave === "vencido" ? "danger" : ficha.rtm.clave === "por_vencer" ? "warning" : ficha.rtm.clave === "vigente" ? "success" : "neutral"} label={textoVencimiento(ficha.rtm)} />
                          <span>
                            {ficha.rtm.clave === "no_aplica_aun" && ficha.rtmAplicaDesde
                              ? `Primera revisión desde: ${fecha(ficha.rtmAplicaDesde)}`
                              : `Vence: ${fecha(ficha.rtmVence)}`}
                          </span>
                        </span>
                      }
                    />
                  </dl>
                </section>
              </div>
            ),
          },
          {
            id: "multas",
            label: "Multas y Comparendos",
            count: multas?.length,
            content: (
              <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                <div className="mb-3 flex items-center gap-2">
                  <h2 className="text-sm font-semibold">Detalle completo de Comparendos de la placa</h2>
                  <DescriptorAyuda clave="multasExposicion" />
                </div>
                {!multas ? (
                  <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando multas…</p>
                ) : multas.length === 0 ? (
                  <EstadoVacio
                    titulo="Sin comparendos reportados"
                    mensaje="Comparendos no reporta multas activas para esta placa en la última consulta."
                    nivelTitulo={3}
                  />
                ) : (
                  <div className="overflow-x-auto">
                    <table className="w-full text-left text-xs">
                      <thead>
                        <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                          <th className="py-2 pr-3">Comparendo / Infracción</th>
                          <th className="py-2 pr-3">Fecha imposición</th>
                          <th className="py-2 pr-3">Fecha notificación</th>
                          <th className="py-2 pr-3">Secretaría / Municipio</th>
                          <th className="py-2 pr-3">Fotomulta / Lugar</th>
                          <th className="py-2 pr-3">Estado / Modalidad</th>
                          <th className="py-2 pr-3 text-right">Valor</th>
                          <th className="py-2 text-right">Acciones</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[color:var(--di-divider)]">
                        {multas.map((m) => (
                          <tr key={m.numero}>
                            <td className="py-2.5 pr-3">
                              <div className="font-mono font-semibold">{m.numero}</div>
                              <div className="text-[11px] font-medium">{m.codigoInfraccion ?? "Sin código"}</div>
                              {m.descripcion && <div className="max-w-xs text-[11px] text-[color:var(--di-text-tertiary)]">{m.descripcion}</div>}
                            </td>
                            <td className="py-2.5 pr-3 tabular-nums">{fecha(m.fecha)}</td>
                            <td className="py-2.5 pr-3 tabular-nums">{m.fechaNotificacion ? fecha(m.fechaNotificacion) : "—"}</td>
                            <td className="py-2.5 pr-3">{m.organismoTransito ?? "—"}</td>
                            <td className="py-2.5 pr-3">
                              <div className="flex flex-col gap-1">
                                <StatusBadge tone={m.fotodeteccion ? "warning" : "neutral"} label={m.fotodeteccion ? "Fotomulta (Sí)" : "En vía (No)"} />
                                {m.direccionInfraccion && <span className="max-w-[14rem] text-[11px] text-[color:var(--di-text-tertiary)]">{m.direccionInfraccion}</span>}
                              </div>
                            </td>
                            <td className="py-2.5 pr-3">
                              <div className="flex flex-wrap gap-1">
                                <StatusBadge tone={m.coactivo ? "danger" : m.pendiente ? "warning" : "success"} label={m.situacion} />
                                <StatusBadge tone="neutral" label={m.modalidadCobro} />
                                {m.saldoCero && <StatusBadge tone="success" label="Saldo $0" />}
                              </div>
                            </td>
                            <td className="py-2.5 pr-3 text-right font-semibold tabular-nums">{pesos(m.valor)}</td>
                            <td className="py-2.5 text-right">
                              <Button size="sm" variant="secondary" cargando={cargandoVivo === m.numero} onClick={() => void consultarVivo(m.numero)}>
                                Ver en vivo
                              </Button>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </section>
            ),
          },
          {
            id: "impuestos",
            label: "Impuesto Vehicular",
            content: (
              <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                <div className="mb-3 flex items-center gap-2">
                  <h2 className="text-sm font-semibold">Detalle de Impuesto Vehicular consultado</h2>
                  <DescriptorAyuda clave="impuestosEstado" />
                </div>
                {!impuestoDet || !impuestoDet.disponible ? (
                  <EstadoVacio
                    titulo="Sin consulta tributaria registrada"
                    mensaje="Esta placa aún no reporta liquidación reciente desde Impuestos o Solo Flotas."
                    nivelTitulo={3}
                  />
                ) : (
                  <div className="flex flex-col gap-5">
                    <dl className="grid gap-4 sm:grid-cols-4">
                      <Dato k="Situación tributaria" v={<StatusBadge tone={impuestoDet.situacion === "COACTIVO" ? "danger" : impuestoDet.conDeuda ? "warning" : "success"} label={impuestoDet.situacion ?? "—"} />} />
                      <Dato k="Departamento / Jurisdicción" v={impuestoDet.departamentoNombre ?? impuestoDet.departamentoCodigo ?? "—"} />
                      <Dato k="Total a pagar" v={impuestoDet.totalAPagar != null ? pesos(impuestoDet.totalAPagar) : "$0"} />
                      <Dato k="Última consulta" v={impuestoDet.consultadoEn ? fecha(impuestoDet.consultadoEn.slice(0, 10)) : "—"} />
                    </dl>
                    {(impuestoDet.periodos?.length ?? 0) > 0 && (
                      <div className="overflow-x-auto border-t border-[color:var(--di-divider)] pt-4">
                        <h3 className="mb-2 text-xs font-semibold text-[color:var(--di-text-secondary)]">Períodos y vigencias tributarias ({impuestoDet.periodos!.length})</h3>
                        <table className="w-full text-left text-xs">
                          <thead>
                            <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                              <th className="py-2 pr-3">Vigencia</th>
                              <th className="py-2 pr-3">Estado</th>
                              <th className="py-2 pr-3">Proceso fiscal</th>
                              <th className="py-2 text-right">Valor</th>
                            </tr>
                          </thead>
                          <tbody className="divide-y divide-[color:var(--di-divider)]">
                            {impuestoDet.periodos!.map((per) => (
                              <tr key={per.vigencia}>
                                <td className="py-2 pr-3 font-semibold tabular-nums">{per.vigencia}</td>
                                <td className="py-2 pr-3">
                                  <StatusBadge
                                    tone={per.estado === "PAGADA" || per.estado === "SIN_OBLIGACION" ? "success" : per.conProcesoFiscal ? "danger" : "warning"}
                                    label={per.estado}
                                  />
                                </td>
                                <td className="py-2 pr-3">{per.conProcesoFiscal ? <StatusBadge tone="danger" label="Coactivo / Proceso" /> : "No"}</td>
                                <td className="py-2 text-right font-semibold tabular-nums">{per.valor != null ? pesos(per.valor) : "—"}</td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
                  </div>
                )}
              </section>
            ),
          },
          {
            id: "inspeccion",
            label: "Inspección, Fotos y Manual",
            content: <FichaExtensionesTab placa={ficha.placa} puedeGestionar={puedeGestionar} />,
          },
          {
            id: "historial",
            label: "Historial de Consultas",
            count: historial.length,
            content: (
              <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                {historial.length === 0 ? (
                  <EstadoVacio
                    titulo="Sin eventos de consulta registrados"
                    mensaje="Usa «Revalidar RUNT» para ejecutar una consulta fresca y registrar los cambios Antes → Ahora."
                    nivelTitulo={3}
                  />
                ) : (
                  <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
                    {historial.map((ev) => {
                      const cambios = parsearCambios(ev.detalle);
                      return (
                        <li key={ev.id} className="flex flex-col gap-2 py-3">
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <span className="font-semibold text-[color:var(--di-text-primary)]">{ETIQUETA_ACCION[ev.accion] ?? ev.accion}</span>
                            <span className="tabular-nums text-[color:var(--di-text-tertiary)]">{fecha(ev.fecha.slice(0, 10))}</span>
                          </div>
                          {cambios.length > 0 && (
                            <div className="flex flex-wrap gap-2">
                              {cambios.map((c) => (
                                <span key={c.campo} className="rounded-[9px] border border-[color:var(--di-divider)] bg-[var(--di-surface)] px-2.5 py-1">
                                  <strong>{c.campo}:</strong> <span className="line-through opacity-60">{c.antes ?? "Sin dato"}</span> → <strong>{c.ahora ?? "Sin dato"}</strong>
                                </span>
                              ))}
                            </div>
                          )}
                        </li>
                      );
                    })}
                  </ul>
                )}
              </section>
            ),
          },
          {
            id: "hoja",
            label: "Siniestros y Mantenimientos",
            count: ficha.siniestros.length + ficha.mantenimientos.length,
            content: (
              <div className="grid w-full gap-5 lg:grid-cols-2">
                <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="flex items-center justify-between">
                    <h2 className="text-sm font-semibold">Siniestros ({ficha.siniestros.length})</h2>
                    {puedeGestionar && <Button size="sm" onClick={() => setModal("siniestro")}>+ Registrar siniestro</Button>}
                  </div>
                  {ficha.siniestros.length === 0 ? (
                    <EstadoVacio titulo="Sin siniestros" mensaje="No hay siniestros registrados para este vehículo." nivelTitulo={3} />
                  ) : (
                    <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
                      {ficha.siniestros.map((s) => (
                        <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 py-2.5">
                          <div>
                            <strong>{fecha(s.ocurrido)}</strong> · {TIPO_SINIESTRO_TEXTO[s.tipo]} · Directo {pesos(s.directo)} · {RECLAMO_TEXTO[s.reclamo]}
                          </div>
                          {puedeGestionar && (
                            <div className="flex gap-1">
                              <Button size="sm" variant="secondary" onClick={() => setEditSiniestro(s)}>Corregir</Button>
                              <Button size="sm" variant="ghost" onClick={() => void borrar("siniestro", s.id)}>Quitar</Button>
                            </div>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>

                <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                  <div className="flex items-center justify-between">
                    <h2 className="text-sm font-semibold">Mantenimientos ({ficha.mantenimientos.length})</h2>
                    {puedeGestionar && <Button size="sm" onClick={() => setModal("mantenimiento")}>+ Registrar mantenimiento</Button>}
                  </div>
                  {ficha.mantenimientos.length === 0 ? (
                    <EstadoVacio titulo="Sin mantenimientos" mensaje="No hay mantenimientos registrados para este vehículo." nivelTitulo={3} />
                  ) : (
                    <ul className="divide-y divide-[color:var(--di-divider)] text-xs">
                      {ficha.mantenimientos.map((m) => (
                        <li key={m.id} className="flex flex-wrap items-center justify-between gap-2 py-2.5">
                          <div>
                            <strong>{fecha(m.fecha)}</strong> · {m.tipo === "preventivo" ? "Preventivo" : "Correctivo"} · {m.descripcion ?? "Sin descripción"} · {pesos(m.costo)}
                            {m.kilometraje != null ? ` · ${numero(m.kilometraje)} km` : ""}
                          </div>
                          {puedeGestionar && (
                            <div className="flex gap-1">
                              <Button size="sm" variant="secondary" onClick={() => setEditMant(m)}>Corregir</Button>
                              <Button size="sm" variant="ghost" onClick={() => void borrar("mantenimiento", m.id)}>Quitar</Button>
                            </div>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </section>
              </div>
            ),
          },
        ]}
      />

      {diff && (
        <Modal
          open
          onClose={() => setDiff(null)}
          title={`Comparación RUNT · ${diff.placa}`}
          description={diff.huboCambios ? "Se detectaron diferencias respecto a la última información guardada." : "La consulta en RUNT coincide con los datos actuales."}
          size="md"
          footer={<div className="flex justify-end"><Button onClick={() => setDiff(null)}>Entendido</Button></div>}
        >
          {diff.cambios.length === 0 ? (
            <p className="text-sm text-[color:var(--di-text-secondary)]">Todos los campos verificados permanecen iguales.</p>
          ) : (
            <table className="w-full text-left text-xs">
              <thead>
                <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                  <th className="py-2 pr-2">Campo</th>
                  <th className="py-2 pr-2">Antes</th>
                  <th className="py-2">Ahora</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-[color:var(--di-divider)]">
                {diff.cambios.map((c) => (
                  <tr key={c.campo}>
                    <td className="py-2 pr-2 font-semibold">{c.campo}</td>
                    <td className="py-2 pr-2 text-[color:var(--di-text-tertiary)] line-through">{c.antes ?? "Sin dato"}</td>
                    <td className="py-2 font-semibold">{c.ahora ?? "Sin dato"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </Modal>
      )}

      {vivo && (
        <Modal
          open
          onClose={() => setVivo(null)}
          title="Detalle en vivo del comparendo (Ley 1581)"
          description="Consulta al vuelo directamente contra Comparendos; estos datos no se almacenan en la base de Flotas."
          size="md"
          footer={<div className="flex justify-end"><Button onClick={() => setVivo(null)}>Cerrar</Button></div>}
        >
          {!vivo.encontrado || !vivo.comparendo ? (
            <p className="text-sm">No se encontró información adicional en vivo para este comparendo.</p>
          ) : (
            <dl className="grid gap-3 text-xs sm:grid-cols-2">
              <Dato k="Comparendo" v={<span className="font-mono">{vivo.comparendo.numero}</span>} />
              <Dato k="Secretaría" v={vivo.comparendo.organismoTransito} />
              <Dato k="Persona asociada" v={vivo.persona?.nombre ?? "No reportada"} />
              <Dato k="Documento" v={vivo.persona?.numeroDocumento ? `${vivo.persona.tipoDocumento ?? ""} ${vivo.persona.numeroDocumento}`.trim() : "—"} />
              <div className="sm:col-span-2"><Dato k="Dirección de infracción" v={vivo.direccionInfraccion ?? vivo.comparendo.direccionInfraccion} /></div>
            </dl>
          )}
        </Modal>
      )}

      {modal === "estado" && <ConciliarModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "datos" && <DatosActivoModal ficha={ficha} onClose={cerrar} onHecho={recargar} />}
      {modal === "siniestro" && <SiniestroModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {editSiniestro && <SiniestroModal inicial={editSiniestro} onClose={cerrar} onHecho={recargar} />}
      {modal === "mantenimiento" && <MantenimientoModal placa={ficha.placa} onClose={cerrar} onHecho={recargar} />}
      {editMant && <MantenimientoModal inicial={editMant} onClose={cerrar} onHecho={recargar} />}
    </div>
  );
}
