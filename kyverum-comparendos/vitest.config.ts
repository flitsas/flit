import path from "node:path";
import { defineConfig } from "vitest/config";

export default defineConfig({
  resolve: { alias: { "@shared": path.resolve(import.meta.dirname, "shared") } },
  test: { include: ["server/**/*.test.ts", "shared/**/*.test.ts"], fileParallelism: false, testTimeout: 20000 },
});
