#Requires -Version 7
param([ValidateRange(1024, 65535)][int] $Port = 8080)
. "$PSScriptRoot/db-common.ps1"

Assert-LocalDocker
if (-not (Test-OwnedSqlContainer) -or -not (Test-OwnedSqlVolume) -or
    (Invoke-Docker inspect --format '{{.State.Health.Status}}' aerozone-sql) -ne 'healthy') {
    throw 'Start the existing AeroZone SQL development container and verify its database first.'
}

$compose = @('compose', '--file', (Join-Path $DbRoot 'compose.yml'), '--env-file', $DbEnvFile)
$ownedBinding = @(Invoke-Docker ps --filter 'label=com.docker.compose.project=aerozone' --filter 'label=com.docker.compose.service=web' --format '{{.Ports}}') -match "127\.0\.0\.1:${Port}->8080/tcp"
$listeners = @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
if ($listeners.Count -and -not $ownedBinding) {
    throw "TCP port $Port already has a listener. Pass -Port with an unused loopback port."
}

$secrets = Read-DbSecrets
$previousPort = $env:AEROZONE_WEB_PORT
$previousSa = $env:MSSQL_SA_PASSWORD
$previousApp = $env:AEROZONE_APP_DB_PASSWORD
try {
    $env:AEROZONE_WEB_PORT = [string]$Port
    $env:MSSQL_SA_PASSWORD = $secrets.MSSQL_SA_PASSWORD
    $env:AEROZONE_APP_DB_PASSWORD = $secrets.AEROZONE_APP_DB_PASSWORD
    Invoke-Docker @compose config --quiet
    Invoke-Docker @compose up -d --no-deps --build --wait --wait-timeout 120 web
    Write-Host "AeroZone Web is ready on http://127.0.0.1:$Port/"
}
finally {
    $env:AEROZONE_WEB_PORT = $previousPort
    $env:MSSQL_SA_PASSWORD = $previousSa
    $env:AEROZONE_APP_DB_PASSWORD = $previousApp
}
