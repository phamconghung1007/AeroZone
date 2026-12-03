#Requires -Version 7
param(
    [ValidateRange(1024, 65535)][int] $Port = 18080,
    [ValidateRange(1024, 65535)][int] $HttpsPort = 18443,
    [string] $TlsDirectory = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'AeroZone/DevelopmentTls')
)
. "$PSScriptRoot/db-common.ps1"
. "$PSScriptRoot/https-common.ps1"

Assert-LocalDocker
if (-not (Test-OwnedSqlContainer) -or -not (Test-OwnedSqlVolume) -or
    (Invoke-Docker inspect --format '{{.State.Health.Status}}' aerozone-sql) -ne 'healthy') {
    throw 'Start the existing AeroZone SQL development container and verify its database first.'
}

$compose = @('compose', '--file', (Join-Path $DbRoot 'compose.yml'), '--env-file', $DbEnvFile)
if ($Port -eq $HttpsPort) { throw 'HTTP and HTTPS require different host ports.' }
$bindings = @(Invoke-Docker ps --filter 'label=com.docker.compose.project=aerozone' --filter 'label=com.docker.compose.service=web' --format '{{.Ports}}')
foreach ($binding in @(@($Port, 8080), @($HttpsPort, 8443))) {
    $hostPort, $containerPort = $binding
    $listeners = @(Get-NetTCPConnection -LocalPort $hostPort -State Listen -ErrorAction SilentlyContinue)
    if ($listeners.Count -and -not ($bindings -match "127\.0\.0\.1:${hostPort}->${containerPort}/tcp")) {
        throw "TCP port $hostPort already has an unrelated listener."
    }
}

$tlsDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($TlsDirectory)
if (-not (Test-Path -LiteralPath (Join-Path $tlsDirectory 'localhost.pfx') -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $tlsDirectory 'pfx-password') -PathType Leaf)) {
    throw 'Run scripts/https-setup.ps1 first.'
}
$tlsPassword = [IO.File]::ReadAllText((Join-Path $tlsDirectory 'pfx-password'))
if ($tlsPassword -cnotmatch '^[0-9A-F]{64}$') { throw 'Invalid development PFX configuration.' }
$expectedThumbprint = Get-DevelopmentPfxThumbprint (Join-Path $tlsDirectory 'localhost.pfx') $tlsPassword
$secrets = Read-DbSecrets
$settings = @{
    AEROZONE_WEB_PORT = [string]$Port
    AEROZONE_HTTPS_PORT = [string]$HttpsPort
    AEROZONE_TLS_DIRECTORY = $tlsDirectory
    AEROZONE_TLS_PASSWORD = $tlsPassword
    MSSQL_SA_PASSWORD = $secrets.MSSQL_SA_PASSWORD
    AEROZONE_APP_DB_PASSWORD = $secrets.AEROZONE_APP_DB_PASSWORD
}
$previous = @{}
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    Invoke-Docker @compose config --quiet
    Invoke-Docker @compose up -d --no-deps --build --wait --wait-timeout 120 web
    $servedThumbprint = $null
    try { $servedThumbprint = Get-ServedLocalhostThumbprint $HttpsPort }
    catch { Write-Host 'Initial HTTPS validation failed. Recreating only the Web service and verifying again.' }
    if ($servedThumbprint -cne $expectedThumbprint) {
        Invoke-Docker @compose up -d --no-deps --force-recreate --wait --wait-timeout 120 web
        $servedThumbprint = Get-ServedLocalhostThumbprint $HttpsPort
    }
    if ($servedThumbprint -cne $expectedThumbprint) {
        throw "Web serves certificate $servedThumbprint but the trusted PFX contains $expectedThumbprint."
    }
    Write-Host "AeroZone Web is ready on https://localhost:$HttpsPort/ (trusted certificate $servedThumbprint)."
}
finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
