import { useState, type FormEvent } from "react";
import { Mail } from "lucide-react";
import { Notice, PasswordField } from "../components/ui";
import { trpc } from "../lib/trpc";

/** Pantalla partida de acceso de FLIT: panel visual a la izquierda y tarjeta con el formulario a la derecha. */
export function AuthShell({ title, lead, children }: { title: string; lead?: string; children: React.ReactNode }) {
  return (
    <div className="auth">
      <aside className="auth__panel" aria-hidden="true">
        <div className="auth__copy">
          <img className="logo--claro" src="/flit-logo.svg" alt="" width={132} height={50} />
          <img className="logo--oscuro" src="/flit-logo-blanco.svg" alt="" width={132} height={50} />
          <p className="auth__headline">Cada comparendo,<span>con su historia completa.</span></p>
          <ul>
            <li><img src="/ilustraciones/ingreso-seguimiento.webp" alt="" width={40} height={40} /> Seguimiento desde el derecho de petición hasta el desenlace</li>
            <li><img src="/ilustraciones/ingreso-defensa.webp" alt="" width={40} height={40} /> Defensa jurídica con fundamento verificado</li>
            <li><img src="/ilustraciones/ingreso-flota.webp" alt="" width={40} height={40} /> Control de la flota y de cada vehículo</li>
            <li><img src="/ilustraciones/clave.webp" alt="" width={40} height={40} /> Acceso solo para cuentas autorizadas, con cada cambio registrado</li>
          </ul>
        </div>
      </aside>
      <main className="auth__main">
        <div className="auth__card">
          <img className="auth__logo logo--claro" src="/flit-logo.svg" alt="FLIT" width={118} height={44} />
          <img className="auth__logo logo--oscuro" src="/flit-logo-blanco.svg" alt="FLIT" width={118} height={44} />
          <p className="eyebrow">Seguimiento de comparendos</p>
          <h1>{title}</h1>
          {lead && <p className="auth__lead">{lead}</p>}
          {children}
        </div>
      </main>
    </div>
  );
}

export function Login() {
  const utils = trpc.useUtils();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState("");
  const login = trpc.auth.login.useMutation({
    onSuccess: () => utils.auth.me.invalidate(),
    onError: failure => setError(failure.message),
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError("");
    login.mutate({ email, password });
  };

  return (
    <AuthShell title="Ingresa a tu cuenta" lead="Usa el correo y la contraseña que te entregó un administrador.">
      <form className="auth__form" onSubmit={submit}>
        <label className="field">
          <span>Correo electrónico</span>
          <span className="field__control">
            <Mail size={18} aria-hidden="true" />
            <input type="email" value={email} onChange={event => setEmail(event.target.value)} autoComplete="username" maxLength={320} required autoFocus />
          </span>
        </label>
        <PasswordField label="Contraseña" value={password} onChange={setPassword} autoComplete="current-password" />
        {error && <Notice tone="error">{error}</Notice>}
        <button className="button button--primary button--block" type="submit" disabled={login.isPending}>
          {login.isPending ? "Ingresando" : "Ingresar"}
        </button>
      </form>
      <p className="auth__foot">Las cuentas las crea un administrador. Si olvidaste tu contraseña, pídele que la restablezca.</p>
    </AuthShell>
  );
}
