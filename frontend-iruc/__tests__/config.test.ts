import { describe, expect, it } from "vitest";
import { irucConfig } from "@/lib/config.server";

describe("irucConfig", () => {
  it("usa los valores por defecto y quita la barra final", () => {
    const c = irucConfig({ CORE_API_ORIGIN: "http://gateway:4002/" } as unknown as NodeJS.ProcessEnv);
    expect(c.apiOrigin).toBe("http://gateway:4002");
    expect(c.hubUrl).toBe("http://127.0.0.1:4022");
    expect(c.internalApiKey).toBeUndefined();
  });
});
