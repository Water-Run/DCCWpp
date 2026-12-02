#Requires -Version 7.0
<#
.SYNOPSIS
Record read-only DCCW++ evidence before or after a manual SDR acceptance step.
.EXAMPLE
./scripts/Record-SdrAcceptance.ps1 -CliPath $cli -RunDirectory artifacts/sdr-test -Stage baseline -DisplayId $id
.EXAMPLE
./scripts/Record-SdrAcceptance.ps1 -CliPath $cli -RunDirectory artifacts/sdr-test -Stage signed-in -CompareWith saved -DisplayId $id -CalibrationId $savedId
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CliPath,
    [Parameter(Mandatory)][string]$RunDirectory,
    [Parameter(Mandatory)]
    [ValidateSet('baseline', 'preview', 'cancelled', 'expired', 'interrupted', 'recovered', 'saved', 'signed-in', 'reconnected', 'undone')]
    [string]$Stage,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{16}$')][string]$DisplayId,
    [ValidateSet('baseline', 'saved', 'signed-in')][string]$CompareWith = 'baseline',
    [guid]$CalibrationId = [Guid]::Empty,
    [string]$DataDirectory,
    [string]$VisualObservation
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$DisplayId = $DisplayId.ToLowerInvariant()
$Stage = $Stage.ToLowerInvariant()
$CompareWith = $CompareWith.ToLowerInvariant()
$cli = Get-Item -LiteralPath $CliPath
if ($cli.PSIsContainer -or $cli.Extension -ne '.exe') { throw 'Pass the path to a DCCW++ console executable.' }
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RunDirectory)
$stagePath = Join-Path $root $Stage
$referenceCapture = $null
$referenceSummary = $null
if ($Stage -ne 'baseline') {
    if ($CompareWith -eq $Stage) { throw 'Select an earlier stage for comparison.' }
    $referencePath = Join-Path $root $CompareWith
    $referenceCapture = Join-Path $referencePath 'capture.json'
    $referenceSummary = Get-Content -LiteralPath (Join-Path $referencePath 'summary.json') -Raw | ConvertFrom-Json -AsHashtable
    if ($referenceSummary['schemaVersion'] -ne 1 -or $referenceSummary['stage'] -ne $CompareWith) {
        throw 'The reference summary does not belong to the selected stage.'
    }
}
$dataArguments = @(if ($DataDirectory) { @('--data-dir', $DataDirectory) })
$null = [IO.Directory]::CreateDirectory($root)
# Creating an existing stage without Force fails and preserves the recorded evidence.
$null = New-Item -ItemType Directory -Path $stagePath

function Invoke-ReadOnlyCli([string]$Report, [string[]]$CommandArguments) {
    $lines = & $cli.FullName @CommandArguments @dataArguments --json
    $code = $LASTEXITCODE
    $path = Join-Path $stagePath "$Report.json"
    [IO.File]::WriteAllLines($path, [string[]]@($lines))
    $response = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    if ($response['schemaVersion'] -ne 1 -or $response['ok'] -ne ($code -eq 0)) {
        throw "Unexpected CLI response for $Report. See $path."
    }
    [pscustomobject]@{ ExitCode = $code; Data = $response['data']; Error = $response['error'] }
}

function Format-DisplayComparison($row) {
    [ordered]@{
        displayId = $row['displayId']
        beforeDisplayId = if ($row['before']) { $row['before']['displayId'] } else { $null }
        afterDisplayId = if ($row['after']) { $row['after']['displayId'] } else { $null }
        status = $row['status']
        profileDeviceStatus = $row['profileDeviceStatus']
        profileStatus = $row['profileStatus']
        logicalRampStatus = $row['logicalRampStatus']
        currentUserDefaultStatus = $row['currentUserDefaultStatus']
        systemWideDefaultStatus = $row['systemWideDefaultStatus']
    }
}

function Get-AcceptanceComparisons($result, [string]$referenceDisplayId, [string]$currentDisplayId) {
    $paths = @($result['displays'] | ForEach-Object { Format-DisplayComparison $_ })
    $relocated = @(($result['relocatedDisplays'] ?? @()) | ForEach-Object { Format-DisplayComparison $_ })
    $target = ($paths + $relocated) | Where-Object {
        $_.beforeDisplayId -eq $referenceDisplayId -and $_.afterDisplayId -eq $currentDisplayId
    } | Select-Object -First 1
    $otherDisplay = {
        ($_.beforeDisplayId -and $_.beforeDisplayId -ne $referenceDisplayId) -or
        ($_.afterDisplayId -and $_.afterDisplayId -ne $currentDisplayId)
    }
    [ordered]@{
        targetComparison = $target
        otherDisplays = @($paths | Where-Object $otherDisplay)
        otherRelocatedDisplays = @($relocated | Where-Object $otherDisplay)
    }
}

$capture = Invoke-ReadOnlyCli -Report capture -CommandArguments @('calibration', 'capture')
if ($capture.ExitCode -ne 0) { throw "Desktop capture failed. See $stagePath\capture.json." }
$target = @($capture.Data['displays'] | Where-Object { $_['displayId'] -eq $DisplayId })
if ($Stage -eq 'baseline' -and $target.Count -ne 1) { throw 'The requested baseline display is not active.' }

$diagnostics = Invoke-ReadOnlyCli -Report diagnose -CommandArguments @('calibration', 'diagnose', '--display', $DisplayId)
$recovery = Invoke-ReadOnlyCli -Report recovery -CommandArguments @('recovery', 'status')
$verification = $null
if ($CalibrationId -ne [Guid]::Empty) {
    $verification = Invoke-ReadOnlyCli -Report verify -CommandArguments @('calibration', 'verify', $CalibrationId.ToString())
}

$comparison = $null
$comparisons = $null
if ($referenceCapture) {
    $comparison = Invoke-ReadOnlyCli -Report comparison -CommandArguments @(
        'calibration', 'compare', $referenceCapture, (Join-Path $stagePath 'capture.json')
    )
    if ($comparison.ExitCode -eq 0) {
        $comparisons = Get-AcceptanceComparisons $comparison.Data $referenceSummary['displayId'] $DisplayId
    }
}

$summary = [ordered]@{
    schemaVersion = 1
    stage = $Stage
    displayId = $DisplayId
    displaySampled = $target.Count -eq 1
    isRemoteSession = $capture.Data['isRemoteSession']
    windowsBuild = $capture.Data['windowsBuild']
    osArchitecture = $capture.Data['osArchitecture']
    windowsCalibrationLoaderEnabled = $capture.Data['windowsCalibrationLoaderEnabled']
    activeDisplayCount = $capture.Data['activeDisplayCount']
    diagnosticsExitCode = $diagnostics.ExitCode
    recoveryExitCode = $recovery.ExitCode
    calibrationId = if ($verification) { $CalibrationId.ToString() } else { $null }
    verificationExitCode = if ($verification) { $verification.ExitCode } else { $null }
    verificationStatus = if ($verification -and $verification.ExitCode -eq 0) { $verification.Data['status'] } else { $null }
    referenceStage = if ($referenceCapture) { $CompareWith } else { $null }
    comparisonExitCode = if ($comparison) { $comparison.ExitCode } else { $null }
    comparisonStatus = if ($comparison -and $comparison.ExitCode -eq 0) { $comparison.Data['status'] } else { $null }
    fullDesktopCoverage = if ($comparison -and $comparison.ExitCode -eq 0) { $comparison.Data['fullDesktopCoverage'] } else { $null }
    sameCalibrationLoaderState = if ($comparison -and $comparison.ExitCode -eq 0) { $comparison.Data['sameCalibrationLoaderState'] } else { $null }
    targetComparison = if ($comparisons) { $comparisons.targetComparison } else { $null }
    otherDisplays = @(if ($comparisons) { $comparisons.otherDisplays })
    otherRelocatedDisplays = @(if ($comparisons) { $comparisons.otherRelocatedDisplays })
    visualObservation = $VisualObservation
}
$summaryPath = Join-Path $stagePath 'summary.json'
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 5))
Get-Item -LiteralPath $summaryPath
