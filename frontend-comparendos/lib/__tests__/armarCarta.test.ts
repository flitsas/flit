import { describe, expect, it } from "vitest";
import { accionEnvio, agruparFuera, argumentosDe, bloqueosComunes, crearClaveDeSolicitud, permisoDeEnvio, resumirEnvio, solucionDe, textoValor } from "@/lib/armarCarta";
import { P } from "@/lib/nav";
import { carta, renglon } from "@/lib/__tests__/cartas-ejemplo";

const sinTexto = { codigo: "SIN_TEXTO_APROBADO", mensaje: "No hay un texto aprobado." };
const sinCorreo = { codigo: "OT_SIN_CORREO", mensaje: "El organismo no tiene correo." };

describe("armar la carta (S4.1)", () => {
  it("agrupa los que quedan fuera por motivo, primero el más repetido", () => {
    const f = (n: string, motivo: string) => ({ comparendoId: n, numero: n, placa: null, codigo: "X", motivo });
    const g = agruparFuera([f("1", "Pagado."), f("2", "Inactivo."), f("3", "Inactivo.")]);
    expect(g.map((x) => [x.motivo, x.items.length])).toEqual([["Inactivo.", 2], ["Pagado.", 1]]);
  });

  it("un bloqueo es común solo si está en todas y hay varias cartas", () => {
    const a = carta("a", { bloqueos: [sinTexto, sinCorreo] });
    const b = carta("b", { bloqueos: [sinTexto] });
    expect(bloqueosComunes([a, b])).toEqual([sinTexto]);
    expect(bloqueosComunes([a, b, carta("c")])).toEqual([]);
    expect(bloqueosComunes([a])).toEqual([]);
  });

  it("cuenta en cuántos comparendos va cada argumento, en orden de letra", () => {
    const g = { letra: "G" as const, nombre: "Prescripción", razon: "r" };
    const f = { letra: "F" as const, nombre: "Caducidad", razon: "r" };
    expect(argumentosDe(carta("a", { comparendos: [renglon(1, { argumentos: [g, f] }), renglon(2, { argumentos: [f] })] }))).toEqual([
      { letra: "F", nombre: "Caducidad", total: 2 },
      { letra: "G", nombre: "Prescripción", total: 1 },
    ]);
  });

  it("el botón no promete enviar lo que una persona tiene que radicar", () => {
    const correo = carta("a");
    const portal = carta("b", { canal: "Portal" });
    const ventanilla = carta("c", { canal: "Presencial" });
    expect(accionEnvio(resumirEnvio([correo]))).toBe("Enviar 1 carta");
    expect(accionEnvio(resumirEnvio([portal, ventanilla]))).toBe("Generar 2 cartas");
    expect(accionEnvio(resumirEnvio([correo, portal, ventanilla]))).toBe("Enviar 1 y generar 2");
    expect(resumirEnvio([correo, portal])).toEqual({ cartas: 2, comparendos: 4, valor: 2000000, sinValor: 0, porCorreo: 1, porRadicar: 1 });
  });

  it("si falta el valor de alguno, el total no se presenta como completo", () => {
    const pesos = (n: number) => textoValor({ valor: n, sinValor: 0, total: 1 });
    expect(textoValor({ valor: 900000, sinValor: 2, total: 5 })).toBe(`${pesos(900000)} · 2 sin valor`);
    expect(textoValor({ valor: 0, sinValor: 5, total: 5 })).toBe("Sin valor");
    expect(resumirEnvio([carta("a", { comparendos: [renglon(1), renglon(2, { valor: null })] }), carta("b", { comparendos: [renglon(3, { valor: null })] })])).toMatchObject({ valor: 500000, sinValor: 2 });
  });

  it("lo que la empresa puede arreglar enlaza a su pantalla con su permiso", () => {
    expect(solucionDe("SIN_NOMBRE_PROPIETARIO")).toMatchObject({ href: "/configuracion/monitoreo", permiso: P.monitoreoVer });
    expect(solucionDe("ANEXOS_MUY_PESADOS")).toMatchObject({ href: "/configuracion/representantes", permiso: P.representantesVer });
    expect(solucionDe("OT_SIN_CORREO")).toBeNull();
  });

  it("más de un comparendo pide el permiso de envío masivo", () => {
    expect(permisoDeEnvio(1)).toBe(P.dpEnviar);
    expect(permisoDeEnvio(2)).toBe(P.dpEnviarMasivo);
  });

  it("la clave de la solicitud es la misma en el reintento y otra si cambian las cartas", () => {
    let n = 0;
    const clave = crearClaveDeSolicitud(() => `k${++n}`);
    expect(clave(["a", "b"])).toBe("k1");
    expect(clave(["b", "a"])).toBe("k1");
    expect(clave(["a"])).toBe("k2");
  });
});
