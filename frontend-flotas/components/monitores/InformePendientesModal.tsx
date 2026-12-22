"use client";

import { useState } from "react";
import { Button } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { useToast } from "@/components/Toast";

const FRENTES = [
  { clave: "soat", etiqueta: "Seguros (SOAT)" },
  { clave: "rtm", etiqueta: "Revisión Técnico-Mecánica (RTM)" },
  { clave: "impuestos", etiqueta: "Impuesto Vehicular" },
  { clave: "multas", etiqueta: "Multas / Comparendos" },
];

/** Constructor de informes completos o parciales de pendientes (Oleada 1 — POST /api/v1/flotas/flota/informes/pendientes). */
export function InformePendientesModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const toast = useToast();
  const [frentes, setFrentes] = useState<string[]>(["soat", "rtm", "impuestos", "multas"]);
  const [grupo, setGrupo] = useState<"" | "propios" | "administrados">("");
  const [estado, setEstado] = useState<"" | "vencidos" | "por_vencer" | "coactivo">("");
  const [placasTxt, setPlacasTxt] = useState("");
  const [formato, setFormato] = useState<"xlsx" | "pdf">("xlsx");
  const [generando, setGenerando] = useState(false);

  const alternarFrente = (clave: string) => {
    setFrentes((prev) => {
      if (prev.includes(clave)) return prev.length === 1 ? prev : prev.filter((x) => x !== clave);
      return [...prev, clave];
    });
  };

  const generar = async () => {
    setGenerando(true);
    try {
      const placas = placasTxt
        .split(/[\s,;]+/)
        .map((p) => p.trim().toUpperCase())
        .filter((p) => p.length > 0);
      const res = await fetch("/api/v1/flotas/flota/informes/pendientes", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          placas: placas.length > 0 ? placas : undefined,
          frentes,
          grupo: grupo || undefined,
          estado: estado || undefined,
          formato,
        }),
      });
      if (!res.ok) throw new Error("No se pudo generar el informe.");
      const blob = await res.blob();
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url;
      a.download = `informe-pendientes.${formato}`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      toast.show(`Informe de pendientes generado (${formato.toUpperCase()}).`);
      onClose();
    } catch {
      toast.show("No se pudo generar el informe de pendientes.", "error");
    } finally {
      setGenerando(false);
    }
  };

  return (
    <Modal
      open={open}
      onClose={() => { if (!generando) onClose(); }}
      title="Generar informe de pendientes"
      description="Descarga un informe consolidado completo o parcial eligiendo los frentes, placas específicas y el formato."
      size="md"
      busy={generando}
      footer={
        <div className="flex justify-end gap-2">
          <Button variant="ghost" onClick={onClose} disabled={generando}>Cancelar</Button>
          <Button onClick={() => void generar()} cargando={generando}>
            Descargar {formato.toUpperCase()}
          </Button>
        </div>
      }
    >
      <div className="flex flex-col gap-4 text-sm">
        <div>
          <p className="mb-2 text-xs font-semibold text-[color:var(--di-text-primary)]">Frentes a incluir</p>
          <div className="flex flex-wrap gap-2">
            {FRENTES.map((f) => {
              const activo = frentes.includes(f.clave);
              return (
                <button
                  key={f.clave}
                  type="button"
                  onClick={() => alternarFrente(f.clave)}
                  className={`rounded-full border px-3 py-1.5 text-xs font-medium transition ${
                    activo
                      ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                      : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                  }`}
                >
                  {f.etiqueta}
                </button>
              );
            })}
          </div>
        </div>

        <div>
          <p className="mb-2 text-xs font-semibold text-[color:var(--di-text-primary)]">Alcance de flota (Propios vs. Administrados)</p>
          <div className="flex flex-wrap gap-2">
            {(
              [
                { valor: "", etiqueta: "Toda la flota" },
                { valor: "propios", etiqueta: "Solo Activos propios" },
                { valor: "administrados", etiqueta: "Solo administrados" },
              ] as const
            ).map((opt) => (
              <button
                key={opt.valor || "todos"}
                type="button"
                onClick={() => setGrupo(opt.valor)}
                className={`rounded-full border px-3 py-1.5 text-xs font-medium transition ${
                  grupo === opt.valor
                    ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                    : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                {opt.etiqueta}
              </button>
            ))}
          </div>
        </div>

        <div>
          <p className="mb-2 text-xs font-semibold text-[color:var(--di-text-primary)]">Estado de cumplimiento a filtrar</p>
          <div className="flex flex-wrap gap-2">
            {(
              [
                { valor: "", etiqueta: "Todos los pendientes" },
                { valor: "vencidos", etiqueta: "Solo vencidos / en mora" },
                { valor: "por_vencer", etiqueta: "Próximos a vencer (≤ 30d)" },
                { valor: "coactivo", etiqueta: "Solo cobro coactivo" },
              ] as const
            ).map((opt) => (
              <button
                key={opt.valor || "todos-est"}
                type="button"
                onClick={() => setEstado(opt.valor)}
                className={`rounded-full border px-3 py-1.5 text-xs font-medium transition ${
                  estado === opt.valor
                    ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                    : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                {opt.etiqueta}
              </button>
            ))}
          </div>
        </div>

        <div>
          <label className="mb-1 block text-xs font-semibold text-[color:var(--di-text-primary)]" htmlFor="informe-placas">
            Placas específicas (opcional)
          </label>
          <textarea
            id="informe-placas"
            rows={3}
            value={placasTxt}
            onChange={(e) => setPlacasTxt(e.target.value)}
            placeholder="Déjalo vacío para evaluar toda la flota, o pega placas separadas por coma o salto de línea (ej. ABC123, DEF456)"
            className="w-full rounded-lg border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] p-2.5 text-xs"
          />
        </div>

        <div>
          <p className="mb-2 text-xs font-semibold text-[color:var(--di-text-primary)]">Formato de salida</p>
          <div className="flex gap-2">
            {(["xlsx", "pdf"] as const).map((fmt) => (
              <button
                key={fmt}
                type="button"
                onClick={() => setFormato(fmt)}
                className={`rounded-lg border px-4 py-2 text-xs font-semibold uppercase transition ${
                  formato === fmt
                    ? "border-[color:var(--di-action)] bg-[var(--kit-hover)] font-semibold text-[color:var(--di-action)]"
                    : "border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] text-[color:var(--di-text-secondary)]"
                }`}
              >
                {fmt === "xlsx" ? "Excel (.xlsx)" : "PDF ejecutivo (.pdf)"}
              </button>
            ))}
          </div>
        </div>
      </div>
    </Modal>
  );
}
