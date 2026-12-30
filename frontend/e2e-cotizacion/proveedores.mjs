// Épica #15203 — doble local de core-consultas: RUNT, Fasecolda y comparendos con datos inventados. Escucha solo en 127.0.0.1
// y no llama a nadie. Lo levanta `levantar.mjs`; qué responde se decide por placa o documento en `escenarios.json`, que se lee
// en cada llamada (ver `escenarios.ts`). Cada llamada queda en `llamadas.jsonl`.
import { appendFileSync, existsSync, readFileSync } from "node:fs";
import { createServer as createServerHttp1 } from "node:http";
import { createServer } from "node:http2";
import { join } from "node:path";

const SALIDA = process.env.E2E_SALIDA ?? "E:/flit/tmp/e2e-15203";
const PUERTO = Number(process.env.E2E_PROVEEDORES_PORT ?? 4690);
const OK = 1, AVISO = 2, FALLA = 3, ERROR = 5;

// Protobuf mínimo: enteros y campos con longitud, lo único que usan contracts/proto/flit/consultas/v1/{consultas,resultado}.proto.
const varint = (n) => {
  const b = [];
  let v = BigInt(n);
  do {
    b.push(Number(v & 127n) | (v > 127n ? 128 : 0));
    v >>= 7n;
  } while (v > 0n);
  return Buffer.from(b);
};
const entero = (campo, n) => Buffer.concat([varint(campo << 3), varint(n)]);
const bloque = (campo, datos) => {
  const b = Buffer.isBuffer(datos) ? datos : Buffer.from(datos);
  return Buffer.concat([varint((campo << 3) | 2), varint(b.length), b]);
};
const mensaje = (...partes) => Buffer.concat(partes.flat().filter(Boolean));

function leer(b) {
  const campos = {};
  let i = 0;
  const numero = () => {
    let v = 0n, d = 0n;
    for (;;) {
      const x = b[i++];
      v |= BigInt(x & 127) << d;
      if (x < 128) return Number(v);
      d += 7n;
    }
  };
  while (i < b.length) {
    const clave = numero();
    if ((clave & 7) === 0) campos[clave >> 3] = numero();
    else {
      const largo = numero();
      campos[clave >> 3] = b.subarray(i, (i += largo));
    }
  }
  return campos;
}
const texto = (b, campo) => (b && leer(b)[campo] ? leer(b)[campo].toString("utf8") : "");

const comparendo = (m) => bloque(6, mensaje(m.numero && bloque(1, m.numero), m.valor != null && bloque(3, String(m.valor)), bloque(5, "Pendiente")));
const chequeo = (clave, estado, extra = []) => bloque(3, mensaje(bloque(1, clave), bloque(2, clave), entero(3, estado), bloque(4, "doble local"), extra));
const campo = (clave, valor) => valor != null && bloque(4, mensaje(bloque(1, clave), bloque(2, String(valor))));
const resultado = (proveedor, ...partes) => bloque(1, mensaje(bloque(1, proveedor), entero(2, 1), partes));

function vehiculo(v) {
  if (!v || v.runt === "no_existe") return resultado("verifik", chequeo("vehiculo", FALLA));
  if (v.runt === "caido") return resultado("verifik", chequeo("provider", ERROR));
  const soat = { vencido: FALLA, vigente: OK }[v.soat];
  return resultado("verifik",
    chequeo("vehiculo", OK), soat && chequeo("soat", soat),
    campo("plate", v.placa), campo("vin", v.vin), campo("vehicle_class", v.clase), campo("vehicle_year", v.modelo),
    campo("vehicle_engine_displacement", v.cilindraje), campo("transit_office_name", v.organismo),
    soat && campo("soat_estado", v.soat), soat && campo("soat_numero_poliza", "POLIZA-PRUEBA"),
    v.simulado && campo("_consulta_simulada", "true"));
}

/** `undefined` o `[]` sin comparendos; `"caido"` el proveedor no respondió; `"sin_lista"` avisa que hay, sin detallarlos. */
function multas(m = []) {
  if (m === "caido") return resultado("verifik_simit", chequeo("provider", AVISO));
  if (m === "sin_lista") return resultado("verifik_simit", chequeo("multas", AVISO));
  return resultado("verifik_simit", chequeo("multas", m.length ? AVISO : OK, m.map(comparendo)));
}

function avaluos(v) {
  if (v?.fasecolda === "caido") return bloque(3, mensaje(bloque(1, "fasecolda"), entero(2, 3)));
  if (!v?.fasecolda) return bloque(3, mensaje(bloque(1, "fasecolda"), entero(2, 2)));
  return mensaje(entero(1, v.fasecolda), bloque(2, "fasecolda"), bloque(3, mensaje(bloque(1, "fasecolda"), entero(2, 1), entero(3, v.fasecolda))));
}

function responder(metodo, pedido) {
  const archivo = join(SALIDA, "escenarios.json");
  const datos = existsSync(archivo) ? JSON.parse(readFileSync(archivo, "utf8")) : {};
  const p = leer(pedido);
  const placa = texto(p[metodo === "ConsultarVehiculo" ? 2 : 3], 1);
  const documento = metodo === "ConsultarMultas" ? texto(p[2], 2) : "";
  // La matrícula nueva se consulta por VIN.
  const vin = metodo === "ConsultarVehiculo" ? texto(p[3], 1) : "";
  const v = datos.vehiculos?.[placa || vin];
  appendFileSync(join(SALIDA, "llamadas.jsonl"), `${JSON.stringify({ metodo, placa, documento, t: Date.now() })}\n`);
  if (metodo === "ConsultarVehiculo") return [vehiculo(v && { ...v, placa: placa || undefined }), v?.demoraRuntMs];
  if (metodo === "ConsultarAvaluos") return [avaluos(v), v?.demoraAvaluoMs];
  if (metodo === "ConsultarMultas") return [multas(documento ? datos.personas?.[documento] : v?.multas), v?.demoraMultasMs];
  return null;
}

const servidor = createServer();
servidor.on("stream", (stream, cabeceras) => {
  const partes = [];
  stream.on("error", () => {});
  stream.on("data", (d) => partes.push(d));
  stream.on("end", () => {
    const metodo = cabeceras[":path"].split("/").pop();
    const r = responder(metodo, Buffer.concat(partes).subarray(5));
    if (!r) return stream.respond({ ":status": 200, "content-type": "application/grpc", "grpc-status": "12" }, { endStream: true });
    setTimeout(() => {
      if (stream.destroyed) return;
      stream.respond({ ":status": 200, "content-type": "application/grpc" }, { waitForTrailers: true });
      stream.on("wantTrailers", () => stream.sendTrailers({ "grpc-status": "0" }));
      const largo = Buffer.alloc(5);
      largo.writeUInt32BE(r[0].length, 1);
      stream.end(Buffer.concat([largo, r[0]]));
    }, r[1] ?? 0);
  });
});
// core-api pide un token de servicio antes de cada consulta. En local Identidad no lo emite; este doble no lo valida.
createServerHttp1((req, res) => {
  req.resume();
  res.setHeader("content-type", "application/json").end(JSON.stringify({ access_token: "token-de-prueba", token_type: "Bearer", expires_in: 3600 }));
}).listen(PUERTO + 1, "127.0.0.1");
servidor.listen(PUERTO, "127.0.0.1", () => console.log(`doble de core-consultas en 127.0.0.1:${PUERTO}`));
