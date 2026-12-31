import { useEffect, useRef, useState, type ReactNode } from "react";
import { Eye, EyeOff, KeyRound, X } from "lucide-react";

export function Notice({ tone, children }: { tone: "ok" | "error"; children: ReactNode }) {
  return <p className={`notice notice--${tone}`} role={tone === "error" ? "alert" : "status"}>{children}</p>;
}

export function PasswordField(props: { label: string; value: string; onChange: (value: string) => void; autoComplete: string; hint?: string; autoFocus?: boolean }) {
  const [visible, setVisible] = useState(false);
  return (
    <label className="field">
      <span>{props.label}</span>
      <span className="field__control">
        <KeyRound size={18} aria-hidden="true" />
        <input
          type={visible ? "text" : "password"}
          aria-label={props.label}
          value={props.value}
          onChange={event => props.onChange(event.target.value)}
          autoComplete={props.autoComplete}
          autoFocus={props.autoFocus}
          maxLength={128}
          required
        />
        <button type="button" className="field__toggle" onClick={() => setVisible(current => !current)} aria-label={visible ? "Ocultar contraseña" : "Mostrar contraseña"}>
          {visible ? <EyeOff size={18} /> : <Eye size={18} />}
        </button>
      </span>
      {props.hint && <small>{props.hint}</small>}
    </label>
  );
}

/** Ventana modal sobre el elemento nativo: el navegador retiene el foco dentro y la cierra con Escape. */
/**
 * `fijo`: muestra algo que no se vuelve a ver (una clave, una contraseña temporal) y solo se cierra con sus botones,
 * no con Escape ni tocando fuera.
 */
export function Modal({ title, lead, onClose, children, fijo = false }: { title: string; lead?: ReactNode; onClose: () => void; children: ReactNode; fijo?: boolean }) {
  const ref = useRef<HTMLDialogElement>(null);
  const pressedOutside = useRef(false);
  useEffect(() => {
    const dialog = ref.current;
    const opener = document.activeElement as HTMLElement | null;
    if (dialog && !dialog.open) {
      dialog.showModal();
      // El foco empieza en el primer campo del formulario (o el cuadro de texto) y no en el botón de cerrar.
      dialog.querySelector<HTMLElement>("input:not([disabled]):not([readonly]), select:not([disabled]), textarea:not([disabled]):not([readonly])")?.focus();
    }
    return () => { dialog?.close(); opener?.focus?.(); };
  }, []);
  return (
    <dialog
      ref={ref}
      className="modal"
      aria-labelledby="modal-title"
      onCancel={event => { event.preventDefault(); if (!fijo) onClose(); }}
      // Solo se cierra si el clic empezó y terminó fuera de la tarjeta: seleccionar un texto arrastrando hasta
      // el fondo, o soltar el ratón fuera, no debe cerrar el formulario ni perder lo escrito.
      onMouseDown={event => { pressedOutside.current = event.target === ref.current; }}
      onClick={event => { if (!fijo && event.target === ref.current && pressedOutside.current) onClose(); pressedOutside.current = false; }}
    >
      <div className="modal__card">
        {/* Franja superior en el color de acción, como el buscador de secciones del Diseño Inteligente. */}
        <header className="modal__head">
          <h2 id="modal-title">{title}</h2>
          <button type="button" className="modal__close" onClick={onClose} aria-label="Cerrar"><X size={20} /></button>
        </header>
        {lead && <p className="modal__lead">{lead}</p>}
        {children}
      </div>
    </dialog>
  );
}

/**
 * Botón de una acción que no se deshace: el primer toque pregunta y el segundo ejecuta. La pregunta queda en la
 * misma fila, sin ventana emergente. `peligro`: la acción borra o quita algo, y el botón que la confirma sale con el
 * estilo de alerta en vez del azul principal.
 */
export function Confirmar({ children, pregunta, si, onConfirm, disabled, peligro = false, className = "button button--ghost button--small" }: { children: ReactNode; pregunta: string; si: string; onConfirm: () => void; disabled?: boolean; peligro?: boolean; className?: string }) {
  const [abierto, setAbierto] = useState(false);
  if (!abierto) return <button className={className} type="button" disabled={disabled} onClick={() => setAbierto(true)}>{children}</button>;
  return (
    <span className="confirm" role="group" aria-label={pregunta}>
      <small>{pregunta}</small>
      <button className="button button--ghost button--small" type="button" onClick={() => setAbierto(false)}>Cancelar</button>
      <button className={`button ${peligro ? "button--danger" : "button--primary"} button--small`} type="button" disabled={disabled} onClick={() => { setAbierto(false); onConfirm(); }}>{si}</button>
    </span>
  );
}
