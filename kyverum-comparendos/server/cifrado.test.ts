import { describe, expect, it } from "vitest";
import crypto from "node:crypto";
import { cifrar, cifradoConfigurado, descifrar, enmascarar } from "./cifrado";

process.env.PII_KEY = crypto.randomBytes(32).toString("base64");

describe("cifrado de datos personales", () => {
  it("cifra y descifra sin dejar el texto plano, con IV distinto cada vez", () => {
    expect(cifradoConfigurado()).toBe(true);
    const a = cifrar("79000111");
    const b = cifrar("79000111");
    expect(a.equals(b)).toBe(false); // IV por registro: dos cifrados del mismo valor difieren.
    expect(a.toString("utf8")).not.toContain("79000111");
    expect(descifrar(a)).toBe("79000111");
    expect(descifrar(b)).toBe("79000111");
    expect(descifrar(cifrar("Juan Pérez Ñandú"))).toBe("Juan Pérez Ñandú");
  });

  it("un valor manipulado no se descifra, y el nulo devuelve null", () => {
    const c = cifrar("12345");
    c[c.length - 1] ^= 0xff; // alterar el texto cifrado invalida el tag GCM.
    expect(() => descifrar(c)).toThrow();
    expect(descifrar(null)).toBeNull();
    expect(descifrar(Buffer.alloc(4))).toBeNull();
  });

  it("enmascara dejando ver solo los últimos dígitos", () => {
    expect(enmascarar("1012345678")).toBe("····5678");
    expect(enmascarar("12")).toBe("····");
  });
});
