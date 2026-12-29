"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { RowActions, type RowAction } from "@/components/atom/RowActions";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import {
  listRuntVehicleClassMaps,
  listVehicleTariffClasses,
  mensajeErrorClasesTarifario,
  upsertRuntVehicleClassMaps,
  type RuntVehicleClassMap,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { ConfirmarEstadoModal } from "./ConfirmarEstadoModal";
import { MapeoFormModal } from "./MapeoFormModal";
import { esAborto, etiquetaCanonico, etiquetaEstado } from "./clases-tarifario-ui";

export function MapeosRuntTab() {
  const { show } = useToast();
  const [mapas, setMapas] = useState<RuntVehicleClassMap[]>([]);
  const [clases, setClases] = useState<VehicleTariffClass[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [catalogoError, setCatalogoError] = useState<string | null>(null);
  const [form, setForm] = useState<"create" | RuntVehicleClassMap | null>(null);
  const [baja, setBaja] = useState<{ mapa: RuntVehicleClassMap; modo: "desactivar" | "reactivar" } | null>(null);
  const [busyBaja, setBusyBaja] = useState(false);
  const [errorBaja, setErrorBaja] = useState<string | null>(null);
  const pg = usePaginacion("plataforma.clases-tarifario.runt");
  const { setPage } = pg;
  const volverAPrimeraPagina = useCallback(() => setPage(1), [setPage]);

  const nombrePorId = useMemo(() => new Map(clases.map((c) => [c.id, c.name])), [clases]);
  const celdaCanonico = useCallback(
    (m: RuntVehicleClassMap) => etiquetaCanonico(m.vehicleTariffClassCode, nombrePorId.get(m.vehicleTariffClassId)),
    [nombrePorId],
  );

  const columnasFiltro: ColumnaFiltro[] = useMemo(() => {
    const canonicos = [...new Set(mapas.map(celdaCanonico))].map((v) => ({ value: v, label: v }));
    return [
      { id: "runt", label: "Clase RUNT", tipo: "texto" },
      { id: "canonico", label: "Clase canónica", tipo: "seleccion", opciones: canonicos },
      {
        id: "estado",
        label: "Estado",
        tipo: "seleccion",
        opciones: [
          { value: "Activa", label: "Activa" },
          { value: "Inactiva", label: "Inactiva" },
        ],
      },
    ];
  }, [mapas, celdaCanonico]);

  const filtros = useTablaFiltros({ columnas: columnasFiltro, onCambio: volverAPrimeraPagina });

  const load = useCallback(async (signal?: AbortSignal) => {
    setStatus("loading");
    try {
      const list = await listRuntVehicleClassMaps(signal);
      if (signal?.aborted) return;
      setMapas(list);
      setStatus(list.length === 0 ? "empty" : "ready");
    } catch (err) {
      if (signal?.aborted || esAborto(err)) return;
      setStatus("error");
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    const controller = new AbortController();
    listVehicleTariffClasses(controller.signal)
      .then((list) => {
        if (!controller.signal.aborted) {
          setClases(list);
          setCatalogoError(null);
        }
      })
      .catch((err) => {
        if (!controller.signal.aborted && !esAborto(err)) {
          setCatalogoError("No se pudieron cargar las clases canónicas para el formulario.");
        }
      });
    return () => controller.abort();
  }, []);

  const visibles = useMemo(
    () =>
      filtrarFilas(mapas, filtros.condicionesTotales, "", {
        columnas: {
          runt: (m) => m.runtClassNormalized,
          canonico: (m) => celdaCanonico(m),
          estado: (m) => etiquetaEstado(m.isActive),
        },
      }),
    [mapas, filtros.condicionesTotales, celdaCanonico],
  );

  function abrirAlta() {
    if (catalogoError) {
      show(catalogoError, "error");
      return;
    }
    setForm("create");
  }

  async function confirmarBaja() {
    if (!baja) return;
    setBusyBaja(true);
    setErrorBaja(null);
    try {
      await upsertRuntVehicleClassMaps([
        {
          runtClass: baja.mapa.runtClassNormalized,
          vehicleTariffClassId: baja.mapa.vehicleTariffClassId,
          isActive: baja.modo === "reactivar",
        },
      ]);
      setBaja(null);
      show("Mapeo RUNT guardado.", "success");
      void load();
    } catch (err) {
      setErrorBaja(mensajeErrorClasesTarifario(err));
    } finally {
      setBusyBaja(false);
    }
  }

  function actionsFor(m: RuntVehicleClassMap): RowAction[] {
    const actions: RowAction[] = [
      {
        icon: iconoComo("lapiz"),
        label: `Editar mapeo RUNT ${m.runtClassNormalized}`,
        tone: "primary",
        onClick: () => setForm(m),
      },
    ];
    if (m.isActive) {
      actions.push({
        icon: iconoComo("papelera"),
        label: `Desactivar mapeo RUNT ${m.runtClassNormalized}`,
        tone: "danger",
        onClick: () => setBaja({ mapa: m, modo: "desactivar" }),
      });
    } else {
      actions.push({
        icon: iconoComo("check"),
        label: `Reactivar mapeo RUNT ${m.runtClassNormalized}`,
        tone: "primary",
        onClick: () => setBaja({ mapa: m, modo: "reactivar" }),
      });
    }
    return actions;
  }

  const columns: DataTableColumn<RuntVehicleClassMap>[] = [
    {
      key: "runt",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="runt">
          Clase RUNT
        </EncabezadoFiltrable>
      ),
      render: (m) => m.runtClassNormalized,
    },
    {
      key: "canonico",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="canonico">
          Clase canónica
        </EncabezadoFiltrable>
      ),
      render: (m) => celdaCanonico(m),
    },
    {
      key: "estado",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="estado">
          Estado
        </EncabezadoFiltrable>
      ),
      render: (m) => (
        <StatusBadge label={etiquetaEstado(m.isActive)} tone={m.isActive ? "success" : "neutral"} />
      ),
    },
    { key: "acciones", header: "Acciones", align: "right", render: (m) => <RowActions actions={actionsFor(m)} /> },
  ];

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-base font-semibold text-flit-primary">Mapeos RUNT</h2>
          <p className="mt-1 text-sm text-muted-foreground">
            Traduce la clase que entrega el RUNT a la clase canónica. Si falta el mapa, el rubro organismo de la
            cotización queda No disponible.
          </p>
        </div>
        <CreateButton label="Nuevo mapeo RUNT" onClick={abrirAlta} />
      </div>

      {catalogoError && status !== "loading" && <InlineAlert tone="error">{catalogoError}</InlineAlert>}

      {status === "loading" ? (
        <CarLoaderModal label="Cargando mapeos RUNT…" />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage="Aún no hay mapeos RUNT. Sin mapa, la cotización no puede resolver la clase."
          errorMessage="No se pudieron cargar los mapeos RUNT."
          onRetry={() => void load()}
        >
          <DataTable<RuntVehicleClassMap>
            ariaLabel="Mapeos de clase RUNT"
            columns={columns}
            rows={pg.paginar(visibles)}
            getRowKey={(m) => m.id}
            emptyContent={<TablaFiltrosVacio onLimpiar={filtros.limpiar} />}
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: visibles.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        </UiStateBoundary>
      )}

      {form && (
        <MapeoFormModal
          tipo="runt"
          clave={form === "create" ? undefined : form.runtClassNormalized}
          claseId={form === "create" ? undefined : form.vehicleTariffClassId}
          activaInicial={form === "create" ? true : form.isActive}
          clases={clases}
          catalogoError={catalogoError}
          onClose={() => setForm(null)}
          onSaved={() => {
            setForm(null);
            show("Mapeo RUNT guardado.", "success");
            void load();
          }}
        />
      )}

      {baja && (
        <ConfirmarEstadoModal
          modo={baja.modo}
          tipo="mapeo"
          busy={busyBaja}
          error={errorBaja}
          onClose={() => {
            setBaja(null);
            setErrorBaja(null);
          }}
          onConfirm={() => void confirmarBaja()}
        />
      )}
    </div>
  );
}
