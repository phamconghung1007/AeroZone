Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:DbRoot = Split-Path -Parent $PSScriptRoot
$script:DbEnvFile = Join-Path $DbRoot '.env'
$script:DbComposeFile = Join-Path $DbRoot 'compose.sql.yml'

function Invoke-Docker {
    & docker @args
    if ($LASTEXITCODE -ne 0) { throw "Docker command failed (exit $LASTEXITCODE)." }
}

function Assert-LocalDocker {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw 'Docker CLI unavailable. Open Docker Desktop with Linux containers and retry.'
    }
    $endpoint = if ($env:DOCKER_HOST -and -not $env:DOCKER_CONTEXT) {
        $env:DOCKER_HOST
    } else {
        Invoke-Docker context inspect (Invoke-Docker context show) --format '{{.Endpoints.docker.Host}}'
    }
    if ($endpoint -notin @('npipe:////./pipe/docker_engine', 'npipe:////./pipe/dockerDesktopLinuxEngine')) {
        throw 'Select the local Docker Desktop context before running AeroZone scripts.'
    }
    if ((Invoke-Docker info --format '{{.OSType}}/{{.Architecture}}') -notin @('linux/x86_64', 'linux/amd64')) {
        throw 'AeroZone SQL requires the local Linux amd64 Docker engine.'
    }
}

function Test-OwnedSqlContainer {
    $containers = @(Invoke-Docker ps -a --filter 'name=^/aerozone-sql$' --format '{{.Names}}')
    if ('aerozone-sql' -notin $containers) { return $false }
    $format = '{{index .Config.Labels "org.aerozone.scope"}}|{{index .Config.Labels "com.docker.compose.project"}}|{{.Config.Image}}|{{.Config.Hostname}}'
    if ((Invoke-Docker inspect --format $format aerozone-sql) -ne 'local-sql-dev|aerozone|mcr.microsoft.com/mssql/server:2022-latest|aerozone-sql') {
        throw 'The existing aerozone-sql container differs from the expected development configuration.'
    }
    $mount = Invoke-Docker inspect --format '{{range .Mounts}}{{.Type}}:{{.Name}}:{{.Destination}}:{{.RW}}{{println}}{{end}}' aerozone-sql
    $binding = Invoke-Docker inspect --format '{{range $port, $bindings := .HostConfig.PortBindings}}{{range $bindings}}{{$port}}:{{.HostIp}}:{{.HostPort}}{{println}}{{end}}{{end}}' aerozone-sql
    if (@($mount | Where-Object { $_ }).Count -ne 1 -or 'volume:aerozone-sql-data:/var/opt/mssql:true' -notin @($mount) -or
        @($binding | Where-Object { $_ }).Count -ne 1 -or '1433/tcp:127.0.0.1:14330' -notin @($binding)) {
        throw 'The existing SQL container has an unexpected mount or port binding.'
    }
    return $true
}

function Test-OwnedSqlVolume {
    $volumes = @(Invoke-Docker volume ls --filter 'name=^aerozone-sql-data$' --format '{{.Name}}')
    if ('aerozone-sql-data' -notin $volumes) { return $false }
    $format = '{{index .Labels "org.aerozone.scope"}}|{{index .Labels "com.docker.compose.project"}}|{{index .Labels "com.docker.compose.volume"}}|{{.Driver}}'
    if ((Invoke-Docker volume inspect aerozone-sql-data --format $format) -ne 'local-sql-dev|aerozone|sql-data|local') {
        throw 'The existing aerozone-sql-data volume is not owned by the AeroZone development Compose project.'
    }
    return $true
}

function Read-DbSecrets {
    if (-not (Test-Path -LiteralPath $DbEnvFile -PathType Leaf)) {
        throw 'Local .env is missing. Run scripts/db-start.ps1 for a new isolated database.'
    }
    $values = @{}
    foreach ($line in Get-Content -LiteralPath $DbEnvFile) {
        if ($line -match '^(MSSQL_SA_PASSWORD|AEROZONE_APP_DB_PASSWORD)=(Az9_[0-9A-F]{48})$') {
            if ($values.ContainsKey($Matches[1])) { throw 'Duplicate database setting in .env.' }
            $values[$Matches[1]] = $Matches[2]
        }
    }
    if ($values.Count -ne 2 -or $values.MSSQL_SA_PASSWORD -eq $values.AEROZONE_APP_DB_PASSWORD) {
        throw 'The ignored .env must contain two distinct generated AeroZone database passwords.'
    }
    return $values
}

function New-DbConnectionString([string] $Database, [string] $Login, [string] $Password) {
    "Server=127.0.0.1,14330;Database=$Database;User Id=$Login;Password=$Password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5;"
}
