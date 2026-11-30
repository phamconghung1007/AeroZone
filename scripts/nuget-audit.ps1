#Requires -Version 7
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$source = 'https://api.nuget.org/v3/index.json'

$index = Invoke-RestMethod -Uri $source -TimeoutSec 30
$resource = @($index.resources | Where-Object { $_.'@type' -eq 'VulnerabilityInfo/6.7.0' })
if ($resource.Count -ne 1) { throw 'NuGet.org did not advertise a vulnerability feed.' }
$feed = Invoke-WebRequest -Uri $resource[0].'@id' -TimeoutSec 30
$pages = ConvertFrom-Json -InputObject $feed.Content -AsHashtable -NoEnumerate
if ($pages -isnot [array] -or 'base' -notin $pages.'@name') {
    throw 'NuGet.org vulnerability feed index is incomplete.'
}
foreach ($page in $pages) {
    $uri = [Uri] $page['@id']
    if (-not $uri.IsAbsoluteUri -or $uri.Scheme -ne 'https' -or $uri.Host -ne 'api.nuget.org') {
        throw 'Unexpected NuGet.org vulnerability feed page URL.'
    }
    $response = Invoke-WebRequest -Uri $uri -TimeoutSec 30
    $entries = ConvertFrom-Json -InputObject $response.Content -AsHashtable -NoEnumerate
    if ($entries -isnot [System.Collections.IDictionary] -or ($page['@name'] -eq 'base' -and $entries.Count -eq 0)) {
        throw 'NuGet.org vulnerability feed page is invalid.'
    }
}

$solution = Join-Path (Split-Path -Parent $PSScriptRoot) 'AeroZone.sln'
$report = & dotnet list $solution package --vulnerable --include-transitive --source $source --format json 2>&1
if ($LASTEXITCODE -ne 0 -or @($report | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] }).Count) {
    throw 'NuGet vulnerability scan command failed.'
}
$scan = ($report -join [Environment]::NewLine) | ConvertFrom-Json -AsHashtable -NoEnumerate
$root = Split-Path -Parent $solution
$expectedPaths = @(Select-String -LiteralPath $solution -Pattern '^Project\(.*?", "([^"]+\.csproj)"' |
    ForEach-Object { [IO.Path]::GetFullPath($_.Matches[0].Groups[1].Value.Replace('\', '/'), $root) })
if ($scan -isnot [System.Collections.IDictionary] -or $scan['version'] -ne 1 -or
    $scan['parameters'] -ne '--vulnerable --include-transitive' -or $scan['projects'] -isnot [array] -or
    $scan['projects'].Count -ne $expectedPaths.Count -or $source -notin $scan['sources'] -or $scan.Contains('problems')) {
    throw 'NuGet returned incomplete vulnerability results or reported scan problems.'
}

$actualPaths = @($scan.projects | ForEach-Object { [IO.Path]::GetFullPath($_['path'], $root) })
if (Compare-Object -ReferenceObject $expectedPaths -DifferenceObject $actualPaths) {
    throw 'NuGet scan did not return the exact solution project set.'
}

foreach ($project in $scan.projects) {
    if ($project.Contains('problems')) { throw 'NuGet reported a project scan problem.' }
    foreach ($framework in $project['frameworks']) {
        $packages = @($framework['topLevelPackages']) + @($framework['transitivePackages'])
        foreach ($package in $packages | Where-Object { $_ }) {
            if (@($package['vulnerabilities'] | Where-Object { $_ }).Count -gt 0) {
                throw "NuGet advisory found for $($package.id) $($package.resolvedVersion)."
            }
        }
    }
}
Write-Host "NuGet.org advisory feed reachable. No direct or transitive vulnerabilities in $($expectedPaths.Count) projects."
