import { useEffect, type KeyboardEvent, type ReactNode } from "react";
import {
  FIELD_ERROR_CLS,
  HINT_CLS,
  INPUT_CLS,
  INPUT_ERROR_CLS,
  LABEL_CLS,
} from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { SearchableSelect, type SearchableSelectOption } from "@/components/atom/SearchableSelect";

/** Fuera de la etiqueta: el campo ya se anuncia como obligatorio. */
export const Asterisco = () => (
  <span aria-hidden="true" className={LABEL_CLS}>
    {" *"}
  </span>
);

export function ErrorCampo({ id, children }: { id: string; children: ReactNode }) {
  if (!children) return null;
  return (
    <p id={id} role="alert" className={FIELD_ERROR_CLS}>
      {children}
    </p>
  );
}

const descripcion = (id: string, error?: string, ayuda?: string) =>
  [error && `${id}-error`, ayuda && `${id}-ayuda`].filter(Boolean).join(" ");

interface CampoProps {
  id: string;
  etiqueta: string;
  valor: string;
  onChange: (valor: string) => void;
  ayuda?: string;
  error?: string;
  obligatorio?: boolean;
}

export function CampoTexto({
  id,
  etiqueta,
  valor,
  onChange,
  ayuda,
  error,
  obligatorio = false,
  soloLectura,
  multilinea = false,
}: CampoProps & { soloLectura: boolean; multilinea?: boolean }) {
  const Control = multilinea ? "textarea" : "input";
  return (
    <div>
      <label htmlFor={id} className={LABEL_CLS}>
        {etiqueta}
      </label>
      {obligatorio && <Asterisco />}
      <Control
        id={id}
        rows={multilinea ? 3 : undefined}
        value={valor}
        onChange={(e) => onChange(e.target.value)}
        required={obligatorio}
        readOnly={soloLectura}
        aria-invalid={Boolean(error)}
        aria-describedby={descripcion(id, error, ayuda) || undefined}
        className={`${INPUT_CLS} ${error ? INPUT_ERROR_CLS : ""}`}
      />
      <ErrorCampo id={`${id}-error`}>{error}</ErrorCampo>
      {ayuda && (
        <p id={`${id}-ayuda`} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
    </div>
  );
}

/** Con la lista abierta, Escape cierra la lista y no llega al modal. */
export function soloCierraLaLista(e: KeyboardEvent) {
  if (e.key === "Escape" && (e.target as HTMLElement).getAttribute("aria-expanded") === "true") e.stopPropagation();
}

/** Selector con buscador, con rótulo, ayuda y error. */
export function CampoSelector({
  id,
  etiqueta,
  opciones,
  valor,
  onChange,
  ayuda,
  error,
  obligatorio = false,
  deshabilitado,
  sinResultados,
}: CampoProps & {
  opciones: SearchableSelectOption[];
  deshabilitado: boolean;
  /** Texto de la lista vacía, si no se debe a la búsqueda. */
  sinResultados?: string;
}) {
  // SearchableSelect no admite estos atributos: sin ellos el campo no se anuncia como obligatorio ni lee su error.
  const describe = descripcion(id, error, ayuda);
  useEffect(() => {
    const control = document.getElementById(id);
    control?.setAttribute("aria-required", String(obligatorio));
    control?.setAttribute("aria-invalid", String(Boolean(error)));
    if (describe) control?.setAttribute("aria-describedby", describe);
    else control?.removeAttribute("aria-describedby");
  }, [id, obligatorio, error, describe]);
  return (
    <div>
      {/* El rótulo propio de SearchableSelect mide 10 px: se deja para el lector de pantalla. */}
      <p aria-hidden="true" className={`${LABEL_CLS} mb-1`}>
        {etiqueta}
        {obligatorio && " *"}
      </p>
      <div onKeyDown={soloCierraLaLista}>
        <SearchableSelect
          id={id}
          label={etiqueta}
          hideLabel
          options={opciones}
          value={valor}
          onChange={onChange}
          disabled={deshabilitado}
          noResultsLabel={sinResultados}
        />
      </div>
      <ErrorCampo id={`${id}-error`}>{error}</ErrorCampo>
      {ayuda && (
        <p id={`${id}-ayuda`} className={HINT_CLS}>
          {ayuda}
        </p>
      )}
    </div>
  );
}
