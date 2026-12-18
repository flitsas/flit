import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/lib/api/types";

const apiFetch = vi.fn();
vi.mock("@/lib/api/client", () => ({ apiFetch: (...a: unknown[]) => apiFetch(...a) }));

import { sendHeartbeat } from "../send-heartbeat";

describe("sendHeartbeat", () => {
  beforeEach(() => apiFetch.mockReset());

  it("204 -> ok y llama al endpoint del latido por POST", async () => {
    apiFetch.mockResolvedValue(undefined);
    expect(await sendHeartbeat()).toBe("ok");
    expect(apiFetch).toHaveBeenCalledWith("/api/v1/me/session/heartbeat", { method: "POST" });
  });

  it("409 SESSION_ID_UNAVAILABLE (legacy) -> stop en silencio", async () => {
    apiFetch.mockRejectedValueOnce(new ApiError(409, "x", { code: "SESSION_ID_UNAVAILABLE" }));
    expect(await sendHeartbeat()).toBe("stop");
  });

  it.each([401, 403])("%i -> stop", async (status) => {
    apiFetch.mockRejectedValueOnce(new ApiError(status, "x"));
    expect(await sendHeartbeat()).toBe("stop");
  });

  it("5xx y red caída -> retry", async () => {
    apiFetch.mockRejectedValueOnce(new ApiError(503, "x"));
    expect(await sendHeartbeat()).toBe("retry");
    apiFetch.mockRejectedValueOnce(new TypeError("Failed to fetch"));
    expect(await sendHeartbeat()).toBe("retry");
  });
});
