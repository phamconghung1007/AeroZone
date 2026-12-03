#Requires -Version 7
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Run development certificate setup on the Windows Docker Desktop host.' }
. "$PSScriptRoot/https-common.ps1"

dotnet dev-certs https --trust
if ($LASTEXITCODE -ne 0) { throw "Development certificate trust failed (exit $LASTEXITCODE)." }
dotnet dev-certs https --check --trust
if ($LASTEXITCODE -ne 0) { throw 'A trusted development certificate is required.' }

$directory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'AeroZone/DevelopmentTls'
$null = New-Item -ItemType Directory -Force -Path $directory
$trusted = @(Get-ChildItem Cert:/CurrentUser/Root | Select-Object -ExpandProperty Thumbprint)
$certificate = Get-ChildItem Cert:/CurrentUser/My | Where-Object {
    $_.Thumbprint -in $trusted -and (Test-LocalhostDevelopmentCertificate $_)
} | Sort-Object NotAfter, Thumbprint -Descending | Select-Object -First 1
if (-not $certificate) { throw 'Trusted exportable localhost development certificate not found.' }

$export = Join-Path $directory 'localhost.pfx'
$passwordPath = Join-Path $directory 'pfx-password'
if ((Test-Path -LiteralPath $export -PathType Leaf) -and (Test-Path -LiteralPath $passwordPath -PathType Leaf)) {
    $savedPassword = [IO.File]::ReadAllText($passwordPath)
    $savedThumbprint = $null
    try { $savedThumbprint = Get-DevelopmentPfxThumbprint $export $savedPassword }
    catch { Write-Host 'Replacing the local AeroZone PFX because it could not be verified.' }
    if ($savedPassword -cmatch '^[0-9A-F]{64}$' -and $savedThumbprint -ceq $certificate.Thumbprint) {
        Write-Host "Existing trusted AeroZone PFX verified ($savedThumbprint)."
        return
    }
}

$password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$bundle = [Security.Cryptography.X509Certificates.X509Certificate2Collection]::new()
$null = $bundle.Add($certificate)
[IO.File]::WriteAllBytes($export, $bundle.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pkcs12, $password))
[IO.File]::WriteAllText($passwordPath, $password)
$exportedThumbprint = Get-DevelopmentPfxThumbprint $export $password
if ($exportedThumbprint -cne $certificate.Thumbprint) { throw 'Exported PFX does not match the selected certificate.' }
Write-Host "Trusted AeroZone PFX exported outside the repository ($exportedThumbprint)."
