[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('x64', 'arm64')][string]$Architecture,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][string]$ReportPath,
    [string]$WackReportPath,
    [string]$UpgradeBaselineDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$architectureName = $Architecture.ToLowerInvariant()
$osArchitecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:RUNNER_OS -ne 'Windows' -or $env:RUNNER_ARCH -ne $architectureName -or $osArchitecture -ne $architectureName) {
    throw "This installation check requires an isolated GitHub-hosted Windows $architectureName runner."
}
if ($WackReportPath -and $architectureName -ne 'x64') { throw 'The hosted WACK preflight runs with the x64 development package.' }

$reportFile = [IO.Path]::GetFullPath($ReportPath)
$null = New-Item -Path (Split-Path -Parent $reportFile) -ItemType Directory -Force
$report = [ordered]@{
    schemaVersion = 1
    success = $false
    step = 'verify_evidence'
    sourceCommit = $env:GITHUB_SHA
    osArchitecture = $osArchitecture
    windowsBuild = [Environment]::OSVersion.Version.Build
    windowsInstallationType = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType
    runnerInteractive = [Environment]::UserInteractive
}
$name = 'DCCWPlus.Development'
$publisher = 'CN=DCCWPlus-Development'
$scratch = Join-Path $env:RUNNER_TEMP ('dccwpp-' + [Guid]::NewGuid().ToString('N'))
$cliData = Join-Path $scratch 'agent-data'
$certificate = $null
$attemptedInstall = $false

Import-Module (Join-Path $PSScriptRoot 'PackageRuntimeChecks.psm1')

function New-StandardUserAccessRule($Sid, [Security.AccessControl.FileSystemRights]$Rights) {
    [Security.AccessControl.FileSystemAccessRule]::new(
        $Sid, $Rights, 'ContainerInherit, ObjectInherit', 'None', 'Allow'
    )
}

function Test-StandardUserPackage([string]$SignedPackage, [version]$Version, [string]$SignedBaseline, [version]$BaselineVersion) {
    $id = [Guid]::NewGuid().ToString('N')
    $checkRoot = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::CommonApplicationData)) "DccwPlus-CI-$id"
    $account = $null
    $process = $null
    try {
        $password = ConvertTo-SecureString ([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + '!Aa1') -AsPlainText -Force
        $account = New-LocalUser -Name ('DccwCheck' + $id.Substring(0, 8)) -Password $password
        $usersSid = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-545')
        if ($account.SID -notin @(Get-LocalGroupMember -SID $usersSid | ForEach-Object SID)) {
            Add-LocalGroupMember -SID $usersSid -Member $account
        }
        $null = New-Item -ItemType Directory -Path $checkRoot
        $acl = Get-Acl -LiteralPath $checkRoot
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($sid in [Security.Principal.WindowsIdentity]::GetCurrent().User,
            [Security.Principal.SecurityIdentifier]::new('S-1-5-18'),
            [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')) {
            $acl.AddAccessRule((New-StandardUserAccessRule $sid FullControl))
        }
        $acl.AddAccessRule((New-StandardUserAccessRule $account.SID ReadAndExecute))
        Set-Acl -LiteralPath $checkRoot -AclObject $acl
        $output = Join-Path $checkRoot 'output'
        $null = New-Item -ItemType Directory -Path $output
        $outputAcl = Get-Acl -LiteralPath $output
        $outputAcl.AddAccessRule((New-StandardUserAccessRule $account.SID Modify))
        Set-Acl -LiteralPath $output -AclObject $outputAcl
        $resultPath = Join-Path $output 'report.json'
        $inputPackage = Join-Path $checkRoot 'DccwPlus.msix'
        Copy-Item -LiteralPath $SignedPackage -Destination $inputPackage
        foreach ($file in 'Test-StandardUserPackage.ps1', 'PackageRuntimeChecks.psm1') {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $checkRoot
        }
        $script = Join-Path $checkRoot 'Test-StandardUserPackage.ps1'
        $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSHOME 'pwsh.exe'))
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.LoadUserProfile = $true
        $start.UserName = $account.Name
        $start.Domain = '.'
        $start.Password = $password
        $start.WorkingDirectory = $checkRoot
        $arguments = @(
            '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $script,
            '-PackagePath', $inputPackage, '-Architecture', $architectureName,
            '-PackageVersion', $Version.ToString(), '-ExpectedUserSid', $account.SID.Value,
            '-ReportPath', $resultPath
        )
        if ($SignedBaseline) {
            $baselineInput = Join-Path $checkRoot 'DccwPlusBaseline.msix'
            Copy-Item -LiteralPath $SignedBaseline -Destination $baselineInput
            $arguments += @('-BaselinePackagePath', $baselineInput, '-BaselineVersion', $BaselineVersion.ToString())
        }
        foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
        # Leave Environment uninitialized so Windows builds it from the new user's loaded profile.
        $process = [Diagnostics.Process]::Start($start)
        if (!$process.WaitForExit(180000)) { throw 'The standard-user package check exceeded its three-minute deadline.' }
        if (!(Test-Path -LiteralPath $resultPath -PathType Leaf)) {
            throw "The standard-user process exited without a report (exit $($process.ExitCode))."
        }
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json -AsHashtable
        $report.standardUserRuntime = $result
        if ($process.ExitCode -ne 0 -or $result['schemaVersion'] -ne 1 -or !$result['success'] -or !$result['standardUser']) {
            throw "Standard-user package check failed at $($result['step']). $($result['error'])"
        }
        if (Get-AppxPackage -User $account.SID.Value -Name $name) {
            throw 'The standard user still has the package registered.'
        }
    }
    finally {
        try {
            if ($process -and !$process.HasExited) {
                $process.Kill($true)
                $null = $process.WaitForExit(5000)
            }
        }
        finally {
            if ($process) { $process.Dispose() }
            if ($account) { Remove-LocalUser -SID $account.SID }
        }
    }
}

try {
    $user = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    $report.runnerElevated = $user.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $evidence = Get-Content -LiteralPath (Join-Path $EvidenceDirectory 'evidence.json') -Raw | ConvertFrom-Json
    $packages = @($evidence.packages | Where-Object architecture -CEQ $architectureName)
    if ($evidence.schemaVersion -ne 1 -or $evidence.channel -ne 'development' -or
        $evidence.builtFrom -ne 'git-commit' -or $evidence.sourceCommit -cne $env:GITHUB_SHA -or $packages.Count -ne 1) {
        throw "Expected the $architectureName development package for this workflow commit."
    }
    $package = $packages[0]
    if ($package.identity -ne $name -or $package.publisher -cne $publisher -or
        $package.file -cnotmatch "^packages/[A-Za-z0-9._-]+_${architectureName}\.msix$") {
        throw "Unexpected $architectureName development package identity or path."
    }
    $unsigned = Join-Path $EvidenceDirectory $package.file
    $report.unsignedSha256 = (Get-FileHash -LiteralPath $unsigned -Algorithm SHA256).Hash
    if ($report.unsignedSha256 -ne $package.sha256) { throw 'MSIX digest differs from the build evidence.' }

    $baseline = $null
    $unsignedBaseline = $null
    if ($UpgradeBaselineDirectory) {
        $report.step = 'verify_upgrade_baseline'
        $baselineEvidence = Get-Content -LiteralPath (Join-Path $UpgradeBaselineDirectory 'evidence.json') -Raw | ConvertFrom-Json
        $baselinePackages = @($baselineEvidence.packages | Where-Object architecture -CEQ $architectureName)
        if ($baselineEvidence.schemaVersion -ne 1 -or $baselineEvidence.channel -ne 'development-upgrade-baseline' -or
            $baselineEvidence.sourceCommit -cne '2c636ff48dfb373dffbdb62a6c98ff558d7cb050' -or $baselinePackages.Count -ne 1) {
            throw 'Expected the pinned historical development package.'
        }
        $baseline = $baselinePackages[0]
        if ($baseline.identity -cne $package.identity -or $baseline.publisher -cne $package.publisher -or
            $baseline.version -ne '0.1.0.0' -or [version]$baseline.version -ge [version]$package.version -or
            $baseline.file -cnotmatch "^packages/[A-Za-z0-9._-]+_${architectureName}\.msix$") {
            throw 'The baseline must use the same identity and architecture with an older version.'
        }
        $unsignedBaseline = Join-Path $UpgradeBaselineDirectory $baseline.file
        $baselineHash = (Get-FileHash -LiteralPath $unsignedBaseline -Algorithm SHA256).Hash
        if ($baselineHash -ne $baseline.sha256) { throw 'The baseline MSIX digest differs from its build evidence.' }
        $report.upgradeBaseline = [ordered]@{
            sourceCommit = $baselineEvidence.sourceCommit
            version = $baseline.version
            unsignedSha256 = $baselineHash
        }
    }

    $report.step = 'sign_and_install'
    Import-Module Appx -UseWindowsPowerShell
    if (Get-AppxPackage -Name $name) { throw 'Expected a clean development package identity.' }
    $null = New-Item -Path $scratch -ItemType Directory
    $signed = Join-Path $scratch "DccwPlus-$architectureName.msix"
    Copy-Item -LiteralPath $unsigned -Destination $signed
    $signedBaseline = $null
    if ($unsignedBaseline) {
        $signedBaseline = Join-Path $scratch "DccwPlus-baseline-$architectureName.msix"
        Copy-Item -LiteralPath $unsignedBaseline -Destination $signedBaseline
    }
    $sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $signTool = Get-ChildItem -Path (Join-Path $sdkBin "10.*/$architectureName/signtool.exe") -File -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (!$signTool) { throw "Windows SDK $architectureName SignTool was not found." }
    $certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher `
        -CertStoreLocation 'Cert:\LocalMachine\My' -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1)
    $cerFile = Join-Path $scratch 'development.cer'
    Export-Certificate -Cert $certificate -FilePath $cerFile | Out-Null
    Import-Certificate -FilePath $cerFile -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
    foreach ($packageToSign in @($signed, $signedBaseline) | Where-Object { $_ }) {
        & $signTool.FullName sign /sm /sha1 $certificate.Thumbprint /fd SHA256 $packageToSign
        if ($LASTEXITCODE) { throw 'SignTool could not sign the isolated MSIX copy.' }
    }

    $report.step = 'standard_user_runtime'
    $standardUserArguments = @{ SignedPackage = $signed; Version = $package.version }
    if ($baseline) {
        $standardUserArguments.SignedBaseline = $signedBaseline
        $standardUserArguments.BaselineVersion = $baseline.version
    }
    Test-StandardUserPackage @standardUserArguments

    $report.step = 'install_runner_package'
    $attemptedInstall = $true
    Add-AppxPackage -Path $signed
    $installed = Get-AppxPackage -Name $name
    if (!$installed -or $installed.Architecture.ToString() -ne $architectureName -or $installed.Version.ToString() -ne $package.version) {
        throw "Windows did not register the expected $architectureName package version."
    }
    $report.packageVersion = $package.version
    $report.packageArchitecture = $installed.Architecture.ToString()

    $report.step = 'cli_alias'
    $alias = Join-Path $env:LOCALAPPDATA 'Microsoft/WindowsApps/dccwpp.exe'
    $status = (Invoke-DccwAgentCli $alias @('status') -DataDirectory $cliData).data
    if (!$status.packaged -or $status.dataDirectory -ne $cliData) { throw 'The CLI alias did not run inside the installed package.' }
    $report.cliAliasPackaged = $true
    $capabilities = (Invoke-DccwAgentCli $alias @('capabilities') -DataDirectory $cliData).data
    if ($capabilities.contractVersion -ne 1) { throw 'Unexpected Agent CLI contract version.' }
    $report.cliContractVersion = $capabilities.contractVersion
    $missing = Invoke-DccwAgentCli $alias @('calibration', 'status', [Guid]::NewGuid().ToString('D')) -DataDirectory $cliData -ExpectedExitCode 3
    if ($missing.error.code -ne 'not_found') { throw 'The Agent CLI did not return the expected missing-session reason.' }
    $report.cliMissingSessionExitCode = 3
    $startup = (Invoke-DccwAgentCli $alias @('startup', 'status') -DataDirectory $cliData).data
    if ($startup.isEnabled -or $startup.state -ne 'Disabled') { throw 'The clean MSIX did not report disabled sign-in startup.' }
    $report.startupState = $startup.state

    $report.step = 'cli_smoke'
    $smoke = & python (Join-Path $PSScriptRoot 'smoke_cli.py') $alias
    $smoke | Write-Host
    if ($LASTEXITCODE -or ($smoke -join "`n") -notmatch 'PASS: (\d+) CLI process checks') { throw "The $architectureName CLI smoke suite failed." }
    $report.cliProcessChecks = [int]$Matches[1]

    $report.step = 'wizard_handoff'
    $preset = (Invoke-DccwAgentCli $alias @('presets', 'create', 'Packaged review', '--gamma', '2.4')).data
    $handoff = Test-DccwWizardHandoff -InstalledPackage $installed -Executable $alias -PresetId $preset.id
    if ($handoff.calibrationSessionCount -ne 0) { throw 'The clean package had a calibration session during wizard handoff.' }
    foreach ($field in 'wizardHandoff', 'wizardDisplayRequested', 'winUiNativeArchitecture', 'calibrationSessionCount') {
        $report[$field] = $handoff[$field]
    }

    $report.step = 'remove_package'
    Remove-AppxPackage -Package $installed.PackageFullName
    $report.packageRemoved = !(Get-AppxPackage -Name $name)
    if (!$report.packageRemoved) { throw 'The development package is still registered.' }
    if ($WackReportPath) {
        $report.step = 'wack_preflight'
        & (Join-Path $PSScriptRoot 'Test-WackPreflight.ps1') -SignedMsix $signed -ReportPath $WackReportPath
        $report.wackPreflightPassed = $true
    }
    $report.step = 'complete'
    $report.success = $true
}
catch {
    $report.error = $_.Exception.GetBaseException().Message
    throw
}
finally {
    try {
        if ($attemptedInstall) {
            Get-AppxPackage -Name $name | ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName }
        }
        if ($certificate) {
            Remove-Item -LiteralPath "Cert:\LocalMachine\TrustedPeople\$($certificate.Thumbprint)" -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($certificate.Thumbprint)" -DeleteKey
        }
    }
    finally { $report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $reportFile -Encoding utf8 }
}
