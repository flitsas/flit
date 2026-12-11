"use client";

import { useId } from "react";
import { SearchableSelect } from "@flit/ui/SearchableSelect";
import { CampoClave } from "@flit/ui/Ingreso";
import {
  PROVEEDOR_NUEVO_VACIO,
  TIPOS_AUTENTICACION,
  etiquetaLlave,
  requiereLlave,
  type ProveedorNuevoBorrador,
  type TipoAutenticacion,
} from "@/lib/catalogo/tipos";
import { WIZARD_INPUT, WIZARD_LABEL } from "./wizard-field-styles";

const ERROR_CLS = "text-xs font-medium text-flit-alert";

interface Props {
  value: ProveedorNuevoBorrador | undefined;
  onChange: (p: ProveedorNuevoBorrador) => void;
  errores: { proveedorNuevoNombre?: string; proveedorNuevoUrl?: string; proveedorNuevoCredencial?: string };
}

/** Clave del proveedor que ya existe (edición). Vacía = se conserva la que está guardada. */
export function ClaveProveedorActual({
  tipo,
  value,
  onChange,
  error,
}: {
  tipo: TipoAutenticacion;
  value: string;
  onChange: (clave: string) => void;
  error?: string;
}) {
  const id = useId();
  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={`${id}-clave`} className={WIZARD_LABEL}>
        Cambiar {etiquetaLlave(tipo).toLowerCase()}
      </label>
      <CampoClave id={`${id}-clave`} autoComplete="off" spellCheck={false} value={value} onChange={(e) => onChange(e.target.value)} aria-invalid={!!error} />
      <span className="text-xs text-[color:var(--di-text-tertiary)]">
        Déjala vacía para conservar la actual. Se guarda de forma segura y no se vuelve a mostrar.
      </span>
      {error ? <span role="alert" className={ERROR_CLS}>{error}</span> : null}
    </div>
  );
}

/**
 * Datos de un proveedor nuevo. El tipo de autenticación decide si aparece el campo de la llave. La llave se envía al guardar
 * y FLIT la guarda cifrada en FLIT Consultas: no se muestra después ni se guarda en IRUC.
 */
export function ProveedorNuevoCampos({ value, onChange, errores }: Props) {
  const id = useId();
  const p = value ?? PROVEEDOR_NUEVO_VACIO;
  const set = (cambios: Partial<ProveedorNuevoBorrador>) => onChange({ ...p, ...cambios });
  const tipo = p.tipoAutenticacion;

  return (
    <section aria-labelledby={`${id}-titulo`} className="flex flex-col gap-3 rounded-[9px] border border-[color:var(--di-border)] p-3">
      <h3 id={`${id}-titulo`} className={WIZARD_LABEL}>
        Proveedor nuevo
      </h3>

      <div className="flex flex-col gap-1.5">
        <label htmlFor={`${id}-nombre`} className={WIZARD_LABEL}>
          Nombre del proveedor
        </label>
        <input id={`${id}-nombre`} className={WIZARD_INPUT} value={p.nombre} onChange={(e) => set({ nombre: e.target.value })} aria-invalid={!!errores.proveedorNuevoNombre} />
        {errores.proveedorNuevoNombre ? <span role="alert" className={ERROR_CLS}>{errores.proveedorNuevoNombre}</span> : null}
      </div>

      <div className="flex flex-col gap-1.5">
        <label htmlFor={`${id}-url`} className={WIZARD_LABEL}>
          Dirección del proveedor
        </label>
        <input
          id={`${id}-url`}
          className={WIZARD_INPUT}
          placeholder="https://api.proveedor.com"
          value={p.urlBase}
          onChange={(e) => set({ urlBase: e.target.value })}
          aria-invalid={!!errores.proveedorNuevoUrl}
        />
        {errores.proveedorNuevoUrl ? <span role="alert" className={ERROR_CLS}>{errores.proveedorNuevoUrl}</span> : null}
      </div>

      <div>
        <SearchableSelect
          id={`${id}-tipo`}
          label="Tipo de autenticación"
          options={TIPOS_AUTENTICACION}
          value={tipo}
          onChange={(v) => set({ tipoAutenticacion: v as TipoAutenticacion, credencial: "" })}
        />
        <span className="text-xs text-[color:var(--di-text-tertiary)]">Si no sabes cuál es, revisa la documentación del proveedor.</span>
      </div>

      {requiereLlave(tipo) ? (
        <div className="flex flex-col gap-1.5">
          <label htmlFor={`${id}-llave`} className={WIZARD_LABEL}>
            {etiquetaLlave(tipo)}
          </label>
          <CampoClave
            id={`${id}-llave`}
            autoComplete="off"
            spellCheck={false}
            value={p.credencial}
            onChange={(e) => set({ credencial: e.target.value })}
            aria-invalid={!!errores.proveedorNuevoCredencial}
          />
          <span className="text-xs text-[color:var(--di-text-tertiary)]">
            Se guarda de forma segura y no se vuelve a mostrar.
          </span>
          {errores.proveedorNuevoCredencial ? <span role="alert" className={ERROR_CLS}>{errores.proveedorNuevoCredencial}</span> : null}
        </div>
      ) : null}
    </section>
  );
}
