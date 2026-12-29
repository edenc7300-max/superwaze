$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

Write-Host "=== RAMI_LEVY before ==="
& (Join-Path $root "scripts\check_data_coverage.ps1") -Chain RAMI_LEVY

Write-Host ""
Write-Host "=== Importing RAMI_LEVY, one store ==="
& (Join-Path $root "scripts\run_etl_docker.ps1") -Chain RAMI_LEVY -MaxStores 1

Write-Host ""
Write-Host "=== RAMI_LEVY after ==="
& (Join-Path $root "scripts\check_data_coverage.ps1") -Chain RAMI_LEVY
