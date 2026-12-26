#!/usr/bin/env pwsh
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$runner = Join-Path $PSScriptRoot '../unity/run-ci-tests.ps1'
$source = Get-Content -LiteralPath $runner -Raw
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -ne 0) { throw 'The Unity runner must parse.' }
foreach ($name in @('Test-NUnitResults', 'Get-UnityFailedNodeCount',
        'ConvertTo-UnsignedExitHex', 'Get-NativeExitCodeDescription',
        'Get-UnityCrashSignature', 'Write-UnityBenignExitWarning',
        'Write-UnityExecutionSymptomDiagnostics', 'New-UnityEditorTestPhases',
        'New-UnityImportArguments', 'New-UnityEditorPhaseArguments',
        'Invoke-UnityEditorTestPhase')) {
    $function = $ast.Find({
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
        }, $true)
    if ($null -eq $function) { throw "Missing production function $name." }
    Invoke-Expression $function.Extent.Text
}

$nativeDescriptions = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $node.Left.VariablePath.UserPath -eq 'script:NativeExitCodeDescriptions'
    }, $true)
if ($null -eq $nativeDescriptions) { throw 'Missing native exit-code descriptions.' }
Invoke-Expression $nativeDescriptions.Extent.Text
. (Join-Path $PSScriptRoot '../unity/lib/credential-redaction.ps1')
. (Join-Path $PSScriptRoot '../unity/lib/compilation-fixture-results.ps1')

$verifier = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../.github/actions/verify-unity-results/action.yml') -Raw
if ([regex]::Matches($source, [regex]::Escape("not(@site='Child')")).Count -ne 2) {
    throw 'The native runner must exclude rolled-up child suite failures from annotations and counts.'
}

# Diagnostics are not the subject; the actual XML gate and invocation sites are.
function Write-CiError { param([string]$Message) }
function Write-CiNotice { param([string]$Message) }
function Write-UnityFailedTestAnnotations { param([xml]$Xml, [string]$Label) }
function Write-UnityResultFailureDiagnostics { param([string]$LogPath, [string]$Project, [string]$Label) }

$selectionStart = $source.IndexOf('$filterArgs = @()')
$selectionEnd = $source.IndexOf('$resultsPath =', $selectionStart)
if ($selectionStart -lt 0 -or $selectionEnd -le $selectionStart) { throw 'Missing test selection construction.' }
$selection = $source.Substring($selectionStart, $selectionEnd - $selectionStart)
$expectedFilter = 'Package.Fixture.Method("literal value");Package.Other'
foreach ($TestFilter in @('', $expectedFilter)) {
    $TestCategory = 'FocusedAcceptance'
    Invoke-Expression $selection
    $ProjectPath = 'C:/owned project'
    $resultsPath = 'C:/result.xml'
    $AssemblyNames = 'Package.Tests'
    $acceleratorArgs = @()
    $graphicsArgs = @('-nographics')
    foreach ($TestMode in @('editmode', 'playmode', 'standalone')) {
        $testPlatform = $TestMode
        $variable = if ($TestMode -eq 'standalone') { 'buildArgs' } else { 'testArgs' }
        $assignments = @($ast.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                    $node.Left.VariablePath.UserPath -eq $variable
                }, $true))
        if ($assignments.Count -lt 1) { throw "Missing $variable construction." }
        foreach ($assignment in $assignments) { Invoke-Expression $assignment.Extent.Text }
        $arguments = Get-Variable -Name $variable -ValueOnly
        if ($TestMode -ne 'standalone') {
            $arguments = @(New-UnityEditorPhaseArguments -Arguments $arguments `
                -TestCategory $TestCategory -TestFilter $TestFilter)
        }
        $position = [Array]::IndexOf($arguments, '-testFilter')
        if ($TestFilter -eq '') {
            if ($position -ne -1 -or $requireFilteredPass) { throw "$TestMode default selection changed." }
        } else {
            if ($position -lt 0 -or $arguments[$position + 1] -cne $expectedFilter -or -not $requireFilteredPass) {
                throw "$TestMode lost or split the requested test filter."
            }
        }
        if ([Array]::IndexOf($arguments, '-testCategory') -lt 0) { throw "$TestMode lost its category filter." }
    }
}

foreach ($version in @('2021.3.45f1', '6000.5.2f1', '6000.6.0f1', '6000.6.7f1')) {
    foreach ($category in @('CompilationIsolation', 'MigrationIsolation', 'FocusedAcceptance')) {
        $arguments = @(New-UnityEditorPhaseArguments -Arguments @('-runTests', '-projectPath', 'owned project') `
            -TestCategory $category -TestFilter 'Owned.Fixture' -UnityVersion $version)
        $position = [Array]::IndexOf($arguments, '-refreshImportMode')
        $expectedOverride = $version -ceq '6000.5.2f1'
        if (($position -ge 0) -ne $expectedOverride) { throw 'Import-mode override escaped the affected test phase version.' }
        if ($expectedOverride -and $arguments[$position + 1] -cne 'InProcess') { throw 'Affected phase lost in-process importing.' }
        if ($arguments[2] -cne 'owned project' -or $arguments[-1] -cne 'Owned.Fixture') { throw 'Import override changed existing arguments.' }
    }
}

foreach ($functionName in @('Invoke-UnityObservedEditor', 'Invoke-UnityEditor')) {
    $function = $ast.Find({
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $functionName
        }, $true)
    $parameterNames = @($function.Body.ParamBlock.Parameters | ForEach-Object {
            $_.Name.VariablePath.UserPath
        })
    if ($parameterNames -notcontains 'ConfigureOrBuild') {
        throw "$functionName must accept configure/build launch classification."
    }
}
$observedEditor = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-UnityObservedEditor'
    }, $true)
$invokeEditor = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-UnityEditor'
    }, $true)
if (-not $invokeEditor.Extent.Text.Contains('-ConfigureOrBuild:$ConfigureOrBuild')) {
    throw 'Invoke-UnityEditor must forward configure/build classification to the observed launcher.'
}
foreach ($callerName in @(
        'Invoke-UnityConfigurePass',
        'Invoke-UnityStandaloneBuildDiagnostic',
        'Invoke-StandaloneBuildWithAssetDatabaseRecovery'
    )) {
    $caller = $ast.Find({
            param($node)
            $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq $callerName
        }, $true)
    if (-not $caller.Extent.Text.Contains('-ConfigureOrBuild')) {
        throw "$callerName must classify its configure/build launch."
    }
}
$testPhaseRetry = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Invoke-UnityEditorTestsWithPackageManagerRetry'
    }, $true)
if ($testPhaseRetry.Extent.Text.Contains('-ConfigureOrBuild')) {
    throw 'EditMode/PlayMode test launches must not be classified as configure/build.'
}
$importAssignment = $observedEditor.Body.Find({
        param($node)
        $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $node.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $node.Left.VariablePath.UserPath -ceq 'Arguments'
    }, $true)
if ($null -eq $importAssignment) { throw 'Observed editor launch must apply the import policy.' }
foreach ($UnityVersion in @('2021.3.45f1', '2022.3.45f1', '6000.5.2f1', '6000.6.0f1', '6000.6.7f1')) {
    foreach ($ConfigureOrBuild in @($false, $true)) {
        foreach ($operation in @('-executeMethod', '-runTests')) {
            $Arguments = @('-projectPath', 'owned project', $operation, 'Owned.Method')
            Invoke-Expression $importAssignment.Extent.Text
            Invoke-Expression $importAssignment.Extent.Text
            $position = [Array]::IndexOf($Arguments, '-refreshImportMode')
            $affected = if ($ConfigureOrBuild) {
                $UnityVersion -in @('6000.5.2f1', '6000.6.0f1', '6000.6.7f1')
            } else {
                $UnityVersion -ceq '6000.5.2f1'
            }
            if (($position -ge 0) -ne $affected -or $Arguments.Count -ne $(if ($affected) { 6 } else { 4 })) {
                throw 'Launch lost its version-and-phase-scoped, idempotent import policy.'
            }
            if ($affected -and $Arguments[$position + 1] -cne 'InProcess') { throw 'Affected launch must import in-process.' }
            if ($Arguments[1] -cne 'owned project' -or $Arguments[3] -cne 'Owned.Method') { throw 'Import policy changed the launch selection.' }
        }
    }
}

$invocations = @($ast.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst] -and
            $node.GetCommandName() -eq 'Test-NUnitResults'
        }, $true))
if ($invocations.Count -ne 2) { throw 'Both editor and standalone result invocation sites must be tested.' }

[xml]$failedChildSuite = @'
<test-run>
  <test-suite fullname="Parent" result="Failed" site="Child">
    <failure><message>One or more child tests had errors</message></failure>
    <test-case fullname="Broken" result="Failed" />
  </test-suite>
</test-run>
'@
if ((Get-UnityFailedNodeCount -Xml $failedChildSuite) -ne 1) {
    throw 'Failed child suites must not inflate the failed test count.'
}

[xml]$failedTearDownSuite = @'
<test-run>
  <test-suite fullname="Fixture" result="Failed" site="TearDown">
    <failure><message>Fixture cleanup failed</message></failure>
    <test-case fullname="Broken" result="Failed" />
  </test-suite>
</test-run>
'@
if ((Get-UnityFailedNodeCount -Xml $failedTearDownSuite) -ne 2) {
    throw 'A suite with its own lifecycle failure must remain actionable.'
}

$temporary = Join-Path ([IO.Path]::GetTempPath()) ('unity-filter-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null
$checks = 0
try {
    $isolationChecks = 0
    foreach ($version in @('2021.3.45f1', '2022.3.45f1', '6000.0.1f1', '6000.6.7f1', '6001.1.0f1')) {
        $idleExpected = $version.StartsWith('600')
        $versionPhases = @(New-UnityEditorTestPhases -ArtifactsPath $temporary -IsolateCompilationFixtures -UnityVersion $version)
        $idlePhases = @($versionPhases | Where-Object TestCategory -CEQ 'IdleEditorIsolation')
        if ($idlePhases.Count -ne [int]$idleExpected) { throw "Wrong idle-editor coverage for $version." }
        if ($idleExpected -and ($versionPhases.Count -ne 5 -or
                $versionPhases[0].TestCategory -cne 'IdleEditorIsolation' -or
                $idlePhases[0].RequiredFixture.Count -ne 1 -or -not $idlePhases[0].RequirePassedTests -or
                $idlePhases[0].TestFilter -cne 'WallstopStudios.UnityHelpers.Tests.Editor.Tools.BuildProfileSceneSyncTests')) {
            throw 'Idle-only API fixtures must run first in an independent required process.'
        }
        $versionMain = @(New-UnityEditorTestPhases -ArtifactsPath $temporary -IsolateCompilationFixtures -UnityVersion $version -EditorPhaseGroup Main)
        $versionIsolated = @(New-UnityEditorTestPhases -ArtifactsPath $temporary -IsolateCompilationFixtures -UnityVersion $version -EditorPhaseGroup Isolated)
        if ($versionMain.Count -ne 1 -or $versionMain[0].TestCategory -notlike '*!IdleEditorIsolation*' -or
            $versionIsolated.Count -ne (3 + [int]$idleExpected)) { throw 'Phase splitting lost idle-editor isolation.' }
        $isolationChecks++
    }
    $phases = @(New-UnityEditorTestPhases -ArtifactsPath $temporary `
        -TestCategory '!Performance;!Stress' -IsolateCompilationFixtures)
    if ($phases.Count -ne 4 -or $phases[0].TestCategory -cne 'CompilationIsolation' -or
        $phases[0].ArtifactsPath -ceq $phases[1].ArtifactsPath -or
        -not $phases[0].RequirePassedTests -or
        $phases[-1].TestCategory -cne '!Performance;!Stress;!CompilationIsolation;!MigrationIsolation;!IdleEditorIsolation') {
        throw 'Compiler and normal tests must have separate complete selections and artifacts.'
    }
    $selectedMigrationFixtures = @($phases[1..2] | ForEach-Object { $_.RequiredFixture })
    $expectedMigrationFixtures = @(Get-UnityMigrationIsolationFixtures)
    if ($selectedMigrationFixtures.Count -ne $expectedMigrationFixtures.Count -or
        @(Compare-Object $selectedMigrationFixtures $expectedMigrationFixtures -CaseSensitive).Count -ne 0 -or
        $phases[1].RequiredFixture.Count -ne 4 -or $phases[2].RequiredFixture.Count -ne 1 -or
        $phases[1].TestFilter -cne ($phases[1].RequiredFixture -join ';')) {
        throw 'Grouped migration phases must retain every fixture exactly once and the complete OR filter.'
    }
    $mainPhases = @(New-UnityEditorTestPhases -ArtifactsPath $temporary -TestCategory '!Performance;!Stress' -IsolateCompilationFixtures -EditorPhaseGroup Main)
    $isolatedPhases = @(New-UnityEditorTestPhases -ArtifactsPath $temporary -TestCategory '!Performance;!Stress' -IsolateCompilationFixtures -EditorPhaseGroup Isolated)
    if ($mainPhases.Count -ne 1 -or $isolatedPhases.Count -ne 3 -or
        $mainPhases[0].TestCategory -cne $phases[-1].TestCategory -or
        $mainPhases[0].ArtifactsPath -cne $phases[-1].ArtifactsPath) { throw 'Editor phase split changed main coverage.' }
    for ($index = 0; $index -lt $isolatedPhases.Count; $index++) {
        foreach ($property in @('TestFilter', 'TestCategory', 'ArtifactsPath', 'RequirePassedTests')) {
            if ($isolatedPhases[$index].$property -cne $phases[$index].$property) { throw "Editor phase split changed isolated $property." }
        }
        if (@(Compare-Object $isolatedPhases[$index].RequiredFixture $phases[$index].RequiredFixture -CaseSensitive).Count -ne 0) { throw 'Editor phase split lost a required fixture.' }
    }
    $isolationChecks += 4
    $rejectedGroup = $false
    try { New-UnityEditorTestPhases -ArtifactsPath $temporary -EditorPhaseGroup Main } catch { $rejectedGroup = $true }
    if (-not $rejectedGroup) { throw 'A phase split without isolation must fail.' }
    $isolationChecks++
    $rejected = $false
    try { New-UnityEditorTestPhases -ArtifactsPath $temporary -TestFilter 'Caller.Filter' -IsolateCompilationFixtures }
    catch { $rejected = $true }
    if (-not $rejected) { throw 'Isolation must not silently widen a caller filter.' }
    $isolationChecks++
    foreach ($fixture in @(
            @{ Body = ''; Accepted = $false },
            @{ Body = '<test-case classname="Subject" result="Passed" />'; Accepted = $true },
            @{ Body = '<test-case classname="Other" result="Passed" />'; Accepted = $false },
            @{ Body = '<test-case classname="Subject" result="Skipped" />'; Accepted = $false },
            @{ Body = '<test-case classname="Subject" result="Inconclusive" />'; Accepted = $false },
            @{ Body = '<test-case classname="Subject" result="Failed" />'; Accepted = $false },
            @{ Body = '<test-case classname="Subject" result="Passed" /><test-case classname="Subject" result="Skipped" />'; Accepted = $false }
        )) {
        $fixtureXml = Join-Path $temporary 'fixture.xml'
        Set-Content -LiteralPath $fixtureXml -Value ('<test-run>' + $fixture.Body + '</test-run>')
        $accepted = $true
        try { Assert-UnityCompilationFixtureResults -Path $fixtureXml -FixtureName 'Subject' }
        catch { $accepted = $false }
        if ($accepted -ne $fixture.Accepted) { throw 'Isolated fixture evidence control mismatch.' }
        $isolationChecks++
    }

    $phaseLoop = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.ForEachStatementAst] -and
        $node.Variable.VariablePath.UserPath -eq 'phase'
    }, $true)
    if ($null -eq $phaseLoop) { throw 'The shipping phase orchestration must exist.' }
    function Invoke-UnityEditorTestsWithPackageManagerRetry {
        param($EditorPath, $Arguments, $Label, $LogPath, $ResultsPath, $Project)
        if (Test-Path -LiteralPath $ResultsPath) { throw 'A stale phase result reached the native runner.' }
        $script:phaseCalls.Add(@($Arguments))
        $first = $script:phaseCalls.Count -eq 1
        if (($script:phaseFailure -eq 'first process' -and $first) -or
            ($script:phaseFailure -eq 'second process' -and -not $first)) {
            throw 'Native process failure.'
        }
        $phaseSubject = $phases[$script:phaseCalls.Count - 1].RequiredFixture
        $caseClasses = @(if ($phaseSubject) { $phaseSubject } else { 'Normal.Subject' })
        if ($script:phaseFailure -eq 'wrong subject' -and $first) { $caseClasses = @('Wrong.Subject') }
        $caseBody = ($caseClasses | ForEach-Object { "<test-case classname='$_' result='Passed' />" }) -join ''
        Set-Content -LiteralPath $ResultsPath -Value ("<test-run total='$($caseClasses.Count)' passed='$($caseClasses.Count)' failed='0' skipped='0'>$caseBody</test-run>")
        Set-Content -LiteralPath $LogPath -Value 'Native editor output.'
        if ($script:phaseFailure -eq 'no results' -and $first) { Remove-Item -LiteralPath $ResultsPath }
        return 0
    }
    function Assert-UnityCompiledSources {
        param($UnityVersion, $Mode, $Project, $RepoRoot, $LogPath, $AssemblyNames, $Defines)
        $script:sourceChecks.Add("$UnityVersion|$Mode|$Project|$RepoRoot|$LogPath|$AssemblyNames|$($Defines -join ',')")
        if ($script:phaseFailure -in @('old source list', 'no results')) { throw 'Old source list.' }
    }
    function Write-AnalyzerSetupDiagnostics { param($Project, $LogPath, $Label) }
    function Assert-NoUnityCompilerWarnings {
        param($LogPath, $Label, $PackageRoot)
        if ($script:phaseFailure -eq 'compiler warning' -and $script:phaseCalls.Count -eq 1) {
            throw 'Compiler warning.'
        }
    }
    foreach ($phaseFailure in @('', 'first process', 'second process', 'wrong subject', 'compiler warning',
            'old source list', 'no results')) {
        $script:phaseFailure = $phaseFailure
        $script:sourceChecks = New-Object 'System.Collections.Generic.List[string]'
        $script:phaseCalls = New-Object 'System.Collections.Generic.List[object]'
        foreach ($phase in $phases) {
            New-Item -ItemType Directory -Force -Path $phase.ArtifactsPath | Out-Null
            Set-Content -LiteralPath (Join-Path $phase.ArtifactsPath 'results.xml') -Value '<stale />'
        }
        $testArgs = @('-batchmode', '-projectPath', $temporary, '-runTests')
        $UnityEditorPath = 'native-editor'
        $UnityVersion = '2021.3.45f1'
        $TestMode = 'editmode'
        $ProjectPath = $temporary
        $RepoRoot = $temporary
        $AdditionalScriptingDefinesList = @('ONE', 'TWO')
        $accepted = $true
        $problem = ''
        try { Invoke-Expression $phaseLoop.Extent.Text }
        catch { $accepted = $false; $problem = $_.Exception.Message }
        if ($accepted -ne ($phaseFailure -eq '')) { throw 'A phase failure was hidden or a passing pair was rejected.' }
        if ($phaseFailure -eq 'old source list' -and $problem -cne 'Old source list.') {
            throw "Passing results must not hide an old source list: $problem"
        }
        if ($phaseFailure -eq 'no results' -and $problem -notmatch 'did not produce NUnit results') {
            throw "A run without results must report the Unity failure first: $problem"
        }
        if ($phaseFailure -eq '') {
            $expectedChecks = @($phases | ForEach-Object {
                    "$UnityVersion|editmode|$temporary|$temporary|$(Join-Path $_.ArtifactsPath 'unity.log')|$AssemblyNames|ONE,TWO"
                })
            if (($script:sourceChecks -join "`n") -cne ($expectedChecks -join "`n")) {
                throw "Every phase must compare its own compiled sources: $($script:sourceChecks -join '; ')"
            }
        }
        $expectedCalls = if ($phaseFailure -eq '') { $phases.Count } elseif ($phaseFailure -eq 'second process') { 2 } else { 1 }
        if ($script:phaseCalls.Count -ne $expectedCalls) { throw 'A failed isolated phase must prevent the broad process.' }
        foreach ($arguments in $script:phaseCalls) {
            if (@($arguments | Where-Object { $_ -ceq '-testResults' }).Count -ne 1) {
                throw 'Each native process must receive one owned result path.'
            }
        }
        $isolationChecks++
    }
    $runMarker = '      run: |'
    $runStart = $verifier.IndexOf($runMarker)
    if ($runStart -lt 0) { throw 'The shipping result verifier must have a run block.' }
    $verifierProgram = $verifier.Substring($runStart + $runMarker.Length).TrimStart("`r", "`n")
    $verifierProgram = ($verifierProgram -split "`n" | ForEach-Object { $_ -replace '^        ', '' }) -join "`n"
    $verifierScript = Join-Path $temporary 'verify-action.ps1'
    Set-Content -LiteralPath $verifierScript -Value $verifierProgram
    # Exercise the checkout binding with a committed copy of the candidate files.
    $sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
    $verifierCheckout = Join-Path $temporary 'verifier checkout'
    New-Item -ItemType Directory -Path $verifierCheckout | Out-Null
    git -C $verifierCheckout init --quiet
    foreach ($relative in @(
            '.github/actions/verify-unity-results/action.yml',
            'scripts/python~/pyproject.toml',
            'scripts/python~/uv.lock',
            'scripts/cli_encoding.py',
            'scripts/unity/nunit_results.py',
            'scripts/unity/lib/compilation-fixture-results.ps1',
            'scripts/unity/lib/catastrophic-patterns.ps1',
            'scripts/unity/lib/credential-redaction.ps1',
            'scripts/unity/log-patterns.json',
            '.gitattributes'
        )) {
        $destination = Join-Path $verifierCheckout $relative
        New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
        Copy-Item -LiteralPath (Join-Path $sourceRoot $relative) -Destination $destination
    }
    git -C $verifierCheckout add -- .
    git -C $verifierCheckout -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m 'Record checkout'
    if ($LASTEXITCODE -ne 0) { throw 'Could not commit the verifier fixture checkout.' }
    $recordedRevision = git -C $verifierCheckout rev-parse HEAD
    $verifierReader = Join-Path $verifierCheckout 'scripts/unity/nunit_results.py'
    $readerBytes = [IO.File]::ReadAllBytes($verifierReader)
    $oldEnvironment = @{}
    foreach ($key in @('GITHUB_WORKSPACE', 'GITHUB_SHA', 'UH_RESULTS_DIR', 'UH_LABEL', 'UH_EXPECTED_EMPTY', 'UH_REQUIRED_TEST_NAME', 'UH_REQUIRED_COMPILATION_FIXTURE', 'UH_UNITY_VERSION')) {
        $oldEnvironment[$key] = [Environment]::GetEnvironmentVariable($key)
    }
    try {
        $env:GITHUB_WORKSPACE = $verifierCheckout
        $env:GITHUB_SHA = $recordedRevision
        $env:UH_LABEL = 'result ownership control'
        $env:UH_EXPECTED_EMPTY = 'false'
        $env:UH_REQUIRED_TEST_NAME = ''
        $env:UH_REQUIRED_COMPILATION_FIXTURE = 'Subject'
        $env:UH_UNITY_VERSION = ''
        foreach ($progress in @(
                @{
                    Name = 'startup'
                    Log = @('Fatal Error! Failed to initialise UDS client in the Editor')
                    Expected = 'Unity Data Store client initialization failed in the primary Unity log.'
                    Forbidden = 'streamed leaves finished'
                },
                @{
                    Name = 'active'
                    Log = @('[uh-test-stream] TEST-STARTED Primary.Active')
                    Expected = "primary Unity log shows 'Primary.Active' started without a matching result."
                    Forbidden = 'watchdog tree-killed'
                },
                @{
                    Name = 'finished'
                    Log = @('[uh-test-stream] TEST-STARTED Primary.Finished', '[uh-test-stream] Passed Primary.Finished (0.1s)')
                    Expected = '1 of 1 streamed leaves finished in the primary Unity log.'
                    Forbidden = 'aborted BETWEEN leaves'
                },
                @{
                    Name = 'sibling only'
                    Log = @()
                    Expected = 'No NUnit results.xml'
                    Forbidden = 'streamed leaves finished'
                }
            )) {
            $env:UH_RESULTS_DIR = Join-Path $temporary ('progress-' + $progress.Name)
            $siblingPath = Join-Path $env:UH_RESULTS_DIR 'shards/1'
            New-Item -ItemType Directory -Path $siblingPath -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $siblingPath 'unity.log') -Value @(
                '[uh-test-stream] TEST-STARTED Sibling.Passed'
                '[uh-test-stream] Passed Sibling.Passed (0.1s)'
                '[uh-test-stream] TEST-STARTED Sibling.Active'
                'UnexpectedLogMessageException: sibling-only symptom'
            )
            if ($progress.Log.Count -gt 0) {
                Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'unity.log') -Value $progress.Log
            }
            $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
            if ($LASTEXITCODE -ne 1 -or -not $output.Contains($progress.Expected) -or
                $output.Contains($progress.Forbidden) -or $output.Contains('Sibling.Active') -or
                $output.Contains('Unity Test Framework rejected an unexpected log')) {
                throw "The verifier misclassified $($progress.Name) progress: $output"
            }
            $isolationChecks++
        }
        foreach ($fixture in @(
                @{ Root = $null; Child = 'Passed'; Exit = 1 },
                @{ Root = 'Passed'; Child = $null; Exit = 1 },
                @{ Root = 'Failed'; Child = 'Passed'; Exit = 1 },
                @{ Root = 'Passed'; Child = 'Failed'; Exit = 1 },
                @{ Root = 'Passed'; Child = 'Skipped'; Exit = 1 },
                @{ Root = 'Passed'; Child = 'Passed'; Exit = 0 },
                @{ Root = $null; RootXml = ''; Child = 'Passed'; Exit = 1 },
                @{ Root = $null; RootXml = '<test-run'; Child = 'Passed'; Exit = 1 },
                @{ Root = $null; RootXml = '<test-run><test-case></test-run>'; Child = 'Passed'; Exit = 1 },
                @{ Root = $null; RootXml = '<other />'; Child = 'Passed'; Exit = 1 }
            )) {
            $env:UH_RESULTS_DIR = Join-Path $temporary ('ownership-' + [Guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path (Join-Path $env:UH_RESULTS_DIR 'compilation') -Force | Out-Null
            if ($fixture.ContainsKey('RootXml')) {
                Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'results.xml') -Value $fixture.RootXml
                Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'unity.log') -Value 'error CS1234: malformed-result-diagnostic-control'
            }
            if ($null -ne $fixture.Root) {
                $failedCount = if ($fixture.Root -eq 'Failed') { 1 } else { 0 }
                Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'results.xml') -Value ("<test-run total='1' passed='1' failed='$failedCount' skipped='0'><test-case result='$($fixture.Root)' /></test-run>")
            }
            if ($null -ne $fixture.Child) {
                Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'compilation/results.xml') -Value ("<test-run total='1' passed='1' failed='0' skipped='0'><test-case classname='Subject' result='$($fixture.Child)' /></test-run>")
            }
            foreach ($group in @(Get-UnityMigrationIsolationGroups)) {
                $migrationPath = Join-Path $env:UH_RESULTS_DIR ('migration/' + $group.Name)
                New-Item -ItemType Directory -Force -Path $migrationPath | Out-Null
                $caseBody = ($group.Fixtures | ForEach-Object { "<test-case classname='$_' result='Passed' />" }) -join ''
                Set-Content -LiteralPath (Join-Path $migrationPath 'results.xml') -Value ("<test-run total='$($group.Fixtures.Count)' passed='$($group.Fixtures.Count)' failed='0' skipped='0'>$caseBody</test-run>")
            }
            $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
            $actualExit = $LASTEXITCODE
            if (($actualExit -eq 0) -ne ($fixture.Exit -eq 0)) {
                throw "The actual verifier confused root and compilation evidence: $output"
            }
            if ($fixture.ContainsKey('RootXml') -and
                (-not $output.Contains('malformed-result-diagnostic-control') -or
                    -not $output.Contains('No NUnit results.xml'))) {
                throw "An unusable root result must retain native crash diagnostics: $output"
            }
            $isolationChecks++
        }
        Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'results.xml') -Value '<test-run total="1" passed="1" failed="0"><test-case result="Passed" /></test-run>'
        foreach ($group in @(Get-UnityMigrationIsolationGroups)) {
            $migrationResult = Join-Path $env:UH_RESULTS_DIR ('migration/' + $group.Name + '/results.xml')
            $originalMigrationXml = [IO.File]::ReadAllText($migrationResult)
            foreach ($migrationFixture in $group.Fixtures) {
                foreach ($damage in @('missing', 'omitted fixture', 'wrong subject', 'Skipped', 'Inconclusive', 'Failed', 'failed suite', 'failed root')) {
                    if ($damage -eq 'missing') {
                        Remove-Item -LiteralPath $migrationResult
                    } else {
                        [xml]$damaged = $originalMigrationXml
                        $subject = $damaged.SelectSingleNode("//test-case[@classname='$migrationFixture']")
                        if ($damage -eq 'omitted fixture') { [void]$subject.ParentNode.RemoveChild($subject) }
                        elseif ($damage -eq 'wrong subject') { $subject.SetAttribute('classname', 'Wrong.Subject') }
                        elseif ($damage -eq 'failed root') { $damaged.DocumentElement.SetAttribute('result', 'Failed') }
                        elseif ($damage -eq 'failed suite') {
                            $failedSuite = $damaged.CreateElement('test-suite')
                            $failedSuite.SetAttribute('result', 'Failed')
                            [void]$damaged.DocumentElement.AppendChild($failedSuite)
                        } else { $subject.SetAttribute('result', $damage) }
                        [IO.File]::WriteAllText($migrationResult, $damaged.OuterXml)
                    }
                    $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
                    if ($LASTEXITCODE -eq 0) { throw "A damaged required migration fixture was accepted: $migrationFixture / $damage" }
                    [IO.File]::WriteAllText($migrationResult, $originalMigrationXml)
                    $isolationChecks++
                }
                $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
                if ($LASTEXITCODE -ne 0) { throw "Restoring the damaged fixture did not restore passing evidence: $migrationFixture -- $output" }
                $isolationChecks++
            }
        }
        $env:UH_UNITY_VERSION = '6000.6.7f1'
        $idleFixture = @(Get-UnityIdleEditorIsolationFixtures -UnityVersion $env:UH_UNITY_VERSION)[0]
        $idleResult = Join-Path $env:UH_RESULTS_DIR ('idle-editor/' + $idleFixture + '/results.xml')
        New-Item -ItemType Directory -Force -Path (Split-Path $idleResult -Parent) | Out-Null
        $idleXml = "<test-run total='1' passed='1' failed='0'><test-case classname='$idleFixture' result='Passed'/></test-run>"
        foreach ($damage in @('missing', 'omitted fixture', 'wrong subject', 'Skipped', 'Inconclusive', 'Failed', 'failed suite', 'failed root', 'healthy')) {
            [xml]$idleDocument = $idleXml
            $subject = $idleDocument.SelectSingleNode('//test-case')
            if ($damage -eq 'omitted fixture') { [void]$subject.ParentNode.RemoveChild($subject) }
            elseif ($damage -eq 'wrong subject') { $subject.SetAttribute('classname', 'Wrong.Subject') }
            elseif ($damage -eq 'failed root') { $idleDocument.DocumentElement.SetAttribute('result', 'Failed') }
            elseif ($damage -eq 'failed suite') {
                $suite = $idleDocument.CreateElement('test-suite')
                $suite.SetAttribute('result', 'Failed')
                [void]$idleDocument.DocumentElement.AppendChild($suite)
            }
            elseif ($damage -ne 'missing' -and $damage -ne 'healthy') { $subject.SetAttribute('result', $damage) }
            $idleDocument.Save($idleResult)
            if ($damage -eq 'missing') { Remove-Item -LiteralPath $idleResult }
            $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
            if (($LASTEXITCODE -eq 0) -ne ($damage -eq 'healthy')) { throw "Idle-editor verifier accepted $damage or rejected healthy results: $output" }
            $isolationChecks++
        }
        # The normal action must refuse a different revision or uncommitted reader.
        $env:GITHUB_SHA = '0000000000000000000000000000000000000000'
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -or -not $output.Contains('does not match the recorded revision')) {
            throw "The verifier accepted a different recorded revision: $output"
        }
        $env:GITHUB_SHA = $recordedRevision
        Add-Content -LiteralPath $verifierReader -Value '# uncommitted verifier'
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -or -not $output.Contains('inputs do not match the recorded checkout')) {
            throw "The verifier accepted a substituted reader: $output"
        }
        [IO.File]::WriteAllBytes($verifierReader, $readerBytes)
        $isolationChecks += 2

        if (-not $IsWindows) {
            $foreignReader = Join-Path $temporary 'foreign-reader.py'
            [IO.File]::WriteAllBytes($foreignReader, $readerBytes)
            Remove-Item -LiteralPath $verifierReader
            New-Item -ItemType SymbolicLink -Path $verifierReader -Target $foreignReader | Out-Null
            $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0 -or -not $output.Contains('ordinary checkout paths')) {
                throw "The verifier used a reader outside the recorded checkout: $output"
            }
            Remove-Item -LiteralPath $verifierReader
            [IO.File]::WriteAllBytes($verifierReader, $readerBytes)
            $isolationChecks++
        }

        # Mutate the verified bytes after the real locked Python process returns.
        $mutatingScript = Join-Path $temporary 'verify-mutating.ps1'
        foreach ($relative in @('scripts/unity/nunit_results.py', 'results.xml', 'compilation/results.xml')) {
            $target = if ($relative.StartsWith('scripts/')) {
                Join-Path $verifierCheckout $relative
            } else {
                Join-Path $env:UH_RESULTS_DIR $relative
            }
            $originalBytes = [IO.File]::ReadAllBytes($target)
            $safeTarget = $target.Replace("'", "''")
            $injectMutation = @"
function uv {
    & (Get-Command uv -CommandType Application | Select-Object -First 1).Source @args
    Add-Content -LiteralPath '$safeTarget' -Value 'bytes replaced during verification'
}
"@
            Set-Content -LiteralPath $mutatingScript -Value ($injectMutation + "`n" + $verifierProgram)
            $output = & (Get-Process -Id $PID).Path -NoProfile -File $mutatingScript 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0 -or -not $output.Contains('changed during verification')) {
                throw "Persistent mutation of $relative was missed: $output"
            }
            [IO.File]::WriteAllBytes($target, $originalBytes)
            $isolationChecks++
        }

        # Try to change the already checked root when the compilation hash completes.
        $rootResult = Join-Path $env:UH_RESULTS_DIR 'results.xml'
        $originalRoot = [IO.File]::ReadAllBytes($rootResult)
        $lateWriter = @'
function Get-FileHash {
    [CmdletBinding()]
    param([string[]]$LiteralPath, [IO.Stream]$InputStream)
    $result = & (Get-Command Get-FileHash -CommandType Cmdlet) @PSBoundParameters
    $compilation = Join-Path $env:UH_RESULTS_DIR 'compilation/results.xml'
    if (($LiteralPath.Count -eq 1 -and $LiteralPath[0] -eq $compilation) -or
        ($InputStream -and $InputStream.Name -eq $compilation)) {
        $root = Join-Path $env:UH_RESULTS_DIR 'results.xml'
        if ($IsWindows) {
            try {
                [IO.File]::WriteAllText($root, 'report changed during final check')
                throw 'The concurrent write was allowed.'
            } catch [IO.IOException] {
                Write-Host 'Concurrent write refused.'
            }
            try {
                [IO.File]::Move($root, "$root.moved")
                throw 'The concurrent rename was allowed.'
            } catch [IO.IOException] {
                Write-Host 'Concurrent rename refused.'
            }
        } else {
            & (Get-Command python3 -CommandType Application | Select-Object -First 1).Source -c 'from pathlib import Path; import sys; Path(sys.argv[1]).write_text("report changed during final check")' $root
            if ($LASTEXITCODE -ne 0) { throw 'The independent report writer failed to run.' }
        }
    }
    $result
}
'@
        Set-Content -LiteralPath $mutatingScript -Value ($lateWriter + "`n" + $verifierProgram)
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $mutatingScript 2>&1 | Out-String
        $lateWriterExit = $LASTEXITCODE
        if ($IsWindows) {
            if ($lateWriterExit -ne 0 -or -not $output.Contains('Concurrent write refused.') -or
                -not $output.Contains('Concurrent rename refused.') -or
                -not $output.Contains('::notice::result ownership control:')) {
                throw "The Windows action must protect the observed result through publication: $output"
            }
        } elseif ($lateWriterExit -eq 0 -or -not $output.Contains('changed during verification') -or
            $output.Contains('::notice::result ownership control:')) {
            throw "The action published after the root changed during another hash: $output"
        }
        [IO.File]::WriteAllBytes($rootResult, $originalRoot)
        $isolationChecks++

        # The legacy benchmark caller supplies no isolated or positive-control inputs.
        $env:UH_REQUIRED_COMPILATION_FIXTURE = ''
        $env:UH_UNITY_VERSION = ''
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0 -or -not $output.Contains('::notice::result ownership control:')) {
            throw "The root-only benchmark caller lost its verdict: $output"
        }

        # The WProto lane requires an exact positive control and allows an explicit empty selection.
        $env:UH_REQUIRED_TEST_NAME = 'Control'
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -or -not $output.Contains('Required native test') -or
            -not $output.Contains('Results: total=1 passed=1 failed=0 skipped=0')) {
            throw "Required case refusal lost the actual NUnit totals or accepted an absent case: $output"
        }
        Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'results.xml') -Value '<test-run total="1" passed="1" failed="0"><test-case fullname="Control" result="Passed" /></test-run>'
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { throw "The exact required case did not qualify: $output" }
        $env:UH_EXPECTED_EMPTY = 'true'
        $env:UH_RESULTS_DIR = Join-Path $temporary 'intentionally absent'
        $output = & (Get-Process -Id $PID).Path -NoProfile -File $verifierScript 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0 -or -not $output.Contains('No unity-helpers test assemblies')) {
            throw "The explicit empty selection changed: $output"
        }
        $isolationChecks += 4
        $env:UH_RESULTS_DIR = Join-Path $temporary 'dump diagnostics'
        $env:GITHUB_WORKSPACE = $sourceRoot
        New-Item -ItemType Directory -Path (Join-Path $env:UH_RESULTS_DIR 'compilation') -Force | Out-Null
        $env:UH_UNITY_VERSION = ''
        $dumpAction = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../.github/actions/dump-unity-log-tail/action.yml') -Raw
        $dumpStart = $dumpAction.IndexOf($runMarker)
        if ($dumpStart -lt 0) { throw 'The shipping dump action must have a run block.' }
        $dumpProgram = $dumpAction.Substring($dumpStart + $runMarker.Length).TrimStart("`r", "`n")
        $dumpProgram = ($dumpProgram -split "`n" | ForEach-Object { $_ -replace '^        ', '' }) -join "`n"
        $dumpProgram = $dumpProgram.Replace('${{ inputs.results-dir }}', '$env:UH_RESULTS_DIR').Replace('${{ inputs.label }}', '$env:UH_LABEL').Replace('${{ inputs.tail-lines }}', '20')
        $dumpScript = Join-Path $temporary 'dump-action.ps1'
        Set-Content -LiteralPath $dumpScript -Value $dumpProgram
        Set-Content -LiteralPath (Join-Path $env:UH_RESULTS_DIR 'compilation/unity.log') -Value 'isolated compiler diagnostic marker'
        $dumpOutput = & (Get-Process -Id $PID).Path -NoProfile -File $dumpScript 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0 -or -not $dumpOutput.Contains('isolated compiler diagnostic marker')) {
            throw 'An isolated failure must retain its nested editor log tail.'
        }
        $isolationChecks++
    } finally {
        foreach ($key in $oldEnvironment.Keys) { [Environment]::SetEnvironmentVariable($key, $oldEnvironment[$key]) }
    }
    foreach ($fixture in @(
            @{ Name = 'passed'; Total = 1; Passed = 1; Failed = 0; Skipped = 0; Body = ''; Error = '' },
            @{ Name = 'empty'; Total = 0; Passed = 0; Failed = 0; Skipped = 0; Body = ''; Error = '0 tests ran' },
            @{ Name = 'explicit skipped'; Total = 1; Passed = 0; Failed = 0; Skipped = 1; Body = ''; Error = 'No selected tests passed' },
            @{ Name = 'inconclusive'; Total = 1; Passed = 0; Failed = 0; Skipped = 0; Body = ''; Error = 'No selected tests passed' },
            @{ Name = 'failed leaf'; Total = 1; Passed = 1; Failed = 0; Skipped = 0; Body = '<test-case fullname="Broken" result="Failed" />'; Error = 'tests failed' }
        )) {
        $resultsPath = Join-Path $temporary 'results.xml'
        Set-Content -LiteralPath $resultsPath -Value ("<test-run total='{0}' passed='{1}' failed='{2}' skipped='{3}'>{4}</test-run>" -f
            $fixture.Total, $fixture.Passed, $fixture.Failed, $fixture.Skipped, $fixture.Body)
        $UnityVersion = '2021.3.45f1'
        $TestMode = 'editmode'
        $logPath = ''
        $playerLogPath = ''
        $ProjectPath = $temporary
        $playerExitForValidation = 0
        $runExit = 0
        $phaseResults = $resultsPath
        $phaseLog = $logPath
        $Project = $ProjectPath
        $phaseExit = 0
        $Label = 'control'
        $RequirePassedTests = $true
        $requireFilteredPass = $true
        foreach ($invocation in $invocations) {
            $message = ''
            try { Invoke-Expression $invocation.Extent.Text } catch { $message = $_.Exception.Message }
            if ($fixture.Error -eq '') {
                if ($message -ne '') { throw "Passing fixture rejected: $message" }
            } elseif ($message -notlike ('*' + $fixture.Error + '*')) {
                throw "Expected rejection for '$($fixture.Name)', got '$message'."
            }
            $checks++
        }
    }
    $exitDiagnosticChecks = 0
    $logPath = Join-Path $temporary 'exit.log'
    foreach ($fixture in @(
            @{ Exit = 2; Timeout = $false; Log = 'Test run completed. Exiting with code 2 (Failed). One or more tests failed.'; Expected = 'Editor completion: Test run completed. Exiting with code 2 (Failed). One or more tests failed.'; Native = $false },
            @{ Exit = 2; Timeout = $false; Log = "Crash!!! DirectoryMonitor`nTest run completed. Exiting with code 2 (Failed). One or more tests failed."; Expected = 'Editor completion: Test run completed. Exiting with code 2 (Failed). One or more tests failed.'; Also = 'native crash marker and a DirectoryMonitor reference'; Native = $false },
            @{ Exit = 2; Timeout = $false; Log = "Test run completed. Exiting with code 2 (Failed). One or more tests failed.`nBatchmode quit successfully invoked"; Expected = 'Editor completion: Test run completed. Exiting with code 2 (Failed). One or more tests failed.'; Also = 'successful batch completion'; Native = $false },
            @{ Exit = 2; Timeout = $false; Log = 'DirectoryMonitor initialized'; Expected = 'exit/artifact discrepancy'; Native = $false },
            @{ Exit = 255; Timeout = $false; Log = 'Batchmode quit successfully invoked'; Expected = 'successful batch completion'; Native = $false },
            @{ Exit = -1073741819; Timeout = $false; Log = 'Crash!!! DirectoryMonitor'; Expected = 'native crash marker and a DirectoryMonitor reference'; Native = $true },
            @{ Exit = -1073741819; Timeout = $false; Log = ''; Expected = 'STATUS_ACCESS_VIOLATION'; Native = $true },
            @{ Exit = -1073741823; Timeout = $false; Log = ''; Expected = 'exit/artifact discrepancy'; Native = $false },
            @{ Exit = 137; Timeout = $false; Log = 'Crash!!!'; Expected = 'native crash marker; crash timing is unresolved'; Native = $false },
            @{ Exit = 124; Timeout = $true; Log = ''; Expected = 'tree-killed by the watchdog'; Native = $false },
            @{ Exit = 2; Timeout = $false; Log = $null; Expected = 'cause is unresolved'; Native = $false }
        )) {
        if ($null -eq $fixture.Log) { Remove-Item -LiteralPath $logPath -ErrorAction SilentlyContinue }
        else { Set-Content -LiteralPath $logPath -Value $fixture.Log }
        $output = Write-UnityBenignExitWarning -Label 'control' -ExitCode $fixture.Exit -TimedOut:$fixture.Timeout -LogPath $logPath 6>&1 | Out-String
        if (-not $output.Contains($fixture.Expected) -or
            $output.Contains('known native error/crash status') -ne $fixture.Native -or
            $output.Contains('benign post-work') -or $output.Contains('crash during shutdown') -or
            -not $output.Contains('validated result artifact is accepted')) {
            throw "Inaccurate accepted-artifact diagnostic for exit $($fixture.Exit): $output"
        }
        if ($fixture.ContainsKey('Also') -and -not $output.Contains($fixture.Also)) {
            throw "Combined exit log evidence was lost: $output"
        }
        if ($fixture.Log -eq 'DirectoryMonitor initialized' -and $output.Contains('Log evidence:')) {
            throw 'An ordinary DirectoryMonitor reference must not establish a crash.'
        }
        $exitDiagnosticChecks++
    }
    Set-Content -LiteralPath $logPath -Value "Crash!!! DirectoryMonitor`nTest run completed. Exiting with code 2 (Failed). access token: diagnostic-secret-value"
    $redactedOutput = Write-UnityBenignExitWarning -Label 'control' -ExitCode 2 -LogPath $logPath 6>&1 | Out-String
    if ($redactedOutput.Contains('diagnostic-secret-value') -or
        -not $redactedOutput.Contains('access token: <redacted:unity-access-token>') -or
        -not $redactedOutput.Contains('native crash marker and a DirectoryMonitor reference')) {
        throw 'Combined log observations must preserve evidence while redacting credentials.'
    }
    $exitDiagnosticChecks++
    foreach ($hexBare in $script:NativeExitCodeDescriptions.Keys) {
        $exitCode = [int]([Convert]::ToInt64($hexBare, 16) - 4294967296)
        $output = Write-UnityBenignExitWarning -Label 'control' -ExitCode $exitCode 6>&1 | Out-String
        if (-not $output.Contains('known native error/crash status') -or
            -not $output.Contains($script:NativeExitCodeDescriptions[$hexBare])) {
            throw "Known native status $hexBare lost its distinct description."
        }
        $exitDiagnosticChecks++
    }
    foreach ($exitCode in @(-1, [int]::MinValue, [int]::MaxValue, 125)) {
        $output = Write-UnityBenignExitWarning -Label 'control' -ExitCode $exitCode 6>&1 | Out-String
        if (-not $output.Contains("exited with code $exitCode") -or
            -not $output.Contains('exit/artifact discrepancy') -or
            $output.Contains('known native error/crash status')) {
            throw "Unknown exit $exitCode must retain its actual value and unresolved cause."
        }
        $exitDiagnosticChecks++
    }
    Set-Content -LiteralPath $logPath -Value 'Test run completed. Exiting with code 2 (Failed). One or more tests failed.'
    $acceptedXml = @'
<test-run total="7" passed="1" failed="0" skipped="0" inconclusive="6" result="Skipped:Ignored">
  <test-suite fullname="Assembly" result="Skipped" label="Ignored">
    <test-suite fullname="Fixture" result="Inconclusive">
      <test-case fullname="Passing" result="Passed" />
      <test-case fullname="Allocation1" result="Inconclusive"><reason><message>Measurement unavailable</message></reason></test-case>
      <test-case fullname="Allocation2" result="Inconclusive" />
      <test-case fullname="Allocation3" result="Inconclusive" />
      <test-case fullname="Allocation4" result="Inconclusive" />
      <test-case fullname="Allocation5" result="Inconclusive" />
      <test-case fullname="Allocation6" result="Inconclusive" />
    </test-suite>
  </test-suite>
</test-run>
'@
    foreach ($exitCode in @(0, 2, -1073741819)) {
        Set-Content -LiteralPath $resultsPath -Value $acceptedXml
        $digest = (Get-FileHash -LiteralPath $resultsPath).Hash
        $output = Test-NUnitResults -Path $resultsPath -Label 'control' -LogPath $logPath -UnityExitCode $exitCode -RequirePassedTests 6>&1 | Out-String
        if ((Get-FileHash -LiteralPath $resultsPath).Hash -ne $digest) { throw 'Accepted XML outcomes were rewritten.' }
        if ($exitCode -eq 0) {
            if ($output.Contains('::warning::')) { throw 'A successful exit must not produce an exit discrepancy warning.' }
        } elseif (-not $output.Contains("Accepted XML: total=7 passed=1 failed=0 skipped=0 inconclusive=6 root-result='Skipped:Ignored'") -or
            -not $output.Contains('One or more tests failed.')) {
            throw "Accepted XML counts and explicit editor completion must survive exit $exitCode diagnostics: $output"
        }
        $exitDiagnosticChecks++
    }
    foreach ($fixture in @(
            @{ Name = 'missing'; Xml = $null; Error = 'did not produce NUnit results' },
            @{ Name = 'malformed'; Xml = '<test-run'; Error = 'Cannot convert value' },
            @{ Name = 'missing root'; Xml = '<results />'; Error = 'Invalid NUnit results' },
            @{ Name = 'zero tests'; Xml = '<test-run total="0" passed="0" failed="0" skipped="0" />'; Error = '0 tests ran|zero-count NUnit XML' },
            @{ Name = 'zero passed'; Xml = '<test-run total="1" passed="0" failed="0" skipped="0"><test-case result="Inconclusive" /></test-run>'; Error = 'No selected tests passed' },
            @{ Name = 'failed count'; Xml = '<test-run total="2" passed="1" failed="1" skipped="0" />'; Error = 'tests failed' },
            @{ Name = 'failed leaf'; Xml = '<test-run total="2" passed="1" failed="0" skipped="0"><test-case result="Failed" /></test-run>'; Error = 'tests failed' },
            @{ Name = 'suite teardown failure'; Xml = '<test-run total="1" passed="1" failed="0" skipped="0"><test-suite result="Failed" site="TearDown"><failure><message>Cleanup failed</message></failure></test-suite></test-run>'; Error = 'tests failed' }
        )) {
        foreach ($exitCode in @(0, 2, -1073741819)) {
            if ($null -eq $fixture.Xml) { Remove-Item -LiteralPath $resultsPath -ErrorAction SilentlyContinue }
            else { Set-Content -LiteralPath $resultsPath -Value $fixture.Xml }
            $rejected = $false
            $rejectionMessage = ''
            $output = ''
            try { $output = Test-NUnitResults -Path $resultsPath -Label 'control' -LogPath $logPath -UnityExitCode $exitCode -RequirePassedTests 6>&1 | Out-String }
            catch { $rejected = $true; $rejectionMessage = $_.Exception.Message }
            if ($rejectionMessage -notmatch $fixture.Error) {
                throw "Incorrect rejection for '$($fixture.Name)': $rejectionMessage"
            }
            if (-not $rejected -or $output.Contains('validated result artifact is accepted')) {
                throw "The fail-closed XML gate accepted '$($fixture.Name)' with exit $exitCode."
            }
            $exitDiagnosticChecks++
        }
    }
    function Get-UnityDiagnosticLogFiles { param([string]$ResultsDir) Join-Path $ResultsDir 'unity.log' }
    function ConvertTo-UnitySafeLogText { param([string]$Text) $Text }
    function Write-CiError { param([string]$Message) Write-Host "::error::$Message" }
    $diagnosticChecks = 0
    foreach ($diagnosticSource in @($source, $verifier)) {
        $isRunner = $diagnosticSource -eq $source
        $functionName = 'Write-UnityExecutionSymptomDiagnostics'
        $start = $diagnosticSource.IndexOf("function $functionName {")
        if ($start -lt 0) { throw "Missing production diagnostic function $functionName." }
        $diagnosticAst = [System.Management.Automation.Language.Parser]::ParseInput(
            $diagnosticSource.Substring($start), [ref]$tokens, [ref]$parseErrors)
        $diagnosticFunction = $diagnosticAst.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -eq $functionName
            }, $true)
        if ($null -eq $diagnosticFunction) { throw "Cannot parse production diagnostic function $functionName." }
        Invoke-Expression $diagnosticFunction.Extent.Text
        foreach ($fixture in @(
                @{ Line = '0.2 kb 0.0% Packages/com.unity.test-framework/UnexpectedLogMessageException.cs'; Rejected = $false },
                @{ Line = 'UnexpectedLogMessageException: unexpected Error log'; Rejected = $true },
                @{ Line = 'Unhandled log message: unexpected Error log'; Rejected = $true }
            )) {
            $logPath = Join-Path $temporary 'unity.log'
            Set-Content -LiteralPath $logPath -Value $fixture.Line
            $output = if ($isRunner) {
                Write-UnityExecutionSymptomDiagnostics -LogPath $logPath -Label 'control' 6>&1 | Out-String
            } else {
                Write-UnityExecutionSymptomDiagnostics -ResultsDir $temporary -Label 'control' 6>&1 | Out-String
            }
            $rejected = $output.Contains('::error::Unity Test Framework rejected an unexpected log')
            if ($rejected -ne $fixture.Rejected) {
                throw "$functionName misclassified execution symptom: $($fixture.Line)"
            }
            $diagnosticChecks++
        }
    }
} finally {
    Remove-Item -LiteralPath $temporary -Recurse -Force
}
Write-Host "[test-unity-test-filter] Six argument controls, $checks result controls, $isolationChecks isolation controls, $diagnosticChecks diagnostic controls, and $exitDiagnosticChecks exit/XML controls passed."
