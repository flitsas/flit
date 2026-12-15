<#
.SYNOPSIS
  Levanta la pila LOCAL de la suite E2E de la carga masiva de documentos (HU #15019, Epica #14676) con piezas AISLADAS:
  file-manager simulado, (opcional) OCR simulado que falla, core-api del worktree y el frontend en `next dev`.
  Nada sale a PDN: FileManager__BaseUrl apunta al stub y ningun proveedor de OCR real tiene llave.

.DESCRIPTION
  -Ocr mock  : Ocr:Provider=mock (default). Sin llamadas externas.
  -Ocr falla : Ocr:Provider=anthropic con una llave FICTICIA y Anthropic__BaseUrl hacia un stub local que responde 500
               (es el AC «OCR falla»). Ningun otro proveedor tiene llave, asi que el router no tiene a quien llamar.
  Guarda los PID exactos en <LogDir>/pids.json; apagar.ps1 los cierra POR PID. Puertos por defecto (no usa el 3000):
  API 4503, frontend 3510, file-manager 4599, OCR simulado 4598.

  Uso (desde frontend/):  pwsh -File e2e-carga-documentos/levantar.ps1 [-Ocr mock|falla] [-SoloApi]
#>
param(
  [ValidateSet('mock', 'falla')][string]$Ocr = 'mock',
  [int]$ApiPort = 4503, [int]$FrontPort = 3510, [int]$FmPort = 4599, [int]$OcrPort = 4598,
  [string]$LogDir = (Join-Path $env:TEMP 'flit-carga-documentos-e2e-logs'),
  [string]$Db = 'flit_v2_local', [string]$PgClave = 'flitdb',
  [switch]$SoloApi
)
$ErrorActionPreference = 'Stop'
$Aqui = $PSScriptRoot
$Frontend = (Resolve-Path (Join-Path $Aqui '..')).Path
$Raiz = (Resolve-Path (Join-Path $Frontend '..')).Path
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$PidFile = Join-Path $LogDir 'pids.json'
$Pids = [ordered]@{}
if (Test-Path $PidFile) { foreach ($p in (Get-Content $PidFile -Raw | ConvertFrom-Json).PSObject.Properties) { $Pids[$p.Name] = [int]$p.Value } }

function Puerto-Libre([int]$puerto) { -not (Get-NetTCPConnection -State Listen -LocalPort $puerto -ErrorAction SilentlyContinue) }
function Esperar([string]$url, [int]$seg) {
  $limite = (Get-Date).AddSeconds($seg)
  while ((Get-Date) -lt $limite) {
    try { $r = Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 5 -SkipHttpErrorCheck; if ($r.StatusCode -lt 500) { return $true } } catch { }
    Start-Sleep -Seconds 2
  }
  $false
}
function Iniciar([string]$nombre, [string]$dir, [string]$exe, [string[]]$args_, [hashtable]$vars, [int]$puerto, [string]$ready, [int]$espera = 180) {
  Write-Host "== $nombre (puerto $puerto)" -ForegroundColor Cyan
  if ($Pids.Contains($nombre) -and (Get-Process -Id $Pids[$nombre] -ErrorAction SilentlyContinue)) { Write-Host "   ya corre (PID $($Pids[$nombre]))" -ForegroundColor Yellow; return }
  if (-not (Puerto-Libre $puerto)) { throw "El puerto $puerto ya esta en uso por un proceso que no es de esta suite; no se toca." }
  foreach ($k in $vars.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$vars[$k], 'Process') }
  $proc = Start-Process -FilePath $exe -ArgumentList $args_ -WorkingDirectory $dir -PassThru -WindowStyle Hidden `
    -RedirectStandardOutput (Join-Path $LogDir "$nombre.out.log") -RedirectStandardError (Join-Path $LogDir "$nombre.err.log")
  foreach ($k in $vars.Keys) { Remove-Item -LiteralPath "Env:$k" -ErrorAction SilentlyContinue }
  $Pids[$nombre] = $proc.Id
  ($Pids | ConvertTo-Json) | Set-Content -Path $PidFile -Encoding utf8
  if (-not (Esperar $ready $espera)) { throw "$nombre no respondio en ${espera}s. Mira $LogDir" }
  Write-Host "   PID $($proc.Id) listo" -ForegroundColor Green
}

# 1. Almacenamiento simulado (SIEMPRE antes que la API: nada se sube a PDN).
Iniciar 'stub-filemanager' $Aqui 'node' @('stub-filemanager.mjs') @{ STUB_FM_PORT = "$FmPort" } $FmPort "http://127.0.0.1:$FmPort/healthz" 30

# 2. OCR: mock (sin red) o un stub que falla.
$ocrVars = @{ Ocr__Provider = 'mock' }
if ($Ocr -eq 'falla') {
  Iniciar 'stub-ocr-falla' $Aqui 'node' @('stub-ocr-falla.mjs') @{ STUB_OCR_PORT = "$OcrPort" } $OcrPort "http://127.0.0.1:$OcrPort/healthz" 30
  $ocrVars = @{ Ocr__Provider = 'anthropic'; Anthropic__BaseUrl = "http://127.0.0.1:$OcrPort"; Anthropic__ApiKey = 'llave-ficticia-e2e-no-es-real'; Anthropic__TimeoutSeconds = '5' }
}

# 3. core-api del worktree (migra la base local si faltan los DDL 216/217: Database:AutoMigrate).
$api = Join-Path $Raiz 'services\core-api\src\Flit.Api\bin\Debug\net10.0'
if (-not (Test-Path (Join-Path $api 'Flit.Api.dll'))) { throw "Falta compilar: dotnet build services/core-api/src/Flit.Api" }
$apiVars = @{
  ASPNETCORE_ENVIRONMENT = 'Development'; ASPNETCORE_URLS = "http://127.0.0.1:$ApiPort"
  ConnectionStrings__Core = "Host=localhost;Port=5432;Database=$Db;Username=postgres;Password=$PgClave"
  FileManager__BaseUrl = "http://127.0.0.1:$FmPort/"
  Platform__ServiceClient__ClientSecret = 'secreto-local-e2e'
  Platform__ServiceClient__TokenEndpoint = "http://127.0.0.1:$ApiPort/connect/token"
  Tramites__Bus__Habilitado = 'true'
  Biometrics__Provider = 'mock'
  Smtp__Host = ' '; Smtp__UseConsoleWhenNoHost = 'true'
  VERIFIK_VEHICLE_MODE = 'mock'; VERIFIK_CONDUCTOR_MODE = 'mock'; VERIFIK_SIMIT_MODE = 'mock'; VERIFIK_RNMC_MODE = 'mock'; VERIFIK_RUES_MODE = 'mock'
} + $ocrVars
Iniciar 'core-api' $api 'dotnet' @('Flit.Api.dll') $apiVars $ApiPort "http://127.0.0.1:$ApiPort/health/ready" 300

if (-not $SoloApi) {
  $next = (Resolve-Path (Join-Path $Frontend 'node_modules\next\dist\bin\next')).Path
  Iniciar 'frontend' $Frontend 'node' @("`"$next`"", 'dev', '--port', "$FrontPort", '-H', 'localhost') @{
    CORE_API_ORIGIN = "http://127.0.0.1:$ApiPort"; NEXT_TELEMETRY_DISABLED = '1'
  } $FrontPort "http://localhost:$FrontPort/login" 240
}
Write-Host "`nListo. PIDs en $PidFile ; logs en $LogDir" -ForegroundColor Green
Get-Content $PidFile
