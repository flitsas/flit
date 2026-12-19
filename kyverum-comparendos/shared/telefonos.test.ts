import { describe, expect, it } from "vitest";
import { enlaceTelefono, telefonos } from "./telefonos";

describe("telefonos", () => {
  it("separa cada número con su rótulo y deja solo sus cifras para llamar", () => {
    expect(telefonos("195; +57 (602) 885 6173; línea nacional 01 8000 222 195")).toEqual([
      { texto: "195", numero: "195" },
      { texto: "+57 (602) 885 6173", numero: "+576028856173" },
      { texto: "línea nacional 01 8000 222 195", numero: "018000222195" },
    ]);
  });

  it("no mezcla la extensión ni los números unidos con «y»", () => {
    expect(telefonos("(604) 831 5860 ext. 1013; WhatsApp 300 249 1094")).toEqual([
      { texto: "(604) 831 5860 ext. 1013", numero: "6048315860" },
      { texto: "WhatsApp 300 249 1094", numero: "3002491094" },
    ]);
    expect(telefonos("WhatsApp (+57) 323 488 8926 y (+57) 323 435 7070").map(item => item.numero)).toEqual(["+573234888926", "+573234357070"]);
    expect(telefonos("")).toEqual([]);
  });
  it("el enlace para llamar conserva la extensión después de una pausa", () => {
    expect(telefonos("(604) 831 5860 ext. 1013; 195; PBX 601 3820000 extensión 12").map(enlaceTelefono)).toEqual(["tel:6048315860,1013", "tel:195", "tel:6013820000,12"]);
  });
});
