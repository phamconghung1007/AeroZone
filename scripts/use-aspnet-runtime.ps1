#Requires -Version 7
# Dot-source from a Windows x64 shell to run the pinned SDK with the approved runtime pair.
if (-not $IsWindows -or [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Use the Microsoft ASP.NET Core 8.0.34 runtime for this operating system and architecture.'
}

$azRuntimeRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/dotnet-8.0.34'
$azSdkRoot = Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
if (-not (Test-Path -LiteralPath (Join-Path $azSdkRoot 'sdk/8.0.424'))) { throw 'The pinned SDK 8.0.424 must be installed.' }
if (-not (Test-Path -LiteralPath (Join-Path $azRuntimeRoot 'dotnet.exe'))) {
    $azArchive = Join-Path (Split-Path -Parent $azRuntimeRoot) 'aspnetcore-runtime-8.0.34-win-x64.zip'
    $azChecksum = 'c19f5562ffff4dcbf4781e85d0d4601d7d5b557bdbdc3ebdeeeef0c87f5a1f6075cb8b47d230d385918309440bc12387b70b595305b492dc4d71bd40c7b17b01'
    New-Item -ItemType Directory -Force -Path $azRuntimeRoot | Out-Null
    if (-not (Test-Path -LiteralPath $azArchive)) {
        Invoke-WebRequest 'https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/8.0.34/aspnetcore-runtime-8.0.34-win-x64.zip' -OutFile $azArchive
    }
    if ((Get-FileHash -LiteralPath $azArchive -Algorithm SHA512).Hash -ine $azChecksum) { throw 'The Microsoft ASP.NET Core runtime archive checksum did not match.' }
    Expand-Archive -LiteralPath $azArchive -DestinationPath $azRuntimeRoot
    foreach ($azSdkDirectory in 'sdk', 'sdk-manifests', 'packs') {
        $azDirectory = Join-Path $azRuntimeRoot $azSdkDirectory
        if (-not (Test-Path -LiteralPath $azDirectory)) {
            New-Item -ItemType Junction -Path $azDirectory -Target (Join-Path $azSdkRoot $azSdkDirectory) | Out-Null
        }
    }
}
$env:DOTNET_ROOT = $azRuntimeRoot
$env:PATH = "$azRuntimeRoot;$env:PATH"
