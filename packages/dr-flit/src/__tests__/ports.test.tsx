import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { renderHook, waitFor } from "@testing-library/react";

import { createDrFlitHttpClient, DrFlitHttpError } from "../http";
import { createTurnosTransport, resolveDrFlitSession } from "../transport";
import { identityFromSuiteUser, roleFromSuiteUser } from "../identity";
import { useDrFlitVisibility } from "../visibility";

const fetchMock = vi.fn();
const json = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status }));

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("cliente HTTP propio", () => {
  it("arma la URL desde baseUrl y suma las cabeceras de la app", async () => {
    fetchMock.mockReturnValue(json({ ok: true }));
    const http = createDrFlitHttpClient({ baseUrl: "https://app.test/api/v1/", headers: () => ({ "X-Tenant-Id": "t1" }) });
    await http.request("/dr-flit/chat", { method: "POST", json: { a: 1 } });
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe("https://app.test/api/v1/dr-flit/chat");
    expect(init.headers).toEqual({ "X-Tenant-Id": "t1", "Content-Type": "application/json" });
    expect(init.body).toBe('{"a":1}');
  });

  it("un 401 es un error más (con su código), nunca un cierre de sesión", async () => {
    window.localStorage.setItem("flit:jwt", "token");
    const expired = vi.fn();
    window.addEventListener("flit:session-expired", expired);
    fetchMock.mockReturnValue(json({ code: "SESSION_EXPIRED", error: "Sesión vencida" }, 401));

    const err = await createDrFlitHttpClient({ baseUrl: "/api/v1" }).request<never>("/dr-flit/ui").catch((e: unknown) => e as DrFlitHttpError);

    expect(err).toBeInstanceOf(DrFlitHttpError);
    expect(err).toMatchObject({ status: 401, code: "SESSION_EXPIRED", message: "Sesión vencida" });
    expect(window.localStorage.getItem("flit:jwt")).toBe("token");
    expect(expired).not.toHaveBeenCalled();
    window.removeEventListener("flit:session-expired", expired);
    window.localStorage.removeItem("flit:jwt");
  });

  it("sin mensaje del backend, uno genérico que no filtra la ruta", async () => {
    fetchMock.mockReturnValue(Promise.resolve(new Response("<html>500</html>", { status: 500 })));
    const err = await createDrFlitHttpClient({ baseUrl: "/api/v1" }).request<never>("/dr-flit/chat").catch((e: unknown) => e as DrFlitHttpError);
    expect(err.message).toBe("No se pudo completar la solicitud. Inténtalo de nuevo.");
    expect(err.code).toBeNull();
  });
});

describe("sesión de asistente y transporte turnos (Feature C)", () => {
  const http = createDrFlitHttpClient({ baseUrl: "/api/v1" });
  const request = { product: "flotas" as const, capabilities: ["a", "b"] };

  it("404 → turnos con todas las capacidades pedidas", async () => {
    fetchMock.mockReturnValue(json({ error: "no" }, 404));
    expect(await resolveDrFlitSession(http, request)).toEqual({ mode: "turnos", capabilities: ["a", "b"], external: null, fallback: true });
  });

  it("el backend habilita un subconjunto (nunca algo que la app no registró)", async () => {
    fetchMock.mockReturnValue(json({ mode: "turnos", capabilities: ["b", "zzz"], external: null }));
    const session = await resolveDrFlitSession(http, request);
    expect(session.capabilities).toEqual(["b"]);
    expect(session.fallback).toBe(false);
  });

  it("modo externo (aún sin cliente) → turnos", async () => {
    fetchMock.mockReturnValue(json({ mode: "externo", capabilities: ["a"], external: { signedUrl: "x", expiresAt: "y" } }));
    expect(await resolveDrFlitSession(http, request)).toMatchObject({ mode: "turnos", external: null, fallback: true });
  });

  it("turnos envía mensaje, historial y routeScope vigente a /dr-flit/chat", async () => {
    fetchMock.mockReturnValue(json({ status: "ok" }));
    let scope = "/|a";
    const transport = createTurnosTransport(http, { routeScope: () => scope });
    scope = "/|b";
    await transport.send("hola", [{ role: "assistant", text: "saludo" }]);
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe("/api/v1/dr-flit/chat");
    expect(JSON.parse(init.body)).toEqual({ message: "hola", history: [{ role: "assistant", text: "saludo" }], routeScope: "/|b" });
    expect(transport.mode).toBe("turnos");
  });
});

describe("useDrFlitVisibility", () => {
  it("consulta /dr-flit/ui?producto= y devuelve uiEnabled", async () => {
    fetchMock.mockReturnValue(json({ uiEnabled: true }));
    const { result } = renderHook(() => useDrFlitVisibility("comparendos", { baseUrl: "/api/v1" }));
    await waitFor(() => expect(result.current).toBe(true));
    expect(fetchMock.mock.calls[0]![0]).toBe("/api/v1/dr-flit/ui?producto=comparendos");
  });

  it("sin sesión (enabled: false) no consulta", () => {
    const { result } = renderHook(() => useDrFlitVisibility("hub" as never, { baseUrl: "/api/v1" }, { enabled: false }));
    expect(fetchMock).not.toHaveBeenCalled();
    expect(result.current).toBe(false);
  });

  it("un error deja DR. FLIT apagado", async () => {
    fetchMock.mockReturnValue(json({}, 403));
    const { result } = renderHook(() => useDrFlitVisibility("iruc", { baseUrl: "/api/v1" }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(result.current).toBe(false);
  });
});

describe("identityFromSuiteUser", () => {
  const base = { email: "a@b.co", tenantId: "t1", tenantName: "Compañía", displayName: "Ana", roles: [] as string[], isSuperAdmin: false };

  it("precedencia superadmin > ot_admin > admin_company > gestor", () => {
    expect(roleFromSuiteUser({ ...base, isSuperAdmin: true, roles: ["AdminCompany"] })).toBe("superadmin");
    expect(roleFromSuiteUser({ ...base, roles: ["ot_admin", "AdminCompany"] })).toBe("ot_admin");
    expect(roleFromSuiteUser({ ...base, entityType: "TRANSIT_OFFICE" })).toBe("ot_admin");
    expect(roleFromSuiteUser({ ...base, roles: ["AdminCompany"] })).toBe("admin_company");
    expect(roleFromSuiteUser({ ...base, roles: ["Radicador"] })).toBe("gestor");
  });

  it("el SuperAdmin va sin compañía (el backend usa la del token)", () => {
    expect(identityFromSuiteUser("plataforma", { ...base, isSuperAdmin: true })).toEqual({
      product: "plataforma",
      role: "superadmin",
      tenantId: null,
      tenantName: null,
      displayName: "Ana",
      email: "a@b.co",
    });
    expect(identityFromSuiteUser("flotas", { ...base, displayName: "  " }).displayName).toBeNull();
  });
});

describe("loadManualOnce", () => {
  it("comparte una carga por puerto y, si falla, permite reintentar", async () => {
    const { loadManualOnce } = await import("../ports");
    const runtime = { search: () => [], getBySlug: () => null, homeHref: null };
    let calls = 0;
    const load = vi.fn(() => (++calls === 1 ? Promise.reject(new Error("chunk")) : Promise.resolve(runtime)));
    const port = { load, search: async () => [] };

    const first = await loadManualOnce(port).then(() => null, (e: Error) => e.message);
    expect(first).toBe("chunk");
    await Promise.resolve();
    await expect(Promise.all([loadManualOnce(port), loadManualOnce(port)])).resolves.toEqual([runtime, runtime]);
    expect(load).toHaveBeenCalledTimes(2);
  });
});

describe("useDrFlitVisibility con NEXT_PUBLIC_DR_FLIT_UI_ENABLED=true", () => {
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.resetModules();
  });

  it("queda encendido sin consultar al servidor", async () => {
    vi.stubEnv("NEXT_PUBLIC_DR_FLIT_UI_ENABLED", "true");
    vi.resetModules();
    const { useDrFlitVisibility: forced } = await import("../visibility");
    const { result } = renderHook(() => forced("tramites", { baseUrl: "/api/v1" }));
    expect(result.current).toBe(true);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
