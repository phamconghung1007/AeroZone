#Requires -Version 7
. "$PSScriptRoot/db-common.ps1"

Assert-LocalDocker
$exists = Test-OwnedSqlContainer
$volumeExists = Test-OwnedSqlVolume
if ($exists -and -not $volumeExists) { throw 'SQL container volume is missing.' }
if (-not $exists -or (Invoke-Docker inspect --format '{{.State.Running}}' aerozone-sql) -ne 'true') {
    $listeners = @(netstat -ano -p tcp | Where-Object { $_ -match '^\s*TCP\s+\S+:14330\s+\S+\s+LISTENING\s+\d+\s*$' })
    if ($listeners.Count) {
        $listeners | Write-Host
        throw 'TCP port 14330 is already in use. The existing listener was left running.'
    }
}

if (-not (Test-Path -LiteralPath $DbEnvFile)) {
    if ($exists -or $volumeExists) { throw 'Recover the original ignored .env before reusing existing SQL data.' }
    git -C $DbRoot check-ignore --quiet -- .env
    if ($LASTEXITCODE -ne 0) { throw '.env must be ignored by Git.' }
    $sa = 'Az9_' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $app = 'Az9_' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $stream = [IO.File]::Open($DbEnvFile, [IO.FileMode]::CreateNew)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes("MSSQL_SA_PASSWORD=$sa`nAEROZONE_APP_DB_PASSWORD=$app`n")
        $stream.Write($bytes)
    } finally { $stream.Dispose() }
}
$secrets = Read-DbSecrets
$previous = $env:MSSQL_SA_PASSWORD
try {
    $env:MSSQL_SA_PASSWORD = $secrets.MSSQL_SA_PASSWORD
    Invoke-Docker compose --file $DbComposeFile --env-file $DbEnvFile up -d --no-recreate --wait --wait-timeout 240 sql
} finally { $env:MSSQL_SA_PASSWORD = $previous }

if (-not (Test-OwnedSqlContainer) -or -not (Test-OwnedSqlVolume)) { throw 'The started Docker resources failed ownership verification.' }
Invoke-Docker exec aerozone-sql sh -c 'test -x /opt/mssql-tools18/bin/sqlcmd && SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 5 -h -1 -W -Q "SET NOCOUNT ON; SELECT @@SERVERNAME, SERVERPROPERTY(''ProductVersion''), SERVERPROPERTY(''Edition'');"'
$id = Invoke-Docker inspect --format '{{.Image}}' aerozone-sql
Invoke-Docker image inspect $id --format '{{.Os}}/{{.Architecture}} {{json .RepoDigests}}'
Invoke-Docker ps --filter 'name=^/aerozone-sql$' --format '{{.Names}} {{.Status}} {{.Ports}}'
