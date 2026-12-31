import { useSearch } from "wouter";
import { useMemo, useState, type FormEvent, type CSSProperties } from "react";
import { Search } from "lucide-react";
import { ROLE_LABEL, assignableRoles, canManageRole, type Role } from "@shared/roles";
import type { PublicUser } from "../../../server/routers";
import type { Me } from "../lib/trpc";
import { ResumenCorreo } from "../components/ResumenCorreo";
import { Modal, Notice } from "../components/ui";
import { formatDate, trpc } from "../lib/trpc";

type Filter = "todos" | "activos" | "inactivos";
type Dialog =
  | { kind: "create" }
  | { kind: "edit"; user: PublicUser }
  | { kind: "reset"; user: PublicUser }
  | { kind: "toggle"; user: PublicUser }
  | { kind: "password"; user: PublicUser; password: string; created: boolean };

function TemporaryPassword({ user, password, created, onClose }: { user: PublicUser; password: string; created: boolean; onClose: () => void }) {
  const [copied, setCopied] = useState(false);
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(password);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };
  return (
    <Modal
      title={created ? "Cuenta creada" : "Contraseña restablecida"}
      lead={<>Entrega esta contraseña temporal a <strong>{user.name}</strong> ({user.email}). Solo se muestra esta vez; al ingresar tendrá que cambiarla.</>}
      onClose={onClose}
      fijo
    >
      <div className="secret">
        <code aria-label="Contraseña temporal">{password}</code>
        <button className="button button--navy button--small" type="button" onClick={copy}>{copied ? "Copiada" : "Copiar"}</button>
      </div>
      <div className="modal__actions">
        <button className="button button--primary" type="button" onClick={onClose}>Listo</button>
      </div>
    </Modal>
  );
}

function UserForm({ me, user, onClose, onPassword }: { me: Me; user?: PublicUser; onClose: () => void; onPassword: (user: PublicUser, password: string) => void }) {
  const utils = trpc.useUtils();
  const roles = assignableRoles(me.role);
  const [name, setName] = useState(user?.name ?? "");
  const [email, setEmail] = useState(user?.email ?? "");
  const [role, setRole] = useState<Role>(user?.role ?? "usuario");
  // La plataforma elige a qué empresa pertenece la cuenta nueva; una empresa solo crea cuentas propias.
  const empresas = trpc.empresas.list.useQuery(undefined, { enabled: me.plataforma && !user });
  const [empresaId, setEmpresaId] = useState<number | null>(me.empresa?.id ?? null);
  const [error, setError] = useState("");
  const onError = (failure: { message: string }) => setError(failure.message);
  const create = trpc.users.create.useMutation({
    onSuccess: async result => { await utils.users.list.invalidate(); onPassword(result.user, result.temporaryPassword); },
    onError,
  });
  const update = trpc.users.update.useMutation({
    onSuccess: async () => { await utils.users.list.invalidate(); onClose(); },
    onError,
  });
  const pending = create.isPending || update.isPending;
  const self = user?.id === me.id;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError("");
    if (user) update.mutate({ id: user.id, name, ...(self ? {} : { role }) });
    else create.mutate({ name, email, role, empresaId: me.plataforma ? (role === "superadmin" ? null : empresaId) : undefined });
  };

  return (
    <Modal
      title={user ? "Editar cuenta" : "Crear usuario"}
      lead={user ? user.email : "La plataforma genera una contraseña temporal que la persona cambia en su primer ingreso."}
      onClose={onClose}
    >
      <form className="modal__form" onSubmit={submit}>
        <label className="field">
          <span>Nombre completo</span>
          <input value={name} onChange={event => setName(event.target.value)} minLength={2} maxLength={120} required autoFocus autoComplete="off" />
        </label>
        {!user && (
          <label className="field">
            <span>Correo electrónico</span>
            <input type="email" value={email} onChange={event => setEmail(event.target.value)} maxLength={320} required autoComplete="off" />
          </label>
        )}
        <label className="field">
          <span>Rol</span>
          <select value={role} onChange={event => setRole(event.target.value as Role)} disabled={self}>
            {(self ? [me.role] : roles).map(option => <option key={option} value={option}>{ROLE_LABEL[option]}</option>)}
          </select>
          {self && <small>Tu propio rol no se cambia desde tu cuenta.</small>}
        </label>
        {!user && me.plataforma && role !== "superadmin" && (
          <label className="field">
            <span>Empresa</span>
            <select value={empresaId ?? ""} onChange={event => setEmpresaId(event.target.value ? Number(event.target.value) : null)}>
              <option value="">Plataforma (ve todas las empresas)</option>
              {empresas.data?.map(item => <option key={item.id} value={item.id}>{item.nombre}</option>)}
            </select>
            <small>Una cuenta de empresa solo ve la flota y los comparendos de esa empresa.</small>
          </label>
        )}
        {error && <Notice tone="error">{error}</Notice>}
        <div className="modal__actions">
          <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
          <button className="button button--primary" type="submit" disabled={pending}>{pending ? "Guardando" : user ? "Guardar" : "Crear usuario"}</button>
        </div>
      </form>
    </Modal>
  );
}

function Confirm({ dialog, onClose, onPassword }: { dialog: Extract<Dialog, { kind: "reset" | "toggle" }>; onClose: () => void; onPassword: (user: PublicUser, password: string) => void }) {
  const utils = trpc.useUtils();
  const [error, setError] = useState("");
  const onError = (failure: { message: string }) => setError(failure.message);
  const reset = trpc.users.resetPassword.useMutation({
    onSuccess: async result => { await utils.users.list.invalidate(); onPassword(result.user, result.temporaryPassword); },
    onError,
  });
  const update = trpc.users.update.useMutation({
    onSuccess: async () => { await utils.users.list.invalidate(); onClose(); },
    onError,
  });
  const { user } = dialog;
  const pending = reset.isPending || update.isPending;
  const isReset = dialog.kind === "reset";
  const title = isReset ? "Restablecer contraseña" : user.active ? "Desactivar cuenta" : "Activar cuenta";
  const lead = isReset
    ? <>La contraseña actual de <strong>{user.name}</strong> deja de servir y sus sesiones se cierran. Recibirás una contraseña temporal para entregarle.</>
    : user.active
      ? <><strong>{user.name}</strong> no podrá ingresar y sus sesiones abiertas se cierran. Puedes activarla de nuevo cuando quieras.</>
      : <><strong>{user.name}</strong> podrá volver a ingresar con su contraseña.</>;

  return (
    <Modal title={title} lead={lead} onClose={onClose}>
      {error && <Notice tone="error">{error}</Notice>}
      <div className="modal__actions">
        <button className="button button--ghost" type="button" onClick={onClose}>Cancelar</button>
        <button
          className="button button--primary"
          type="button"
          disabled={pending}
          onClick={() => (isReset ? reset.mutate({ id: user.id }) : update.mutate({ id: user.id, active: !user.active }))}
        >
          {pending ? "Guardando" : title}
        </button>
      </div>
    </Modal>
  );
}

export function Users({ me }: { me: Me }) {
  const list = trpc.users.list.useQuery();
  const [filter, setFilter] = useState<Filter>("todos");
  const [search, setSearch] = useState("");
  const [dialog, setDialog] = useState<Dialog | null>(null);
  // Desde la tarjeta de una empresa se llega con ?empresa=: la lista muestra solo sus cuentas.
  const deEmpresa = me.plataforma ? Number(new URLSearchParams(useSearch()).get("empresa")) || null : null;
  const empresas = trpc.empresas.list.useQuery(undefined, { enabled: deEmpresa !== null });
  const nombreEmpresa = empresas.data?.find(item => item.id === deEmpresa)?.nombre ?? null;
  const users = useMemo(() => (list.data ?? []).filter(user => deEmpresa === null || user.empresaId === deEmpresa), [list.data, deEmpresa]);
  const counts = { todos: users.length, activos: users.filter(user => user.active).length, inactivos: users.filter(user => !user.active).length };
  const visible = useMemo(() => {
    const term = search.trim().toLowerCase();
    return users.filter(user => {
      if (filter === "activos" && !user.active) return false;
      if (filter === "inactivos" && user.active) return false;
      return !term || user.name.toLowerCase().includes(term) || user.email.includes(term);
    });
  }, [users, filter, search]);
  const close = () => setDialog(null);
  const showPassword = (created: boolean) => (user: PublicUser, password: string) => setDialog({ kind: "password", user, password, created });
  const filters: [Filter, string][] = [["todos", "Todos"], ["activos", "Activos"], ["inactivos", "Inactivos"]];

  return (
    <section className="admin">
      <div className="admin__head admin__head--art" style={{ "--ilustracion": "url(/ilustraciones/usuarios.webp)" } as CSSProperties}>
        <div>
          <p className="eyebrow">Administración</p>
          <h1>Usuarios</h1>
          {nombreEmpresa && <p className="panel__lead">Cuentas de {nombreEmpresa.replace(/\.$/, "")}. <a className="text-link" href="/usuarios">Ver todas</a></p>}
        </div>
        <button className="button button--primary" type="button" onClick={() => setDialog({ kind: "create" })}>Crear usuario</button>
      </div>

      <div className="toolbar">
        <div className="toolbar__filters" role="group" aria-label="Filtrar por estado">
          {filters.map(([value, label]) => (
            <button key={value} type="button" className="filter" aria-pressed={filter === value} onClick={() => setFilter(value)}>
              {label} <b>{counts[value]}</b>
            </button>
          ))}
        </div>
        <label className="toolbar__search">
          <Search size={18} aria-hidden="true" />
          <input type="search" value={search} onChange={event => setSearch(event.target.value)} placeholder="Buscar por nombre o correo" aria-label="Buscar por nombre o correo" />
        </label>
      </div>

      <div className="table-card">
        {list.isLoading ? (
          <p className="table-card__empty" role="status">Cargando usuarios</p>
        ) : list.isError ? (
          <p className="table-card__empty" role="alert">No fue posible cargar los usuarios. {list.error.message}</p>
        ) : visible.length === 0 ? (
          <p className="table-card__empty">Ninguna cuenta coincide con el filtro.</p>
        ) : (
          <table className="table">
            <thead>
              <tr><th>Nombre</th><th>Rol</th><th>Estado</th><th>Último ingreso</th><th><span className="sr-only">Acciones</span></th></tr>
            </thead>
            <tbody>
              {visible.map(user => {
                const self = user.id === me.id;
                const manageable = canManageRole(me.role, user.role);
                return (
                  <tr key={user.id}>
                    <td data-label="Nombre"><strong>{user.name}</strong><span>{user.email}</span></td>
                    <td data-label="Rol">{ROLE_LABEL[user.role]}</td>
                    <td data-label="Estado">
                      <button type="button" className={`chip chip--link chip--${user.active ? "active" : "disabled"}`} title="Filtrar por este estado" onClick={() => setFilter(user.active ? "activos" : "inactivos")}>{user.active ? "Activa" : "Inactiva"}</button>
                      {user.active && user.mustChangePassword && <span className="table__note">Con contraseña temporal</span>}
                    </td>
                    <td data-label="Último ingreso">{formatDate(user.lastLoginAt) ?? <span className="table__none">Sin ingresos</span>}</td>
                    <td className="table__actions">
                      {self ? (
                        <>
                          <span className="table__you">Tu cuenta</span>
                          <button className="link" type="button" onClick={() => setDialog({ kind: "edit", user })}>Editar</button>
                        </>
                      ) : manageable ? (
                        <>
                          <button className="link" type="button" onClick={() => setDialog({ kind: "edit", user })}>Editar</button>
                          <button className="link" type="button" onClick={() => setDialog({ kind: "reset", user })}>Restablecer contraseña</button>
                          <button className="link" type="button" onClick={() => setDialog({ kind: "toggle", user })}>{user.active ? "Desactivar" : "Activar"}</button>
                        </>
                      ) : (
                        <span className="table__you">Solo un superusuario la administra</span>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>

      {dialog?.kind === "create" && <UserForm me={me} onClose={close} onPassword={showPassword(true)} />}
      {dialog?.kind === "edit" && <UserForm me={me} user={dialog.user} onClose={close} onPassword={showPassword(false)} />}
      {(dialog?.kind === "reset" || dialog?.kind === "toggle") && <Confirm dialog={dialog} onClose={close} onPassword={showPassword(false)} />}
      {dialog?.kind === "password" && <TemporaryPassword user={dialog.user} password={dialog.password} created={dialog.created} onClose={close} />}
      <ResumenCorreo />
    </section>
  );
}
