// OCR SIMULADO que SIEMPRE falla (HU #15019, AC «OCR falla»). Reemplaza al proveedor Anthropic: la API apunta aqui con
// Anthropic__BaseUrl y una llave ficticia. Nada sale a internet. Cuenta las llamadas recibidas (GET /conteo).
import http from "node:http";
const puerto = Number(process.env.STUB_OCR_PORT ?? 4598);
let llamadas = 0;
http.createServer((req, res) => {
  const url = new URL(req.url ?? "/", `http://127.0.0.1:${puerto}`);
  if (url.pathname === "/healthz") { res.writeHead(200).end("ok"); return; }
  if (url.pathname === "/conteo") { res.writeHead(200, { "content-type": "application/json" }).end(JSON.stringify({ llamadas })); return; }
  req.resume();
  req.on("end", () => {
    llamadas += 1;
    console.log(`${new Date().toISOString()} ${req.method} ${url.pathname} -> 500 (OCR simulado caido)`);
    res.writeHead(500, { "content-type": "application/json" }).end(JSON.stringify({ type: "error", error: { type: "api_error", message: "OCR simulado caido" } }));
  });
}).listen(puerto, "127.0.0.1", () => console.log(`OCR simulado (falla) en http://127.0.0.1:${puerto}`));
