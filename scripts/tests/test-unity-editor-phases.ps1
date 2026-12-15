#!/usr/bin/env pwsh
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$scriptRoot = Split-Path -Parent $PSScriptRoot
$libraryPath = Join-Path $scriptRoot 'unity/lib/editor-phase.ps1'
. $libraryPath

$script:passed = 0
$script:failed = 0

function Assert-That {
    param([string]$Description, [bool]$Condition)
    if ($Condition) {
        $script:passed++
    } else {
        Write-Host "  FAIL: $Description"
        $script:failed++
    }
}

function Invoke-WithConsoleCapture {
    param([scriptblock]$Action)

    $originalOut = [Console]::Out
    $captured = [System.IO.StringWriter]::new()
    [Console]::SetOut($captured)
    try {
        $result = & $Action
    } finally {
        [Console]::SetOut($originalOut)
    }
    return [pscustomobject]@{ Result = $result; Text = $captured.ToString() }
}

$captured = Invoke-WithConsoleCapture {
    $first = Invoke-UnityEditorPhase -Phase 'configure' -RequiresUdsStartup -Action { return 17 }
    $failed = $false
    try {
        Invoke-UnityEditorPhase -Phase 'test' -RequiresUdsStartup -Action { throw 'controlled phase action failure' } | Out-Null
    } catch {
        $failed = $_.Exception.Message -like '*controlled phase action failure*'
    }
    $license = Invoke-UnityEditorPhase -Phase 'license-return' -Action { return 'done' }
    [pscustomobject]@{ First = $first; Failed = $failed; License = $license }
}
$lines = @($captured.Text -split "`r?`n" | Where-Object { $_.Length -gt 0 })
$beginPattern = '^\[uh-editor-phase-v1\] begin ordinal=(\d+) id=([0-9a-f]{32}) phase=([A-Za-z0-9_.-]+) uds=(required|none)$'
$endPattern = '^\[uh-editor-phase-v1\] end ordinal=(\d+) id=([0-9a-f]{32}) phase=([A-Za-z0-9_.-]+)$'
Assert-That 'phase actions return their result' ($captured.Result.First -eq 17 -and $captured.Result.License -ceq 'done')
Assert-That 'an action exception still emits the matching end marker' $captured.Result.Failed
Assert-That 'three editor phases emit six boundary lines' ($lines.Count -eq 6)
$beginMatches = @()
$endMatches = @()
for ($index = 0; $index -lt $lines.Count; $index++) {
    if ($lines[$index] -match $beginPattern) {
        $beginMatches += [pscustomobject]@{
            Line = $lines[$index]; Index = $index; Ordinal = [int]$Matches[1]
            Id = $Matches[2]; Phase = $Matches[3]; Uds = $Matches[4]
        }
    } elseif ($lines[$index] -match $endPattern) {
        $endMatches += [pscustomobject]@{
            Line = $lines[$index]; Index = $index; Ordinal = [int]$Matches[1]
            Id = $Matches[2]; Phase = $Matches[3]
        }
    }
}
Assert-That 'every boundary line matches the machine-readable protocol' ($beginMatches.Count -eq 3 -and $endMatches.Count -eq 3)
Assert-That 'phase ordinals increase uniquely and phases carry names' (
    (($beginMatches.Ordinal -join ',') -ceq '1,2,3') -and
    (($beginMatches.Phase -join ',') -ceq 'configure,test,license-return')
)
Assert-That 'UDS startup requirement is explicit on each phase' (
    (($beginMatches.Uds -join ',') -ceq 'required,required,none')
)
Assert-That 'invocation ids are unique per editor invocation' (
    @($beginMatches.Id | Select-Object -Unique).Count -eq 3
)
Assert-That 'each begin boundary is followed by its matching end boundary' (
    $beginMatches[0].Index -eq 0 -and $endMatches[0].Index -eq 1 -and
    $beginMatches[0].Id -ceq $endMatches[0].Id -and $beginMatches[0].Ordinal -eq $endMatches[0].Ordinal -and
    $beginMatches[1].Index -eq 2 -and $endMatches[1].Index -eq 3 -and
    $beginMatches[1].Id -ceq $endMatches[1].Id -and $beginMatches[1].Ordinal -eq $endMatches[1].Ordinal -and
    $beginMatches[2].Index -eq 4 -and $endMatches[2].Index -eq 5 -and
    $beginMatches[2].Id -ceq $endMatches[2].Id -and $beginMatches[2].Ordinal -eq $endMatches[2].Ordinal
)

$tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('uh-editor-phases-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
try {
    $shell = (Get-Process -Id $PID).Path
    $childScript = Join-Path $tmpRoot 'phase-gate-child.ps1'
    $childBody = @'
param(
    [Parameter(Mandatory = $true)][string]$LibraryPath,
    [Parameter(Mandatory = $true)][string]$GateDirectory,
    [Parameter(Mandatory = $true)][string]$MarkerPath,
    [Parameter(Mandatory = $true)][string]$ResultPath
)
$ErrorActionPreference = 'Stop'
. $LibraryPath
$env:UH_EDITOR_PHASE_GATE_DIR = $GateDirectory
try {
    $result = Invoke-UnityEditorPhase -Phase 'configure' -RequiresUdsStartup -Action {
        [IO.File]::WriteAllText($MarkerPath, 'launched')
        return 7
    }
    [IO.File]::WriteAllText($ResultPath, [string]$result)
} finally {
    Remove-Item Env:\UH_EDITOR_PHASE_GATE_DIR -ErrorAction SilentlyContinue
}
'@
    Set-Content -LiteralPath $childScript -Value $childBody -Encoding utf8
    $gateDirectory = Join-Path $tmpRoot 'gate'
    New-Item -ItemType Directory -Force -Path $gateDirectory | Out-Null
    $markerPath = Join-Path $tmpRoot 'launched.txt'
    $resultPath = Join-Path $tmpRoot 'result.txt'
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($shell)
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @(
            '-NoProfile', '-File', $childScript,
            '-LibraryPath', $libraryPath,
            '-GateDirectory', $gateDirectory,
            '-MarkerPath', $markerPath,
            '-ResultPath', $resultPath
        )) {
        $startInfo.ArgumentList.Add($argument)
    }
    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $readTask = $process.StandardOutput.ReadLineAsync()
        Assert-That 'gated phase emits its begin line before waiting' $readTask.Wait(10000)
        $beginLine = if ($readTask.IsCompleted -and $null -ne $readTask.Result) { $readTask.Result } else { '' }
        Assert-That 'gated begin line is machine-readable' ($beginLine -match $beginPattern)
        $invocation = if ($beginLine -match $beginPattern) { $Matches[2] } else { '' }
        Assert-That 'the editor does not launch before the controller permit' (-not (Test-Path -LiteralPath $markerPath))
        if ($invocation) {
            [IO.File]::WriteAllText((Join-Path $gateDirectory ($invocation + '.go')), '')
        }
        $finished = $process.WaitForExit(10000)
        if (-not $finished) {
            $process.Kill($true)
        }
        Assert-That 'the gated phase finishes once the permit is granted' $finished
        $remaining = $process.StandardOutput.ReadToEnd()
        $errorText = $process.StandardError.ReadToEnd()
        Assert-That 'the gated editor launched after the permit' (
            $finished -and (Test-Path -LiteralPath $markerPath) -and
            [IO.File]::ReadAllText($markerPath) -ceq 'launched' -and
            (Test-Path -LiteralPath $resultPath) -and
            [IO.File]::ReadAllText($resultPath) -ceq '7'
        )
        Assert-That 'the gated phase emits its matching end line' (
            $finished -and $invocation -and
            $remaining -match ('\[uh-editor-phase-v1\] end ordinal=1 id=' + $invocation + ' phase=configure')
        )
        Assert-That 'the gated phase exits cleanly' (
            $finished -and $process.ExitCode -eq 0 -and [string]::IsNullOrWhiteSpace($errorText)
        )
    } finally {
        if (-not $process.HasExited) { $process.Kill($true) }
        $process.Dispose()
    }

    $runnerPath = Join-Path $scriptRoot 'unity/run-ci-tests.ps1'
    $tokens = $null
    $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile(
        $runnerPath, [ref]$tokens, [ref]$parseErrors
    )
    if ($parseErrors.Count -gt 0) { throw 'run-ci-tests.ps1 must parse.' }
    $functionNames = @(
        'Invoke-UnityEditor', 'Invoke-StandaloneBuildWithAssetDatabaseRecovery',
        'Invoke-UnityStandaloneBuildDiagnostic', 'Invoke-UnityLicenseActivate',
        'Invoke-UnityLicenseReturn', 'Invoke-UnityNativeStartupProbe'
    )
    $functionTexts = @{}
    foreach ($name in $functionNames) {
        $definition = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -eq $name
            }, $true)
        if ($null -eq $definition) { throw "Missing production function $name." }
        $functionTexts[$name] = $definition.Extent.Text
        Invoke-Expression $definition.Extent.Text
    }
    Assert-That 'every editor invocation site is wrapped in a phase boundary' (
        $functionTexts['Invoke-UnityEditor'].Contains('Invoke-UnityEditorPhase') -and
        $functionTexts['Invoke-StandaloneBuildWithAssetDatabaseRecovery'].Contains("Invoke-UnityEditorPhase -Phase 'build'") -and
        $functionTexts['Invoke-UnityStandaloneBuildDiagnostic'].Contains("Invoke-UnityEditorPhase -Phase 'build-diagnostic'") -and
        $functionTexts['Invoke-UnityLicenseActivate'].Contains("Invoke-UnityEditorPhase -Phase 'license-activate'") -and
        $functionTexts['Invoke-UnityLicenseReturn'].Contains("Invoke-UnityEditorPhase -Phase 'license-return'") -and
        $functionTexts['Invoke-UnityNativeStartupProbe'].Contains("Invoke-UnityEditorPhase -Phase 'native-startup-probe'")
    )

    function Invoke-UnityObservedEditor {
        param(
            $EditorPath, $Arguments, $TimeoutSeconds, $LogPath, $Label,
            $CompletionPattern, $CompletionGraceSeconds, $StallSeconds,
            $ProcessObservation, [switch]$StopOnAssetDatabaseStartupFailure
        )
        return @{ ExitCode = 0; TimedOut = $false; Stalled = $false }
    }
    function Write-UnityEnvironmentWarningAnnotations { param($LogPath) }
    function Write-UnityCatastrophicErrorAnnotations { param($LogPath) }
    function Write-UnityMissingModuleAnnotations { param($LogPath) }
    $argumentCases = @(
        @{ Name = 'configure'; Arguments = @('-executeMethod', 'UhCiTestConfigurator.Apply'); Expected = 'configure' },
        @{ Name = 'export'; Arguments = @('-executeMethod', 'UnityHelpersPackageExporter.Export'); Expected = 'export' },
        @{ Name = 'test'; Arguments = @('-runTests', '-projectPath', 'project'); Expected = 'test' },
        @{ Name = 'editor'; Arguments = @('-batchmode', '-quit'); Expected = 'editor' }
    )
    foreach ($case in $argumentCases) {
        $editorCaptured = Invoke-WithConsoleCapture {
            Invoke-UnityEditor -EditorPath 'owned-editor' -Arguments $case.Arguments `
                -Label ('phase ' + $case.Name) -LogPath (Join-Path $tmpRoot ($case.Name + '.log')) -TimeoutSeconds 5
        }
        $editorLines = @($editorCaptured.Text -split "`r?`n" | Where-Object { $_.Length -gt 0 })
        Assert-That ("Invoke-UnityEditor emits a {0} phase with begin and end" -f $case.Name) (
            $editorCaptured.Result -eq 0 -and $editorLines.Count -eq 2 -and
            $editorLines[0] -match ('^\[uh-editor-phase-v1\] begin ordinal=\d+ id=[0-9a-f]{32} phase=' + $case.Expected + ' uds=(required|none)$') -and
            $editorLines[1] -match ('^\[uh-editor-phase-v1\] end ordinal=\d+ id=[0-9a-f]{32} phase=' + $case.Expected + '$')
        )
    }
    $recoveryLog = Join-Path $tmpRoot 'build.log'
    $recoveryCaptured = Invoke-WithConsoleCapture {
        Invoke-StandaloneBuildWithAssetDatabaseRecovery -EditorPath 'owned-editor' -Arguments @('-runTests') `
            -TimeoutSeconds 30 -LogPath $recoveryLog -Label 'build phase test' `
            -ProcessObservation @{} -Project $tmpRoot -ResultsPath (Join-Path $tmpRoot 'results.xml')
    }
    Assert-That 'standalone build emits its own required-UDS phase' (
        $recoveryCaptured.Result.ExitCode -eq 0 -and
        $recoveryCaptured.Text -match 'phase=build uds=required' -and
        $recoveryCaptured.Text -match 'end ordinal=\d+ id=[0-9a-f]{32} phase=build'
    )
} finally {
    Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Unity editor phase tests: $($script:passed) passed, $($script:failed) failed."
if ($script:failed -gt 0) {
    exit 1
}
Write-Host 'All Unity editor phase tests passed.'
exit 0
