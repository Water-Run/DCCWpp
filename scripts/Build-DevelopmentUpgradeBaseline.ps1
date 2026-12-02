#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceDirectory).ProviderPath
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$commit = & git -C $source rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Could not resolve the upgrade baseline commit.' }
$changes = & git -C $source status --porcelain
if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Build the upgrade baseline from a clean Git checkout.' }
[xml]$manifest = Get-Content -LiteralPath (Join-Path $source 'src/DccwPlus.App/Package.appxmanifest') -Raw
$identity = $manifest.Package.Identity
if ($identity.Name -cne 'DCCWPlus.Development' -or $identity.Publisher -cne 'CN=DCCWPlus-Development') {
    throw 'The upgrade baseline must use the DCCW++ development identity.'
}
$packageOutput = Join-Path $output 'packages'
$null = New-Item -ItemType Directory -Path $packageOutput
$sourceArchive = Join-Path $output 'DCCWPlus-baseline-source.zip'
& git -C $source archive --format=zip --output=$sourceArchive $commit
if ($LASTEXITCODE -ne 0) { throw 'Could not archive the upgrade baseline source.' }

$packages = @(foreach ($architecture in 'x64', 'ARM64') {
    & (Join-Path $source 'scripts/Build.ps1') -Configuration Release -Architecture $architecture -Package | Out-Host
    $arch = $architecture.ToLowerInvariant()
    $built = @(Get-ChildItem -LiteralPath (Join-Path $source 'artifacts/packages') -Filter "*_$arch.msix" -File -Recurse)
    if ($built.Count -ne 1) { throw "Expected one historical $architecture MSIX." }
    & python (Join-Path $source 'scripts/verify_package.py') $built[0].FullName | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "The historical $architecture MSIX failed content verification." }
    $destination = Join-Path $packageOutput $built[0].Name
    Copy-Item -LiteralPath $built[0].FullName -Destination $destination
    [ordered]@{
        architecture = $arch
        version = $identity.Version
        identity = $identity.Name
        publisher = $identity.Publisher
        file = 'packages/' + $built[0].Name
        sha256 = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
    }
})
[ordered]@{
    schemaVersion = 1
    channel = 'development-upgrade-baseline'
    sourceCommit = $commit
    sourceArchive = [ordered]@{
        file = [IO.Path]::GetFileName($sourceArchive)
        sha256 = (Get-FileHash -LiteralPath $sourceArchive -Algorithm SHA256).Hash
    }
    packages = $packages
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output 'evidence.json') -Encoding utf8
