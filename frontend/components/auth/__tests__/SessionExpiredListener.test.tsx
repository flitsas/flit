import { act, fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { SESSION_EXPIRED_EVENT } from "@/lib/auth/session";
import { SessionExpiredListener } from "../SessionExpiredListener";

const push = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push }),
  usePathname: () => "/admin/companies",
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
    fireEvent.click(screen.getByRole("button", { name: "Ir a iniciar sesión" }));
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
});

describe("SessionExpiredListener · cierre por inactividad (HU #14833)", () => {
  it("con motivo IDLE muestra el texto de inactividad sin intentar reconectar", () => {
    oidc.mockReturnValue(true);
    reauthenticate.mockReset();
    render(<SessionExpiredListener />);
    act(() => {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT, { detail: { reason: "IDLE" } }));
    });
    expect(reauthenticate).not.toHaveBeenCalled();
    expect(screen.getByText("Tu sesión expiró")).toBeInTheDocument();
    expect(
      screen.getByText("Por inactividad, tu sesión se cerró. Vuelve a iniciar sesión para continuar."),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ir a iniciar sesión" })).toBeInTheDocument();
  });
});
