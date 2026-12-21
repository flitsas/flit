import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { render, renderHook, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { useDrFlitVisibility } from "@flit/dr-flit/visibility";
import { clearDrFlitSession } from "@flit/dr-flit/session-store";
import { TramitesDrFlit } from "@/components/dr-flit/TramitesDrFlit";
import { TOKEN_STORAGE_KEY } from "@/lib/auth/jwt";
import { SESSION_EXPIRED_EVENT } from "@/lib/auth/session";
import { tramitesDrFlitHttp } from "../http";

/**
 * Contrato §1.6 (Épica #14791) — un 401 de `/dr-flit` NUNCA cierra la sesión del usuario: el cliente propio de
 * DR. FLIT no borra el token ni emite «sesión expirada», aunque el backend responda `SESSION_EXPIRED` (eso sí lo
 * hace `apiFetch`, que por eso dejó de usarse para DR. FLIT).
 */
const TOKEN = "header.payload.firma";
const fetch401 = vi.fn<typeof fetch>(() =>
  Promise.resolve(new Response(JSON.stringify({ code: "SESSION_EXPIRED", reason: "expired" }), { status: 401 })),
);

describe("DR. FLIT en Trámites — un 401 no cierra la sesión", () => {
  const expired = vi.fn();

  beforeEach(() => {
    window.localStorage.setItem(TOKEN_STORAGE_KEY, TOKEN);
    window.addEventListener(SESSION_EXPIRED_EVENT, expired);
    vi.stubGlobal("fetch", fetch401);
    vi.stubGlobal("open", vi.fn());
    fetch401.mockClear();
    expired.mockClear();
    clearDrFlitSession();
  });

  afterEach(() => {
    window.removeEventListener(SESSION_EXPIRED_EVENT, expired);
    window.localStorage.removeItem(TOKEN_STORAGE_KEY);
    vi.unstubAllGlobals();
    clearDrFlitSession();
  });

  it("visibilidad: el 401 deja DR. FLIT apagado, con el token intacto y sin aviso de sesión", async () => {
    const { result } = renderHook(() => useDrFlitVisibility("tramites", tramitesDrFlitHttp()));

    await waitFor(() => expect(fetch401).toHaveBeenCalled());
    expect(String(fetch401.mock.calls[0]![0])).toContain("/api/v1/dr-flit/ui?producto=tramites");
    // Lleva el token de Trámites para que el backend sepa quién pregunta.
    expect((fetch401.mock.calls[0]![1] as RequestInit).headers).toMatchObject({ Authorization: `Bearer ${TOKEN}` });
    await Promise.resolve();
    expect(result.current).toBe(false);
    expect(window.localStorage.getItem(TOKEN_STORAGE_KEY)).toBe(TOKEN);
    expect(expired).not.toHaveBeenCalled();
  });

  it("chat: con 401 en consentimiento, sesión y chat el panel responde con el manual y la sesión sigue", async () => {
    const user = userEvent.setup();
    render(<TramitesDrFlit displayName="Ana" email={null} />);
    await user.click(screen.getByRole("button", { name: "Abrir DR. FLIT" }));
    await screen.findByRole("dialog", { name: /DR\. FLIT/ });
    await user.type(screen.getByRole("textbox"), "cómo creo un trámite{enter}");
    // Sin consentimiento conocido se pide la autorización; aceptar también da 401 y se muestra el motivo.
    await user.click(await screen.findByRole("button", { name: /Acepto/ }));

    await waitFor(() => expect(fetch401.mock.calls.length).toBeGreaterThanOrEqual(3));
    expect(window.localStorage.getItem(TOKEN_STORAGE_KEY)).toBe(TOKEN);
    expect(expired).not.toHaveBeenCalled();
    expect(screen.getByRole("dialog", { name: /DR\. FLIT/ })).toBeInTheDocument();
  });
});
