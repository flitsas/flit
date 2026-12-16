import { act, fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { SESSION_EXPIRED_EVENT } from "@/lib/auth/session";
import { registerUnsavedWorkSource } from "@/lib/auth/unsaved-work";
import { SessionExpiredListener } from "../SessionExpiredListener";

const push = vi.fn();
const cerrarSesionHub = vi.hoisted(() => vi.fn());
vi.mock("@/lib/auth/cerrar-sesion", () => ({ cerrarSesionHub }));
const nav = vi.hoisted(() => ({ pathname: "/admin/companies" }));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push }),
  usePathname: () => nav.pathname,
}));

const reauthenticate = vi.fn();
vi.mock("@flit/auth/client", () => ({ reauthenticate: () => reauthenticate() }));
const oidc = vi.fn(() => false);
vi.mock("@/lib/auth/session-mode", () => ({ isOidcSession: () => oidc() }));

describe("SessionExpiredListener (HU #10172 AC2)", () => {
  beforeEach(() => {
    push.mockClear();
    reauthenticate.mockReset();
    oidc.mockReturnValue(false);
    nav.pathname = "/admin/companies";
  });

  it("no muestra nada hasta que la sesión expira", () => {
    render(<SessionExpiredListener />);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("muestra el modal accesible y redirige a /login preservando returnUrl", () => {
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
    });

    const dialog = screen.getByRole("dialog");
    expect(dialog).toHaveAttribute("aria-modal", "true");

    fireEvent.click(screen.getByRole("button", { name: /iniciar sesión/i }));
    expect(push).toHaveBeenCalledWith("/login?returnUrl=%2Fadmin%2Fcompanies");
  });

  it("con la sesión de la suite pide una sesión nueva al hub sin mostrar el modal (cookie de otro usuario o cerrada)", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReturnValue(true);
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
    });

    expect(reauthenticate).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole("dialog")).toBeNull();
    // HU #13004: mientras recarga, una capa «Reconectando…» tapa los errores sueltos de la pantalla.
    expect(screen.getByRole("status")).toHaveTextContent("Reconectando tu sesión…");
  });

  it("con la sesión de la suite muestra el modal si ya se pidió una sesión nueva hace poco (sin bucle)", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReturnValue(false);
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
    });

    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("con la sesión antigua no intenta nada más que el modal", () => {
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
    });

    expect(reauthenticate).not.toHaveBeenCalled();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("HU #14828: con PERMISSIONS_CHANGED muestra «Tu sesión se cerró» con el texto de permisos, aun con la sesión de la suite", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReturnValue(true);
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "PERMISSIONS_CHANGED" } }));
    });

    expect(screen.getByRole("heading", { name: "Tu sesión se cerró" })).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toHaveTextContent(
      "Tus permisos cambiaron. Por seguridad, tu sesión se cerró. Vuelve a iniciar sesión para continuar.",
    );
    expect(reauthenticate).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Iniciar sesión" }));
    expect(push).toHaveBeenCalledWith("/login?returnUrl=%2Fadmin%2Fcompanies");
  });

  it("HU #14828: con motivo desconocido conserva el texto de expiración", () => {
    render(<SessionExpiredListener />);

    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "OTRO" } }));
    });

    expect(screen.getByRole("heading", { name: "Tu sesión expiró" })).toBeInTheDocument();
    expect(screen.getByRole("dialog")).not.toHaveTextContent("Tus permisos cambiaron");
  });
  describe("HU #14829: aviso de trabajo sin guardar", () => {
    const AVISO = "Tenías cambios sin guardar que se perdieron. Vuelve a iniciar sesión y revisa el formulario.";
    const cortar = () =>
      act(() => {
        window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "PERMISSIONS_CHANGED" } }));
      });

    it("con cambios sin guardar muestra el aviso (role alert) dentro de la ventana, al momento", () => {
      const off = registerUnsavedWorkSource(() => true);
      render(<SessionExpiredListener />);
      cortar();
      const dialog = screen.getByRole("dialog");
      expect(dialog).toContainElement(screen.getByRole("alert"));
      expect(screen.getByRole("alert")).toHaveTextContent(AVISO);
      off();
    });

    it("sin cambios pendientes muestra solo el mensaje de permisos", () => {
      const off = registerUnsavedWorkSource(() => false);
      render(<SessionExpiredListener />);
      cortar();
      expect(screen.getByRole("dialog")).not.toHaveTextContent("cambios sin guardar");
      expect(screen.queryByRole("alert")).toBeNull();
      off();
    });

    it("el corte no espera a que guarde: la ventana aparece sin ninguna acción y la fuente solo se consulta", () => {
      const fuente = vi.fn(() => true);
      const off = registerUnsavedWorkSource(fuente);
      render(<SessionExpiredListener />);
      cortar();
      expect(screen.getByRole("dialog")).toBeInTheDocument();
      expect(fuente).toHaveBeenCalled();
      off();
    });

    it("una fuente que falla o ninguna fuente registrada no rompe el corte", () => {
      const off = registerUnsavedWorkSource(() => {
        throw new Error("x");
      });
      render(<SessionExpiredListener />);
      cortar();
      expect(screen.getByRole("dialog")).toBeInTheDocument();
      expect(screen.queryByRole("alert")).toBeNull();
      off();
    });

    it("un motivo distinto al de permisos no muestra el aviso", () => {
      const off = registerUnsavedWorkSource(() => true);
      render(<SessionExpiredListener />);
      act(() => {
        window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
      });
      expect(screen.queryByRole("alert")).toBeNull();
      off();
    });
  });
});

describe("SessionExpiredListener · cierre por inactividad (HU #14833)", () => {
  beforeEach(() => {
    push.mockClear();
    cerrarSesionHub.mockClear();
    reauthenticate.mockReset();
    oidc.mockReturnValue(false);
    nav.pathname = "/admin/companies";
  });

  it("con motivo IDLE muestra el texto de inactividad sin intentar reconectar", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReset();
    render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    expect(reauthenticate).not.toHaveBeenCalled();
    expect(screen.getByText("Tu sesión se cerró")).toBeInTheDocument();
    expect(
      screen.getByText("La cerramos porque llevabas un tiempo sin actividad. Inicia sesión de nuevo para continuar donde ibas."),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Iniciar sesión" })).toBeInTheDocument();
  });

  it("Iniciar sesión cierra la ventana y un 401 posterior no la vuelve a abrir", () => {
    document.cookie = "flit_token=sesion-vigente; path=/";
    render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    fireEvent.click(screen.getByRole("button", { name: "Iniciar sesión" }));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(document.cookie).not.toContain("flit_token=sesion-vigente");
    expect(cerrarSesionHub).toHaveBeenCalledTimes(1);
    expect(push).not.toHaveBeenCalled();
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("un segundo aviso no abre otra ventana ni pide el hub otra vez", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReturnValue(false);
    render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT));
    });
    expect(reauthenticate).not.toHaveBeenCalled();
    expect(screen.getAllByRole("dialog")).toHaveLength(1);
  });

  it("en el login no tapa el formulario", () => {
    nav.pathname = "/login";
    render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("al llegar al login cierra la ventana que ya estaba abierta", () => {
    const { rerender } = render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    nav.pathname = "/login";
    rerender(<SessionExpiredListener />);
    expect(screen.queryByRole("dialog")).toBeNull();
  });
});
