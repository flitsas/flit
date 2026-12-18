import { describe, expect, it } from "vitest";
import { alternarFrente } from "@/lib/alertas/api";

describe("alternarFrente", () => {
  it("agrega y quita frentes, pero nunca deja la lista vacía", () => {
    expect(alternarFrente(["soat"], "rtm")).toEqual(["soat", "rtm"]);
    expect(alternarFrente(["soat", "rtm"], "soat")).toEqual(["rtm"]);
    expect(alternarFrente(["soat"], "soat")).toEqual(["soat"]);
  });
});
