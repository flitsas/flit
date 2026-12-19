import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { libro } from "./xlsx";

describe("libro de Excel", () => {
  it("arma un zip válido con la hoja, sin convertir textos en fórmulas", () => {
    const data = libro("Comparendos & más", [{ titulo: "Número" }, { titulo: "Valor", dinero: true }], [["=SUMA(A1)", 1500], ["<b>Ñandú</b>", null]]);
    expect(data.subarray(0, 2).toString()).toBe("PK");
    const file = path.join(os.tmpdir(), `libro-${process.pid}.xlsx`);
    fs.writeFileSync(file, data);
    try {
      // El propio sistema valida la estructura y las sumas de comprobación.
      expect(execFileSync("unzip", ["-t", file]).toString()).toContain("No errors detected");
      const hoja = execFileSync("unzip", ["-p", file, "xl/worksheets/sheet1.xml"]).toString();
      expect(hoja).toContain('t="inlineStr"><is><t xml:space="preserve">=SUMA(A1)</t>');
      expect(hoja).toContain("&lt;b&gt;Ñandú&lt;/b&gt;");
      expect(hoja).toContain('<c r="B2" s="2"><v>1500</v></c>');
      expect(execFileSync("unzip", ["-p", file, "xl/workbook.xml"]).toString()).toContain('name="Comparendos &amp; más"');
    } finally { fs.rmSync(file, { force: true }); }
  });
});
