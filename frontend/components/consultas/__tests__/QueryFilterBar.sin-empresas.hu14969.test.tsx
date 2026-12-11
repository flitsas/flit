import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { ConditionEditor } from "@/components/consultas/QueryFilterBar";
import type { QueryField } from "@/lib/api/queries";

// Uso de ejemplo: <ConditionEditor field={{ id: "empresa", options: [] , ...}} /> muestra
// «Sin empresas en tu alcance» cuando el catálogo de Empresa llega vacío (HU #14969 AC6).

function campo(id: string, options: { value: string; label: string }[]): QueryField {
  return { id, label: id === "empresa" ? "Empresa" : "Estado", kind: "opcion", operators: ["es_alguno"], options } as unknown as QueryField;
}

function montar(field: QueryField) {
  render(
    <ConditionEditor field={field} value={null} onApply={() => {}} onRemove={() => {}} testIdPrefix="t" anchored={false} />,
  );
}

describe("HU #14969 AC6 — Empresa sin clientes en el alcance", () => {
  it("con el catálogo de Empresa vacío muestra «Sin empresas en tu alcance» sin lanzar", () => {
    expect(() => montar(campo("empresa", []))).not.toThrow();
    expect(screen.getByText("Sin empresas en tu alcance")).toBeInTheDocument();
  });

  it("con empresas en el alcance no muestra el texto", () => {
    montar(campo("empresa", [{ value: "t1", label: "Cliente Uno" }]));
    expect(screen.queryByText("Sin empresas en tu alcance")).not.toBeInTheDocument();
  });

  it("otro campo sin opciones no usa el texto de empresas (componente compartido con Consultas)", () => {
    montar(campo("estado", []));
    expect(screen.queryByText("Sin empresas en tu alcance")).not.toBeInTheDocument();
  });
});
