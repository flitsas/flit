// SOLO DESARROLLO LOCAL (Epica #14780). Proveedor de consulta FICTICIO para el E2E de IRUC. No es un proveedor real.
// POST /consulta  body {"dato": "..."}  ->  200 {"resultado":"ok", ...} si la credencial Authorization es "Bearer TOKEN-LOCAL-OK".
//                                          401 si la credencial no coincide (prueba de credencial rechazada).
//                                          500 si dato == "FALLA" (fallo del proveedor).
// Escucha solo en 127.0.0.1. Puerto por defecto 4090 (argumento 1 o PORT).
const http = require('http');
const puerto = Number(process.argv[2] || process.env.PORT || 4090);
const registro = [];
http.createServer((req, res) => {
  let cuerpo = '';
  req.on('data', (c) => { cuerpo += c; });
  req.on('end', () => {
    const auth = req.headers['authorization'] || '';
    let dato = '';
    try { dato = JSON.parse(cuerpo || '{}').dato || ''; } catch { dato = ''; }
    registro.push({ metodo: req.method, ruta: req.url, auth: auth ? 'presente' : 'ausente', dato: 'oculto' });
    if (req.url === '/_registro') { res.writeHead(200, { 'content-type': 'application/json' }); return res.end(JSON.stringify(registro)); }
    if (req.method !== 'POST') { res.writeHead(405); return res.end(); }
    if (dato === 'FALLA') { res.writeHead(500, { 'content-type': 'application/json' }); return res.end('{"error":"simulado"}'); }
    if (auth !== 'Bearer TOKEN-LOCAL-OK' && auth !== 'TOKEN-LOCAL-OK') { res.writeHead(401, { 'content-type': 'application/json' }); return res.end('{"error":"credencial no valida"}'); }
    res.writeHead(200, { 'content-type': 'application/json' });
    res.end(JSON.stringify({ resultado: 'ok', ficha: { placa: 'FIC-' + String(dato).slice(-4), marca: 'MARCA-FICTICIA' } }));
  });
}).listen(puerto, '127.0.0.1', () => console.log('mock-proveedor escuchando en ' + puerto));
