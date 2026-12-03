import { useEffect, useRef, useState, type ReactNode } from "react";
import { ChevronDown, Moon, Sun } from "lucide-react";
import { Link, useLocation } from "wouter";
import { ROLE_LABEL, canManageUsers } from "@shared/roles";
import { empresaElegida, trpc, type Me } from "../lib/trpc";
import { useTema } from "../lib/tema";
import { Resguardo } from "./Resguardo";
import { useVersionNueva } from "../lib/version";

export function Shell({ user, children }: { user: Me; children: ReactNode }) {
  const utils = trpc.useUtils();
  const empresas = trpc.empresas.list.useQuery(undefined, { enabled: user.plataforma, staleTime: 60_000 });
  const cambiar = async (id: number) => { empresaElegida.set(id); await utils.invalidate(); };
  // Si la empresa elegida ya no existe o se desactivó, se olvida la elección y se vuelve a la primera activa.
  useEffect(() => { if (user.plataforma && !user.empresa && empresaElegida.get()) { empresaElegida.clear(); void utils.invalidate(); } }, [user.plataforma, user.empresa, utils]);
  const [location] = useLocation();
  // Si se desplegó una versión nueva, la pestaña se actualiza sola al cambiar de pantalla.
  const versionNueva = useVersionNueva();
  const { tema, oscuro, cambiar: cambiarTema } = useTema();
  const visto = useRef(location);
  useEffect(() => { if (versionNueva && visto.current !== location) window.location.reload(); visto.current = location; }, [location, versionNueva]);
  // Al cambiar de pantalla se vuelve arriba (salvo cuando el enlace apunta a una sección).
  useEffect(() => { if (!window.location.hash) window.scrollTo({ top: 0 }); }, [location]);
  const logout = trpc.auth.logout.useMutation({ onSettled: () => window.location.assign("/ingresar") });
  // Cada pastilla del menú lleva la ilustración de su sección (decorativa: el nombre ya lo dice).
  const link = (href: string, label: string, ilustracion: string) => (
    <Link href={href} aria-current={location === href || (href !== "/" && location.startsWith(`${href}/`)) || (href === "/estadisticas" && location === "/puntos") || (href === "/flota" && (location === "/cambio-de-infractor" || location === "/conductores" || location === "/impuestos")) ? "page" : undefined}>
      <img className="topbar__ilustracion" src={`/ilustraciones/${ilustracion}.webp`} alt="" aria-hidden="true" width={24} height={24} />
      {label}
    </Link>
  );
  // Menú de la cuenta: administración y salida. Se cierra al navegar, con Escape o al tocar fuera.
  const [open, setOpen] = useState(false);
  const menu = useRef<HTMLDivElement>(null);
  useEffect(() => { setOpen(false); }, [location]);
  useEffect(() => {
    if (!open) return;
    const outside = (event: MouseEvent) => { if (!menu.current?.contains(event.target as Node)) setOpen(false); };
    const escape = (event: KeyboardEvent) => { if (event.key === "Escape") setOpen(false); };
    document.addEventListener("mousedown", outside);
    document.addEventListener("keydown", escape);
    return () => { document.removeEventListener("mousedown", outside); document.removeEventListener("keydown", escape); };
  }, [open]);
  const administra = ["/usuarios", "/empresas", "/aprobaciones", "/integraciones", "/plantilla", "/cambiar-clave"].includes(location);
  const initials = user.name.split(/\s+/).slice(0, 2).map(part => part[0]?.toUpperCase() ?? "").join("");

  return (
    <div className="page">
      <header className="topbar">
        <Link href="/" className="topbar__brand" aria-label="FLIT, Seguimiento de comparendos: tablero">
          <img className="logo--claro" src="/flit-logo.svg" alt="" width={90} height={34} />
          <img className="logo--oscuro" src="/flit-logo-blanco.svg" alt="" width={90} height={34} />
          <span>Seguimiento de comparendos</span>
        </Link>
        <nav className="topbar__nav" aria-label="Principal">
          {link("/", "Tablero", "tablero")}
          {link("/estadisticas", "Estadísticas", "estadisticas")}
          {link("/comparendos", "Comparendos", "comparendos")}
          {link("/flota", "Flota", "flota")}
          {link("/activos", "Activos", "activos")}
          {link("/pesv", "PESV", "pesv")}
          {link("/pagos", "Pagos", "pagos")}
          {link("/recobro", "Recobro", "recobro")}
          {link("/peticiones", "Peticiones", "peticiones")}
          {link("/secretarias", "Secretarías", "secretarias")}
        </nav>
        <div className="topbar__user">
          {user.plataforma && (empresas.data?.length ?? 0) > 0 ? (
            <label className="topbar__empresa">
              <span className="sr-only">Empresa que estás viendo</span>
              <select value={user.empresa?.id ?? ""} onChange={event => cambiar(Number(event.target.value))}>
                {empresas.data!.filter(item => item.activa || item.id === user.empresa?.id).map(item => <option key={item.id} value={item.id}>{item.nombre}</option>)}
              </select>
            </label>
          ) : user.empresa ? (
            <span className="topbar__empresa topbar__empresa--fija">{user.empresa.nombre}</span>
          ) : null}
          <button type="button" className="topbar__theme" aria-pressed={oscuro} title={oscuro ? "Cambiar a tema claro" : "Cambiar a tema oscuro"} onClick={() => cambiarTema(oscuro ? "claro" : "oscuro")}>
            {oscuro ? <Sun size={18} aria-hidden="true" /> : <Moon size={18} aria-hidden="true" />}
            <span className="sr-only">{oscuro ? "Cambiar a tema claro" : "Cambiar a tema oscuro"}</span>
          </button>
          <div className="menu" ref={menu}>
            <button type="button" className="topbar__account" aria-haspopup="true" aria-expanded={open} aria-current={administra ? "page" : undefined} onClick={() => setOpen(current => !current)}>
              <span className="topbar__avatar" aria-hidden="true">{initials}</span>
              <span className="topbar__who">
                <strong>{user.name}</strong>
                <small>{ROLE_LABEL[user.role]}</small>
              </span>
              <ChevronDown size={16} aria-hidden="true" />
              <span className="sr-only">Tu cuenta y administración</span>
            </button>
            {open && (
              <div className="menu__panel">
                <p className="menu__who"><strong>{user.name}</strong><small>{ROLE_LABEL[user.role]}{user.empresa && !user.plataforma ? ` · ${user.empresa.nombre}` : ""}</small></p>
                <Link href="/aprobaciones" aria-current={location === "/aprobaciones" ? "page" : undefined}>Aprobaciones</Link>
                {canManageUsers(user.role) && <Link href="/usuarios" aria-current={location === "/usuarios" ? "page" : undefined}>Usuarios</Link>}
                <Link href="/plantilla" aria-current={location === "/plantilla" ? "page" : undefined}>Plantilla de documentos</Link>
                {canManageUsers(user.role) && <Link href="/integraciones" aria-current={location === "/integraciones" ? "page" : undefined}>Integraciones</Link>}
                {user.plataforma && <Link href="/empresas" aria-current={location === "/empresas" ? "page" : undefined}>Empresas</Link>}
                <a href="/api/manual.pdf" target="_blank" rel="noopener">Manual del sistema</a>
                <Link href="/cambiar-clave" aria-current={location === "/cambiar-clave" ? "page" : undefined}>Cambiar contraseña</Link>
                <button type="button" className="menu__theme" aria-pressed={oscuro} onClick={() => cambiarTema(oscuro ? "claro" : "oscuro")}>
                  <span>{oscuro ? "Cambiar a tema claro" : "Cambiar a tema oscuro"}</span>
                </button>
                {tema !== "sistema" && <button type="button" onClick={() => cambiarTema("sistema")}>Usar el tema del equipo</button>}
                <button type="button" className="menu__salir" onClick={() => logout.mutate()} disabled={logout.isPending}>Salir</button>
              </div>
            )}
          </div>
        </div>
      </header>
      {versionNueva && (
        <p className="update" role="status">
          <span>Hay una versión nueva de la plataforma.</span>
          <button className="button button--light button--small" type="button" onClick={() => window.location.reload()}>Actualizar</button>
        </p>
      )}
      <main className="content"><Resguardo ruta={location}>{children}</Resguardo></main>
    </div>
  );
}
