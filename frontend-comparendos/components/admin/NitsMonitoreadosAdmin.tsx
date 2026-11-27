"use client";

import { useState } from "react";
import { Icono } from "@flit/ui/Icono";
import {
  ActionsMenu,
  DataTable,
  InlineAlert,
  Modal,
  StatusBadge,
  activeTone,
  usePaginacion,
  type ActionsMenuItem,
} from "@flit/ui";
import { useToast } from "@/components/Toast";
import { BOTON_PRIMARIO_CLS, controlCls, ETIQUETA_CLS, INPUT_CLS } from "@/components/ui/estilos";
import { apiFetch } from "@/lib/api";
import { mensajeErrorNit, TIPOS_DOCUMENTO_NIT } from "@/lib/nitsAdmin";
import type { Nit } from "@/lib/tipos";
import { useCarga } from "@/lib/useCarga";

/** Formulario de alta (sin `editando`) o edición (razón social y estado; el número no se edita). */
function FormularioNit({
  base,
  editando,
  onCerrar,
  onGuardado,
}: {
  base: string;
  editando: Nit | null;
  onCerrar: () => void;
  onGuardado: () => void;
}) {
  const toast = useToast();
  const [tipo, setTipo] = useState("NIT");
  const [numero, setNumero] = useState("");
  const [titular, setTitular] = useState(editando?.nombreTitular ?? "");
  const [activo, setActivo] = useState(editando?.activo ?? true);
  const [error, setError] = useState<string | null>(null);
  const [ocupado, setOcupado] = useState(false);

  const guardar = async () => {
    setOcupado(true);
    setError(null);
    try {
      if (editando) {
        await apiFetch(`${base}/${editando.id}`, {
          method: "PATCH",
          body: { activo, nombreTitular: titular.trim() },
        });
        toast.show("NIT actualizado.", "success");
      } else {
        await apiFetch(base, {
          method: "POST",
          body: {
            tipoDocumento: tipo,
            numero: numero.trim(),
            nombreTitular: titular.trim() || null,
          },
        });
        toast.show("NIT agregado.", "success");
      }
      onGuardado();
    } catch (e) {
      setError(mensajeErrorNit(e, "No se pudo guardar."));
    } finally {
      setOcupado(false);
    }
  };

  return (
    <Modal
      icono="documento"
      open
      onClose={onCerrar}
      busy={ocupado}
      title={editando ? "Editar NIT" : "Agregar NIT"}
      description={
        editando
          ? `${editando.tipoDocumento} ${editando.numero}. El número no se edita: si es incorrecto, elimínalo y créalo de nuevo.`
          : "El dígito de verificación es opcional; el sistema lo calcula."
      }
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={controlCls(false)} onClick={onCerrar} disabled={ocupado}>
            Cancelar
          </button>
          <button
            type="button"
            className={BOTON_PRIMARIO_CLS}
            disabled={ocupado || (!editando && !numero.trim())}
            onClick={guardar}
          >
            {ocupado ? "Guardando…" : "Guardar"}
          </button>
        </div>
      }
    >
      <div className="flex flex-col gap-3">
        {!editando && (
          <>
            <label className={ETIQUETA_CLS}>
              Tipo de documento
              <select className={INPUT_CLS} value={tipo} onChange={(e) => setTipo(e.target.value)}>
                {TIPOS_DOCUMENTO_NIT.map((t) => (
                  <option key={t}>{t}</option>
                ))}
              </select>
            </label>
            <label className={ETIQUETA_CLS}>
              Número de documento
              <input
                className={INPUT_CLS}
                value={numero}
                onChange={(e) => setNumero(e.target.value)}
                placeholder={tipo === "NIT" ? "900.123.456-7" : ""}
              />
            </label>
          </>
        )}
        <label className={ETIQUETA_CLS}>
          Razón social (opcional)
          <input
            className={INPUT_CLS}
            value={titular}
            onChange={(e) => setTitular(e.target.value)}
          />
        </label>
        {editando && (
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={activo} onChange={(e) => setActivo(e.target.checked)} />
            Activo (se consulta en cada ciclo)
          </label>
        )}
        {error && (
          <InlineAlert tone="error" compact>
            {error}
          </InlineAlert>
        )}
      </div>
    </Modal>
  );
}

/** NITs monitoreados de una empresa, para el SuperAdmin (HU #14768): alta, edición y baja. */
export function NitsMonitoreadosAdmin({ empresaId }: { empresaId: string }) {
  const toast = useToast();
  const base = `/admin/empresas/${empresaId}/monitoreo/nits`;
  const lista = useCarga(`nits-admin:${empresaId}`, (signal) => apiFetch<Nit[]>(base, { signal }));
  const pg = usePaginacion("comparendos-admin-nits");
  const filas = lista.datos ?? [];
  const [formulario, setFormulario] = useState<{ nit: Nit | null } | null>(null);
  const [eliminar, setEliminar] = useState<Nit | null>(null);
  const [ocupado, setOcupado] = useState(false);
  const [errorEliminar, setErrorEliminar] = useState<string | null>(null);

  const confirmarEliminar = async () => {
    if (!eliminar) return;
    setOcupado(true);
    setErrorEliminar(null);
    try {
      await apiFetch(`${base}/${eliminar.id}`, { method: "DELETE" });
      toast.show("NIT eliminado.", "success");
      setEliminar(null);
      lista.recargar();
    } catch (e) {
      setErrorEliminar(mensajeErrorNit(e, "No se pudo eliminar."));
    } finally {
      setOcupado(false);
    }
  };

  const acciones = (n: Nit): ActionsMenuItem[] => [
    {
      key: "editar",
      label: "Editar",
      ariaLabel: `Editar ${n.numero}`,
      onSelect: () => setFormulario({ nit: n }),
    },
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

  return (
    <section className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-xs text-muted-foreground">
          NITs y documentos que se consultan para esta empresa; con ellos se arman las tarjetas de
          su dashboard.
        </p>
        <button
          type="button"
          className={BOTON_PRIMARIO_CLS}
          onClick={() => setFormulario({ nit: null })}
        >
          <Icono nombre="mas" className="h-3.5 w-3.5" />
          Agregar NIT
        </button>
      </div>
      <DataTable
        tarjeta={false}
        ariaLabel="NITs monitoreados de la empresa"
        rows={pg.paginar(filas)}
        getRowKey={(n) => n.id}
        status={lista.estado}
        errorMessage={lista.error ?? undefined}
        onRetry={lista.recargar}
        emptyMessage="Esta empresa no tiene NITs monitoreados."
        columns={[
          { key: "titular", header: "Razón social", render: (n) => n.nombreTitular ?? "—" },
          { key: "tipo", header: "Tipo", render: (n) => n.tipoDocumento },
          {
            key: "numero",
            header: "Número",
            render: (n) => <span className="font-semibold">{n.numero}</span>,
          },
          {
            key: "estado",
            header: "Estado",
            render: (n) => (
              <StatusBadge label={n.activo ? "Activo" : "Inactivo"} tone={activeTone(n.activo)} />
            ),
          },
          {
            key: "acciones",
            header: <span className="sr-only">Acciones</span>,
            align: "right",
            render: (n) => (
              <ActionsMenu ariaLabel={`Acciones de ${n.numero}`} items={acciones(n)} />
            ),
          },
        ]}
        pagination={{
          page: pg.page,
          pageSize: pg.pageSize,
          totalCount: filas.length,
          onPageChange: pg.setPage,
          onPageSizeChange: pg.setPageSize,
        }}
      />
      {formulario && (
        <FormularioNit
          base={base}
          editando={formulario.nit}
          onCerrar={() => setFormulario(null)}
          onGuardado={() => {
            setFormulario(null);
            lista.recargar();
          }}
        />
      )}
      {eliminar && (
        <Modal
          icono="alerta"
          open
          onClose={() => setEliminar(null)}
          busy={ocupado}
          title="Eliminar NIT"
          size="sm"
          footer={
            <div className="flex justify-end gap-2">
              <button
                type="button"
                className={controlCls(false)}
                onClick={() => setEliminar(null)}
                disabled={ocupado}
              >
                Cancelar
              </button>
              <button
                type="button"
                className={BOTON_PRIMARIO_CLS}
                onClick={confirmarEliminar}
                disabled={ocupado}
              >
                {ocupado ? "Eliminando…" : "Eliminar"}
              </button>
            </div>
          }
        >
          <div className="flex flex-col gap-3">
            <p className="text-sm">{`${eliminar.numero} dejará de monitorearse en esta empresa.`}</p>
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
