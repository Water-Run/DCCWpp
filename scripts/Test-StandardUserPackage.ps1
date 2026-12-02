#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackagePath,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture,
    [Parameter(Mandatory)][version]$PackageVersion,
    [Parameter(Mandatory)][string]$ExpectedUserSid,
    [Parameter(Mandatory)][string]$ReportPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$adminSid = [Security.Principal.SecurityIdentifier]::new([Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, $null)
$packageName = 'DCCWPlus.Development'
$report = [ordered]@{
    schemaVersion = 1
    success = $false
    step = 'verify_user'
    standardUser = $identity.User.Value -eq $ExpectedUserSid -and $identity.Groups -notcontains $adminSid
    interactive = [Environment]::UserInteractive
}

try {
    if (!$report.standardUser) { throw 'Expected the isolated non-administrator account.' }
    $report.step = 'verify_profile'
    $appData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    if (!$appData -or $env:LOCALAPPDATA -ne $appData -or !(Test-Path -LiteralPath $appData -PathType Container)) {
        throw 'The standard-user process did not get its loaded local application data path.'
    }
    $report.userProfileLoaded = $true
    $report.step = 'import_appx'
    Import-Module Appx -UseWindowsPowerShell
    Import-Module (Join-Path $PSScriptRoot 'PackageRuntimeChecks.psm1')
    if (Get-AppxPackage -Name $packageName) { throw 'Expected a clean package registration for the new user.' }

    $report.step = 'install_package'
    try {
        Add-AppxPackage -Path $PackagePath
        $installed = Get-AppxPackage -Name $packageName
        if (!$installed -or $installed.Version -ne $PackageVersion -or $installed.Architecture.ToString() -ne $Architecture) {
            throw 'The standard user did not receive the expected package version and architecture.'
        }
        $report.packageVersion = $installed.Version.ToString()
        $report.packageArchitecture = $installed.Architecture.ToString()

        $report.step = 'cli_alias'
        $alias = Join-Path $appData 'Microsoft/WindowsApps/dccwpp.exe'
        $status = (Invoke-DccwAgentCli $alias @('status')).data
        if (!$status.packaged -or $status.dataDirectory -ne (Join-Path $appData 'DCCW++')) {
            throw 'The alias did not use package identity and the standard user data directory.'
        }
        $report.cliAliasPackaged = $true
        $missing = Invoke-DccwAgentCli $alias @('calibration', 'status', [Guid]::NewGuid().ToString('D')) -ExpectedExitCode 3
        if ($missing.error.code -ne 'not_found') { throw 'Expected a missing-session response from the standard-user alias.' }
        $report.cliMissingSessionExitCode = 3

        $report.step = 'check_startup_and_preset'
        $startup = (Invoke-DccwAgentCli $alias @('startup', 'status')).data
        if ($startup.isEnabled -or $startup.state -ne 'Disabled') { throw 'Expected startup to be disabled for the new user.' }
        $report.startupState = $startup.state
        $preset = (Invoke-DccwAgentCli $alias @('presets', 'create', 'Standard user check', '--gamma', '2.4')).data
        $saved = (Invoke-DccwAgentCli $alias @('presets', 'show', $preset.id)).data
        if ($saved.id -ne $preset.id -or $saved.name -ne $preset.name -or $saved.calibration.gamma -ne 2.4) {
            throw 'The new user could not read the preset back from the installed CLI.'
        }
        $report.presetRoundTrip = $true

        $report.step = 'wizard_handoff'
        $started = Get-Date
        $trace = Join-Path (Split-Path -Parent $ReportPath) 'wizard-trace.txt'
        $env:DCCWPP_WIZARD_TRACE_PATH = $trace
        try {
            $handoff = Test-DccwWizardHandoff -InstalledPackage $installed -Executable $alias -PresetId $preset.id -RequireNonElevated
        }
        catch {
            $report.wizardProcesses = @(Get-Process -Name 'DccwPlus.App' -ErrorAction SilentlyContinue |
                Where-Object { $_.Path -eq (Join-Path $installed.InstallLocation 'DccwPlus.App.exe') -and $_.StartTime -ge $started } |
                Select-Object Id, SessionId, MainWindowHandle, HasExited)
            $report.wizardEvents = @(Get-WinEvent -FilterHashtable @{
                    LogName = @('Application', 'Microsoft-Windows-AppModel-Runtime/Admin')
                    StartTime = $started
                    Level = @(1, 2, 3)
                } -ErrorAction SilentlyContinue |
                Where-Object { $_.Message -match 'DccwPlus\.App|DCCWPlus\.Development' } |
                Select-Object -First 10 Id, ProviderName, Message)
            throw
        }
        finally {
            $report.wizardTrace = if (Test-Path -LiteralPath $trace -PathType Leaf) { @(Get-Content -LiteralPath $trace) } else { @() }
            Remove-Item -LiteralPath Env:DCCWPP_WIZARD_TRACE_PATH
        }
        $report.wizardPreflight = 'wizard_ready'
        foreach ($field in 'wizardHandoff', 'wizardDisplayRequested', 'winUiNativeArchitecture', 'calibrationSessionCount') {
            $report[$field] = $handoff[$field]
        }
        if ($report.calibrationSessionCount -ne 0) { throw 'The standard-user checks created a calibration session.' }
    }
    finally {
        Get-AppxPackage -Name $packageName | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }
    }
    $report.step = 'verify_removal'
    $report.packageRemoved = !(Get-AppxPackage -Name $packageName)
    if (!$report.packageRemoved) { throw 'The package remains registered for the standard user.' }
    $report.step = 'complete'
    $report.success = $true
}
catch {
    $report.error = $_.Exception.GetBaseException().Message
    throw
}
finally {
    $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $ReportPath -Encoding utf8
}
