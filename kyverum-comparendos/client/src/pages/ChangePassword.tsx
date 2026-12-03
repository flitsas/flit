import { useState, type FormEvent } from "react";
import { PASSWORD_RULES } from "@shared/roles";
import { Notice, PasswordField } from "../components/ui";
import { trpc } from "../lib/trpc";
import { AuthShell } from "./Login";

function Form({ forced }: { forced: boolean }) {
  const utils = trpc.useUtils();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [repeat, setRepeat] = useState("");
  const [error, setError] = useState("");
  const [done, setDone] = useState(false);
  const change = trpc.auth.changePassword.useMutation({
    onSuccess: async () => {
      setCurrent(""); setNext(""); setRepeat("");
      setDone(true);
      await utils.auth.me.invalidate();
    },
    onError: failure => setError(failure.message),
  });
  const logout = trpc.auth.logout.useMutation({ onSettled: () => window.location.assign("/ingresar") });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError(""); setDone(false);
    if (next !== repeat) { setError("Las dos contraseñas nuevas no coinciden."); return; }
    change.mutate({ current, next });
  };

  return (
    <form className="auth__form" onSubmit={submit}>
      <PasswordField label={forced ? "Contraseña temporal" : "Contraseña actual"} value={current} onChange={setCurrent} autoComplete="current-password" autoFocus={forced} />
      <PasswordField label="Contraseña nueva" value={next} onChange={setNext} autoComplete="new-password" hint={PASSWORD_RULES} />
      <PasswordField label="Repite la contraseña nueva" value={repeat} onChange={setRepeat} autoComplete="new-password" />
      {error && <Notice tone="error">{error}</Notice>}
      {done && <Notice tone="ok">Contraseña cambiada. Las demás sesiones de tu cuenta se cerraron.</Notice>}
      <button className="button button--primary button--block" type="submit" disabled={change.isPending}>
        {change.isPending ? "Guardando" : "Guardar contraseña"}
      </button>
      {forced && (
        <button className="button button--ghost button--block" type="button" onClick={() => logout.mutate()} disabled={logout.isPending}>
          Salir
        </button>
      )}
    </form>
  );
}

function SalirDeTodo() {
  const logout = trpc.auth.logout.useMutation({ onSettled: () => window.location.assign("/ingresar") });
  return (
    <div className="panel__extra">
      <h2>Sesiones abiertas</h2>
      <p className="panel__lead">«Salir» cierra solo este navegador. Si dejaste tu cuenta abierta en otro equipo, ciérrala en todos desde aquí.</p>
      <button className="button button--ghost" type="button" onClick={() => logout.mutate({ todas: true })} disabled={logout.isPending}>
        Cerrar sesión en todos los dispositivos
      </button>
    </div>
  );
}

export function ChangePassword({ forced = false }: { forced?: boolean }) {
  if (forced) {
    return (
      <AuthShell title="Define tu contraseña" lead="Entraste con una contraseña temporal. Cámbiala por una propia para continuar.">
        <Form forced />
      </AuthShell>
    );
  }
  return (
    <section className="panel panel--narrow">
      <img className="panel__art" src="/ilustraciones/clave.webp" alt="" aria-hidden="true" width={72} height={72} />
      <p className="eyebrow">Tu cuenta</p>
      <h1 className="page-title">Cambiar contraseña</h1>
      <p className="panel__lead">Al guardarla se cierran las demás sesiones abiertas de tu cuenta.</p>
      <Form forced={false} />
      <SalirDeTodo />
    </section>
  );
}
