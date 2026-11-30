"use client";

// HU #14768 (Feature #14766, Épica #12553) AC2-AC4 — NITs monitoreados de la compañía, en la pestaña «Comparendos» de la
// ficha. Tabla con el modelo de Trámites (razón social, tipo, número, estado, botón «Acciones», «Filas por página»), alta
// y edición en modal normal y eliminación con confirmación. Con ellos se arman las tarjetas del dashboard de Comparendos.
import { useCallback, useEffect, useMemo, useState } from "react";
import { iconoComo } from "@flit/ui/iconoComo";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { useToast } from "@/components/admin/Toast";
import { ActionsMenu, type ActionsMenuItem } from "@/components/atom/ActionsMenu";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { Modal } from "@/components/atom/Modal";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { TablaFiltrosBar } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { PnButton } from "@/components/admin/plataforma/persona-natural/pn-componentes";
import {
  comparendosErrorMessage,
  createComparendosNit,
  deleteComparendosNit,
  etiquetaTipoDocumento,
  NOMBRE_TIPO_DOCUMENTO,
  TIPOS_ALFANUMERICOS,
  listComparendosNits,
  TIPOS_DOCUMENTO_NIT,
  updateComparendosNit,
} from "@/lib/api/admin-comparendos";
import type { ComparendosNit, ComparendosNitsFiltro } from "@/lib/api/types";
import { condicionesAParams, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { HINT_CLS, INPUT_CLS, LABEL_CLS } from "./estilos";

const COLUMNAS_FILTRO: ColumnaFiltro[] = [
  {
    id: "activo",
    label: "Estado",
    tipo: "seleccion",
    opciones: [
      { value: "true", label: "Activo" },
      { value: "false", label: "Inactivo" },
    ],
  },
];

/** Limpia el número según el tipo: NIT admite puntos y guion; personas, solo dígitos (PA, CD y CV también letras). */
function limpiarNumero(valor: string, tipo: string): string {
  if (tipo === "NIT") return valor.replace(/[^\d.\-\s]/g, "");
  if (TIPOS_ALFANUMERICOS.includes(tipo)) return valor.replace(/[^A-Za-z0-9]/g, "");
  return valor.replace(/\D/g, "");
}

/** Alta (sin `editando`) o edición (razón social y estado; el número no se edita). */
function FormularioNit({
  tenantId,
  editando,
  onClose,
  onSaved,
}: {
  tenantId: string;
  editando: ComparendosNit | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const toast = useToast();
  const [tipo, setTipo] = useState("NIT");
  const [numero, setNumero] = useState("");
  const [titular, setTitular] = useState(editando?.nombreTitular ?? "");
  const [activo, setActivo] = useState(editando?.activo ?? true);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // Editar sin cambios no se guarda (como en el resto de la plataforma).
  const esNit = tipo === "NIT";
  const sinCambios = Boolean(editando) && titular.trim() === (editando?.nombreTitular ?? "") && activo === editando?.activo;

  // Al cambiar de tipo se conserva el número si sigue siendo válido y se descarta lo que ya no aplica (el DV).
  function cambiarTipo(nuevo: string) {
    setTipo(nuevo);
    setNumero((n) => {
      if (nuevo === "NIT") return n;
      return limpiarNumero(n, nuevo) === n.trim() ? n.trim() : "";
    });
  }

  async function guardar(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      if (editando) {
        await updateComparendosNit(tenantId, editando.id, { activo, nombreTitular: titular.trim() });
        toast.show("Documento actualizado.", "success");
      } else {
        await createComparendosNit(tenantId, {
          tipoDocumento: tipo,
          numero: numero.trim(),
          nombreTitular: titular.trim() || null,
        });
        toast.show("Documento agregado.", "success");
      }
      onSaved();
    } catch (err) {
      setError(comparendosErrorMessage(err, "No se pudo guardar el documento."));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open
      onClose={onClose}
      busy={busy}
      icono="documento"
      size="md"
      title={editando ? "Editar documento" : "Agregar documento"}
      description={
        editando
          ? `${editando.tipoDocumento} ${editando.numero}. El número no se edita: si es incorrecto, elimínalo y créalo de nuevo.`
          : esNit
            ? "El dígito de verificación es opcional; el sistema lo calcula."
            : "Si dejas el nombre vacío, se toma el que traiga la consulta."
      }
      footer={
        <div className="flex justify-end gap-2">
          <PnButton variant="secondary" onClick={onClose} disabled={busy}>
            Cancelar
          </PnButton>
          <PnButton
            type="submit"
            form="comparendos-nit-form"
            variant="primary"
            loading={busy}
            disabled={editando ? sinCambios : !numero.trim()}
          >
            Guardar
          </PnButton>
        </div>
      }
    >
      <form id="comparendos-nit-form" onSubmit={guardar} className="flex flex-col gap-4" noValidate>
        {!editando && (
          <>
            <label className={LABEL_CLS}>
              Tipo de documento
              <select className={INPUT_CLS} value={tipo} onChange={(e) => cambiarTipo(e.target.value)}>
                {TIPOS_DOCUMENTO_NIT.map((t) => (
                  <option key={t} value={t}>
                    {etiquetaTipoDocumento(t)}
                  </option>
                ))}
              </select>
            </label>
            <label className={LABEL_CLS}>
              Número de documento
              <input
                className={INPUT_CLS}
                value={numero}
                onChange={(e) => setNumero(limpiarNumero(e.target.value, tipo))}
                placeholder={esNit ? "900.123.456-8" : TIPOS_ALFANUMERICOS.includes(tipo) ? "Número o código" : "Solo números"}
                inputMode={TIPOS_ALFANUMERICOS.includes(tipo) && !esNit ? "text" : "numeric"}
                maxLength={esNit ? undefined : 15}
                autoComplete="off"
              />
            </label>
          </>
        )}
        <label className={LABEL_CLS}>
          {editando && editando.tipoDocumento !== "NIT" ? "Nombre completo" : editando || esNit ? "Razón social" : "Nombre completo"}
          <input className={INPUT_CLS} value={titular} onChange={(e) => setTitular(e.target.value)} autoComplete="off" />
          <span className={HINT_CLS}>Opcional.</span>
        </label>
        {editando && (
          <label className="flex items-center gap-2 text-sm font-semibold text-flit-primary">
            <input type="checkbox" checked={activo} onChange={(e) => setActivo(e.target.checked)} />
            Activo (se consulta en cada ciclo)
          </label>
        )}
        {error && (
          <InlineAlert tone="error" compact>
            {error}
          </InlineAlert>
        )}
      </form>
    </Modal>
  );
}

export function ComparendosNitsSection({ tenantId }: { tenantId: string }) {
  const toast = useToast();
  const [items, setItems] = useState<ComparendosNit[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [errorMessage, setErrorMessage] = useState("No se pudieron cargar los documentos.");
  const [formulario, setFormulario] = useState<{ nit: ComparendosNit | null } | null>(null);
  const [eliminar, setEliminar] = useState<ComparendosNit | null>(null);
  const [busy, setBusy] = useState(false);
  const [errorEliminar, setErrorEliminar] = useState<string | null>(null);
  const pg = usePaginacion("companies.ComparendosNitsSection");
  const { setPage } = pg;
  const filtros = useTablaFiltros({ columnas: COLUMNAS_FILTRO, onCambio: () => setPage(1) });
  const { condicionesTotales, busqueda } = filtros;
  const filtroClave = useMemo(() => {
    const p = condicionesAParams(condicionesTotales, COLUMNAS_FILTRO, busqueda, { busquedaParam: "buscar" });
    // Los dos estados marcados equivalen a «todos»: no se filtra.
    const activo = p.activo === "true" ? true : p.activo === "false" ? false : undefined;
    return JSON.stringify({ buscar: p.buscar, activo });
  }, [condicionesTotales, busqueda]);
  // El texto se espera un instante para no pedir en cada tecla.
  const [claveAplicada, setClaveAplicada] = useState(filtroClave);
  useEffect(() => {
    const t = setTimeout(() => setClaveAplicada(filtroClave), 300);
    return () => clearTimeout(t);
  }, [filtroClave]);
  const filtro = useMemo(() => JSON.parse(claveAplicada) as ComparendosNitsFiltro, [claveAplicada]);
  const hayConsulta = Boolean(filtro.buscar) || filtro.activo !== undefined;

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        const list = await listComparendosNits(tenantId, filtro, signal);
        if (signal?.aborted) return;
        setItems(list);
        setStatus(list.length === 0 ? "empty" : "ready");
      } catch (e) {
        if (signal?.aborted) return;
        setErrorMessage(comparendosErrorMessage(e, "No se pudieron cargar los documentos."));
        setStatus("error");
      }
    },
    [tenantId, filtro],
  );

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga async: los setState ocurren tras el await
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function confirmarEliminar() {
    if (!eliminar) return;
    setBusy(true);
    setErrorEliminar(null);
    try {
      await deleteComparendosNit(tenantId, eliminar.id);
      toast.show("Documento eliminado.", "success");
      setEliminar(null);
      void load();
    } catch (e) {
      setErrorEliminar(comparendosErrorMessage(e, "No se pudo eliminar el documento."));
    } finally {
      setBusy(false);
    }
  }

  const acciones = (n: ComparendosNit): ActionsMenuItem[] => [
    { key: "editar", label: "Editar", ariaLabel: `Editar ${n.numero}`, onSelect: () => setFormulario({ nit: n }) },
    {
      key: "eliminar",
      label: "Eliminar",
      ariaLabel: `Eliminar ${n.numero}`,
      tone: "danger",
      onSelect: () => {
        setErrorEliminar(null);
        setEliminar(n);
      },
    },
  ];

  const columns: DataTableColumn<ComparendosNit>[] = [
    { key: "titular", header: "Nombre o razón social", render: (n) => (
        <span className="block max-w-[20rem] truncate" title={n.nombreTitular ?? undefined}>
          {n.nombreTitular ?? "—"}
        </span>
      ),
    },
    { key: "tipo", header: "Tipo", render: (n) => (
        <span title={NOMBRE_TIPO_DOCUMENTO[n.tipoDocumento]}>{n.tipoDocumento}</span>
      ),
    },
    { key: "numero", header: "Número", render: (n) => <span className="font-semibold">{n.numero}</span> },
    {
      key: "estado",
      header: "Estado",
      render: (n) => <StatusBadge label={n.activo ? "Activo" : "Inactivo"} tone={n.activo ? "success" : "neutral"} />,
    },
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (n) => <ActionsMenu ariaLabel={`Acciones de ${n.numero}`} items={acciones(n)} />,
    },
  ];

  return (
    <section className="flex flex-col gap-3" aria-labelledby="comparendos-nits-titulo">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex max-w-3xl flex-col gap-1">
          <h3 id="comparendos-nits-titulo" className="text-base font-semibold text-flit-primary">
            Documentos monitoreados
          </h3>
          <p className="text-xs text-muted-foreground">
            Los documentos (NIT, cédula u otros) que se consultan para la compañía; con ellos se arman las tarjetas de su dashboard.
          </p>
        </div>
        <CreateButton label="Agregar documento" icon={iconoComo("mas")} onClick={() => setFormulario({ nit: null })} />
      </div>

      <TablaFiltrosBar
        filtros={filtros}
        buscador={{ placeholder: "Razón social o número", ariaLabel: "Buscar documento por razón social o número" }}
      />
      {status === "loading" ? (
        <CarLoaderModal label="Cargando documentos…" />
      ) : (
        <UiStateBoundary
          status={status}
          emptyMessage={
            hayConsulta
              ? "Ningún documento coincide con los filtros."
              : "Esta compañía no tiene documentos monitoreados. Agrega el primero con «Agregar documento»."
          }
          errorMessage={errorMessage}
          onRetry={() => void load()}
        >
          <DataTable<ComparendosNit>
            ariaLabel="Documentos monitoreados de la compañía"
            columns={columns}
            rows={pg.paginar(items)}
            getRowKey={(n) => n.id}
            pagination={{
              page: pg.page,
              pageSize: pg.pageSize,
              totalCount: items.length,
              onPageChange: pg.setPage,
              onPageSizeChange: pg.setPageSize,
            }}
          />
        </UiStateBoundary>
      )}

      {formulario && (
        <FormularioNit
          tenantId={tenantId}
          editando={formulario.nit}
          onClose={() => setFormulario(null)}
          onSaved={() => {
            setFormulario(null);
            void load();
          }}
        />
      )}

      {eliminar && (
        <Modal
          open
          onClose={() => setEliminar(null)}
          busy={busy}
          icono="alerta"
          size="sm"
          title="Eliminar documento"
          footer={
            <div className="flex justify-end gap-2">
              <PnButton variant="secondary" onClick={() => setEliminar(null)} disabled={busy}>
                Cancelar
              </PnButton>
              <PnButton variant="danger" onClick={() => void confirmarEliminar()} loading={busy}>
                Eliminar
              </PnButton>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <p className="text-sm">
              {`${eliminar.numero} dejará de monitorearse y desaparecerá de las tarjetas del dashboard. Su historial se conserva.`}
            </p>
            {errorEliminar && (
              <InlineAlert tone="error" compact>
                {errorEliminar}
              </InlineAlert>
            )}
          </div>
        </Modal>
      )}
    </section>
  );
}
