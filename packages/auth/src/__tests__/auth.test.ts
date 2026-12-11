import { afterEach, describe, expect, it, vi } from "vitest";
import { chunkedCookies, parseCookies, readChunked, sessionCookie, txCookie } from "../cookies";
import { base64UrlEncode, pkceChallenge, seal, unseal } from "../crypto";
import { createApiProxy } from "../proxy";
import { createAuthRoutes, safeReturnTo } from "../routes";
import { sessionUser } from "../claims";
import type { AuthConfig } from "../config";
import { forgetNetworkHubs } from "../network";
import { forgetRenewals, pack, unsealSession } from "../store";
import type { StoredSession } from "../types";

// A-09 (HU del Feature #12887) — @flit/auth: login OIDC con PKCE, sesión cifrada en cookie HttpOnly sin Domain y
// proxy a la API con el Bearer de la sesión.

const config: AuthConfig = {
  productCode: "tramites",
  hubUrl: "https://dev.flitsas.online",
  oidcInternalUrl: "http://gateway:4002",
  apiOrigin: "http://gateway:4002",
  sessionSecret: "s".repeat(40),
  internalApiKey: "clave",
  appUrl: undefined,
};
const routes = createAuthRoutes({ productCode: "tramites", config: () => config });
const APP = "https://dev.tramites.flitsas.online";
const SESSION = sessionCookie("tramites");

afterEach(() => {
  vi.unstubAllGlobals();
  forgetRenewals();
});

function jwt(claims: Record<string, unknown>): string {
  const enc = (o: unknown) => base64UrlEncode(new TextEncoder().encode(JSON.stringify(o)));
  return `${enc({ alg: "RS256" })}.${enc(claims)}.firma`;
}

function cookieHeader(setCookies: string[]): string {
  return setCookies.map((c) => c.split(";")[0]).filter((c) => !c.endsWith("=")).join("; ");
}

async function sessionCookieHeader(session: StoredSession): Promise<string> {
  return cookieHeader(chunkedCookies(SESSION, await seal(pack(session), config.sessionSecret), { secure: true, maxAgeSeconds: 60 }));
}

const now = () => Math.floor(Date.now() / 1000);

describe("cifrado y cookies", () => {
  it("lo cifrado solo se abre con el mismo secreto", async () => {
    const sealed = await seal({ a: 1 }, config.sessionSecret);
    expect(await unseal(sealed, config.sessionSecret)).toEqual({ a: 1 });
    expect(await unseal(sealed, "otro-secreto-de-al-menos-32-caracteres!!")).toBeNull();
    expect(await unseal(sealed.slice(0, -2) + "AA", config.sessionSecret)).toBeNull();
  });

  it("comprimida, la sesión de un SuperAdmin con 150 permisos cabe en una sola cookie", async () => {
    const permissions = Array.from({ length: 150 }, (_, i) => `tramites.modulo${i % 30}.accion${i % 6}`);
    const accessToken = jwt({ sub: "0192f4c1-0000-7000-8000-000000000001", aud: "tramites", permissions, roles: [{ id: "x", code: "SuperAdmin" }], exp: now() + 900 });
    const session = { accessToken, refreshToken: "r".repeat(43), expiresAt: now() + 900 };
    const sealed = await seal(pack(session), config.sessionSecret);

    expect(await unsealSession(sealed, config.sessionSecret)).toEqual(session);

    expect(accessToken.length).toBeGreaterThan(4500);
    expect(sealed.length).toBeLessThan(2000);
  });

  it("una sesión grande se parte en trozos y se vuelve a unir", () => {
    const value = "x".repeat(9000);
    const headers = chunkedCookies(SESSION, value, { secure: true, maxAgeSeconds: 60 });
    expect(readChunked(parseCookies(cookieHeader(headers)), SESSION)).toBe(value);
  });

  it("una sesión de Super Admin (token con todos los permisos, ~25 KB cifrados) cabe y se vuelve a unir", () => {
    const value = "y".repeat(25000);
    const headers = chunkedCookies(SESSION, value, { secure: true, maxAgeSeconds: 60 });
    expect(readChunked(parseCookies(cookieHeader(headers)), SESSION)).toBe(value);
  });

  it("ninguna cookie lleva Domain y todas son HttpOnly y SameSite=Lax", () => {
    for (const header of chunkedCookies(SESSION, "x".repeat(5000), { secure: true, maxAgeSeconds: 60 })) {
      expect(header.toLowerCase()).not.toContain("domain=");
      expect(header).toContain("HttpOnly");
      expect(header).toContain("SameSite=Lax");
    }
  });

  it("solo acepta retornos relativos de la misma app", () => {
    expect(safeReturnTo("/tramites?x=1")).toBe("/tramites?x=1");
    expect(safeReturnTo("https://evil.example")).toBe("/");
    expect(safeReturnTo("//evil.example")).toBe("/");
    expect(safeReturnTo(null)).toBe("/");
  });
});

describe("login y callback", () => {
  it("login lleva al authorize del hub con PKCE y guarda la transacción cifrada", async () => {
    const response = await routes.login(new Request(`${APP}/auth/login?returnTo=%2Ftramites`));

    expect(response.status).toBe(302);
    const location = new URL(response.headers.get("location")!);
    expect(location.origin + location.pathname).toBe("https://dev.flitsas.online/connect/authorize");
    expect(location.searchParams.get("client_id")).toBe("tramites");
    expect(location.searchParams.get("redirect_uri")).toBe(`${APP}/auth/callback`);
    expect(location.searchParams.get("code_challenge_method")).toBe("S256");
    const tx = response.headers.getSetCookie().find((c) => c.startsWith(`${txCookie("tramites")}=`))!;
    expect(tx).toContain("HttpOnly");
    expect(tx.toLowerCase()).not.toContain("domain=");
  });

  it("callback canjea el código con el verificador, abre la sesión y vuelve a donde estaba", async () => {
    const login = await routes.login(new Request(`${APP}/auth/login?returnTo=%2Ftramites`));
    const state = new URL(login.headers.get("location")!).searchParams.get("state")!;
    const challenge = new URL(login.headers.get("location")!).searchParams.get("code_challenge")!;
    const accessToken = jwt({ sub: "u1", aud: "tramites", exp: now() + 900 });
    const fetchMock = vi.fn().mockResolvedValue(Response.json({ access_token: accessToken, refresh_token: "r1", expires_in: 900 }));
    vi.stubGlobal("fetch", fetchMock);

    const response = await routes.callback(new Request(`${APP}/auth/callback?code=c1&state=${state}`, {
      headers: { cookie: cookieHeader(login.headers.getSetCookie()) },
    }));

    expect(response.status).toBe(302);
    expect(response.headers.get("location")).toBe("/tramites");
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("http://gateway:4002/connect/token");
    const form = new URLSearchParams(init.body as string);
    expect(form.get("code")).toBe("c1");
    expect(await pkceChallenge(form.get("code_verifier")!)).toBe(challenge);
    expect((init.headers as Record<string, string>)["x-flit-domain"]).toBe("dev.flitsas.online");

    const session = await unsealSession(readChunked(parseCookies(cookieHeader(response.headers.getSetCookie())), SESSION)!, config.sessionSecret);
    expect(session).toMatchObject({ accessToken, refreshToken: "r1" });
  });

  it("un callback con state ajeno no abre sesión", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);

    const response = await routes.callback(new Request(`${APP}/auth/callback?code=c1&state=otro`));

    expect(response.headers.get("location")).toBe("/auth/login");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("si el hub niega el acceso, va a la página de error con el código", async () => {
    const login = await routes.login(new Request(`${APP}/auth/login`));
    const state = new URL(login.headers.get("location")!).searchParams.get("state")!;

    const response = await routes.callback(new Request(`${APP}/auth/callback?error=access_denied&error_description=PRODUCT_ROLE_REQUIRED&state=${state}`, {
      headers: { cookie: cookieHeader(login.headers.getSetCookie()) },
    }));

    expect(response.headers.get("location")).toBe("/403?code=PRODUCT_ROLE_REQUIRED");
  });

  // Simulador de la suite: quien ya inició sesión en el hub (por ejemplo, al entrar a Trámites) no ve la portada.
  it("con prompt=none pide al hub un inicio silencioso; si no hay sesión, vuelve con sso=0 y sin error", async () => {
    const login = await routes.login(new Request(`${APP}/auth/login?prompt=none&returnTo=%2F%3Finicio%3D1`));
    const location = new URL(login.headers.get("location")!);
    expect(location.searchParams.get("prompt")).toBe("none");

    const response = await routes.callback(new Request(`${APP}/auth/callback?error=login_required&state=${location.searchParams.get("state")}`, {
      headers: { cookie: cookieHeader(login.headers.getSetCookie()) },
    }));

    expect(response.headers.get("location")).toBe("/?inicio=1&sso=0");
    expect(response.headers.getSetCookie().find((c) => c.startsWith(`${SESSION}=`))).toContain("Max-Age=0");
  });

  it("un login normal no pide inicio silencioso", async () => {
    const login = await routes.login(new Request(`${APP}/auth/login`));
    expect(new URL(login.headers.get("location")!).searchParams.has("prompt")).toBe(false);
  });
});

describe("renovación y proxy", () => {
  it("el proxy pone el Bearer de la sesión y descarta la cookie y los sellos del navegador", async () => {
    const accessToken = jwt({ sub: "u1", exp: now() + 900 });
    const fetchMock = vi.fn().mockResolvedValue(Response.json({ ok: true }));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/tramites?x=1`, {
      headers: { host: "dev.tramites.flitsas.online", cookie: await sessionCookieHeader({ accessToken, refreshToken: "r1", expiresAt: now() + 900 }), "x-flit-domain": "otra-red.com", authorization: "Bearer robado" },
    }), ["tramites"]);

    expect(response.status).toBe(200);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("http://gateway:4002/api/v1/tramites?x=1");
    const headers = init.headers as Headers;
    expect(headers.get("authorization")).toBe(`Bearer ${accessToken}`);
    expect(headers.get("x-flit-domain")).toBe("dev.tramites.flitsas.online");
    expect(headers.has("cookie")).toBe(false);
  });

  // GDC punto 10: 100 MB de archivos + 1 MB de sobre, igual que el gateway y core-comparendos.
  it("reenvía un cuerpo dentro del tope y corta con 413 sin llamar a la API por encima", async () => {
    const fetchMock = vi.fn().mockResolvedValue(Response.json({ ok: true }));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "comparendos", config: () => config, maxBodyBytes: 1024 });
    const cookie = await sessionCookieHeader({ accessToken: jwt({ exp: now() + 900 }), refreshToken: "r1", expiresAt: now() + 900 });
    const post = (bytes: number) => proxy(new Request(`${APP}/api/v1/comparendos/ocr/paquetes`, {
      method: "POST", body: new Uint8Array(bytes), headers: { host: "dev.comparendos.flitsas.online", cookie, "content-length": String(bytes) },
    }), ["comparendos", "ocr", "paquetes"]);

    expect((await post(1024)).status).toBe(200);
    expect(((fetchMock.mock.calls[0] as [string, RequestInit])[1].body as ArrayBuffer).byteLength).toBe(1024);

    const grande = await post(1025);
    expect(grande.status).toBe(413);
    expect(await grande.json()).toMatchObject({ code: "PAQUETE_DEMASIADO_GRANDE" });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("si la API rechaza el token (sesión cerrada en otro producto), borra la sesión de esta app", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(Response.json({ code: "SESSION_EXPIRED" }, { status: 401 })));
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/x`, {
      headers: { host: "dev.tramites.flitsas.online", cookie: await sessionCookieHeader({ accessToken: jwt({ exp: now() + 900 }), refreshToken: "r1", expiresAt: now() + 900 }) },
    }), ["x"]);

    expect(response.status).toBe(401);
    const cleared = response.headers.getSetCookie().find((c) => c.startsWith(`${SESSION}=`));
    expect(cleared).toContain("Max-Age=0");
  });

  it("con el token por vencer lo renueva, lo usa y guarda la sesión nueva", async () => {
    const renewed = jwt({ sub: "u1", exp: now() + 900 });
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(Response.json({ access_token: renewed, refresh_token: "r2", expires_in: 900 }))
      .mockResolvedValueOnce(Response.json({ ok: true }));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/x`, {
      headers: { host: "dev.tramites.flitsas.online", cookie: await sessionCookieHeader({ accessToken: jwt({ exp: now() + 10 }), refreshToken: "r1", expiresAt: now() + 10 }) },
    }), ["x"]);

    expect(new URLSearchParams(fetchMock.mock.calls[0][1].body as string).get("refresh_token")).toBe("r1");
    expect((fetchMock.mock.calls[1][1].headers as Headers).get("authorization")).toBe(`Bearer ${renewed}`);
    const stored = await unsealSession(readChunked(parseCookies(cookieHeader(response.headers.getSetCookie())), SESSION)!, config.sessionSecret);
    expect(stored?.refreshToken).toBe("r2");
  });

  it("varias llamadas simultáneas con el token por vencer renuevan UNA sola vez (reusar el refresh revoca la sesión)", async () => {
    const renewed = jwt({ sub: "u1", exp: now() + 900 });
    const fetchMock = vi.fn((url: string) =>
      Promise.resolve(url.endsWith("/connect/token") ? Response.json({ access_token: renewed, refresh_token: "r2", expires_in: 900 }) : Response.json({ ok: true })),
    );
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });
    const cookie = await sessionCookieHeader({ accessToken: jwt({ exp: now() + 10 }), refreshToken: "r1", expiresAt: now() + 10 });
    const call = () => proxy(new Request(`${APP}/api/v1/x`, { headers: { host: "dev.tramites.flitsas.online", cookie } }), ["x"]);

    const responses = await Promise.all([call(), call(), call()]);
    // Una que sale después, todavía con la cookie vieja, tampoco vuelve a usar r1.
    responses.push(await call());

    expect(fetchMock.mock.calls.filter(([url]) => url.endsWith("/connect/token"))).toHaveLength(1);
    for (const response of responses) {
      expect(response.status).toBe(200);
      const stored = await unsealSession(readChunked(parseCookies(cookieHeader(response.headers.getSetCookie())), SESSION)!, config.sessionSecret);
      expect(stored?.refreshToken).toBe("r2");
    }
  });

  it("una renovación fallida no se recuerda: la siguiente vuelve a preguntar", async () => {
    const fetchMock = vi.fn().mockResolvedValue(Response.json({ error: "server_error" }, { status: 503 }));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });
    const cookie = await sessionCookieHeader({ accessToken: jwt({}), refreshToken: "r9", expiresAt: now() - 5 });
    const call = () => proxy(new Request(`${APP}/api/v1/x`, { headers: { host: "dev.tramites.flitsas.online", cookie } }), ["x"]);

    await call();
    await call();

    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("si el refresh ya no sirve, borra la sesión y responde SESSION_EXPIRED", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(Response.json({ error: "invalid_grant", error_description: "PRODUCT_ROLE_REQUIRED" }, { status: 400 })));
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/x`, {
      headers: { host: "dev.tramites.flitsas.online", cookie: await sessionCookieHeader({ accessToken: jwt({}), refreshToken: "r1", expiresAt: now() - 5 }) },
    }), ["x"]);

    expect(response.status).toBe(401);
    expect(await response.json()).toMatchObject({ code: "SESSION_EXPIRED" });
    expect(response.headers.getSetCookie().some((c) => c.startsWith(`${SESSION}=;`) && c.includes("Max-Age=0"))).toBe(true);
  });

  // HU #13004 — front-channel logout: la página de cierre del hub abre esta ruta y la app borra su sesión.
  it("frontchannel-logout borra la sesión de la app y se deja cargar dentro del hub", async () => {
    const response = await routes.frontchannelLogout(new Request(`${APP}/auth/frontchannel-logout`, {
      headers: { host: "dev.tramites.flitsas.online", "sec-fetch-site": "same-site", cookie: await sessionCookieHeader({ accessToken: jwt({}), refreshToken: "r1", expiresAt: now() + 900 }) },
    }));

    expect(response.status).toBe(200);
    expect(response.headers.getSetCookie().some((c) => c.startsWith(`${SESSION}=;`) && c.includes("Max-Age=0"))).toBe(true);
    expect(response.headers.get("cache-control")).toBe("no-store");
    expect(response.headers.get("content-security-policy")).toContain("frame-ancestors *");
  });

  it("frontchannel-logout desde otro sitio no borra nada (otra web no puede cerrar la sesión)", async () => {
    const response = await routes.frontchannelLogout(new Request(`${APP}/auth/frontchannel-logout`, {
      headers: { host: "dev.tramites.flitsas.online", "sec-fetch-site": "cross-site" },
    }));

    expect(response.status).toBe(403);
    expect(response.headers.getSetCookie()).toEqual([]);
  });

  it("sin sesión el proxy no llama a la API", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/x`), ["x"]);

    expect(response.status).toBe(401);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("claims", () => {
  it("/auth/claims devuelve el token sin firma, que no sirve como credencial", async () => {
    const accessToken = jwt({ sub: "u1", permissions: ["a"], exp: now() + 900 });
    const response = await routes.claims(new Request(`${APP}/auth/claims`, {
      headers: { cookie: await sessionCookieHeader({ accessToken, refreshToken: "r1", expiresAt: now() + 900 }) },
    }));

    const { claimsToken } = (await response.json()) as { claimsToken: string };
    expect(claimsToken).toBe(accessToken.slice(0, accessToken.lastIndexOf(".") + 1));
    expect(claimsToken.endsWith(".")).toBe(true);
  });
});

describe("proxy anónimo", () => {
  it("con allowAnonymous reenvía sin Bearer cuando no hay sesión", async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 202 }));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "plataforma", allowAnonymous: true, config: () => config });

    const response = await proxy(new Request(`${APP}/api/v1/auth/forgot-password`, { method: "POST", body: "{}", headers: { host: "dev.flitsas.online" } }), ["auth", "forgot-password"]);

    expect(response.status).toBe(202);
    expect((fetchMock.mock.calls[0][1].headers as Headers).has("authorization")).toBe(false);
  });
});

describe("SessionUser", () => {
  it("sale de los claims del token del producto, con la regla multi-rol del SuperAdmin", () => {
    const user = sessionUser(jwt({
      sub: "u1", email: "a@b.co", aud: "tramites", dom: "flit", tenant_id: "t1", tenant_name: "Empresa", company_nit: "900",
      tenant_type: "RENTING", entity_type: "COMPANY", is_group_parent: false, exp: 123,
      roles: [{ id: "r1", code: "Radicador" }, { id: "r2", code: "SuperAdmin" }], role: ["Radicador", "SuperAdmin"], permissions: ["tramites.read"],
    }));

    expect(user).toMatchObject({ id: "u1", product: "tramites", domain: "flit", permissions: ["tramites.read"], isSuperAdmin: true, expiresAt: 123 });
    expect(user.tenant).toEqual({ id: "t1", name: "Empresa", nit: "900", type: "RENTING", entityType: "COMPANY", parentId: null, isGroupParent: false });
  });
});

// Marca Blanca con la suite: en el dominio de una red el emisor es el hub de ESA red. Por el de FLIT el servidor rechaza
// el retorno («El redirect_uri no es válido para este cliente») y al usuario de la red le responde NETWORK_DOMAIN_REQUIRED.
describe("dominios de red", () => {
  const RED = "https://tramites.cliente.com";
  const HUB_RED = "https://marca.cliente.com";
  const networkConfig: AuthConfig = { ...config, networkDomains: true };
  const networkRoutes = createAuthRoutes({ productCode: "tramites", config: () => networkConfig });

  afterEach(() => forgetNetworkHubs());

  function lookup(hubUrl: unknown, status = 200) {
    return vi.fn((url: string) =>
      Promise.resolve(url.endsWith("/api/v1/public/network") ? Response.json({ hubUrl }, { status }) : Response.json({ ok: true })));
  }

  it("el login va al authorize del hub de la red y vuelve al dominio de la red", async () => {
    const fetchMock = lookup(HUB_RED);
    vi.stubGlobal("fetch", fetchMock);

    const response = await networkRoutes.login(new Request(`${RED}/auth/login`));

    const location = new URL(response.headers.get("location")!);
    expect(location.origin + location.pathname).toBe(`${HUB_RED}/connect/authorize`);
    expect(location.searchParams.get("redirect_uri")).toBe(`${RED}/auth/callback`);
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe("http://gateway:4002/api/v1/public/network");
    expect(init.headers).toMatchObject({ "x-flit-domain": "tramites.cliente.com", "x-internal-key": "clave" });
  });

  it("el canje del código se sella con el host del hub de la red (mismo emisor del authorize)", async () => {
    vi.stubGlobal("fetch", lookup(HUB_RED));
    const login = await networkRoutes.login(new Request(`${RED}/auth/login`));
    const state = new URL(login.headers.get("location")!).searchParams.get("state")!;
    const fetchMock = vi.fn().mockResolvedValue(Response.json({ access_token: jwt({ sub: "u1", exp: now() + 900 }), refresh_token: "r1", expires_in: 900 }));
    vi.stubGlobal("fetch", fetchMock);

    const response = await networkRoutes.callback(new Request(`${RED}/auth/callback?code=c1&state=${state}`, {
      headers: { cookie: cookieHeader(login.headers.getSetCookie()) },
    }));

    expect(response.headers.get("location")).toBe("/");
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe("http://gateway:4002/connect/token");
    expect((init.headers as Record<string, string>)["x-flit-domain"]).toBe("marca.cliente.com");
  });

  it("la renovación también va al hub de la red", async () => {
    const fetchMock = vi.fn((url: string) => Promise.resolve(url.endsWith("/api/v1/public/network")
      ? Response.json({ hubUrl: HUB_RED })
      : url.endsWith("/connect/token")
        ? Response.json({ access_token: jwt({ exp: now() + 900 }), refresh_token: "r2", expires_in: 900 })
        : Response.json({ ok: true })));
    vi.stubGlobal("fetch", fetchMock);
    const proxy = createApiProxy({ productCode: "tramites", config: () => networkConfig });

    await proxy(new Request(`${RED}/api/v1/x`, {
      headers: { host: "tramites.cliente.com", cookie: await sessionCookieHeader({ accessToken: jwt({ exp: now() + 10 }), refreshToken: "r1", expiresAt: now() + 10 }) },
    }), ["x"]);

    const token = fetchMock.mock.calls.find(([url]) => url.endsWith("/connect/token")) as unknown as [string, RequestInit];
    expect((token[1].headers as Record<string, string>)["x-flit-domain"]).toBe("marca.cliente.com");
  });

  it("recuerda el hub de cada dominio: el segundo login no vuelve a preguntar", async () => {
    const fetchMock = lookup(HUB_RED);
    vi.stubGlobal("fetch", fetchMock);

    await networkRoutes.login(new Request(`${RED}/auth/login`));
    await networkRoutes.login(new Request(`${RED}/auth/login`));

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("fuera de una red, si la API falla o responde algo que no es https, sigue el hub de FLIT", async () => {
    for (const [hubUrl, status] of [[null, 200], [HUB_RED, 503], ["http://marca.cliente.com", 200], ["javascript:alert(1)", 200]] as const) {
      forgetNetworkHubs();
      vi.stubGlobal("fetch", lookup(hubUrl, status));
      const response = await networkRoutes.login(new Request(`${RED}/auth/login`));
      expect(new URL(response.headers.get("location")!).origin).toBe("https://dev.flitsas.online");
    }
  });

  it("un fallo de la API no se recuerda", async () => {
    vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new Error("ECONNREFUSED")));
    await networkRoutes.login(new Request(`${RED}/auth/login`));
    vi.stubGlobal("fetch", lookup(HUB_RED));

    const response = await networkRoutes.login(new Request(`${RED}/auth/login`));

    expect(new URL(response.headers.get("location")!).origin).toBe(HUB_RED);
  });

  it("en el host del hub de FLIT o con la bandera apagada no pregunta", async () => {
    const fetchMock = lookup(HUB_RED);
    vi.stubGlobal("fetch", fetchMock);

    await createAuthRoutes({ productCode: "plataforma", config: () => networkConfig }).login(new Request("https://dev.flitsas.online/auth/login"));
    await routes.login(new Request(`${RED}/auth/login`));

    expect(fetchMock).not.toHaveBeenCalled();
  });
});
