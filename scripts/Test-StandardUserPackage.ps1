#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackagePath,
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture,
    [Parameter(Mandatory)][version]$PackageVersion,
    [Parameter(Mandatory)][string]$ExpectedUserSid,
    [Parameter(Mandatory)][string]$ReportPath,
    [string]$BaselinePackagePath,
    [version]$BaselineVersion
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

    $alias = Join-Path $appData 'Microsoft/WindowsApps/dccwpp.exe'
    $expectedDataPath = Join-Path $appData 'DCCW++'
    $baselinePackage = $null
    $baselineObservation = $null
    $preset = $null
    try {
        if ($BaselinePackagePath) {
            $report.step = 'install_baseline'
            if (!$BaselineVersion -or $BaselineVersion -ge $PackageVersion) {
                throw 'A baseline package requires a version older than the candidate.'
            }
            Add-AppxPackage -Path $BaselinePackagePath
            $baselinePackage = Get-AppxPackage -Name $packageName
            if (!$baselinePackage -or $baselinePackage.Version -ne $BaselineVersion -or
                $baselinePackage.Architecture.ToString() -ne $Architecture) {
                throw 'Windows did not register the expected previous MSIX.'
            }
            $report.baselineVersion = $baselinePackage.Version.ToString()
            $report.step = 'seed_baseline_data'
            $baselineStatus = (Invoke-DccwAgentCli $alias @('status')).data
            if (!$baselineStatus.packaged -or $baselineStatus.dataDirectory -ne $expectedDataPath) {
                throw 'The previous alias did not use package identity and the standard user data directory.'
            }
            $preset = (Invoke-DccwAgentCli $alias @('presets', 'create', 'Previous version preset')).data
            $baselineObservation = (Invoke-DccwAgentCli $alias @('displays', 'snapshot')).data
        }
        $report.step = if ($baselinePackage) { 'upgrade_package' } else { 'install_package' }
        Add-AppxPackage -Path $PackagePath
        $installed = Get-AppxPackage -Name $packageName
        if (!$installed -or $installed.Version -ne $PackageVersion -or $installed.Architecture.ToString() -ne $Architecture) {
            throw 'The standard user did not receive the expected package version and architecture.'
        }
        if ($baselinePackage -and $installed.PackageFamilyName -ne $baselinePackage.PackageFamilyName) {
            throw 'The candidate did not upgrade the previous package family.'
        }
        $report.packageVersion = $installed.Version.ToString()
        $report.packageArchitecture = $installed.Architecture.ToString()

        $report.step = 'cli_alias'
        $status = (Invoke-DccwAgentCli $alias @('status')).data
        if (!$status.packaged -or $status.dataDirectory -ne $expectedDataPath) {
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
        if (!$baselinePackage) {
            $preset = (Invoke-DccwAgentCli $alias @('presets', 'create', 'Standard user check', '--gamma', '2.4')).data
            if ($preset.calibration.gamma -ne 2.4) { throw 'The installed CLI did not save the requested gamma.' }
        }
        $saved = (Invoke-DccwAgentCli $alias @('presets', 'show', $preset.id)).data
        if ($saved.id -ne $preset.id -or $saved.name -cne $preset.name -or
            $saved.calibration.gamma -ne $preset.calibration.gamma -or $saved.calibration.redGain -ne $preset.calibration.redGain -or
            $saved.calibration.greenGain -ne $preset.calibration.greenGain -or $saved.calibration.blueGain -ne $preset.calibration.blueGain) {
            throw 'The new user could not read the preset back from the installed CLI.'
        }
        $report.presetRoundTrip = $true
        if ($baselinePackage) {
            $report.step = 'verify_upgraded_observation'
            $observation = (Invoke-DccwAgentCli $alias @('displays', 'snapshot', 'show')).data
            $displayIds = ($observation.displays | ForEach-Object id) -join ','
            $baselineDisplayIds = ($baselineObservation.displays | ForEach-Object id) -join ','
            if ($observation.capturedAt -ne $baselineObservation.capturedAt -or
                $observation.schemaVersion -ne $baselineObservation.schemaVersion -or $observation.applied -or
                $observation.topology -ne $baselineObservation.topology -or
                $displayIds -ne $baselineDisplayIds) {
                throw 'The upgrade did not preserve the previous display observation.'
            }
            $report.presetPreserved = $true
            $report.observationPreserved = $true
        }

        $report.step = 'wizard_preflight'
        $plan = (Invoke-DccwAgentCli $alias @('wizard', 'open', '--preset', $preset.id, '--dry-run')).data
        if ($plan.changesDisplay -or $plan.presetId -ne $preset.id -or $plan.reasonCode -notin @('wizard_ready', 'wizard_desktop_unavailable')) {
            throw "Unexpected standard-user wizard preflight result ($($plan.reasonCode))."
        }
        $report.wizardPreflight = $plan.reasonCode
        $report.calibrationSessionCount = @((Invoke-DccwAgentCli $alias @('calibration', 'sessions')).data).Count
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
    $report | ConvertTo-Json | Set-Content -LiteralPath $ReportPath -Encoding utf8
}
