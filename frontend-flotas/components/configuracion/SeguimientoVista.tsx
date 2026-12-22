"use client";

import { useCallback, useEffect, useState } from "react";
import { Button } from "@flit/ui/Button";
import { CabeceraModulo } from "@flit/ui/CabeceraModulo";
import { EstadoVacio } from "@flit/ui/EstadoVacio";
import { Modal } from "@flit/ui/Modal";
import { Pestanas } from "@flit/ui/Pestanas";
import { StatusBadge } from "@flit/ui/StatusBadge";
import { TarjetaMetrica, METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { BarraConfiguracion } from "@/components/configuracion/BarraConfiguracion";
import { useToast } from "@/components/Toast";
import { CAMPO, Campo, fecha, pesos } from "@/components/activos/utiles";
import { ApiError } from "@/lib/api";
import { cargarSeguimientoResumen, registrarOportunidadComercial, type ResumenSeguimiento } from "@/lib/flota/oleada3";

/** /configuracion/seguimiento : consola transversal de consultas, costos, usuarios, proveedores y seguimiento comercial (§1.4, §2.11, §4). */
export function SeguimientoVista() {
  const toast = useToast();
  const [dias, setDias] = useState(30);
  const [ver, setVer] = useState(0);
  const [tab, setTab] = useState<"integraciones" | "usuarios" | "proveedores" | "comercial">("integraciones");
  const [datos, setDatos] = useState<ResumenSeguimiento | null>(null);
  const [error, setError] = useState(false);
  const [modalOp, setModalOp] = useState(false);
  const [prodOp, setProdOp] = useState("Suite Comparendos");
  const [etapaOp, setEtapaOp] = useState("Identificada");
  const [notaOp, setNotaOp] = useState("");
  const [guardandoOp, setGuardandoOp] = useState(false);

  const recargar = useCallback(() => setVer((v) => v + 1), []);

  useEffect(() => {
    const control = new AbortController();
    cargarSeguimientoResumen(dias, control.signal)
      .then((d) => { setDatos(d); setError(false); })
      .catch(() => { if (!control.signal.aborted) setError(true); });
    return () => control.abort();
  }, [dias, ver]);

  const guardarOportunidad = async () => {
    setGuardandoOp(true);
    try {
      await registrarOportunidadComercial({ productoObjetivo: prodOp, etapa: etapaOp, nota: notaOp });
      toast.show("Oportunidad comercial registrada.");
      setNotaOp("");
      setModalOp(false);
      recargar();
    } catch (e) {
      toast.show(e instanceof ApiError ? e.message : "No se pudo registrar la oportunidad.", "error");
    } finally {
      setGuardandoOp(false);
    }
  };

  return (
    <div className="flex w-full flex-col gap-5 pb-8">
      <CabeceraModulo
        titulo="Configuración · Seguimiento, Usuarios, Proveedores y Comercial"
        descripcion="Control transversal de consultas por integración (RUNT, SIMIT, Impuestos, ATM/Google), caché, costos, actividad de usuarios y trazabilidad comercial."
        acciones={
          <div className="flex gap-1.5">
            {[7, 30, 90].map((d) => (
              <button
                key={d}
                type="button"
                onClick={() => setDias(d)}
                className={`rounded-[9px] border px-3 py-1.5 text-xs font-medium transition ${
                  dias === d
                    ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] text-[color:var(--di-action)]"
                    : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                Últimos {d} días
              </button>
            ))}
          </div>
        }
      />
      <BarraConfiguracion />

      {error ? (
        <p role="alert" className="text-sm">No se pudo cargar el seguimiento de consultas.</p>
      ) : !datos ? (
        <p className="text-sm text-[color:var(--di-text-secondary)]">Cargando métricas…</p>
      ) : (
        <>
          <div className={METRICAS_GRID_CLS}>
            <TarjetaMetrica etiqueta="Ventana analizada" cifra={`${datos.ventanaDias} días`} />
            <TarjetaMetrica etiqueta="Consultas trazadas" cifra={datos.totalConsultasExternas} pie="Locales + core-consultas" />
            <TarjetaMetrica etiqueta="Costo estimado total" cifra={pesos(datos.costoTotalEstimadoCop)} pie="Estimación referencial COP" />
            <TarjetaMetrica etiqueta="Usuarios activos" cifra={datos.actividadUsuarios?.length ?? 0} pie="Con actividad auditada" />
          </div>

          <Pestanas
            ariaLabel="Dimensiones de seguimiento"
            active={tab}
            onChange={setTab}
            tabs={[
              {
                id: "integraciones",
                label: "Integraciones y Costos",
                content: (
                  <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                    <table className="w-full text-left text-xs">
                      <thead>
                        <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                          <th className="py-2 pr-2">Integración / Fuente</th>
                          <th className="py-2 pr-2 text-right">Consultas</th>
                          <th className="py-2 pr-2 text-right">Desde caché</th>
                          <th className="py-2 pr-2 text-right">Latencia prom.</th>
                          <th className="py-2 text-right">Costo estimado</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[color:var(--di-divider)]">
                        {datos.porIntegracion.map((item) => (
                          <tr key={item.integracion}>
                            <td className="py-2.5 pr-2 font-medium">{item.integracion}</td>
                            <td className="py-2.5 pr-2 text-right tabular-nums">{item.consultas.toLocaleString("es-CO")}</td>
                            <td className="py-2.5 pr-2 text-right tabular-nums">{(item.desdeCache ?? 0).toLocaleString("es-CO")}</td>
                            <td className="py-2.5 pr-2 text-right tabular-nums">{item.latenciaMs ? `${item.latenciaMs} ms` : "—"}</td>
                            <td className="py-2.5 text-right font-semibold tabular-nums">{pesos(item.costoEstimadoCop)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </section>
                ),
              },
              {
                id: "usuarios",
                label: "Actividad por Usuario",
                count: datos.actividadUsuarios?.length ?? 0,
                content: (
                  <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                    {!datos.actividadUsuarios || datos.actividadUsuarios.length === 0 ? (
                      <EstadoVacio titulo="Sin actividad de usuarios en esta ventana" mensaje="Las consultas y revalidaciones ejecutadas por los usuarios aparecerán aquí." nivelTitulo={3} />
                    ) : (
                      <table className="w-full text-left text-xs">
                        <thead>
                          <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                            <th className="py-2 pr-2">Usuario (ID)</th>
                            <th className="py-2 pr-2 text-right">Acciones totales</th>
                            <th className="py-2 pr-2 text-right">Revalidaciones RUNT</th>
                            <th className="py-2 pr-2 text-right">Consultas en vivo</th>
                            <th className="py-2 text-right">Última actividad</th>
                          </tr>
                        </thead>
                        <tbody className="divide-y divide-[color:var(--di-divider)]">
                          {datos.actividadUsuarios.map((u) => (
                            <tr key={u.usuarioId}>
                              <td className="py-2.5 pr-2 font-mono">{u.usuarioId}</td>
                              <td className="py-2.5 pr-2 text-right tabular-nums">{u.acciones}</td>
                              <td className="py-2.5 pr-2 text-right tabular-nums">{u.revalidaciones}</td>
                              <td className="py-2.5 pr-2 text-right tabular-nums">{u.consultasVivo}</td>
                              <td className="py-2.5 text-right tabular-nums">{fecha(u.ultimaActividad.slice(0, 10))}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    )}
                  </section>
                ),
              },
              {
                id: "proveedores",
                label: "Proveedores",
                count: datos.proveedores?.length ?? 0,
                content: (
                  <section className="rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5">
                    <table className="w-full text-left text-xs">
                      <thead>
                        <tr className="border-b border-[color:var(--di-divider)] text-[color:var(--di-text-tertiary)]">
                          <th className="py-2 pr-2">Proveedor</th>
                          <th className="py-2 pr-2">Tipo de fuente</th>
                          <th className="py-2 pr-2">Estado</th>
                          <th className="py-2 text-right">Consultas en ventana</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-[color:var(--di-divider)]">
                        {(datos.proveedores ?? []).map((p) => (
                          <tr key={p.proveedor}>
                            <td className="py-2.5 pr-2 font-medium">{p.proveedor}</td>
                            <td className="py-2.5 pr-2 text-[color:var(--di-text-secondary)]">{p.tipo}</td>
                            <td className="py-2.5 pr-2"><StatusBadge tone={p.estado === "Conectado" ? "success" : "neutral"} label={p.estado} /></td>
                            <td className="py-2.5 text-right tabular-nums">{p.consultas.toLocaleString("es-CO")}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </section>
                ),
              },
              {
                id: "comercial",
                label: "Seguimiento Comercial",
                count: datos.comercial?.oportunidades.length ?? 0,
                content: (
                  <div className="grid gap-5 lg:grid-cols-2">
                    <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5 text-xs">
                      <h3 className="text-sm font-semibold">Suscripción y Oportunidades Detectadas</h3>
                      <div className="flex flex-wrap gap-1.5">
                        {(datos.comercial?.productosActivos ?? ["flotas"]).map((pr) => (
                          <StatusBadge key={pr} tone="success" label={`Producto activo: ${pr.toUpperCase()}`} />
                        ))}
                      </div>
                      <p className="text-[color:var(--di-text-secondary)]">
                        Vehículos en flota: <strong>{datos.comercial?.vehiculosEnFlota ?? 0}</strong> · NITs parametrizados: <strong>{datos.comercial?.nitsConfigurados ?? 0}</strong>
                      </p>
                      {(datos.comercial?.sugerenciasUpsell.length ?? 0) > 0 && (
                        <ul className="list-disc space-y-1 pl-4 text-[color:var(--di-text-secondary)]">
                          {datos.comercial!.sugerenciasUpsell.map((s) => <li key={s}>{s}</li>)}
                        </ul>
                      )}
                    </section>

                    <section className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-5 text-xs">
                      <div className="flex items-center justify-between gap-2">
                        <h3 className="text-sm font-semibold">Trazabilidad de Ventas y Oportunidades</h3>
                        <Button size="sm" variant="secondary" onClick={() => setModalOp(true)}>+ Registrar oportunidad</Button>
                      </div>
                      {!datos.comercial?.oportunidades.length ? (
                        <EstadoVacio titulo="Sin oportunidades registradas" mensaje="Registra gestiones comerciales de expansión (Multi-NIT, Comparendos, Impuestos o cupos de consulta)." nivelTitulo={4} />
                      ) : (
                        <ul className="divide-y divide-[color:var(--di-divider)]">
                          {datos.comercial.oportunidades.map((op) => (
                            <li key={op.id} className="flex flex-col gap-1 py-2.5">
                              <div className="flex items-center justify-between gap-2">
                                <span className="font-semibold">{op.productoObjetivo}</span>
                                <StatusBadge tone={op.etapa === "Ganada" ? "success" : "warning"} label={op.etapa} />
                              </div>
                              {op.nota && <p className="text-[color:var(--di-text-secondary)]">{op.nota}</p>}
                              <span className="text-[11px] text-[color:var(--di-text-tertiary)]">{fecha(op.fecha.slice(0, 10))}</span>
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
        </>
      )}

      {modalOp && (
        <Modal
          open
          onClose={() => setModalOp(false)}
          title="Registrar oportunidad comercial"
          size="md"
          busy={guardandoOp}
          footer={
            <div className="flex justify-end gap-2">
              <Button variant="ghost" onClick={() => setModalOp(false)} disabled={guardandoOp}>Cancelar</Button>
              <Button cargando={guardandoOp} onClick={() => void guardarOportunidad()}>Guardar</Button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <Campo etiqueta="Producto / Expansión objetivo">
              <select className={CAMPO} value={prodOp} onChange={(e) => setProdOp(e.target.value)}>
                <option value="Suite Comparendos">Suite Comparendos</option>
                <option value="Suite Impuestos">Suite Impuestos</option>
                <option value="Plan Corporativo Multi-NIT">Plan Corporativo Multi-NIT</option>
                <option value="Ampliación Cupo Consultas (IRUC)">Ampliación Cupo Consultas (IRUC)</option>
                <option value="Suite Trámites">Suite Trámites</option>
              </select>
            </Campo>
            <Campo etiqueta="Etapa comercial">
              <select className={CAMPO} value={etapaOp} onChange={(e) => setEtapaOp(e.target.value)}>
                <option value="Identificada">Identificada</option>
                <option value="En propuesta">En propuesta</option>
                <option value="Negociación">Negociación</option>
                <option value="Ganada">Ganada</option>
              </select>
            </Campo>
            <Campo etiqueta="Detalle / Compromiso"><textarea className={CAMPO} rows={3} value={notaOp} onChange={(e) => setNotaOp(e.target.value)} /></Campo>
          </div>
        </Modal>
      )}
    </div>
  );
}
