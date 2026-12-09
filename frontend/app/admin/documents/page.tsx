"use client";

import { useCallback, useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { iconoComo } from "@flit/ui/iconoComo";
import { Icono } from "@flit/ui/Icono";
import { CreateButton } from "@/components/atom/CreateButton";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { ToastProvider, useToast } from "@/components/admin/Toast";
import { CarLoaderModal } from "@/components/atom/CarLoader";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { DocumentTypeListTable } from "@/components/admin/documents/DocumentTypeListTable";
import { CreateDocumentTypeDialog } from "@/components/admin/documents/CreateDocumentTypeDialog";
import {
  DocumentTypeFiltersBar,
  EMPTY_DOCUMENT_TYPE_FILTERS,
  type DocumentTypeCatalogFilters,
} from "@/components/admin/documents/DocumentTypeFiltersBar";
import { ConfirmDeleteDocumentTypeDialog } from "@/components/admin/documents/ConfirmDeleteDocumentTypeDialog";
import {
  DocumentInUseDialog,
  type DocumentInUseProcedureType,
} from "@/components/admin/documents/DocumentInUseDialog";
import {
  createDocumentType,
  deactivateDocumentType,
  fetchDocumentTypes,
  purgeDocumentType,
  reactivateDocumentType,
  updateDocumentType,
} from "@/lib/api/admin-document-types";
import { ApiError } from "@/lib/api/types";
import type { DocumentType, DocumentTypePagedResult } from "@/lib/api/types-documents";
import {
  ADMIN_BACK_LINK_CLS,
  ADMIN_BRAND_OUTLINE_BTN_CLS,
  ADMIN_CONTENT_SURFACE_CLS,
} from "@/components/admin/admin-ui-styles";


// Consola documental — catálogo de tipos de documento (HU #10198, AC1/AC7) con alta,
// edición y baja lógica. Paginación server-side; 4 estados UI vía UiStateBoundary.
export default function AdminDocumentsPage() {
  return (
    <ToastProvider>
      <DocumentsCatalog />
    </ToastProvider>
  );
}

function DocumentsCatalog() {
  const router = useRouter();
  const { show } = useToast();
  // Bug #13055 — tabla homologada con el modelo de trámites: filas por página elegibles.
  const { page, pageSize, setPage, setPageSize } = usePaginacion("admin.documents");
  const [draftFilters, setDraftFilters] = useState<DocumentTypeCatalogFilters>(EMPTY_DOCUMENT_TYPE_FILTERS);
  const [appliedFilters, setAppliedFilters] = useState<DocumentTypeCatalogFilters>(EMPTY_DOCUMENT_TYPE_FILTERS);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [result, setResult] = useState<DocumentTypePagedResult | null>(null);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [editing, setEditing] = useState<DocumentType | null>(null);
  const [deleting, setDeleting] = useState<DocumentType | null>(null);
  // Documento que no se pudo desactivar por estar en uso (abre el modal emergente 409).
  const [inUse, setInUse] = useState<{
    documentName: string;
    procedureTypes: DocumentInUseProcedureType[];
  } | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setStatus("loading");
      try {
        // includeInactive: el catálogo lista activos e inactivos; los desactivados
        // siguen visibles (badge «Inactivo», acción Desactivar deshabilitada) en lugar
        // de desaparecer. La asociación a trámites sigue ofreciendo solo activos.
        const data = await fetchDocumentTypes(
          {
            page,
            pageSize,
            includeInactive: true,
            q: appliedFilters.q || undefined,
            origen: appliedFilters.origen || undefined,
            estado: appliedFilters.estado || undefined,
          },
          signal,
        );
        if (signal?.aborted) {
          return;
        }
        setResult(data);
        setStatus(data.data.length === 0 ? "empty" : "ready");
      } catch {
        if (!signal?.aborted) {
          setStatus("error");
        }
      }
    },
    [page, pageSize, appliedFilters],
  );

  useEffect(() => {
    const controller = new AbortController();
    // Carga inicial al montar: el skeleton (setStatus loading) es intencional.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const openCreate = () => {
    setEditing(null);
    setDialogOpen(true);
  };

  const openEdit = (documentType: DocumentType) => {
    setEditing(documentType);
    setDialogOpen(true);
  };

  const handleSaved = (documentType: DocumentType, mode: "create" | "edit") => {
    setDialogOpen(false);
    setEditing(null);
    show(
      mode === "create"
        ? `Documento «${documentType.nombre}» creado.`
        : `Documento «${documentType.nombre}» actualizado.`,
      "success",
    );
    if (mode === "create") {
      setPage(1);
    }
    void load();
  };

  const handleDeactivate = async (documentType: DocumentType) => {
    try {
      await deactivateDocumentType(documentType.id);
      show(`Documento «${documentType.nombre}» desactivado.`, "success");
      void load();
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) {
        // 409 accionable: el backend indica en qué trámites se usa. Se muestra en un modal
        // persistente (no un toast efímero) para que el usuario no lo pase por alto.
        const body = error.body as { procedureTypes?: DocumentInUseProcedureType[] } | null;
        const procedureTypes = (body?.procedureTypes ?? []).filter(
          (p): p is DocumentInUseProcedureType => Boolean(p?.codigo && p?.nombre),
        );
        setInUse({ documentName: documentType.nombre, procedureTypes });
      } else {
        show("No se pudo desactivar el documento.", "error");
      }
    }
  };

  const applyFilters = (next?: DocumentTypeCatalogFilters) => {
    const value = next ?? draftFilters;
    setDraftFilters(value);
    setAppliedFilters(value);
    setPage(1);
  };

  const clearFilters = () => {
    setDraftFilters(EMPTY_DOCUMENT_TYPE_FILTERS);
    setAppliedFilters(EMPTY_DOCUMENT_TYPE_FILTERS);
    setPage(1);
  };

  const handlePurge = async () => {
    if (!deleting) {
      return;
    }
    await purgeDocumentType(deleting.id);
    show(`Documento «${deleting.nombre}» eliminado.`, "success");
    setDeleting(null);
    void load();
  };

  const handleReactivate = async (documentType: DocumentType) => {
    try {
      await reactivateDocumentType(documentType.id);
      show(`Documento «${documentType.nombre}» reactivado.`, "success");
      void load();
    } catch {
      show("No se pudo reactivar el documento.", "error");
    }
  };

  return (
    <div className="flex min-h-screen flex-col gap-4 px-4 pt-6 pb-10 lg:px-6">
      <button type="button" onClick={() => router.push("/")} className={ADMIN_BACK_LINK_CLS}>
        <Icono nombre="izquierda" className="h-3.5 w-3.5" /> Volver al inicio
      </button>

      <ModuleTitle
        title="Gestión documental"
        subtitle="Administra el catálogo de documentos y la configuración documental por trámite."
        action={
          <div className="flex max-w-full flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={() => router.push("/admin/documents/procedures")}
              className={ADMIN_BRAND_OUTLINE_BTN_CLS}
            >
              <Icono nombre="tipos-tramite" className="h-4 w-4" /> Configurar por trámite
            </button>
            <CreateButton label="Crear documento" icon={iconoComo("documento")} onClick={openCreate} />
          </div>
        }
      />

      <div className={ADMIN_CONTENT_SURFACE_CLS}>
        <DocumentTypeFiltersBar
          value={draftFilters}
          onChange={setDraftFilters}
          onApply={applyFilters}
          onClear={clearFilters}
        />
        {status === "loading" ? (
          <CarLoaderModal label="Cargando catálogo de documentos…" />
        ) : (
        <UiStateBoundary
          status={status}
          onRetry={() => void load()}
          emptyMessage={
            appliedFilters.q || appliedFilters.origen || appliedFilters.estado
              ? "Ningún documento coincide con los filtros."
              : "No hay tipos de documento en el catálogo."
          }
          emptyCta={
            <CreateButton label="Crear documento" icon={iconoComo("documento")} onClick={openCreate} />
          }
          errorMessage="No se pudo cargar el catálogo de documentos."
        >
          {result && (
            <DocumentTypeListTable
              items={result.data}
              totalCount={result.totalCount}
              page={result.page}
              pageSize={result.pageSize}
              onPageChange={setPage}
              onPageSizeChange={setPageSize}
              onEdit={openEdit}
              onDeactivate={handleDeactivate}
              onReactivate={handleReactivate}
              onDelete={setDeleting}
            />
          )}
        </UiStateBoundary>
        )}
      </div>

      <CreateDocumentTypeDialog
        open={dialogOpen}
        editing={editing}
        onClose={() => {
          setDialogOpen(false);
          setEditing(null);
        }}
        onSubmit={(body) =>
          editing ? updateDocumentType(editing.id, body) : createDocumentType(body)
        }
        onSaved={handleSaved}
      />

      {deleting && (
        <ConfirmDeleteDocumentTypeDialog
          documentType={deleting}
          onClose={() => setDeleting(null)}
          onConfirm={handlePurge}
        />
      )}

      {inUse && (
        <DocumentInUseDialog
          documentName={inUse.documentName}
          procedureTypes={inUse.procedureTypes}
          onClose={() => setInUse(null)}
        />
      )}
    </div>
  );
}
