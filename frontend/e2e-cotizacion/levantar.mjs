// Épica #15203 — levanta la pila LOCAL y AISLADA de la suite E2E de cotización: core-api, gateway y frontend del worktree.
// RUNT, Fasecolda y comparendos los responde `proveedores.mjs`; las notificaciones, los archivos y el bus apuntan a un puerto
// donde nadie escucha: nada sale del equipo. Uso y parámetros en README.md.
//   node levantar.mjs            levanta lo que falte
//   node levantar.mjs apagar     detiene SOLO lo que este script inició (por PID); admite nombres: apagar core-api
import { spawn, execFileSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { existsSync, mkdirSync, openSync, readFileSync, writeFileSync } from "node:fs";
import { connect } from "node:net";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const FRONT = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const CORE = resolve(FRONT, "..", "services", "core-api", "src");
const SALIDA = process.env.E2E_SALIDA ?? "E:/flit/tmp/e2e-15203";
const LOGS = join(SALIDA, "logs");
const PIDS = join(SALIDA, "pids.json");
const PUERTO = {
  api: Number(process.env.E2E_API_PORT ?? 4603),
  grpc: Number(process.env.E2E_GRPC_PORT ?? 4682),
  gateway: Number(process.env.E2E_GATEWAY_PORT ?? 4602),
  front: Number(process.env.E2E_FRONT_PORT ?? 3610),
  proveedores: Number(process.env.E2E_PROVEEDORES_PORT ?? 4690),
};
const BD = process.env.E2E_PG_DB ?? "flit_e2e_15203";
const NADIE = "http://127.0.0.1:9";

mkdirSync(LOGS, { recursive: true });
const pids = existsSync(PIDS) ? JSON.parse(readFileSync(PIDS, "utf8")) : {};
const guardar = () => writeFileSync(PIDS, JSON.stringify(pids, null, 2));

const responde = (host, port) =>
  new Promise((ok) => {
    const s = connect({ port, host });
    s.once("connect", () => (s.destroy(), ok(true)));
    s.once("error", () => ok(false));
  });
// El frontend escucha en `localhost`, que en Windows puede ser solo ::1.
const escucha = async (puerto) => (await responde("127.0.0.1", puerto)) || (await responde("::1", puerto));

async function iniciar(nombre, puerto, cwd, exe, args, env, listo, segundos) {
  if (await escucha(puerto)) {
    if (!pids[nombre]) throw new Error(`El puerto ${puerto} (${nombre}) lo usa un proceso ajeno a esta suite; no se toca.`);
    return console.log(`= ${nombre} ya corre (PID ${pids[nombre]})`);
  }
  const log = openSync(join(LOGS, `${nombre}.log`), "w");
  const hijo = spawn(exe, args, { cwd, env: { ...process.env, ...env }, detached: true, windowsHide: true, stdio: ["ignore", log, log] });
  hijo.unref();
  pids[nombre] = hijo.pid;
  guardar();
  const limite = Date.now() + segundos * 1000;
  while (Date.now() < limite) {
    if (hijo.exitCode !== null) throw new Error(`${nombre} terminó con código ${hijo.exitCode}. Mira ${LOGS}/${nombre}.log`);
    const r = listo ? await fetch(listo).catch(() => null) : null;
    if (r ? r.status < 500 : !listo && (await escucha(puerto))) return console.log(`+ ${nombre} listo en :${puerto} (PID ${hijo.pid})`);
    await new Promise((ok) => setTimeout(ok, 1500));
  }
  throw new Error(`${nombre} no respondió en ${segundos} s. Mira ${LOGS}/${nombre}.log`);
}

if (process.argv[2] === "apagar") {
  const solo = process.argv.slice(3);
  for (const [nombre, pid] of Object.entries(pids)) {
    if (solo.length && !solo.includes(nombre)) continue;
    try {
      execFileSync("taskkill", ["/PID", String(pid), "/T", "/F"], { stdio: "ignore" });
      console.log(`detenido ${nombre} PID ${pid}`);
    } catch {
      console.log(`ya no corría ${nombre} PID ${pid}`);
    }
    delete pids[nombre];
  }
  guardar();
  process.exit(0);
}

const dll = (proyecto) => {
  const ruta = join(CORE, proyecto, "bin", "Debug", "net10.0", `${proyecto}.dll`);
  if (!existsSync(ruta)) throw new Error(`Falta compilar: dotnet build ${join(CORE, proyecto)} -m:2 -nodeReuse:false`);
  return ruta;
};
const secreto = randomBytes(24).toString("base64url");

await iniciar("proveedores", PUERTO.proveedores, FRONT, process.execPath, [join(FRONT, "e2e-cotizacion", "proveedores.mjs")], {
  E2E_SALIDA: SALIDA, E2E_PROVEEDORES_PORT: String(PUERTO.proveedores),
}, null, 15);

// Migra la base al arrancar (Database:AutoMigrate) y siembra las cuentas ficticias de desarrollo.
await iniciar("core-api", PUERTO.api, join(CORE, "Flit.Api"), "dotnet", [dll("Flit.Api")], {
  ASPNETCORE_ENVIRONMENT: "Development",
  ASPNETCORE_URLS: `http://127.0.0.1:${PUERTO.api}`,
  Ict__GrpcPort: String(PUERTO.grpc),
  // 5433 fijo: es la única instancia de pruebas; en 5432 hay copias de QA y PDN.
  ConnectionStrings__Core: `Host=localhost;Port=5433;Database=${BD};Username=postgres;Password=${process.env.E2E_PG_PASSWORD ?? "postgres"}`,
  Consultas__Remoto__Address: `http://127.0.0.1:${PUERTO.proveedores}`,
  // Apagadas por omisión en el repo: aquí se encienden solo para esta pila.
  Cotizacion__Habilitada: "true",
  Cotizacion__SimuladorHabilitado: "true",
  Cotizacion__PermitirSimulado: "true",
  // Un solo usuario cotiza muchas veces por minuto. El tope por trámite y hora queda como en el repo.
  Cotizacion__Limites__PorUsuarioMinuto: "500",
  Notificaciones__Remoto__Address: NADIE,
  Tramites__Bus__Habilitado: "true",
  Platform__Messaging__ConnectionString: "amqp://nadie:nadie@127.0.0.1:9/flit",
  Platform__ServiceClient__ClientSecret: secreto,
  Platform__ServiceClient__TokenEndpoint: `http://127.0.0.1:${PUERTO.proveedores + 1}/connect/token`,
  "Suite__Oidc__ServiceClients__svc-tramites__Secret": secreto,
  FileManager__BaseUrl: `${NADIE}/`,
  Biometrics__Provider: "mock",
}, `http://127.0.0.1:${PUERTO.api}/health`, 600);

const api = `http://127.0.0.1:${PUERTO.api}/`;
await iniciar("gateway", PUERTO.gateway, join(CORE, "Flit.Gateway"), "dotnet", [dll("Flit.Gateway")], {
  ASPNETCORE_ENVIRONMENT: "Development",
  ASPNETCORE_URLS: `http://127.0.0.1:${PUERTO.gateway}`,
  Internal__ApiBaseUrl: api,
  // El límite por IP no se prueba aquí y todas las sesiones salen de la misma.
  RateLimit__PerIpPermitsPerMinute: "6000",
  RateLimit__LoginEndpointPermitsPerMinute: "60",
  "ReverseProxy__Clusters__core-api-cluster__Destinations__core-api-1__Address": api,
  "ReverseProxy__Clusters__core-api-cotizacion-cluster__Destinations__core-api-1__Address": api,
  "ReverseProxy__Clusters__core-identity-cluster__Destinations__a-core-identity__Address": api,
  "ReverseProxy__Clusters__core-identity-cluster__Destinations__b-core-api__Address": api,
}, `http://127.0.0.1:${PUERTO.gateway}/health`, 90);

// Compilado por defecto: en `next dev` React monta dos veces cada efecto y el foco no vuelve al cerrar un modal.
const NEXT = join(FRONT, "node_modules", "next", "dist", "bin", "next");
const envFront = { CORE_API_ORIGIN: `http://127.0.0.1:${PUERTO.gateway}`, NEXT_TELEMETRY_DISABLED: "1" };
const desarrollo = process.env.E2E_FRONT_MODO === "dev";
if (!desarrollo && !(await escucha(PUERTO.front)) && process.env.E2E_FRONT_COMPILAR !== "0") {
  console.log("compilando el frontend…");
  const log = openSync(join(LOGS, "frontend-build.log"), "w");
  execFileSync(process.execPath, [NEXT, "build", "--webpack"], { cwd: FRONT, env: { ...process.env, ...envFront }, stdio: ["ignore", log, log] });
}
await iniciar("frontend", PUERTO.front, FRONT, process.execPath,
  [NEXT, desarrollo ? "dev" : "start", "--port", String(PUERTO.front), "-H", "localhost"], envFront,
  `http://localhost:${PUERTO.front}/login`, 300);
console.log(`Listo: http://localhost:${PUERTO.front} · base ${BD} (5433) · logs en ${LOGS}`);
