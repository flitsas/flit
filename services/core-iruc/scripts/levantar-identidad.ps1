<#
.SYNOPSIS
  SOLO DESARROLLO LOCAL (Epica #14780, IRUC E2E). Levanta el stack completo en puertos dedicados:
  UNIFICADO: core-api 4003 y core-identity 4025 sobre la base flit_local (la de Tramites); gateway IRUC 4102 -> core-api 4003;
  core-iruc 4037 (gRPC 8088, datos propios en la base IRUC) -> core-consultas 4026 (gRPC 8084). Tramites (3000) y su gateway
  (4002) NO los levanta este script: van aparte, desde frontend/ y services/core-api/src/Flit.Gateway.
  hub 4022 (login) y frontend-iruc 4040. Aplica el SQL del cliente OIDC "iruc" (dev-iruc-identidad.sql) tras migrar.
  No copia ningun appsettings.Development.json (esta en .gitignore y trae llaves reales); los externos van en mock
  y el correo a consola por variables de entorno.
  Uso:  pwsh -File services/core-iruc/scripts/levantar-identidad.ps1 [-Compilar] [-Apagar]
  -Compilar: dotnet build de Flit.Api, Flit.Gateway, Flit.Iruc.Api y Flit.Consultas.Api antes de arrancar.
  -Apagar:   detiene los procesos de la ultima corrida (.pids.json). No mata procesos ajenos.
#>
#Requires -Version 7
param([switch]$Compilar, [switch]$Apagar, [string]$LogDir = (Join-Path $env:TEMP 'flit-iruc-e2e-logs'))
$ErrorActionPreference = 'Stop'
$Raiz = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$PidFile = Join-Path $PSScriptRoot '.pids.json'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null

if ($Apagar) {
  if (Test-Path $PidFile) {
    foreach ($p in (Get-Content $PidFile -Raw | ConvertFrom-Json).PSObject.Properties) { Stop-Process -Id ([int]$p.Value) -Force -ErrorAction SilentlyContinue }
    Remove-Item $PidFile
    Write-Host 'Stack IRUC detenido.'
  } else { Write-Host 'No hay pids registrados.' }
  return
}

$EnvLocal = Join-Path $PSScriptRoot '.env.local'
if (-not (Test-Path $EnvLocal)) { throw "Falta $EnvLocal (genera los secretos locales; ver README de scripts)." }
foreach ($l in Get-Content $EnvLocal) {
  $t = $l.Trim(); if ($t -eq '' -or $t.StartsWith('#')) { continue }
  $i = $t.IndexOf('='); if ($i -lt 1) { continue }
  $n = $t.Substring(0, $i).Trim()
  Set-Item "Env:$n" $t.Substring($i + 1).Trim()
}
function Exigir($n) { $v = [Environment]::GetEnvironmentVariable($n, 'Process'); if (-not $v) { throw "Falta $n en .env.local" }; $v }
$sec = Exigir 'IRUC_E2E_SVC_SECRET'; $secTram = Exigir 'IRUC_E2E_SVC_TRAMITES_SECRET'; $secCons = Exigir 'IRUC_E2E_SVC_CONSULTAS_SECRET'; $llave = Exigir 'IRUC_E2E_LLAVE_CREDENCIALES'
$clave = Exigir 'IRUC_E2E_PG_CLAVE'; $base = Exigir 'IRUC_E2E_BASE'
# Cliente svc-api-externa (Épica #14780): core-api lo usa para pedir token y llamar a core-iruc en la consulta por API.
$secApiExt = Exigir 'IRUC_E2E_SVC_API_EXTERNA_SECRET'
$pApi = '4003'; # UNIFICADO (Epica #14780): core-api compartido con Tramites, en la base flit_local
 $pGrpc = Exigir 'IRUC_E2E_COREAPI_GRPC'; $pGw = Exigir 'IRUC_E2E_GATEWAY_PORT'
$pIruc = Exigir 'IRUC_E2E_COREIRUC_PORT'; $pIrucGrpc = Exigir 'IRUC_E2E_COREIRUC_GRPC'
$hub = (Exigir 'IRUC_E2E_HUB_URL').TrimEnd('/'); $front = (Exigir 'IRUC_E2E_FRONT_URL').TrimEnd('/')
$pCons = '4026'; $pConsGrpc = '8084'
$Psql = 'C:\Program Files\PostgreSQL\17\bin\psql.exe'
$Cs = "Host=127.0.0.1;Port=5432;Database=$base;Username=postgres;Password=$clave"   # datos propios de IRUC (catalogo, habilitaciones)
$CsPlat = "Host=127.0.0.1;Port=5432;Database=flit_local;Username=postgres;Password=$clave"   # plataforma compartida: identidad, productos, clientes OIDC
$Amqp = 'amqp://localhost:5672/flit'
$Node = (Get-Command node -ErrorAction Stop).Source

if ($Compilar) { foreach ($p in "services\core-api\src\Flit.Api", "services\core-api\src\Flit.Gateway", "services\core-iruc\src\Flit.Iruc.Api", "services\core-consultas\src\Flit.Consultas.Api", "services\core-identity\src\Flit.Identity.Api") { dotnet build (Join-Path $Raiz $p) -c Debug -v q; if ($LASTEXITCODE) { throw "build fallo: $p" } } }

$Pids = [ordered]@{}
function Esperar($nombre, $ready, $segundos) {
  $limite = (Get-Date).AddSeconds($segundos)
  while ((Get-Date) -lt $limite) {
    try { if ((Invoke-WebRequest $ready -UseBasicParsing -TimeoutSec 5 -SkipHttpErrorCheck).StatusCode -lt 500) { Write-Host "$nombre listo (PID $($Pids[$nombre]))"; return } } catch { }
    Start-Sleep 2
  }
  throw "$nombre no arranco; ver $LogDir"
}
function Iniciar($nombre, $dir, $exe, $argumentos, $vars, $ready, $segundos = 300) {
  foreach ($k in $vars.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$vars[$k], 'Process') }
  $p = Start-Process $exe -ArgumentList $argumentos -WorkingDirectory $dir -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput (Join-Path $LogDir "$nombre.out.log") -RedirectStandardError (Join-Path $LogDir "$nombre.err.log")
  foreach ($k in $vars.Keys) { Remove-Item "Env:$k" -ErrorAction SilentlyContinue }
  $Pids[$nombre] = $p.Id; ($Pids | ConvertTo-Json) | Set-Content $PidFile
  Esperar $nombre $ready $segundos
}
function IniciarDotnet($nombre, $dir, $dll, $vars, $ready, $segundos = 300) { Iniciar $nombre $dir 'dotnet' @($dll) $vars $ready $segundos }
function IniciarFront($nombre, $dir, $puerto, $vars, $ready) {
  # Next del propio paquete si existe; si no, el del workspace raiz (pnpm).
  $bin = Join-Path $dir 'node_modules\next\dist\bin\next'
  if (-not (Test-Path $bin)) { $bin = Join-Path $Raiz 'node_modules\next\dist\bin\next' }
  # --webpack: con Turbopack el watcher recompila al escribir .next y la pestaña entra en bucle de recarga.
  Iniciar $nombre $dir $Node @("`"$bin`"", 'dev', '--webpack', '--port', "$puerto", '-H', '127.0.0.1') $vars $ready 400
}

# Antes de arrancar core-api: quitar el cliente svc-tramites para que core-api lo recree con el secreto de .env.local.
$env:PGPASSWORD = $clave
& $Psql -h 127.0.0.1 -U postgres -d flit_local -v ON_ERROR_STOP=1 -tAc "delete from identity.oidc_applications where client_id='svc-tramites'" | Out-Null
Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue

IniciarDotnet 'core-api' "$Raiz\services\core-api\src\Flit.Api\bin\Debug\net10.0" 'Flit.Api.dll' @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = "http://127.0.0.1:$pApi"; 'Jwt__PersistSigningKey' = 'true'; 'Jwt__SigningKeyId' = 'flit-oidc-signing-v1'
  ConnectionStrings__Core = $CsPlat
  Ict__GrpcPort = $pGrpc
  Suite__Oidc__Enabled = 'true'
  Suite__Hosts__Overrides__plataforma = $hub
  Suite__Hosts__Overrides__tramites = 'http://127.0.0.1:3000'
  'Suite__Oidc__ExtraRedirectUris__tramites__0' = 'http://127.0.0.1:3000/auth/callback'
  Suite__Hosts__Overrides__iruc = $front
  'Suite__Oidc__ExtraRedirectUris__iruc__0' = "$front/auth/callback"
  'Suite__Oidc__ExtraRedirectUris__iruc__1' = 'https://oauth.pstmn.io/v1/callback'
  'Suite__Oidc__ServiceClients__svc-iruc__Secret' = $sec
  # SOLO LOCAL (Epica #14780): IRUC consulta proveedores por core-consultas, que exige el scope platform.consultas.
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__0' = 'platform.consultas.admin'
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__1' = 'platform.consultas'
  # Lista de compañías de IRUC: la pide a core-identity (EmpresasService), que exige este scope.
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__2' = 'platform.identidad.empresas'
  # Gestión de clientes de API de IRUC: core-iruc llama a core-api (/api/v1/service/iruc) con este scope.
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__3' = 'platform.iruc.integraciones'
  'Suite__Oidc__ServiceClients__svc-api-externa__Secret' = $secApiExt
  'Suite__Oidc__ServiceClients__svc-api-externa__Scopes__0' = 'platform.iruc.consulta.externa'
  'Suite__Oidc__ServiceClients__svc-tramites__Secret' = $secTram
  'Suite__Oidc__ServiceClients__svc-consultas__Secret' = $secCons
  Platform__ServiceClient__ClientId = 'svc-tramites'
  # Consulta por API: core-api llama a core-iruc con el token de svc-api-externa (pedido a identidad).
  'Iruc__BaseUrl' = "http://127.0.0.1:$pIruc/"
  'Iruc__ServiceClient__ClientId' = 'svc-api-externa'
  'Iruc__ServiceClient__ClientSecret' = $secApiExt
  'Iruc__ServiceClient__TokenEndpoint' = 'http://127.0.0.1:4025/connect/token'
  Platform__ServiceClient__ClientSecret = $secTram
  Platform__ServiceClient__TokenEndpoint = "http://127.0.0.1:$pApi/connect/token"
  Platform__Messaging__ConnectionString = $Amqp
  Consultas__Remoto__Address = "http://127.0.0.1:$pConsGrpc"
  Biometrics__Provider = 'mock'
  Kyverum__ApiKey = ''
} "http://127.0.0.1:$pApi/health/ready" 900

$env:PGPASSWORD = $clave
& $Psql -h 127.0.0.1 -U postgres -d flit_local -v ON_ERROR_STOP=1 -v "iruc_url=$front" -f (Join-Path $PSScriptRoot 'dev-iruc-identidad.sql')
if ($LASTEXITCODE) { throw 'dev-iruc-identidad.sql fallo' }

IniciarDotnet 'gateway' "$Raiz\services\core-api\src\Flit.Gateway\bin\Debug\net10.0" 'Flit.Gateway.dll' @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = "http://127.0.0.1:$pGw"
  'ReverseProxy__Clusters__core-api-cluster__Destinations__core-api-1__Address' = "http://127.0.0.1:$pApi/"
  'ReverseProxy__Clusters__core-iruc-cluster__Destinations__core-iruc-1__Address' = "http://127.0.0.1:$pIruc/"
  'ReverseProxy__Clusters__core-consultas-cluster__Destinations__core-consultas-1__Address' = "http://127.0.0.1:$pCons/"
  # Login y refresh (/connect/*): sin estas dos, el cluster de identidad apunta a los nombres de Docker (core-identity:4025,
  # core-api:4003), no resuelven en local, el refresh falla y la sesión de IRUC se borra justo después de entrar.
  'ReverseProxy__Clusters__core-identity-cluster__Destinations__a-core-identity__Address' = "http://127.0.0.1:4025/"
  'ReverseProxy__Clusters__core-identity-cluster__Destinations__b-core-api__Address' = "http://127.0.0.1:$pApi/"
  Cors__AllowedOrigins__0 = $front
} "http://127.0.0.1:$pGw/.well-known/openid-configuration"

IniciarDotnet 'core-consultas' "$Raiz\services\core-consultas\src\Flit.Consultas.Api\bin\Debug\net10.0" 'Flit.Consultas.Api.dll' @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = "http://127.0.0.1:$pCons"
  ConnectionStrings__Servicio = $Cs
  'Servicio__GrpcPort' = $pConsGrpc
  'Platform__Auth__JwksUri' = "http://127.0.0.1:$pApi/.well-known/jwks.json"
  'Platform__Auth__Issuers__0' = "$hub/"   # el emisor publica el issuer con barra final
  'Platform__ServiceClient__ClientSecret' = $secCons
  'Platform__ServiceClient__TokenEndpoint' = "http://127.0.0.1:$pApi/connect/token"
  'Platform__Messaging__ConnectionString' = $Amqp
  'Consultas__Cupos__Habilitado' = 'true'
  # Consulta externa configurable (ADR-0065, opción B). SOLO LOCAL: el proveedor de prueba escucha en 127.0.0.1.
  'Consultas__ConsultaExterna__Habilitado' = 'true'
  'Consultas__ConsultaExterna__PermitirRedesPrivadas' = 'true'
  'Consultas__Credenciales__Llaves__1' = $llave
  'Consultas__Credenciales__VersionActiva' = '1'
  # Proveedores externos en mock (sin llaves reales). KYVERUM_RUNT_API_KEY solo es un marcador para que arranque: RUNT no tiene modo mock.
  'VERIFIK_VEHICLE_MODE' = 'mock'; 'KYVERUM_RUNT_API_KEY' = 'LOCAL-NO-REAL-marcador'
} "http://127.0.0.1:$pCons/health"

# core-identity: gRPC de empresas (EmpresasService, 8083) para la lista de compañías de IRUC. Mismo bloque Suite__Oidc__ que core-api
# (si difieren, se pisan los clientes de login al arrancar; ver docs/diagnosticos/guia-entorno-local-suite.md).
IniciarDotnet 'core-identity' "$Raiz\services\core-identity\src\Flit.Identity.Api\bin\Debug\net10.0" 'Flit.Identity.Api.dll' @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = 'http://127.0.0.1:4025'; 'Jwt__PersistSigningKey' = 'true'; 'Jwt__SigningKeyId' = 'flit-oidc-signing-v1'
  ConnectionStrings__Core = $CsPlat
  Identidad__GrpcPort = '8083'
  Suite__Oidc__Enabled = 'true'
  Suite__Hosts__Overrides__plataforma = $hub
  Suite__Hosts__Overrides__iruc = $front
  'Suite__Oidc__ExtraRedirectUris__iruc__0' = "$front/auth/callback"
  'Suite__Oidc__ExtraRedirectUris__iruc__1' = 'https://oauth.pstmn.io/v1/callback'
  'Suite__Oidc__ServiceClients__svc-iruc__Secret' = $sec
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__0' = 'platform.consultas.admin'
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__1' = 'platform.consultas'
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__2' = 'platform.identidad.empresas'
  'Suite__Oidc__ServiceClients__svc-iruc__Scopes__3' = 'platform.iruc.integraciones'
  'Suite__Oidc__ServiceClients__svc-api-externa__Secret' = $secApiExt
  'Suite__Oidc__ServiceClients__svc-api-externa__Scopes__0' = 'platform.iruc.consulta.externa'
  'Suite__Oidc__ServiceClients__svc-tramites__Secret' = $secTram
  'Suite__Oidc__ServiceClients__svc-consultas__Secret' = $secCons
} 'http://127.0.0.1:4025/health/ready' 300

IniciarDotnet 'core-iruc' "$Raiz\services\core-iruc\src\Flit.Iruc.Api\bin\Debug\net10.0" 'Flit.Iruc.Api.dll' @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = "http://127.0.0.1:$pIruc"
  ConnectionStrings__Servicio = $Cs
  'Servicio__GrpcPort' = $pIrucGrpc
  'Iruc__Identidad__Address' = 'http://127.0.0.1:8083'
  # Gestión de clientes de API de IRUC: core-api (rutas de servicio de integraciones) en la dirección local.
  'Integraciones__CoreApiBaseUrl' = "http://127.0.0.1:$pApi/"
  'Platform__ServiceClient__ClientSecret' = $sec
  'Platform__ServiceClient__TokenEndpoint' = "http://127.0.0.1:$pApi/connect/token"
  'Platform__Auth__JwksUri' = "http://127.0.0.1:$pApi/.well-known/jwks.json"
  'Platform__Auth__Issuers__0' = "$hub/"   # el emisor publica el issuer con barra final
  # El identity emite los tokens de usuario con este issuer (Suite:Identity:Issuer): el login por API de Super Admin lo usa.
  'Platform__Auth__Issuers__1' = 'https://api.flit.co'
  'Platform__Messaging__ConnectionString' = $Amqp
  'Iruc__Consultas__Address' = "http://127.0.0.1:$pConsGrpc"
  'Iruc__Credenciales__Llaves__1' = $llave
  'Iruc__Credenciales__VersionActiva' = '1'
  # SOLO LOCAL: el proveedor de consulta de prueba escucha en 127.0.0.1 (mock-proveedor.cjs).
  'Iruc__Proveedores__PermitirRedesPrivadas' = 'true'
} "http://127.0.0.1:$pIruc/health/ready"

# Proveedor de consulta FICTICIO (mock-proveedor.cjs) para el E2E; no es un proveedor real.
Iniciar 'mock-proveedor' $PSScriptRoot $Node @("`"$(Join-Path $PSScriptRoot 'mock-proveedor.cjs')`"", '4090') @{} 'http://127.0.0.1:4090/_registro' 60

IniciarFront 'hub' "$Raiz\frontend-hub" 4022 @{
  CORE_API_ORIGIN = "http://127.0.0.1:$pGw"; FLIT_HUB_URL = $hub
} "$hub/login"

IniciarFront 'frontend-iruc' "$Raiz\frontend-iruc" 4040 @{
  CORE_API_ORIGIN = "http://127.0.0.1:$pGw"; FLIT_HUB_URL = $hub; TRAMITES_URL = 'http://127.0.0.1:3000'
  # Dirección pública de la API externa: la muestran los ejemplos de «Cómo integrar» y «Cómo consultarlo por API».
  NEXT_PUBLIC_IRUC_API_EXTERNA_URL = "http://127.0.0.1:$pGw"
  # Inicio de sesión (identidad) para pedir el token desde Postman: la guía de «Probar por API» la muestra.
  NEXT_PUBLIC_IRUC_IDENTIDAD_URL = $hub
} "$front/healthz"

Write-Host "Stack IRUC arriba. Logs: $LogDir"
