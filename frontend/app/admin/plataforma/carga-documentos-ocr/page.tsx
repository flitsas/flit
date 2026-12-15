"use client";

import { CargaDocumentosOcrPage } from "@/components/admin/plataforma/carga-documentos-ocr/CargaDocumentosOcrPage";
import { CargaDocumentosOcrPanel } from "@/components/admin/plataforma/carga-documentos-ocr/CargaDocumentosOcrPanel";

/**
 * Plataforma → Carga masiva (OCR) (Épica #14676, HU #15010).
 * Requiere `carga_documentos_ocr.manage` (sembrado solo para el Super Admin FLIT).
 */
export default function AdminCargaDocumentosOcrPage() {
  return (
    <CargaDocumentosOcrPage>
      <CargaDocumentosOcrPanel />
    </CargaDocumentosOcrPage>
  );
}
