param(
    [string]$Chain = "",
    [switch]$AllSupported,
    [switch]$SkipPromos,
    [int]$MaxStores = 0,
    [switch]$DiscoverOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$compose = Join-Path $root "docker\docker-compose.yml"

$etlArgs = @()
if ($Chain) {
    $etlArgs += @("--chain", $Chain.ToUpperInvariant())
} elseif ($AllSupported) {
    $etlArgs += "--all-supported"
} else {
    $etlArgs += "--chain"
    $etlArgs += "RAMI_LEVY"
}

if ($SkipPromos) { $etlArgs += "--skip-promos" }
if ($DiscoverOnly) { $etlArgs += "--discover-only" }
if ($MaxStores -gt 0) { $etlArgs += @("--max-stores", "$MaxStores") }

docker compose -f $compose --profile etl run --rm etl ./scripts/docker_etl.sh @etlArgs
