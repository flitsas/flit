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
import { SearchableSelect } from "@/components/atom/SearchableSelect";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { fetchTransitOffices } from "@/lib/api/admin-companies";
import type { TransitOffice } from "@/lib/api/types";
import {
  listTransitOfficeVehicleClassMaps,
  listVehicleTariffClasses,
  mensajeErrorClasesTarifario,
  upsertTransitOfficeVehicleClassMaps,
  type TransitOfficeVehicleClassMap,
  type VehicleTariffClass,
} from "@/lib/api/admin-plataforma-clases-tarifario";
import { filtrarFilas, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { ConfirmarEstadoModal } from "./ConfirmarEstadoModal";
import { MapeoFormModal } from "./MapeoFormModal";
import { esAborto, etiquetaCanonico, etiquetaEstado } from "./clases-tarifario-ui";

export function MapeosOrganismoTab() {
  const { show } = useToast();
  const [organismos, setOrganismos] = useState<TransitOffice[]>([]);
  const [orgStatus, setOrgStatus] = useState<UiStatus>("loading");
  const [organismoId, setOrganismoId] = useState("");
  const [mapas, setMapas] = useState<TransitOfficeVehicleClassMap[]>([]);
  const [clases, setClases] = useState<VehicleTariffClass[]>([]);
  const [status, setStatus] = useState<UiStatus>("empty");
  const [catalogoError, setCatalogoError] = useState<string | null>(null);
  const [form, setForm] = useState<"create" | TransitOfficeVehicleClassMap | null>(null);
  const [baja, setBaja] = useState<{ mapa: TransitOfficeVehicleClassMap; modo: "desactivar" | "reactivar" } | null>(
    null,
  );
  const [busyBaja, setBusyBaja] = useState(false);
  const [errorBaja, setErrorBaja] = useState<string | null>(null);
  const pg = usePaginacion("plataforma.clases-tarifario.ot");
  const { setPage } = pg;
  const volverAPrimeraPagina = useCallback(() => setPage(1), [setPage]);

  const organismo = organismos.find((o) => o.id === organismoId) ?? null;
  const nombrePorId = useMemo(() => new Map(clases.map((c) => [c.id, c.name])), [clases]);
  const celdaCanonico = useCallback(
    (m: TransitOfficeVehicleClassMap) =>
      etiquetaCanonico(m.vehicleTariffClassCode, nombrePorId.get(m.vehicleTariffClassId)),
    [nombrePorId],
  );

  const columnasFiltro: ColumnaFiltro[] = useMemo(() => {
    const canonicos = [...new Set(mapas.map(celdaCanonico))].map((v) => ({ value: v, label: v }));
    return [
      { id: "etiqueta", label: "Etiqueta del organismo", tipo: "texto" },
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

  const loadOrganismos = useCallback(async (signal?: AbortSignal) => {
    setOrgStatus("loading");
    try {
      const list = await fetchTransitOffices(undefined, signal);
      if (signal?.aborted) return;
      setOrganismos(list);
      setOrgStatus("ready");
    } catch (err) {
      if (signal?.aborted || esAborto(err)) return;
      setOrgStatus("error");
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial
    void loadOrganismos(controller.signal);
    return () => controller.abort();
  }, [loadOrganismos]);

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

  const loadMapas = useCallback(
    async (id: string, signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const list = await listTransitOfficeVehicleClassMaps(id, signal);
        if (signal?.aborted) return;
        setMapas(list);
        setStatus(list.length === 0 ? "empty" : "ready");
      } catch (err) {
        if (signal?.aborted || esAborto(err)) return;
        setStatus("error");
      }
    },
    [],
  );

  useEffect(() => {
    if (!organismoId) return;
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga al elegir organismo
    void loadMapas(organismoId, controller.signal);
    return () => controller.abort();
  }, [organismoId, loadMapas]);

  const visibles = useMemo(
    () =>
      filtrarFilas(mapas, filtros.condicionesTotales, "", {
        columnas: {
          etiqueta: (m) => m.otClassNormalized,
          canonico: (m) => celdaCanonico(m),
          estado: (m) => etiquetaEstado(m.isActive),
        },
      }),
    [mapas, filtros.condicionesTotales, celdaCanonico],
  );

  function cambiarOrganismo(id: string) {
    setOrganismoId(id);
    setMapas([]);
    setStatus(id ? "loading" : "empty");
    filtros.limpiar();
    setPage(1);
  }

  function abrirAlta() {
    if (!organismo) return;
    if (catalogoError) {
      show(catalogoError, "error");
      return;
    }
    setForm("create");
  }

  async function confirmarBaja() {
    if (!baja || !organismoId) return;
    setBusyBaja(true);
    setErrorBaja(null);
    try {
      await upsertTransitOfficeVehicleClassMaps(organismoId, [
        {
          otClass: baja.mapa.otClassNormalized,
          vehicleTariffClassId: baja.mapa.vehicleTariffClassId,
          isActive: baja.modo === "reactivar",
        },
      ]);
      setBaja(null);
      show("Mapeo del organismo guardado.", "success");
      void loadMapas(organismoId);
    } catch (err) {
      setErrorBaja(mensajeErrorClasesTarifario(err));
    } finally {
      setBusyBaja(false);
    }
  }

  function actionsFor(m: TransitOfficeVehicleClassMap): RowAction[] {
    const actions: RowAction[] = [
      {
        icon: iconoComo("lapiz"),
        label: `Editar mapeo ${m.otClassNormalized}`,
        tone: "primary",
        onClick: () => setForm(m),
      },
    ];
    if (m.isActive) {
      actions.push({
        icon: iconoComo("papelera"),
        label: `Desactivar mapeo ${m.otClassNormalized}`,
        tone: "danger",
        onClick: () => setBaja({ mapa: m, modo: "desactivar" }),
      });
    } else {
      actions.push({
        icon: iconoComo("check"),
        label: `Reactivar mapeo ${m.otClassNormalized}`,
        tone: "primary",
        onClick: () => setBaja({ mapa: m, modo: "reactivar" }),
      });
    }
    return actions;
  }

  const columns: DataTableColumn<TransitOfficeVehicleClassMap>[] = [
    {
      key: "etiqueta",
      header: (
        <EncabezadoFiltrable filtros={filtros} columnaId="etiqueta">
          Etiqueta del organismo
        </EncabezadoFiltrable>
      ),
      render: (m) => m.otClassNormalized,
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

  const nombreAlta = organismo ? `Nuevo mapeo del organismo ${organismo.name}` : "Nuevo mapeo";

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-base font-semibold text-flit-primary">Mapeos por organismo</h2>
          <p className="mt-1 text-sm text-muted-foreground">
            Úsalo cuando el organismo nombra la clase distinto. El tarifario sigue usando el canónico.
          </p>
        </div>
        <CreateButton
          label="Nuevo mapeo"
          ariaLabel={nombreAlta}
          disabled={!organismo}
          onClick={abrirAlta}
        />
      </div>

      {orgStatus === "loading" ? (
        <CarLoaderModal label="Cargando organismos…" />
      ) : orgStatus === "error" ? (
        <UiStateBoundary
          status="error"
          errorMessage="No se pudieron cargar los organismos."
          onRetry={() => void loadOrganismos()}
        />
      ) : (
        <>
          <div className="max-w-md">
            <SearchableSelect
              label="Organismo"
              options={organismos.map((o) => ({ value: o.id, label: o.name, hint: o.code }))}
              value={organismoId}
              onChange={cambiarOrganismo}
              placeholder="Elige un organismo"
            />
          </div>

          {!organismoId ? (
            <p className="text-sm text-muted-foreground">Elige un organismo para ver y mantener sus mapeos de clase.</p>
          ) : status === "loading" ? (
            <CarLoaderModal label="Cargando mapeos del organismo…" />
          ) : (
            <UiStateBoundary
              status={status}
              emptyMessage={`${organismo?.name ?? "Este organismo"} aún no tiene mapeos de clase. Créalos solo si ese organismo nombra distinto.`}
              errorMessage={`No se pudieron cargar los mapeos de ${organismo?.name ?? "el organismo"}.`}
              onRetry={() => organismoId && void loadMapas(organismoId)}
            >
              <DataTable<TransitOfficeVehicleClassMap>
                ariaLabel="Mapeos de clase del organismo"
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
        </>
      )}

      {catalogoError && organismoId && status !== "loading" && <InlineAlert tone="error">{catalogoError}</InlineAlert>}

      {form && organismoId && (
        <MapeoFormModal
          tipo="ot"
          clave={form === "create" ? undefined : form.otClassNormalized}
          claseId={form === "create" ? undefined : form.vehicleTariffClassId}
          activaInicial={form === "create" ? true : form.isActive}
          clases={clases}
          organismoId={organismoId}
          catalogoError={catalogoError}
          onClose={() => setForm(null)}
          onSaved={() => {
            setForm(null);
            show("Mapeo del organismo guardado.", "success");
            void loadMapas(organismoId);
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
