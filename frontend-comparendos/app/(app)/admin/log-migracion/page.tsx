"use client";

import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { Icono } from "@flit/ui/Icono";
import { DataTable, Modal, usePaginacion, VehicleLoader } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { useToast } from "@/components/Toast";
import { Chip } from "@/components/ui/Chip";
import { Interruptor } from "@/components/ui/Interruptor";
import { BOTON_PRIMARIO_CLS, ETIQUETA_CLS, FECHA_CLS, INPUT_CLS, controlCls } from "@/components/ui/estilos";
import { apiDownload, apiFetch } from "@/lib/api";
import { CANAL, canal, opciones, RESULTADO_CICLO, resultadoCiclo } from "@/lib/etiquetas";
import { formatoFechaHora, formatoPesos } from "@/lib/format/date";
import type { AusenciasDeLog, LogMigracion, Pagina } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

const ausentesTexto = (n: number) => `${n} ${n === 1 ? "ausente" : "ausentes"}`;

function Ausencias({ log, onRevisar }: { log: LogMigracion; onRevisar: () => void }) {
  if (log.ausenciasMasivasAceptadas)
    return (
      <Chip
        e={{ texto: log.revisionAusenciasAbierta ? `${log.ausentes} ${log.ausentes === 1 ? "aceptada" : "aceptadas"} · se aplica en la próxima consulta` : "Aceptadas", tono: "neutral" }}
      />
    );
  if (!log.revisionAusenciasAbierta) return "—";
  return (
    <div className="flex flex-col items-start gap-1">
      <Chip
        e={{ texto: `${ausentesTexto(log.ausentes)} · En revisión`, tono: "warning" }}
        title="Estos comparendos dejaron de llegar. No se inactivan, ni se toca el portal ni los derechos de petición, hasta que se acepten sus ausencias."
      />
      <button type="button" className="whitespace-nowrap text-xs font-semibold text-flit-brand-ink hover:underline" onClick={onRevisar}>
        Revisar {ausentesTexto(log.ausentes)}
      </button>
    </div>
  );
}

function RevisionAusencias({ log, ocupado, onCerrar, onAceptar }: { log: LogMigracion; ocupado: boolean; onCerrar: () => void; onAceptar: () => void }) {
  const detalle = useCarga(log.id, (signal) => apiFetch<AusenciasDeLog>(`/admin/log-migracion/${log.id}/ausencias`, { signal }));
  // Sin la lista en pantalla no se puede aceptar.
  const datos = detalle.estado === "ready" ? detalle.datos : null;
  const restantes = datos ? datos.total - datos.items.length : 0;
  return (
    <Modal
      icono="alerta"
      open
      onClose={onCerrar}
      busy={ocupado}
      title="¿Aceptar ausencias de esta consulta?"
      description="Se permitirá inactivar en la próxima consulta completa de esta empresa y clave. No se aplica ahora: los comparendos siguen activos hasta esa corrida."
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} disabled={ocupado} onClick={onCerrar}>
            Cancelar
          </button>
          <button type="button" className={BOTON_PRIMARIO_CLS} disabled={ocupado || !datos} onClick={onAceptar}>
            {ocupado ? "Aceptando…" : (datos?.total ?? log.ausentes) === 1 ? "Aceptar 1" : `Aceptar los ${datos?.total ?? log.ausentes}`}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3 text-sm">
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
          <dt className="font-semibold">Empresa</dt>
          <dd>{log.empresa ?? log.empresaId}</dd>
          <dt className="font-semibold">NIT o placa</dt>
          <dd>{log.clave ?? "—"}</dd>
          {log.municipio && (
            <>
              <dt className="font-semibold">Municipio</dt>
              <dd>{log.municipio}</dd>
            </>
          )}
        </dl>
        {detalle.estado === "loading" && <p role="status">Cargando los comparendos ausentes…</p>}
        {detalle.estado === "error" && (
          <div role="alert" className="flex flex-col items-start gap-1">
            <p>{detalle.error}</p>
            <button type="button" className="text-xs font-semibold text-flit-brand-ink hover:underline" onClick={detalle.recargar}>
              Reintentar
            </button>
          </div>
        )}
        {datos && (
          <>
            <div className="max-h-56 overflow-y-auto">
              <table className="w-full text-left text-xs" aria-label="Comparendos ausentes">
                <thead>
                  <tr>
                    <th scope="col" className="py-1 pr-2 font-semibold">Número</th>
                    <th scope="col" className="py-1 pr-2 font-semibold">Placa</th>
                    <th scope="col" className="py-1 text-right font-semibold">Valor</th>
                  </tr>
                </thead>
                <tbody>
                  {datos.items.map((c) => (
                    <tr key={c.numero} className="border-t border-current/10">
                      <td className="break-all py-1 pr-2 font-mono">{c.numero}</td>
                      <td className="py-1 pr-2">{c.placa ?? "—"}</td>
                      <td className="whitespace-nowrap py-1 text-right">{formatoPesos(c.valor)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {restantes > 0 && <p>y {restantes} más</p>}
          </>
        )}
      </div>
    </Modal>
  );
}

function Log() {
  const toast = useToast();
  const params = useSearchParams();
  const [porEmpresa, setPorEmpresa] = useState(false);
  const [empresa, setEmpresa] = useState<string | null>(null);
  const [clave, setClave] = useState("");
  const [canalFiltro, setCanal] = useState("");
  const [resultado, setResultado] = useState("");
  const [desde, setDesde] = useState("");
  const [hasta, setHasta] = useState("");
  const ciclo = params.get("ciclo");
  const [confirmar, setConfirmar] = useState<LogMigracion | null>(null);
  const [aceptando, setAceptando] = useState(false);
  const pg = usePaginacion(50);
  const query = { empresa: porEmpresa ? empresa : undefined, clave, canal: canalFiltro, resultado, desde, hasta, ciclo };
  const lista = useCarga(JSON.stringify({ query, p: pg.page, t: pg.pageSize }), (signal) =>
    apiFetch<Pagina<LogMigracion>>("/admin/log-migracion", { signal, query: { ...query, pagina: pg.page, tamano: pg.pageSize } }),
  );
  const cambiar = <T,>(set: (v: T) => void) => (v: T) => {
    set(v);
    pg.setPage(1);
  };

  const aceptar = async (id: string) => {
    setAceptando(true);
    try {
      await apiFetch(`/admin/log-migracion/${id}/aceptar-ausencias`, { method: "POST" });
      setConfirmar(null);
      toast.show("Ausencias aceptadas. Se aplicarán en la próxima consulta completa.", "success");
      lista.recargar();
    } catch (e) {
      toast.show(e instanceof Error ? e.message : "No se pudieron aceptar las ausencias.", "error");
    } finally {
      setAceptando(false);
    }
  };

  return (
    <section className="flex flex-col gap-4">
      <Encabezado
        titulo="Log de migración"
        descripcion={ciclo ? "Mostrando un solo ciclo (desde el enlace de la alerta)." : "Qué trajo cada corrida, por empresa y por NIT o placa."}
        acciones={
          <button
            type="button"
            className={controlCls(false)}
            onClick={() => apiDownload("/admin/log-migracion/excel", "log-migracion.xlsx", query).catch((e: unknown) => toast.show(e instanceof Error ? e.message : "No se pudo exportar.", "error"))}
          >
            <Icono nombre="nube-bajar" className="h-3.5 w-3.5" />
            Exportar a Excel
          </button>
        }
      />
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <label className={ETIQUETA_CLS}>
          NIT o placa
          <input className={INPUT_CLS} value={clave} onChange={(e) => cambiar(setClave)(e.target.value)} />
        </label>
        <label className={ETIQUETA_CLS}>
          Canal
          <select className={INPUT_CLS} value={canalFiltro} onChange={(e) => cambiar(setCanal)(e.target.value)}>
            <option value="">Todos</option>
            {opciones(CANAL).map((o) => (
              <option key={o.valor} value={o.valor}>
                {o.texto}
              </option>
            ))}
          </select>
        </label>
        <label className={ETIQUETA_CLS}>
          Resultado
          <select className={INPUT_CLS} value={resultado} onChange={(e) => cambiar(setResultado)(e.target.value)}>
            <option value="">Todos</option>
            {opciones(RESULTADO_CICLO).filter((o) => o.valor !== "EnCurso").map((o) => (
              <option key={o.valor} value={o.valor}>
                {o.texto}
              </option>
            ))}
          </select>
        </label>
        <fieldset className={ETIQUETA_CLS}>
          <legend className="mb-1">Fechas</legend>
          <div className="flex gap-2">
            <input type="date" className={FECHA_CLS} value={desde} onChange={(e) => cambiar(setDesde)(e.target.value)} aria-label="Desde" />
            <input type="date" className={FECHA_CLS} value={hasta} onChange={(e) => cambiar(setHasta)(e.target.value)} aria-label="Hasta" />
          </div>
        </fieldset>
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <Interruptor activo={porEmpresa} onCambio={(v) => cambiar(setPorEmpresa)(v)} etiqueta="Filtrar por empresa" />
        {porEmpresa && <SelectorEmpresa valor={empresa} onCambio={cambiar(setEmpresa)} />}
      </div>
      <DataTable
        ariaLabel="Log de migración"
        rows={lista.datos?.items ?? []}
        getRowKey={(l) => l.id}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        emptyMessage="No hay registros con estos filtros."
        minWidth={1240}
        columns={[
          { key: "fecha", header: "Fecha", render: (l) => <span className="whitespace-nowrap">{formatoFechaHora(l.inicioEn)}</span> },
          { key: "empresa", header: "Empresa", render: (l) => l.empresa ?? l.empresaId },
          { key: "canal", header: "Canal", render: (l) => <Chip e={canal(l.canal)} /> },
          { key: "clave", header: "Clave", render: (l) => `${l.clave ?? "—"}${l.municipio ? ` · ${l.municipio}` : ""}` },
          { key: "aus", header: "Ausencias", render: (l) => <Ausencias log={l} onRevisar={() => setConfirmar(l)} /> },
          { key: "obt", header: "Obtenidos", align: "right", render: (l) => l.obtenidas },
          { key: "nue", header: "Nuevos", align: "right", render: (l) => l.nuevas },
          { key: "act", header: "Actualizados", align: "right", render: (l) => l.actualizadas },
          { key: "sin", header: "Sin cambios", align: "right", render: (l) => l.sinCambios },
          { key: "ina", header: "Inactivados", align: "right", render: (l) => l.inactivadas },
          { key: "rea", header: "Reactivados", align: "right", render: (l) => l.reactivadas },
          { key: "dp", header: "DP favorables", align: "right", render: (l) => l.dpFavorableAutomatico },
          { key: "res", header: "Resultado", render: (l) => <Chip e={resultadoCiclo(l.resultado)} title={l.mensajeError ?? undefined} /> },
        ]}
        pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: lista.datos?.total ?? 0, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
      />
      {confirmar && <RevisionAusencias log={confirmar} ocupado={aceptando} onCerrar={() => setConfirmar(null)} onAceptar={() => aceptar(confirmar.id)} />}
    </section>
  );
}

/** Log de migración (HU #13463, §7.18). Solo SuperAdmin (RN-042). */
export default function LogMigracionPage() {
  return (
    <Requiere superAdmin>
      <Suspense fallback={<VehicleLoader label="Cargando el registro…" />}>
        <Log />
      </Suspense>
    </Requiere>
  );
}
