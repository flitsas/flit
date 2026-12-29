"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { RowActions, type RowAction } from "@/components/atom/RowActions";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import {
  listVehicleTariffClasses,
  mensajeErrorClasesTarifario,
  patchVehicleTariffClass,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { ClaseFormModal } from "./ClaseFormModal";
import { ConfirmarEstadoModal } from "./ConfirmarEstadoModal";
import { esAborto, etiquetaEstado } from "./clases-tarifario-ui";

const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  { id: "codigo", label: "Código", tipo: "texto" },
  { id: "nombre", label: "Nombre", tipo: "texto" },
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

export function ClasesCanonicasTab() {
  const { show } = useToast();
  const [clases, setClases] = useState<VehicleTariffClass[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [form, setForm] = useState<"create" | VehicleTariffClass | null>(null);
  const [baja, setBaja] = useState<{ clase: VehicleTariffClass; modo: "desactivar" | "reactivar" } | null>(null);
  const [busyBaja, setBusyBaja] = useState(false);
  const [errorBaja, setErrorBaja] = useState<string | null>(null);
  const pg = usePaginacion("plataforma.clases-tarifario.clases");
  const { setPage } = pg;
  const volverAPrimeraPagina = useCallback(() => setPage(1), [setPage]);
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO, onCambio: volverAPrimeraPagina });

  const load = useCallback(async (signal?: AbortSignal) => {
    setStatus("loading");
    try {
      const list = await listVehicleTariffClasses(signal);
      if (signal?.aborted) return;
      setClases(list);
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

  const visibles = useMemo(
    () =>
      filtrarFilas(clases, filtros.condicionesTotales, "", {
        columnas: {
          codigo: (c) => c.code,
          nombre: (c) => c.name,
          estado: (c) => etiquetaEstado(c.isActive),
        },
      }),
    [clases, filtros.condicionesTotales],
  );

  async function confirmarBaja() {
    if (!baja) return;
    setBusyBaja(true);
    setErrorBaja(null);
    try {
      await patchVehicleTariffClass(baja.clase.id, { isActive: baja.modo === "reactivar" });
      setBaja(null);
      show("Clase guardada.", "success");
      void load();
    } catch (err) {
      setErrorBaja(mensajeErrorClasesTarifario(err));
    } finally {
      setBusyBaja(false);
    }
  }

  function actionsFor(c: VehicleTariffClass): RowAction[] {
    const actions: RowAction[] = [
      { icon: iconoComo("lapiz"), label: `Editar clase ${c.code}`, tone: "primary", onClick: () => setForm(c) },
    ];
    if (c.isActive) {
      actions.push({
        icon: iconoComo("papelera"),
        label: `Desactivar clase ${c.code}`,
        tone: "danger",
        onClick: () => setBaja({ clase: c, modo: "desactivar" }),
      });
    } else {
      actions.push({
        icon: iconoComo("check"),
        label: `Reactivar clase ${c.code}`,
        tone: "primary",
        onClick: () => setBaja({ clase: c, modo: "reactivar" }),
      });
    }
    return actions;
  }

  const columns: DataTableColumn<VehicleTariffClass>[] = [
    {
      key: "codigo",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="codigo">
          Código
        </EncabezadoFiltrable>
      ),
      render: (c) => c.code.toUpperCase(),
    },
    {
      key: "nombre",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="nombre">
          Nombre
        </EncabezadoFiltrable>
      ),
      render: (c) => c.name,
    },
    {
      key: "estado",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="estado">
          Estado
        </EncabezadoFiltrable>
      ),
      render: (c) => (
        <StatusBadge label={etiquetaEstado(c.isActive)} tone={c.isActive ? "success" : "neutral"} />
      ),
    },
    { key: "acciones", header: "Acciones", align: "right", render: (c) => <RowActions actions={actionsFor(c)} /> },
  ];

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-base font-semibold text-flit-primary">Clases canónicas</h2>
          <p className="mt-1 text-sm text-muted-foreground">
            Catálogo de plataforma para el tarifario de compañía. No es la clasificación del FUR ni las tarifas de
            Persona Natural.
          </p>
        </div>
        <CreateButton label="Nueva clase" onClick={() => setForm("create")} />
      </div>

      {status === "loading" ? (
        <CarLoaderModal label="Cargando clases canónicas…" />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage="Aún no hay clases canónicas. Crea la primera para armar el tarifario de compañía."
          errorMessage="No se pudieron cargar las clases canónicas."
          onRetry={() => void load()}
        >
          <DataTable<VehicleTariffClass>
            ariaLabel="Clases canónicas de tarifario"
            columns={columns}
            rows={pg.paginar(visibles)}
            getRowKey={(c) => c.id}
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
        <ClaseFormModal
          clase={form === "create" ? undefined : form}
          onClose={() => setForm(null)}
          onSaved={() => {
            setForm(null);
            show("Clase guardada.", "success");
            void load();
          }}
        />
      )}

      {baja && (
        <ConfirmarEstadoModal
          modo={baja.modo}
          tipo="clase"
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
