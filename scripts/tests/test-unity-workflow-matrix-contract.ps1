#!/usr/bin/env pwsh
# cspell:ignore Il2cpp ims msiexec Redist WindowsApps
# Contract test: a job skipped by a job-level `if:` before matrix expansion must
# not use `matrix.*` in the job display name. GitHub renders those skipped names
# literally, which hides the actual gated job behind unresolved expressions.
[CmdletBinding()]
param([switch]$VerboseOutput)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Info($msg) {
    if ($VerboseOutput) { Write-Host "[test-unity-workflow-matrix-contract] $msg" -ForegroundColor Cyan }
}

function Test-BenchmarkProgressBudget {
    param(
        [Parameter(Mandatory = $true)][string]$JobText,
        [Parameter(Mandatory = $true)][int]$LongestCaseSeconds
    )

    $runSteps = [regex]::Matches($JobText, '(?ms)^      - name: Run Unity Test Runner\s*$.*?(?=^      - name:|\z)')
    if ($runSteps.Count -ne 1) {
        return $false
    }
    $environments = [regex]::Matches($runSteps[0].Value, '(?ms)^        env:[ \t]*\r?\n(?<body>.*?)(?=^        \S|\z)')
    if ($environments.Count -ne 1) {
        return $false
    }
    [string]$environment = $environments[0].Groups['body'].Value
    $streaming = [regex]::Matches($environment, '(?m)^\s+UH_STREAM_TEST_RESULTS: "1"\s*$')
    $stall = [regex]::Matches($environment, '(?m)^\s+UH_EDITOR_TEST_STALL_SECONDS: "(?<seconds>\d+)"\s*$')
    $total = [regex]::Matches($environment, '(?m)^\s+UH_EDITOR_TEST_TIMEOUT_SECONDS: "(?<seconds>\d+)"\s*$')
    if ($streaming.Count -ne 1 -or $stall.Count -ne 1 -or $total.Count -ne 1 -or $LongestCaseSeconds -le 0) {
        return $false
    }

    [int]$stallSeconds = $stall[0].Groups['seconds'].Value
    [int]$totalSeconds = $total[0].Groups['seconds'].Value
    return $stallSeconds -ge ($LongestCaseSeconds + 300) -and $stallSeconds -lt $totalSeconds
}

function Test-PrCapableAcquireIdentityInputs {
    param(
        [Parameter(Mandatory = $true)][string]$WorkflowContent,
        [Parameter(Mandatory = $true)][hashtable]$Jobs
    )

    if ($WorkflowContent -notmatch '(?m)^  pull_request:\s*$') {
        return $true
    }

    foreach ($job in $Jobs.GetEnumerator()) {
        [string]$jobText = $job.Value
        $acquireActionCount = [regex]::Matches(
            $jobText,
            'Ambiguous-Interactive/ambiguous-organization-build-lock/\.github/actions/acquire-build-lock@'
        ).Count
        if ($acquireActionCount -eq 0) {
            continue
        }

        $acquireSteps = @([regex]::Matches(
                $jobText,
                '(?ms)^      - name: Acquire organization Unity lock\s*$.*?(?=^      - name:|\z)'
            ))
        if ($acquireSteps.Count -ne $acquireActionCount) {
            return $false
        }

        foreach ($acquireStep in $acquireSteps) {
            foreach ($expectedInput in @(
                    'github-token: ${{ github.token }}',
                    'pull-request-number: ${{ github.event.pull_request.number }}',
                    'expected-head-sha: ${{ github.event.pull_request.head.sha }}'
                )) {
                if ([regex]::Matches($acquireStep.Value, "(?m)^          $([regex]::Escape($expectedInput))\s*$").Count -ne 1) {
                    return $false
                }
            }
        }
    }

    return $true
}

function Test-RunnerBootstrapPassesMaintenanceForce {
    param([Parameter(Mandatory = $true)][string]$Content)

    $maintenanceArgsHashtablePrefixPattern = '\$maintenanceArgs\s*(?:=|\+=)\s*(?:\[[^\]\r\n]+\]\s*)?@\{'
    $maintenanceArgsBlocks = @(
        [regex]::Matches($Content, "(?im)$maintenanceArgsHashtablePrefixPattern(?<body>[^\r\n}]*)\}") +
        [regex]::Matches($Content, "(?ims)$maintenanceArgsHashtablePrefixPattern\s*\r?\n(?<body>.*?)(?:^\s*\}|\z)")
    )
    $maintenanceArgsForceExpressionPattern = '(?:(?:\[[^\]\r\n]+\]\s*)?[''"]Force[''"]|\(\s*(?:\[[^\]\r\n]+\]\s*)?[''"]Force[''"]\s*\))'
    $maintenanceArgsForceKeyPattern = '(?im)(?:^|;)\s*(?:Force|' + $maintenanceArgsForceExpressionPattern + ')\s*='
    $maintenanceArgsHasForceKey = @(
        $maintenanceArgsBlocks |
            Where-Object { $_.Groups['body'].Value -match $maintenanceArgsForceKeyPattern }
    ).Count -gt 0

    $maintenanceArgsDirectForceAssignment = (
        $Content -match ('(?im)\$maintenanceArgs(?:\.Force|\[\s*' + $maintenanceArgsForceExpressionPattern + '\s*\])\s*(?:[-+*/%]?=)') -or
        $Content -match ('(?im)\$maintenanceArgs\.Item\(\s*' + $maintenanceArgsForceExpressionPattern + '\s*\)\s*(?:[-+*/%]?=)') -or
        $Content -match ('(?im)\$maintenanceArgs\.(?:Add|Set_Item)\(\s*' + $maintenanceArgsForceExpressionPattern + '\s*,')
    )

    return $maintenanceArgsHasForceKey -or $maintenanceArgsDirectForceAssignment
}

function Test-WatchdogCadenceFitsRecoveryWindow {
    <#
    .SYNOPSIS
        Asserts the watchdog is delivered often enough to still repair what it repairs.
    .DESCRIPTION
        The #342 recovery -- a run GitHub reported cancelled with every step green -- is only
        available inside MAX_RERUN_AGE_SECONDS of the run finishing. The cron is a REQUEST, not a
        cadence: measured over 300 runs (#448), GitHub delivered 65.5 of 288 requested triggers a
        day, a median gap of 21.3 minutes against a five-minute cron. So the interval that matters
        is the requested one multiplied by the throttle factor, and comparing the cron alone to the
        window would pass a schedule whose real gaps swallow it.

        Fails closed on a schedule this cannot read, because an unparsed cron is an unchecked one.
    #>
    param(
        [Parameter(Mandatory = $true)][string]$Content,
        [Parameter(Mandatory = $true)][int]$ThrottleFactor
    )

    # EVERY schedule, not the first: a workflow with two crons is delivered on the union, and the
    # slowest one is what a reader would reason from. Quoting is accepted in all three YAML spellings
    # so a purely stylistic edit cannot redden this with a message about intervals.
    $cronMatches = [regex]::Matches($Content, '(?m)^\s*-\s*cron:\s*(?<quote>["'']?)(?<schedule>[^"''\r\n]+)\k<quote>\s*$')
    $windowMatch = [regex]::Match($Content, '(?m)^\s*MAX_RERUN_AGE_SECONDS:\s*["'']?(?<seconds>\d+)["'']?\s*$')
    if ($cronMatches.Count -eq 0 -or -not $windowMatch.Success) {
        return $false
    }

    $slowestSeconds = 0
    foreach ($cronMatch in $cronMatches) {
        $everyMatch = [regex]::Match($cronMatch.Groups['schedule'].Value.Trim(), '^\*/(?<minutes>\d+) \* \* \* \*$')
        if (-not $everyMatch.Success) {
            return $false
        }

        $minutes = [int]$everyMatch.Groups['minutes'].Value
        if ($minutes -lt 1) {
            return $false
        }

        $seconds = $minutes * 60
        if ($seconds -gt $slowestSeconds) {
            $slowestSeconds = $seconds
        }
    }

    $windowSeconds = [int]$windowMatch.Groups['seconds'].Value
    return ($slowestSeconds * $ThrottleFactor) -lt $windowSeconds
}

function Test-JobInstallsOnlyRequiredNode {
    <#
        .SYNOPSIS
        True when Node installations serve package staging, native acceptance or diagnostics.

        .DESCRIPTION
        Assembly profiles are computed on the hosted matrix job. Licensed jobs may
        use npm on the release editor for package staging. Build diagnostics keep the
        exact dispatch, mode, version and held-lock guard.
    #>
    param([Parameter(Mandatory = $true)][AllowEmptyString()][string]$JobText)

    $setupNodeCount = @([regex]::Matches($JobText, 'actions/setup-node@')).Count
    $verifierSteps = [regex]::Matches($JobText, '(?ms)^      - name: Setup Node\.js for native acceptance verification\r?\n.*?(?=^      - name:|\z)')
    if ($verifierSteps.Count -gt 1) { return $false }
    if ($verifierSteps.Count -eq 1 -and
        [regex]::Matches($verifierSteps[0].Value, '(?m)^        uses: actions/setup-node@').Count -ne 1) {
        return $false
    }
    $releaseSteps = [regex]::Matches($JobText, '(?ms)^      - name: Setup Node\.js for release package staging\r?\n.*?(?=^      - name:|\z)')
    if ($releaseSteps.Count -gt 1 -or ($releaseSteps.Count -eq 1 -and
        -not $releaseSteps[0].Value.Contains('if: ${{ !cancelled() && matrix.unity-version == needs.matrix-config.outputs.release-unity-version }}'))) {
        return $false
    }
    $nativeSteps = [regex]::Matches($JobText, '(?ms)^      - name: Setup Node\.js for Standalone build diagnostics\r?\n(?<body>.*?)(?=^      - name:|\z)')
    if ($nativeSteps.Count -gt 1) { return $false }
    if ($nativeSteps.Count -eq 1) {
        $step = $nativeSteps[0].Value
        $guard = [regex]::Match($step, '(?ms)^        if: >-\r?\n(?<body>.*?)(?=^        [^ \r\n]|\z)')
        $folded = [regex]::Replace($guard.Groups['body'].Value, '\s+', ' ').Trim()
        $expected = '${{ !cancelled() && github.event_name == ''workflow_dispatch'' && inputs.native-diagnostics && inputs.test-mode == ''standalone'' && inputs.acceptance == ''none'' && matrix.unity-version == ''6000.6.0f1'' && steps.unity_lock.outputs.acquired == ''true'' }}'
        if ($folded -cne $expected -or [regex]::Matches($step, 'actions/setup-node@').Count -ne 1) { return $false }
    }
    return ($setupNodeCount -eq ($verifierSteps.Count + $releaseSteps.Count + $nativeSteps.Count))
}

$nativeNodeWorkflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../.github/workflows/unity-tests.yml') -Raw
$nativeNodeSubject = [regex]::Match($nativeNodeWorkflow, '(?ms)^      - name: Setup Node\.js for Standalone build diagnostics\r?\n.*?(?=^      - name:|\z)').Value
if ([string]::IsNullOrWhiteSpace($nativeNodeSubject) -or -not (Test-JobInstallsOnlyRequiredNode -JobText $nativeNodeSubject)) {
    throw 'Actual guarded build diagnostic Node step must be recognized.'
}
foreach ($control in @(
        @('github.event_name == ''workflow_dispatch''', 'github.event_name == ''push'''),
        @('steps.unity_lock.outputs.acquired == ''true''', 'true'),
        @('inputs.native-diagnostics', 'true'),
        @('inputs.acceptance == ''none''', 'true'),
        @('inputs.test-mode == ''standalone''', 'true'),
        @('matrix.unity-version == ''6000.6.0f1''', 'true')
    )) {
    if (-not $nativeNodeSubject.Contains($control[0]) -or (Test-JobInstallsOnlyRequiredNode -JobText $nativeNodeSubject.Replace($control[0], $control[1]))) {
        throw 'Weakened build diagnostic Node guard must be rejected.'
    }
}

$verifierNodeSubject = [regex]::Match($nativeNodeWorkflow, '(?ms)^      - name: Setup Node\.js for native acceptance verification\r?\n.*?(?=^      - name:|\z)').Value
if ([string]::IsNullOrWhiteSpace($verifierNodeSubject) -or
    -not (Test-JobInstallsOnlyRequiredNode -JobText $verifierNodeSubject) -or
    (Test-JobInstallsOnlyRequiredNode -JobText $verifierNodeSubject.Replace('native acceptance verification', 'assembly discovery'))) {
    throw 'The native acceptance verifier must retain its reviewed Node setup.'
}

function Test-NativeBuildReadbackWorkflow {
    param([string]$Content)
    $job = [regex]::Match($Content, '(?ms)^  native-historical-readback:\r?\n.*?(?=^  [A-Za-z][A-Za-z0-9_-]*:|\z)').Value
    $buildSteps = [regex]::Matches($job, '(?ms)^      - name: Read exact historical native Build evidence\r?\n.*?(?=^      - name:|\z)')
    if ($buildSteps.Count -ne 1) { return $false }
    $build = $buildSteps[0].Value
    foreach ($required in @(
            "inputs.native-readback-build-receipt-sha256 != ''",
            "steps.readback_standalone_input.outcome == 'success'",
            "steps.readback_host_idle.outcome == 'success'",
            'read-native-build-evidence.ps1',
            '-BuildReceiptPath ''.artifacts/native-readback/input/standalone/build-only-diagnostics/wproto/native-build-diagnostics/receipt.json''',
            '-ExpectedReceiptSha256 $env:UH_BUILD_RECEIPT_SHA256 -ExpectedMachine $env:UH_READBACK_MACHINE',
            'UH_BUILD_RECEIPT_SHA256: ${{ inputs.native-readback-build-receipt-sha256 }}'
        )) {
        if (-not $build.Contains($required)) { return $false }
    }
    foreach ($required in @(
            'runs-on: ${{ fromJSON(format(''["self-hosted","Windows","RAM-64GB",{0}]'', toJSON(inputs.native-readback-runner))) }}',
            'UH_READBACK_MACHINE: ${{ inputs.native-readback-machine }}',
            '-BuildReceipt:([bool]$env:UH_BUILD_RECEIPT_SHA256)',
            'if ([Environment]::MachineName -ine $env:UH_READBACK_MACHINE)',
            "inputs.native-readback-build-receipt-sha256 == '' && steps.readback_acceptance_input.outcome == 'success'",
            "inputs.native-readback-build-receipt-sha256 == '' && steps.readback_standalone_input.outcome == 'success'"
        )) {
        if (-not $job.Contains($required)) { return $false }
    }
    $sourceGuard = [regex]::Match($Content, '(?ms)^      - name: Validate Build readback source selection\r?\n.*?(?=^      - name:|\z)').Value
    return $sourceGuard.Contains("inputs.native-readback-build-receipt-sha256 != ''") -and $sourceGuard.Contains("throw 'Build readback requires an explicit original source run ID.'")
}

if (-not (Test-NativeBuildReadbackWorkflow -Content $nativeNodeWorkflow)) { throw 'Actual Build readback workflow must retain source, hash, host and outcome guards.' }
foreach ($control in @(
        @('-ExpectedMachine $env:UH_READBACK_MACHINE', "-ExpectedMachine 'other-runner'"),
        @('-ExpectedReceiptSha256 $env:UH_BUILD_RECEIPT_SHA256', '-ExpectedReceiptSha256 (''0'' * 64)'),
        @('native-build-diagnostics/receipt.json', 'native-build-diagnostics/other.json'),
        @("steps.readback_host_idle.outcome == 'success'", 'true'),
        @("steps.readback_standalone_input.outcome == 'success'", 'true'),
        @('-BuildReceipt:([bool]$env:UH_BUILD_RECEIPT_SHA256)', ''),
        @("inputs.native-readback-build-receipt-sha256 == ''", 'true'),
        @('Validate Build readback source selection', 'Removed source selection')
    )) {
    if (-not $nativeNodeWorkflow.Contains($control[0]) -or (Test-NativeBuildReadbackWorkflow -Content $nativeNodeWorkflow.Replace($control[0], $control[1]))) {
        throw 'Weakened historical Build readback workflow must be rejected.'
    }
}

function Get-BuildLockActionPins {
    param(
        [Parameter(Mandatory = $true)][string]$GitHubRoot,
        [Parameter(Mandatory = $true)][string[]]$RequiredActionNames
    )

    # Anchored to a live `uses:` line. Matching the action path anywhere would let a commented-out
    # reference satisfy the required-action check and then supply the SHA every downstream
    # assertion compares against -- the exact vacuous pass this function exists to prevent.
    $pattern = '(?m)^\s*(?:-\s*)?uses:\s*Ambiguous-Interactive/ambiguous-organization-build-lock/\.github/actions/(?<name>[A-Za-z0-9._-]+)@(?<ref>[^\s#]+)(?:[ \t]+#[ \t]*(?<comment>\S+))?'
    $observed = @{}

    $files = @(
        Get-ChildItem -LiteralPath $GitHubRoot -Recurse -File |
            Where-Object { $_.Extension -eq '.yml' -or $_.Extension -eq '.yaml' } |
            Sort-Object FullName
    )
    foreach ($file in $files) {
        $relativePath = $file.FullName.Substring($GitHubRoot.Length).TrimStart('\', '/').Replace('\', '/')
        foreach ($match in [regex]::Matches((Get-Content -LiteralPath $file.FullName -Raw), $pattern)) {
            $name = $match.Groups['name'].Value
            if (-not $observed.ContainsKey($name)) {
                $observed[$name] = @()
            }
            $observed[$name] += [pscustomobject]@{
                Reference = $match.Groups['ref'].Value
                Comment   = if ($match.Groups['comment'].Success) { $match.Groups['comment'].Value } else { '' }
                File      = ".github/$relativePath"
            }
        }
    }

    $failed = $false
    foreach ($name in $RequiredActionNames) {
        if (-not $observed.ContainsKey($name)) {
            Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::No workflow or composite action references the build-lock action '$name'. Every assertion about it would pass vacuously."
            $failed = $true
        }
    }

    $pins = @{}
    foreach ($name in ($observed.Keys | Sort-Object)) {
        $usages = @($observed[$name])

        $unpinned = @($usages | Where-Object { $_.Reference -cnotmatch '^[0-9a-f]{40}$' })
        if ($unpinned.Count -gt 0) {
            $detail = ($unpinned | ForEach-Object { "$($_.File) -> @$($_.Reference)" }) -join ', '
            Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Build-lock action '$name' must be pinned to a full 40-character commit SHA, never a tag or branch. Offending: $detail."
            $failed = $true
            continue
        }

        $distinctReferences = @(
            [string[]]@($usages | Select-Object -ExpandProperty Reference) |
                Sort-Object -CaseSensitive -Unique
        )
        if ($distinctReferences.Count -ne 1) {
            $detail = ($usages | ForEach-Object { "$($_.File) -> @$($_.Reference)" }) -join ', '
            Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Build-lock action '$name' is pinned to $($distinctReferences.Count) different commits. A partial bump leaves two versions live against one Unity seat. Usages: $detail."
            $failed = $true
            continue
        }

        $distinctComments = @(
            [string[]]@($usages | Select-Object -ExpandProperty Comment) |
                Sort-Object -CaseSensitive -Unique
        )
        if ($distinctComments.Count -ne 1) {
            $detail = ($usages | ForEach-Object { "$($_.File) -> '# $($_.Comment)'" }) -join ', '
            Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Build-lock action '$name' carries $($distinctComments.Count) different version comments for one commit. Usages: $detail."
            $failed = $true
            continue
        }

        $pins[$name] = [pscustomobject]@{
            Sha     = $distinctReferences[0]
            Comment = $distinctComments[0]
            Count   = $usages.Count
        }
    }

    if ($failed) {
        exit 1
    }

    return $pins
}

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

# The build-lock pins are derived from the workflows rather than restated here. Restating a SHA in
# this file never added a supply-chain control -- the `uses:` line IS the pin, and anyone able to
# edit it can edit a literal here in the same commit -- but it did guarantee that every Dependabot
# bump of those actions turned this test red for a reason no failure message named, on a bot PR
# nobody owns. What a test can protect is structure, so that is what Get-BuildLockActionPins
# asserts: every reference is a full commit SHA rather than a movable tag, and every job agrees on
# one SHA and one version comment per action, so a partial bump still fails loudly.
$buildLockPins = Get-BuildLockActionPins -GitHubRoot (Join-Path $repoRoot '.github') -RequiredActionNames @(
    'acquire-build-lock',
    'release-build-lock',
    'check-unity-runner-availability',
    'require-current-pr-head',
    'ensure-unity-editor',
    'return-unity-license',
    'require-confirmed-unity-cleanup',
    'classify-unity-cleanup-evidence'
)
$acquireBuildLockActionCommit = $buildLockPins['acquire-build-lock'].Sha
$acquireBuildLockActionComment = $buildLockPins['acquire-build-lock'].Comment
$buildLockActionCommit = $buildLockPins['release-build-lock'].Sha
$buildLockActionVersion = $buildLockPins['release-build-lock'].Comment
$runnerAvailabilityActionCommit = $buildLockPins['check-unity-runner-availability'].Sha
$runnerAvailabilityActionVersion = $buildLockPins['check-unity-runner-availability'].Comment
$currentPrHeadGuardCommit = $buildLockPins['require-current-pr-head'].Sha
$centralEditorActionCommit = $buildLockPins['ensure-unity-editor'].Sha
$centralReturnActionCommit = $buildLockPins['return-unity-license'].Sha
$centralCleanupGateCommit = $buildLockPins['require-confirmed-unity-cleanup'].Sha
$centralCleanupClassifierCommit = $buildLockPins['classify-unity-cleanup-evidence'].Sha
Write-Info "Derived build-lock pins: $((($buildLockPins.Keys | Sort-Object) | ForEach-Object { "$_@$($buildLockPins[$_].Sha.Substring(0, 8))" }) -join ' ')"

$workflowPath = Join-Path $repoRoot '.github/workflows/unity-tests.yml'
$benchmarksWorkflowPath = Join-Path $repoRoot '.github/workflows/unity-benchmarks.yml'
$releaseWorkflowPath = Join-Path $repoRoot '.github/workflows/release.yml'
$runnerBootstrapPath = Join-Path $repoRoot '.github/workflows/runner-bootstrap.yml'
$actionlintPath = Join-Path $repoRoot '.github/actionlint.yaml'
$runnerRunbookPath = Join-Path $repoRoot 'Tests/InternalDocs/unity-runners-after-transfer.md'
$runnerDiagnosticsActionPath = Join-Path $repoRoot '.github/actions/print-self-hosted-runner-diagnostics/action.yml'
$unityVersionsPath = Join-Path $repoRoot '.github/unity-versions.json'
$integrationPackagesPath = Join-Path $repoRoot '.github/integration-packages.json'
$windowsRunnerBootstrapPath = Join-Path $repoRoot 'scripts/unity/bootstrap-windows-runner.ps1'
$windowsRunnerMaintenancePath = Join-Path $repoRoot 'scripts/unity/maintain-windows-runner.ps1'
$windowsActionsRunnerInstallPath = Join-Path $repoRoot 'scripts/unity/install-windows-actions-runner.ps1'
$ensureEditorPath = Join-Path $repoRoot 'scripts/unity/ensure-editor.ps1'
$runCiTestsPath = Join-Path $repoRoot 'scripts/unity/run-ci-tests.ps1'
$runUnityDockerPath = Join-Path $repoRoot 'scripts/unity/run-unity-docker.sh'
$exportUnityPackagePath = Join-Path $repoRoot 'scripts/unity/export_unitypackage.py'

if (-not (Test-Path -LiteralPath $workflowPath)) {
    Write-Host "::error::Unity workflow not found: $workflowPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $benchmarksWorkflowPath)) {
    Write-Host "::error::Unity benchmarks workflow not found: $benchmarksWorkflowPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $releaseWorkflowPath)) {
    Write-Host "::error::Release workflow not found: $releaseWorkflowPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $runnerBootstrapPath)) {
    Write-Host "::error::Runner bootstrap workflow not found: $runnerBootstrapPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $actionlintPath)) {
    Write-Host "::error::Actionlint config not found: $actionlintPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $runnerRunbookPath)) {
    Write-Host "::error::Unity runner runbook not found: $runnerRunbookPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $runnerDiagnosticsActionPath)) {
    Write-Host "::error::Self-hosted runner diagnostics action not found: $runnerDiagnosticsActionPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $unityVersionsPath)) {
    Write-Host "::error::Unity versions config not found: $unityVersionsPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $integrationPackagesPath)) {
    Write-Host "::error::Integration package config not found: $integrationPackagesPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $windowsRunnerBootstrapPath)) {
    Write-Host "::error::Windows runner bootstrap script not found: $windowsRunnerBootstrapPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $windowsRunnerMaintenancePath)) {
    Write-Host "::error::Windows runner maintenance script not found: $windowsRunnerMaintenancePath"
    exit 1
}
if (-not (Test-Path -LiteralPath $windowsActionsRunnerInstallPath)) {
    Write-Host "::error::Windows Actions runner install script not found: $windowsActionsRunnerInstallPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $ensureEditorPath)) {
    Write-Host "::error::Unity ensure-editor script not found: $ensureEditorPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $runCiTestsPath)) {
    Write-Host "::error::Unity run-ci-tests script not found: $runCiTestsPath"
    exit 1
}
if (-not (Test-Path -LiteralPath $exportUnityPackagePath)) {
    Write-Host "::error::Unity package export script not found: $exportUnityPackagePath"
    exit 1
}

function Import-EnsureEditorWatchdogFunctions {
    param([Parameter(Mandatory = $true)][string]$ScriptPath)

    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$tokens, [ref]$errors)
    if ($errors -and $errors.Count -gt 0) {
        $details = @($errors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" })
        throw "ensure-editor.ps1 has parse errors: $($details -join '; ')"
    }

    foreach ($name in @(
        'ConvertTo-ProcessArgumentLine',
        'Get-EnsureEditorRetryDelaySeconds',
        'Get-EnsureEditorInstallTimeoutSeconds',
        'Get-EnsureEditorProbeTimeoutSeconds',
        'Get-EffectiveUnityCliTimeoutSeconds',
        'Get-RemainingUnityProvisioningBudgetSeconds',
        'Get-EnsureEditorProgressStallSeconds',
        'Get-EnsureEditorProgressNoticeIntervalSeconds',
        'Get-EnsureEditorQuarantineMoveRetryAttempts',
        'Get-UnityCliUpdateTimeoutSeconds',
        'Get-UnityCliUpdateRetryAttempts',
        'Get-UnityCliUpdateStallSeconds',
        'Get-UnityCliInstallStallSeconds',
        'Update-SessionPathFromRegistry',
        'Get-UnityCliCompatibilityMarkerPath',
        'Test-UnityCliCompatibilityHoldActive',
        'Test-UnityCliWriterKindSchemaFailure',
        'Invoke-UnityCliWriterKindCompatibilityRollback',
        'Set-UnityCliAutomationEnvironment',
        'Invoke-WithRetry',
        'Test-IsPathInsideDirectory',
        'Get-UnityCiAlternateInstallRoot',
        'Get-UnityEditorCandidates',
        'Find-UnityEditor',
        'Get-MissingRequiredEditorPayloadPaths',
        'Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor',
        'Install-UnityEditorModulesViaAtomicReinstall',
        'Get-CollapsedCliOutputTail',
        'Get-CliProgressTriple',
        'Get-LastCliProgressMessage',
        'Write-CiNotice',
        'Install-UnityEditorWithCiModules',
        'Invoke-UnityCliCapture',
        'Invoke-UnityCliCaptureWithTimeout',
        'Invoke-UnityCliSafe',
        'Get-UnityCliOutput',
        'Test-LooksLikeAbsolutePath',
        'Get-UnityCliInstallRoot',
        'Confirm-UnityCliManagedInstallRoot',
        'Move-UnityInstallDirectoryToQuarantine',
        'Get-UnityProvisioningProfile',
        'Assert-UnityProvisioningProfile',
        'Get-UnityCiModuleSpec',
        'Get-UnityCiModuleSpecForProfile',
        'Get-UnityCiModuleIds',
        'Get-UnityCiVerifiedModuleGroups',
        'Test-AnyUnityLeafPresent',
        'Test-UnityCiModuleGroupPresent'
    )) {
        $functionAst = $ast.FindAll(
            {
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
            },
            $true
        ) | Select-Object -First 1
        if (-not $functionAst) {
            throw "Function '$name' not found in ensure-editor.ps1"
        }

        Invoke-Expression "function script:$name $($functionAst.Body.Extent.Text)"
    }
}

function Get-EnsureEditorInstallTimeoutForProfile {
    param([Parameter(Mandatory = $true)][string]$Profile)

    $script:UnityProvisioningProfile = $Profile
    return Get-EnsureEditorInstallTimeoutSeconds
}

function Invoke-EnsureEditorWatchdogProbe {
    param(
        [Parameter(Mandatory = $true)][string]$ChildCommand,
        [int]$StallSeconds = 1,
        [int]$TimeoutSeconds = 30
    )

    return Invoke-UnityCliCaptureWithTimeout `
        -Arguments @('-NoProfile', '-Command', $ChildCommand) `
        -TimeoutSeconds $TimeoutSeconds `
        -TimeoutKnob 'TEST_TIMEOUT_SECONDS' `
        -StallSeconds $StallSeconds `
        -StallKnob 'TEST_STALL_SECONDS'
}

function Import-RunCiTestsFunction {
    param(
        [Parameter(Mandatory = $true)][string]$ScriptPath,
        [Parameter(Mandatory = $true)][string]$FunctionName
    )

    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($ScriptPath, [ref]$tokens, [ref]$errors)
    if ($errors -and $errors.Count -gt 0) {
        $details = @($errors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" })
        throw "run-ci-tests.ps1 has parse errors: $($details -join '; ')"
    }

    $functionAst = $ast.FindAll(
        {
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $FunctionName
        },
        $true
    ) | Select-Object -First 1
    if (-not $functionAst) {
        throw "Function '$FunctionName' not found in run-ci-tests.ps1"
    }

    Invoke-Expression "function script:$FunctionName $($functionAst.Body.Extent.Text)"
}

function Get-WorkflowJobTexts {
    param([string[]]$WorkflowLines)

    $texts = @{}
    $insideWorkflowJobs = $false
    for ($lineIndex = 0; $lineIndex -lt $WorkflowLines.Count; $lineIndex++) {
        if ($WorkflowLines[$lineIndex] -match '^jobs:\s*$') {
            $insideWorkflowJobs = $true
            continue
        }

        if (-not $insideWorkflowJobs) {
            continue
        }

        if ($WorkflowLines[$lineIndex] -match '^[A-Za-z0-9_-]+:\s*$') {
            break
        }

        $jobMatch = [regex]::Match($WorkflowLines[$lineIndex], '^  ([A-Za-z0-9_-]+):\s*$')
        if (-not $jobMatch.Success) {
            continue
        }

        $jobId = $jobMatch.Groups[1].Value
        $start = $lineIndex
        $end = $WorkflowLines.Count
        for ($nextLineIndex = $lineIndex + 1; $nextLineIndex -lt $WorkflowLines.Count; $nextLineIndex++) {
            if ($WorkflowLines[$nextLineIndex] -match '^  [A-Za-z0-9_-]+:\s*$') {
                $end = $nextLineIndex
                break
            }
        }

        $texts[$jobId] = (@($WorkflowLines[$start..($end - 1)]) -join "`n")
        $lineIndex = $end - 1
    }

    return $texts
}

function Test-UnityLockCleanupIsGated {
    param(
        [Parameter(Mandatory = $true)][hashtable]$Jobs,
        [Parameter(Mandatory = $true)][string]$WorkflowFile,
        [Parameter(Mandatory = $true)][hashtable]$LicensedWorkStepNames
    )

    $acquireUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/acquire-build-lock@$acquireBuildLockActionCommit"
    $releaseUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/release-build-lock@$buildLockActionCommit"
    $centralReturnUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/return-unity-license@$centralReturnActionCommit"
    $centralClassifierUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/classify-unity-cleanup-evidence@$centralCleanupClassifierCommit"
    $centralCleanupGate = 'if: ${{ always() && steps.unity_lock.outputs.acquired == ''true'' }}'
    $centralReleaseGate = 'if: always()'
    $acquireUsesLineSuffix = '[ \t]+# ' + [regex]::Escape($acquireBuildLockActionComment) + '[ \t]*\r?$'
    $buildLockUsesLineSuffix = '[ \t]+# ' + [regex]::Escape($buildLockActionVersion) + '[ \t]*\r?$'

    $acquirePattern = '(?m)- name: Acquire organization Unity lock\s*\r?\n\s+id:\s+unity_lock\s*\r?\n(?:[^\r\n]*\r?\n)*?\s+uses:\s+' + [regex]::Escape($acquireUses) + $acquireUsesLineSuffix
    $failures = @()

    foreach ($job in $Jobs.GetEnumerator()) {
        $jobText = [string]$job.Value
        $usesUnityLock = (
            $jobText.Contains($acquireUses) -or
            $jobText.Contains($releaseUses) -or
            $jobText.Contains($centralReturnUses)
        )
        if (-not $usesUnityLock) {
            continue
        }

        $acquireIndex = $jobText.IndexOf('- name: Acquire organization Unity lock', [StringComparison]::Ordinal)
        $returnIndex = $jobText.IndexOf('- name: Return Unity license', [StringComparison]::Ordinal)
        $releaseIndex = $jobText.IndexOf('- name: Release organization Unity lock', [StringComparison]::Ordinal)
        [string[]]$declaredLicensedWorkSteps = if ($LicensedWorkStepNames.ContainsKey($job.Key)) {
            @($LicensedWorkStepNames[$job.Key] | ForEach-Object { [string]$_ })
        } else {
            @()
        }
        $acquireStep = [regex]::Match($jobText, '(?ms)^\s+- name: Acquire organization Unity lock\s*$.*?(?=^\s+- name:|\z)')
        $releaseStep = [regex]::Match($jobText, '(?ms)^\s+- name: Release organization Unity lock\s*$.*?(?=^\s+- name:|\z)')
        $returnStep = [regex]::Match($jobText, '(?ms)^\s+- name: Return Unity license\s*$.*?(?=^\s+- name:|\z)')
        $returnPattern = '(?ms)- name: Return Unity license\s*\r?\n\s+id:\s+return_unity_license\s*\r?\n\s+' + [regex]::Escape($centralCleanupGate) + '\s*\r?\n\s+timeout-minutes:\s+5\s*\r?\n\s+uses:\s+' + [regex]::Escape($centralReturnUses) + $buildLockUsesLineSuffix
        $releasePattern = '(?m)- name: Release organization Unity lock\s*\r?\n\s+id:\s+release_unity_lock\s*\r?\n\s+' + [regex]::Escape($centralReleaseGate) + '\s*\r?\n\s+timeout-minutes:\s+5\s*\r?\n\s+uses:\s+' + [regex]::Escape($releaseUses) + $buildLockUsesLineSuffix
        $acquireHolder = [regex]::Match($acquireStep.Value, '(?m)^\s+holder-id-suffix:\s*(?<value>[^\r\n]+)')
        $releaseHolder = [regex]::Match($releaseStep.Value, '(?m)^\s+holder-id-suffix:\s*(?<value>[^\r\n]+)')
        $acquireRunner = [regex]::Match($acquireStep.Value, '(?m)^\s+runner-id:\s*(?<value>[^\r\n]+)')
        $releaseRunner = [regex]::Match($releaseStep.Value, '(?m)^\s+runner-id:\s*(?<value>[^\r\n]+)')

        if ($jobText -notmatch $acquirePattern) {
            $failures += "$($job.Key): acquire step must have id unity_lock before uses"
        }
        if ($jobText -notmatch $returnPattern) {
            $failures += "$($job.Key): return-unity-license must be identified, success-gated, bounded to five minutes, and non-masking"
        }
        # Enrollment contract: the unitypackage editor gate and central return
        # pin the reviewed release version LITERALLY (a resolver output could
        # drift between the ensure and return pins inside one job). The pinned
        # version must stay identical to `release` in .github/unity-versions.json,
        # which matrix-config's drift assert and the release workflow enforce.
        # Quoting is the formatter's canonical double-quote form; the contract checks
        # the literal pin, not the quote style.
        $expectedVersion = switch ($job.Key) {
            'benchmarks' { '"6000.6.0f1"' }
            'unitypackage' { '"6000.6.0f1"' }
            default { '${{ matrix.unity-version }}' }
        }
        if (
                -not $returnStep.Value.Contains("unity-version: $expectedVersion") -or
                $returnStep.Value -notmatch '(?m)^\s+tool-cache:\s+\$\{\{ runner\.tool_cache \}\}\s*$' -or
                $jobText -notmatch ('(?ms)- name: Classify Unity cleanup evidence\s*\r?\n\s+id:\s+cleanup_classification\s*\r?\n\s+' + [regex]::Escape($centralCleanupGate) + '.*?uses:\s+' + [regex]::Escape($centralClassifierUses) + $buildLockUsesLineSuffix + '.*?return-log-digest:\s+\$\{\{ steps\.return_unity_license\.outputs\.return-log-digest \}\}')
            ) {
            $failures += "$($job.Key): central Windows cleanup must bind the canonical editor version/tool cache and digest-bound classifier"
        }
        if ($jobText -notmatch $releasePattern) {
            $failures += "$($job.Key): release-build-lock must be five-minute bounded and run after every non-skipped acquire outcome"
        }
        if ($declaredLicensedWorkSteps.Count -eq 0) {
            $failures += "$($job.Key): every lock-owning job must declare at least one licensed-work step"
        }
        foreach ($licensedWorkStepName in $declaredLicensedWorkSteps) {
            $licensedWorkIndex = $jobText.IndexOf("- name: $licensedWorkStepName", [StringComparison]::Ordinal)
            $licensedWorkStep = [regex]::Match(
                $jobText,
                '(?ms)^\s+- name: ' + [regex]::Escape($licensedWorkStepName) + '\s*$.*?(?=^\s+- name:|\z)'
            )
            if (-not (0 -le $acquireIndex -and $acquireIndex -lt $licensedWorkIndex -and $licensedWorkIndex -lt $returnIndex -and $returnIndex -lt $releaseIndex)) {
                $failures += "$($job.Key): lock lifecycle order must be acquire, licensed work '$licensedWorkStepName', identified cleanup, then release"
            }
            $timeoutMatch = [regex]::Match($licensedWorkStep.Value, '(?m)^\s+timeout-minutes:\s+(?<value>\S.*)$')
            $timeoutValue = if ($timeoutMatch.Success) { $timeoutMatch.Groups['value'].Value.Trim() } else { '' }
            $literalTimeout = 0
            $conditionalTimeoutMatch = [regex]::Match(
                $timeoutValue,
                '^\$\{\{\s*\(matrix\.test-mode == ''standalone'' && (?<standalone>\d+)\) \|\| (?<default>\d+)\s*\}\}$'
            )
            $hasPositiveTimeout = (
                ([int]::TryParse($timeoutValue, [ref]$literalTimeout) -and $literalTimeout -gt 0) -or
                ($job.Key -ceq 'unity-measurements' -and $licensedWorkStepName -ceq 'Run additional native acceptance' -and
                    $timeoutValue -ceq '${{ inputs.acceptance == ''wproto'' && 150 || 120 }}') -or
                ($conditionalTimeoutMatch.Success -and
                    [int]$conditionalTimeoutMatch.Groups['standalone'].Value -gt 0 -and
                    [int]$conditionalTimeoutMatch.Groups['default'].Value -gt 0)
            )
            if (-not $licensedWorkStep.Success -or -not $hasPositiveTimeout) {
                $failures += "$($job.Key): licensed work '$licensedWorkStepName' must have a positive literal or contract-evaluable step timeout so a hung Unity process cannot retain the shared seat until the job timeout"
            }
        }
        if (-not $acquireHolder.Success -or -not $releaseHolder.Success -or $acquireHolder.Groups['value'].Value.Trim() -ne $releaseHolder.Groups['value'].Value.Trim()) {
            $failures += "$($job.Key): acquire and release must use the same holder-id-suffix"
        }
        if (-not $acquireRunner.Success -or -not $releaseRunner.Success -or $acquireRunner.Groups['value'].Value.Trim() -ne $releaseRunner.Groups['value'].Value.Trim()) {
            $failures += "$($job.Key): acquire and release must use the same runner-id"
        }
        $cleanupOutputStep = 'cleanup_classification'
        if (
            $releaseStep.Value -notmatch "(?m)^\s+resource-cleanup-status:\s+\`$\{\{ steps\.$cleanupOutputStep\.outputs\.resource-cleanup-status \}\}\s*`$" -or
            $releaseStep.Value -notmatch "(?m)^\s+resource-health:\s+\`$\{\{ steps\.$cleanupOutputStep\.outputs\.resource-health \}\}\s*`$" -or
            $releaseStep.Value -notmatch "(?m)^\s+resource-reason:\s+\`$\{\{ steps\.$cleanupOutputStep\.outputs\.resource-reason \}\}\s*`$"
        ) {
            $failures += "$($job.Key): release must pass the identified cleanup status, health, and reason outputs"
        }
    }

    if ($failures.Count -gt 0) {
        Write-Host "::error file=$WorkflowFile::Unity lock cleanup contract failed: $($failures -join '; ')"
        return $false
    }

    return $true
}

function Test-UnityLockAppConfiguration {
    param(
        [Parameter(Mandatory = $true)][string]$Content,
        [Parameter(Mandatory = $true)][string]$WorkflowFile
    )

    $lockSteps = @(
        [regex]::Matches(
            $Content,
            '(?ms)^\s+- name: (?:Acquire|Release) organization Unity lock\s*$.*?(?=^\s+- name:|\z)'
        )
    )
    $failures = @()

    if ($lockSteps.Count -eq 0) {
        $failures += 'workflow must contain at least one Unity lock step'
    }

    foreach ($lockStep in $lockSteps) {
        $stepText = $lockStep.Value
        $isAcquireStep = $stepText.Contains('Acquire organization Unity lock')
        $stepKind = if ($isAcquireStep) { 'Acquire' } else { 'Release' }
        $expectedAction = if ($isAcquireStep) {
            "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/acquire-build-lock@$acquireBuildLockActionCommit"
        } else {
            "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/release-build-lock@$buildLockActionCommit"
        }

        $expectedComment = if ($isAcquireStep) { $acquireBuildLockActionComment } else { $buildLockActionVersion }
        $exactActionPattern = '(?m)^\s+uses:\s+' + [regex]::Escape($expectedAction) + '[ \t]+# ' + [regex]::Escape($expectedComment) + '[ \t]*\r?$'
        if ($stepText -notmatch $exactActionPattern) {
            $failures += "$stepKind lock step must use $expectedAction"
        }
        if ($stepText -notmatch '(?m)^\s+runner-id:\s+\$\{\{ runner\.name \}\}\s*$') {
            $failures += "$stepKind lock step must pass runner-id from runner.name"
        }
        if ($stepText -notmatch '(?m)^\s+BUILD_LOCK_APP_ID:\s+\$\{\{ secrets\.BUILD_LOCK_APP_ID \}\}\s*$') {
            $failures += "$stepKind lock step must pass the GitHub App ID secret"
        }
        if ($stepText -notmatch '(?m)^\s+BUILD_LOCK_APP_PRIVATE_KEY:\s+\$\{\{ secrets\.BUILD_LOCK_APP_PRIVATE_KEY \}\}\s*$') {
            $failures += "$stepKind lock step must pass the GitHub App private key secret"
        }
    }

    $legacyTokenPattern = '(?:ORG_)?BUILD_LOCK_' + 'TOKEN'
    if ($Content -match $legacyTokenPattern) {
        $failures += 'legacy build lock tokens must not be referenced'
    }

    if ($failures.Count -gt 0) {
        Write-Host "::error file=$WorkflowFile::Unity lock App configuration contract failed: $($failures -join '; ')"
        return $false
    }

    return $true
}

[string[]]$lines = Get-Content -LiteralPath $workflowPath
[string]$workflowContent = $lines -join "`n"
[string[]]$benchmarksWorkflowLines = Get-Content -LiteralPath $benchmarksWorkflowPath
[string]$benchmarksWorkflowContent = $benchmarksWorkflowLines -join "`n"
[string[]]$releaseWorkflowLines = Get-Content -LiteralPath $releaseWorkflowPath
[string[]]$runnerBootstrapLines = Get-Content -LiteralPath $runnerBootstrapPath
[string]$runnerBootstrapContent = Get-Content -LiteralPath $runnerBootstrapPath -Raw
[string]$actionlintContent = Get-Content -LiteralPath $actionlintPath -Raw
[string]$runnerRunbookContent = Get-Content -LiteralPath $runnerRunbookPath -Raw
[string]$runnerDiagnosticsActionContent = Get-Content -LiteralPath $runnerDiagnosticsActionPath -Raw
[string]$windowsRunnerBootstrapContent = Get-Content -LiteralPath $windowsRunnerBootstrapPath -Raw
[string]$windowsRunnerMaintenanceContent = Get-Content -LiteralPath $windowsRunnerMaintenancePath -Raw
[string]$windowsActionsRunnerInstallContent = Get-Content -LiteralPath $windowsActionsRunnerInstallPath -Raw
[string]$ensureEditorContent = Get-Content -LiteralPath $ensureEditorPath -Raw
[string]$runCiTestsContent = Get-Content -LiteralPath $runCiTestsPath -Raw
[string]$runUnityDockerContent = Get-Content -LiteralPath $runUnityDockerPath -Raw
[string]$exportUnityPackageContent = Get-Content -LiteralPath $exportUnityPackagePath -Raw
$unityVersionsConfig = Get-Content -LiteralPath $unityVersionsPath -Raw | ConvertFrom-Json
$integrationPackagesConfig = Get-Content -LiteralPath $integrationPackagesPath -Raw | ConvertFrom-Json
[string[]]$unityVersions = @(
    $unityVersionsConfig.all |
        ForEach-Object { [string]$_ } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
)
[bool]$failed = $false
[bool]$insideJobs = $false
$jobTexts = Get-WorkflowJobTexts -WorkflowLines $lines
$benchmarksJobTexts = Get-WorkflowJobTexts -WorkflowLines $benchmarksWorkflowLines
$releaseJobTexts = Get-WorkflowJobTexts -WorkflowLines $releaseWorkflowLines
$runnerBootstrapJobTexts = Get-WorkflowJobTexts -WorkflowLines $runnerBootstrapLines

$unityTestWorkflowsAvoidUnusedDependencies = (
    -not $workflowContent.Contains('lfs: true') -and
    -not $benchmarksWorkflowContent.Contains('lfs: true') -and
    -not $runCiTestsContent.Contains('com.unity.test-framework.performance') -and
    -not $runCiTestsContent.Contains('PerformanceFrameworkVersion')
)
if (-not $unityTestWorkflowsAvoidUnusedDependencies) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::Unity test workflows must not fetch absent Git LFS objects or install the unused Unity performance-testing package; benchmarks use raw Stopwatch measurements.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked Unity test workflows avoid unused Git LFS and performance-package dependencies.'
}

$benchmarkJob = if ($benchmarksJobTexts.ContainsKey('benchmarks')) { [string]$benchmarksJobTexts['benchmarks'] } else { '' }
$benchmarkCaseTimeouts = @(
    foreach ($sourceFile in Get-ChildItem -LiteralPath (Join-Path $repoRoot 'Tests/Runtime/Performance') -Filter '*.cs') {
        [string]$sourceText = Get-Content -LiteralPath $sourceFile.FullName -Raw
        foreach ($timeout in [regex]::Matches($sourceText, '(?:BenchmarkTimeoutMilliseconds\s*=\s*|\bTimeout\s*\(\s*)(?<milliseconds>[\d_]+)')) {
            [int]$milliseconds = $timeout.Groups['milliseconds'].Value.Replace('_', '')
            [int][Math]::Ceiling($milliseconds / 1000.0)
        }
    }
)
[int]$longestBenchmarkCaseSeconds = if ($benchmarkCaseTimeouts.Count -gt 0) { ($benchmarkCaseTimeouts | Measure-Object -Maximum).Maximum } else { 0 }
if (-not (Test-BenchmarkProgressBudget -JobText $benchmarkJob -LongestCaseSeconds $longestBenchmarkCaseSeconds)) {
    Write-Host '::error file=.github/workflows/unity-benchmarks.yml::Stream benchmark test starts/completions and keep a bounded silence guard at least five minutes above the longest declared performance case timeout.'
    $failed = $true
}
foreach ($invalidBudget in @(
        $benchmarkJob.Replace('UH_STREAM_TEST_RESULTS: "1"', 'UH_STREAM_TEST_RESULTS: "0"'),
        ($benchmarkJob.Replace('UH_STREAM_TEST_RESULTS: "1"', 'UH_STREAM_TEST_RESULTS: "0"') + "`n        env:`n          UH_STREAM_TEST_RESULTS: `"1`"`n"),
        ($benchmarkJob -replace 'UH_EDITOR_TEST_STALL_SECONDS: "\d+"', 'UH_EDITOR_TEST_STALL_SECONDS: "300"'),
        ($benchmarkJob -replace 'UH_EDITOR_TEST_STALL_SECONDS: "\d+"', 'UH_EDITOR_TEST_STALL_SECONDS: "0"'),
        ($benchmarkJob -replace 'UH_EDITOR_TEST_STALL_SECONDS: "\d+"', 'UH_EDITOR_TEST_STALL_SECONDS: "6600"'),
        ($benchmarkJob -replace '(?m)^\s+UH_EDITOR_TEST_STALL_SECONDS: "\d+"\s*$', '')
    )) {
    if (Test-BenchmarkProgressBudget -JobText $invalidBudget -LongestCaseSeconds $longestBenchmarkCaseSeconds) {
        Write-Host '::error::Benchmark progress-budget contract accepted a missing, short, disabled, or unbounded watchdog configuration.'
        $failed = $true
    }
}
Write-Info "Checked benchmark progress and bounded silence budget against the longest declared case ($longestBenchmarkCaseSeconds seconds), including negative controls."
$benchmarkInvocationCount = [regex]::Matches(
    $benchmarkJob,
    [regex]::Escape('./scripts/unity/run-ci-tests.ps1')
).Count
$benchmarkRunsThoroughRandomInSharedInvocation = (
    $benchmarkInvocationCount -eq 1 -and
    -not $benchmarkJob.Contains('Run Random suite at full sample count') -and
    -not $benchmarkJob.Contains('benchmarks-random') -and
    $benchmarkJob.Contains('UH_BENCHMARK_ASSEMBLIES: WallstopStudios.UnityHelpers.Tests.Runtime.Performance;WallstopStudios.UnityHelpers.Tests.Runtime.Random') -and
    $benchmarkJob.Contains('UH_UNITY_TEST_CATEGORY: "Performance;Stress;Fast"') -and
    $benchmarkJob.Contains('UH_RANDOM_SAMPLE_COUNT: "12750000"') -and
    $benchmarkJob.Contains('UH_RANDOM_NOISE_MAP_ITERATIONS: "1000"') -and
    $benchmarkJob.Contains('UH_EDITOR_TEST_TIMEOUT_SECONDS: "6600"') -and
    -not $benchmarkJob.Contains("matrix.test-mode == 'editmode'") -and
    $benchmarkJob.Contains('-AssemblyNames $env:UH_BENCHMARK_ASSEMBLIES')
)
if (-not $benchmarkRunsThoroughRandomInSharedInvocation) {
    Write-Host '::error file=.github/workflows/unity-benchmarks.yml::The benchmark leg must run Performance/Stress/Fast and the full-sample Random assembly in one Unity invocation with explicit assembly scoping, and must not branch its configuration on a test-mode that no longer exists.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked weekly performance and thorough Random coverage share one Unity invocation.'
}

$benchmarkAssemblyDiscoveryIsCentralized = (
    $benchmarksJobTexts.ContainsKey('matrix-config') -and
    $benchmarksJobTexts['matrix-config'].Contains('- name: Setup Node.js for assembly discovery') -and
    $benchmarksJobTexts['matrix-config'].Contains('require("./scripts/unity/lib/asmdef-discovery.js")') -and
    $benchmarksJobTexts['matrix-config'].Contains('const performanceAssembly = "WallstopStudios.UnityHelpers.Tests.Runtime.Performance"') -and
    $benchmarksJobTexts['matrix-config'].Contains('const randomAssembly = "WallstopStudios.UnityHelpers.Tests.Runtime.Random"') -and
    $benchmarksJobTexts['matrix-config'].Contains('for (const required of [performanceAssembly, randomAssembly])') -and
    $benchmarksJobTexts['matrix-config'].Contains('benchmarkProfile("playmode")') -and
    -not $benchmarksJobTexts['matrix-config'].Contains('editmode: benchmarkProfile("editmode")') -and
    $benchmarksWorkflowContent.Contains('expected-result-files: ${{ steps.resolve.outputs.expected-result-files }}') -and
    $benchmarksWorkflowContent.Contains('allow-baseline-refresh: ${{ steps.resolve.outputs.allow-baseline-refresh }}') -and
    $benchmarksJobTexts['matrix-config'].Contains('latest="$(jq -r ''.all[-1]'' .github/unity-versions.json)"') -and
    $benchmarksJobTexts['matrix-config'].Contains('if [ "${latest}" != "6000.6.0f1" ]') -and
    $benchmarkJob.Contains('name: Benchmarks 6000.6.0f1 playmode') -and
    $benchmarkJob.Contains('unity-version: "6000.6.0f1"') -and
    $benchmarkJob.Contains("-TestMode 'playmode'") -and
    -not $benchmarkJob.Contains('strategy:') -and
    -not $benchmarkJob.Contains('matrix.') -and
    $benchmarkJob.Contains('expected-empty: false') -and
    (Test-JobInstallsOnlyRequiredNode -JobText $benchmarkJob) -and
    -not $benchmarkJob.Contains('./.github/actions/compute-unity-assemblies') -and
    -not $benchmarkJob.Contains('steps.compute')
)
if (-not $benchmarkAssemblyDiscoveryIsCentralized) {
    Write-Host '::error file=.github/workflows/unity-benchmarks.yml::Resolve and validate the exact non-empty Performance and Random benchmark profile in hosted configuration, run one pinned latest-Unity PlayMode benchmark job, and do not install Node or rediscover asmdefs on the self-hosted leg.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked benchmark assembly discovery is authoritative and centralized.'
}

$benchmarkExpectedResultFilesAreLatestOnly = (
    [regex]::Matches($benchmarksWorkflowContent, [regex]::Escape('echo "expected-result-count=1"')).Count -eq 1 -and
    [regex]::Matches($benchmarksWorkflowContent, [regex]::Escape('echo "expected-result-files=[\"results-${latest}-playmode.xml\"]"')).Count -eq 1
)
if (-not $benchmarkExpectedResultFilesAreLatestOnly) {
    Write-Host '::error file=.github/workflows/unity-benchmarks.yml::The benchmark configuration must expect exactly the latest-version PlayMode result identity.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Executed the benchmark expected-result-files jq program against a hyphenated-key fixture.'
}

$benchmarkScript = Get-Content -LiteralPath (Join-Path $repoRoot 'scripts/ci/benchmark_results.py') -Raw
$benchmarkCommand = 'run: uv run --quiet --project scripts/python~ --locked --no-dev python scripts/ci/benchmark_results.py'
$benchmarkBaselineRequiresCompleteFreshMatrix = (
    $benchmarksWorkflowContent.Contains('expected-result-count: ${{ steps.resolve.outputs.expected-result-count }}') -and
    $benchmarksWorkflowContent.Contains('BENCHMARKS_RESULT: ${{ needs.benchmarks.result }}') -and
    $benchmarksWorkflowContent.Contains('ALLOW_BASELINE_REFRESH: ${{ needs.matrix-config.outputs.allow-baseline-refresh }}') -and
    $benchmarksWorkflowContent.Contains('EXPECTED_RESULT_FILES: ${{ needs.matrix-config.outputs.expected-result-files }}') -and
    $benchmarksWorkflowContent.Contains('uses: ./.github/actions/setup-python-tools') -and
    $benchmarksWorkflowContent.Contains('EXPECTED_RESULT_COUNT: ${{ needs.matrix-config.outputs.expected-result-count }}') -and
    $benchmarksWorkflowContent.Contains("$benchmarkCommand stage") -and
    $benchmarksWorkflowContent.Contains("$benchmarkCommand assemble") -and
    $benchmarksWorkflowContent.Contains("$benchmarkCommand publish") -and
    $benchmarksWorkflowContent.Contains("$benchmarkCommand compare") -and
    $benchmarkScript.Contains('required("BENCHMARKS_RESULT", "success|failure|cancelled|skipped")') -and
    $benchmarkScript.Contains('required("ALLOW_BASELINE_REFRESH", "true|false") == "true"') -and
    $benchmarkScript.Contains('required("EXPECTED_RESULT_COUNT", "1")') -and
    $benchmarkScript.Contains('json.loads(os.environ.get("EXPECTED_RESULT_FILES", "null")) != [name]') -and
    $benchmarkScript.Contains('evaluate_refresh(status, allowed, [name], files, count_metrics(str(DOWNLOAD), files))') -and
    $benchmarkScript.Contains('if not decision["complete"]:') -and
    $benchmarkScript.Contains('output("complete-matrix", "true")') -and
    $benchmarkScript.Contains('output("complete-matrix", "false")') -and
    $benchmarkJob.Contains('required-test-name: WallstopStudios.UnityHelpers.Tests.Runtime.Performance.RelationalComponentBenchmarkTests.Benchmark') -and
    $benchmarksWorkflowContent.Contains('artifact-ids: ${{ needs.benchmarks.outputs.staged-results-id }}') -and
    $benchmarkScript.Contains('DOWNLOAD = Path("perf-download")') -and
    $benchmarksWorkflowContent.Contains('- name: Upload incomplete matrix diagnostics') -and
    $benchmarksWorkflowContent.Contains("if: `${{ !cancelled() && steps.assemble.outputs.complete-matrix != 'true' }}") -and
    $benchmarksWorkflowContent.Contains('path: perf-download/results-*.xml') -and
    $benchmarksWorkflowContent.Contains('run: npm run sync:benchmark-tables') -and
    $benchmarksWorkflowContent.Contains("if: `${{ steps.assemble.outputs.complete-matrix == 'true' }}") -and
    $benchmarkScript.Contains('--require-complete-baseline') -and
    (-not $benchmarkScript.Contains('--update-baseline')) -and
    (-not $benchmarksWorkflowContent.Contains('--update-baseline'))
)
if (-not $benchmarkBaselineRequiresCompleteFreshMatrix) {
    Write-Host '::error file=.github/workflows/unity-benchmarks.yml::Require the exact benchmark test, artifact and metrics before updating the reports. Keep diagnostics separate and preserve the acceptance baseline.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked partial benchmark runs cannot mix stale XML into reports or automatically promote baselines.'
}

if ($exportUnityPackageContent -notmatch '(?m)^\s*"-releaseCodeOptimization",\s*$') {
    Write-Host '::error file=scripts/unity/export_unitypackage.py::The release payload compile must pass -releaseCodeOptimization so the unitypackage smoke covers the same optimized assembly contract as Unity CI.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked unitypackage export compiles optimized release assemblies.'
}

$maintenanceTokens = $null
$maintenanceParseErrors = $null
$windowsRunnerMaintenanceAst = [System.Management.Automation.Language.Parser]::ParseFile(
    $windowsRunnerMaintenancePath,
    [ref]$maintenanceTokens,
    [ref]$maintenanceParseErrors
)
if ($maintenanceParseErrors -and $maintenanceParseErrors.Count -gt 0) {
    $details = @($maintenanceParseErrors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" })
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Could not parse runner maintenance script: $($details -join '; ')"
    $failed = $true
}

$runnerMaintenanceScriptParameters = @()
if ($windowsRunnerMaintenanceAst.ParamBlock) {
    $runnerMaintenanceScriptParameters = @($windowsRunnerMaintenanceAst.ParamBlock.Parameters)
}
$runnerMaintenanceFunctionAst = $windowsRunnerMaintenanceAst.FindAll(
    {
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-WindowsRunnerMaintenance'
    },
    $true
) | Select-Object -First 1
if (-not $runnerMaintenanceFunctionAst) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Runner maintenance script must define Invoke-WindowsRunnerMaintenance."
    $failed = $true
}
$runnerMaintenanceFunctionParameters = @()
if ($runnerMaintenanceFunctionAst -and $runnerMaintenanceFunctionAst.Body.ParamBlock) {
    $runnerMaintenanceFunctionParameters = @($runnerMaintenanceFunctionAst.Body.ParamBlock.Parameters)
}

$ensureEditorTokens = $null
$ensureEditorParseErrors = $null
$ensureEditorAst = [System.Management.Automation.Language.Parser]::ParseFile(
    $ensureEditorPath,
    [ref]$ensureEditorTokens,
    [ref]$ensureEditorParseErrors
)
if ($ensureEditorParseErrors -and $ensureEditorParseErrors.Count -gt 0) {
    $details = @($ensureEditorParseErrors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" })
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Could not parse ensure-editor script: $($details -join '; ')"
    $failed = $true
}

function Get-FunctionAstByName {
    param(
        [Parameter(Mandatory = $true)]$Ast,
        [Parameter(Mandatory = $true)][string]$Name
    )

    $Ast.FindAll(
        {
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $Name
        },
        $true
    ) | Select-Object -First 1
}

function Get-FunctionCommandNames {
    param([Parameter(Mandatory = $true)]$FunctionAst)

    @(
        $FunctionAst.Body.FindAll(
            {
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst]
            },
            $true
        ) | ForEach-Object { $_.GetCommandName() } | Where-Object {
            -not [string]::IsNullOrWhiteSpace($_)
        }
    )
}

function Get-CommandIndex {
    param(
        [Parameter(Mandatory = $true)][string[]]$Commands,
        [Parameter(Mandatory = $true)][string]$Name,
        [int]$StartIndex = 0
    )

    for ($index = [Math]::Max(0, $StartIndex); $index -lt $Commands.Count; $index++) {
        if ($Commands[$index] -eq $Name) {
            return $index
        }
    }

    return -1
}

if ($unityVersions.Count -lt 1) {
    Write-Host "::error file=.github/unity-versions.json::Unity CI version config must define at least one entry in all[]."
    $failed = $true
} elseif ($unityVersions[-1] -ne '6000.6.0f1') {
    Write-Host "::error file=.github/unity-versions.json::Unity 6000.6.0f1 must be the latest tracked Unity version so Unity 6000.6 regressions are caught in CI."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity version source of truth includes Unity 6000.6.0f1 as the latest version."
}

if ([string]$unityVersionsConfig.release -ne '6000.6.0f1') {
    Write-Host "::error file=.github/unity-versions.json::Unitypackage smoke coverage must target the latest supported editor, 6000.6.0f1, rather than a legacy compatibility editor."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked unitypackage smoke targets Unity 6000.6.0f1.'
}

# Every Unity version CI actually tests has to be selectable when someone files a bug against it,
# and the hand-maintained dropdowns must remain newest-first.
$orderedUnityLabels = @(
    'Unity 6.6 (6000.6)',
    'Unity 6.5 (6000.5)',
    'Unity 6.4 (6000.4)',
    'Unity 6.3 (6000.3)',
    'Unity 6.2 (6000.2)',
    'Unity 6.1 (6000.1)',
    'Unity 6 (6000.0) LTS',
    '2022.3 LTS',
    '2021.3 LTS'
)
foreach ($templateName in @('bug_report.yml', 'feature_request.yml')) {
    $templatePath = Join-Path $repoRoot ".github/ISSUE_TEMPLATE/$templateName"
    if (-not (Test-Path -LiteralPath $templatePath)) {
        Write-Host "::error file=.github/ISSUE_TEMPLATE/$templateName::Issue template is missing."
        $failed = $true
        continue
    }

    $templateText = Get-Content -LiteralPath $templatePath -Raw
    foreach ($unityVersion in $unityVersions) {
        # "6000.6.0f1" is offered to users as "Unity 6.6 (6000.6)"; match on the stream, which is
        # what the label carries, rather than on the patch the matrix pins.
        $stream = ($unityVersion -split '\.')[0..1] -join '.'
        if ($templateText -notmatch [regex]::Escape($stream)) {
            Write-Host "::error file=.github/ISSUE_TEMPLATE/$templateName::Unity $stream is in .github/unity-versions.json but is not selectable in the Unity Version dropdown, so a report against a version CI tests cannot name it."
            $failed = $true
        }
    }

    $previousLabelIndex = -1
    foreach ($label in $orderedUnityLabels) {
        $labelIndex = $templateText.IndexOf("- `"$label`"", [StringComparison]::Ordinal)
        if ($labelIndex -le $previousLabelIndex) {
            Write-Host "::error file=.github/ISSUE_TEMPLATE/$templateName::Unity Version options must be ordered newest-first; '$label' is missing or out of order."
            $failed = $true
            break
        }
        $previousLabelIndex = $labelIndex
    }
}

if ($VerboseOutput -and -not $failed) {
    Write-Info "Checked every tested Unity version is selectable and both issue templates are newest-first."
}

$integrationPackagesNode = $integrationPackagesConfig.PSObject.Properties['packages']
$reflexVersionNode = $null
if ($integrationPackagesNode -and $null -ne $integrationPackagesNode.Value) {
    $reflexVersionNode = $integrationPackagesNode.Value.PSObject.Properties['com.gustavopsantos.reflex']
}
$reflexVersionText = if ($reflexVersionNode) { [string]$reflexVersionNode.Value } else { $null }
if ([string]::IsNullOrWhiteSpace($reflexVersionText)) {
    Write-Host "::error file=.github/integration-packages.json::Integration package config must pin com.gustavopsantos.reflex so REFLEX_PRESENT integration legs are deterministic."
    $failed = $true
} else {
    $semverMatch = [regex]::Match($reflexVersionText, '^(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)$')
    if (-not $semverMatch.Success) {
        Write-Host "::error file=.github/integration-packages.json::Reflex pin '$reflexVersionText' must be a plain MAJOR.MINOR.PATCH semantic version so Unity 6000.5 compatibility can be compared."
        $failed = $true
    } else {
        $reflexVersion = [version]::new(
            [int]$semverMatch.Groups['major'].Value,
            [int]$semverMatch.Groups['minor'].Value,
            [int]$semverMatch.Groups['patch'].Value
        )
        if ($reflexVersion -lt [version]'14.3.1') {
            Write-Host "::error file=.github/integration-packages.json::Reflex integration pin must stay at 14.3.1 or newer; older pins use non-generic TreeView editor APIs that fail to compile on Unity 6000.5."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked Reflex integration pin $reflexVersionText is compatible with Unity 6000.5 TreeView API changes."
        }
    }
}

$runnerUsesUnityVersionsConfig = (
    $runnerBootstrapContent.Contains('.github/unity-versions.json') -and
    $runnerBootstrapContent.Contains('scripts/unity/runner_maintenance_matrix.py --output') -and
    $runnerBootstrapContent.Contains('UH_MAINTENANCE_VERSIONS: ${{ inputs.unity-versions }}') -and
    $runnerBootstrapContent.Contains('fromJSON(needs.matrix-config.outputs.matrix)') -and
    $runnerBootstrapContent.Contains('matrix.unity-version')
)
if (-not $runnerUsesUnityVersionsConfig) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner bootstrap must build its per-version matrix from .github/unity-versions.json so self-hosted runner provisioning cannot drift from the Unity test matrix."
    $failed = $true
} elseif ($runnerBootstrapContent -match "(?s)\`$unityVersions\s*=\s*@\(\s*'\d+\.\d+\.\d+f\d+'") {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner bootstrap must not hardcode a Unity version array; update .github/unity-versions.json instead."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner bootstrap uses .github/unity-versions.json instead of a hardcoded Unity version array."
}

$ensureEditorUsesNamedSplat = (
    (
        $windowsRunnerMaintenanceContent.Contains('$ensureEditorArgs = @{') -and
        $windowsRunnerMaintenanceContent.Contains('$ensureEditorOutput = @(& $ensureEditorScript @ensureEditorArgs 2>&1)')
    ) -or (
        $windowsRunnerMaintenanceContent.Contains('$ensureEditorArguments = @{') -and
        $windowsRunnerMaintenanceContent.Contains('$ensureEditorOutput = @(& $ensureEditorScript @ensureEditorArguments 2>&1)')
    )
)

$runnerBootstrapBackendPresent = (
    $runnerBootstrapContent.Contains('scripts\unity\maintain-windows-runner.ps1') -and
    -not $runnerBootstrapContent.Contains('has not been ported yet') -and
    $windowsRunnerBootstrapContent.Contains('function Invoke-WindowsRunnerBootstrap') -and
    $windowsRunnerBootstrapContent.Contains('VC++ 2010 SP1 x64 redistributable') -and
    $windowsRunnerBootstrapContent.Contains('VC++ 2015-2022 x64 redistributable') -and
    $windowsRunnerBootstrapContent.Contains('PowerShell 7') -and
    $windowsRunnerBootstrapContent.Contains('Assert-RunnerMicrosoftAuthenticodeSignature') -and
    $windowsRunnerBootstrapContent.Contains('$script:VcRedist2010X64Sha256') -and
    $windowsRunnerBootstrapContent.Contains('unity-runner-bootstrap-installers') -and
    $windowsRunnerBootstrapContent.Contains('function Test-RunnerPowerShell7Present') -and
    $windowsRunnerBootstrapContent.Contains('function Test-RunnerWindowsAppsPowerShellAliasPath') -and
    $windowsRunnerBootstrapContent.Contains('function Test-RunnerPowerShell7ExecutablePath') -and
    $windowsRunnerBootstrapContent.Contains('\Microsoft\WindowsApps\pwsh.exe') -and
    -not $windowsRunnerBootstrapContent.Contains("if (Test-RunnerCommandExists -Name 'pwsh')") -and
    $windowsRunnerBootstrapContent.Contains("[Alias('DetectOnly')]") -and
    $windowsRunnerBootstrapContent.Contains('$RunnerBootstrapDetectOnly') -and
    $windowsRunnerBootstrapContent.Contains('$wingetOutput = @(& winget @arguments 2>&1)') -and
    $windowsRunnerBootstrapContent.Contains('$wingetExitCode = $LASTEXITCODE') -and
    $windowsRunnerMaintenanceContent.Contains('function Invoke-WindowsRunnerMaintenance') -and
    $windowsRunnerMaintenanceContent.Contains('ensure-editor.ps1') -and
    $windowsRunnerMaintenanceContent.Contains('RequireHealthyExisting') -and
    $windowsRunnerMaintenanceContent.Contains("[Alias('DetectOnly')]") -and
    $windowsRunnerMaintenanceContent.Contains('$RunnerMaintenanceDetectOnly') -and
    $windowsRunnerMaintenanceContent.Contains('$maintenanceDetectOnly = Resolve-RunnerMaintenanceDetectOnly -DetectOnly ([bool]$DetectOnly)') -and
    $windowsRunnerMaintenanceContent.Contains('$bootstrapOutput = @(Invoke-WindowsRunnerBootstrap') -and
    $ensureEditorUsesNamedSplat -and
    $windowsRunnerMaintenanceContent.Contains('UnityVersion') -and
    $windowsRunnerMaintenanceContent.Contains('CiManagedOnly') -and
    $windowsRunnerMaintenanceContent.Contains('RequireHealthyExisting = $true') -and
    -not $windowsRunnerMaintenanceContent.Contains('$ensureEditorOutput = @(& $ensureEditorScript @arguments 2>&1)')
)
if (-not $runnerBootstrapBackendPresent) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner bootstrap must have a real scripts/unity Windows maintenance backend that audits host prerequisites, verifies Microsoft installers before execution, keeps installers out of uploaded artifacts, preserves detect-only flags across script loading, captures child success streams before returning scalar exit codes, and verifies Unity editors with ensure-editor.ps1."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner bootstrap Windows maintenance backend contract."
}

$actionsRunnerInstallTokens = $null
$actionsRunnerInstallParseErrors = $null
[void][System.Management.Automation.Language.Parser]::ParseFile(
    $windowsActionsRunnerInstallPath,
    [ref]$actionsRunnerInstallTokens,
    [ref]$actionsRunnerInstallParseErrors
)
$actionsRunnerInstallContract = (
    (-not $actionsRunnerInstallParseErrors -or $actionsRunnerInstallParseErrors.Count -eq 0) -and
    $windowsActionsRunnerInstallContent.Contains("[ValidateSet('AdminPrepare', 'UserInstall', 'AdminConfigure')]") -and
    $windowsActionsRunnerInstallContent.Contains('Assert-RunnerInstallAdministrator') -and
    $windowsActionsRunnerInstallContent.Contains("'*S-1-5-20:(OI)(CI)M'") -and
    $windowsActionsRunnerInstallContent.Contains("'*S-1-5-32-544:(OI)(CI)F'") -and
    $windowsActionsRunnerInstallContent.Contains("'*S-1-5-18:(OI)(CI)F'") -and
    $windowsActionsRunnerInstallContent.Contains('Get-FileHash -LiteralPath $archivePath -Algorithm SHA256') -and
    $windowsActionsRunnerInstallContent.Contains("'--runasservice'") -and
    $windowsActionsRunnerInstallContent.Contains("'--replace'") -and
    $windowsActionsRunnerInstallContent.Contains('$customLabels += $RunnerName') -and
    $windowsActionsRunnerInstallContent.Contains('The registration token will not be logged') -and
    $runnerRunbookContent.Contains('-Phase AdminPrepare') -and
    $runnerRunbookContent.Contains('-Phase UserInstall') -and
    $runnerRunbookContent.Contains('-Phase AdminConfigure')
)
if (-not $actionsRunnerInstallContract) {
    $parseDetails = @($actionsRunnerInstallParseErrors | ForEach-Object { "$($_.Extent.StartLineNumber): $($_.Message)" }) -join '; '
    Write-Host "::error file=scripts/unity/install-windows-actions-runner.ps1::A new runner must use the documented admin/user/admin flow, checksum-verify the official package, configure service ACLs, add the machine-name label, and register as a Windows service. Parse errors: $parseDetails"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked checksum-verified Windows Actions runner installation and admin/user handoff.'
}

$runnerBootstrapDocsCurrent = (
    $runnerRunbookContent.Contains('.github/workflows/runner-bootstrap.yml') -and
    $runnerRunbookContent.Contains('scripts/unity/bootstrap-windows-runner.ps1') -and
    $runnerRunbookContent.Contains('scripts/unity/maintain-windows-runner.ps1') -and
    $runnerRunbookContent.Contains('workflow_dispatch') -and
    $runnerRunbookContent.Contains('DAD-MACHINE') -and
    $runnerRunbookContent.Contains('ELI-MACHINE') -and
    $runnerDiagnosticsActionContent.Contains('runner-bootstrap.yml') -and
    $runnerDiagnosticsActionContent.Contains('ensure-editor.ps1') -and
    -not $runnerRunbookContent.Contains('was **not** ported') -and
    -not $runnerRunbookContent.Contains('When the backend scripts are ported') -and
    -not $runnerDiagnosticsActionContent.Contains('were NOT ported')
)
if (-not $runnerBootstrapDocsCurrent) {
    Write-Host "::error file=Tests/InternalDocs/unity-runners-after-transfer.md::.github/workflows/runner-bootstrap.yml and the self-hosted diagnostics action comments must describe the current Windows maintenance backend, not stale manual-only TODO text."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner bootstrap runbook and diagnostics comments describe the current maintenance backend."
}

$runnerBootstrapInvokesMaintenanceFunction = (
    $runnerBootstrapContent.Contains('. $script') -and
    $runnerBootstrapContent.Contains('$maintenanceArgs = @{') -and
    $runnerBootstrapContent.Contains('UnityVersions = @($env:UH_MAINTENANCE_UNITY_VERSION)') -and
    $runnerBootstrapContent.Contains('ProvisioningProfile = $env:UH_MAINTENANCE_PROFILE') -and
    $runnerBootstrapContent.Contains('UH_MAINTENANCE_PROFILE: ${{ needs.matrix-config.outputs.profile }}') -and
    $runnerBootstrapContent.Contains('default: Full') -and
    $runnerBootstrapContent.Contains('HostOnly = $true') -and
    $runnerBootstrapContent.Contains('SkipHostBootstrap = $true') -and
    $runnerBootstrapContent.Contains('$maintenanceArgs.DetectOnly = $true') -and
    $runnerBootstrapContent.Contains('$code = Invoke-WindowsRunnerMaintenance @maintenanceArgs') -and
    -not $runnerBootstrapContent.Contains('& $script @maintenanceArgs') -and
    -not $runnerBootstrapContent.Contains('$code = $LASTEXITCODE')
)
if (-not $runnerBootstrapInvokesMaintenanceFunction) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner bootstrap workflow must dot-source maintain-windows-runner.ps1 and call Invoke-WindowsRunnerMaintenance so the script's top-level exit cannot skip transcript cleanup or summary reporting."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner bootstrap calls maintenance function without losing cleanup control."
}

$unityCliMaintenanceIsZeroTouch = (
    $ensureEditorContent.Contains("'self-update'") -and
    $ensureEditorContent.Contains("'upgrade'") -and
    $ensureEditorContent.Contains('UNITY_NON_INTERACTIVE') -and
    $ensureEditorContent.Contains('UNITY_NO_PAGER') -and
    $ensureEditorContent.Contains('UNITY_NO_CONSENT_PROMPT') -and
    $ensureEditorContent.Contains('UNITY_INSTALL_RETRIES') -and
    $ensureEditorContent.Contains('UH_UNITY_CLI_UPDATE_TIMEOUT_SECONDS') -and
    $ensureEditorContent.Contains('UH_UNITY_CLI_UPDATE_RETRY_ATTEMPTS') -and
    $ensureEditorContent.Contains('Invoke-UnityCliCaptureWithTimeout') -and
    $ensureEditorContent.Contains('$script:UnityCliUpdateCompleted') -and
    $ensureEditorContent.Contains("'1.0.0-beta.8'") -and
    $ensureEditorContent.Contains('installs has no column named writer_kind') -and
    $ensureEditorContent.Contains('Test-UnityCliCompatibilityHoldActive')
)
if (-not $unityCliMaintenanceIsZeroTouch) {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Runner maintenance must put Unity CLI in non-interactive mode, update it through the bounded watchdog with retries, support the legacy upgrade alias, recover safely from the beta.9 writer_kind regression, and update only once per provisioning process."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked Unity CLI maintenance is bounded, retrying, current, and non-interactive.'
}

$runnerMaintenanceIsSplitByVersion = (
    $runnerBootstrapJobTexts.ContainsKey('bootstrap-host') -and
    $runnerBootstrapJobTexts.ContainsKey('maintain-unity') -and
    $runnerBootstrapJobTexts['maintain-unity'].Contains('matrix.unity-version') -and
    $runnerBootstrapJobTexts['maintain-unity'].Contains('max-parallel: 1') -and
    $runnerBootstrapJobTexts['maintain-unity'].Contains('fail-fast: false') -and
    $runnerBootstrapJobTexts['maintain-unity'].Contains('timeout-minutes: 360') -and
    $runnerBootstrapContent.Contains('HostOnly = $true') -and
    $runnerBootstrapContent.Contains('SkipHostBootstrap = $true') -and
    $windowsRunnerMaintenanceContent.Contains('[switch]$HostOnly') -and
    $windowsRunnerMaintenanceContent.Contains('[switch]$SkipHostBootstrap')
)
if (-not $runnerMaintenanceIsSplitByVersion) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner maintenance must bootstrap the host once and give each Unity version its own serialized six-hour job so one slow editor cannot exhaust a shared workflow timeout."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked runner maintenance isolates every Unity version behind its own timeout.'
}

$runnerMaintenanceForceParameters = @(
    @($runnerMaintenanceScriptParameters + $runnerMaintenanceFunctionParameters) |
        Where-Object {
            $parameterName = $_.Name.VariablePath.UserPath
            $hasForceSurface = $parameterName -match '(?i)Force'

            if (-not $hasForceSurface) {
                foreach ($attribute in @($_.Attributes)) {
                    $attributeTypeName = [string]$attribute.TypeName.FullName
                    if ($attributeTypeName -notmatch '(?i)(^|\.)(Alias|AliasAttribute)$') {
                        continue
                    }

                    foreach ($argument in @($attribute.PositionalArguments)) {
                        if ($argument -is [System.Management.Automation.Language.StringConstantExpressionAst] -and
                            [string]::Equals($argument.Value, 'Force', [System.StringComparison]::OrdinalIgnoreCase)) {
                            $hasForceSurface = $true
                            break
                        }
                    }
                }
            }

            $hasForceSurface
        }
)
$runnerBootstrapPassesForceToMaintenance = Test-RunnerBootstrapPassesMaintenanceForce -Content $runnerBootstrapContent
$runnerMaintenanceHasNoDeadForceSurface = (
    $runnerMaintenanceForceParameters.Count -eq 0 -and
    -not $runnerBootstrapPassesForceToMaintenance
)
if (-not $runnerMaintenanceHasNoDeadForceSurface) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Runner maintenance must not expose or pass a Force switch unless it changes provisioning behavior. Remove the dead Force surface to avoid misleading operators."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner maintenance exposes no dead Force switch."
}

$runCiTestsClearsStaleCompilationCache = (
    $runCiTestsContent.Contains('function Clear-StaleUnityCompilationCache') -and
    $runCiTestsContent.Contains('function Get-UnityCompilationSourceInventory') -and
    $runCiTestsContent.Contains('function Write-UnityCompilationSourceInventoryMarker') -and
    $runCiTestsContent.Contains("foreach (`$relativeRoot in @('Runtime', 'Editor', 'Styles', 'Tests'))") -and
    $runCiTestsContent.Contains('function Test-UnityCompilationCacheRepoRootMatch') -and
    $runCiTestsContent.Contains('[System.StringComparison]::OrdinalIgnoreCase') -and
    $runCiTestsContent.Contains('.unity-helpers-repo-root.txt') -and
    $runCiTestsContent.Contains('.unity-helpers-source-inventory.txt') -and
    $runCiTestsContent.Contains('unity-compilation-inventory-v3') -and
    -not $runCiTestsContent.Contains('Adopted compilation cache outputs') -and
    $runCiTestsContent.Contains('Runtime/Analyzers/WallstopStudios.UnityHelpers.Analyzers.dll') -and
    $runCiTestsContent.Contains('Runtime/Analyzers/WallstopStudios.UnityHelpers.Proto.Generator.dll') -and
    $runCiTestsContent.Contains('Get-FileHash -LiteralPath $fullPath -Algorithm SHA256') -and
    $runCiTestsContent.Contains('Clear-StaleUnityCompilationCache -Project $ProjectPath -RepoRoot $RepoRoot') -and
    $runCiTestsContent.Contains('Write-UnityCompilationSourceInventoryMarker -Project $ProjectPath -RepoRoot $RepoRoot') -and
    $runCiTestsContent.Contains('Clear-StaleUnityCompilationCache -Project $ProjectPath -RepoRoot $RepoRoot -UnityVersion $UnityVersion -Force:$ForceFreshCompilationCache -GenerateOnly:$GenerateOnly') -and
    ([regex]::Matches($runCiTestsContent, '(?m)^\s+Assert-UnityCompiledSources -UnityVersion \$UnityVersion -Mode \$TestMode ')).Count -eq 2 -and
    $runCiTestsContent.Contains("'Bee'") -and
    $runCiTestsContent.Contains("'ScriptAssemblies'") -and
    $runCiTestsContent.Contains("'PlayerScriptAssemblies'") -and
    $runCiTestsContent.Contains("'Il2cppBuildCache'") -and
    $runCiTestsContent.Contains('Set-Content -LiteralPath $markerPath -Value $currentRepoRoot')
)
if (-not $runCiTestsClearsStaleCompilationCache) {
    Write-Host "::error file=scripts/unity/run-ci-tests.ps1::Unity CI must clear restored compilation caches when the cached Library was produced under a different repo root, otherwise Bee can reuse stale absolute precompiled-reference paths from another runner drive."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity CI clears stale compilation caches when the restored Library repo-root marker differs."
}

try {
    foreach ($runCiTestsFunctionName in @(
            'Get-UnityCompilationCacheRepoRootComparison',
            'Get-UnityCompilationSourceInventory',
            'Write-UnityCompilationSourceInventoryMarker',
            'Test-UnityCompilationCacheRepoRootMatch',
            'Clear-StaleUnityCompilationCache',
            'Test-UnityScriptGraphReuse',
            'Test-UnityCompilationSourceListChange',
            'Assert-UnityCompiledSources'
        )) {
        Import-RunCiTestsFunction -ScriptPath $runCiTestsPath -FunctionName $runCiTestsFunctionName
    }
} catch {
    Write-Host "::error file=scripts/unity/run-ci-tests.ps1::Could not import Clear-StaleUnityCompilationCache for behavioral tests: $($_.Exception.Message)"
    $failed = $true
}

$compilationCacheDirectories = @(
    'Bee',
    'ScriptAssemblies',
    'PlayerScriptAssemblies',
    'Il2cppBuildCache'
)

function New-UnityCompilationCacheFixture {
    param(
        [string]$MarkerValue,
        [string]$SourceMarkerValue
    )

    $root = Join-Path ([System.IO.Path]::GetTempPath()) "unity-cache-contract-$PID-$(Get-Random)"
    $project = Join-Path $root 'project'
    $library = Join-Path $project 'Library'
    New-Item -ItemType Directory -Force -Path $library | Out-Null

    $sentinels = @{}
    foreach ($directory in $script:compilationCacheDirectories) {
        $path = Join-Path $library $directory
        New-Item -ItemType Directory -Force -Path $path | Out-Null
        $sentinel = Join-Path $path 'sentinel.txt'
        Set-Content -LiteralPath $sentinel -Value $directory -Encoding utf8
        $sentinels[$directory] = $sentinel
    }

    $packageCache = Join-Path $library 'PackageCache'
    New-Item -ItemType Directory -Force -Path $packageCache | Out-Null
    $packageCacheSentinel = Join-Path $packageCache 'sentinel.txt'
    Set-Content -LiteralPath $packageCacheSentinel -Value 'package-cache' -Encoding utf8

    $markerPath = Join-Path $library '.unity-helpers-repo-root.txt'
    if ($PSBoundParameters.ContainsKey('MarkerValue')) {
        Set-Content -LiteralPath $markerPath -Value $MarkerValue -Encoding utf8
    }

    $sourceMarkerPath = Join-Path $library '.unity-helpers-source-inventory.txt'
    if ($PSBoundParameters.ContainsKey('SourceMarkerValue')) {
        Set-Content -LiteralPath $sourceMarkerPath -Value $SourceMarkerValue -Encoding utf8
    }

    [pscustomobject]@{
        Root = $root
        Project = $project
        Library = $library
        MarkerPath = $markerPath
        SourceMarkerPath = $sourceMarkerPath
        Sentinels = $sentinels
        PackageCacheSentinel = $packageCacheSentinel
    }
}

function Get-NormalizedContractRoot {
    param([Parameter(Mandatory = $true)][string]$Path)

    [System.IO.Path]::GetFullPath($Path).TrimEnd(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.IO.Path]::AltDirectorySeparatorChar
    )
}

function Test-CompilationCacheDirsAbsent {
    param([Parameter(Mandatory = $true)]$Fixture)

    foreach ($directory in $script:compilationCacheDirectories) {
        $path = Join-Path $Fixture.Library $directory
        if (Test-Path -LiteralPath $path) {
            return $false
        }
    }

    return $true
}

function Test-CompilationCacheSentinelsPresent {
    param([Parameter(Mandatory = $true)]$Fixture)

    foreach ($directory in $script:compilationCacheDirectories) {
        if (-not (Test-Path -LiteralPath $Fixture.Sentinels[$directory] -PathType Leaf)) {
            return $false
        }
    }

    return $true
}

function Test-UnityCompilationCacheBehavior {
    $fixtures = @()
    $matchingMarkerRoot = ''
    try {
        if (-not (Test-UnityCompilationCacheRepoRootMatch `
                    -PreviousRepoRoot 'C:\Actions\_work\UnityHelpers' `
                    -CurrentRepoRoot 'c:\actions\_WORK\unityhelpers' `
                    -Comparison ([System.StringComparison]::OrdinalIgnoreCase))) {
            return 'Windows-style casing-only repo-root marker drift must not invalidate compilation caches'
        }
        if (Test-UnityCompilationCacheRepoRootMatch `
                -PreviousRepoRoot 'C:\Actions\_work\UnityHelpers' `
                -CurrentRepoRoot 'D:\Actions\_work\UnityHelpers' `
                -Comparison ([System.StringComparison]::OrdinalIgnoreCase)) {
            return 'different repo roots must still invalidate compilation caches under the Windows comparison'
        }

        $missingMarkerFixture = New-UnityCompilationCacheFixture
        $fixtures += $missingMarkerFixture
        $missingMarkerRepoRoot = Join-Path $missingMarkerFixture.Root 'repo'
        New-Item -ItemType Directory -Force -Path $missingMarkerRepoRoot | Out-Null
        Clear-StaleUnityCompilationCache -Project $missingMarkerFixture.Project -RepoRoot $missingMarkerRepoRoot
        $missingMarkerValue = if (Test-Path -LiteralPath $missingMarkerFixture.MarkerPath -PathType Leaf) {
            (Get-Content -LiteralPath $missingMarkerFixture.MarkerPath -Raw).Trim()
        } else {
            ''
        }
        $missingMarkerExpectedRoot = Get-NormalizedContractRoot -Path $missingMarkerRepoRoot
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $missingMarkerFixture) -or
            -not (Test-Path -LiteralPath $missingMarkerFixture.PackageCacheSentinel -PathType Leaf) -or
            $missingMarkerValue -cne $missingMarkerExpectedRoot) {
            return 'missing marker must clear compilation outputs, preserve PackageCache, and write the normalized repo-root marker'
        }

        $changedMarkerFixture = New-UnityCompilationCacheFixture -MarkerValue 'E:/actions-runner/_work/unity-helpers/unity-helpers'
        $fixtures += $changedMarkerFixture
        $changedMarkerRepoRoot = Join-Path $changedMarkerFixture.Root 'repo'
        New-Item -ItemType Directory -Force -Path $changedMarkerRepoRoot | Out-Null
        Clear-StaleUnityCompilationCache -Project $changedMarkerFixture.Project -RepoRoot $changedMarkerRepoRoot
        $changedMarkerValue = (Get-Content -LiteralPath $changedMarkerFixture.MarkerPath -Raw).Trim()
        $changedMarkerExpectedRoot = Get-NormalizedContractRoot -Path $changedMarkerRepoRoot
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $changedMarkerFixture) -or
            -not (Test-Path -LiteralPath $changedMarkerFixture.PackageCacheSentinel -PathType Leaf) -or
            $changedMarkerValue -cne $changedMarkerExpectedRoot) {
            return 'changed marker must clear compilation outputs, preserve PackageCache, and rewrite the normalized repo-root marker'
        }

        $matchingMarkerRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-cache-contract-root-$PID-$(Get-Random)"
        New-Item -ItemType Directory -Force -Path $matchingMarkerRoot | Out-Null
        $matchingRuntimeRoot = Join-Path $matchingMarkerRoot 'Runtime'
        New-Item -ItemType Directory -Force -Path $matchingRuntimeRoot | Out-Null
        Set-Content -LiteralPath (Join-Path $matchingRuntimeRoot 'Existing.cs') -Value 'class Existing {}' -Encoding utf8
        $compilerRoot = Join-Path $matchingRuntimeRoot 'Analyzers'
        New-Item -ItemType Directory -Force -Path $compilerRoot | Out-Null
        foreach ($compilerName in @('WallstopStudios.UnityHelpers.Analyzers.dll', 'WallstopStudios.UnityHelpers.Proto.Generator.dll', 'WallstopStudios.UnityHelpers.OdinMigration.Generator.dll', 'WallstopStudios.UnityHelpers.Enum.Generator.dll')) {
            foreach ($suffix in @('', '.meta')) {
                $compilerPath = Join-Path $compilerRoot "$compilerName$suffix"
                Set-Content -LiteralPath $compilerPath -Value 'original compiler input' -Encoding utf8
                $originalCompilerInventory = Get-UnityCompilationSourceInventory -RepoRoot $matchingMarkerRoot
                $compilerFixture = New-UnityCompilationCacheFixture `
                    -MarkerValue (Get-NormalizedContractRoot -Path $matchingMarkerRoot) `
                    -SourceMarkerValue $originalCompilerInventory
                $fixtures += $compilerFixture
                Set-Content -LiteralPath $compilerPath -Value 'changed compiler input' -Encoding utf8
                Clear-StaleUnityCompilationCache -Project $compilerFixture.Project -RepoRoot $matchingMarkerRoot
                if (-not (Test-CompilationCacheDirsAbsent -Fixture $compilerFixture) -or
                    -not (Test-Path -LiteralPath $compilerFixture.PackageCacheSentinel -PathType Leaf)) {
                    return "changing $compilerName$suffix must invalidate compilation caches and preserve PackageCache"
                }
            }
        }
        $matchingMarkerValue = Get-NormalizedContractRoot -Path $matchingMarkerRoot
        $matchingSourceInventory = Get-UnityCompilationSourceInventory -RepoRoot $matchingMarkerRoot
        $matchingMarkerFixture = New-UnityCompilationCacheFixture `
            -MarkerValue $matchingMarkerValue `
            -SourceMarkerValue $matchingSourceInventory
        $fixtures += $matchingMarkerFixture
        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot
        $matchingMarkerAfter = (Get-Content -LiteralPath $matchingMarkerFixture.MarkerPath -Raw).Trim()
        if (-not (Test-CompilationCacheSentinelsPresent -Fixture $matchingMarkerFixture) -or
            -not (Test-Path -LiteralPath $matchingMarkerFixture.PackageCacheSentinel -PathType Leaf) -or
            $matchingMarkerAfter -cne $matchingMarkerValue) {
            return 'matching marker must preserve compilation-cache sentinels, PackageCache, and marker contents'
        }

        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot -Force:$false
        if (-not (Test-CompilationCacheSentinelsPresent -Fixture $matchingMarkerFixture)) {
            return 'an explicitly false fresh-compilation switch must preserve matching warm caches'
        }

        $forcedFixture = New-UnityCompilationCacheFixture `
            -MarkerValue $matchingMarkerValue `
            -SourceMarkerValue $matchingSourceInventory
        $fixtures += $forcedFixture
        $importSentinel = Join-Path $forcedFixture.Library 'ArtifactDB'
        Set-Content -LiteralPath $importSentinel -Value 'import-database' -Encoding utf8
        $siblingSentinel = Join-Path $forcedFixture.Root 'sibling.txt'
        Set-Content -LiteralPath $siblingSentinel -Value 'unrelated' -Encoding utf8
        $forceLog = Clear-StaleUnityCompilationCache -Project $forcedFixture.Project -RepoRoot $matchingMarkerRoot -Force 6>&1 | Out-String
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $forcedFixture) -or
            -not (Test-Path -LiteralPath $forcedFixture.PackageCacheSentinel -PathType Leaf) -or
            (Get-Content -LiteralPath $importSentinel -Raw).Trim() -cne 'import-database' -or
            (Get-Content -LiteralPath $siblingSentinel -Raw).Trim() -cne 'unrelated' -or
            (Get-Content -LiteralPath $forcedFixture.MarkerPath -Raw).Trim() -cne $matchingMarkerValue -or
            (Get-Content -LiteralPath $forcedFixture.SourceMarkerPath -Raw).Trim() -cne $matchingSourceInventory -or
            $forceLog -notmatch 'fresh compilation explicitly requested') {
            return 'explicit fresh compilation must clear all four matching-cache outputs, explain the request, and preserve import/package/sibling files and successful markers'
        }
        Clear-StaleUnityCompilationCache -Project $forcedFixture.Project -RepoRoot $matchingMarkerRoot -Force
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $forcedFixture)) {
            return 'fresh compilation must also tolerate already absent compilation outputs'
        }

        # Content-only changes are normal on every commit and Unity tracks them itself. Preserve
        # the warm compilation cache when the source path set is unchanged.
        Set-Content -LiteralPath (Join-Path $matchingRuntimeRoot 'Existing.cs') -Value 'class Existing { int Value; }' -Encoding utf8
        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot
        if (-not (Test-CompilationCacheSentinelsPresent -Fixture $matchingMarkerFixture)) {
            return 'content-only source changes must preserve compilation caches to retain normal warm-build performance'
        }

        # A newly added source path is different: Unity 2022 can begin Bee compilation before a
        # warm persistent project's AssetDatabase includes the new package file, leaving sibling
        # sources to compile against a missing type. Invalidate only compilation outputs so the
        # source graph is rebuilt while PackageCache remains warm.
        Set-Content -LiteralPath (Join-Path $matchingRuntimeRoot 'Added.cs') -Value 'class Added {}' -Encoding utf8
        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $matchingMarkerFixture) -or
            -not (Test-Path -LiteralPath $matchingMarkerFixture.PackageCacheSentinel -PathType Leaf)) {
            return 'an added package source path must invalidate compilation outputs while preserving PackageCache'
        }

        $inventoryAfterAddedPath = Get-UnityCompilationSourceInventory -RepoRoot $matchingMarkerRoot
        $storedInventoryAfterClear = (Get-Content -LiteralPath $matchingMarkerFixture.SourceMarkerPath -Raw).Trim()
        if ($storedInventoryAfterClear -cne $inventoryAfterAddedPath) {
            return 'source-inventory invalidation must record the attempted inventory so an interrupted retry can resume its partial compilation cache'
        }

        # Model a failed Unity attempt recreating compilation outputs under the same source
        # inventory. The retry must preserve the partial outputs instead of clearing them again
        # and livelocking on cold IL2CPP rebuilds.
        foreach ($directory in $script:compilationCacheDirectories) {
            $retryCachePath = Join-Path $matchingMarkerFixture.Library $directory
            New-Item -ItemType Directory -Force -Path $retryCachePath | Out-Null
            Set-Content -LiteralPath (Join-Path $retryCachePath 'failed-attempt.txt') -Value 'partial' -Encoding utf8
        }
        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot
        foreach ($directory in $script:compilationCacheDirectories) {
            $retryCachePath = Join-Path $matchingMarkerFixture.Library $directory
            if (-not (Test-Path -LiteralPath (Join-Path $retryCachePath 'failed-attempt.txt') -PathType Leaf)) {
                return 'a failed Unity attempt with unchanged source inventory must preserve partial compilation outputs for retry'
            }
        }

        # A different source path set after a failed attempt still invalidates the cache.
        Set-Content -LiteralPath (Join-Path $matchingRuntimeRoot 'Added2.cs') -Value 'class Added2 {}' -Encoding utf8
        Clear-StaleUnityCompilationCache -Project $matchingMarkerFixture.Project -RepoRoot $matchingMarkerRoot
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $matchingMarkerFixture) -or
            -not (Test-Path -LiteralPath $matchingMarkerFixture.PackageCacheSentinel -PathType Leaf)) {
            return 'a changed inventory after a failed attempt must invalidate compilation outputs while preserving PackageCache'
        }

        # A legacy v2 marker from an interrupted run may have mismatching inventory and
        # newer cache outputs. Timestamps do not identify which checkout produced them, so
        # the first v3 upgrade must still clear, write the attempted v3 inventory, and then
        # preserve outputs created by that same attempted inventory on retry.
        $legacyFixture = New-UnityCompilationCacheFixture `
            -MarkerValue (Get-NormalizedContractRoot -Path $matchingMarkerRoot) `
            -SourceMarkerValue 'unity-compilation-inventory-v2'
        $fixtures += $legacyFixture
        (Get-Item -LiteralPath $legacyFixture.SourceMarkerPath -Force).LastWriteTimeUtc = (Get-Date).ToUniversalTime().AddMinutes(-10)
        foreach ($directory in $script:compilationCacheDirectories) {
            (Get-Item -LiteralPath (Join-Path $legacyFixture.Library $directory) -Force).LastWriteTimeUtc = (Get-Date).ToUniversalTime()
        }
        Clear-StaleUnityCompilationCache -Project $legacyFixture.Project -RepoRoot $matchingMarkerRoot
        $legacyInventory = Get-UnityCompilationSourceInventory -RepoRoot $matchingMarkerRoot
        $storedLegacyInventory = (Get-Content -LiteralPath $legacyFixture.SourceMarkerPath -Raw).Trim()
        if (-not (Test-CompilationCacheDirsAbsent -Fixture $legacyFixture) -or
            -not (Test-Path -LiteralPath $legacyFixture.PackageCacheSentinel -PathType Leaf) -or
            $storedLegacyInventory -cne $legacyInventory) {
            return 'a mismatching legacy v2 marker must clear newer cache outputs and record the attempted v3 inventory even when timestamps are newer'
        }
        New-Item -ItemType Directory -Force -Path (Join-Path $legacyFixture.Library 'Bee') | Out-Null
        Set-Content -LiteralPath (Join-Path $legacyFixture.Library 'Bee/partial.txt') -Value 'partial' -Encoding utf8
        Clear-StaleUnityCompilationCache -Project $legacyFixture.Project -RepoRoot $matchingMarkerRoot
        if (-not (Test-Path -LiteralPath (Join-Path $legacyFixture.Library 'Bee/partial.txt') -PathType Leaf)) {
            return 'a retry with the same attempted v3 inventory must preserve partial cache outputs after the legacy upgrade'
        }

        Write-UnityCompilationSourceInventoryMarker `
            -Project $matchingMarkerFixture.Project `
            -RepoRoot $matchingMarkerRoot
        $updatedInventory = Get-UnityCompilationSourceInventory -RepoRoot $matchingMarkerRoot
        $storedInventoryAfterSuccess = (Get-Content -LiteralPath $matchingMarkerFixture.SourceMarkerPath -Raw).Trim()
        if ($storedInventoryAfterSuccess -cne $updatedInventory) {
            return 'a successful Unity run must persist the new normalized source inventory'
        }

        return ''
    } finally {
        foreach ($fixture in $fixtures) {
            if ($fixture.Root -and (Test-Path -LiteralPath $fixture.Root)) {
                Remove-Item -LiteralPath $fixture.Root -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
        if ($matchingMarkerRoot -and (Test-Path -LiteralPath $matchingMarkerRoot)) {
            Remove-Item -LiteralPath $matchingMarkerRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

# One package and one warm project per case. Only a changed list of C# files may keep Library/Bee.
function Test-UnityCompilationSourceListCase {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][scriptblock]$Change,
        [string]$UnityVersion = '6000.6.0f1',
        [switch]$KeepsBee,
        [switch]$Force
    )

    $fixture = New-UnityCompilationCacheFixture
    try {
        $package = Join-Path $fixture.Root 'package'
        foreach ($folder in @('Runtime/Analyzers', 'Editor', 'Styles', 'Tests')) {
            New-Item -ItemType Directory -Force -Path (Join-Path $package $folder) | Out-Null
        }
        foreach ($file in @('Runtime/Kept.cs', 'Runtime/Old.cs', 'Runtime/Package.asmdef', 'Runtime/Old.asmref',
                'Runtime/Old.rsp', 'Runtime/Analyzers/WallstopStudios.UnityHelpers.Enum.Generator.dll')) {
            Set-Content -LiteralPath (Join-Path $package $file) -Value 'original' -Encoding utf8
        }
        Set-Content -LiteralPath $fixture.MarkerPath -Value (Get-NormalizedContractRoot -Path $package) -Encoding utf8
        Write-UnityCompilationSourceInventoryMarker -Project $fixture.Project -RepoRoot $package 6>&1 | Out-Null
        & $Change $package $fixture

        # The mode controller first starts the script once per mode to generate the project,
        # and later again to run the mode. Both starts see the same sources.
        foreach ($generateOnly in @($true, $false)) {
            Clear-StaleUnityCompilationCache -Project $fixture.Project -RepoRoot $package `
                -UnityVersion $UnityVersion -Force:$Force -GenerateOnly:$generateOnly 6>&1 | Out-Null
        }
        foreach ($directory in $script:compilationCacheDirectories) {
            $kept = Test-Path -LiteralPath $fixture.Sentinels[$directory] -PathType Leaf
            if ($kept -ne ($KeepsBee -and $directory -ceq 'Bee')) {
                return "${Name}: Library/$directory was $(if ($kept) { 'kept' } else { 'deleted' })"
            }
        }
        if (-not (Test-Path -LiteralPath $fixture.PackageCacheSentinel -PathType Leaf)) {
            return "${Name}: PackageCache must stay"
        }
        # A kept file list is not proven until the compiled lists were compared. Without the
        # marker, a run that stops before that comparison is followed by a clean one.
        if ((Test-Path -LiteralPath $fixture.SourceMarkerPath) -eq [bool]$KeepsBee) {
            return "${Name}: the source marker must exist only after a full clear"
        }
        if ($KeepsBee) {
            Clear-StaleUnityCompilationCache -Project $fixture.Project -RepoRoot $package `
                -UnityVersion $UnityVersion 6>&1 | Out-Null
            if (Test-Path -LiteralPath $fixture.Sentinels['Bee']) {
                return "${Name}: a run after an unverified one must start clean"
            }
        }
        return ''
    } finally {
        Remove-Item -LiteralPath $fixture.Root -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Test-UnityCompilationSourceListBehavior {
    $newFile = { param($package) Set-Content -LiteralPath (Join-Path $package 'Runtime/New.cs') -Value 'new' }
    $setMarker = {
        param($fixture, [scriptblock]$Edit)
        $text = (Get-Content -LiteralPath $fixture.SourceMarkerPath -Raw).Trim()
        Set-Content -LiteralPath $fixture.SourceMarkerPath -Value (& $Edit $text) -Encoding utf8
    }
    $cases = @(
        @{ Name = 'added file'; KeepsBee = $true; Change = $newFile }
        @{ Name = 'removed file'; KeepsBee = $true; Change = {
                param($package) Remove-Item -LiteralPath (Join-Path $package 'Runtime/Old.cs')
            } }
        @{ Name = 'renamed file'; KeepsBee = $true; Change = {
                param($package) Rename-Item -LiteralPath (Join-Path $package 'Runtime/Old.cs') -NewName 'Renamed.cs'
            } }
        @{ Name = 'added file in Unity 2021.3'; UnityVersion = '2021.3.45f1'; Change = $newFile }
        @{ Name = 'added file in Unity 2022.3'; UnityVersion = '2022.3.45f1'; Change = $newFile }
        @{ Name = 'added file in Unity 6000.5'; UnityVersion = '6000.5.2f1'; Change = $newFile }
        @{ Name = 'added file without a Unity version'; UnityVersion = ''; Change = $newFile }
        @{ Name = 'added file with -Force'; Force = $true; Change = $newFile }
        @{ Name = 'added file with a changed repo root'; Change = {
                param($package, $fixture) & $newFile $package
                Set-Content -LiteralPath $fixture.MarkerPath -Value 'E:/another/checkout' -Encoding utf8
            } }
        @{ Name = 'added file with a changed generator DLL'; Change = {
                param($package) & $newFile $package
                Set-Content -LiteralPath (Join-Path $package 'Runtime/Analyzers/WallstopStudios.UnityHelpers.Enum.Generator.dll') -Value 'changed'
            } }
        @{ Name = 'added file with a missing marker'; Change = {
                param($package, $fixture) & $newFile $package
                Remove-Item -LiteralPath $fixture.SourceMarkerPath -Force
            } }
        @{ Name = 'added file with an empty marker'; Change = {
                param($package, $fixture) & $newFile $package
                & $setMarker $fixture { '' }
            } }
        @{ Name = 'added file with an older marker format'; Change = {
                param($package, $fixture) & $newFile $package
                & $setMarker $fixture { param($text) $text.Replace('-v3', '-v2') }
            } }
        @{ Name = 'added file with a marker cut inside a line'; Change = {
                param($package, $fixture) & $newFile $package
                & $setMarker $fixture { param($text) $text.Substring(0, $text.IndexOf('Kept.cs') + 3) }
            } }
        @{ Name = 'added file with a marker line that is not a path'; Change = {
                param($package, $fixture) & $newFile $package
                & $setMarker $fixture { param($text) "$text`ngarbage.cs" }
            } }
    )
    foreach ($extension in @('asmdef', 'asmref', 'rsp')) {
        $cases += @{ Name = "added .$extension"; Change = {
                param($package) Set-Content -LiteralPath (Join-Path $package "Runtime/New.$extension") -Value 'new'
            }.GetNewClosure() }
    }
    foreach ($file in @('Package.asmdef', 'Old.asmref', 'Old.rsp')) {
        $cases += @{ Name = "removed $file"; Change = {
                param($package) Remove-Item -LiteralPath (Join-Path $package "Runtime/$file")
            }.GetNewClosure() }
    }
    $failures = @(foreach ($case in $cases) { Test-UnityCompilationSourceListCase @case })
    return (@($failures | Where-Object { $_ }) -join '; ')
}

function Test-UnityCompiledSourcesGate {
    $fixture = New-UnityCompilationCacheFixture
    try {
        $package = Join-Path $fixture.Root 'package'
        foreach ($folder in @('Runtime', 'Editor', 'Styles', 'Tests')) {
            New-Item -ItemType Directory -Force -Path (Join-Path $package $folder) | Out-Null
        }
        Set-Content -LiteralPath (Join-Path $package 'Tests/Package.Tests.asmdef') -Value '{"name":"Package.Tests"}'
        Set-Content -LiteralPath (Join-Path $package 'Tests/A.cs') -Value ''
        New-Item -ItemType Directory -Force -Path (Join-Path $fixture.Project 'Packages') | Out-Null
        Set-Content -LiteralPath (Join-Path $fixture.Project 'Packages/manifest.json') -Value '{"dependencies":{}}'
        $lists = Join-Path $fixture.Library 'Bee/artifacts/1900b0aE.dag'
        New-Item -ItemType Directory -Force -Path $lists | Out-Null
        Set-Content -LiteralPath (Join-Path $lists 'Package.Tests.rsp') -Value "`"$(Join-Path $package 'Tests/A.cs')`""
        $log = Join-Path $fixture.Root 'unity.log'
        Set-Content -LiteralPath $log -Value 'bee_backend --dagfile="Library/Bee/1900b0aE.dag" ScriptAssemblies'
        $gate = @{
            UnityVersion = '6000.6.0f1'
            Mode = 'editmode'
            Project = $fixture.Project
            RepoRoot = $package
            LogPath = $log
            AssemblyNames = 'Package.Tests'
            Defines = @('SINGLE_THREADED')
            Verifier = Join-Path $repoRoot 'scripts/unity/compiled_sources.py'
        }

        $output = Assert-UnityCompiledSources @gate 6>&1 | Out-String
        if ($output -notmatch '1900b0aE 1 assemblies and 1 files') {
            return "equal file lists must pass and name what was compared, but the output was: $output"
        }
        $stored = (Get-Content -LiteralPath $fixture.SourceMarkerPath -Raw).Trim()
        if ($stored -cne (Get-UnityCompilationSourceInventory -RepoRoot $package)) {
            return 'proven file lists must write the source marker'
        }

        Set-Content -LiteralPath (Join-Path $package 'Tests/Added.cs') -Value ''
        try {
            Assert-UnityCompiledSources @gate 6>&1 | Out-Null
            return 'an old file list must fail the run'
        } catch {
            if ($_.Exception.Message -notmatch 'Tests/Added\.cs') {
                return "an old file list must name the missing file, but the message was: $($_.Exception.Message)"
            }
        }
        if (Test-Path -LiteralPath $fixture.SourceMarkerPath) {
            return 'an old file list must remove the source marker so that the next run starts clean'
        }

        # Other versions always start clean after a list change, so they keep their marker unread.
        Set-Content -LiteralPath $fixture.SourceMarkerPath -Value 'marker of the clear path' -Encoding utf8
        $gate.UnityVersion = '2022.3.45f1'
        try {
            Assert-UnityCompiledSources @gate 6>&1 | Out-Null
        } catch {
            return "Unity 2022.3 must not compare file lists: $($_.Exception.Message)"
        }
        if ((Get-Content -LiteralPath $fixture.SourceMarkerPath -Raw).Trim() -cne 'marker of the clear path') {
            return 'Unity 2022.3 must keep the marker that the clear path wrote'
        }
        return ''
    } finally {
        Remove-Item -LiteralPath $fixture.Root -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# The marker at the end of a good run belongs to every version, so no condition may guard it.
function Test-UnityFinalSourceMarker {
    $syntax = [System.Management.Automation.Language.Parser]::ParseFile($script:runCiTestsPath, [ref]$null, [ref]$null)
    $final = @($syntax.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TryStatementAst] -and
                $node.Body.Statements.Count -gt 0 -and
                $node.Body.Statements[-1].Extent.Text -ceq 'Write-UnityCompilationSourceInventoryMarker -Project $ProjectPath -RepoRoot $RepoRoot'
            }, $true))
    if ($final.Count -ne 1) {
        return 'every Unity version must write the source marker as the last step of a good run'
    }
    return ''
}

$compilationCacheBehaviorFailure = @(
    Test-UnityCompilationCacheBehavior
    Test-UnityCompilationSourceListBehavior
    Test-UnityCompiledSourcesGate
    Test-UnityFinalSourceMarker
) | Where-Object { $_ }
$compilationCacheBehaviorFailure = @($compilationCacheBehaviorFailure) -join '; '
if ($compilationCacheBehaviorFailure) {
    Write-Host "::error file=scripts/unity/run-ci-tests.ps1::Clear-StaleUnityCompilationCache behavior regression: $compilationCacheBehaviorFailure."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked stale Unity compilation cache cleanup behavior with no-Unity temp fixtures."
}

$freshCompilationSteps = @([regex]::Split($workflowContent, '(?m)^      - name: ') | Where-Object { $_.Contains('-ForceFreshCompilationCache:') })
$freshCompilationWorkflowValid = (
    $workflowContent -match '(?ms)^      fresh-conversion:\r?\n        description: [^\r\n]+\r?\n        required: false\r?\n        default: false\r?\n        type: boolean' -and
    $freshCompilationSteps.Count -eq 3 -and
    [regex]::Matches($workflowContent, 'UH_FORCE_FRESH_COMPILATION_CACHE:').Count -eq 3
)
foreach ($step in $freshCompilationSteps) {
    $freshCompilationWorkflowValid = $freshCompilationWorkflowValid -and
        $step.Contains("-TestMode 'standalone'") -and
        $step.Contains("github.event_name == 'workflow_dispatch' && inputs.fresh-conversion && 'true' || 'false'") -and
        $step.Contains('-ForceFreshCompilationCache:($env:UH_FORCE_FRESH_COMPILATION_CACHE -eq ''true'')') -and
        -not $step.Contains("-TestMode 'editmode'") -and
        -not $step.Contains("-TestMode 'playmode'")
}
if (-not $freshCompilationWorkflowValid) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::Fresh compilation must default false and flow only from the typed manual-dispatch input into all three Standalone steps.'
    $failed = $true
}

foreach ($invalidFreshRequest in @(
        @{ Mode = 'editmode'; Backend = 'IL2CPP' },
        @{ Mode = 'playmode'; Backend = 'IL2CPP' },
        @{ Mode = 'export'; Backend = 'IL2CPP' },
        @{ Mode = 'standalone'; Backend = 'Mono2x' }
    )) {
    $requestRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-fresh-invalid-$PID-$(Get-Random)"
    try {
        $requestOutput = & pwsh -NoProfile -File $runCiTestsPath `
            -UnityVersion '6000.6.0f1' `
            -TestMode $invalidFreshRequest.Mode `
            -StandaloneScriptingBackend $invalidFreshRequest.Backend `
            -ArtifactsPath (Join-Path $requestRoot 'artifacts') `
            -ProjectPath (Join-Path $requestRoot 'project') `
            -ForceFreshCompilationCache 2>&1 | Out-String
        $requestExit = $LASTEXITCODE
        if ($requestExit -eq 0 -or $requestOutput -notmatch 'ForceFreshCompilationCache requires Standalone IL2CPP mode' -or
            (Test-Path -LiteralPath $requestRoot)) {
            Write-Host "::error file=scripts/unity/run-ci-tests.ps1::Fresh compilation must reject $($invalidFreshRequest.Mode)/$($invalidFreshRequest.Backend) before project/artifact initialization."
            $failed = $true
        }
    } finally {
        if (Test-Path -LiteralPath $requestRoot) {
            Remove-Item -LiteralPath $requestRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$maintenanceForceDetectorFixtures = @(
    @{
        Name = 'initial hashtable bare key'
        Content = '$maintenanceArgs = @{ Force = $true }'
        Expected = $true
    },
    @{
        Name = 'initial hashtable quoted key'
        Content = '$maintenanceArgs = @{ ''Force'' = $true }'
        Expected = $true
    },
    @{
        Name = 'initial hashtable parenthesized string key'
        Content = '$maintenanceArgs = @{ (''Force'') = $true }'
        Expected = $true
    },
    @{
        Name = 'initial hashtable cast string key'
        Content = '$maintenanceArgs = @{ ([string]''Force'') = $true }'
        Expected = $true
    },
    @{
        Name = 'initial hashtable unparenthesized cast key'
        Content = '$maintenanceArgs = @{ [string]"Force" = $true }'
        Expected = $true
    },
    @{
        Name = 'merged hashtable bare key'
        Content = '$maintenanceArgs += @{ Force = $true }'
        Expected = $true
    },
    @{
        Name = 'merged hashtable quoted key'
        Content = '$maintenanceArgs += @{ "Force" = $true }'
        Expected = $true
    },
    @{
        Name = 'typed hashtable bare key'
        Content = '$maintenanceArgs = [hashtable]@{ Force = $true }'
        Expected = $true
    },
    @{
        Name = 'ordered hashtable bare key'
        Content = '$maintenanceArgs = [ordered]@{ Force = $true }'
        Expected = $true
    },
    @{
        Name = 'same-line merge after previous statement'
        Content = '$maintenanceArgs = @{ DetectOnly = $true }; $maintenanceArgs += @{ Force = $true }'
        Expected = $true
    },
    @{
        Name = 'same-line merge inside conditional block'
        Content = 'if ($true) { $maintenanceArgs += @{ Force = $true } }'
        Expected = $true
    },
    @{
        Name = 'dot assignment'
        Content = '$maintenanceArgs.Force = $true'
        Expected = $true
    },
    @{
        Name = 'indexer assignment'
        Content = '$maintenanceArgs["Force"] = $true'
        Expected = $true
    },
    @{
        Name = 'parenthesized indexer assignment'
        Content = '$maintenanceArgs[("Force")] = $true'
        Expected = $true
    },
    @{
        Name = 'cast indexer assignment'
        Content = '$maintenanceArgs[[string]"Force"] = $true'
        Expected = $true
    },
    @{
        Name = 'Item property assignment'
        Content = '$maintenanceArgs.Item("Force") = $true'
        Expected = $true
    },
    @{
        Name = 'Add method'
        Content = '$maintenanceArgs.Add("Force", $true)'
        Expected = $true
    },
    @{
        Name = 'parenthesized Add method argument'
        Content = '$maintenanceArgs.Add(("Force"), $true)'
        Expected = $true
    },
    @{
        Name = 'cast Add method argument'
        Content = '$maintenanceArgs.Add([string]"Force", $true)'
        Expected = $true
    },
    @{
        Name = 'Set_Item method'
        Content = '$maintenanceArgs.Set_Item("Force", $true)'
        Expected = $true
    },
    @{
        Name = 'cast Set_Item method argument'
        Content = '$maintenanceArgs.Set_Item(([string]"Force"), $true)'
        Expected = $true
    },
    @{
        Name = 'unparenthesized cast Set_Item method argument'
        Content = '$maintenanceArgs.Set_Item([string]"Force", $true)'
        Expected = $true
    },
    @{
        Name = 'method call inside assignment'
        Content = '$null = $maintenanceArgs.Add("Force", $true)'
        Expected = $true
    },
    @{
        Name = 'safe detect-only pass-through'
        Content = '$maintenanceArgs = @{ DetectOnly = $true }'
        Expected = $false
    }
)
foreach ($fixture in $maintenanceForceDetectorFixtures) {
    $actual = Test-RunnerBootstrapPassesMaintenanceForce -Content $fixture.Content
    if ($actual -ne $fixture.Expected) {
        Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Runner maintenance Force detector fixture '$($fixture.Name)' expected $($fixture.Expected) but got $actual."
        $failed = $true
    }
}
if ($VerboseOutput) {
    Write-Info "Checked runner maintenance Force pass-through detector fixtures."
}

$runnerPreflightJob = if ($runnerBootstrapJobTexts.ContainsKey('runner-preflight')) { $runnerBootstrapJobTexts['runner-preflight'] } else { '' }
$bootstrapHostJob = if ($runnerBootstrapJobTexts.ContainsKey('bootstrap-host')) { $runnerBootstrapJobTexts['bootstrap-host'] } else { '' }
$maintainUnityJob = if ($runnerBootstrapJobTexts.ContainsKey('maintain-unity')) { $runnerBootstrapJobTexts['maintain-unity'] } else { '' }
$bootstrapRunsOnPattern = '(?m)^\s+runs-on:\s*\[self-hosted,\s*Windows,\s*RAM-64GB,\s*"\$\{\{\s*inputs\.runner-label\s*\}\}"\]\s*$'
$runnerPreflightAction = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/check-unity-runner-availability@$runnerAvailabilityActionCommit"
$readerAppCredentialsPattern = '(?ms)reader-app-id:\s*\$\{\{\s*secrets\.BUILD_LOCK_READER_APP_ID\s*\}\}.*reader-app-private-key:\s*\$\{\{\s*secrets\.BUILD_LOCK_READER_APP_PRIVATE_KEY\s*\}\}'
$runnerBootstrapPinsRequestedMachine = (
    $runnerBootstrapJobTexts.ContainsKey('runner-preflight') -and
    $runnerBootstrapJobTexts.ContainsKey('bootstrap-host') -and
    $runnerBootstrapJobTexts.ContainsKey('maintain-unity') -and
    $runnerPreflightJob.Contains("uses: $runnerPreflightAction # $runnerAvailabilityActionVersion") -and
    $runnerPreflightJob -match $readerAppCredentialsPattern -and
    $runnerPreflightJob.Contains('required-label-sets: ${{ format(''[["self-hosted","Windows","RAM-64GB",{0}]]'', toJSON(inputs.runner-label)) }}') -and
    $bootstrapHostJob -match $bootstrapRunsOnPattern -and
    $maintainUnityJob -match $bootstrapRunsOnPattern -and
    $bootstrapHostJob.Contains('custom ''$requested'' label') -and
    -not $runnerBootstrapContent.Contains('take the unwanted runner offline') -and
    -not $runnerBootstrapContent.Contains('take ``$actual`` offline')
)
if (-not $runnerBootstrapPinsRequestedMachine) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Runner bootstrap must include the selected machine-name label in runs-on and preflight labels so operator-dispatched maintenance cannot silently run on the wrong self-hosted runner."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked runner bootstrap pins the requested machine with a machine-name label."
}

function Test-UnityRunnerPreflightLabels {
    param([string]$JobText, [switch]$AllowHistoricalReadback, [switch]$Benchmark)

    $labels = [regex]::Matches($JobText, '(?m)^          required-label-sets: (?<value>>-\r?\n(?:            [^\r\n]+\r?\n)+|[^\r\n]+)')
    if ($labels.Count -ne 1) { return $false }
    $value = $labels[0].Groups['value'].Value
    if ($value.StartsWith('>-')) { $value = [regex]::Replace($value.Substring(2), '\s+', ' ').Trim() }
    if ($Benchmark) { return $value -ceq '''[["self-hosted","Windows","RAM-64GB","fast"]]''' }
    return $value -ceq '''[["self-hosted","Windows","RAM-64GB"]]''' -or ($AllowHistoricalReadback -and
        $value -ceq '${{ format(''[["self-hosted","Windows","RAM-64GB"{0}]]'', github.event_name == ''workflow_dispatch'' && inputs.native-readback-run-id != '''' && format('',{0}'', toJSON(inputs.native-readback-runner)) || github.event_name == ''workflow_dispatch'' && contains(fromJSON(''["intmap","all","borrowed","wproto"]''), inputs.acceptance) && '',"fast"'' || '''') }}')
}

function Test-UnityAggregateAlwaysGuard {
    param([string]$JobText, [switch]$AllowHistoricalReadback)

    $guards = [regex]::Matches($JobText, '(?m)^    if: (?<value>[^\r\n]+)\r?$')
    if ($guards.Count -ne 1) { return $false }
    $value = $guards[0].Groups['value'].Value
    return $value -ceq '${{ always() }}' -or ($AllowHistoricalReadback -and
        $value -ceq '${{ !(github.event_name == ''workflow_dispatch'' && inputs.native-readback-run-id != '''') && (always()) }}')
}

$unityTestsRunnerPreflightJob = if ($jobTexts.ContainsKey('runner-preflight')) { $jobTexts['runner-preflight'] } else { '' }
$benchmarksRunnerPreflightJob = if ($benchmarksJobTexts.ContainsKey('runner-preflight')) { $benchmarksJobTexts['runner-preflight'] } else { '' }
$readbackLabelLine = [regex]::Match($unityTestsRunnerPreflightJob, '(?m)^          required-label-sets: (?:>-\r?\n(?:            [^\r\n]+\r?\n)+|[^\r\n]+)').Value
$readbackAggregateLine = [regex]::Match([string]$jobTexts['unity-ci-success'], '(?m)^    if: [^\r\n]+').Value
$ordinaryLabelLine = '          required-label-sets: ''[["self-hosted","Windows","RAM-64GB"]]'''
$ordinaryAggregateLine = '    if: ${{ always() }}'
foreach ($allowReadback in @($false, $true)) {
    if (-not (Test-UnityRunnerPreflightLabels -JobText $ordinaryLabelLine -AllowHistoricalReadback:$allowReadback) -or
        -not (Test-UnityAggregateAlwaysGuard -JobText $ordinaryAggregateLine -AllowHistoricalReadback:$allowReadback)) {
        Write-Host '::error::Historical readback recognizers must preserve the ordinary preflight and aggregate forms.'
        $failed = $true
    }
}
if ([string]::IsNullOrWhiteSpace($readbackLabelLine) -or [string]::IsNullOrWhiteSpace($readbackAggregateLine) -or
    (Test-UnityRunnerPreflightLabels -JobText $readbackLabelLine) -or (Test-UnityAggregateAlwaysGuard -JobText $readbackAggregateLine)) {
    Write-Host '::error::Historical readback exceptions require an explicit caller opt-in and actual workflow subjects.'
    $failed = $true
}
foreach ($control in @(
        @{ Kind = 'Labels'; Name = 'ordinary pool for measurements'; From = ',"fast"'; To = '' },
        @{ Kind = 'Labels'; Name = 'omitted mixed acceptance'; From = '"all",'; To = '' },
        @{ Kind = 'Labels'; Name = 'ordinary acceptance on fast host'; From = '"borrowed"'; To = '"serialization"' },
        @{ Kind = 'Labels'; Name = 'wrong target source'; From = 'inputs.native-readback-runner'; To = 'inputs.native-diagnostics' },
        @{ Kind = 'Labels'; Name = 'unescaped target label'; From = 'toJSON(inputs.native-readback-runner)'; To = 'inputs.native-readback-runner' },
        @{ Kind = 'Labels'; Name = 'wrong default labels'; From = '"self-hosted","Windows","RAM-64GB"{0}'; To = '"self-hosted","Linux","RAM-64GB"{0}' },
        @{ Kind = 'Labels'; Name = 'wrong dispatch selector'; From = "'workflow_dispatch'"; To = "'push'" },
        @{ Kind = 'Labels'; Name = 'wrong readback selector'; From = 'inputs.native-readback-run-id'; To = 'inputs.acceptance' },
        @{ Kind = 'Labels'; Name = 'inverted readback selector'; From = "!= ''"; To = "== ''" },
        @{ Kind = 'Labels'; Name = 'broadened readback selector'; From = ' && '; To = ' || ' },
        @{ Kind = 'Aggregate'; Name = 'skip every manual dispatch'; From = " && inputs.native-readback-run-id != ''"; To = '' },
        @{ Kind = 'Aggregate'; Name = 'skip nonempty input on all events'; From = "github.event_name == 'workflow_dispatch' && "; To = '' },
        @{ Kind = 'Aggregate'; Name = 'wrong dispatch selector'; From = "'workflow_dispatch'"; To = "'push'" },
        @{ Kind = 'Aggregate'; Name = 'wrong readback selector'; From = 'inputs.native-readback-run-id'; To = 'inputs.acceptance' },
        @{ Kind = 'Aggregate'; Name = 'inverted readback selector'; From = "!= ''"; To = "== ''" },
        @{ Kind = 'Aggregate'; Name = 'weakened outcome reporting'; From = 'always()'; To = 'success()' }
    )) {
    $original = if ($control.Kind -ceq 'Labels') { $readbackLabelLine } else { $readbackAggregateLine }
    if (-not $original.Contains($control.From)) {
        Write-Host "::error::Historical readback mutation lacks its subject: $($control.Name)."
        $failed = $true
        continue
    }
    $mutated = $original.Replace($control.From, $control.To)
    $accepted = if ($control.Kind -ceq 'Labels') { Test-UnityRunnerPreflightLabels -JobText $mutated -AllowHistoricalReadback }
    else { Test-UnityAggregateAlwaysGuard -JobText $mutated -AllowHistoricalReadback }
    if ($accepted) {
        Write-Host "::error::Historical readback recognizer accepted $($control.Kind): $($control.Name)."
        $failed = $true
    }
}
foreach ($duplicate in @($readbackLabelLine, $readbackAggregateLine)) {
    $duplicated = $duplicate + "`n" + $duplicate
    if ((Test-UnityRunnerPreflightLabels -JobText $duplicated -AllowHistoricalReadback) -or
        (Test-UnityAggregateAlwaysGuard -JobText $duplicated -AllowHistoricalReadback)) {
        Write-Host '::error::Historical readback recognizers accepted duplicate workflow keys.'
        $failed = $true
    }
}

$unityWorkflowRunnerPreflightsFailClosed = (
    $jobTexts.ContainsKey('runner-preflight') -and
    $benchmarksJobTexts.ContainsKey('runner-preflight') -and
    $unityTestsRunnerPreflightJob.Contains("uses: $runnerPreflightAction # $runnerAvailabilityActionVersion") -and
    $benchmarksRunnerPreflightJob.Contains("uses: $runnerPreflightAction # $runnerAvailabilityActionVersion") -and
    $unityTestsRunnerPreflightJob -match $readerAppCredentialsPattern -and
    $benchmarksRunnerPreflightJob -match $readerAppCredentialsPattern -and
    (Test-UnityRunnerPreflightLabels -JobText $unityTestsRunnerPreflightJob -AllowHistoricalReadback) -and
    (Test-UnityRunnerPreflightLabels -JobText $benchmarksRunnerPreflightJob -Benchmark) -and
    -not $workflowContent.Contains('RUNNER_AUDIT_PAT') -and
    -not $benchmarksWorkflowContent.Contains('RUNNER_AUDIT_PAT') -and
    -not $runnerBootstrapContent.Contains('RUNNER_AUDIT_PAT') -and
    -not $workflowContent.Contains('Soft pass: skipping runner inventory check.') -and
    -not $benchmarksWorkflowContent.Contains('Soft pass: skipping runner inventory check.') -and
    -not $runnerBootstrapContent.Contains('Soft pass: skipping runner inventory check.')
)
if (-not $unityWorkflowRunnerPreflightsFailClosed) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Every self-hosted Unity runner preflight must use the pinned reader-App action, request the exact runs-on labels, and fail closed without PAT or soft-pass fallbacks."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity workflow runner preflights use the fail-closed reader-App action."
}

$unityCiSuccessJob = if ($jobTexts.ContainsKey('unity-ci-success')) { $jobTexts['unity-ci-success'] } else { '' }
$unityCiSuccessContract = (
    $jobTexts.ContainsKey('unity-ci-success') -and
    $unityCiSuccessJob -match '(?m)^\s+name:\s*Unity CI Success\s*$' -and
    (Test-UnityAggregateAlwaysGuard -JobText $unityCiSuccessJob -AllowHistoricalReadback) -and
    $unityCiSuccessJob.Contains('needs.runner-preflight.result') -and
    $unityCiSuccessJob.Contains('needs.unity-tests.result') -and
    $unityCiSuccessJob.Contains('needs.unity-tests-single-threaded.result') -and
    $unityCiSuccessJob.Contains('MEASUREMENTS_RESULT: ${{ needs.unity-measurements.result }}') -and
    -not $unityCiSuccessJob.Contains('needs.unity-tests-standalone.result') -and
    $unityCiSuccessJob.Contains('Unexpected Unity CI job result')
)
if (-not $unityCiSuccessContract) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Unity CI must end in an always-reporting Unity CI Success job that rejects runner-preflight failures and unexpected skipped licensed jobs."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity CI has an always-reporting fail-closed aggregate job."
}

function Get-UnityWorkflowStepText {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$JobText,
        [Parameter(Mandatory = $true)][string]$StepName
    )

    $stepIndex = $JobText.IndexOf("- name: $StepName")
    if ($stepIndex -lt 0) {
        return ''
    }

    $remainingJobText = $JobText.Substring($stepIndex + 1)
    $nextStepMatch = [regex]::Match($remainingJobText, '(?m)^ {6}- name:\s+')
    $stepEndIndex = if ($nextStepMatch.Success) {
        $stepIndex + 1 + $nextStepMatch.Index
    } else {
        $JobText.Length
    }

    return $JobText.Substring($stepIndex, $stepEndIndex - $stepIndex)
}

function Test-GitHubAppTokenIdentityStepText {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$StepText,
        [Parameter(Mandatory = $true)][string]$IdentitySecret
    )

    $actionPattern = [regex]::Escape('uses: actions/create-github-app-token@') + '[0-9a-f]{40}'
    $identity = 'client-id: ${{ secrets.' + $IdentitySecret + ' }}'
    $privateKey = 'private-key: ${{ secrets.' + $IdentitySecret.Replace('_APP_ID', '_APP_PRIVATE_KEY') + ' }}'
    return (
        [regex]::Matches($StepText, ('(?m)^\s+' + $actionPattern + '\s*$')).Count -eq 1 -and
        [regex]::Matches($StepText, ('(?m)^\s+' + [regex]::Escape($identity) + '\s*$')).Count -eq 1 -and
        [regex]::Matches($StepText, '(?m)^\s+client-id:').Count -eq 1 -and
        $StepText -notmatch '(?m)^\s+app-id:' -and
        [regex]::Matches($StepText, ('(?m)^\s+' + [regex]::Escape($privateKey) + '\s*$')).Count -eq 1
    )
}

function Test-UnityWorkflowStepHasEmptyAssemblyGate {
    param(
        [Parameter(Mandatory = $true)][string]$JobText,
        [Parameter(Mandatory = $true)][string]$StepName
    )

    $stepText = Get-UnityWorkflowStepText -JobText $JobText -StepName $StepName
    return (
        $stepText -match 'if:\s*\$\{\{\s*steps\.compute\.outputs\.is-empty\s*!=\s*''true''\s*\}\}' -or
        $stepText -match 'if:\s*\$\{\{\s*matrix\.is-empty\s*!=\s*true\s*\}\}'
    )
}

$computeUnityAssembliesActionPath = Join-Path $repoRoot '.github/actions/compute-unity-assemblies/action.yml'
$computeUnityAssembliesActionContent = Get-Content -Path $computeUnityAssembliesActionPath -Raw
$computeUnityAssembliesActionUsesBootstrapSafeShell = (
    $computeUnityAssembliesActionContent -match '(?m)^\s*shell:\s*powershell\s*$' -and
    -not ($computeUnityAssembliesActionContent -match '(?m)^\s*shell:\s*pwsh\s*$')
)
if (-not $computeUnityAssembliesActionUsesBootstrapSafeShell) {
    Write-Host "::error file=.github/actions/compute-unity-assemblies/action.yml::The compute-unity-assemblies action must use Windows PowerShell, not pwsh, so Unity jobs can skip empty matrix legs before runner maintenance installs or repairs PowerShell 7."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked compute-unity-assemblies can run before runner maintenance bootstraps PowerShell 7."
}

function Test-BenchmarkRunner {
    param([string]$JobText)

    $requiredHostCheck = @'
name: Require ELI-MACHINE for benchmarks
        shell: powershell
        run: |
          $machine = [Environment]::MachineName
          if ($machine -ne 'ELI-MACHINE') {
            throw "Unity benchmarks require ELI-MACHINE. This host is '$machine'."
          }
'@
    $sections = [regex]::Split($JobText, '(?m)^    steps:\n')
    if ($sections.Count -ne 2) { return $false }
    $steps = [regex]::Split($sections[1], '(?m)^      - ')
    if ($JobText -match '(?m)^    (?:if|continue-on-error):' -or
        $JobText -cnotmatch '(?m)^      - runner-preflight$' -or
        $JobText -cnotmatch '(?m)^    runs-on: \[self-hosted, Windows, RAM-64GB, fast\]$' -or
        $steps.Count -lt 3 -or $steps[0] -ne '' -or
        $steps[1] -cnotmatch '^name: Require manually installed Unity editor\n' -or
        $steps[1] -match '(?m)^        continue-on-error:' -or
        $steps[2].TrimEnd() -cne $requiredHostCheck.Replace("`r", '')) {
        return $false
    }
    foreach ($name in @('Checkout', 'Validate Unity license secrets', 'Acquire organization Unity lock', 'Run Unity Test Runner')) {
        $step = Get-UnityWorkflowStepText -JobText $JobText -StepName $name
        if ([string]::IsNullOrWhiteSpace($step) -or $step -match '(?m)^        if:') { return $false }
    }
    return $true
}

function Test-UnityJobUsesCentralEditorGate {
    param(
        [Parameter(Mandatory = $true)][string]$JobText,
        [Parameter(Mandatory = $true)][string]$ProvisioningProfile,
        [string]$UnityVersion = '${{ matrix.unity-version }}'
    )

    $editorUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/ensure-unity-editor@$centralEditorActionCommit"
    $editorIndex = $JobText.IndexOf('- name: Require manually installed Unity editor', [StringComparison]::Ordinal)
    $checkoutIndex = $JobText.IndexOf('- name: Checkout', [StringComparison]::Ordinal)
    $acquireIndex = $JobText.IndexOf('- name: Acquire organization Unity lock', [StringComparison]::Ordinal)
    $licenseValidationIndex = $JobText.IndexOf('- name: Validate Unity license secrets', [StringComparison]::Ordinal)
    $firstStep = [regex]::Match($JobText, '(?m)^      - name: (?<name>[^\r\n]+)')
    $secondStep = if ($firstStep.Success) {
        [regex]::Match($JobText.Substring($firstStep.Index + $firstStep.Length), '(?m)^      - name: (?<name>[^\r\n]+)')
    } else {
        [System.Text.RegularExpressions.Match]::Empty
    }
    $trustedPrefixIsClosed = (
        $firstStep.Success -and
        (
            $firstStep.Groups['name'].Value -eq 'Require manually installed Unity editor' -or
            (
                $firstStep.Groups['name'].Value -eq 'Require current PR head before setup' -and
                $secondStep.Success -and
                $secondStep.Groups['name'].Value -eq 'Require manually installed Unity editor'
            )
        )
    )
    $editorStep = [regex]::Match(
        $JobText,
        '(?ms)^\s+- name: Require manually installed Unity editor\s*$.*?(?=^\s+- name:|\z)'
    )

    $profileMatch = [regex]::Match(
        $editorStep.Value,
        '(?ms)^\s+provisioning-profile:\s*(?:>-\s*)?(\$\{\{.*?\}\}|[^\r\n]+)'
    )
    $actualProfile = ($profileMatch.Groups[1].Value -replace '\s+', ' ').Trim()

    return (
        $editorIndex -ge 0 -and
        $trustedPrefixIsClosed -and
        ($checkoutIndex -lt 0 -or $editorIndex -lt $checkoutIndex) -and
        ($licenseValidationIndex -lt 0 -or $editorIndex -lt $licenseValidationIndex) -and
        ($acquireIndex -lt 0 -or $editorIndex -lt $acquireIndex) -and
        $editorStep.Value -match '(?m)^\s+id:\s+ensure_unity_editor\s*$' -and
        $editorStep.Value -match '(?m)^\s+timeout-minutes:\s+10\s*$' -and
        $editorStep.Value.Contains("uses: $editorUses") -and
        $editorStep.Value.Contains("unity-version: $UnityVersion") -and
        $editorStep.Value -match '(?m)^\s+install-root:\s+\$\{\{ runner\.tool_cache \}\}\\u6-v3\s*$' -and
        $profileMatch.Success -and $actualProfile -ceq $ProvisioningProfile -and
        $editorStep.Value -match '(?m)^\s+diagnostics-path:\s+unity-editor-check\.json\s*$' -and
        $editorStep.Value -match '(?m)^\s+ci-managed-only:\s+true\s*$' -and
        $editorStep.Value -match '(?m)^\s+require-healthy-existing:\s+true\s*$' -and
        $editorStep.Value -notmatch '(?m)^\s+if:' -and
        $JobText.Contains('UNITY_EDITOR_PATH: ${{ steps.ensure_unity_editor.outputs.editor-path }}') -and
        -not $JobText.Contains('- name: Maintain Unity editor on selected runner') -and
        -not $JobText.Contains('- name: Provision Unity Editor') -and
        -not $JobText.Contains('UNITY_EDITOR_PATH=$editor') -and
        $JobText -match '(?m)^\s+timeout-minutes:\s*1200\s*$'
    )
}

$unityTestsMatrixJob = if ($jobTexts.ContainsKey('unity-tests')) { $jobTexts['unity-tests'] } else { '' }
$measurementsJob = if ($jobTexts.ContainsKey('unity-measurements')) { $jobTexts['unity-measurements'] } else { '' }
$unityTestsSingleThreadedJob = if ($jobTexts.ContainsKey('unity-tests-single-threaded')) { $jobTexts['unity-tests-single-threaded'] } else { '' }
foreach ($playerGate in @(
        @{ Job = $unityTestsMatrixJob; Step = 'Run Standalone tests' },
        @{ Job = $unityTestsSingleThreadedJob; Step = 'Run Standalone tests (SINGLE_THREADED)' }
    )) {
    $playerStep = Get-UnityWorkflowStepText -JobText $playerGate.Job -StepName $playerGate.Step
    if (-not ($playerStep.Contains("-ManagedStrippingLevel 'High'") -and
            $playerStep.Contains('-ReleaseCodeOptimization') -and
            $playerStep.Contains('-ReleasePlayerBuild') -and
            $playerStep.Contains("-Il2CppCompilerConfiguration 'Release'"))) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Every Standalone gate must retain Release IL2CPP with High stripping for consumer migration acceptance."
        $failed = $true
    }
}

$benchmarksMatrixJob = if ($benchmarksJobTexts.ContainsKey('benchmarks')) { $benchmarksJobTexts['benchmarks'] } else { '' }

if ((Test-UnityRunnerPreflightLabels -JobText $benchmarksRunnerPreflightJob -AllowHistoricalReadback) -or
    (Test-UnityRunnerPreflightLabels -JobText $benchmarksRunnerPreflightJob.Replace(',"fast"', '') -Benchmark) -or
    (Test-UnityRunnerPreflightLabels -JobText $readbackLabelLine -Benchmark)) {
    throw 'The benchmark preflight must require fast. Ordinary Unity CI must keep its shared runner pool.'
}
if (-not (Test-BenchmarkRunner -JobText $benchmarksMatrixJob)) {
    throw 'Benchmarks must require fast, verify the installed editor first, then require ELI-MACHINE before checkout and licensed work.'
}
$benchmarkEditorStep = Get-UnityWorkflowStepText -JobText $benchmarksMatrixJob -StepName 'Require manually installed Unity editor'
$benchmarkHostStep = Get-UnityWorkflowStepText -JobText $benchmarksMatrixJob -StepName 'Require ELI-MACHINE for benchmarks'
foreach ($control in @(
        @("      $benchmarkHostStep", ''),
        @("      $benchmarkEditorStep      $benchmarkHostStep", "      $benchmarkHostStep      $benchmarkEditorStep"),
        @(', fast]', ']'),
        @('      - runner-preflight', ''),
        @('[Environment]::MachineName', '$env:RUNNER_NAME'),
        @(" -ne 'ELI-MACHINE'", " -ne 'DAD-MACHINE'"),
        @('throw "Unity benchmarks', 'Write-Warning "Unity benchmarks'),
        @('      - name: Require ELI-MACHINE', "      - run: echo early`n      - name: Require ELI-MACHINE"),
        @('        shell: powershell', "        continue-on-error: true`n        shell: powershell"),
        @('    runs-on:', "    if: always()`n    runs-on:"),
        @('        id: checkout', "        if: always()`n        id: checkout"),
        @('        id: unity_lock', "        if: always()`n        id: unity_lock"),
        @('        id: run_tests', "        if: always()`n        id: run_tests")
    )) {
    if (-not $benchmarksMatrixJob.Contains($control[0]) -or
        (Test-BenchmarkRunner -JobText $benchmarksMatrixJob.Replace($control[0], $control[1]))) {
        throw "Benchmark runner contract did not detect a change to '$($control[0])'."
    }
}

$defaultModeContracts = @(
    @{ Label = 'EditMode'; Key = 'editmode'; Timeout = 40; AssemblyOutput = 'editmode-integration-assemblies' },
    @{ Label = 'PlayMode'; Key = 'playmode'; Timeout = 40; AssemblyOutput = 'playmode-integration-assemblies' },
    @{ Label = 'Standalone'; Key = 'standalone'; Timeout = 60; AssemblyOutput = 'standalone-integration-assemblies' }
)
$declaredVersions = [regex]::Matches(
    $unityTestsMatrixJob,
    '(?m)^        unity-version:\s*$\r?\n((?:^          - \S.*\r?\n)+)'
)
$matrixVersionsAreStaticText = $declaredVersions.Count -eq 1
$matrixVersionsMatchCanonicalSource = $false
if ($matrixVersionsAreStaticText) {
    $declared = @($declaredVersions[0].Groups[1].Value -split '\r?\n' |
        ForEach-Object { $_.TrimStart(' ', '-') } |
        Where-Object { $_ })
    $canonical = @((Get-Content -LiteralPath $unityVersionsPath -Raw | ConvertFrom-Json).all)
    $matrixVersionsMatchCanonicalSource = @($declared | Sort-Object) -join "`n" -eq @($canonical | Sort-Object) -join "`n"
}
$defaultMatrixIsVersionGrouped = (
    -not $jobTexts.ContainsKey('unity-tests-standalone') -and
    [regex]::Matches($unityTestsMatrixJob, '(?m)^      matrix:\s*$').Count -eq 1 -and
    $matrixVersionsAreStaticText -and
    $matrixVersionsMatchCanonicalSource -and
    $unityTestsMatrixJob.Contains('exclude: ${{ fromJSON(needs.matrix-config.outputs.unity-exclusions) }}') -and
    $workflowContent.Contains('unity-exclusions: ${{ steps.resolve.outputs.unity-exclusions }}') -and
    [regex]::Matches($unityTestsMatrixJob, '(?m)^        test-mode:\s*$').Count -eq 0 -and
    -not $unityTestsMatrixJob.Contains('matrix.test-mode') -and
    $unityTestsMatrixJob.Contains('needs.matrix-config.outputs.test-modes') -and
    -not $workflowContent.Contains('matrix-exclude') -and
    -not $workflowContent.Contains('matrix-exclude-standalone') -and
    -not $workflowContent.Contains('matrix-include-standalone')
)
if (-not $defaultMatrixIsVersionGrouped) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::The default Unity matrix must list the versions from .github/unity-versions.json as static text (the enrollment audit can only prove per-leg gate and return pins on a static axis). Modes must be sequential steps within each version job, never a second matrix axis that multiplies the licensed runner queue.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked the Unity matrix keeps a canonical static universe and excludes only unselected versions.'
}

function Test-ShardFailureEvidence {
    param([string]$JobText, [string]$Suffix)
    $title = if ($Suffix) { ' (SINGLE_THREADED)' } else { '' }
    $redact = Get-UnityWorkflowStepText -JobText $JobText -StepName "Redact credentials from EditMode artifacts$title"
    $upload = Get-UnityWorkflowStepText -JobText $JobText -StepName "Upload separate EditMode shard artifacts$title"
    $capture = ".artifacts/unity/`${{ matrix.unity-version }}-e1$Suffix"
    return (
        $redact.Contains($capture) -and
        $upload.Contains("path: $capture") -and
        $upload.Contains("name: unity-`${{ matrix.unity-version }}-editmode-shard$Suffix") -and
        $upload.Contains("steps.redact_editmode.outcome == 'success'") -and
        $upload.Contains('always()') -and
        $upload.Contains('retention-days: 14') -and
        $upload.Contains('continue-on-error: true')
    )
}

foreach ($jobCase in @(
    @{ Text = $unityTestsMatrixJob; Suffix = '' },
    @{ Text = $unityTestsSingleThreadedJob; Suffix = '-single-threaded' }
)) {
    $text = [string]$jobCase.Text
    $suffix = [string]$jobCase.Suffix
    if (-not (Test-ShardFailureEvidence $text $suffix) -or
        (Test-ShardFailureEvidence ($text.Replace('-e1', '-missing')) $suffix) -or
        (Test-ShardFailureEvidence ($text.Replace("steps.redact_editmode.outcome == 'success'", "steps.redact_editmode.outcome == 'failure'")) $suffix)) {
        Write-Host '::error file=.github/workflows/unity-tests.yml::Early EditMode shard failures must retain separately uploaded diagnostics gated by successful redaction.'
        $failed = $true
    }
}

$groupedDefaultModesAreComplete = $true
$previousRunIndex = -1
$releaseIndex = $unityTestsMatrixJob.IndexOf('- name: Release organization Unity lock', [StringComparison]::Ordinal)
foreach ($mode in $defaultModeContracts) {
    $label = [string]$mode.Label
    $key = [string]$mode.Key
    $timeout = [int]$mode.Timeout
    $assemblyOutput = [string]$mode.AssemblyOutput
    $runStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Run $label tests"
    $runConditions = ($runStep -split '(?m)^\s+env:\s*$', 2)[0]
    $reportStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Report slowest $label tests"
    $verifyStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Verify $label tests actually ran"
    $redactStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Redact credentials from $label artifacts"
    $uploadStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Upload $label artifacts"
    $runIndex = $unityTestsMatrixJob.IndexOf("- name: Run $label tests", [StringComparison]::Ordinal)
    $verifyIndex = $unityTestsMatrixJob.IndexOf("- name: Verify $label tests actually ran", [StringComparison]::Ordinal)
    $reportIndex = $unityTestsMatrixJob.IndexOf("- name: Report slowest $label tests", [StringComparison]::Ordinal)
    $path = ".artifacts/unity/`${{ matrix.unity-version }}-$key"
    $selection = "contains(fromJSON(needs.matrix-config.outputs.test-modes), '$key')"
    $modeIsComplete = (
        $runStep -match "(?m)^\s+id:\s+run_$key\s*$" -and
        $runStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        $runStep.Contains('!cancelled()') -and
        -not $runStep.Contains('matrix.test-mode') -and
        $runStep.Contains("steps.unity_lock.outputs.acquired == 'true'") -and
        $runStep.Contains($selection) -and
        $runConditions -notmatch 'steps\.run_(?:editmode|playmode|standalone)\.(?:outcome|conclusion)' -and
        $runStep.Contains("timeout-minutes: $timeout") -and
        $runStep.Contains("UH_TEST_ASSEMBLIES: `${{ needs.matrix-config.outputs.$assemblyOutput }}") -and
        $runStep.Contains("-TestMode '$key'") -and
        ($runStep.Contains('-ShareEditorProject') -eq ($key -ne 'standalone')) -and
        $runStep.Contains("-ArtifactsPath '$path'") -and
        $runStep.Contains("-ProjectRoot (Join-Path `$env:RUNNER_WORKSPACE 'unity-workspace')") -and
        $runStep.Contains('-IncludeIntegrations') -and
        $runStep.Contains('UH_UNITY_TEST_CATEGORY: "!Performance;!Stress"') -and
        $runStep.Contains('./scripts/unity/assert-no-active-unity-editor.ps1') -and
        -not $reportStep.Contains('matrix.test-mode') -and
        $reportStep.Contains($selection) -and
        $reportStep.Contains("$path/results.xml") -and
        $verifyStep -match "(?m)^\s+id:\s+verify_$key\s*$" -and
        $verifyStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        -not $verifyStep.Contains('matrix.test-mode') -and
        $verifyStep.Contains($selection) -and
        $verifyStep.Contains("steps.run_$key.outcome != 'skipped'") -and
        $verifyStep.Contains("results-dir: $path") -and
        $redactStep -match "(?m)^\s+id:\s+redact_$key\s*$" -and
        $redactStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        -not $redactStep.Contains('matrix.test-mode') -and
        $redactStep.Contains($selection) -and
        ($redactStep.Contains("paths: $path") -or (
            $key -eq 'editmode' -and
            $redactStep.Contains('paths: |') -and
            $redactStep -match ("(?m)^            " + [regex]::Escape($path) + "\r?$")
        )) -and
        $uploadStep -match "(?m)^\s+id:\s+upload_$key\s*$" -and
        $uploadStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        -not $uploadStep.Contains('matrix.test-mode') -and
        $uploadStep.Contains($selection) -and
        $uploadStep.Contains("steps.redact_$key.outcome == 'success'") -and
        $uploadStep.Contains("name: unity-`${{ matrix.unity-version }}-$key") -and
        $uploadStep.Contains("path: $path") -and
        $previousRunIndex -lt $runIndex -and
        $releaseIndex -lt $reportIndex -and
        $releaseIndex -lt $verifyIndex
    )
    if ($key -ne 'editmode') {
        $headStep = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName "Require current PR head before $label"
        $modeIsComplete = (
            $modeIsComplete -and
            $headStep -match "(?m)^\s+id:\s+$($key)_head\s*$" -and
            $headStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
            -not $headStep.Contains('matrix.test-mode') -and
            $headStep.Contains($selection) -and
            $headStep -notmatch 'steps\.run_(?:editmode|playmode|standalone)\.(?:outcome|conclusion)' -and
            $runStep.Contains("steps.$($key)_head.outcome == 'success'")
        )
    }
    if ($key -eq 'playmode') {
        $modeIsComplete = (
            $modeIsComplete -and
            $runStep.Contains('EDITMODE_OUTCOME: ${{ steps.run_editmode.outcome }}') -and
            $runStep.Contains("-ShareEditorProject:(`$env:EDITMODE_OUTCOME -eq 'success')")
        )
    }
    if (-not $modeIsComplete) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Grouped $label coverage must keep its selected-mode run, unique result path, verification, credential redaction, and upload independently observable; run/verify/redact/upload must continue so the final outcome gate can report every failure."
        $failed = $true
        $groupedDefaultModesAreComplete = $false
    }
    $previousRunIndex = $runIndex
}
$defaultOutcomeGate = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName 'Require every selected Unity mode'
$defaultOutcomeGateIsComplete = (
    $defaultOutcomeGate -match '(?m)^\s+id:\s+require_selected_modes\s*$' -and
    $defaultOutcomeGate.Contains('if: ${{ always() && !cancelled() }}') -and
    $defaultOutcomeGate.Contains('SELECTED_MODES: ${{ needs.matrix-config.outputs.test-modes }}') -and
    $defaultOutcomeGate.Contains('uv run --quiet --project scripts/python~ --locked --no-dev python scripts/unity/assert_test_mode_outcomes.py') -and
    -not $defaultOutcomeGate.Contains('.conclusion')
)
$combinedOutcomeGate = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName 'Require every SINGLE_THREADED Unity mode'
$defaultOutcomeGateIsComplete = (
    $defaultOutcomeGateIsComplete -and
    $combinedOutcomeGate.Contains('CONTROLLER: ${{ steps.run_modes.outcome }}') -and
    $combinedOutcomeGate.Contains('uv run --quiet --project scripts/python~ --locked --no-dev python scripts/unity/assert_test_mode_outcomes.py --require-controller') -and
    -not $combinedOutcomeGate.Contains('.conclusion')
)
foreach ($mode in $defaultModeContracts) {
    $upper = ([string]$mode.Key).ToUpperInvariant()
    $key = [string]$mode.Key
    foreach ($phase in @('RUN', 'VERIFY', 'REDACT', 'UPLOAD')) {
        $defaultOutcomeGateIsComplete = (
            $defaultOutcomeGateIsComplete -and
            $defaultOutcomeGate.Contains("$($upper)_${phase}: `${{ steps.$($phase.ToLowerInvariant())_$key.outcome }}")
        )
    }
}
if (-not $groupedDefaultModesAreComplete -or -not $defaultOutcomeGateIsComplete) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::The grouped default job must preserve all three selected mode attempts and end in an always-evaluated gate over each run, verification, redaction, and upload outcome. A continue-on-error conclusion is not evidence that the underlying outcome passed.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked all grouped default mode stages remain isolated and fail closed through the final outcome gate.'
}

$groupedSingleThreadedVariantsAreGated = $true
foreach ($name in @(
        'Report slowest EditMode tests (SINGLE_THREADED)',
        'Report slowest PlayMode tests (SINGLE_THREADED)',
        'Report slowest Standalone tests (SINGLE_THREADED)',
        'Dump EditMode log tail on failure (SINGLE_THREADED)',
        'Dump PlayMode log tail on failure (SINGLE_THREADED)',
        'Dump Standalone log tail on failure (SINGLE_THREADED)',
        'Verify EditMode tests actually ran (SINGLE_THREADED)',
        'Verify PlayMode tests actually ran (SINGLE_THREADED)',
        'Verify Standalone tests actually ran (SINGLE_THREADED)',
        'Redact credentials from EditMode artifacts (SINGLE_THREADED)',
        'Upload EditMode artifacts (SINGLE_THREADED)',
        'Upload separate EditMode shard artifacts (SINGLE_THREADED)',
        'Redact credentials from PlayMode artifacts (SINGLE_THREADED)',
        'Upload PlayMode artifacts (SINGLE_THREADED)',
        'Redact credentials from Standalone artifacts (SINGLE_THREADED)',
        'Upload Standalone artifacts (SINGLE_THREADED)'
    )) {
    $step = Get-UnityWorkflowStepText -JobText $unityTestsMatrixJob -StepName $name
    $groupedSingleThreadedVariantsAreGated = (
        $groupedSingleThreadedVariantsAreGated -and
        $step.Contains("github.event_name != 'pull_request' && needs.matrix-config.outputs.combine-variants == 'true'")
    )
}
if (-not $groupedSingleThreadedVariantsAreGated) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::Grouped SINGLE_THREADED report, dump, verify, redact and upload steps must use the same non-pull-request gate as the run step; otherwise they fail with missing artifacts on every pull request.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked grouped SINGLE_THREADED artifact steps share the run step non-pull-request gate.'
}

$singleThreadedMatrixIsVersionGrouped = (
    [regex]::Matches($unityTestsSingleThreadedJob, '(?m)^        unity-version:\s*$').Count -eq 1 -and
    [regex]::Matches($unityTestsSingleThreadedJob, '(?m)^          - 6000\.6\.0f1\s*$').Count -eq 1 -and
    [regex]::Matches($unityTestsSingleThreadedJob, '(?m)^        test-mode:\s*$').Count -eq 0
)
$singleThreadedModesAreComplete = $singleThreadedMatrixIsVersionGrouped
$singleThreadedPreviousRunIndex = -1
$singleThreadedReleaseIndex = $unityTestsSingleThreadedJob.IndexOf('- name: Release organization Unity lock', [StringComparison]::Ordinal)
foreach ($mode in @(
        @{ Label = 'EditMode'; Key = 'editmode'; AssemblyOutput = 'editmode-core-assemblies' },
        @{ Label = 'PlayMode'; Key = 'playmode'; AssemblyOutput = 'playmode-core-assemblies' },
        @{ Label = 'Standalone'; Key = 'standalone'; AssemblyOutput = 'standalone-core-assemblies' }
    )) {
    $label = [string]$mode.Label
    $key = [string]$mode.Key
    $assemblyOutput = [string]$mode.AssemblyOutput
    $runStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName "Run $label tests (SINGLE_THREADED)"
    $runConditions = ($runStep -split '(?m)^\s+env:\s*$', 2)[0]
    $reportStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName "Report slowest $label tests (SINGLE_THREADED)"
    $verifyStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName "Verify $label tests actually ran (SINGLE_THREADED)"
    $redactStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName "Redact credentials from $label artifacts (SINGLE_THREADED)"
    $uploadStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName "Upload $label artifacts (SINGLE_THREADED)"
    $path = ".artifacts/unity/`${{ matrix.unity-version }}-$key-single-threaded"
    $runIndex = $unityTestsSingleThreadedJob.IndexOf("- name: Run $label tests (SINGLE_THREADED)", [StringComparison]::Ordinal)
    $reportIndex = $unityTestsSingleThreadedJob.IndexOf("- name: Report slowest $label tests (SINGLE_THREADED)", [StringComparison]::Ordinal)
    $singleThreadedModesAreComplete = (
        $singleThreadedModesAreComplete -and
        $runStep -match "(?m)^\s+id:\s+run_$key\s*$" -and
        $runStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        $runStep.Contains('!cancelled()') -and
        $runStep.Contains("steps.unity_lock.outputs.acquired == 'true'") -and
        $runConditions -notmatch 'steps\.run_(?:editmode|playmode|standalone)\.(?:outcome|conclusion)' -and
        $runStep.Contains("UH_TEST_ASSEMBLIES: `${{ needs.matrix-config.outputs.$assemblyOutput }}") -and
        $runStep.Contains("-TestMode '$key'") -and
        ($runStep.Contains('-ShareEditorProject') -eq ($key -ne 'standalone')) -and
        $runStep.Contains("-ArtifactsPath '$path'") -and
        $runStep.Contains("-ProjectScope 'single-threaded'") -and
        $reportStep.Contains("$path/results.xml") -and
        $verifyStep -match "(?m)^\s+id:\s+verify_$key\s*$" -and
        $verifyStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        $verifyStep.Contains("results-dir: $path") -and
        $redactStep -match "(?m)^\s+id:\s+redact_$key\s*$" -and
        $redactStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        ($redactStep.Contains("paths: $path") -or (
            $key -eq 'editmode' -and
            $redactStep.Contains('paths: |') -and
            $redactStep -match ("(?m)^            " + [regex]::Escape($path) + "\r?$")
        )) -and
        $uploadStep -match "(?m)^\s+id:\s+upload_$key\s*$" -and
        $uploadStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
        $uploadStep.Contains("steps.redact_$key.outcome == 'success'") -and
        $uploadStep.Contains("path: $path") -and
        $singleThreadedPreviousRunIndex -lt $runIndex -and
        $singleThreadedReleaseIndex -lt $reportIndex
    )
    if ($key -eq 'playmode') {
        $headStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName 'Require current PR head before PlayMode (SINGLE_THREADED)'
        $singleThreadedModesAreComplete = (
            $singleThreadedModesAreComplete -and
            $runStep.Contains('EDITMODE_OUTCOME: ${{ steps.run_editmode.outcome }}') -and
            $runStep.Contains("-ShareEditorProject:(`$env:EDITMODE_OUTCOME -eq 'success')") -and
            $headStep -match '(?m)^\s+id:\s+playmode_head\s*$' -and
            $headStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
            $headStep -notmatch 'steps\.run_editmode\.(?:outcome|conclusion)' -and
            $runStep.Contains("steps.playmode_head.outcome == 'success'")
        )
    }
    if ($key -eq 'standalone') {
        $headStep = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName 'Require current PR head before Standalone (SINGLE_THREADED)'
        $singleThreadedModesAreComplete = (
            $singleThreadedModesAreComplete -and
            $headStep -match '(?m)^\s+id:\s+standalone_head\s*$' -and
            $headStep -match '(?m)^\s+continue-on-error:\s+true\s*$' -and
            $headStep -notmatch 'steps\.run_playmode\.(?:outcome|conclusion)' -and
            $runStep.Contains("steps.standalone_head.outcome == 'success'") -and
            $runStep.Contains('-AdditionalScriptingDefines SINGLE_THREADED,WALLSTOP_CONCAVE_HULL_STATS') -and
            $runStep.Contains("-Il2CppCompilerConfiguration 'Release'")
        )
    }
    $singleThreadedPreviousRunIndex = $runIndex
}
$singleThreadedOutcomeGate = Get-UnityWorkflowStepText -JobText $unityTestsSingleThreadedJob -StepName 'Require every SINGLE_THREADED Unity mode'
$singleThreadedModesAreComplete = (
    $singleThreadedModesAreComplete -and
    $singleThreadedOutcomeGate.Contains('SELECTED_MODES: ${{ github.event_name == ''pull_request'' && needs.matrix-config.outputs.test-modes || ''["editmode","playmode","standalone"]'' }}') -and
    $singleThreadedOutcomeGate.Contains('uv run --quiet --project scripts/python~ --locked --no-dev python scripts/unity/assert_test_mode_outcomes.py') -and
    -not $singleThreadedOutcomeGate.Contains('.conclusion')
)
foreach ($key in @('editmode', 'playmode', 'standalone')) {
    $upper = $key.ToUpperInvariant()
    foreach ($phase in @('RUN', 'VERIFY', 'REDACT', 'UPLOAD')) {
        $singleThreadedModesAreComplete = (
            $singleThreadedModesAreComplete -and
            $singleThreadedOutcomeGate.Contains("$($upper)_${phase}: `${{ steps.$($phase.ToLowerInvariant())_$key.outcome }}")
        )
    }
}
if (-not $singleThreadedModesAreComplete) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::The SINGLE_THREADED job must group EditMode, PlayMode, and Standalone under one Unity version while sharing only the serial editor project; result verification, redaction, uploads, and the final outcome gate remain distinct.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked SINGLE_THREADED EditMode and PlayMode share a scoped editor project while Standalone and all mode outcomes remain separate.'
}

$matrixConfigAssemblyDiscoveryIsCentralized = (
    $jobTexts.ContainsKey('matrix-config') -and
    $jobTexts['matrix-config'].Contains('- name: Setup Node.js for assembly discovery') -and
    $jobTexts['matrix-config'].Contains('- name: Resolve Unity test assembly lists') -and
    $jobTexts['matrix-config'].Contains('require("./scripts/unity/lib/asmdef-discovery.js")') -and
    $jobTexts['matrix-config'].Contains('editmode_integrations') -and
    $jobTexts['matrix-config'].Contains('playmode_integrations') -and
    $jobTexts['matrix-config'].Contains('standalone_integrations') -and
    $jobTexts['matrix-config'].Contains('editmode_core: { target: "editmode", editorOnly: true }') -and
    $jobTexts['matrix-config'].Contains('playmode_core') -and
    $jobTexts['matrix-config'].Contains('standalone_core: { target: "standalone", runtimeOnly: true }') -and
    $workflowContent.Contains('editmode-integration-assemblies: ${{ steps.assemblies.outputs.editmode_integrations }}') -and
    $workflowContent.Contains('playmode-integration-assemblies: ${{ steps.assemblies.outputs.playmode_integrations }}') -and
    $workflowContent.Contains('standalone-integration-assemblies: ${{ steps.assemblies.outputs.standalone_integrations }}') -and
    $workflowContent.Contains('editmode-core-assemblies: ${{ steps.assemblies.outputs.editmode_core }}') -and
    $workflowContent.Contains('playmode-core-assemblies: ${{ steps.assemblies.outputs.playmode_core }}') -and
    $workflowContent.Contains('standalone-core-assemblies: ${{ steps.assemblies.outputs.standalone_core }}') -and
    $workflowContent.Contains('integration-assembly-profiles: ${{ steps.assemblies.outputs.integration_profiles }}') -and
    $workflowContent.Contains('core-assembly-profiles: ${{ steps.assemblies.outputs.core_profiles }}') -and
    $workflowContent.Contains('test-modes: ${{ steps.resolve.outputs.test-modes }}') -and
    $workflowContent.Contains('unity-versions: ${{ steps.resolve.outputs.unity-versions }}') -and
    $matrixVersionsAreStaticText -and
    $matrixVersionsMatchCanonicalSource -and
    $unityTestsMatrixJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.editmode-integration-assemblies }}') -and
    $unityTestsMatrixJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.playmode-integration-assemblies }}') -and
    $unityTestsMatrixJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.standalone-integration-assemblies }}') -and
    $unityTestsSingleThreadedJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.editmode-core-assemblies }}') -and
    $unityTestsSingleThreadedJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.playmode-core-assemblies }}') -and
    $unityTestsSingleThreadedJob.Contains('UH_TEST_ASSEMBLIES: ${{ needs.matrix-config.outputs.standalone-core-assemblies }}') -and
    (Test-JobInstallsOnlyRequiredNode -JobText $unityTestsMatrixJob) -and
    (Test-JobInstallsOnlyRequiredNode -JobText $unityTestsSingleThreadedJob) -and
    (Test-JobInstallsOnlyRequiredNode -JobText $measurementsJob) -and
    -not $unityTestsMatrixJob.Contains('./.github/actions/compute-unity-assemblies') -and
    -not $unityTestsSingleThreadedJob.Contains('./.github/actions/compute-unity-assemblies')
)
if (-not $matrixConfigAssemblyDiscoveryIsCentralized) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Compute integration and core assembly profiles once in hosted matrix-config, bind those outputs into the reviewed version-grouped Unity jobs, and restrict self-hosted Node setup to release package staging, acceptance and build diagnostics."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity test assembly discovery is centralized on the hosted matrix job."
}

# Each version job can execute standalone coverage, so its editor gate verifies
# the IL2CPP player module before any selected mode starts.
$trustedEditorMatrixProfile = 'StandaloneWindowsIl2Cpp'
$unityWorkflowsUseCentralEditorAuthority = (
    -not $jobTexts.ContainsKey('runner-maintenance') -and
    -not $benchmarksJobTexts.ContainsKey('runner-maintenance') -and
    $runnerBootstrapContent -match '(?m)^\s+UNITY_EDITOR_INSTALL_ROOT:\s+\$\{\{ runner\.tool_cache \}\}\\u6-v3\s*$' -and
    (Test-UnityJobUsesCentralEditorGate -JobText $unityTestsMatrixJob -ProvisioningProfile $trustedEditorMatrixProfile) -and
    (Test-UnityJobUsesCentralEditorGate -JobText $unityTestsSingleThreadedJob -ProvisioningProfile $trustedEditorMatrixProfile) -and
    (Test-UnityJobUsesCentralEditorGate -JobText $measurementsJob -ProvisioningProfile $trustedEditorMatrixProfile) -and
    (Test-UnityJobUsesCentralEditorGate -JobText $benchmarksMatrixJob -ProvisioningProfile 'EditorOnly' -UnityVersion '"6000.6.0f1"')
)
if (-not $unityWorkflowsUseCentralEditorAuthority) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Every Windows licensed job must run the exact central ensure-unity-editor action first, or immediately after the immutable current-head guard, with a ten-minute fail-closed health check under the runner tool cache. The version-grouped default job must pass StandaloneWindowsIl2Cpp because it owns all selected modes; EditorOnly jobs must remain literal. CI must not maintain or provision editors, the Unity command must consume the action's bound editor-path output, and the operator bootstrap must provision the same runner.tool_cache\\u6-v3 root. Keep .github/workflows/unity-benchmarks.yml in sync."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Windows Unity workflows use the central editor authority before repository-controlled code."
}

$timeoutEventsPreserveReason = (
    $ensureEditorContent.Contains('reason         = $Reason') -and
    $ensureEditorContent.Contains('stallSeconds   = $StallSeconds') -and
    $ensureEditorContent.Contains("'no-output-stall'") -and
    $ensureEditorContent.Contains("-Reason `$timeoutReason -StallSeconds `$eventStallSeconds")
)
if (-not $timeoutEventsPreserveReason) {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor timeout events must record whether the wrapper killed the Unity CLI for wall-clock timeout or no-output heartbeat stall, including the stall threshold for stall kills."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked ensure-editor timeout events preserve timeout reason."
}

$quarantineMoveUsesDedicatedRetryBudget = (
    $ensureEditorContent.Contains('function Get-EnsureEditorQuarantineMoveRetryAttempts') -and
    $ensureEditorContent.Contains('UH_ENSURE_EDITOR_QUARANTINE_MOVE_RETRY_ATTEMPTS') -and
    $ensureEditorContent.Contains('$quarantineMoveAttempts = Get-EnsureEditorQuarantineMoveRetryAttempts') -and
    $ensureEditorContent.Contains('Invoke-WithRetry -MaxAttempts $quarantineMoveAttempts')
)
if (-not $quarantineMoveUsesDedicatedRetryBudget) {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor quarantine moves must use a dedicated retry-attempt budget so delayed Unity uninstaller/indexer/antivirus handles do not exhaust the old hardcoded three-attempt window."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked ensure-editor quarantine moves use the dedicated retry budget."
}

$installAtomicFunctionAst = Get-FunctionAstByName -Ast $ensureEditorAst -Name 'Install-UnityEditorModulesViaAtomicReinstall'
$ensureModulesFunctionAst = Get-FunctionAstByName -Ast $ensureEditorAst -Name 'Ensure-UnityCiModules'
$installAtomicCommands = if ($installAtomicFunctionAst) {
    Get-FunctionCommandNames -FunctionAst $installAtomicFunctionAst
} else {
    @()
}
$ensureModulesCommands = if ($ensureModulesFunctionAst) {
    Get-FunctionCommandNames -FunctionAst $ensureModulesFunctionAst
} else {
    @()
}
$atomicInPlaceInstallIndex = Get-CommandIndex `
    -Commands $installAtomicCommands `
    -Name 'Install-UnityEditorWithCiModules'
$alternateRootFallbackIndex = Get-CommandIndex `
    -Commands $installAtomicCommands `
    -Name 'Install-UnityEditorWithCiModulesInAlternateRoot' `
    -StartIndex ($atomicInPlaceInstallIndex + 1)
$quarantineFallbackIndex = Get-CommandIndex `
    -Commands $installAtomicCommands `
    -Name 'Repair-UnityEditorWithCiModules' `
    -StartIndex ($alternateRootFallbackIndex + 1)
$alternateEditorReuseIndex = Get-CommandIndex `
    -Commands $ensureModulesCommands `
    -Name 'Find-UnityCiAlternateEditorWithCiModules'
$moduleManageabilityProbeIndex = Get-CommandIndex `
    -Commands $ensureModulesCommands `
    -Name 'Test-UnityEditorModuleManageable'
$atomicRouteIndex = Get-CommandIndex `
    -Commands $ensureModulesCommands `
    -Name 'Install-UnityEditorModulesViaAtomicReinstall' `
    -StartIndex ($moduleManageabilityProbeIndex + 1)
$coreModuleRepairIndex = Get-CommandIndex `
    -Commands $ensureModulesCommands `
    -Name 'Repair-UnityEditorWithCiModules'
$ensureEditorPrefersAtomicModuleRepair = (
    $installAtomicFunctionAst -and
    $ensureModulesFunctionAst -and
    $alternateEditorReuseIndex -ge 0 -and
    $moduleManageabilityProbeIndex -ge 0 -and
    $alternateEditorReuseIndex -lt $moduleManageabilityProbeIndex -and
    $atomicRouteIndex -gt $moduleManageabilityProbeIndex -and
    ($coreModuleRepairIndex -lt 0 -or $coreModuleRepairIndex -gt $atomicRouteIndex) -and
    $atomicInPlaceInstallIndex -ge 0 -and
    $alternateRootFallbackIndex -gt $atomicInPlaceInstallIndex -and
    $quarantineFallbackIndex -gt $alternateRootFallbackIndex
)
if (-not $ensureEditorPrefersAtomicModuleRepair) {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::When an existing Unity editor is missing required CI modules and Unity CLI reports it is not module-manageable, ensure-editor.ps1 must first reuse a healthy alternate-root CI editor if present, then try the atomic in-place 'install -m' repair, then try an alternate-root atomic install, and only then fall back to quarantine. This avoids making a locked editor directory a hard prerequisite for 6000.5 standalone runners."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked ensure-editor prefers healthy alternate-root reuse and alternate-root atomic repair before quarantine fallback."
}

$nativeStartupFunctionAst = Get-FunctionAstByName -Ast $ensureEditorAst -Name 'Ensure-UnityNativeStartupHealthy'
$nativeStartupCommands = if ($nativeStartupFunctionAst) {
    Get-FunctionCommandNames -FunctionAst $nativeStartupFunctionAst
} else {
    @()
}
$nativeStartupRepairIndex = Get-CommandIndex `
    -Commands $nativeStartupCommands `
    -Name 'Repair-UnityEditorWithCiModules'
$nativeStartupPinnedFailureIndex = Get-CommandIndex `
    -Commands $nativeStartupCommands `
    -Name 'Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor' `
    -StartIndex ($nativeStartupRepairIndex + 1)
$nativeStartupAlternateRootIndex = Get-CommandIndex `
    -Commands $nativeStartupCommands `
    -Name 'Install-UnityEditorWithCiModulesInAlternateRoot' `
    -StartIndex ($nativeStartupPinnedFailureIndex + 1)
if (
    -not $nativeStartupFunctionAst -or
    $nativeStartupRepairIndex -lt 0 -or
    $nativeStartupPinnedFailureIndex -le $nativeStartupRepairIndex -or
    $nativeStartupAlternateRootIndex -le $nativeStartupPinnedFailureIndex
) {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Native-startup repair must fall back to an alternate CI-managed install root when quarantine/reinstall is blocked by a handle on the existing editor tree."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked native-startup repair uses alternate-root fallback for an existing-editor-pinned quarantine failure."
}

$detectOnly = $true
. $windowsRunnerMaintenancePath
if (-not $detectOnly) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Dot-sourcing maintain-windows-runner.ps1 must not clobber a caller `$detectOnly variable."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked maintenance script dot-source does not clobber caller detect-only variable."
}

$detectOnlyOutput = & pwsh -NoProfile -File $windowsRunnerMaintenancePath -UnityVersions '2022.3.45f1' -DetectOnly 2>&1
$detectOnlyExitCode = $LASTEXITCODE
if ($detectOnlyExitCode -ne 2) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Detect-only maintenance on a non-Windows host must exit 2 before remediation. Exit $detectOnlyExitCode. Output: $($detectOnlyOutput -join ' ')"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked maintenance detect-only execution returns missing-prerequisite code 2 without remediation."
}

$bootstrapEnvDiagnostics = ''
$bootstrapEnvOutput = @()
$bootstrapEnvExitCode = 1
$oldDisableAutoBootstrap = $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP
try {
    $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = '1'
    $bootstrapEnvDiagnostics = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-bootstrap-env-$PID-$(Get-Random)"
    $bootstrapEnvOutput = & pwsh -NoProfile -File $windowsRunnerBootstrapPath -DiagnosticsRoot $bootstrapEnvDiagnostics 2>&1
    $bootstrapEnvExitCode = $LASTEXITCODE
} finally {
    if ($oldDisableAutoBootstrap) {
        $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = $oldDisableAutoBootstrap
    } else {
        Remove-Item Env:\UH_RUNNER_DISABLE_AUTO_BOOTSTRAP -ErrorAction SilentlyContinue
    }
    if ($bootstrapEnvDiagnostics -and (Test-Path -LiteralPath $bootstrapEnvDiagnostics -PathType Container)) {
        Remove-Item -LiteralPath $bootstrapEnvDiagnostics -Recurse -Force -ErrorAction SilentlyContinue
    }
}
$bootstrapEnvOutputText = $bootstrapEnvOutput -join ' '
if (
    $bootstrapEnvExitCode -notin @(0, 2) -or
    $bootstrapEnvOutputText -notmatch 'UH_RUNNER_DISABLE_AUTO_BOOTSTRAP=1 -> forcing DetectOnly'
) {
    Write-Host "::error file=scripts/unity/bootstrap-windows-runner.ps1::UH_RUNNER_DISABLE_AUTO_BOOTSTRAP=1 must force direct bootstrap script execution into detect-only mode. Healthy hosts return 0 and hosts missing prerequisites return 2. Exit $bootstrapEnvExitCode. Output: $bootstrapEnvOutputText"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked direct bootstrap honors UH_RUNNER_DISABLE_AUTO_BOOTSTRAP=1."
}

$healthyBootstrapDetectOnlyScriptPath = ''
$healthyBootstrapDetectOnlyOutput = @()
$healthyBootstrapDetectOnlyExitCode = 1
$oldDisableAutoBootstrap = $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP
try {
    $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = '1'
    $healthyBootstrapDetectOnlyScriptPath = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-healthy-bootstrap-detect-only-$PID-$(Get-Random).ps1"
    @"
Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'
. '$($windowsRunnerBootstrapPath.Replace("'", "''"))'

function Get-WindowsRunnerPrerequisiteStatus {
    return @(
        [pscustomobject]@{
            Name        = 'Windows host'
            Present     = `$true
            Remediation = 'Run this script on the self-hosted Windows Unity runner.'
        }
    )
}

function Add-RunnerDefenderExclusions {
    param([string]`$UnityInstallRoot)
    throw "Defender exclusions should not run in detect-only mode. Root=`$UnityInstallRoot"
}

`$code = Invoke-WindowsRunnerBootstrap -UnityInstallRoot 'C:\Unity\Editors' -DiagnosticsRoot ''
Write-Output "healthy detect-only code: `$code"
exit `$code
"@ | Set-Content -LiteralPath $healthyBootstrapDetectOnlyScriptPath -Encoding UTF8
    $healthyBootstrapDetectOnlyOutput = & pwsh -NoProfile -File $healthyBootstrapDetectOnlyScriptPath 2>&1
    $healthyBootstrapDetectOnlyExitCode = $LASTEXITCODE
} finally {
    if ($oldDisableAutoBootstrap) {
        $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = $oldDisableAutoBootstrap
    } else {
        Remove-Item Env:\UH_RUNNER_DISABLE_AUTO_BOOTSTRAP -ErrorAction SilentlyContinue
    }
    if ($healthyBootstrapDetectOnlyScriptPath -and (Test-Path -LiteralPath $healthyBootstrapDetectOnlyScriptPath -PathType Leaf)) {
        Remove-Item -LiteralPath $healthyBootstrapDetectOnlyScriptPath -Force -ErrorAction SilentlyContinue
    }
}
if ($healthyBootstrapDetectOnlyExitCode -ne 0 -or (($healthyBootstrapDetectOnlyOutput -join ' ') -notmatch 'healthy detect-only code: 0')) {
    Write-Host "::error file=scripts/unity/bootstrap-windows-runner.ps1::Detect-only bootstrap on a healthy host must return success without mutating Defender exclusions. Exit $healthyBootstrapDetectOnlyExitCode. Output: $($healthyBootstrapDetectOnlyOutput -join ' ')"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked healthy direct bootstrap detect-only avoids Defender mutation."
}

$windowsAppsPwshProbeScriptPath = ''
$windowsAppsPwshProbeOutput = @()
$windowsAppsPwshProbeExitCode = 1
try {
    $windowsAppsPwshProbeScriptPath = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-windowsapps-pwsh-$PID-$(Get-Random).ps1"
    @"
Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'
. '$($windowsRunnerBootstrapPath.Replace("'", "''"))'

`$script:ProgramFilesRoot = Join-Path ([System.IO.Path]::GetTempPath()) 'ProgramFiles'
`$script:LocalAppDataRoot = Join-Path ([System.IO.Path]::GetTempPath()) 'Users/runneradmin/AppData/Local'
`$env:LOCALAPPDATA = `$script:LocalAppDataRoot
`$env:ProgramFiles = `$script:ProgramFilesRoot
`$script:CommandSource = Join-Path `$script:LocalAppDataRoot 'Microsoft/WindowsApps/pwsh.exe'
`$script:ExistingPaths = @(`$script:CommandSource)

function Get-Command {
    param(
        [string]`$Name,
        [object]`$ErrorAction
    )
    if (`$Name -eq 'pwsh') {
        return [pscustomobject]@{ Source = `$script:CommandSource }
    }

    return `$null
}

function Test-Path {
    param(
        [string]`$LiteralPath,
        [object]`$PathType,
        [object]`$ErrorAction
    )
    `$normalizedLiteralPath = `$LiteralPath.Replace('/', '\')
    `$normalizedExistingPaths = @(`$script:ExistingPaths | ForEach-Object { `$_.Replace('/', '\') })
    return `$normalizedExistingPaths -contains `$normalizedLiteralPath
}

if (Test-RunnerPowerShell7Present) {
    Write-Host 'WindowsApps pwsh alias was incorrectly treated as PowerShell 7.'
    exit 7
}

`$programFilesPwshPath = Join-Path `$env:ProgramFiles 'PowerShell\7\pwsh.exe'
`$script:ExistingPaths = @(`$programFilesPwshPath)
if (-not (Test-RunnerPowerShell7Present)) {
    Write-Host 'Real Program Files PowerShell 7 install was not detected after ignoring WindowsApps alias.'
    exit 8
}
"@ | Set-Content -LiteralPath $windowsAppsPwshProbeScriptPath -Encoding UTF8
    $windowsAppsPwshProbeOutput = & pwsh -NoProfile -File $windowsAppsPwshProbeScriptPath 2>&1
    $windowsAppsPwshProbeExitCode = $LASTEXITCODE
} finally {
    if ($windowsAppsPwshProbeScriptPath -and (Test-Path -LiteralPath $windowsAppsPwshProbeScriptPath -PathType Leaf)) {
        Remove-Item -LiteralPath $windowsAppsPwshProbeScriptPath -Force -ErrorAction SilentlyContinue
    }
}
if ($windowsAppsPwshProbeExitCode -ne 0) {
    Write-Host "::error file=scripts/unity/bootstrap-windows-runner.ps1::Windows runner bootstrap must ignore the WindowsApps pwsh.exe app execution alias and keep searching for a real PowerShell 7 install. Exit $windowsAppsPwshProbeExitCode. Output: $($windowsAppsPwshProbeOutput -join ' ')"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Windows runner bootstrap ignores WindowsApps pwsh alias."
}

$workflowShapeScriptPath = ''
$workflowShapeOutput = @()
$workflowShapeExitCode = 1
try {
    $workflowShapeScriptPath = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-workflow-shape-$PID-$(Get-Random).ps1"
    @"
`$script = '$($windowsRunnerMaintenancePath.Replace("'", "''"))'
`$maintenanceArgs = @{
    UnityVersions = @('2022.3.45f1')
    ProvisioningProfile = 'StandaloneWindowsIl2Cpp'
    InstallRoot = 'C:\Unity\Editors'
    DiagnosticsRoot = ''
    DetectOnly = `$true
}
. `$script
`$code = Invoke-WindowsRunnerMaintenance @maintenanceArgs
Write-Output "after-maintenance:`$code"
exit `$code
"@ | Set-Content -LiteralPath $workflowShapeScriptPath -Encoding UTF8
    $workflowShapeOutput = & pwsh -NoProfile -File $workflowShapeScriptPath 2>&1
    $workflowShapeExitCode = $LASTEXITCODE
} finally {
    if ($workflowShapeScriptPath -and (Test-Path -LiteralPath $workflowShapeScriptPath -PathType Leaf)) {
        Remove-Item -LiteralPath $workflowShapeScriptPath -Force -ErrorAction SilentlyContinue
    }
}
if ($workflowShapeExitCode -ne 2 -or (($workflowShapeOutput -join ' ') -notmatch 'after-maintenance:2')) {
    Write-Host "::error file=.github/workflows/runner-bootstrap.yml::Workflow-style hashtable splatting into maintain-windows-runner.ps1 must bind named parameters, return detect-only exit 2 on a non-Windows host, and continue after Invoke-WindowsRunnerMaintenance for cleanup/summary code. Exit $workflowShapeExitCode. Output: $($workflowShapeOutput -join ' ')"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked workflow-style maintenance function invocation binds named parameters and returns control."
}

$ensureEditorShapeRoot = ''
$ensureEditorShapeOutput = @()
$ensureEditorShapeExitCode = 1
$hostOnlyShapeOutput = @()
$hostOnlyShapeExitCode = 1
$skipHostShapeOutput = @()
$skipHostShapeExitCode = 1
try {
    $ensureEditorShapeRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-ensure-shape-$PID-$(Get-Random)"
    New-Item -ItemType Directory -Force -Path $ensureEditorShapeRoot | Out-Null
    Copy-Item -LiteralPath $windowsRunnerMaintenancePath -Destination (Join-Path $ensureEditorShapeRoot 'maintain-windows-runner.ps1') -Force
    @"
function Invoke-WindowsRunnerBootstrap {
    param(
        [switch]`$DetectOnly,
        [string]`$UnityInstallRoot,
        [string]`$DiagnosticsRoot
    )

    return 0
}
"@ | Set-Content -LiteralPath (Join-Path $ensureEditorShapeRoot 'bootstrap-windows-runner.ps1') -Encoding UTF8
    @"
[CmdletBinding()]
param(
    [Parameter(Mandatory = `$true)]
    [ValidatePattern('^\d+\.\d+\.\d+f\d+`$')]
    [string]`$UnityVersion,

    [string]`$InstallRoot,
    [string]`$DiagnosticsPath,
    [switch]`$CiManagedOnly,

    [ValidateSet('EditorOnly', 'StandaloneWindowsIl2Cpp', 'Android', 'Full')]
    [string]`$ProvisioningProfile = 'Full',

    [switch]`$RequireHealthyExisting
)

Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'

if (`$UnityVersion -ne '2022.3.45f1') { throw "Bad UnityVersion: `$UnityVersion" }
if (`$InstallRoot -ne 'C:\Unity\Editors') { throw "Bad InstallRoot: `$InstallRoot" }
if (`$ProvisioningProfile -ne 'StandaloneWindowsIl2Cpp') { throw "Bad ProvisioningProfile: `$ProvisioningProfile" }
if (-not `$CiManagedOnly) { throw 'CiManagedOnly was not bound.' }
if (-not `$RequireHealthyExisting) { throw 'RequireHealthyExisting was not bound.' }
if (`$DiagnosticsPath -notmatch 'unity-2022\.3\.45f1`$') { throw "Bad DiagnosticsPath: `$DiagnosticsPath" }

Write-Output "fake ensure-editor ok: `$UnityVersion"
"@ | Set-Content -LiteralPath (Join-Path $ensureEditorShapeRoot 'ensure-editor.ps1') -Encoding UTF8

    $ensureEditorShapeDiagnostics = Join-Path $ensureEditorShapeRoot 'diagnostics'
    $ensureEditorShapeOutput = & pwsh -NoProfile -File (Join-Path $ensureEditorShapeRoot 'maintain-windows-runner.ps1') `
        -UnityVersions '2022.3.45f1' `
        -ProvisioningProfile 'StandaloneWindowsIl2Cpp' `
        -InstallRoot 'C:\Unity\Editors' `
        -DetectOnly `
        -DiagnosticsRoot $ensureEditorShapeDiagnostics 2>&1
    $ensureEditorShapeExitCode = $LASTEXITCODE

    $hostOnlyShapeOutput = & pwsh -NoProfile -File (Join-Path $ensureEditorShapeRoot 'maintain-windows-runner.ps1') `
        -HostOnly `
        -DiagnosticsRoot $ensureEditorShapeDiagnostics 2>&1
    $hostOnlyShapeExitCode = $LASTEXITCODE

    $skipHostShapeOutput = & pwsh -NoProfile -File (Join-Path $ensureEditorShapeRoot 'maintain-windows-runner.ps1') `
        -UnityVersions '2022.3.45f1' `
        -ProvisioningProfile 'StandaloneWindowsIl2Cpp' `
        -InstallRoot 'C:\Unity\Editors' `
        -DetectOnly `
        -SkipHostBootstrap `
        -DiagnosticsRoot $ensureEditorShapeDiagnostics 2>&1
    $skipHostShapeExitCode = $LASTEXITCODE
} finally {
    if ($ensureEditorShapeRoot -and (Test-Path -LiteralPath $ensureEditorShapeRoot -PathType Container)) {
        Remove-Item -LiteralPath $ensureEditorShapeRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
if (
    $ensureEditorShapeExitCode -ne 0 -or
    (($ensureEditorShapeOutput -join ' ') -notmatch 'fake ensure-editor ok: 2022\.3\.45f1') -or
    $hostOnlyShapeExitCode -ne 0 -or
    (($hostOnlyShapeOutput -join ' ') -notmatch 'Windows host prerequisites are ready') -or
    (($hostOnlyShapeOutput -join ' ') -match 'fake ensure-editor') -or
    $skipHostShapeExitCode -ne 0 -or
    (($skipHostShapeOutput -join ' ') -notmatch 'fake ensure-editor ok: 2022\.3\.45f1') -or
    (($skipHostShapeOutput -join ' ') -match '\[bootstrap\]')
) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Runner maintenance must pass named parameters to ensure-editor.ps1 so Windows PowerShell 5.1 does not bind '-UnityVersion' as the UnityVersion value. Exit $ensureEditorShapeExitCode. Output: $($ensureEditorShapeOutput -join ' ')"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked maintenance passes named parameters and separates host-only from editor-only work."
}

$installRootResolverAst = Get-FunctionAstByName -Ast $windowsRunnerMaintenanceAst -Name 'Resolve-RunnerMaintenanceInstallRoot'
if (-not $installRootResolverAst) {
    Write-Host '::error file=scripts/unity/maintain-windows-runner.ps1::Runner maintenance must define Resolve-RunnerMaintenanceInstallRoot.'
    $failed = $true
} else {
    Invoke-Expression "function script:Resolve-RunnerMaintenanceInstallRoot $($installRootResolverAst.Body.Extent.Text)"
    $resolverOldToolCache = $env:RUNNER_TOOL_CACHE
    $resolverOldToolsDirectory = $env:RUNNER_TOOLSDIRECTORY
    $resolverOldAgentToolsDirectory = $env:AGENT_TOOLSDIRECTORY
    $resolverOldFallbackToolCache = $env:UH_RUNNER_TOOL_CACHE
    $resolverOldOverride = $env:UNITY_EDITOR_INSTALL_ROOT
    $runnerEnvironmentRoot = ''
    try {
        Remove-Item Env:\RUNNER_TOOL_CACHE -ErrorAction SilentlyContinue
        Remove-Item Env:\RUNNER_TOOLSDIRECTORY -ErrorAction SilentlyContinue
        Remove-Item Env:\AGENT_TOOLSDIRECTORY -ErrorAction SilentlyContinue
        Remove-Item Env:\UH_RUNNER_TOOL_CACHE -ErrorAction SilentlyContinue
        Remove-Item Env:\UNITY_EDITOR_INSTALL_ROOT -ErrorAction SilentlyContinue
        $checkoutRoot = Resolve-RunnerMaintenanceInstallRoot -InstallRoot '' -RepoRoot 'E:\actions-runner\_work\unity-helpers\unity-helpers'
        $runnerEnvironmentRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-environment-$PID-$(Get-Random)"
        $runnerEnvironmentCheckout = Join-Path $runnerEnvironmentRoot '_work/unity-helpers/unity-helpers'
        $runnerEnvironmentToolCache = Join-Path $runnerEnvironmentRoot '_tool'
        New-Item -ItemType Directory -Force -Path $runnerEnvironmentCheckout | Out-Null
        Set-Content -LiteralPath (Join-Path $runnerEnvironmentRoot '.env') -Value "RUNNER_TOOL_CACHE=$runnerEnvironmentToolCache"
        $runnerEnvironmentResolvedRoot = Resolve-RunnerMaintenanceInstallRoot -InstallRoot '' -RepoRoot $runnerEnvironmentCheckout
        $runnerEnvironmentExpectedRoot = Join-Path $runnerEnvironmentToolCache 'u6-v3'
        $sameDriveRoot = Resolve-RunnerMaintenanceInstallRoot -InstallRoot '' -RepoRoot 'F:\src\unity-helpers'
        $env:UNITY_EDITOR_INSTALL_ROOT = 'G:\operator\editors'
        $overrideRoot = Resolve-RunnerMaintenanceInstallRoot -InstallRoot '' -RepoRoot 'F:\src\unity-helpers'
        $explicitRoot = Resolve-RunnerMaintenanceInstallRoot -InstallRoot 'H:\explicit\editors' -RepoRoot 'F:\src\unity-helpers'
        if (
            $checkoutRoot -ne 'E:\actions-runner\_work\_tool\u6-v3' -or
            $runnerEnvironmentResolvedRoot -ne $runnerEnvironmentExpectedRoot -or
            $sameDriveRoot -ne 'F:\Unity\Editors' -or
            $overrideRoot -ne 'G:\operator\editors' -or
            $explicitRoot -ne 'H:\explicit\editors'
        ) {
            Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Install-root resolution must prefer explicit/operator roots, honor the runner's service .env tool-cache override, use the Actions default for _work checkouts, and otherwise stay on the checkout drive. Checkout=$checkoutRoot RunnerEnvironment=$runnerEnvironmentResolvedRoot SameDrive=$sameDriveRoot Override=$overrideRoot Explicit=$explicitRoot"
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info 'Checked runner maintenance keeps Unity on the Actions runner drive with deterministic override precedence.'
        }
    } finally {
        if ($resolverOldToolCache) { $env:RUNNER_TOOL_CACHE = $resolverOldToolCache } else { Remove-Item Env:\RUNNER_TOOL_CACHE -ErrorAction SilentlyContinue }
        if ($resolverOldToolsDirectory) { $env:RUNNER_TOOLSDIRECTORY = $resolverOldToolsDirectory } else { Remove-Item Env:\RUNNER_TOOLSDIRECTORY -ErrorAction SilentlyContinue }
        if ($resolverOldAgentToolsDirectory) { $env:AGENT_TOOLSDIRECTORY = $resolverOldAgentToolsDirectory } else { Remove-Item Env:\AGENT_TOOLSDIRECTORY -ErrorAction SilentlyContinue }
        if ($resolverOldFallbackToolCache) { $env:UH_RUNNER_TOOL_CACHE = $resolverOldFallbackToolCache } else { Remove-Item Env:\UH_RUNNER_TOOL_CACHE -ErrorAction SilentlyContinue }
        if ($resolverOldOverride) { $env:UNITY_EDITOR_INSTALL_ROOT = $resolverOldOverride } else { Remove-Item Env:\UNITY_EDITOR_INSTALL_ROOT -ErrorAction SilentlyContinue }
        if ($runnerEnvironmentRoot) { Remove-Item -LiteralPath $runnerEnvironmentRoot -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

$manualDefaultsRoot = ''
$manualDefaultsOutput = @()
$manualDefaultsExitCode = 1
$oldDisableAutoBootstrap = $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP
$oldRunnerToolCache = $env:RUNNER_TOOL_CACHE
$oldUnityEditorInstallRoot = $env:UNITY_EDITOR_INSTALL_ROOT
try {
    $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = '1'
    $env:RUNNER_TOOL_CACHE = 'D:\actions-runner\_tool'
    Remove-Item Env:\UNITY_EDITOR_INSTALL_ROOT -ErrorAction SilentlyContinue
    $manualDefaultsRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-manual-defaults-$PID-$(Get-Random)"
    $manualScriptsRoot = Join-Path $manualDefaultsRoot 'scripts/unity'
    $manualGithubRoot = Join-Path $manualDefaultsRoot '.github'
    New-Item -ItemType Directory -Force -Path $manualScriptsRoot | Out-Null
    New-Item -ItemType Directory -Force -Path $manualGithubRoot | Out-Null
    Copy-Item -LiteralPath $windowsRunnerMaintenancePath -Destination (Join-Path $manualScriptsRoot 'maintain-windows-runner.ps1') -Force
    @'
function Invoke-WindowsRunnerBootstrap {
    param(
        [switch]$DetectOnly,
        [string]$UnityInstallRoot,
        [string]$DiagnosticsRoot
    )

    if (-not $DetectOnly) {
        throw 'UH_RUNNER_DISABLE_AUTO_BOOTSTRAP was not forwarded to bootstrap.'
    }
    if ([string]::IsNullOrWhiteSpace($DiagnosticsRoot)) {
        throw 'Manual maintenance did not pass a default DiagnosticsRoot to bootstrap.'
    }
    if ($DiagnosticsRoot -notmatch '\.artifacts[\\/]+runner-bootstrap$') {
        throw "Unexpected bootstrap DiagnosticsRoot: $DiagnosticsRoot"
    }

    Write-Output "fake bootstrap ok: detect=$([bool]$DetectOnly) diagnostics=$DiagnosticsRoot root=$UnityInstallRoot"
    return 0
}
'@ | Set-Content -LiteralPath (Join-Path $manualScriptsRoot 'bootstrap-windows-runner.ps1') -Encoding UTF8
    @'
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+f\d+$')]
    [string]$UnityVersion,

    [string]$InstallRoot,
    [string]$DiagnosticsPath,
    [switch]$CiManagedOnly,

    [ValidateSet('EditorOnly', 'StandaloneWindowsIl2Cpp', 'Android', 'Full')]
    [string]$ProvisioningProfile = 'Full',

    [switch]$RequireHealthyExisting
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($UnityVersion -notin @('2021.3.45f1', '6000.5.2f1', '6000.6.7f1')) {
    throw "Bad UnityVersion: $UnityVersion"
}
if ($InstallRoot -ne 'D:\actions-runner\_tool\u6-v3') {
    throw "Bad InstallRoot: $InstallRoot"
}
if ($ProvisioningProfile -ne 'Full') {
    throw "Bad ProvisioningProfile: $ProvisioningProfile"
}
if (-not $CiManagedOnly) {
    throw 'CiManagedOnly was not bound.'
}
if (-not $RequireHealthyExisting) {
    throw 'UH_RUNNER_DISABLE_AUTO_BOOTSTRAP did not force RequireHealthyExisting.'
}
if ($DiagnosticsPath -notmatch '\.artifacts[\\/]+runner-bootstrap[\\/]+unity-\d+\.\d+\.\d+f\d+$') {
    throw "Bad DiagnosticsPath: $DiagnosticsPath"
}

Write-Output "fake ensure-editor ok: $UnityVersion diagnostics=$DiagnosticsPath"
'@ | Set-Content -LiteralPath (Join-Path $manualScriptsRoot 'ensure-editor.ps1') -Encoding UTF8
    @'
{
  "all": [
    "2021.3.45f1",
    "6000.5.2f1"
  ],
  "maintenance": ["6000.6.7f1"]
}
'@ | Set-Content -LiteralPath (Join-Path $manualGithubRoot 'unity-versions.json') -Encoding UTF8

    $manualDefaultsOutput = & pwsh -NoProfile -File (Join-Path $manualScriptsRoot 'maintain-windows-runner.ps1') 2>&1
    $manualDefaultsExitCode = $LASTEXITCODE
} finally {
    if ($oldDisableAutoBootstrap) {
        $env:UH_RUNNER_DISABLE_AUTO_BOOTSTRAP = $oldDisableAutoBootstrap
    } else {
        Remove-Item Env:\UH_RUNNER_DISABLE_AUTO_BOOTSTRAP -ErrorAction SilentlyContinue
    }
    if ($oldRunnerToolCache) {
        $env:RUNNER_TOOL_CACHE = $oldRunnerToolCache
    } else {
        Remove-Item Env:\RUNNER_TOOL_CACHE -ErrorAction SilentlyContinue
    }
    if ($oldUnityEditorInstallRoot) {
        $env:UNITY_EDITOR_INSTALL_ROOT = $oldUnityEditorInstallRoot
    } else {
        Remove-Item Env:\UNITY_EDITOR_INSTALL_ROOT -ErrorAction SilentlyContinue
    }
    if ($manualDefaultsRoot -and (Test-Path -LiteralPath $manualDefaultsRoot -PathType Container)) {
        Remove-Item -LiteralPath $manualDefaultsRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
$manualDefaultsText = $manualDefaultsOutput -join ' '
if (
    $manualDefaultsExitCode -ne 0 -or
    $manualDefaultsText -notmatch 'Unity versions from \.github[\\/]unity-versions\.json: 2021\.3\.45f1, 6000\.5\.2f1' -or
    $manualDefaultsText -notmatch 'fake bootstrap ok: detect=True' -or
    $manualDefaultsText -notmatch 'fake ensure-editor ok: 2021\.3\.45f1' -or
    $manualDefaultsText -notmatch 'fake ensure-editor ok: 6000\.5\.2f1' -or
    $manualDefaultsText -notmatch 'fake ensure-editor ok: 6000\.6\.7f1'
) {
    Write-Host "::error file=scripts/unity/maintain-windows-runner.ps1::Direct manual maintenance must load .github/unity-versions.json by default, reuse the Actions runner tool cache, use a repo-local diagnostics root, and honor UH_RUNNER_DISABLE_AUTO_BOOTSTRAP=1 without requiring YAML-supplied arguments. Exit $manualDefaultsExitCode. Output: $manualDefaultsText"
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked direct manual maintenance defaults match workflow provisioning inputs."
}

$ensureEditorWatchdogImported = $false
try {
    Import-EnsureEditorWatchdogFunctions -ScriptPath $ensureEditorPath
    $script:UnityCliPath = (Get-Command pwsh).Source
    $ensureEditorWatchdogImported = $true
} catch {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Could not import ensure-editor watchdog functions for regression tests: $($_.Exception.Message)"
    $failed = $true
}

if ($ensureEditorWatchdogImported) {
    $oldUnityNonInteractive = $env:UNITY_NON_INTERACTIVE
    $oldUnityNoPager = $env:UNITY_NO_PAGER
    $oldUnityNoConsentPrompt = $env:UNITY_NO_CONSENT_PROMPT
    $oldUnityCliChannel = $env:UNITY_CLI_CHANNEL
    $oldUnityInstallRetries = $env:UNITY_INSTALL_RETRIES
    $oldUnityCliInstallStallSeconds = $env:UH_UNITY_CLI_INSTALL_STALL_SECONDS
    try {
        Remove-Item Env:\UNITY_NON_INTERACTIVE -ErrorAction SilentlyContinue
        Remove-Item Env:\UNITY_NO_PAGER -ErrorAction SilentlyContinue
        Remove-Item Env:\UNITY_NO_CONSENT_PROMPT -ErrorAction SilentlyContinue
        Remove-Item Env:\UNITY_CLI_CHANNEL -ErrorAction SilentlyContinue
        Remove-Item Env:\UNITY_INSTALL_RETRIES -ErrorAction SilentlyContinue
        Set-UnityCliAutomationEnvironment
        if (
            $env:UNITY_NON_INTERACTIVE -ne '1' -or
            $env:UNITY_NO_PAGER -ne '1' -or
            $env:UNITY_NO_CONSENT_PROMPT -ne '1' -or
            $env:UNITY_CLI_CHANNEL -ne 'beta' -or
            $env:UNITY_INSTALL_RETRIES -ne '5'
        ) {
            Write-Host '::error file=scripts/unity/ensure-editor.ps1::Unity CLI automation environment must disable every prompt and provide built-in download retries.'
            $failed = $true
        }

        $env:UNITY_INSTALL_RETRIES = '9'
        Set-UnityCliAutomationEnvironment
        if ($env:UNITY_INSTALL_RETRIES -ne '9') {
            Write-Host '::error file=scripts/unity/ensure-editor.ps1::Unity CLI automation setup must preserve an explicit operator retry count.'
            $failed = $true
        }

        $env:UH_UNITY_CLI_INSTALL_STALL_SECONDS = '47'
        if ((Get-UnityCliInstallStallSeconds) -ne 47) {
            Write-Host '::error file=scripts/unity/ensure-editor.ps1::The installer watchdog must honor UH_UNITY_CLI_INSTALL_STALL_SECONDS.'
            $failed = $true
        }
    } finally {
        foreach ($setting in @(
                @{ Name = 'UNITY_NON_INTERACTIVE'; Value = $oldUnityNonInteractive },
                @{ Name = 'UNITY_NO_PAGER'; Value = $oldUnityNoPager },
                @{ Name = 'UNITY_NO_CONSENT_PROMPT'; Value = $oldUnityNoConsentPrompt },
                @{ Name = 'UNITY_CLI_CHANNEL'; Value = $oldUnityCliChannel },
                @{ Name = 'UNITY_INSTALL_RETRIES'; Value = $oldUnityInstallRetries },
                @{ Name = 'UH_UNITY_CLI_INSTALL_STALL_SECONDS'; Value = $oldUnityCliInstallStallSeconds }
            )) {
            if ($null -eq $setting.Value) {
                Remove-Item "Env:\$($setting.Name)" -ErrorAction SilentlyContinue
            } else {
                Set-Item "Env:\$($setting.Name)" ([string]$setting.Value)
            }
        }
    }

    $originalCompatibilityCapture = ${function:Invoke-UnityCliCaptureWithTimeout}
    $originalCompatibilityRollback = ${function:Invoke-UnityCliWriterKindCompatibilityRollback}
    $oldCompatibilityDeadlineVariable = Get-Variable -Name ProvisioningDeadlineUtc -Scope Script -ErrorAction SilentlyContinue
    $oldCompatibilityDeadline = if ($oldCompatibilityDeadlineVariable) { $oldCompatibilityDeadlineVariable.Value } else { $null }
    try {
        $script:ProvisioningDeadlineUtc = [DateTime]::MaxValue
        $script:compatibilityCaptureCalls = 0
        $script:compatibilityRollbackCalls = 0
        function script:Invoke-UnityCliCaptureWithTimeout {
            param([string[]]$Arguments, [int]$TimeoutSeconds)
            $script:compatibilityCaptureCalls++
            if ($script:compatibilityCaptureCalls -eq 1) {
                return @{
                    Success = $false; ExitCode = 6
                    Output = @("SQLite Error 1: 'table installs has no column named writer_kind'.")
                    StallKilled = $false; TimedOutWallClock = $false
                }
            }
            return @{
                Success = $true; ExitCode = 0; Output = @('installed')
                StallKilled = $false; TimedOutWallClock = $false
            }
        }
        function script:Invoke-UnityCliWriterKindCompatibilityRollback {
            $script:compatibilityRollbackCalls++
            return $true
        }

        $compatibilityRecovered = Invoke-UnityCliCapture -Arguments @('install', '6000.6.0f1')
        if (
            -not $compatibilityRecovered.Success -or
            $script:compatibilityCaptureCalls -ne 2 -or
            $script:compatibilityRollbackCalls -ne 1
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::The beta.9 writer_kind regression must trigger one compatibility rollback and transparently retry the interrupted CLI command. CaptureCalls=$script:compatibilityCaptureCalls RollbackCalls=$script:compatibilityRollbackCalls Success=$($compatibilityRecovered.Success)."
            $failed = $true
        }

        $script:compatibilityCaptureCalls = 0
        $script:compatibilityRollbackCalls = 0
        function script:Invoke-UnityCliCaptureWithTimeout {
            param([string[]]$Arguments, [int]$TimeoutSeconds)
            $script:compatibilityCaptureCalls++
            return @{
                Success = $false; ExitCode = 6; Output = @('ordinary install failure')
                StallKilled = $false; TimedOutWallClock = $false
            }
        }
        $ordinaryFailure = Invoke-UnityCliCapture -Arguments @('install', '6000.6.0f1')
        if ($ordinaryFailure.Success -or $script:compatibilityCaptureCalls -ne 1 -or $script:compatibilityRollbackCalls -ne 0) {
            Write-Host '::error file=scripts/unity/ensure-editor.ps1::Compatibility rollback must be restricted to the exact beta.9 writer_kind database signature.'
            $failed = $true
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Unity CLI beta.9 compatibility recovery regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        ${function:Invoke-UnityCliCaptureWithTimeout} = $originalCompatibilityCapture
        ${function:Invoke-UnityCliWriterKindCompatibilityRollback} = $originalCompatibilityRollback
        if ($oldCompatibilityDeadlineVariable) {
            $script:ProvisioningDeadlineUtc = $oldCompatibilityDeadline
        } else {
            Remove-Variable -Name ProvisioningDeadlineUtc -Scope Script -ErrorAction SilentlyContinue
        }
        Remove-Variable -Name compatibilityCaptureCalls -Scope Script -ErrorAction SilentlyContinue
        Remove-Variable -Name compatibilityRollbackCalls -Scope Script -ErrorAction SilentlyContinue
    }

    $originalRollbackCapture = ${function:Invoke-UnityCliCaptureWithTimeout}
    $originalRollbackVersion = ${function:Get-UnityCliVersionText}
    $originalRollbackMarker = ${function:Get-UnityCliCompatibilityMarkerPath}
    $compatibilityMarkerFixture = Join-Path ([System.IO.Path]::GetTempPath()) "unity-cli-compat-$PID-$(Get-Random)"
    try {
        $script:rollbackApplied = $false
        $script:rollbackArguments = @()
        $script:UnityCliCompatibilityRollbackCompleted = $false
        $script:UnityCliUpdateCompleted = $false
        function script:Get-UnityCliVersionText {
            if ($script:rollbackApplied) { return '1.0.0-beta.8' }
            return '1.0.0-beta.9'
        }
        function script:Get-UnityCliCompatibilityMarkerPath { return $compatibilityMarkerFixture }
        function script:Invoke-UnityCliCaptureWithTimeout {
            param(
                [string[]]$Arguments,
                [int]$TimeoutSeconds,
                [string]$TimeoutKnob,
                [int]$StallSeconds,
                [string]$StallKnob
            )
            $script:rollbackArguments = @($Arguments)
            $script:rollbackApplied = $true
            return @{
                Success = $true; ExitCode = 0; Output = @('rolled back')
                StallKilled = $false; TimedOutWallClock = $false
            }
        }

        $rollbackSucceeded = Invoke-UnityCliWriterKindCompatibilityRollback
        $rollbackArgumentText = @($script:rollbackArguments) -join ' '
        if (
            -not $rollbackSucceeded -or
            $rollbackArgumentText -ne 'self-update --target 1.0.0-beta.8 --format ndjson' -or
            -not (Test-Path -LiteralPath $compatibilityMarkerFixture -PathType Leaf) -or
            -not $script:UnityCliUpdateCompleted
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Writer-kind recovery must target beta.8, verify the resulting version, persist the cross-process hold, and mark the update complete. Args='$rollbackArgumentText' Success=$rollbackSucceeded."
            $failed = $true
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Unity CLI compatibility rollback command regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        ${function:Invoke-UnityCliCaptureWithTimeout} = $originalRollbackCapture
        ${function:Get-UnityCliVersionText} = $originalRollbackVersion
        ${function:Get-UnityCliCompatibilityMarkerPath} = $originalRollbackMarker
        Remove-Item -LiteralPath $compatibilityMarkerFixture -Force -ErrorAction SilentlyContinue
        Remove-Variable -Name rollbackApplied -Scope Script -ErrorAction SilentlyContinue
        Remove-Variable -Name rollbackArguments -Scope Script -ErrorAction SilentlyContinue
        $script:UnityCliCompatibilityRollbackCompleted = $false
        $script:UnityCliUpdateCompleted = $false
    }

    $expectedFullRequestedModules = @(
        'windows-il2cpp',
        'webgl',
        'ios',
        'mac-mono',
        'linux-mono',
        'linux-il2cpp',
        'android',
        'android-sdk-ndk-tools'
    )
    $expectedFullVerifiedModules = @($expectedFullRequestedModules + 'android-open-jdk')
    $actualFullRequestedModules = @(Get-UnityCiModuleIds -Profile 'Full')
    $actualFullVerifiedModules = @(Get-UnityCiVerifiedModuleGroups -Profile 'Full')
    if (
        (Compare-Object $expectedFullRequestedModules $actualFullRequestedModules) -or
        (Compare-Object $expectedFullVerifiedModules $actualFullVerifiedModules)
    ) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::The Full runner provisioning profile must install and verify Windows IL2CPP, WebGL, iOS, macOS Mono, Linux Mono/IL2CPP, and Android with SDK/NDK/OpenJDK. Requested='$($actualFullRequestedModules -join ',')' Verified='$($actualFullVerifiedModules -join ',')'."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info 'Checked Full runner provisioning installs every supported build target.'
    }

    $modulePresenceRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-module-presence-$PID-$(Get-Random)"
    try {
        $editorPath = Join-Path $modulePresenceRoot 'Editor\Unity.exe'
        $iosExtension = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\iOSSupport\UnityEditor.iOS.Extensions.dll'
        $iosToolchain = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\iOSSupport\Trampoline\Classes\UnityAppController.mm'
        $macExtension = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\MacStandaloneSupport\UnityEditor.OSXStandalone.Extensions.dll'
        $macIl2CppPlayer = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\MacStandaloneSupport\Variations\macosx64_player_development_il2cpp\UnityPlayer.app\Contents\MacOS\UnityPlayer'
        $macPlayer = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\MacStandaloneSupport\Variations\macosx64_player_development_mono\UnityPlayer.app\Contents\MacOS\UnityPlayer'
        $androidExtension = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\AndroidPlayer\UnityEditor.Android.Extensions.dll'
        $androidLegacyPlayerTools = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\AndroidPlayer\Tools\Source.properties'
        $androidPlayerTools = Join-Path $modulePresenceRoot 'Editor\Data\PlaybackEngines\AndroidPlayer\Tools\sdktools.jar'
        foreach ($path in @($editorPath, $iosExtension, $macExtension, $androidExtension)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
            New-Item -ItemType File -Force -Path $path | Out-Null
        }

        $partialIosAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'ios'
        $partialMacAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'mac-mono'
        $partialAndroidExtensionOnlyAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'android'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $androidLegacyPlayerTools) | Out-Null
        New-Item -ItemType File -Force -Path $androidLegacyPlayerTools | Out-Null
        $legacyAndroidMarkerAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'android'
        Remove-Item -LiteralPath $androidLegacyPlayerTools -Force
        Remove-Item -LiteralPath $androidExtension -Force
        foreach ($path in @($iosToolchain, $macIl2CppPlayer, $androidPlayerTools)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
            New-Item -ItemType File -Force -Path $path | Out-Null
        }
        $il2CppOnlyMacAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'mac-mono'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $macPlayer) | Out-Null
        New-Item -ItemType File -Force -Path $macPlayer | Out-Null
        $partialAndroidToolsOnlyAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'android'
        New-Item -ItemType File -Force -Path $androidExtension | Out-Null
        $completeIosAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'ios'
        $completeMacAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'mac-mono'
        $completeAndroidAccepted = Test-UnityCiModuleGroupPresent -EditorPath $editorPath -Group 'android'
        if (
            $partialIosAccepted -or
            $partialMacAccepted -or
            $il2CppOnlyMacAccepted -or
            $partialAndroidExtensionOnlyAccepted -or
            $legacyAndroidMarkerAccepted -or
            $partialAndroidToolsOnlyAccepted -or
            -not $completeIosAccepted -or
            -not $completeMacAccepted -or
            -not $completeAndroidAccepted
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::iOS, macOS Mono, and Android module checks must reject partial installs and stale Android markers, and accept only the extension plus its toolchain/player payload. PartialIos=$partialIosAccepted PartialMac=$partialMacAccepted Il2CppOnlyMac=$il2CppOnlyMacAccepted PartialAndroidExtensionOnly=$partialAndroidExtensionOnlyAccepted LegacyAndroidMarker=$legacyAndroidMarkerAccepted PartialAndroidToolsOnly=$partialAndroidToolsOnlyAccepted CompleteIos=$completeIosAccepted CompleteMac=$completeMacAccepted CompleteAndroid=$completeAndroidAccepted."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info 'Checked iOS, macOS Mono, and Android module verification rejects partial installs.'
        }
    } finally {
        Remove-Item -LiteralPath $modulePresenceRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    $alternateInstallFunctionAst = Get-FunctionAstByName -Ast $ensureEditorAst -Name 'Install-UnityEditorWithCiModulesInAlternateRoot'
    $alternateInstallContent = if ($alternateInstallFunctionAst) { $alternateInstallFunctionAst.Extent.Text } else { '' }
    $requiredPayloadRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("unity-required-payload-" + [guid]::NewGuid().ToString('N'))
    try {
        $editorPath = Join-Path $requiredPayloadRoot 'Editor\Unity.exe'
        $presentRelative = 'Data\Resources\present.meta'
        $missingRelative = 'Data\Resources\missing.meta'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $editorPath) | Out-Null
        New-Item -ItemType File -Force -Path $editorPath | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path (Split-Path -Parent $editorPath) 'Data\Resources') | Out-Null
        New-Item -ItemType File -Force -Path (Join-Path (Split-Path -Parent $editorPath) $presentRelative) | Out-Null

        $missingPayload = @(Get-MissingRequiredEditorPayloadPaths `
            -EditorPath $editorPath `
            -RelativePaths @($presentRelative, $missingRelative))
        $traversalRejected = $false
        try {
            Get-MissingRequiredEditorPayloadPaths -EditorPath $editorPath -RelativePaths @('..\outside.txt') | Out-Null
        } catch {
            $traversalRejected = $true
        }

        if (
            $missingPayload.Count -ne 1 -or
            $missingPayload[0] -ne $missingRelative -or
            -not $traversalRejected -or
            -not $ensureEditorContent.Contains('[string[]]$RequiredEditorPayloadRelativePath') -or
            -not $ensureEditorContent.Contains('required editor payload is missing') -or
            -not $ensureEditorContent.Contains('UH_UNITY_DISABLE_EDITOR_REPAIR=1 disabled required-payload auto-repair') -or
            -not $ensureEditorContent.Contains('Using reusable alternate-root CI editor with complete required payload') -or
            -not $alternateInstallContent.Contains('[string[]]$RequiredEditorPayloadRelativePath = @()') -or
            -not $alternateInstallContent.Contains('Quarantining payload-incomplete alternate-root Unity') -or
            -not $alternateInstallContent.Contains('Get-MissingRequiredEditorPayloadPaths') -or
            -not $ensureEditorContent.Contains('-RequiredEditorPayloadRelativePath $RequiredEditorPayloadRelativePath') -or
            -not $ensureEditorContent.Contains('Required-payload repair for Unity') -or
            -not $ensureEditorContent.Contains('Install-UnityEditorWithCiModulesInAlternateRoot')
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Required editor payload validation must reject traversal, report only missing relative files, honor the repair-disable flag, and make alternate-root reuse and locked-tree fallback payload-aware. Missing='$($missingPayload -join ',')' TraversalRejected=$traversalRejected."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info 'Checked required editor payload validation and repair contract.'
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Required editor payload validation regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        Remove-Item -LiteralPath $requiredPayloadRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    $repairRecoveryFunctionNames = @(
        'Assert-UnityProvisioningBudgetCanFit',
        'Get-UnityCiModuleIds',
        'Confirm-UnityCliManagedInstallRoot',
        'Write-CiNotice',
        'Get-UnityCliModuleInstallArguments',
        'Invoke-UnityCliCapture',
        'Resolve-InstalledEditor',
        'Get-MissingUnityCiModuleGroups'
    )
    $repairRecoveryOriginalFunctions = @{}
    $oldProvisioningEditorPathVariable = Get-Variable -Name ProvisioningEditorPath -Scope Script -ErrorAction SilentlyContinue
    $oldProvisioningEditorPath = if ($oldProvisioningEditorPathVariable) { $oldProvisioningEditorPathVariable.Value } else { $null }
    try {
        foreach ($functionName in $repairRecoveryFunctionNames) {
            $existingFunction = Get-Item "Function:\$functionName" -ErrorAction SilentlyContinue
            $repairRecoveryOriginalFunctions[$functionName] = if ($existingFunction) { $existingFunction.ScriptBlock } else { $null }
        }

        function script:Assert-UnityProvisioningBudgetCanFit { param([string]$Operation, [int]$MinimumSeconds) }
        function script:Get-UnityCiModuleIds { param([string]$Profile) return @('windows-mono') }
        function script:Confirm-UnityCliManagedInstallRoot { param([string]$Root) return $Root }
        function script:Write-CiNotice { param([string]$Message) $script:repairRecoveryNotices.Add($Message) | Out-Null }
        function script:Get-UnityCliModuleInstallArguments { param([string]$Verb, [string]$Version, [string[]]$ModuleIds) return @($Verb, $Version) }
        function script:Invoke-UnityCliCapture {
            param([string[]]$Arguments)
            return @{
                Success = $false
                ExitCode = 124
                Output = @('Progress: 50%')
                StallKilled = $false
                TimedOutWallClock = $false
            }
        }
        function script:Resolve-InstalledEditor { param([string]$Version, [string]$Root, [switch]$ManagedOnly) return 'D:\Unity\6000.5.2f1\Editor\Unity.exe' }
        function script:Get-MissingUnityCiModuleGroups { param([string]$EditorPath, [string]$Profile) return @($script:repairRecoveryMissingModules) }

        $script:repairRecoveryNotices = New-Object System.Collections.Generic.List[string]
        $script:repairRecoveryMissingModules = @()
        $resolvedRepairEditor = Install-UnityEditorWithCiModules `
            -Version '6000.5.2f1' `
            -InstallRoot 'D:\Unity' `
            -Reason 'native exit regression' `
            -Profile 'StandaloneWindowsIl2Cpp' `
            -ManagedOnly
        $repairRecoveryNoticeText = @($script:repairRecoveryNotices.ToArray()) -join ' '
        $script:repairRecoveryMissingModules = @('windows-mono')
        $missingModuleFailure = ''
        try {
            Install-UnityEditorWithCiModules `
                -Version '6000.5.2f1' `
                -InstallRoot 'D:\Unity' `
                -Reason 'native exit regression' `
                -Profile 'StandaloneWindowsIl2Cpp' `
                -ManagedOnly | Out-Null
        } catch {
            $missingModuleFailure = $_.Exception.Message
        }
        if (
            $resolvedRepairEditor -ne 'D:\Unity\6000.5.2f1\Editor\Unity.exe' -or
            $repairRecoveryNoticeText -notmatch 'failed with exit code 124' -or
            $repairRecoveryNoticeText -notmatch 'verifying modules against disk' -or
            $missingModuleFailure -notmatch 'required CI module groups.+still missing.+windows-mono'
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::A naturally exited repair install may continue to disk module verification when Unity.exe is resolvable afterward and fail closed if required modules are absent. Resolved='$resolvedRepairEditor' Notices='$repairRecoveryNoticeText' MissingModuleFailure='$missingModuleFailure'."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info 'Checked repair installs recover a resolvable editor after a native Unity CLI failure and still verify modules on disk.'
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Repair-install natural-exit recovery regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        foreach ($functionName in $repairRecoveryFunctionNames) {
            if ($repairRecoveryOriginalFunctions[$functionName]) {
                Set-Item "Function:\$functionName" -Value $repairRecoveryOriginalFunctions[$functionName]
            } else {
                Remove-Item "Function:\$functionName" -ErrorAction SilentlyContinue
            }
        }
        Remove-Variable -Name repairRecoveryNotices -Scope Script -ErrorAction SilentlyContinue
        Remove-Variable -Name repairRecoveryMissingModules -Scope Script -ErrorAction SilentlyContinue
        if ($oldProvisioningEditorPathVariable) {
            $script:ProvisioningEditorPath = $oldProvisioningEditorPath
        } else {
            Remove-Variable -Name ProvisioningEditorPath -Scope Script -ErrorAction SilentlyContinue
        }
    }

    $oldInstallTimeout = $env:UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS
    $oldProvisioningProfileVariable = Get-Variable -Name UnityProvisioningProfile -Scope Script -ErrorAction SilentlyContinue
    $oldProvisioningProfile = if ($oldProvisioningProfileVariable) { [string]$oldProvisioningProfileVariable.Value } else { $null }
    try {
        Remove-Item Env:\UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS -ErrorAction SilentlyContinue
        $editorOnlyInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'EditorOnly'
        $standaloneInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'StandaloneWindowsIl2Cpp'
        $androidInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'Android'
        $fullInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'Full'

        $env:UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS = '13'
        $overrideInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'StandaloneWindowsIl2Cpp'

        $env:UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS = 'not-an-int'
        $invalidOverrideInstallTimeout = Get-EnsureEditorInstallTimeoutForProfile -Profile 'StandaloneWindowsIl2Cpp' 6>$null
    } finally {
        if ($oldInstallTimeout) {
            $env:UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS = $oldInstallTimeout
        } else {
            Remove-Item Env:\UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS -ErrorAction SilentlyContinue
        }
        if ($oldProvisioningProfile) {
            $script:UnityProvisioningProfile = $oldProvisioningProfile
        } else {
            Remove-Variable -Name UnityProvisioningProfile -Scope Script -ErrorAction SilentlyContinue
        }
    }

    $originalUnityCliCapture = ${function:Invoke-UnityCliCaptureWithTimeout}
    $oldProvisioningDeadlineVariable = Get-Variable -Name ProvisioningDeadlineUtc -Scope Script -ErrorAction SilentlyContinue
    $oldProvisioningDeadline = if ($oldProvisioningDeadlineVariable) { $oldProvisioningDeadlineVariable.Value } else { $null }
    try {
        $script:ProvisioningDeadlineUtc = [DateTime]::MaxValue
        $script:unityCliCaptureResult = @{
            Success           = $false
            ExitCode          = 124
            Output            = @('D:\actions-runner\_work\_tool\qora-unity-editors')
            StallKilled       = $false
            TimedOutWallClock = $true
        }
        function script:Invoke-UnityCliCaptureWithTimeout {
            param(
                [string[]]$Arguments,
                [int]$TimeoutSeconds,
                [string]$TimeoutKnob,
                [switch]$TimeoutAsWarning
            )
            return $script:unityCliCaptureResult
        }

        $discardedTimedOutOutput = Get-UnityCliOutput -Arguments @('install-path')
        $acceptedTimedOutOutput = @(Get-UnityCliOutput -Arguments @('install-path') -AcceptCapturedOutputOnTimeout)
        $acceptedTimedOutSetter = Invoke-UnityCliSafe `
            -Arguments @('install-path', '-s', 'D:\actions-runner\_work\_tool\qora-unity-editors') `
            -AcceptCapturedOutputPattern '^D:\\actions-runner\\_work\\_tool\\qora-unity-editors$'
        $script:unityCliCaptureResult.Output = @('D:\unexpected-root')
        $rejectedMismatchedSetter = Invoke-UnityCliSafe `
            -Arguments @('install-path', '-s', 'D:\actions-runner\_work\_tool\qora-unity-editors') `
            -AcceptCapturedOutputPattern '^D:\\actions-runner\\_work\\_tool\\qora-unity-editors$'
        $script:unityCliCaptureResult.Output = @('D:\actions-runner\_work\_tool\qora-unity-editors')
        $script:unityCliCaptureResult.TimedOutWallClock = $false
        $rejectedNativeExitSetter = Invoke-UnityCliSafe `
            -Arguments @('install-path', '-s', 'D:\actions-runner\_work\_tool\qora-unity-editors') `
            -AcceptCapturedOutputPattern '^D:\\actions-runner\\_work\\_tool\\qora-unity-editors$'
        if (
            $null -ne $discardedTimedOutOutput -or
            $acceptedTimedOutOutput.Count -ne 1 -or
            $acceptedTimedOutOutput[0] -ne 'D:\actions-runner\_work\_tool\qora-unity-editors' -or
            -not $acceptedTimedOutSetter -or
            $rejectedMismatchedSetter -or
            $rejectedNativeExitSetter
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Install-path probes must accept exact positive output captured before a wrapper timeout, while ordinary getter calls must continue rejecting timed-out output."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info 'Checked install-path probes preserve exact output captured before wrapper timeout.'
        }

        if (
            $ensureEditorContent -notmatch "Get-UnityCliOutput\s+-Arguments\s+@\('install-path'\)\s+-AcceptCapturedOutputOnTimeout" -or
            $ensureEditorContent -notmatch 'Invoke-UnityCliSafe[^\r\n]+-AcceptCapturedOutputPattern'
        ) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Install-path getter and setter wiring must opt into exact output recovery after a wrapper timeout."
            $failed = $true
        }
        foreach ($rootCase in @(
            @{ Name = 'Plain'; Output = @('D:\managed editors'); Expected = 'D:\managed editors' },
            @{ Name = 'Tsv'; Output = @("key`tvalue", "path`tD:\managed editors"); Expected = 'D:\managed editors' },
            @{ Name = 'UnixTsv'; Output = @("path`t/tmp/managed editors"); Expected = '/tmp/managed editors' },
            @{ Name = 'UncTsv'; Output = @("path`t\\server\editors"); Expected = '\\server\editors' },
            @{ Name = 'HeaderOnly'; Output = @("key`tvalue"); Expected = $null },
            @{ Name = 'RelativeTsv'; Output = @("path`trelative/editors"); Expected = $null },
            @{ Name = 'WrongKey'; Output = @("other`tD:\managed editors"); Expected = $null }
        )) {
            $script:unityCliCaptureResult = @{ Success = $true; ExitCode = 0; Output = $rootCase.Output; StallKilled = $false; TimedOutWallClock = $false }
            $observedRoot = Get-UnityCliInstallRoot
            if ($observedRoot -cne $rootCase.Expected) {
                Write-Host "::error file=scripts/unity/ensure-editor.ps1::CLI install-root case $($rootCase.Name) returned '$observedRoot' instead of '$($rootCase.Expected)'."
                $failed = $true
            }
        }
        $managedProbeRoot = Join-Path ([IO.Path]::GetTempPath()) 'managed-cli-root-probe'
        $outsideProbeRoot = Join-Path ([IO.Path]::GetTempPath()) 'outside-cli-root-probe'
        $script:unityCliCaptureResult.Output = @("path`t$outsideProbeRoot")
        $outsideRejected = $false
        try { $null = Confirm-UnityCliManagedInstallRoot -Root $managedProbeRoot 6>$null }
        catch { $outsideRejected = $_.Exception.Message.Contains('outside the managed root') }
        $script:unityCliCaptureResult.Output = @("path`t$managedProbeRoot")
        $confirmedRoot = Confirm-UnityCliManagedInstallRoot -Root $managedProbeRoot
        if (-not $outsideRejected -or $confirmedRoot -cne $managedProbeRoot) {
            Write-Host '::error file=scripts/unity/ensure-editor.ps1::TSV root readback must confirm the managed root and reject an outside root.'
            $failed = $true
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Install-path timeout-output regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        ${function:Invoke-UnityCliCaptureWithTimeout} = $originalUnityCliCapture
        if ($oldProvisioningDeadlineVariable) {
            $script:ProvisioningDeadlineUtc = $oldProvisioningDeadline
        } else {
            Remove-Variable -Name ProvisioningDeadlineUtc -Scope Script -ErrorAction SilentlyContinue
        }
        Remove-Variable -Name unityCliCaptureResult -Scope Script -ErrorAction SilentlyContinue
    }

    if (
        $editorOnlyInstallTimeout -ne 2700 -or
        $standaloneInstallTimeout -lt 7200 -or
        $androidInstallTimeout -lt 7200 -or
        $fullInstallTimeout -lt 7200 -or
        $overrideInstallTimeout -ne 13 -or
        $invalidOverrideInstallTimeout -lt 7200
    ) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor install wall-clock timeout must stay profile-aware: EditorOnly keeps 2700s, heavy module profiles need at least 7200s for cold Unity 6000.5 module installs, UH_ENSURE_EDITOR_INSTALL_TIMEOUT_SECONDS must remain authoritative, and invalid overrides must fall back to the profile-aware default. Observed EditorOnly=$editorOnlyInstallTimeout Standalone=$standaloneInstallTimeout Android=$androidInstallTimeout Full=$fullInstallTimeout Override=$overrideInstallTimeout InvalidOverride=$invalidOverrideInstallTimeout."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked ensure-editor install timeout is profile-aware for heavy Unity module installs."
    }

    $repeatedProgressChild = @'
1..20 | ForEach-Object {
    Write-Host '{"type":"progress","pct":50,"msg":"Installing Unity (6000.5.2f1)...","phase":"install"}'
    Start-Sleep -Milliseconds 250
}
exit 0
'@

    $repeatedProgressStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $repeatedProgressResult = Invoke-EnsureEditorWatchdogProbe -ChildCommand $repeatedProgressChild -StallSeconds 4 -TimeoutSeconds 30 6>$null
    $repeatedProgressStopwatch.Stop()
    if ($repeatedProgressResult.StallKilled -or $repeatedProgressResult.TimedOutWallClock -or $repeatedProgressResult.ExitCode -ne 0 -or $repeatedProgressStopwatch.Elapsed.TotalSeconds -gt 20) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor watchdog must not heartbeat-stall repeated identical Unity progress output while the CLI is still emitting lines. Exit $($repeatedProgressResult.ExitCode). StallKilled=$($repeatedProgressResult.StallKilled). TimedOutWallClock=$($repeatedProgressResult.TimedOutWallClock). Elapsed=$([Math]::Round($repeatedProgressStopwatch.Elapsed.TotalSeconds, 2))s. Output: $(@($repeatedProgressResult.Output) -join ' ')"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked repeated identical Unity progress output resets the ensure-editor heartbeat."
    }

    $quietStallChild = @'
Write-Host '{"type":"progress","pct":50,"msg":"Installing Unity (6000.5.2f1)...","phase":"install"}'
Start-Sleep -Seconds 20
exit 0
'@

    $quietStallStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $quietStallResult = Invoke-EnsureEditorWatchdogProbe -ChildCommand $quietStallChild -StallSeconds 4 -TimeoutSeconds 30 6>$null
    $quietStallStopwatch.Stop()
    $quietCapturedProgress = ((@($quietStallResult.Output) -join "`n") -match '"type"\s*:\s*"progress"')
    if (-not $quietCapturedProgress -or -not $quietStallResult.StallKilled -or $quietStallResult.TimedOutWallClock -or $quietStallResult.ExitCode -ne 125 -or $quietStallStopwatch.Elapsed.TotalSeconds -gt 15) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor watchdog must still kill a quiet Unity CLI after the heartbeat stall window. Exit $($quietStallResult.ExitCode). StallKilled=$($quietStallResult.StallKilled). TimedOutWallClock=$($quietStallResult.TimedOutWallClock). Elapsed=$([Math]::Round($quietStallStopwatch.Elapsed.TotalSeconds, 2))s. Output: $(@($quietStallResult.Output) -join ' ')"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked quiet Unity CLI output still trips the ensure-editor heartbeat."
    }

    $chattyWallClockChild = @'
1..60 | ForEach-Object {
    Write-Host '{"type":"progress","pct":50,"msg":"Installing Unity (6000.5.2f1)...","phase":"install"}'
    Start-Sleep -Milliseconds 250
}
exit 0
'@

    $chattyWallClockStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $chattyWallClockResult = Invoke-EnsureEditorWatchdogProbe -ChildCommand $chattyWallClockChild -StallSeconds 4 -TimeoutSeconds 6 6>$null
    $chattyWallClockStopwatch.Stop()
    if ($chattyWallClockResult.StallKilled -or -not $chattyWallClockResult.TimedOutWallClock -or $chattyWallClockResult.ExitCode -ne 124 -or $chattyWallClockStopwatch.Elapsed.TotalSeconds -gt 15) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor watchdog must let wall-clock timeout, not heartbeat stall, bound a chatty no-advance Unity CLI. Exit $($chattyWallClockResult.ExitCode). StallKilled=$($chattyWallClockResult.StallKilled). TimedOutWallClock=$($chattyWallClockResult.TimedOutWallClock). Elapsed=$([Math]::Round($chattyWallClockStopwatch.Elapsed.TotalSeconds, 2))s. Output: $(@($chattyWallClockResult.Output) -join ' ')"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked chatty no-advance Unity CLI output is bounded by the wall-clock timeout."
    }

    $quarantineRetryRoot = ''
    $oldRetryDelay = $env:UH_ENSURE_EDITOR_RETRY_DELAY_SECONDS
    $oldQuarantineAttempts = $env:UH_ENSURE_EDITOR_QUARANTINE_MOVE_RETRY_ATTEMPTS
    $script:quarantineMoveRetryAttempts = 0
    try {
        $env:UH_ENSURE_EDITOR_RETRY_DELAY_SECONDS = '0'
        $env:UH_ENSURE_EDITOR_QUARANTINE_MOVE_RETRY_ATTEMPTS = '5'
        $quarantineRetryRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-quarantine-retry-$PID-$(Get-Random)"
        $version = '6000.5.2f1'
        $installDirectory = Join-Path $quarantineRetryRoot $version
        New-Item -ItemType Directory -Force -Path (Join-Path $installDirectory 'Editor') | Out-Null

        function script:Stop-StaleUnityProvisioningProcesses {
            param(
                [string]$InstallRoot,
                [string]$Version,
                [string]$Reason
            )
        }

        function script:Move-Item {
            param(
                [string]$LiteralPath,
                [string]$Destination,
                [switch]$Force
            )

            $script:quarantineMoveRetryAttempts++
            if ($script:quarantineMoveRetryAttempts -lt 5) {
                throw "simulated Windows file lock on attempt $script:quarantineMoveRetryAttempts"
            }

            Microsoft.PowerShell.Management\Move-Item -LiteralPath $LiteralPath -Destination $Destination -Force:$Force
        }

        Move-UnityInstallDirectoryToQuarantine -InstallDirectory $installDirectory -InstallRoot $quarantineRetryRoot -Version $version 6>$null
        $quarantinedDirectories = @(Get-ChildItem -LiteralPath (Join-Path $quarantineRetryRoot '_quarantine') -Directory -ErrorAction SilentlyContinue)
        if ($script:quarantineMoveRetryAttempts -ne 5 -or $quarantinedDirectories.Count -ne 1 -or (Test-Path -LiteralPath $installDirectory -PathType Container)) {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor quarantine move retry must continue past the old three-attempt window when the dedicated retry budget allows it. Attempts=$script:quarantineMoveRetryAttempts. Quarantined=$($quarantinedDirectories.Count). SourceStillExists=$(Test-Path -LiteralPath $installDirectory -PathType Container)."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked quarantine move retry survives delayed file-lock release."
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor quarantine move retry regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        if ($oldRetryDelay) { $env:UH_ENSURE_EDITOR_RETRY_DELAY_SECONDS = $oldRetryDelay } else { Remove-Item Env:\UH_ENSURE_EDITOR_RETRY_DELAY_SECONDS -ErrorAction SilentlyContinue }
        if ($oldQuarantineAttempts) { $env:UH_ENSURE_EDITOR_QUARANTINE_MOVE_RETRY_ATTEMPTS = $oldQuarantineAttempts } else { Remove-Item Env:\UH_ENSURE_EDITOR_QUARANTINE_MOVE_RETRY_ATTEMPTS -ErrorAction SilentlyContinue }
        Remove-Item Function:\Move-Item -ErrorAction SilentlyContinue
        Remove-Item Function:\Stop-StaleUnityProvisioningProcesses -ErrorAction SilentlyContinue
        Remove-Variable -Name quarantineMoveRetryAttempts -Scope Script -ErrorAction SilentlyContinue
        if ($quarantineRetryRoot -and (Test-Path -LiteralPath $quarantineRetryRoot -PathType Container)) {
            Remove-Item -LiteralPath $quarantineRetryRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    $atomicFlowRoot = ''
    try {
        $atomicFlowRoot = Join-Path ([System.IO.Path]::GetTempPath()) "unity-atomic-flow-$PID-$(Get-Random)"
        $atomicFlowVersion = '6000.5.2f1'
        $script:atomicFlowCalls = New-Object System.Collections.Generic.List[string]

        function script:Write-CiNotice {
            param([string]$Message)
        }

        function script:Invoke-WithUnityInstallLock {
            param(
                [string]$Version,
                [string]$InstallRoot,
                [scriptblock]$Action,
                [int]$TimeoutMinutes = 180
            )

            return & $Action
        }

        function script:Install-UnityEditorWithCiModules {
            param(
                [string]$Version,
                [string]$InstallRoot,
                [string]$Reason,
                [string]$Profile,
                [switch]$ManagedOnly
            )

            $script:atomicFlowCalls.Add('in-place') | Out-Null
            throw "Unity $Version repair install completed at '$InstallRoot\$Version\Editor\Unity.exe', but required CI module groups for provisioning profile '$Profile' are still missing on disk after the atomic install: windows-il2cpp."
        }

        function script:Install-UnityEditorWithCiModulesInAlternateRoot {
            param(
                [string]$Version,
                [string]$InstallRoot,
                [string]$Reason,
                [string]$Profile,
                [switch]$ManagedOnly
            )

            $script:atomicFlowCalls.Add('alternate-root') | Out-Null
            return (Join-Path (Join-Path (Join-Path (Join-Path $InstallRoot '_ci-managed-editors') $Version) 'Editor') 'Unity.exe')
        }

        function script:Repair-UnityEditorWithCiModules {
            param(
                [string]$Version,
                [string]$EditorPath,
                [string]$InstallRoot,
                [string]$Reason,
                [string]$Profile,
                [switch]$ManagedOnly
            )

            $script:atomicFlowCalls.Add('quarantine') | Out-Null
            throw 'quarantine must not run when alternate-root repair succeeds'
        }

        $expectedAlternateFlowEditor = Join-Path (Join-Path (Join-Path (Join-Path $atomicFlowRoot '_ci-managed-editors') $atomicFlowVersion) 'Editor') 'Unity.exe'
        $resolvedAtomicFlowEditor = Install-UnityEditorModulesViaAtomicReinstall `
            -Version $atomicFlowVersion `
            -EditorPath (Join-Path (Join-Path (Join-Path $atomicFlowRoot $atomicFlowVersion) 'Editor') 'Unity.exe') `
            -InstallRoot $atomicFlowRoot `
            -Reason 'contract test' `
            -Profile 'StandaloneWindowsIl2Cpp' `
            -ManagedOnly `
            6>$null
        $atomicFlowCallText = @($script:atomicFlowCalls.ToArray()) -join ','
        if ($resolvedAtomicFlowEditor -ne $expectedAlternateFlowEditor -or $atomicFlowCallText -ne 'in-place,alternate-root') {
            Write-Host "::error file=scripts/unity/ensure-editor.ps1::Atomic module repair must try alternate-root repair after an existing-editor-pinned in-place failure and must not quarantine when alternate-root repair succeeds. Calls='$atomicFlowCallText' Resolved='$resolvedAtomicFlowEditor' Expected='$expectedAlternateFlowEditor'."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked atomic module repair uses alternate-root fallback without quarantine when it succeeds."
        }
    } catch {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Atomic module repair alternate-root flow regression failed: $($_.Exception.Message)"
        $failed = $true
    } finally {
        foreach ($functionName in @(
                'Write-CiNotice',
                'Invoke-WithUnityInstallLock',
                'Install-UnityEditorWithCiModules',
                'Install-UnityEditorWithCiModulesInAlternateRoot',
                'Repair-UnityEditorWithCiModules'
            )) {
            Remove-Item "Function:\$functionName" -ErrorAction SilentlyContinue
        }
        Remove-Variable -Name atomicFlowCalls -Scope Script -ErrorAction SilentlyContinue
        if ($atomicFlowRoot -and (Test-Path -LiteralPath $atomicFlowRoot -PathType Container)) {
            Remove-Item -LiteralPath $atomicFlowRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

$alternateInstallRootFixture = ''
try {
    $alternateInstallRootFixture = Join-Path ([System.IO.Path]::GetTempPath()) "unity-alternate-root-$PID-$(Get-Random)"
    $alternateInstallVersion = '6000.5.2f1'
    $alternateInstallRoot = Get-UnityCiAlternateInstallRoot -InstallRoot $alternateInstallRootFixture
    $alternateEditorDirectory = Join-Path (Join-Path $alternateInstallRoot $alternateInstallVersion) 'Editor'
    $alternateEditorPath = Join-Path $alternateEditorDirectory 'Unity.exe'
    New-Item -ItemType Directory -Force -Path $alternateEditorDirectory | Out-Null
    New-Item -ItemType File -Force -Path $alternateEditorPath | Out-Null

    $resolvedAlternateEditor = Find-UnityEditor -Version $alternateInstallVersion -Root $alternateInstallRootFixture
    $resolvedFullPath = if ($resolvedAlternateEditor) { [System.IO.Path]::GetFullPath($resolvedAlternateEditor) } else { '' }
    $expectedFullPath = [System.IO.Path]::GetFullPath($alternateEditorPath)
    $classifiesAlreadyInstalled = Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor -Message 'Error: Editor already installed in this location.'
    $classifiesMissingModules = Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor -Message "Unity 6000.5.2f1 repair install completed at 'C:\Unity\Editors\6000.5.2f1\Editor\Unity.exe', but required CI module groups for provisioning profile 'StandaloneWindowsIl2Cpp' are still missing on disk after the atomic install: windows-il2cpp."
    $classifiesCanonicalLock = Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor `
        -Message "The process cannot access the file '$alternateInstallRootFixture\6000.5.2f1\Editor' because it is being used by another process." `
        -InstallRoot $alternateInstallRootFixture `
        -Version $alternateInstallVersion
    $classifiesCacheLock = Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor `
        -Message "The process cannot access the file '$alternateInstallRootFixture\_downloads\6000.5.2f1.tmp' because it is being used by another process." `
        -InstallRoot $alternateInstallRootFixture `
        -Version $alternateInstallVersion
    $classifiesNetworkFailure = Test-UnityAtomicInstallFailureMayBePinnedToExistingEditor -Message 'Unity CDN request failed while downloading the editor archive.'

    if ($resolvedFullPath -ne $expectedFullPath -or -not $classifiesAlreadyInstalled -or -not $classifiesMissingModules -or -not $classifiesCanonicalLock -or $classifiesCacheLock -or $classifiesNetworkFailure) {
        Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor must discover reusable alternate-root CI editors and classify only existing-editor-pinned atomic install failures for alternate-root fallback. Resolved='$resolvedFullPath' Expected='$expectedFullPath' AlreadyInstalled=$classifiesAlreadyInstalled MissingModules=$classifiesMissingModules CanonicalLock=$classifiesCanonicalLock CacheLock=$classifiesCacheLock NetworkFailure=$classifiesNetworkFailure."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked alternate-root editor discovery and atomic-failure classification."
    }
} catch {
    Write-Host "::error file=scripts/unity/ensure-editor.ps1::Ensure-editor alternate-root fallback regression failed: $($_.Exception.Message)"
    $failed = $true
} finally {
    if ($alternateInstallRootFixture -and (Test-Path -LiteralPath $alternateInstallRootFixture -PathType Container)) {
        Remove-Item -LiteralPath $alternateInstallRootFixture -Recurse -Force -ErrorAction SilentlyContinue
    }
}

. (Join-Path $PSScriptRoot 'isolated-fixture-runspace.ps1')
function Write-TestResult {
    param([string]$Name, [bool]$Passed)
    if (-not $Passed) {
        Write-Host "::error file=scripts/tests/isolated-fixture-runspace.ps1::Shared fixture control failed: $Name"
        $script:failed = $true
    } else {
        Write-Info "Checked workflow matrix shared fixture control $Name."
    }
}
Test-IsolatedFixtureHarness

$sparseRegistryScriptPath = ''
$sparseRegistryFixture = $null
$sparseRegistryCommandNames = @('Test-Path', 'Get-ChildItem', 'Get-ItemProperty', 'Test-RunnerUninstallDisplayName')
$sparseRegistryParentCommands = @($sparseRegistryCommandNames | ForEach-Object {
    @(Get-Command -Name $_ -All -ErrorAction SilentlyContinue | Select-Object Name, CommandType, Definition, Source)
}) | ConvertTo-Json -Depth 4 -Compress
$sparseRegistryParentEnvironment = [Environment]::GetEnvironmentVariables() | ConvertTo-Json -Compress
$sparseRegistryParentLocation = (Get-Location).Path
try {
    $sparseRegistryScriptPath = Join-Path ([System.IO.Path]::GetTempPath()) "unity-runner-sparse-registry-$PID-$(Get-Random).ps1"
    @"
param([switch]`$OmitMatchingDisplayName)
Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'
. '$($windowsRunnerBootstrapPath.Replace("'", "''"))'

function Test-Path {
    param(
        [string]`$LiteralPath,
        [object]`$PathType,
        [object]`$ErrorAction
    )
    return `$true
}

function Get-ChildItem {
    param(
        [string]`$LiteralPath,
        [object]`$ErrorAction
    )
    return @(
        [pscustomobject]@{ PSPath = 'registry-entry-without-display-name' },
        [pscustomobject]@{ PSPath = 'registry-entry-that-throws' },
        [pscustomobject]@{ PSPath = 'registry-entry-with-display-name' }
    )
}

function Get-ItemProperty {
    param(
        [string]`$LiteralPath,
        [object]`$ErrorAction
    )
    if (`$LiteralPath -eq 'registry-entry-that-throws') {
        throw 'Unreadable uninstall registry entry'
    }

    if (`$LiteralPath -eq 'registry-entry-with-display-name' -and -not `$OmitMatchingDisplayName) {
        return [pscustomobject]@{ DisplayName = 'Microsoft Visual C++ 2022 Redistributable (x64)' }
    }

    return [pscustomobject]@{ QuietUninstallString = 'msiexec /x {FAKE}' }
}

if (-not (Test-RunnerUninstallDisplayName -Pattern 'Microsoft Visual C\+\+ 2022.*\(x64\)')) {
    Write-Host 'Expected sparse registry probe to find the later matching DisplayName.'
    exit 7
}
Write-Host 'sparse registry matching DisplayName observed'
exit 0
"@ | Set-Content -LiteralPath $sparseRegistryScriptPath -Encoding UTF8
    foreach ($control in @(
        @{ Name = 'Match'; OmitMatchingDisplayName = $false; ExitCode = 0; Marker = 'sparse registry matching DisplayName observed' },
        @{ Name = 'MissingMatch'; OmitMatchingDisplayName = $true; ExitCode = 7; Marker = 'Expected sparse registry probe to find the later matching DisplayName.' }
    )) {
        $sparseRegistryFixture = $null
        try {
            $sparseRegistryFixture = Start-IsolatedFixture -ScriptPath $sparseRegistryScriptPath -Parameters @{ OmitMatchingDisplayName = $control.OmitMatchingDisplayName }
            $result = Complete-IsolatedFixture -Fixture $sparseRegistryFixture
            if ($result.ExitCode -ne $control.ExitCode -or -not $result.Output.Contains($control.Marker)) {
                throw "Sparse registry $($control.Name) expected exit $($control.ExitCode) and marker '$($control.Marker)'; actual exit $($result.ExitCode). Output: $($result.Output)"
            }
            if (-not $sparseRegistryFixture.Disposed -or $sparseRegistryFixture.Runspace.RunspaceStateInfo.State -ne 'Closed') {
                throw "Sparse registry $($control.Name) runspace was not closed and disposed."
            }
            Write-Info "Checked sparse registry $($control.Name) exact status, diagnostic, closure and disposal."
        } finally {
            if ($null -ne $sparseRegistryFixture) { Stop-IsolatedFixture -Fixture $sparseRegistryFixture }
        }
    }
} catch {
    Write-Host "::error file=scripts/unity/bootstrap-windows-runner.ps1::Sparse registry runspace regression failed: $($_.Exception.Message)"
    $failed = $true
} finally {
    try {
        if ($null -ne $sparseRegistryFixture) { Stop-IsolatedFixture -Fixture $sparseRegistryFixture }
    } finally {
        if ($sparseRegistryScriptPath -and (Microsoft.PowerShell.Management\Test-Path -LiteralPath $sparseRegistryScriptPath -PathType Leaf)) {
            Microsoft.PowerShell.Management\Remove-Item -LiteralPath $sparseRegistryScriptPath -Force
        }
    }
}
$sparseRegistryCurrentCommands = @($sparseRegistryCommandNames | ForEach-Object {
    @(Get-Command -Name $_ -All -ErrorAction SilentlyContinue | Select-Object Name, CommandType, Definition, Source)
}) | ConvertTo-Json -Depth 4 -Compress
if (
    ($sparseRegistryScriptPath -and (Microsoft.PowerShell.Management\Test-Path -LiteralPath $sparseRegistryScriptPath)) -or
    $sparseRegistryCurrentCommands -cne $sparseRegistryParentCommands -or
    ([Environment]::GetEnvironmentVariables() | ConvertTo-Json -Compress) -cne $sparseRegistryParentEnvironment -or
    (Get-Location).Path -cne $sparseRegistryParentLocation
) {
    Write-Host '::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Sparse registry fixture leaked commands, environment, location, or its owned script file.'
    $failed = $true
} elseif (-not $failed) {
    Write-Info 'Checked sparse registry fixture preserves parent state and removes its owned script.'
}
if (-not $failed) {
    Write-Info "Checked Windows runner bootstrap sparse uninstall registry entries."
}

# Pull request revisions cancel older legs; pushed commits retain their own validation runs
# so prepared releases can publish the exact validated merge even when main advances.
$foldedWorkflowGroups = [regex]::Matches($workflowContent,
    '(?m)^concurrency:\r?\n  group: >-\r?\n(?<body>(?:    \S[^\r\n]*\r?\n)+)  cancel-in-progress: true\r?$')
$foldedWorkflowGroup = if ($foldedWorkflowGroups.Count -eq 1) {
    ($foldedWorkflowGroups[0].Groups['body'].Value -replace '(?:^|\r?\n)    ', ' ').Trim()
} else { '' }
$cancelsSupersededLicensedRuns = $foldedWorkflowGroup -ceq 'unity-tests-${{ github.event_name == ''workflow_dispatch'' && inputs.native-readback-run-id != '''' && format(''native-readback-{0}-{1}'', github.ref, github.run_id) || github.event_name == ''push'' && github.sha || github.event.pull_request.number || github.ref }}'
if (-not $cancelsSupersededLicensedRuns) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Unity Tests must retain pushed-commit validation while canceling superseded pull request revisions."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity Tests cancels superseded runs within a stable pull request/ref group."
}

$cancelsSupersededBenchmarkRuns = (
    $benchmarksWorkflowContent.Contains('group: unity-benchmarks-${{ github.ref }}') -and
    $benchmarksWorkflowContent.Contains('cancel-in-progress: true')
)
if (-not $cancelsSupersededBenchmarkRuns) {
    Write-Host "::error file=.github/workflows/unity-benchmarks.yml::Unity Benchmarks must group by ref and cancel in-progress runs so repeated dispatches cannot starve the self-hosted runners."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity Benchmarks cancels superseded runs within a stable ref group."
}

$currentPrHeadGuardUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/require-current-pr-head@$currentPrHeadGuardCommit"
$licensedJobIds = @(
    'unity-measurements',
    'unity-tests',
    'unity-tests-single-threaded'
)

# ---------------------------------------------------------------------------
# The generated Unity project must survive actions/checkout.
#
# actions/checkout runs `git clean -ffdx` at the top of every job, and `-x`
# means gitignored. While the project lived under .artifacts/, every job deleted
# the Library the previous job had just built on that same disk, and the repo
# paid an actions/cache round trip to put it back: measured across the 60 most
# recent Unity Tests runs, 109 min of restore and 119 min of licensed self-hosted
# runner time.
#
# Two halves, both easy to undo by accident, so both are pinned:
#   1. Every leg that runs run-ci-tests.ps1 passes -ProjectRoot under
#      RUNNER_WORKSPACE -- the checkout's PARENT, which `git clean` cannot reach.
#   2. No Unity workflow caches a workspace-relative Library again.
#
# The workflows are DISCOVERED, not listed (#445). Naming unity-tests.yml and
# unity-benchmarks.yml stated where the requirement lives rather than what it is,
# and the quiet failure that invites is a THIRD workflow generating a Unity
# project that nothing checks. Comments are stripped first, because the slimmed
# workflows now explain in prose where their jobs went, and a workflow that
# mentions run-ci-tests.ps1 in a comment does not run it.
# ---------------------------------------------------------------------------
$unityWorkflowFilesWithProjects = @(
    Get-ChildItem -LiteralPath (Join-Path $repoRoot '.github/workflows') -Filter '*.yml' -File |
        Sort-Object -Property Name |
        Where-Object {
            $uncommented = ((Get-Content -LiteralPath $_.FullName) |
                    Where-Object { $_ -notmatch '^\s*#' }) -join "`n"
            $uncommented.Contains('./scripts/unity/run-ci-tests.ps1')
        } |
        ForEach-Object { ".github/workflows/$($_.Name)" }
)
if ($unityWorkflowFilesWithProjects.Count -eq 0) {
    # Without this the contract passes by protecting nothing the moment the invocation is spelled
    # differently, which is the failure mode discovery is supposed to close rather than introduce.
    Write-Host '::error file=.github/workflows/unity-tests.yml::No workflow invokes ./scripts/unity/run-ci-tests.ps1, so the persistent-project-root contract is checking nothing. If the invocation was renamed, update this discovery.'
    $failed = $true
}
$persistentProjectRootArgument = "-ProjectRoot (Join-Path `$env:RUNNER_WORKSPACE 'unity-workspace')"
foreach ($unityWorkflowFile in $unityWorkflowFilesWithProjects) {
    $unityWorkflowPath = Join-Path $repoRoot $unityWorkflowFile
    if (-not (Test-Path -LiteralPath $unityWorkflowPath -PathType Leaf)) {
        Write-Host "::error file=$unityWorkflowFile::Missing Unity workflow while validating persistent project roots."
        $failed = $true
        continue
    }

    $unityWorkflowText = Get-Content -LiteralPath $unityWorkflowPath -Raw
    $testWorkflowText = [regex]::Replace($unityWorkflowText, '(?ms)^  unitypackage(?:-smoke)?:\s*$.*?(?=^  [A-Za-z0-9_-]+:\s*$|\z)', '')
    $runCiTestsInvocations = @([regex]::Matches($testWorkflowText, [regex]::Escape('./scripts/unity/run-ci-tests.ps1'))).Count
    $persistentRootDeclarations = @([regex]::Matches(
            $unityWorkflowText,
            [regex]::Escape($persistentProjectRootArgument)
        )).Count

    if ($runCiTestsInvocations -eq 0 -and $unityWorkflowFile -ne '.github/workflows/release.yml') {
        Write-Host "::error file=$unityWorkflowFile::Expected at least one run-ci-tests.ps1 invocation while validating persistent project roots."
        $failed = $true
    } elseif ($persistentRootDeclarations -ne $runCiTestsInvocations) {
        Write-Host "::error file=$unityWorkflowFile::Every run-ci-tests.ps1 step must pass ``$persistentProjectRootArgument`` (found $persistentRootDeclarations for $runCiTestsInvocations invocations). Without it the generated project falls back under .artifacts/, where actions/checkout's ``git clean -ffdx`` deletes the Library before every job."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked $unityWorkflowFile pins the persistent Unity project root on all $runCiTestsInvocations run steps."
    }

    if ($unityWorkflowText -match '(?m)^\s*\.artifacts/unity/projects/.*?/Library\s*$') {
        Write-Host "::error file=$unityWorkflowFile::A workspace-relative '.artifacts/unity/projects/**/Library' path reappeared in an actions/cache step. The project now lives outside the workspace; caching the old path uploads an empty directory and re-adds the restore/save cost the persistent root removed."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked $unityWorkflowFile no longer caches a workspace-relative Library."
    }

    # Two legs may share a persistent project directory ONLY if they generate the
    # same project. -IncludeIntegrations changes the ephemeral manifest (three DI
    # packages) and therefore the compiled assembly set, so a leg that passes it and
    # a leg that does not must never land on the same directory -- they would rewrite
    # the manifest over each other and re-resolve packages on every alternation. The
    # rule is expressed per file because the split runs along workflow lines:
    # unity-tests.yml always integrates, unity-benchmarks.yml never does.
    # Anchored to a run-line, not the bare word: the workflows discuss
    # -IncludeIntegrations in comments, and a comment is not a flag.
    $integrationInvocations = @([regex]::Matches($unityWorkflowText, '(?m)^\s+-IncludeIntegrations\b')).Count
    $benchmarkScopes = @([regex]::Matches($unityWorkflowText, "-ProjectScope 'benchmarks'")).Count
    if ($unityWorkflowFile -eq '.github/workflows/unity-benchmarks.yml') {
        if ($integrationInvocations -ne 0) {
            Write-Host "::error file=$unityWorkflowFile::This workflow now passes -IncludeIntegrations. Either drop it or give these legs a project scope that cannot collide with unity-tests.yml's, which also integrates."
            $failed = $true
        }
        if ($benchmarkScopes -ne $runCiTestsInvocations) {
            Write-Host "::error file=$unityWorkflowFile::Every run-ci-tests.ps1 step must pass ``-ProjectScope 'benchmarks'`` (found $benchmarkScopes for $runCiTestsInvocations invocations). Without it these legs share a persistent project directory with unity-tests.yml, whose legs pass -IncludeIntegrations and therefore generate a different manifest and assembly set."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked $unityWorkflowFile keeps its own project scope."
        }
    }
}

# ---------------------------------------------------------------------------
# Step timeouts stay inside the measured budget.
#
# Across the 60 most recent Unity Tests runs (~430 leg instances) the slowest
# 'Run Unity Test Runner' has been 9.1 min, standalone topping out at 8.7 min.
# The caps below keep >4x headroom over that. The reason they must not drift
# back up: a 91-minute wait has been measured behind a stuck licensed leg, so an
# oversized step clock strands its runner and delays queued organization work.
# ---------------------------------------------------------------------------
$unityRunTimeoutContracts = @(
    @{
        Name = 'grouped default mode run timeouts'
        Pattern = '(?ms)- name: Run EditMode tests.*?timeout-minutes:\s*40.*?- name: Run PlayMode tests.*?timeout-minutes:\s*40.*?- name: Run Standalone tests.*?timeout-minutes:\s*60'
        Message = "The grouped default job must cap EditMode and PlayMode at 40 minutes and Standalone at 60 minutes. Measured worst case is 8.7-9.1 min; a larger cap only lengthens how long a hang strands a licensed runner and delays queued organization work."
    },
    @{
        Name = 'grouped single-threaded project scopes and timeouts'
        Pattern = '(?ms)- name: Run EditMode tests \(SINGLE_THREADED\).*?timeout-minutes:\s*40.*?-ProjectScope ''single-threaded''.*?- name: Run PlayMode tests \(SINGLE_THREADED\).*?timeout-minutes:\s*40.*?-ProjectScope ''single-threaded'''
        Message = "Both grouped SINGLE_THREADED runs must keep a 40-minute timeout and pass -ProjectScope 'single-threaded' so their differently-compiled Libraries never share a directory with the default jobs."
    }
)
foreach ($contract in $unityRunTimeoutContracts) {
    if ($workflowContent -notmatch $contract.Pattern) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Unity workflow contract failed ($($contract.Name)): $($contract.Message)"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked Unity run-step contract '$($contract.Name)'."
    }
}

# ---------------------------------------------------------------------------
# A superseded run must be a no-op, whichever side of dispatch the push landed.
#
# matrix-config resolves supersession before any leg is dispatched, so it cannot
# see a push that lands while legs are queued for the single Unity seat. Those
# legs then fail on their own require-current-pr-head guards and the gate reports
# the run red -- measured on run 31020762387: six legs failed, all six on
# "Stale pull request run", zero on a test. Unity CI Success therefore re-resolves
# the head itself, and the waiver covers both signals.
# ---------------------------------------------------------------------------
$lateSupersessionContracts = @(
    @{
        Name = 'Unity CI Success re-detects a late supersession'
        Pattern = '(?ms)- name: Re-detect superseded pull request head\s*\r?\n\s+id:\s+late_superseded\b'
        Message = 'Unity CI Success must re-resolve the pull request head itself. matrix-config answers before dispatch, so a push that lands while legs are queued leaves every leg failing its own head guard and the run red.'
    },
    @{
        Name = 'the late-supersession probe fails open'
        # Anchored two ways, because both are easy to get wrong. The wording
        # "reporting this run's real result" is unique to the LATE probe --
        # matrix-config's probe emits a near-identical warning, and a pattern that
        # matches either passes no matter what the late one does. And the
        # superseded=false must be the very next line, or the pattern also matches
        # the later "still at the expected sha" branch and passes when the
        # unresolvable case has been flipped to superseded=true -- which would waive
        # validation on every API hiccup, the one thing this must not do.
        Pattern = "reporting this run's real result[^\r\n]*\r?\n\s*echo `"superseded=false`""
        Message = 'The late-supersession probe must report superseded=false on the line right after it fails to resolve the head, so an API hiccup costs a redundant red rather than a waived validation.'
    },
    @{
        Name = 'the waiver honors both supersession signals'
        Pattern = '\[ "\$\{MATRIX_CONFIG_SUPERSEDED\}" = "true" \] \|\| \[ "\$\{LATE_SUPERSEDED\}" = "true" \]'
        Message = 'The supersession waiver must accept the late signal as well as matrix-config''s, or a push that lands after dispatch still reports the run red.'
    },
    @{
        Name = 'supersession still requires the hosted gates'
        Pattern = '(?ms)LATE_SUPERSEDED.*?Superseded run, but a hosted gate did not pass'
        Message = 'Supersession must waive only the three licensed results; matrix-config and runner-preflight run to completion regardless and must still pass.'
    }
)
foreach ($contract in $lateSupersessionContracts) {
    if ($workflowContent -notmatch $contract.Pattern) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Unity workflow contract failed ($($contract.Name)): $($contract.Message)"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked superseded-gate contract '$($contract.Name)'."
    }
}

$oversizedRunTimeouts = @([regex]::Matches(
        $workflowContent,
        '(?ms)- name: Run Unity Test Runner.*?timeout-minutes:\s*(\d+)\s*$'
    ))
foreach ($match in $oversizedRunTimeouts) {
    $declaredTimeout = [int]$match.Groups[1].Value
    if ($declaredTimeout -gt 60) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::A 'Run Unity Test Runner' step declares timeout-minutes: $declaredTimeout. The measured worst case is 9.1 min; anything above 60 lets a hung leg strand a licensed runner and delay queued organization work for more than an hour."
        $failed = $true
    }
}
foreach ($licensedJobId in $licensedJobIds) {
    if (-not $jobTexts.ContainsKey($licensedJobId)) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Missing licensed job '$licensedJobId' while validating current-PR-head guards."
        $failed = $true
        continue
    }

    $licensedJob = [string]$jobTexts[$licensedJobId]
    $guardSteps = @([regex]::Matches(
            $licensedJob,
            '(?ms)^\s+- name: Require current PR head before (?:setup|lock acquisition)\s*$.*?(?=^\s+- name:|\z)'
        ))
    $setupGuardIndex = $licensedJob.IndexOf('- name: Require current PR head before setup', [StringComparison]::Ordinal)
    $lockGuardIndex = $licensedJob.IndexOf('- name: Require current PR head before lock acquisition', [StringComparison]::Ordinal)
    $acquireIndex = $licensedJob.IndexOf('- name: Acquire organization Unity lock', [StringComparison]::Ordinal)
    $nextStepAfterLockGuard = if ($lockGuardIndex -ge 0) {
        $licensedJob.IndexOf('- name:', $lockGuardIndex + 1, [StringComparison]::Ordinal)
    } else {
        -1
    }
    $firstStepIndex = $licensedJob.IndexOf('- name:', [StringComparison]::Ordinal)
    $guardInputsAreExact = (
        $guardSteps.Count -eq 2 -and
        @($guardSteps | Where-Object {
                $_.Value.Contains("uses: $currentPrHeadGuardUses") -and
                $_.Value.Contains('github-token: ${{ github.token }}') -and
                $_.Value.Contains('pull-request-number: ${{ github.event.pull_request.number }}') -and
                $_.Value.Contains('expected-head-sha: ${{ github.event.pull_request.head.sha }}')
            }).Count -eq 2
    )

    if (
        $setupGuardIndex -lt 0 -or
        $setupGuardIndex -ne $firstStepIndex -or
        $lockGuardIndex -lt 0 -or
        $acquireIndex -lt 0 -or
        $nextStepAfterLockGuard -ne $acquireIndex -or
        -not $guardInputsAreExact
    ) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::Licensed job '$licensedJobId' must use the exact pinned current-PR-head guard as its first step and again immediately before lock acquisition."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked current-PR-head guards for licensed job '$licensedJobId'."
    }
}

# The per-leg guards above fire only after a leg has been dispatched, which means
# waiting in line for the single self-hosted Unity seat. Workflow concurrency now
# cancels a superseded iteration, but the hosted matrix-config guard remains a
# defense in depth for runs superseded around dispatch and for historical runs
# created before cancellation was enabled.
$matrixConfigJob = if ($jobTexts.ContainsKey('matrix-config')) { [string]$jobTexts['matrix-config'] } else { '' }
$supersededStep = [regex]::Match(
    $matrixConfigJob,
    '(?ms)^      - name: Detect superseded pull request head\s*$.*?(?=^      - name:|\z)'
)
$supersededDecisions = @(
    [regex]::Matches(
        $(if ($supersededStep.Success) { $supersededStep.Value } else { '' }),
        'superseded=(?<value>true|false)'
    ) | ForEach-Object { $_.Groups['value'].Value }
)

$benchmarksAggregateJobText = if ($benchmarksJobTexts.ContainsKey('benchmarks-aggregate')) { [string]$benchmarksJobTexts['benchmarks-aggregate'] } else { '' }

# Asserts the central trusted-skip aggregate shape for one single-step hosted
# job: exact env bindings for the preflight and licensed results plus the
# fork/Dependabot skip keys, and the exact skip-or-success verdict script.
function Test-TrustedSkipAggregateJobText {
    param(
        [Parameter(Mandatory = $true)][string]$JobText,
        [Parameter(Mandatory = $true)][string]$LicensedJobResult,
        [switch]$AllowHistoricalReadback
    )

    return (
        (Test-UnityAggregateAlwaysGuard -JobText $JobText -AllowHistoricalReadback:$AllowHistoricalReadback) -and
        $JobText.Contains('runs-on: ubuntu-latest') -and
        $JobText.Contains('needs:') -and
        $JobText.Contains('shell: bash') -and
        $JobText.Contains('RUNNER_PREFLIGHT_RESULT: ${{ needs.runner-preflight.result }}') -and
        $JobText.Contains("UNITY_TESTS_RESULT: `${{ $LicensedJobResult }}") -and
        $JobText.Contains("FORK_PR: `${{ github.event_name == 'pull_request' && github.event.pull_request.head.repo.full_name != github.repository }}") -and
        $JobText.Contains("DEPENDABOT_PR: `${{ github.event_name == 'pull_request' && github.event.pull_request.user.login == 'dependabot[bot]' }}") -and
        $JobText.Contains('if [ "${FORK_PR}" = "true" ] || [ "${DEPENDABOT_PR}" = "true" ]; then') -and
        $JobText.Contains('test "${RUNNER_PREFLIGHT_RESULT}" = skipped') -and
        $JobText.Contains('test "${UNITY_TESTS_RESULT}" = skipped') -and
        $JobText.Contains('test "${RUNNER_PREFLIGHT_RESULT}" = success') -and
        $JobText.Contains('test "${UNITY_TESTS_RESULT}" = success') -and
        -not $JobText.Contains('continue-on-error')
    )
}

$supersededGateContracts = @(
    @{
        Name = 'matrix-config exposes the superseded output'
        Ok = $matrixConfigJob -match '(?m)^      superseded:\s*\$\{\{\s*steps\.superseded\.outputs\.superseded\s*\}\}\s*$'
        Message = 'matrix-config must expose a `superseded` output wired to the detection step so every licensed tier can gate on it.'
    },
    @{
        Name = 'matrix-config detects a superseded head on a hosted runner'
        Ok = $supersededStep.Success -and $supersededStep.Value -match '(?m)^        id: superseded\s*$'
        Message = 'matrix-config must carry a "Detect superseded pull request head" step with id `superseded`.'
    },
    @{
        Name = 'superseded detection compares the queued head against the live head'
        Ok = (
            $supersededStep.Success -and
            $supersededStep.Value.Contains('PR_NUMBER: ${{ github.event.pull_request.number }}') -and
            $supersededStep.Value.Contains('EXPECTED_HEAD_SHA: ${{ github.event.pull_request.head.sha }}') -and
            $supersededStep.Value.Contains('.head.sha')
        )
        Message = 'The superseded detection step must compare the run''s queued head SHA against the pull request''s live head SHA.'
    },
    @{
        # Counting the two values is not enough -- swapping which BRANCH writes
        # which value keeps the counts identical while inverting the whole
        # guarantee. Bind them to position instead: every early exit writes
        # false, and only the step's final, unconditional write says true. Any
        # branch that reports superseded before the comparison has run then
        # lands a `true` ahead of the last write and fails here.
        Name = 'superseded detection fails open'
        Ok = $supersededDecisions.Count -ge 4 -and
        $supersededDecisions[-1] -eq 'true' -and
        @($supersededDecisions[0..($supersededDecisions.Count - 2)] | Where-Object { $_ -ne 'false' }).Count -eq 0
        Message = 'The superseded detection step must fail OPEN: every early exit (not a pull request, unresolvable head, head unchanged) must write superseded=false, and only the final unconditional write may say true, so validation is never skipped by an API hiccup.'
    },
    @{
        # `gh api --jq '.head.sha'` prints the literal "null" and exits 0 when
        # the field is absent, and "null" compares unequal to any real SHA. An
        # emptiness check alone would turn that anomaly into a skipped run.
        Name = 'superseded detection validates the resolved head shape'
        Ok = $supersededStep.Success -and $supersededStep.Value -match '\[0-9a-f\]'
        Message = 'The superseded detection step must validate that the resolved head looks like a SHA, not merely that it is non-empty, so an API response without the field cannot skip the licensed tiers.'
    },
    @{
        Name = 'Unity CI Success still requires the hosted gates when superseded'
        Ok = (
            $workflowContent -match '(?m)^            if \[ "\$\{MATRIX_CONFIG_RESULT\}" != "success" \] \|\| \[ "\$\{RUNNER_PREFLIGHT_RESULT\}" != "success" \]; then\s*$'
        )
        Message = 'The superseded short-circuit must still require matrix-config and runner-preflight to have succeeded. Both jobs run to completion regardless of supersession -- matrix-config goes on to lint the test-project module manifest -- and a failed job still publishes its outputs, so waiving them would report green for a bogus UPM module id or an offline runner fleet.'
    },
    @{
        Name = 'Unity CI Success treats a superseded run as a clean no-op'
        Ok = (
            $workflowContent.Contains('MATRIX_CONFIG_SUPERSEDED: ${{ needs.matrix-config.outputs.superseded }}') -and
            $workflowContent -match '(?m)^          if \[ "\$\{MATRIX_CONFIG_SUPERSEDED\}" = "true" \] \|\| \[ "\$\{LATE_SUPERSEDED\}" = "true" \]; then\s*$'
        )
        Message = 'unity-ci-success must exit 0 for a superseded run: it never ran the licensed tiers and its check belongs to the head SHA it was queued for, so it can neither gate nor authorize the current head.'
    },
    @{
        # Enrollment contract: a Dependabot pull request draws from a separate
        # secret store, so it must stay unlicensed BY SKIPPING, not by probing
        # credentials at run time. The old `id: credentials` probe output was
        # removed intentionally: a same-repository run is expected to hold the
        # organization credential set, and a run without it fails closed at the
        # preflight. The trusted-revision guard now lives in the job-level `if:`
        # and the availability action runs unconditionally inside the job.
        Name = 'runner-preflight carries the job-level trusted-revision guard with no credentials probe'
        Ok = (
            $unityTestsRunnerPreflightJob -match "(?m)^\s+if:\s*\`$\{\{ github\.event\.pull_request\.user\.login != 'dependabot\[bot\]' && \(github\.event_name != 'pull_request' \|\| github\.event\.pull_request\.head\.repo\.full_name == github\.repository\) \}\}\s*$" -and
            $benchmarksRunnerPreflightJob -match "(?m)^\s+if:\s*\`$\{\{ github\.event\.pull_request\.user\.login != 'dependabot\[bot\]' && \(github\.event_name != 'pull_request' \|\| github\.event\.pull_request\.head\.repo\.full_name == github\.repository\) \}\}\s*$" -and
            -not $unityTestsRunnerPreflightJob.Contains('id: credentials') -and
            -not $unityTestsRunnerPreflightJob.Contains('steps.credentials') -and
            -not $unityTestsRunnerPreflightJob.Contains('org-credentials') -and
            -not $workflowContent.Contains('HAS_ORG_CREDENTIALS')
        )
        Message = 'runner-preflight must skip on Dependabot and fork pull requests through its job-level guard and run its single approved availability action unconditionally inside the job. The removed credentials probe must stay removed: reintroducing it would put licensing credentials into an unlicensed job''s scope and hide the skip behind a runtime boolean.'
    },
    @{
        # Enrollment contract (Workflow contract item 10): each aggregate is a
        # single-step hosted job carrying the central trusted-skip script shape.
        # It green-reports ONLY an exact untrusted skip (fork or Dependabot PR)
        # or full success, so a Dependabot PR stays green while a failure,
        # cancellation, or unexpected skip of a licensed tier turns red.
        Name = 'each licensed job has a hosted trusted-skip aggregate'
        Ok = (
            (Test-TrustedSkipAggregateJobText -JobText $jobTexts['unity-tests-aggregate'] -LicensedJobResult "needs.unity-tests.result" -AllowHistoricalReadback) -and
            (Test-TrustedSkipAggregateJobText -JobText $jobTexts['unity-tests-single-threaded-aggregate'] -LicensedJobResult "needs.unity-tests-single-threaded.result" -AllowHistoricalReadback) -and
            (Test-TrustedSkipAggregateJobText -JobText $jobTexts['unity-measurements-aggregate'] -LicensedJobResult "needs.unity-measurements.result") -and
            (Test-TrustedSkipAggregateJobText -JobText $benchmarksAggregateJobText -LicensedJobResult "needs.benchmarks.result")
        )
        Message = 'Each licensed job must be covered by a single-step always-reporting aggregate that binds RUNNER_PREFLIGHT_RESULT and UNITY_TESTS_RESULT to the exact needs results and accepts only a selected success or an expected skip. Any other script shape hides a skipped or cancelled licensed tier.'
    },
    @{
        # A same-repository Dependabot PR skips runner-preflight (job-level
        # guard), which skips every licensed tier with it, while matrix-config
        # still runs on a hosted runner. The verdict must green-report that
        # exact shape and nothing else -- an unexpected result stays an error.
        Name = 'Unity CI Success green-reports an unlicensed Dependabot pull request'
        Ok = (
            $workflowContent.Contains('DEPENDABOT_PR: ${{ github.event.pull_request.user.login == ''dependabot[bot]'' }}') -and
            $workflowContent.Contains('Dependabot PR, but the hosted matrix gate did not pass') -and
            $workflowContent.Contains('Unexpected Unity CI job result for an intentionally unlicensed Dependabot PR') -and
            $workflowContent.Contains('Dependabot PR intentionally omitted licensed Unity jobs.')
        )
        Message = 'unity-ci-success must exit 0 for a same-repository Dependabot pull request only when matrix-config succeeded and every licensed tier plus runner-preflight skipped. Any other result is an error, so the documented Dependabot green path cannot mask a broken gate.'
    }
)
foreach ($licensedJobId in $licensedJobIds) {
    $supersededGateContracts += @{
        Name = "licensed job '$licensedJobId' skips when superseded"
        Ok = (
            $jobTexts.ContainsKey($licensedJobId) -and
            [string]$jobTexts[$licensedJobId] -match "needs\.matrix-config\.outputs\.superseded\s*!=\s*'true'"
        )
        Message = "Licensed job '$licensedJobId' must skip when matrix-config reports the pull request head has moved on, so a superseded run never queues for the self-hosted Unity seat."
    }
}
# The stuck-job watchdog reported success on every cycle from #315 through #328
# while never evaluating a single queued run: `orgs/{owner}/actions/runners`
# needs admin:org, GITHUB_TOKEN 403s, the repo-scoped fallback does not list
# org-level runners, and the handler exited 0. A permanently green workflow that
# is structurally blind is the same silent-failure class #328 was opened for.
$watchdogPath = Join-Path $repoRoot '.github/workflows/stuck-job-watchdog.yml'
if (-not (Test-Path -LiteralPath $watchdogPath)) {
    Write-Host "::error::Stuck job watchdog workflow not found: $watchdogPath"
    $failed = $true
} else {
    $watchdogContent = Get-Content -LiteralPath $watchdogPath -Raw
    $readerTokenStep = Get-UnityWorkflowStepText -JobText $watchdogContent -StepName 'Mint an org-scoped runner-inventory token'
    $releaseContent = Get-Content -LiteralPath (Join-Path $repoRoot '.github/workflows/release-prepare.yml') -Raw
    $releaseTokenStep = Get-UnityWorkflowStepText -JobText $releaseContent -StepName 'Generate auto-commit GitHub App token'
    $wikiContent = Get-Content -LiteralPath (Join-Path $repoRoot '.github/workflows/deploy-wiki.yml') -Raw
    $wikiTokenStep = Get-UnityWorkflowStepText -JobText $wikiContent -StepName 'Generate wiki publisher token'
    $benchmarkTokenStep = Get-UnityWorkflowStepText -JobText $benchmarksWorkflowContent -StepName 'Generate benchmark publisher token'
    $deprecatedBenchmarkStep = $benchmarkTokenStep.Replace('client-id:', 'app-id:')
    $deprecatedWikiStep = $wikiTokenStep.Replace('client-id:', 'app-id:')
    $deprecatedReaderStep = $readerTokenStep.Replace('client-id:', 'app-id:')
    $deprecatedReleaseStep = $releaseTokenStep.Replace('client-id:', 'app-id:')
    $appTokenActionCount = 0
    foreach ($candidateWorkflow in Get-ChildItem -LiteralPath (Join-Path $repoRoot '.github/workflows') -File) {
        $candidateContent = Get-Content -LiteralPath $candidateWorkflow.FullName -Raw
        $appTokenActionCount += [regex]::Matches($candidateContent, '(?m)^\s+uses: actions/create-github-app-token@').Count
    }
    $supersededGateContracts += @(
        @{
            Name = 'watchdog reads the runner inventory with the build-lock reader App'
            Ok = (
                $watchdogContent.Contains('RUNNER_INVENTORY_TOKEN: ${{ steps.reader-token.outputs.token }}') -and
                (Test-GitHubAppTokenIdentityStepText -StepText $readerTokenStep -IdentitySecret 'BUILD_LOCK_READER_APP_ID') -and
                $watchdogContent -match 'RUNNER_INVENTORY_TOKEN[^\n]*\n[^\n]*orgs/\$\{OWNER\}/actions/runners'
            )
            Message = 'The watchdog must query orgs/{owner}/actions/runners with the build-lock reader App token. GITHUB_TOKEN lacks admin:org and 403s, and the repo-scoped fallback does not list org-level runners, so without it the audit can never see a runner.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'all pinned App token actions avoid the deprecated identity input'
            Ok = (
                $appTokenActionCount -eq 4 -and
                (Test-GitHubAppTokenIdentityStepText -StepText $benchmarkTokenStep -IdentitySecret 'AUTO_COMMIT_APP_ID') -and
                -not (Test-GitHubAppTokenIdentityStepText -StepText $deprecatedBenchmarkStep -IdentitySecret 'AUTO_COMMIT_APP_ID') -and
                (Test-GitHubAppTokenIdentityStepText -StepText $readerTokenStep -IdentitySecret 'BUILD_LOCK_READER_APP_ID') -and
                (Test-GitHubAppTokenIdentityStepText -StepText $releaseTokenStep -IdentitySecret 'AUTO_COMMIT_APP_ID') -and
                (Test-GitHubAppTokenIdentityStepText -StepText $wikiTokenStep -IdentitySecret 'AUTO_COMMIT_APP_ID') -and
                $wikiTokenStep -match '(?m)^\s+permission-contents: write\s*$' -and
                [regex]::Matches($wikiTokenStep, '(?m)^\s+permission-').Count -eq 1 -and
                -not (Test-GitHubAppTokenIdentityStepText -StepText $deprecatedWikiStep -IdentitySecret 'AUTO_COMMIT_APP_ID') -and
                -not (Test-GitHubAppTokenIdentityStepText -StepText $deprecatedReaderStep -IdentitySecret 'BUILD_LOCK_READER_APP_ID') -and
                -not (Test-GitHubAppTokenIdentityStepText -StepText $deprecatedReleaseStep -IdentitySecret 'AUTO_COMMIT_APP_ID')
            )
            Message = 'All four pinned token actions must use client-id with the existing App ID and private-key secrets, and the wiki publisher must request only contents write. The pinned implementation accepts the numeric App ID as a JWT issuer; prior app-id input shapes must fail this contract because they emit the deprecation warning.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'only a complete protected main benchmark can request publication access'
            Ok = (
                $benchmarkTokenStep.Contains("github.event_name == 'workflow_dispatch'") -and
                $benchmarkTokenStep.Contains("github.repository_id == '737391131'") -and
                $benchmarkTokenStep.Contains("github.ref == 'refs/heads/main' && github.ref_protected") -and
                $benchmarkTokenStep.Contains("needs.benchmarks-aggregate.result == 'success'") -and
                $benchmarkTokenStep.Contains("steps.assemble.outputs.complete-matrix == 'true'") -and
                $benchmarkTokenStep -match '(?m)^\s+permission-contents: write\s*$' -and
                $benchmarkTokenStep -match '(?m)^\s+permission-pull-requests: write\s*$' -and
                [regex]::Matches($benchmarkTokenStep, '(?m)^\s+permission-').Count -eq 2 -and
                $benchmarksWorkflowContent.Contains('github-token: ${{ steps.app-token.outputs.token }}') -and
                $benchmarksWorkflowContent -notmatch '(?m)^\s+(?:contents: write|persist-credentials: true)\s*$'
            )
            Message = 'Require successful canonical benchmark evidence before using the App for the results PR. Limit its grants to contents and pull requests and keep checkout credentials read-only and ephemeral.'
            File = '.github/workflows/unity-benchmarks.yml'
        },
        @{
            Name = 'App input migration retains inventory fallback and release permission boundaries'
            Ok = (
                $readerTokenStep -match '(?m)^\s+continue-on-error: true\s*$' -and
                $readerTokenStep.Contains('owner: ${{ github.repository_owner }}') -and
                $readerTokenStep -notmatch '(?m)^\s+permission-' -and
                $watchdogContent.Contains('elif gh api --paginate "orgs/${OWNER}/actions/runners?per_page=100"') -and
                $watchdogContent.Contains('elif gh api --paginate "repos/${REPO}/actions/runners?per_page=100"') -and
                $releaseTokenStep.Contains('if: ${{ !inputs.dry_run }}') -and
                $releaseTokenStep -match '(?m)^\s+permission-contents: write\s*$' -and
                $releaseTokenStep -match '(?m)^\s+permission-pull-requests: write\s*$' -and
                [regex]::Matches($releaseTokenStep, '(?m)^\s+permission-').Count -eq 2 -and
                $releaseContent.Contains('if [ -n "${AUTO_COMMIT_APP_ID:-}" ] && [ -n "${AUTO_COMMIT_APP_PRIVATE_KEY:-}" ]; then')
            )
            Message = 'Missing or expired reader credentials must remain a tolerated mint failure followed by the existing inventory lookup and fail-closed guard. The release token must retain the dry-run credential gate and only contents/pull-request write grants.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'watchdog fails closed on an unreadable runner inventory'
            Ok = $watchdogContent -match '(?ms)could not read the runner inventory.*?flush_summary_and_exit 1'
            Message = 'The watchdog must exit non-zero when it cannot read the runner inventory. Exiting 0 is what let it report success on every cycle while evaluating nothing -- a blind watchdog must be red, because a green check is exactly what stopped anyone from noticing.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'watchdog recognizes a cancelled run whose every step succeeded'
            Ok = (
                $watchdogContent -match '(?ms)select\(\.conclusion == "cancelled"\).*?select\(\(\(\.steps // \[\]\) \| length\) > 0\).*?select\(all\(\(\.steps // \[\]\)\[\]; \.conclusion == "success"\)\)' -and
                $watchdogContent.Contains('actions/runs/${run_id}/rerun')
            )
            Message = 'The watchdog must detect issue #342 by its signature -- a job with conclusion "cancelled" whose step list is non-empty and every step succeeded -- and recover it with POST actions/runs/{id}/rerun. Requiring a non-empty step list is what keeps a deliberate cancel, whose in-flight step is itself cancelled, from being re-run automatically.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'watchdog checks for green-step cancels before the clean-queue early exit'
            Ok = (
                $watchdogContent.IndexOf('1b. Recover runs GitHub reported `cancelled`') -ge 0 -and
                $watchdogContent.IndexOf('1b. Recover runs GitHub reported `cancelled`') -lt $watchdogContent.IndexOf('Queue is clean. No action.')
            )
            Message = 'The green-step recovery must run before the queued-run scan. That scan exits the whole step as soon as the queue is clean, which is the normal state, so recovery placed after it would almost never execute.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            Name = 'watchdog bounds automatic re-runs'
            Ok = (
                $watchdogContent -match 'MAX_RERUNS_PER_DAY:\s*"\d+"' -and
                $watchdogContent -match 'MAX_RERUN_ATTEMPT:\s*"\d+"' -and
                $watchdogContent.Contains('(.run_attempt // 1) <= $maxAttempt') -and
                $watchdogContent.Contains('rerun-${run_id}.json')
            )
            Message = 'Automatic re-runs must be bounded twice: by run_attempt (a re-run that lands in the same cancelled state escalates to a human instead of looping on every delivered tick) and by a per-run daily cap in its own state file. The cap file must be distinct from the cancel state file, whose reader falls back to a .reruns key and would otherwise consume the cancel budget.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        },
        @{
            # Measured over 300 runs (#448): 288 cron requests a day produce 65.5
            # delivered runs, a median gap of 21.3 min and a maximum of 58.5. So the
            # requested interval understates the real one by roughly four times, and a
            # cadence chosen against the cron alone would silently exceed the only
            # window in which an all-green cancelled run (#342) can still be recovered.
            Name = 'watchdog cadence leaves room inside the re-run recovery window'
            Ok = (Test-WatchdogCadenceFitsRecoveryWindow -Content $watchdogContent -ThrottleFactor 4)
            Message = 'The watchdog schedule must satisfy (slowest cron interval x 4) < MAX_RERUN_AGE_SECONDS. GitHub delivers roughly one run per four requested ticks, so a cron of 15 minutes is already an hour of real latency -- and at an hour a run cancelled with every step green ages out of the recovery window between two ticks, which is the one failure this workflow exists to repair automatically. Every schedule must be written as "*/N * * * *" (quoted or not) with N of at least 1, because that is the only form whose delivered gap this can reason about; a fixed-time cron fails closed here rather than being waved through.'
            File = '.github/workflows/stuck-job-watchdog.yml'
        }
    )
}

foreach ($contract in $supersededGateContracts) {
    $contractFile = if ($contract.ContainsKey('File')) { $contract.File } else { '.github/workflows/unity-tests.yml' }
    if (-not $contract.Ok) {
        Write-Host "::error file=$contractFile::Workflow recovery contract failed ($($contract.Name)): $($contract.Message)"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked workflow recovery contract '$($contract.Name)'."
    }
}

$prAcquireIdentityInputsAreExact = Test-PrCapableAcquireIdentityInputs `
    -WorkflowContent $workflowContent `
    -Jobs $jobTexts
$prAcquireMutationProofsRejectDrift = $true
foreach ($expectedInput in @(
        'github-token: ${{ github.token }}',
        'pull-request-number: ${{ github.event.pull_request.number }}',
        'expected-head-sha: ${{ github.event.pull_request.head.sha }}'
    )) {
    $mutatedJobs = @{}
    foreach ($job in $jobTexts.GetEnumerator()) {
        $mutatedJobs[$job.Key] = [string]$job.Value
    }

    $mutationTarget = [string]$mutatedJobs['unity-tests']
    $acquireStep = [regex]::Match(
        $mutationTarget,
        '(?ms)^      - name: Acquire organization Unity lock\s*$.*?(?=^      - name:|\z)'
    )
    $inputLine = "          $expectedInput"
    $inputIndex = $acquireStep.Value.IndexOf($inputLine, [StringComparison]::Ordinal)
    if (-not $acquireStep.Success -or $inputIndex -lt 0) {
        $prAcquireMutationProofsRejectDrift = $false
        continue
    }

    $mutatedAcquireStep = $acquireStep.Value.Remove($inputIndex, $inputLine.Length)
    $mutatedJobs['unity-tests'] = $mutationTarget.Remove($acquireStep.Index, $acquireStep.Length).Insert(
        $acquireStep.Index,
        $mutatedAcquireStep
    )
    if (Test-PrCapableAcquireIdentityInputs -WorkflowContent $workflowContent -Jobs $mutatedJobs) {
        $prAcquireMutationProofsRejectDrift = $false
    }
}

if (-not $prAcquireIdentityInputsAreExact -or -not $prAcquireMutationProofsRejectDrift) {
    Write-Host '::error file=.github/workflows/unity-tests.yml::Every acquire step in a pull-request-capable workflow must pass the exact PR number, expected head SHA, and GitHub token; mutation proofs must reject each missing binding.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked every PR-capable acquire step binds exact PR identity and each missing-input mutation is rejected.'
}

$licensedWorkflowJobSets = @(
    @{ File = '.github/workflows/unity-tests.yml'; Jobs = $jobTexts },
    @{ File = '.github/workflows/unity-benchmarks.yml'; Jobs = $benchmarksJobTexts },
    @{ File = '.github/workflows/release.yml'; Jobs = $releaseJobTexts }
)
foreach ($workflowJobSet in $licensedWorkflowJobSets) {
    foreach ($job in $workflowJobSet.Jobs.GetEnumerator()) {
        $jobText = [string]$job.Value
        $isLicensedMatrix = (
            $jobText.Contains('Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/acquire-build-lock@') -and
            $jobText -match '(?m)^    strategy:\s*$' -and
            $jobText -match '(?m)^      matrix:\s*$'
        )
        if (-not $isLicensedMatrix) {
            continue
        }

        $failFastFalseCount = [regex]::Matches($jobText, '(?m)^      fail-fast: false\s*$').Count
        if ($failFastFalseCount -ne 1) {
            Write-Host "::error file=$($workflowJobSet.File)::Licensed matrix job '$($job.Key)' must set exactly one literal strategy.fail-fast: false so a failing leg cannot cancel a sibling Unity license holder."
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked licensed matrix job '$($job.Key)' in $($workflowJobSet.File) disables fail-fast cancellation."
        }
    }
}

# `max-parallel: 2` used to be pinned here on the theory that it matched the two
# Unity runners. It does not gate execution -- a self-hosted runner already takes
# one job at a time -- it gates *eligibility*, so every completion became a fresh
# dispatch transition, and dispatch to a self-hosted runner is the slow part.
# Measured on run 31130259492 (main, green): 16 legs, 70.9 min of work on 2
# runners against an 88 min wall clock, with a runner idle for 13.4 min while four
# legs sat queued. Sibling repos were not on the runners in that window and the
# organization Unity lock acquired in 2-4 s on every leg, so the cap is the only
# remaining explanation. The contract is now the inverse: no cap.
$unityMatrixJobsWithParallelismCap = @()
foreach ($capJob in $licensedJobIds) {
    if (-not $jobTexts.ContainsKey($capJob)) {
        $unityMatrixJobsWithParallelismCap += "$capJob (missing)"
    }
    elseif ([string]$jobTexts[$capJob] -match '(?m)^\s+max-parallel:') {
        $unityMatrixJobsWithParallelismCap += $capJob
    }
}
if (-not $benchmarksJobTexts.ContainsKey('benchmarks')) {
    $unityMatrixJobsWithParallelismCap += 'benchmarks (missing)'
}
elseif ([string]$benchmarksJobTexts['benchmarks'] -match '(?m)^\s+max-parallel:') {
    $unityMatrixJobsWithParallelismCap += 'benchmarks'
}
if ($unityMatrixJobsWithParallelismCap.Count -gt 0) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Unity self-hosted matrix jobs must not cap max-parallel: it limits matrix eligibility rather than execution, so each completion becomes a slow self-hosted dispatch transition and both runners idle with legs queued. Concurrency is already bounded by the runner pool and the organization Unity lock. Offending: $($unityMatrixJobsWithParallelismCap -join ', '). Keep .github/workflows/unity-benchmarks.yml in sync."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity matrix jobs leave every leg immediately eligible for the self-hosted runners."
}

$unityLockCleanupIsGated = (
    (Test-UnityLockCleanupIsGated `
            -Jobs $jobTexts `
            -WorkflowFile '.github/workflows/unity-tests.yml' `
            -LicensedWorkStepNames @{
                'unity-tests' = @('Run EditMode tests', 'Run PlayMode tests', 'Run Standalone tests', 'Export Unity package smoke artifact', 'Run additional native acceptance')
                'unity-measurements' = @('Run additional native acceptance')
                'unity-tests-single-threaded' = @('Run EditMode tests (SINGLE_THREADED)', 'Run PlayMode tests (SINGLE_THREADED)')
            }) -and
    (Test-UnityLockCleanupIsGated `
            -Jobs $benchmarksJobTexts `
            -WorkflowFile '.github/workflows/unity-benchmarks.yml' `
            -LicensedWorkStepNames @{ benchmarks = 'Run Unity Test Runner' })
)
if (-not $unityLockCleanupIsGated) {
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity lock cleanup runs only after acquisition and before release."
}

$centralReturnUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/return-unity-license@$centralReturnActionCommit"
$testCentralReturnCalls = [regex]::Matches($workflowContent, [regex]::Escape("uses: $centralReturnUses")).Count
$benchmarkCentralReturnCalls = [regex]::Matches(($benchmarksWorkflowLines -join "`n"), [regex]::Escape("uses: $centralReturnUses")).Count
if ($testCentralReturnCalls -ne $licensedJobIds.Count -or $benchmarkCentralReturnCalls -ne 1) {
    Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::All Windows licensed callers must use the immutable central return executor (tests=$testCentralReturnCalls, benchmarks=$benchmarkCentralReturnCalls)."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked all Windows licensed callers use the central return executor.'
}

$dockerCompletionIndex = $runUnityDockerContent.IndexOf(
    'echo "==> Unity command finished with exit code: ${EXIT_CODE}"',
    [StringComparison]::Ordinal
)
$dockerReturnIndex = if ($dockerCompletionIndex -ge 0) {
    $runUnityDockerContent.IndexOf(
        'return_serial_license || true',
        $dockerCompletionIndex,
        [StringComparison]::Ordinal
    )
} else {
    -1
}
if (
    $dockerCompletionIndex -lt 0 -or
    $dockerReturnIndex -le $dockerCompletionIndex -or
    -not $runUnityDockerContent.Contains(
        'docker rm -f "${UNITY_CONTAINER_NAME}" >/dev/null || true',
        [StringComparison]::Ordinal
    )
) {
    Write-Host '::error file=scripts/unity/run-unity-docker.sh::Docker completion status must be emitted before serial return so exit_return_rc remains the final non-empty evidence line.'
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked Docker return evidence ends with the exit_return_rc attestation, including silent EXIT-trap removal.'
}

$centralGateUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/require-confirmed-unity-cleanup@$centralCleanupGateCommit"
$centralClassifierUses = "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/classify-unity-cleanup-evidence@$centralCleanupClassifierCommit"
$centralLifecycleFailures = @()
$licensedLifecycleCount = 0
$centralLifecycleCount = 0
foreach ($workflowJobSet in $licensedWorkflowJobSets) {
    foreach ($job in $workflowJobSet.Jobs.GetEnumerator()) {
        [string]$jobText = $job.Value
        if (-not $jobText.Contains('Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/acquire-build-lock@')) {
            continue
        }
        $licensedLifecycleCount += 1
        $returnIndex = $jobText.IndexOf('- name: Return Unity license', [StringComparison]::Ordinal)
        $classifierIndex = $jobText.IndexOf('- name: Classify Unity cleanup evidence', [StringComparison]::Ordinal)
        $releaseIndex = $jobText.IndexOf('- name: Release organization Unity lock', [StringComparison]::Ordinal)
        $gateIndex = $jobText.IndexOf('- name: Require confirmed Unity cleanup', [StringComparison]::Ordinal)
        $deleteIndex = $jobText.IndexOf('- name: Delete private Unity cleanup evidence', [StringComparison]::Ordinal)
        if ($jobText.Contains("uses: $centralReturnUses")) {
            $centralLifecycleCount += 1
        }
        $lifecycleIsOrdered = (
            $returnIndex -ge 0 -and
            $classifierIndex -gt $returnIndex -and
            $releaseIndex -gt $classifierIndex -and
            $gateIndex -gt $releaseIndex -and
            $deleteIndex -lt 0
        )
        $releaseAndGateAreExact = (
            $jobText -match ('(?ms)- name: Classify Unity cleanup evidence\s*\r?\n\s+id: cleanup_classification\s*\r?\n\s+if: \$\{\{ always\(\) && steps\.unity_lock\.outputs\.acquired == ''true'' \}\}.*?uses: ' + [regex]::Escape($centralClassifierUses) + '.*?return-log-digest: \$\{\{ steps\.return_unity_license\.outputs\.return-log-digest \}\}') -and
            $jobText -match '(?ms)- name: Release organization Unity lock\s*\r?\n\s+id: release_unity_lock\s*\r?\n\s+if: always\(\).*?resource-cleanup-status: \$\{\{ steps\.cleanup_classification\.outputs\.resource-cleanup-status \}\}.*?resource-health: \$\{\{ steps\.cleanup_classification\.outputs\.resource-health \}\}.*?resource-reason: \$\{\{ steps\.cleanup_classification\.outputs\.resource-reason \}\}' -and
            $jobText.Contains("uses: $centralGateUses") -and
            $jobText.Contains("classification-complete: `${{ steps.cleanup_classification.outputs.classification-complete }}") -and
            $jobText.Contains("cleanup-status: `${{ steps.cleanup_classification.outputs.resource-cleanup-status }}") -and
            $jobText.Contains("release-outcome: `${{ steps.release_unity_lock.outcome }}") -and
            $jobText.Contains("cleanup-result: `${{ steps.release_unity_lock.outputs.cleanup-result }}") -and
            $jobText.Contains("reservation-state: `${{ steps.release_unity_lock.outputs.reservation-state }}") -and
            $jobText.Contains("incident-id: `${{ steps.release_unity_lock.outputs.incident-id }}")
        )
        $privateEvidenceContractIsExact = -not $jobText.Contains('- name: Delete private Unity cleanup evidence')
        $returnOwnershipIsExact = $jobText.Contains('UH_CENTRAL_LICENSE_RETURN: "true"')
        if (-not $lifecycleIsOrdered -or -not $releaseAndGateAreExact -or -not $privateEvidenceContractIsExact -or -not $returnOwnershipIsExact) {
            $centralLifecycleFailures += "$($workflowJobSet.File):$($job.Key)"
        }
    }
}
if (
    $licensedLifecycleCount -ne ($licensedJobIds.Count + $benchmarkCentralReturnCalls) -or
    $centralLifecycleCount -ne $licensedLifecycleCount -or
    $centralLifecycleFailures.Count -gt 0
) {
    Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::All licensed jobs must preserve central return -> digest classifier -> release -> gate with classifier-owned evidence deletion. Total=$licensedLifecycleCount Central=$centralLifecycleCount Failures=$($centralLifecycleFailures -join ', ')."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked all $licensedLifecycleCount central Windows cleanup lifecycles."
}

$preActivationReturnGuardIndex = $runCiTestsContent.IndexOf('if ($hasLicenseCreds -and -not $reuseLicenseSession) {', [StringComparison]::Ordinal)
$preActivationReturnIndex = $runCiTestsContent.IndexOf('Invoke-UnityLicenseReturn -EditorPath', $preActivationReturnGuardIndex + 1, [StringComparison]::Ordinal)
$activationGuardIndex = $runCiTestsContent.IndexOf('if ($hasLicenseCreds -and -not $reuseLicenseSession) {', $preActivationReturnGuardIndex + 1, [StringComparison]::Ordinal)
$activationIndex = $runCiTestsContent.IndexOf('Invoke-UnityLicenseActivate -EditorPath', $activationGuardIndex + 1, [StringComparison]::Ordinal)
$finalReturnGuardIndex = $runCiTestsContent.IndexOf('if ($hasLicenseCreds -and -not $centralReturnOwnsLicense) {', $activationIndex + 1, [StringComparison]::Ordinal)
$finalReturnIndex = $runCiTestsContent.IndexOf('Invoke-UnityLicenseReturn -EditorPath', $finalReturnGuardIndex + 1, [StringComparison]::Ordinal)
$centralReturnOwnershipContract = (
    $runCiTestsContent.Contains('$centralReturnOwnsLicense = [string]::Equals(') -and
    $runCiTestsContent.Contains('Read-UnityLicenseSession -Path $LicenseSessionPath') -and
    $runCiTestsContent.IndexOf('Complete-UnityLicenseSession -Path', $activationIndex + 1, [StringComparison]::Ordinal) -gt $activationIndex -and
    $preActivationReturnGuardIndex -ge 0 -and
    $preActivationReturnIndex -gt $preActivationReturnGuardIndex -and
    $activationGuardIndex -gt $preActivationReturnIndex -and
    $activationIndex -gt $activationGuardIndex -and
    $finalReturnGuardIndex -gt $activationIndex -and
    $finalReturnIndex -gt $finalReturnGuardIndex -and
    [regex]::Matches($runCiTestsContent, 'Invoke-UnityLicenseReturn -EditorPath').Count -eq 2 -and
    [regex]::Matches($runCiTestsContent, 'Invoke-UnityLicenseActivate -EditorPath').Count -eq 1
)
if (-not $centralReturnOwnershipContract) {
    Write-Host "::error file=scripts/unity/run-ci-tests.ps1::The central lifecycle must preserve pre-activation reclaim but suppress repository-local finally-return so the immutable central executor owns the single post-activation return and does not quarantine a redundant 400006."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked central lifecycle callers leave the single authoritative return to the central executor.'
}

function Test-NativeExportFleet {
    param([string]$Job, [string]$Preflight)

    $stageIndex = $Job.IndexOf('uv run --project scripts/python~ --locked --no-dev python scripts/unity/stage_unitypackage.py', [StringComparison]::Ordinal)
    $acquireIndex = $Job.IndexOf('- name: Acquire organization Unity lock', [StringComparison]::Ordinal)
    $exportIndex = $Job.IndexOf("-TestMode 'export'", [StringComparison]::Ordinal)
    $cleanupGate = [regex]::Match($Job, '(?ms)^      - name: Require confirmed Unity cleanup\s*$.*?(?=^      - |\z)')
    $authoredSteps = @([regex]::Matches($Job, '(?m)^      - (?<step>.+)$'))
    return (
        $Job.Contains('runs-on: [self-hosted, Windows, RAM-64GB]') -and
        $Job.Contains('      - runner-preflight') -and
        (Test-UnityRunnerPreflightLabels -JobText $Preflight -AllowHistoricalReadback) -and
        $Preflight.Contains("uses: $runnerPreflightAction # $runnerAvailabilityActionVersion") -and
        $stageIndex -ge 0 -and $acquireIndex -gt $stageIndex -and $exportIndex -gt $acquireIndex -and
        $Job.Contains('UH_CENTRAL_LICENSE_RETURN: "true"') -and
        $Job.Contains('-ExportPackagePath ') -and
        $Job.Contains('uses: ' + $centralReturnUses) -and
        $cleanupGate.Success -and
        $cleanupGate.Value -match '(?m)^        if: always\(\)\s*$' -and
        $cleanupGate.Value -notmatch '(?m)^        continue-on-error:' -and
        $cleanupGate.Value.Contains('uses: ' + $centralGateUses) -and
        $authoredSteps.Count -gt 0 -and
        $authoredSteps[-1].Groups['step'].Value.Trim() -eq 'name: Require confirmed Unity cleanup' -and
        -not $Job.Contains('run-unity-docker') -and
        -not $Job.Contains('uses: ./.github/actions/return-unity-license')
    )
}

foreach ($exportContract in @(
        @{ Job = [string]$jobTexts['unity-tests']; Preflight = [string]$jobTexts['runner-preflight']; Name = 'selected-modes' }
    )) {
    if (-not (Test-NativeExportFleet -Job $exportContract.Job -Preflight $exportContract.Preflight)) {
        Write-Host "::error::The $($exportContract.Name) export must stage the release payload before native activation on the preflighted Windows fleet and finish with an unconditional central cleanup gate."
        $failed = $true
    }
    if (Test-NativeExportFleet -Job ($exportContract.Job + "`n      - uses: actions/checkout@unreviewed`n") -Preflight $exportContract.Preflight) {
        Write-Host "::error::Native export gate accepted an authored step after terminal cleanup: $($exportContract.Name)"
        $failed = $true
    }
    foreach ($mutation in @(
            @{ From = 'runs-on: [self-hosted, Windows, RAM-64GB]'; To = 'runs-on: ubuntu-latest'; Target = 'Job' },
            @{ From = '      - runner-preflight'; To = '      - no-preflight'; Target = 'Job' },
            @{ From = 'uv run --project scripts/python~ --locked --no-dev python scripts/unity/stage_unitypackage.py'; To = 'node scripts/unity/create-test-project.js'; Target = 'Job' },
            @{ From = "-TestMode 'export'"; To = "-TestMode 'editmode'"; Target = 'Job' },
            @{ From = 'UH_CENTRAL_LICENSE_RETURN: "true"'; To = 'UH_CENTRAL_LICENSE_RETURN: "false"'; Target = 'Job' },
            @{ From = "uses: $centralReturnUses"; To = 'uses: ./.github/actions/return-unity-license'; Target = 'Job' },
            @{ From = "- name: Require confirmed Unity cleanup`n        if: always()"; To = "- name: Require confirmed Unity cleanup`n        if: success()"; Target = 'Job' },
            @{ From = '- name: Require confirmed Unity cleanup'; To = "- name: Require confirmed Unity cleanup`n        continue-on-error: true"; Target = 'Job' },
            @{ From = [regex]::Match($exportContract.Preflight, '(?m)^          required-label-sets: [^\r\n]+').Value.Trim(); To = 'required-label-sets: ''[["self-hosted","Linux"]]'''; Target = 'Preflight' }
        )) {
        $candidate = @{ Job = $exportContract.Job; Preflight = $exportContract.Preflight }
        if ([string]::IsNullOrWhiteSpace($mutation.From) -or -not $candidate[$mutation.Target].Contains($mutation.From)) {
            Write-Host "::error::Native export mutation has no subject: $($exportContract.Name), $($mutation.From)"
            $failed = $true
            continue
        }
        $candidate[$mutation.Target] = $candidate[$mutation.Target].Replace($mutation.From, $mutation.To)
        if (Test-NativeExportFleet @candidate) {
            Write-Host "::error::Native export gate accepted mutation: $($exportContract.Name), $($mutation.From)"
            $failed = $true
        }
    }
}

$sharedDiagnosticEvidenceFailures = @()
foreach ($sharedDiagnosticJob in @(
        @{
            File = '.github/workflows/unity-tests.yml'
            Text = [string]$jobTexts['unity-tests']
            Upload = 'Upload Unity package export smoke diagnostics'
        }
    )) {
    $gateIndex = $sharedDiagnosticJob.Text.IndexOf('- name: Require confirmed Unity cleanup', [StringComparison]::Ordinal)
    $dumpIndex = $sharedDiagnosticJob.Text.IndexOf('- name: Dump Unity export log tail on failure or cancellation', [StringComparison]::Ordinal)
    $redactIndex = $sharedDiagnosticJob.Text.IndexOf('- name: Redact credentials from Unity artifacts', [StringComparison]::Ordinal)
    $uploadIndex = $sharedDiagnosticJob.Text.IndexOf("- name: $($sharedDiagnosticJob.Upload)", [StringComparison]::Ordinal)
    $deleteIndex = $sharedDiagnosticJob.Text.IndexOf('- name: Delete private Unity cleanup evidence', [StringComparison]::Ordinal)
    if (
        $dumpIndex -lt 0 -or
        $redactIndex -le $dumpIndex -or
        $uploadIndex -le $redactIndex -or
        $gateIndex -le $uploadIndex -or
        $deleteIndex -ge 0
    ) {
        $sharedDiagnosticEvidenceFailures += $sharedDiagnosticJob.File
    }
}
if ($sharedDiagnosticEvidenceFailures.Count -gt 0) {
    Write-Host "::error file=scripts/tests/test-unity-workflow-matrix-contract.ps1::Native export diagnostics must be dumped, redacted and uploaded before the terminal gate; private cleanup evidence belongs only to the central classifier. Failures=$($sharedDiagnosticEvidenceFailures -join ', ')."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked native export diagnostics remain separate from centrally owned cleanup evidence.'
}

# The central cleanup policy is also *checked out* so its runtime can be diffed against ours. That
# ref is a `with:` input, which Dependabot never bumps, so a literal SHA there survives a bump and
# quietly makes the parity test validate the version we stopped using -- a silent pass, not a red
# check. Both the workflow and scripts/tests/test-portable-cleanup-classifier.js must derive it.
#
# The workflow that owns the checkout is FOUND, not named. Naming it is the same defect this file
# exists to prevent one level up: the checkout used to live in pwsh-invocations-lint.yml, that
# workflow was consolidated away, and a hard-coded path would have failed on the filename rather
# than on the thing being asserted.
$policyCheckoutWorkflows = @(
    Get-ChildItem -LiteralPath (Join-Path $repoRoot '.github/workflows') -Filter '*.yml' -File |
        Sort-Object Name |
        Where-Object {
            (Get-Content -LiteralPath $_.FullName -Raw) -match
                '(?m)^\s+repository:\s+Ambiguous-Interactive/ambiguous-organization-build-lock\s*$'
        }
)
if ($policyCheckoutWorkflows.Count -eq 0) {
    Write-Host '::error::No workflow checks out the central cleanup policy, so the parity gate cannot run anywhere.'
    $failed = $true
}
foreach ($policyCheckoutWorkflow in $policyCheckoutWorkflows) {
    $relativePolicyPath = ".github/workflows/$($policyCheckoutWorkflow.Name)"
    $policyCheckoutWorkflowContent = Get-Content -LiteralPath $policyCheckoutWorkflow.FullName -Raw
    $policyPinIsDerived = (
        $policyCheckoutWorkflowContent -match '(?m)^\s+run:\s*\|\s*$[\s\S]*?uv run --quiet --project scripts/python~ --locked --no-dev --group metadata python scripts/build_lock_inputs\.py --resolve require-confirmed-unity-cleanup' -and
        $policyCheckoutWorkflowContent -match '(?m)^\s+ref:\s+\$\{\{ steps\.policy_pin\.outputs\.sha \}\}\s*$' -and
        $policyCheckoutWorkflowContent -notmatch '(?m)^\s+ref:\s+[0-9a-f]{40}\s*$'
    )
    if (-not $policyPinIsDerived) {
        Write-Host "::error file=$relativePolicyPath::The central cleanup policy checkout must take its ref from scripts/build_lock_inputs.py via steps.policy_pin.outputs.sha, never a literal commit SHA."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked $relativePolicyPath derives its central cleanup policy commit from the workflow pins."
    }
}

$classifierParityTestPath = Join-Path $repoRoot 'scripts/tests/test-portable-cleanup-classifier.js'
if (-not (Test-Path -LiteralPath $classifierParityTestPath)) {
    Write-Host "::error::Central cleanup parity test not found: $classifierParityTestPath"
    exit 1
}
$classifierParityTestContent = Get-Content -LiteralPath $classifierParityTestPath -Raw
$classifierParityDerivesPin = (
    $classifierParityTestContent.Contains('resolveBuildLockPin("require-confirmed-unity-cleanup", root)') -and
    $classifierParityTestContent -notmatch '[0-9a-f]{40}'
)
if (-not $classifierParityDerivesPin) {
    Write-Host "::error file=scripts/tests/test-portable-cleanup-classifier.js::The central cleanup parity test must derive the pinned policy commit through resolveBuildLockPin, never restate a literal commit SHA."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info 'Checked the central cleanup parity test derives the pinned policy commit.'
}

$unityLockUsesAppCredentials = (
    (Test-UnityLockAppConfiguration -Content $workflowContent -WorkflowFile '.github/workflows/unity-tests.yml') -and
    (Test-UnityLockAppConfiguration -Content ($benchmarksWorkflowLines -join "`n") -WorkflowFile '.github/workflows/unity-benchmarks.yml')
)
if (-not $unityLockUsesAppCredentials) {
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity lock steps use matching runner identity and GitHub App credentials."
}

$legacyOrganizationLockToken = 'ORG_BUILD_LOCK_' + 'TOKEN'
$unityLockRunbookUsesAppCredentials = (
    $runnerRunbookContent.Contains('`BUILD_LOCK_APP_ID`') -and
    $runnerRunbookContent.Contains('`BUILD_LOCK_APP_PRIVATE_KEY`') -and
    -not $runnerRunbookContent.Contains($legacyOrganizationLockToken)
)
if (-not $unityLockRunbookUsesAppCredentials) {
    Write-Host "::error file=Tests/InternalDocs/unity-runners-after-transfer.md::Unity runner runbook must provision both build-lock GitHub App secrets and must not reference the legacy organization PAT."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity runner runbook provisions GitHub App credentials for the organization build lock."
}

$slowReportBudgetCount = ([regex]::Matches($workflowContent, [regex]::Escape('-FixtureBudgetSeconds 120'))).Count
if ($slowReportBudgetCount -lt 3) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Unity slow-test reports must include a warn-only 120s fixture budget for main, standalone, and single-threaded legs."
    $failed = $true
} elseif ($VerboseOutput) {
    Write-Info "Checked Unity slow-test warn-only fixture budget contract."
}

for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^jobs:\s*$') {
        $insideJobs = $true
        continue
    }

    if (-not $insideJobs) {
        continue
    }

    $jobMatch = [regex]::Match($lines[$i], '^  ([A-Za-z0-9_-]+):\s*$')
    if (-not $jobMatch.Success) { continue }

    $jobId = $jobMatch.Groups[1].Value
    $start = $i
    $end = $lines.Count
    for ($j = $i + 1; $j -lt $lines.Count; $j++) {
        if ($lines[$j] -match '^  [A-Za-z0-9_-]+:\s*$') {
            $end = $j
            break
        }
    }

    [string[]]$jobLines = @($lines[$start..($end - 1)])
    [string]$jobText = $jobLines -join "`n"
    $jobTexts[$jobId] = $jobText
    [bool]$hasJobIf = $jobText -match '(?m)^    if:\s*'
    [bool]$hasMatrixPresenceGate = $hasJobIf -and $jobText -match "matrix-include[^`n]+!=\s*'\[\]'"
    [bool]$hasDynamicMatrixInclude = $jobText -match 'fromJSON\(needs\.[^)]+\.outputs\.matrix-include'
    [string[]]$jobNameLines = @($jobLines | Where-Object { $_ -match '^    name:\s*' })

    foreach ($jobNameLine in $jobNameLines) {
        if ($hasMatrixPresenceGate -and $hasDynamicMatrixInclude -and $jobNameLine -match '\$\{\{\s*matrix\.') {
            Write-Host "::error file=.github/workflows/unity-tests.yml,line=$($start + 1)::Job '$jobId' has a job-level if, a needs-derived dynamic matrix, and a matrix expression in its job name. Use a static job name; keep matrix values in step names, artifacts, or action labels."
            $failed = $true
        }
    }

    if ($VerboseOutput) {
        Write-Info "Checked job '$jobId' (matrix-presence-gate=$hasMatrixPresenceGate, dynamic-matrix=$hasDynamicMatrixInclude, job-name-lines=$($jobNameLines.Count))."
    }

    $i = $end - 1
}

$requiredQueuedUnityContracts = @(
    @{
        Name = 'rejects cancelled runs before dispatch'
        Pattern = '(?ms)^    if: >-\r?\n      \$\{\{\s*!cancelled\(\) &&(?:(?!^    steps:).)*?^      \}\}'
        Message = 'Queued Unity jobs must reject cancellation in the job guard before they can acquire a license; cleanup steps retain always().'
    },
    @{
        Name = 'needs matrix resolution'
        Pattern = '(?m)^      - matrix-config\s*$'
        Message = 'Queued Unity jobs must wait for matrix and source-head resolution.'
    },
    @{
        Name = 'needs runner preflight'
        Pattern = '(?m)^      - runner-preflight\s*$'
        Message = 'Queued Unity jobs must wait for runner and credential preflight.'
    },
    @{
        Name = 'requires successful matrix resolution'
        Pattern = "needs\.matrix-config\.result\s*==\s*'success'"
        Message = 'Queued Unity jobs require successful matrix and source-head resolution.'
    },
    @{
        Name = 'requires successful runner preflight'
        Pattern = "needs\.runner-preflight\.result\s*==\s*'success'"
        Message = 'Queued Unity jobs require successful runner and credential preflight.'
    }
)

foreach ($contract in $requiredQueuedUnityContracts) {
    if ($unityTestsMatrixJob -notmatch $contract.Pattern) {
        Write-Host "::error file=.github/workflows/unity-tests.yml::unity-tests $($contract.Message)"
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info "Checked unity-tests contract '$($contract.Name)'."
    }
}

if (-not $jobTexts.ContainsKey('unity-tests-single-threaded')) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Missing unity-tests-single-threaded job."
    $failed = $true
} else {
    $singleThreadedJob = $jobTexts['unity-tests-single-threaded']
    if ($singleThreadedJob -match '(?m)^      - unity-tests\s*$|needs\.unity-tests\.') {
        Write-Host '::error file=.github/workflows/unity-tests.yml::SINGLE_THREADED must enter the runner queue with the default matrix; waiting for that matrix lets newer runs move ahead of this required coverage.'
        $failed = $true
    }

    foreach ($contract in $requiredQueuedUnityContracts) {
        if ($singleThreadedJob -notmatch $contract.Pattern) {
            Write-Host "::error file=.github/workflows/unity-tests.yml::Unity workflow contract failed ($($contract.Name)): $($contract.Message)"
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked unity-tests-single-threaded contract '$($contract.Name)'."
        }
    }

    if ($jobTexts.ContainsKey('unity-tests-standalone') -or $singleThreadedJob -match 'unity-tests-standalone') {
        Write-Host "::error file=.github/workflows/unity-tests.yml::The obsolete standalone tier must not return: Standalone is a selected mode inside each version-grouped unity-tests job, and SINGLE_THREADED queues independently after preflight."
        $failed = $true
    } elseif ($VerboseOutput) {
        Write-Info 'Checked the removed standalone tier cannot be restored beside the grouped default job.'
    }
}

if ($jobTexts.ContainsKey('unitypackage-smoke')) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::The package export smoke must run inside unity-tests, not as a separate queue entry."
    $failed = $true
} elseif (-not $jobTexts.ContainsKey('unity-tests')) {
    Write-Host "::error file=.github/workflows/unity-tests.yml::Missing unity-tests job for folded package export."
    $failed = $true
} else {
    $unityTestsJob = $jobTexts['unity-tests']
    $stageStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Stage release package payload'
    $exportGateStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Require selected modes succeeded before package export'
    $exportStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Export Unity package smoke artifact'
    $dumpStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Dump Unity export log tail on failure or cancellation'
    $redactStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Redact credentials from Unity artifacts'
    $uploadStep = Get-UnityWorkflowStepText -JobText $unityTestsJob -StepName 'Upload Unity package export smoke diagnostics'
    $releaseGate = [regex]::Escape('matrix.unity-version == needs.matrix-config.outputs.release-unity-version')
    $requiredUnitypackageSmokeContracts = @(
        @{
            Name = 'stages the release payload into the selected job'
            Text = $stageStep
            Pattern = 'uv run --project scripts/python~ --locked --no-dev python scripts/unity/stage_unitypackage\.py'
            Message = 'Folded export smoke must stage the shared npm payload so Samples~ compile as release assets.'
        },
        @{
            Name = 'gates staging to the release editor leg'
            Text = $stageStep
            Pattern = $releaseGate
            Message = 'Folded export smoke staging must run only on the release editor matrix leg.'
        },
        @{
            Name = 'uses release Unity version for staging'
            Text = $stageStep
            Pattern = [regex]::Escape('UNITY_VERSION: ${{ needs.matrix-config.outputs.release-unity-version }}')
            Message = 'Folded export smoke staging must use the release Unity version source of truth.'
        },
        @{
            Name = 'gates export to the release editor leg'
            Text = $exportStep
            Pattern = $releaseGate
            Message = 'Folded export smoke must run only on the release editor matrix leg.'
        },
        @{
            Name = 'skips export when the selected-mode outcome gate fails'
            Text = $exportStep
            Pattern = [regex]::Escape("steps.selected_modes_ready_for_export.outcome == 'success'")
            Message = 'Folded export smoke must run only after the selected-mode outcome gate succeeds.'
        },
        @{
            Name = 'rejects failed continue-on-error mode outcomes before export'
            Text = $exportGateStep
            Pattern = "(?s)RUN_MODES.*EDITMODE.*PLAYMODE_HEAD.*PLAYMODE.*STANDALONE_HEAD.*STANDALONE.*ACCEPTANCE.*PROTO_ONLY_HEAD.*PROTO_ONLY.*outcome -ne 'success' -and .* -ne 'skipped'"
            Message = 'Folded export smoke must reject failed or cancelled Unity mode and head-guard outcomes while allowing intentional skips.'
        },
        @{
            Name = 'requires the organization Unity lock'
            Text = $exportStep
            Pattern = [regex]::Escape("steps.unity_lock.outputs.acquired == 'true'")
            Message = 'Folded export smoke must hold the organization Unity lock.'
        },
        @{
            Name = 'runs the native exporter with the release editor'
            Text = $exportStep
            Pattern = "(?s)UNITY_VERSION: \$\{\{ needs\.matrix-config\.outputs\.release-unity-version \}\}.*-TestMode 'export'"
            Message = 'Folded export smoke must run the native export test mode with the release editor version.'
        },
        @{
            Name = 'scopes export diagnostics to the export step outcome'
            Text = ($dumpStep + $redactStep + $uploadStep)
            Pattern = "(?s)(steps\.export_unitypackage\.outcome != 'skipped'.*){3}"
            Message = 'Folded export diagnostics must skip when the export step itself was skipped.'
        },
        @{
            Name = 'uploads export diagnostics'
            Text = $uploadStep
            Pattern = [regex]::Escape('unitypackage-smoke-diagnostics-${{ github.run_id }}-${{ github.run_attempt }}')
            Message = 'Folded export smoke must upload export diagnostics when the smoke export fails.'
        }
    )
    foreach ($contract in $requiredUnitypackageSmokeContracts) {
        if ([string]::IsNullOrWhiteSpace($contract.Text) -or $contract.Text -notmatch $contract.Pattern) {
            Write-Host "::error file=.github/workflows/unity-tests.yml::Unity workflow contract failed ($($contract.Name)): $($contract.Message)"
            $failed = $true
        } elseif ($VerboseOutput) {
            Write-Info "Checked folded package export contract '$($contract.Name)'."
        }
    }
}

if ($failed) {
    exit 1
}

Write-Host "[test-unity-workflow-matrix-contract] OK: Unity workflow and runner contracts passed." -ForegroundColor Green
exit 0
