#Requires -Version 7
. "$PSScriptRoot/db-common.ps1"

Assert-LocalDocker
if (Test-OwnedSqlContainer) {
    Invoke-Docker stop aerozone-sql
    Write-Host 'Stopped aerozone-sql. The named volume is retained.'
}
