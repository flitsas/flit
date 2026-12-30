import { describe, expect, it } from "vitest";
import { resumenTexto, versionTexto } from "@/lib/__tests__/textos-ejemplo";
import {
  aContenido, aForm, anteriores, conParteDe, diferencias, distintas, igualParte, insertar, nombreDeDato, nombreDeParte, nombreDeVersion, partesDe, problemasDe, unir, vistaDeParte, vistasPorVer, type FormTexto,
} from "@/lib/textosVista";
import { estadoTextos } from "@/lib/__tests__/textos-ejemplo";

// DP 2.0 (S4.6): el texto legal por partes.
const v = versionTexto();
const partes = partesDe(v);
const form = aForm(v);
const conC = (f: FormTexto, parcial: Partial<FormTexto["argumentos"]["C"]>): FormTexto => ({ ...f, argumentos: { ...f.argumentos, C: { ...f.argumentos.C, ...parcial } } });
const conBloque = (f: FormTexto, clave: string, texto: string): FormTexto => ({ ...f, bloques: { ...f.bloques, [clave]: texto } });
const claves = (x: { clave: string }[]) => x.map((p) => p.clave);

describe("el texto por partes", () => {
  it("abrir y guardar sin tocar nada devuelve lo mismo, sin la condición", () => {
    const c = aContenido(form);
    expect(c.argumentos[0]).toEqual({ letra: "A", activo: true, corto: "Prescripción", titulo: "Título de A", norma: "Norma de A", fundamento: ["Primer párrafo de A.", "Segundo párrafo de A."], peticion: "Pido lo de A.", pruebas: ["Prueba de A"] });
    expect(c.bloques["carta.hechos"]).toBe("{{empresa.nombre}} es la propietaria.");
  });

  it("un renglón de más o un espacio doble no es un cambio; una palabra sí", () => {
    expect(igualParte(form, conC(form, { fundamento: "Primer  párrafo de C.\n\n\nSegundo párrafo de C.\n" }), "C")).toBe(true);
    expect(claves(distintas(form, conC(form, { fundamento: "Primer párrafo de C. Segundo párrafo de C." }), partes))).toEqual(["C"]);
    expect(claves(distintas(form, conC(form, { activo: false }), partes))).toEqual(["C"]);
  });

  it("las partes que se llaman igual en la carta y en la insistencia se distinguen", () => {
    expect(partes.filter((p) => p.nombre === "Hechos").map(nombreDeParte)).toEqual(["Hechos (Carta)", "Hechos (Insistencia)"]);
    expect(nombreDeParte(partes[1])).toBe("C · Caducidad");
  });

  it("tomar una parte de otra versión no toca las demás", () => {
    const mio = conBloque(conC(form, { titulo: "Mío" }), "carta.hechos", "Otro hecho.");
    const r = conParteDe(mio, form, "C");
    expect(r.argumentos.C.titulo).toBe("Título de C");
    expect(r.bloques["carta.hechos"]).toBe("Otro hecho.");
  });

  it("al comparar un argumento muestra solo los campos que cambian, con lo que dice la otra versión", () => {
    expect(diferencias(conC(form, { titulo: "Mío", activo: false }), form, "C")).toEqual([["Usar este argumento", "Sí"], ["Título", "Título de C"]]);
    expect(diferencias(conBloque(form, "correo.cuerpo", "x"), form, "correo.cuerpo")).toEqual([["", "Adjuntamos la carta."]]);
  });
});

describe("otra persona guardó mientras se escribía", () => {
  it("conserva lo de aquí, trae lo suyo y dice en qué partes chocaron", () => {
    const mio = conBloque(conC(form, { titulo: "Mío" }), "correo.cuerpo", "Correo mío.");
    const ultimo = conBloque(conC(form, { titulo: "Suyo" }), "carta.hechos", "Hecho suyo.");
    const r = unir(form, mio, ultimo, partes);
    expect(r.form.argumentos.C.titulo).toBe("Mío");
    expect(r.form.bloques["correo.cuerpo"]).toBe("Correo mío.");
    expect(r.form.bloques["carta.hechos"]).toBe("Hecho suyo.");
    expect(claves(r.chocan)).toEqual(["C"]);
  });

  it("si las dos escribieron lo mismo no hay choque", () => {
    const igual = conC(form, { titulo: "Los dos" });
    expect(unir(form, igual, igual, partes).chocan).toEqual([]);
  });
});

describe("lo que hay que corregir antes de aprobar", () => {
  const hechos = (texto: string) => problemasDe(conBloque(form, "carta.hechos", texto), v, "carta.hechos");

  it("un dato que no existe ahí, una condición abierta y unas llaves sueltas", () => {
    expect(hechos("De {{empresa.nombre}}{{#si carta.varios}} y otros{{#sino}} sola{{/si}}.")).toEqual([]);
    expect(hechos("{{placa}}")).toEqual(["«placa» no se puede insertar aquí."]);
    expect(hechos("{{#si placa}}x{{/si}}")).toEqual(["«placa» no se puede insertar aquí."]);
    for (const roto of ["{{#si carta.varios}}x", "x{{/si}}", "{{#sino}}x", "{{/si}}{{#si carta.varios}}"]) expect(hechos(roto)[0]).toMatch(/condición sin cerrar/);
    expect(hechos("{{empresa.nombre} es")).toEqual(["Hay llaves sin cerrar: un dato se escribe {{así}}."]);
    expect(hechos('{{#si carta.varios == "sí"}}x{{/si}}')).toEqual([]);
  });

  it("una condición lleva un solo «sino»; cada una de las anidadas, el suyo", () => {
    for (const dos of ["{{#si carta.varios}}a{{#sino}}b{{#sino}}c{{/si}}", "{{#si carta.varios}}a{{#si empresa.nombre}}b{{#sino}}c{{#sino}}d{{/si}}{{/si}}"])
      expect(hechos(dos)).toEqual(["Hay una condición con dos «{{#sino}}»: solo puede llevar uno."]);
    expect(hechos("{{#si carta.varios}}a{{#si empresa.nombre}}b{{#sino}}c{{/si}}{{#sino}}d{{/si}}{{#si carta.varios}}e{{#sino}}f{{/si}}")).toEqual([]);
  });

  it("solo puede quedar vacío el bloque que la API marca como opcional", () => {
    expect(hechos("  \n ")).toEqual(["Está vacía."]);
    expect(problemasDe(conBloque(form, "insistencia.advertencia", ""), v, "insistencia.advertencia")).toEqual([]);
  });

  it("un argumento encendido pide todo menos las pruebas; apagado no se revisa", () => {
    const vacio = { corto: "", titulo: " ", norma: "", fundamento: "\n", peticion: "", pruebas: "" };
    expect(problemasDe(conC(form, vacio), v, "C")).toEqual(["Falta el nombre corto.", "Falta el título.", "Falta la norma.", "Falta el fundamento.", "Falta la petición."]);
    expect(problemasDe(conC(form, { ...vacio, activo: false }), v, "C")).toEqual([]);
  });

  it("en el título y la norma no se insertan datos", () => {
    expect(problemasDe(conC(form, { titulo: "De {{empresa.nombre}}" }), v, "C")).toEqual(["«empresa.nombre» no se puede insertar aquí."]);
    expect(problemasDe(conC(form, { peticion: "A {{organismo.nombre}}" }), v, "C")).toEqual([]);
  });
});

describe("qué hay que mirar y cómo se llama", () => {
  it("cada parte sale en un escrito, y se pide ver solo donde cambia algo", () => {
    expect(["A", "carta.hechos", "insistencia.hechos", "correo.cuerpo", "correo_insistencia.cuerpo"].map(vistaDeParte)).toEqual(["carta", "carta", "insistencia", "correoCarta", "correoInsistencia"]);
    expect(vistasPorVer(partes.filter((p) => p.clave === "correo.cuerpo"))).toEqual(["correoCarta"]);
    expect(vistasPorVer(null)).toHaveLength(4);
    expect(vistasPorVer([])).toHaveLength(4);
  });

  it("un dato se inserta donde está el cursor y reemplaza lo seleccionado", () => {
    expect(insertar("Hola mundo.", 5, 10, "empresa.nombre")).toEqual({ texto: "Hola {{empresa.nombre}}.", cursor: 23 });
    expect(nombreDeDato("empresa.nombre")).toBe("Nombre del propietario");
    expect(nombreDeDato("algo.nuevo")).toBe("algo.nuevo");
  });

  it("dice de quién es cada versión, y la vigente no está entre las anteriores", () => {
    const propia = resumenTexto({ id: "p2", numero: 2, esDeFlit: false });
    expect(nombreDeVersion(propia, "empresa")).toBe("tu texto, versión 2");
    expect(nombreDeVersion(propia, "superAdmin")).toBe("texto propio, versión 2");
    expect(nombreDeVersion(resumenTexto(), "empresa")).toBe("texto de FLIT, versión 1");
    expect(nombreDeVersion(resumenTexto(), "flit")).toBe("versión 1");
    expect(anteriores(estadoTextos({ vigente: propia, historial: [propia, resumenTexto({ id: "p1", esDeFlit: false })] })).map((x) => x.id)).toEqual(["p1"]);
  });
});
