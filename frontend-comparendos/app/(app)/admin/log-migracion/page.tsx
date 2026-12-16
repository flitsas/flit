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
import { formatoFechaHora } from "@/lib/format/date";
import type { LogMigracion, Pagina } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

function Ausencias({ log, onAceptar }: { log: LogMigracion; onAceptar: () => void }) {
  if (log.ausenciasMasivasAceptadas) return <Chip e={{ texto: "Aceptadas", tono: "neutral" }} />;
  if (!log.revisionAusenciasAbierta) return "—";
  return (
    <div className="flex flex-col items-start gap-1">
      <Chip
        e={{ texto: "En revisión", tono: "warning" }}
        title="La consulta trajo un vacío total de al menos 5 comparendos que estaban presentes; no se inactivó ni se tocó el portal ni los derechos de petición."
      />
      <button type="button" className="whitespace-nowrap text-xs font-semibold text-flit-brand-ink hover:underline" onClick={onAceptar}>
        Aceptar ausencias
      </button>
    </div>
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
          { key: "obt", header: "Obtenidos", align: "right", render: (l) => l.obtenidas },
          { key: "nue", header: "Nuevos", align: "right", render: (l) => l.nuevas },
          { key: "act", header: "Actualizados", align: "right", render: (l) => l.actualizadas },
          { key: "sin", header: "Sin cambios", align: "right", render: (l) => l.sinCambios },
          { key: "ina", header: "Inactivados", align: "right", render: (l) => l.inactivadas },
          { key: "rea", header: "Reactivados", align: "right", render: (l) => l.reactivadas },
          { key: "dp", header: "DP favorables", align: "right", render: (l) => l.dpFavorableAutomatico },
          { key: "res", header: "Resultado", render: (l) => <Chip e={resultadoCiclo(l.resultado)} title={l.mensajeError ?? undefined} /> },
          { key: "aus", header: "Ausencias", render: (l) => <Ausencias log={l} onAceptar={() => setConfirmar(l)} /> },
        ]}
        pagination={{ page: pg.page, pageSize: pg.pageSize, totalCount: lista.datos?.total ?? 0, onPageChange: pg.setPage, onPageSizeChange: pg.setPageSize }}
      />
      {confirmar && (
        <Modal
          icono="alerta"
          open
          onClose={() => setConfirmar(null)}
          busy={aceptando}
          title="¿Aceptar ausencias de esta consulta?"
          description="Se permitirá inactivar en la próxima consulta completa de esta empresa y clave. No se aplica ahora: los comparendos siguen activos hasta esa corrida."
          footer={
            <div className="flex justify-end gap-2">
              <button type="button" className={controlCls(false)} disabled={aceptando} onClick={() => setConfirmar(null)}>
                Cancelar
              </button>
              <button type="button" className={BOTON_PRIMARIO_CLS} disabled={aceptando} onClick={() => aceptar(confirmar.id)}>
                {aceptando ? "Aceptando…" : "Sí, aceptar"}
              </button>
            </div>
          }
        >
          <p className="text-sm">
            {confirmar.empresa ?? confirmar.empresaId} · {confirmar.clave ?? "—"}
          </p>
        </Modal>
      )}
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
