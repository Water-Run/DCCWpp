#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$PresetId,
    [Parameter(Mandatory)][string]$ReportPath,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.-]{2,49}$')][string]$PackageName = 'DCCWPlus.Development',
    [ValidatePattern('^[0-9a-fA-F]{16}$')][string]$DisplayId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$reportFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportPath)
if (Test-Path -LiteralPath $reportFile) { throw 'Choose a new report path.' }
if ($PresetId -eq [Guid]::Empty) { throw 'Pass the ID of a preset in the signed-in user profile.' }
$null = [IO.Directory]::CreateDirectory((Split-Path -Parent $reportFile))
Import-Module (Join-Path $PSScriptRoot 'PackageRuntimeChecks.psm1')

$report = [ordered]@{
    schemaVersion = 1
    recordedAt = [DateTimeOffset]::UtcNow
    success = $false
    step = 'verify_desktop'
    windowsBuild = [Environment]::OSVersion.Version.Build
    osArchitecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
}
try {
    $report.desktopContext = Get-DccwDesktopContext
    $desktop = $report.desktopContext
    $report.windowsInstallationType = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType
    if ($report.windowsBuild -lt 22000 -or $report.windowsInstallationType -ne 'Client' -or
        !$desktop.interactive -or $desktop.localConsole -ne $true -or $desktop.sessionOwnedByProcessUser -ne $true -or !$desktop.standardUser) {
        throw 'Run this check from the local Windows 11 desktop of the signed-in standard user.'
    }

    $report.step = 'verify_package'
    Import-Module Appx -UseWindowsPowerShell
    $packages = @(Get-AppxPackage -Name $PackageName)
    if ($packages.Count -ne 1 -or $packages[0].Architecture.ToString() -ne $report.osArchitecture) {
        throw 'Expected one installed DCCW++ package matching the native architecture.'
    }
    $installed = $packages[0]
    $report.packageName = $installed.Name
    $report.packageVersion = $installed.Version.ToString()
    $report.packageArchitecture = $installed.Architecture.ToString()
    $alias = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) 'Microsoft/WindowsApps/dccwpp.exe'

    $report.step = 'wizard_handoff'
    $arguments = @{ InstalledPackage = $installed; Executable = $alias; PresetId = $PresetId; RequireNonElevated = $true }
    if ($DisplayId) { $arguments.DisplayId = $DisplayId.ToLowerInvariant() }
    $report.handoff = Test-DccwWizardHandoff @arguments
    $report.step = 'complete'
    $report.success = $true
}
catch {
    $report.error = $_.Exception.GetBaseException().Message
    throw
}
finally {
    $file = [IO.File]::Open($reportFile, 'CreateNew', 'Write', 'Read')
    try {
        $data = [Text.Encoding]::UTF8.GetBytes(($report | ConvertTo-Json -Depth 5))
        $file.Write($data)
    }
    finally { $file.Dispose() }
}
Get-Item -LiteralPath $reportFile
