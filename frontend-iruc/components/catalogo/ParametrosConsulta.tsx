"use client";

import { useId } from "react";
import { Button } from "@flit/ui/Button";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import type { OrigenParametro, ParametroConsulta, UbicacionParametro } from "@/lib/catalogo/tipos";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";

const PARAMETRO_VACIO: ParametroConsulta = { nombre: "", origen: "usuario", etiqueta: "", valorFijo: "", ubicacion: "url" };

const OPCIONES_ORIGEN = [
  { value: "usuario", label: "Lo escribe quien consulta" },
  { value: "fijo", label: "Siempre es el mismo valor" },
];

/** Frase en lenguaje normal que explica qué pasa con este dato. */
function resumenParametro(p: ParametroConsulta): string {
  if (p.origen === "fijo") {
    const valor = p.valorFijo.trim() || "(sin valor)";
    return `Siempre se envía el valor «${valor}».`;
  }
  const etiqueta = p.etiqueta.trim() || "(sin nombre)";
  return `Quien consulta escribe «${etiqueta}».`;
}

interface Props {
  value: ParametroConsulta[];
  onChange: (parametros: ParametroConsulta[]) => void;
  /** El tipo de consulta decide dónde va el dato: con POST en el cuerpo, con GET en la dirección. */
  metodo: string;
  error?: string;
}

/**
 * Lista de parámetros que IRUC envía a la API externa. El admin escribe el nombre que espera el proveedor y de dónde sale
 * el valor; no hace falta conocer JSON ni la estructura técnica de la petición.
 */
export function ParametrosConsulta({ value, onChange, metodo, error }: Props) {
  const id = useId();
  const ubicacion: UbicacionParametro = metodo === "POST" ? "cuerpo" : "url";

  const actualizar = (indice: number, cambios: Partial<ParametroConsulta>) =>
    onChange(value.map((p, i) => (i === indice ? { ...p, ...cambios } : p)));

  const quitar = (indice: number) => onChange(value.filter((_, i) => i !== indice));

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex flex-col gap-3">
      <div>
        <h3 id={`${id}-titulo`} className={WIZARD_LABEL}>
          Datos que se envían al proveedor
        </h3>
        <p className="text-sm text-[color:var(--di-text-tertiary)]">
          Por ejemplo, la placa que escribe quien consulta. Debajo verás cómo quedará.
        </p>
      </div>

      {value.length === 0 ? (
        <p className="text-sm text-[color:var(--di-text-tertiary)]">Todavía no hay datos.</p>
      ) : (
        <ul className="flex flex-col gap-3">
          {value.map((p, i) => (
            <li key={i} className="grid gap-3 rounded-[9px] border border-[color:var(--di-border)] p-3 sm:grid-cols-2">
              <div className="flex flex-col gap-1.5">
                <label htmlFor={`${id}-nombre-${i}`} className={WIZARD_LABEL}>
                  Nombre del campo en el proveedor
                </label>
                <input
                  id={`${id}-nombre-${i}`}
                  className={WIZARD_INPUT}
                  placeholder="p. ej. documentNumber"
                  value={p.nombre}
                  onChange={(e) => actualizar(i, { nombre: e.target.value })}
                />
              </div>

              <SearchableSelect
                id={`${id}-origen-${i}`}
                label="¿Quién lo escribe?"
                options={OPCIONES_ORIGEN}
                value={p.origen}
                onChange={(v) => actualizar(i, { origen: v as OrigenParametro })}
              />

              {p.origen === "usuario" ? (
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-etiqueta-${i}`} className={WIZARD_LABEL}>
                    Cómo se lo pedimos a quien consulta
                  </label>
                  <input
                    id={`${id}-etiqueta-${i}`}
                    className={WIZARD_INPUT}
                    placeholder="Placa"
                    value={p.etiqueta}
                    onChange={(e) => actualizar(i, { etiqueta: e.target.value })}
                  />
                </div>
              ) : (
                <div className="flex flex-col gap-1.5">
                  <label htmlFor={`${id}-fijo-${i}`} className={WIZARD_LABEL}>
                    Valor que siempre se envía
                  </label>
                  <input
                    id={`${id}-fijo-${i}`}
                    className={WIZARD_INPUT}
                    value={p.valorFijo}
                    onChange={(e) => actualizar(i, { valorFijo: e.target.value })}
                  />
                </div>
              )}

              <p className="sm:col-span-2 rounded-[7px] border border-dashed border-[color:var(--di-border)] px-3 py-2 text-sm text-[color:var(--di-text-tertiary)]">
                <span className="font-semibold">Así funciona: </span>
                {resumenParametro(p)}
              </p>

              <div className="sm:col-span-2 flex justify-end">
                <Button variant="ghost" onClick={() => quitar(i)}>
                  Quitar dato
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}

      <div>
        <Button variant="secondary" onClick={() => onChange([...value, { ...PARAMETRO_VACIO, ubicacion }])}>
          Agregar dato
        </Button>
      </div>

      {error ? <p role="alert" className="text-xs font-medium text-flit-alert">{error}</p> : null}
    </section>
  );
}
