import { describe, expect, it } from "vitest";
import { cambioCanal, erroresCanal, normalizarCanal, repartirCorreos } from "@/lib/canalOrganismo";
import type { DatosCanalOrganismo } from "@/lib/cartasDp";

const datos = (x: Partial<DatosCanalOrganismo> = {}): DatosCanalOrganismo => ({
  canal: "Correo", correos: [{ correo: "peticiones@ejemplo.test", uso: "Peticiones" }], enlacePortal: null, instrucciones: null, sitioOficial: null, nombreOficial: null, direccion: null, comprobado: false, ...x,
});

describe("canal de un organismo", () => {
  it("destinatarios: los de peticiones; los demás en copia, hasta seis, y sin repetir", () => {
    const correos = [
      { correo: "judicial@ejemplo.test", uso: "NotificacionesJudiciales" },
      { correo: "A@ejemplo.test", uso: "Peticiones" },
      { correo: "b@ejemplo.test", uso: "PeticionesTransito" },
      ...Array.from({ length: 6 }, (_, i) => ({ correo: `c${i}@ejemplo.test`, uso: "Comparendos" })),
      { correo: " ", uso: "Peticiones" },
    ];
    const r = repartirCorreos(correos);
    expect(r.destino).toEqual(["a@ejemplo.test", "b@ejemplo.test"]);
    expect(r.copia).toHaveLength(6);
    expect(r.sobran).toBe(1);
    expect(repartirCorreos([correos[0]]).destino).toEqual([]);
  });

  it("un correo con dos usos recibe la carta si uno es de peticiones, en cualquier orden, y no va además en copia", () => {
    const pqr = { correo: "pqr@ejemplo.test", uso: "Peticiones" };
    const tambien = { correo: "PQR@ejemplo.test", uso: "NotificacionesJudiciales" };
    for (const correos of [[pqr, tambien], [tambien, pqr]]) expect(repartirCorreos(correos)).toMatchObject({ destino: ["pqr@ejemplo.test"], copia: [], sobran: 0 });
  });

  it("viaja limpio: sin espacios, en minúscula y sin renglones vacíos", () => {
    const d = normalizarCanal(datos({ correos: [{ correo: " Uno@Ejemplo.test ", uso: "Peticiones" }, { correo: "", uso: "Peticiones" }], instrucciones: "  ", direccion: " Calle 1 " }));
    expect(d.correos).toEqual([{ correo: "uno@ejemplo.test", uso: "Peticiones" }]);
    expect(d.instrucciones).toBeNull();
    expect(d.direccion).toBe("Calle 1");
  });

  it("dice qué correo está mal, cuál se repite y qué falta en un portal", () => {
    expect(erroresCanal(datos())).toEqual([]);
    expect(erroresCanal(datos({ correos: [{ correo: "sin-arroba", uso: "Peticiones" }] }))[0]).toContain("sin-arroba");
    expect(erroresCanal(datos({ correos: [{ correo: "a@ejemplo.test", uso: "Peticiones" }, { correo: "A@ejemplo.test", uso: "Comparendos" }] }))).toEqual(["Hay correos repetidos: a@ejemplo.test."]);
    expect(erroresCanal(datos({ canal: "Portal" }))).toHaveLength(1);
    expect(erroresCanal(datos({ canal: "Portal", enlacePortal: "https://ejemplo.test/pqrs" }))).toEqual([]);
  });

  it("el enlace se abre con un clic: solo direcciones web", () => {
    for (const enlacePortal of ["javascript:alert(1)", "ejemplo.test", "data:text/html,x"]) expect(erroresCanal(datos({ enlacePortal }))).toHaveLength(1);
    expect(erroresCanal(datos({ sitioOficial: "ftp://ejemplo.test" }))).toHaveLength(1);
  });

  it("solo hay algo que guardar si cambió de verdad", () => {
    expect(cambioCanal(datos(), datos({ instrucciones: " " }))).toBe(false);
    expect(cambioCanal(datos(), datos({ comprobado: true }))).toBe(true);
  });
});
