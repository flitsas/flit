// Ola muro-gestor (F#15070 · F#15071) — HU #15076 / #15077 / #15081 / #15082.
// Cliente del muro por canal: rutas por superficie (contrato-api.md §1 R1–R10), `thread` en todas las
// llamadas, parser de `code` (§0) y validación del parámetro `hilo` del enlace profundo (A-25, SP-24).
//
// Uso de ejemplo:
//   await procedureMessagesApi.listMessages("gestor", id, { thread: "gestor-plataforma" });
//   parseProcedureMessageThreadId(searchParams.get("hilo")) // → "gestor-plataforma" | null
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("../client", () => ({ getToken: () => "token-de-ejemplo" }));

const tenantHeaderMock = vi.fn(() => ({
  Authorization: "Bearer token-de-ejemplo",
  "X-Tenant-Id": "tenant-de-ejemplo",
}));

vi.mock("../tramites-client", () => ({
  tenantHeader: () => tenantHeaderMock(),
}));

import {
  parseProcedureMessageThreadId,
  procedureMessageErrorCode,
  procedureMessagesApi,
  ProcedureMessagesApiError,
} from "../procedure-messages";

const ID = "11111111-1111-1111-1111-111111111111";
const MSG = "22222222-2222-2222-2222-222222222222";

function okJson(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });
}

const fetchMock = vi.fn<typeof fetch>();

function ultimaLlamada(): { url: URL; init: RequestInit } {
  const [input, init] = fetchMock.mock.calls.at(-1) ?? [];
  return { url: new URL(String(input)), init: (init ?? {}) as RequestInit };
}

beforeEach(() => {
  fetchMock.mockReset();
  tenantHeaderMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("procedureMessagesApi — rutas por superficie (contrato §1)", () => {
  it("gestor (R1): GET /api/v1/tramites/instances/{id}/messages?thread=… con X-Tenant-Id", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ messages: [] }));
    await procedureMessagesApi.listMessages("gestor", ID, { thread: "gestor-organismo" });

    const { url, init } = ultimaLlamada();
    expect(url.pathname).toBe(`/api/v1/tramites/instances/${ID}/messages`);
    expect(url.searchParams.get("thread")).toBe("gestor-organismo");
    expect(url.searchParams.has("transitOfficeId")).toBe(false);
    const headers = new Headers(init.headers);
    expect(headers.get("Authorization")).toBe("Bearer token-de-ejemplo");
    expect(headers.get("X-Tenant-Id")).toBe("tenant-de-ejemplo");
    expect(init.method ?? "GET").toBe("GET");
  });

  it("cabeza de red (R4): GET /api/v1/tramites/network/instances/{id}/messages sin X-Tenant-Id", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ messages: [] }));
    await procedureMessagesApi.listMessages("red", ID, { thread: "gestor-plataforma" });

    const { url, init } = ultimaLlamada();
    expect(url.pathname).toBe(`/api/v1/tramites/network/instances/${ID}/messages`);
    expect(url.searchParams.get("thread")).toBe("gestor-plataforma");
    const headers = new Headers(init.headers);
    expect(headers.get("Authorization")).toBe("Bearer token-de-ejemplo");
    expect(headers.has("X-Tenant-Id")).toBe(false);
  });

  it("OT (R5): conserva transitOfficeId del hub y añade thread", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ messages: [] }));
    await procedureMessagesApi.listMessages("ot", ID, {
      thread: "gestor-organismo",
      transitOfficeId: "office-de-ejemplo",
    });

    const { url } = ultimaLlamada();
    expect(url.pathname).toBe(`/api/v1/admin/ot/client-procedures/${ID}/messages`);
    expect(url.searchParams.get("thread")).toBe("gestor-organismo");
    expect(url.searchParams.get("transitOfficeId")).toBe("office-de-ejemplo");
  });

  it("SuperAdmin (R9): POST con cuerpo { body } y thread en la query", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ id: MSG }, 201));
    await procedureMessagesApi.publishMessage("superadmin", ID, "Texto de ejemplo", {
      thread: "gestor-plataforma",
    });

    const { url, init } = ultimaLlamada();
    expect(url.pathname).toBe(`/api/v1/superadmin/tramites/instances/${ID}/messages`);
    expect(url.searchParams.get("thread")).toBe("gestor-plataforma");
    expect(init.method).toBe("POST");
    expect(JSON.parse(String(init.body))).toEqual({ body: "Texto de ejemplo" });
  });

  it("gestor (R3): PATCH /api/v1/tramites/instances/{id}/messages/{messageId}?thread=…", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ id: MSG }));
    await procedureMessagesApi.editMessage("gestor", ID, MSG, "Texto editado", {
      thread: "gestor-plataforma",
    });

    const { url, init } = ultimaLlamada();
    expect(url.pathname).toBe(`/api/v1/tramites/instances/${ID}/messages/${MSG}`);
    expect(url.searchParams.get("thread")).toBe("gestor-plataforma");
    expect(init.method).toBe("PATCH");
    expect(new Headers(init.headers).get("X-Tenant-Id")).toBe("tenant-de-ejemplo");
  });

  it("sin thread no añade query (el servidor usa el hilo por defecto de la ruta)", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ messages: [] }));
    await procedureMessagesApi.listMessages("superadmin", ID);
    expect(ultimaLlamada().url.search).toBe("");
  });
});

describe("procedureMessageErrorCode — parser de code (contrato §0)", () => {
  it("usa body.code cuando viene", () => {
    expect(procedureMessageErrorCode({ code: "organismo_no_asignado", error: "texto" })).toBe(
      "organismo_no_asignado",
    );
  });

  it("acepta { error: '<code>' } de los filtros existentes", () => {
    expect(procedureMessageErrorCode({ error: "network_write_forbidden" })).toBe(
      "network_write_forbidden",
    );
  });

  it("no toma como código un error en texto libre", () => {
    expect(procedureMessageErrorCode({ error: "transitOfficeId no existe en el catálogo OT." })).toBeNull();
    expect(procedureMessageErrorCode(null)).toBeNull();
  });

  it("429 sin cuerpo ⇒ ProcedureMessagesApiError con status 429 y code null", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 429 }));
    const err = await procedureMessagesApi
      .publishMessage("gestor", ID, "x", { thread: "gestor-organismo" })
      .catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ProcedureMessagesApiError);
    expect((err as ProcedureMessagesApiError).status).toBe(429);
    expect((err as ProcedureMessagesApiError).code).toBeNull();
  });

  it("403 { error: 'network_write_forbidden' } ⇒ code leído", async () => {
    fetchMock.mockResolvedValueOnce(okJson({ error: "network_write_forbidden" }, 403));
    const err = (await procedureMessagesApi
      .editMessage("gestor", ID, MSG, "x", { thread: "gestor-organismo" })
      .catch((e: unknown) => e)) as ProcedureMessagesApiError;
    expect(err.status).toBe(403);
    expect(err.code).toBe("network_write_forbidden");
  });
});

describe("parseProcedureMessageThreadId — parámetro hilo (A-25, SP-24)", () => {
  it("acepta los tres hilos del enum tal cual", () => {
    expect(parseProcedureMessageThreadId("organismo-plataforma")).toBe("organismo-plataforma");
    expect(parseProcedureMessageThreadId("gestor-organismo")).toBe("gestor-organismo");
    expect(parseProcedureMessageThreadId("gestor-plataforma")).toBe("gestor-plataforma");
  });

  it("compara exacto: sin trim, sin mayúsculas, sin valores ajenos", () => {
    expect(parseProcedureMessageThreadId(" gestor-organismo")).toBeNull();
    expect(parseProcedureMessageThreadId("GESTOR-PLATAFORMA")).toBeNull();
    expect(parseProcedureMessageThreadId("otro")).toBeNull();
    expect(parseProcedureMessageThreadId("")).toBeNull();
    expect(parseProcedureMessageThreadId(null)).toBeNull();
    expect(parseProcedureMessageThreadId(undefined)).toBeNull();
  });
});
