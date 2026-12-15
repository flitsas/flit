<# Cierra SOLO los procesos que levantar.ps1 inicio (por PID, con su arbol de hijos). No toca nada mas. #>
param([string]$LogDir = (Join-Path $env:TEMP 'flit-carga-documentos-e2e-logs'))
$PidFile = Join-Path $LogDir 'pids.json'
if (-not (Test-Path $PidFile)) { Write-Host 'No hay pids.json: nada que apagar.'; return }
foreach ($p in (Get-Content $PidFile -Raw | ConvertFrom-Json).PSObject.Properties) {
  $id = [int]$p.Value
  if (Get-Process -Id $id -ErrorAction SilentlyContinue) {
    & taskkill /PID $id /T /F | Out-Null
    Write-Host "detenido $($p.Name) PID $id"
  } else { Write-Host "ya no corria $($p.Name) PID $id" }
}
Remove-Item $PidFile -Force
