"use client";

import { useId } from "react";
import { Button } from "@flit/ui/Button";
import type { CampoRespuesta } from "@/lib/catalogo/tipos";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";

const CAMPO_VACIO: CampoRespuesta = { campoProveedor: "", campoIruc: "" };

interface Props {
  value: CampoRespuesta[];
  onChange: (campos: CampoRespuesta[]) => void;
  error?: string;
}

/**
 * Qué datos de la respuesta del proveedor muestra IRUC. Sin campos, se muestra la respuesta completa.
 * El admin escribe la ruta del dato en la respuesta (por ejemplo «placa» o «vehiculo.placa») y el nombre que verá el usuario.
 */
export function MapeoRespuesta({ value, onChange, error }: Props) {
  const id = useId();

  const actualizar = (indice: number, cambios: Partial<CampoRespuesta>) =>
    onChange(value.map((c, i) => (i === indice ? { ...c, ...cambios } : c)));

  const quitar = (indice: number) => onChange(value.filter((_, i) => i !== indice));

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex flex-col gap-3">
      <div>
        <h3 id={`${id}-titulo`} className={WIZARD_LABEL}>
          Datos que ve el usuario
        </h3>
        <p className="text-sm text-[color:var(--di-text-tertiary)]">
          Elige qué datos de la respuesta del proveedor verá quien consulta. Si no agregas ninguno, verá toda la respuesta.
        </p>
      </div>

      {value.length > 0 ? (
        <ul className="flex flex-col gap-3">
          {value.map((c, i) => (
            <li key={i} className="grid gap-3 rounded-[9px] border border-[color:var(--di-border)] p-3 sm:grid-cols-2">
              <div className="flex flex-col gap-1.5">
                <label htmlFor={`${id}-origen-${i}`} className={WIZARD_LABEL}>
                  Nombre del dato en la respuesta
                </label>
                <input
                  id={`${id}-origen-${i}`}
                  className={WIZARD_INPUT}
                  placeholder="placa"
                  value={c.campoProveedor}
                  onChange={(e) => actualizar(i, { campoProveedor: e.target.value })}
                />
                <span className="text-xs text-[color:var(--di-text-tertiary)]">Si está dentro de otro dato, escríbelo con punto: vehiculo.placa</span>
              </div>
              <div className="flex flex-col gap-1.5">
                <label htmlFor={`${id}-destino-${i}`} className={WIZARD_LABEL}>
                  Cómo se muestra al usuario
                </label>
                <input
                  id={`${id}-destino-${i}`}
                  className={WIZARD_INPUT}
                  placeholder="Placa"
                  value={c.campoIruc}
                  onChange={(e) => actualizar(i, { campoIruc: e.target.value })}
                />
              </div>
              <div className="sm:col-span-2 flex justify-end">
                <Button variant="ghost" onClick={() => quitar(i)}>
                  Quitar dato
                </Button>
              </div>
            </li>
          ))}
        </ul>
      ) : (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">Todavía no hay datos: se mostrará toda la respuesta.</p>
      )}

      <div>
        <Button variant="secondary" onClick={() => onChange([...value, { ...CAMPO_VACIO }])}>
          Agregar dato
        </Button>
      </div>

      {error ? (
        <p role="alert" className="text-xs font-medium text-flit-alert">
          {error}
        </p>
      ) : null}
    </section>
  );
}
