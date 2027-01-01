Param(
    [switch]$VerboseOutput,
    [switch]$LicensePipeOnly,
    [switch]$PipePressureOnly,
    [switch]$ArgumentAdmissionOnly,
    [switch]$GitDiscoveryOnly,
    [switch]$DiscoveryScopeOnly,
    [switch]$DestinationTransitionOnly,
    [switch]$GeneratedSafetyOnly,
    [string]$ArgumentAdmissionEvidencePath,
    [switch]$JavaScriptLibraryOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'isolated-fixture-runspace.ps1')

$script:TestsPassed = 0
$script:TestsFailed = 0
$script:FailedTests = @()

function Write-TestResult {
    param(
        [string]$TestName,
        [bool]$Passed,
        [string]$Message = ''
    )

    if ($Passed) {
        Write-Host "  [PASS] $TestName" -ForegroundColor Green
        $script:TestsPassed++
    }
    else {
        Write-Host "  [FAIL] $TestName" -ForegroundColor Red
        if ($Message) {
            Write-Host "         $Message" -ForegroundColor Yellow
        }
        $script:TestsFailed++
        $script:FailedTests += $TestName
    }
}

function Test-ByteArrayEqual {
    param(
        [byte[]]$Expected,
        [byte[]]$Actual
    )

    if ($Expected.Length -ne $Actual.Length) {
        return $false
    }

    for ($i = 0; $i -lt $Expected.Length; $i++) {
        if ($Expected[$i] -ne $Actual[$i]) {
            return $false
        }
    }

    return $true
}

function New-TestRepo {
    param(
        [switch]$ConfigurePushDefaults,
        [string[]]$GitIgnorePatterns,
        [switch]$SkipFakeCspell
    )

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) "agent-preflight-test-$([System.Guid]::NewGuid().ToString('N').Substring(0,8))"
    $scriptsDir = Join-Path $tempRoot 'scripts'
    New-Item -ItemType Directory -Path $scriptsDir -Force | Out-Null

    $repoRoot = Split-Path -Parent $PSScriptRoot | Split-Path -Parent
    Copy-Item (Join-Path $repoRoot 'scripts/agent-preflight.ps1') (Join-Path $scriptsDir 'agent-preflight.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint_meta_files.py') (Join-Path $scriptsDir 'lint_meta_files.py') -Force
    foreach ($module in @('configure_git_defaults.py', 'lint_skill_sizes.py', 'cli_encoding.py', 'csharp_sources.py', 'check_eol.py', 'normalize_eol.py', 'validate_lint_error_codes.py', 'doc_counts.py', 'lint_tests.py', 'lint_comment_block_form.py', 'run_node_bin.py', 'fix_markdown_fence_languages.py', 'powershell_json.py', 'generate_agent_skill_stubs.py')) {
        Copy-Item (Join-Path $repoRoot "scripts/$module") (Join-Path $scriptsDir $module) -Force
    }
    $pythonProject = Join-Path $scriptsDir 'python~'
    New-Item -ItemType Directory -Path $pythonProject -Force | Out-Null
    Copy-Item (Join-Path $repoRoot 'scripts/python~/pyproject.toml') (Join-Path $pythonProject 'pyproject.toml') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/python~/uv.lock') (Join-Path $pythonProject 'uv.lock') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/git-staging-helpers.ps1') (Join-Path $scriptsDir 'git-staging-helpers.ps1') -Force
    # agent-preflight.ps1 dot-sources these helpers at startup; omitting the
    # copy would surface as an obscure "path not found" during the dot-source
    # line rather than the actual test we're trying to run.
    Copy-Item (Join-Path $repoRoot 'scripts/git-push-defaults-helpers.ps1') (Join-Path $scriptsDir 'git-push-defaults-helpers.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/git-path-helpers.ps1') (Join-Path $scriptsDir 'git-path-helpers.ps1') -Force
    # agent-preflight resolves license years by forking this, its sibling, rather than running a
    # second copy of the walk (#681). A fixture without it makes the license check skip, which the
    # LicenseHeaderDrift_Message assertion below turns red -- so that test is this copy's control.
    Copy-Item (Join-Path $repoRoot 'scripts/license-year-lib.sh') (Join-Path $scriptsDir 'license-year-lib.sh') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/run-node-bin.js') (Join-Path $scriptsDir 'run-node-bin.js') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/run-oxfmt.js') (Join-Path $scriptsDir 'run-oxfmt.js') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/fix-markdown-fence-languages.ps1') (Join-Path $scriptsDir 'fix-markdown-fence-languages.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint-duplicate-usings.ps1') (Join-Path $scriptsDir 'lint-duplicate-usings.ps1') -Force
    foreach ($name in @('lint_duplicate_usings.py', 'lint_unity_file_naming.py', 'csharp_sources.py')) {
        Copy-Item (Join-Path $repoRoot 'scripts' $name) (Join-Path $scriptsDir $name) -Force
    }
    Copy-Item (Join-Path $repoRoot 'scripts/lint-tests.ps1') (Join-Path $scriptsDir 'lint-tests.ps1') -Force
    # No .config/dotnet-tools.json is copied on purpose: these fixtures are synthetic repositories
    # whose C# is written to exercise .meta and staging behavior, not formatting. agent-preflight
    # passes -SkipWhenUnavailable, so the CSharpier step reports a skip here instead of failing.
    Copy-Item (Join-Path $repoRoot 'scripts/lint-csharp-format.ps1') (Join-Path $scriptsDir 'lint-csharp-format.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint_csharp_format.py') (Join-Path $scriptsDir 'lint_csharp_format.py') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/comment-stripping.ps1') (Join-Path $scriptsDir 'comment-stripping.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/check-eol.ps1') (Join-Path $scriptsDir 'check-eol.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/normalize-eol.ps1') (Join-Path $scriptsDir 'normalize-eol.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint-changelog.ps1') (Join-Path $scriptsDir 'lint-changelog.ps1') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint_changelog.py') (Join-Path $scriptsDir 'lint_changelog.py') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint-cspell-config.js') (Join-Path $scriptsDir 'lint-cspell-config.js') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/lint_cspell_config.py') (Join-Path $scriptsDir 'lint_cspell_config.py') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/cspell_config.py') (Join-Path $scriptsDir 'cspell_config.py') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/cli_encoding.py') (Join-Path $scriptsDir 'cli_encoding.py') -Force
    Copy-Item (Join-Path $repoRoot 'scripts/validate-lint-error-codes.ps1') (Join-Path $scriptsDir 'validate-lint-error-codes.ps1') -Force
    # configure-git-defaults.ps1 is preserved as a CLI entry point; it also
    # depends on git-push-defaults-helpers.ps1 (already copied above).
    Copy-Item (Join-Path $repoRoot 'scripts/configure-git-defaults.ps1') (Join-Path $scriptsDir 'configure-git-defaults.ps1') -Force

    if ($null -ne $GitIgnorePatterns -and $GitIgnorePatterns.Count -gt 0) {
        Set-Content -Path (Join-Path $tempRoot '.gitignore') -Value $GitIgnorePatterns -Encoding UTF8
    }

    if (-not $SkipFakeCspell) {
        Add-FakeCspellPackage -RepoPath $tempRoot -Mode Pass
    }

    Push-Location $tempRoot
    try {
        git init -q
        [IO.File]::AppendAllText((Join-Path $tempRoot ".git/info/exclude"), "`n/scripts/__pycache__/`n")
        git add .
        git -c user.email=test@example.com -c user.name=test commit -q -m 'init'
        if ($ConfigurePushDefaults) {
            git config --local push.autoSetupRemote true
            git config --local push.default simple
        }
    }
    finally {
        Pop-Location
    }

    return $tempRoot
}

function Invoke-Preflight {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath,
        [string[]]$Arguments,
        [hashtable]$EnvOverrides,
        [switch]$UseCli
    )

    $previousValues = @{}
    if ($null -ne $EnvOverrides) {
        foreach ($key in $EnvOverrides.Keys) {
            if (Test-Path "Env:$key") {
                $previousValues[$key] = [Environment]::GetEnvironmentVariable($key)
            }
            else {
                $previousValues[$key] = $null
            }

            [Environment]::SetEnvironmentVariable($key, [string]$EnvOverrides[$key])
        }
    }

    Push-Location $RepoPath
    try {
        if ($UseCli) {
            $output = & pwsh -NoProfile -File scripts/agent-preflight.ps1 @Arguments 2>&1
            return @{
                ExitCode = $LASTEXITCODE
                Output = ($output -join "`n")
            }
        }

        return Invoke-IsolatedPreflight -ScriptPath (Join-Path $RepoPath 'scripts/agent-preflight.ps1') -Arguments $Arguments
    }
    finally {
        Pop-Location

        if ($null -ne $EnvOverrides) {
            foreach ($key in $EnvOverrides.Keys) {
                if ($null -eq $previousValues[$key]) {
                    Remove-Item -Path "Env:$key" -ErrorAction SilentlyContinue
                }
                else {
                    [Environment]::SetEnvironmentVariable($key, $previousValues[$key])
                }
            }
        }
    }
}

function Invoke-IsolatedPreflight {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptPath,
        [string[]]$Arguments
    )

    if ($null -eq $Arguments) {
        $Arguments = @()
    }

    $runner = [System.Management.Automation.PowerShell]::Create()
    try {
        $null = $runner.AddScript('param($WorkingDirectory) Set-Location -LiteralPath $WorkingDirectory').AddArgument((Split-Path -Parent (Split-Path -Parent $ScriptPath)))
        $null = $runner.Invoke()
        if ($runner.HadErrors) {
            throw "Runspace failed to enter fixture repository: $($runner.Streams.Error -join [Environment]::NewLine)"
        }

        $runner.Commands.Clear()
        $null = $runner.AddCommand($ScriptPath)
        for ($index = 0; $index -lt $Arguments.Count; $index++) {
            $name = $Arguments[$index].TrimStart('-')
            if ($name -eq 'Fix') {
                $null = $runner.AddParameter('Fix')
                continue
            }

            if ($name -ne 'Paths' -and $name -ne 'PathList') {
                throw "Unsupported preflight fixture argument: $($Arguments[$index])"
            }

            if ($index + 1 -ge $Arguments.Count) {
                throw "Missing value for preflight fixture argument: $($Arguments[$index])"
            }

            $index++
            $null = $runner.AddParameter($name, $Arguments[$index])
        }

        $result = $runner.Invoke()
        $output = [System.Collections.Generic.List[string]]::new()
        foreach ($item in $result) {
            $output.Add($item.ToString())
        }
        foreach ($item in $runner.Streams.Information) {
            $output.Add($item.MessageData.ToString())
        }
        foreach ($item in $runner.Streams.Warning) {
            $output.Add($item.Message)
        }
        foreach ($item in $runner.Streams.Error) {
            $output.Add($item.ToString())
        }

        if ($runner.Streams.Error.Count -gt 0) {
            throw "Preflight emitted a PowerShell error: $($output -join [Environment]::NewLine)"
        }

        $exitCode = $runner.Runspace.SessionStateProxy.GetVariable('LASTEXITCODE')
        if ($null -eq $exitCode) {
            throw 'Preflight did not set an exit code.'
        }

        return @{
            ExitCode = [int]$exitCode
            Output = ($output -join "`n")
        }
    }
    finally {
        $runner.Dispose()
    }
}

function Get-StagedPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath
    )

    Push-Location $RepoPath
    try {
        $output = & git diff --cached --name-only --diff-filter=ACMR 2>&1
        if ($LASTEXITCODE -ne 0) {
            return @()
        }

        return @($output | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    finally {
        Pop-Location
    }
}

function Add-FakeOxfmtPackage {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath
    )

    $oxfmtBinDir = Join-Path $RepoPath 'node_modules/oxfmt/bin'
    New-Item -ItemType Directory -Path $oxfmtBinDir -Force | Out-Null
    Set-Content -Path (Join-Path $RepoPath 'node_modules/oxfmt/package.json') -Value '{"bin":"./bin/oxfmt.cjs"}' -Encoding ascii
    $oxfmtBin = Join-Path $oxfmtBinDir 'oxfmt.cjs'
    $script = @'
#!/usr/bin/env node
if (process.argv.includes("--version")) {
  console.log("3.8.3");
}
process.exit(0);
'@
    Set-Content -Path $oxfmtBin -Value $script -Encoding ascii
}

function Add-FakeMarkdownlintPackage {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath
    )

    $binDir = Join-Path $RepoPath 'node_modules/markdownlint-cli'
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
    Set-Content -Path (Join-Path $binDir 'package.json') -Value '{"bin":{"markdownlint":"markdownlint.js"}}' -Encoding ascii
    $script = @'
#!/usr/bin/env node
if (process.argv.includes("--version")) {
  console.log("0.48.0");
}
process.exit(0);
'@
    Set-Content -Path (Join-Path $binDir 'markdownlint.js') -Value $script -Encoding ascii
}

function Add-FakeCspellPackage {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath,
        [Parameter(Mandatory = $true)]
        [ValidateSet('Pass', 'FailLint', 'VerifyFileList')]
        [string]$Mode
    )

    $exitCode = if ($Mode -eq 'FailLint') { '1' } else { '0' }
    $binDir = Join-Path $RepoPath 'node_modules/cspell/bin'
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
    Set-Content -Path (Join-Path $RepoPath 'node_modules/cspell/package.json') -Value '{"bin":{"cspell":"bin/cspell.cjs"}}' -Encoding ascii
    $verifyBody = @'
  // The real cspell resolves --file-list entries relative to the LIST FILE, not the working
  // directory. The preflight writes that list to the system temp directory, so repo-relative
  // entries silently became /tmp/<path> and every file was skipped while the summary still read
  // clean. Refusing an unresolvable entry here is what makes that regression fail the suite.
  const fs = require("fs");
  const path = require("path");
  const index = process.argv.indexOf("--file-list");
  if (index < 0 || !process.argv[index + 1]) {
    console.error("cspell stub: expected --file-list");
    process.exit(2);
  }
  const listPath = process.argv[index + 1];
  const listDir = path.dirname(path.resolve(listPath));
  const entries = fs
    .readFileSync(listPath, "utf8")
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  if (entries.length === 0) {
    console.error("cspell stub: the file list was empty");
    process.exit(2);
  }
  for (const entry of entries) {
    const resolved = path.isAbsolute(entry) ? entry : path.join(listDir, entry);
    if (!fs.existsSync(resolved)) {
      console.error("cspell stub: file list entry does not resolve: " + resolved);
      process.exit(2);
    }
  }
  process.exit(0);
'@

    $lintBody = if ($Mode -eq 'VerifyFileList') { $verifyBody } else { "  process.exit(__EXIT_CODE__);" }

    $script = @'
#!/usr/bin/env node
if (process.argv.includes("--version")) {
  console.log("10.0.0");
  process.exit(0);
}
if (process.argv.includes("lint")) {
__LINT_BODY__
}
process.exit(0);
'@
    $script = $script.Replace('__LINT_BODY__', $lintBody)
    $script = $script.Replace('__EXIT_CODE__', $exitCode)
    Set-Content -Path (Join-Path $binDir 'cspell.cjs') -Value $script -Encoding ascii
}

function Add-FakeNpmRepairCommand {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoPath
    )

    $scriptPath = Join-Path $RepoPath 'fake-npm-repair.ps1'
    $script = @'
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Arguments
)

if ($Arguments.Count -lt 1 -or $Arguments[0] -ne 'ci') {
    Write-Error "Expected npm ci arguments, got: $($Arguments -join ' ')"
    exit 2
}

$oxfmtBinDir = Join-Path (Get-Location).Path 'node_modules/oxfmt/bin'
New-Item -ItemType Directory -Path $oxfmtBinDir -Force | Out-Null
Set-Content -Path (Join-Path (Get-Location).Path 'node_modules/oxfmt/package.json') -Value '{"bin":"./bin/oxfmt.cjs"}' -Encoding ascii
$oxfmtScript = @(
    '#!/usr/bin/env node',
    'if (process.argv.includes("--version")) {',
    '  console.log("3.8.3");',
    '}',
    'process.exit(0);'
) -join [Environment]::NewLine
Set-Content -Path (Join-Path $oxfmtBinDir 'oxfmt.cjs') -Value $oxfmtScript -Encoding ascii

$markdownlintDir = Join-Path (Get-Location).Path 'node_modules/markdownlint-cli'
New-Item -ItemType Directory -Path $markdownlintDir -Force | Out-Null
Set-Content -Path (Join-Path $markdownlintDir 'package.json') -Value '{"bin":{"markdownlint":"markdownlint.js"}}' -Encoding ascii
$markdownlintScript = @(
    '#!/usr/bin/env node',
    'if (process.argv.includes("--version")) {',
    '  console.log("0.48.0");',
    '}',
    'process.exit(0);'
) -join [Environment]::NewLine
Set-Content -Path (Join-Path $markdownlintDir 'markdownlint.js') -Value $markdownlintScript -Encoding ascii

$cspellBinDir = Join-Path (Get-Location).Path 'node_modules/cspell/bin'
New-Item -ItemType Directory -Path $cspellBinDir -Force | Out-Null
Set-Content -Path (Join-Path (Get-Location).Path 'node_modules/cspell/package.json') -Value '{"bin":{"cspell":"bin/cspell.cjs"}}' -Encoding ascii
$cspellScript = @(
    '#!/usr/bin/env node',
    'if (process.argv.includes("--version")) {',
    '  console.log("10.0.0");',
    '  process.exit(0);',
    '}',
    'if (process.argv.includes("lint")) {',
    '  process.exit(0);',
    '}',
    'process.exit(0);'
) -join [Environment]::NewLine
Set-Content -Path (Join-Path $cspellBinDir 'cspell.cjs') -Value $cspellScript -Encoding ascii

exit 0
'@
    Set-Content -Path $scriptPath -Value $script -Encoding UTF8
    return $scriptPath
}

function Invoke-BoundedPipeProcess {
    param(
        [string]$FileName,
        [string[]]$Arguments,
        [string]$WorkingDirectory
    )

    $process = $null
    try {
        $info = [System.Diagnostics.ProcessStartInfo]::new()
        $info.FileName = $FileName
        foreach ($argument in $Arguments) {
            [void]$info.ArgumentList.Add($argument)
        }
        $info.WorkingDirectory = $WorkingDirectory
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $process = [System.Diagnostics.Process]::Start($info)
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $completed = $process.WaitForExit(10000)
        if (-not $completed) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        return [pscustomobject]@{
            Completed = $completed
            ExitCode  = $process.ExitCode
            Stdout    = $stdoutTask.GetAwaiter().GetResult()
            Stderr    = $stderrTask.GetAwaiter().GetResult()
        }
    }
    finally {
        if ($null -ne $process) {
            if (-not $process.HasExited) {
                $process.Kill($true)
                $process.WaitForExit()
            }
            $process.Dispose()
        }
    }
}

function Test-GitStderrPipeDrain {
    $repoPath = New-TestRepo -ConfigurePushDefaults
    try {
        $arguments = @('-c', "alias.pressure=!printf '%100000s' x >&2; exit 37", 'pressure')
        $control = Invoke-BoundedPipeProcess -FileName (Get-Command git -ErrorAction Stop).Source -Arguments $arguments -WorkingDirectory $repoPath
        $stderrBytes = [System.Text.Encoding]::UTF8.GetByteCount($control.Stderr)
        Write-TestResult 'GitStderrPipeDrain_ActualPressure' ($control.Completed -and $control.ExitCode -eq 37 -and $control.Stdout -eq '' -and $stderrBytes -eq 100000) "Expected real Git to emit 100000 stderr bytes and exit 37 within 10 seconds; completed=$($control.Completed), exit=$($control.ExitCode), stderrBytes=$stderrBytes."

        $sourceRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $sourceRoot 'scripts/agent-preflight.ps1'), [ref]$null, [ref]$errors)
        if ($errors.Count -gt 0) {
            throw "Preflight source parse failed: $($errors -join '; ')"
        }
        $runner = [System.Collections.Generic.List[string]]::new()
        $runner.Add('param([string]$Helper, [string]$RepoRoot)')
        $runner.Add("Set-StrictMode -Version Latest`n`$ErrorActionPreference = 'Stop'")
        foreach ($name in @('Split-NulPathText', 'Invoke-GitPathList', 'Invoke-GitRawText')) {
            $functions = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $false))
            if ($functions.Count -ne 1) {
                throw "Expected exactly one actual preflight function named $name."
            }
            $runner.Add($functions[0].Extent.Text)
        }
        $runner.Add(@'
$result = & $Helper -RepoRoot $RepoRoot -Arguments @('-c', "alias.pressure=!printf '%100000s' x >&2; exit 37", 'pressure')
if ($Helper -eq 'Invoke-GitPathList') {
    if (@($result).Count -ne 0) {
        throw 'A failed Git command must return no paths.'
    }
}
else {
    if ($result.ExitCode -ne 37 -or $result.Stdout -ne '') {
        throw 'Raw Git failure exit code or stdout changed.'
    }
}
Write-Output 'PIPE_RETURN_OK'
exit 0
'@)
        $runnerPath = Join-Path $repoPath 'scripts/pipe-pressure-helper.ps1'
        [System.IO.File]::WriteAllText($runnerPath, ($runner -join "`n"))
        foreach ($helper in @('Invoke-GitPathList', 'Invoke-GitRawText')) {
            $result = Invoke-BoundedPipeProcess -FileName (Get-Command pwsh -ErrorAction Stop).Source -Arguments @('-NoProfile', '-File', $runnerPath, '-Helper', $helper, '-RepoRoot', $repoPath) -WorkingDirectory $repoPath
            Write-TestResult "GitStderrPipeDrain.$helper.CompletesWithinTimeout" $result.Completed "The actual helper did not complete within 10 seconds. Stderr: $($result.Stderr)"
            if ($helper -eq 'Invoke-GitPathList') {
                Write-TestResult "GitStderrPipeDrain.$helper.PreservesFailureStatus" ($result.Completed -and $result.ExitCode -eq 37 -and -not $result.Stdout.Contains('PIPE_RETURN_OK') -and $result.Stderr.Contains('failed with exit code 37: x')) "The actual path-query failure was lost. Exit=$($result.ExitCode); stderr=$($result.Stderr)"
            } else {
                Write-TestResult "GitStderrPipeDrain.$helper.PreservesReturnSemantics" ($result.Completed -and $result.ExitCode -eq 0 -and $result.Stdout.Contains('PIPE_RETURN_OK')) "The actual helper's return semantics failed. Exit=$($result.ExitCode); stderr=$($result.Stderr)"
            }
        }
    }
    finally {
        Remove-Item -LiteralPath $repoPath -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Get-AdmissionSnapshot {
    param([string]$RepoPath)
    $rows = @()
    foreach ($file in Get-ChildItem -LiteralPath $RepoPath -File -Recurse -Force) {
        $relative = $file.FullName.Substring($RepoPath.TrimEnd([IO.Path]::DirectorySeparatorChar).Length + 1).Replace('\', '/')
        if ($relative.StartsWith('.git/') -and $relative -notin @('.git/config', '.git/index')) { continue }
        $rows += [ordered]@{ path = $relative; sha = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash; bytes = $file.Length; modified = $file.LastWriteTimeUtc.Ticks; attributes = [int]$file.Attributes }
    }
    return ($rows | Sort-Object { $_.path } | ConvertTo-Json -Depth 5 -Compress)
}

function New-AdmissionRepo {
    param([switch]$UnsafeConfig)
    $repo = New-TestRepo -ConfigurePushDefaults:(!$UnsafeConfig) -GitIgnorePatterns @('node_modules/', 'pre-commit.log')
    & uv run --quiet --project (Join-Path $repo 'scripts/python~') --locked --no-dev python -c 'import sys; sys.path.insert(0, sys.argv[1]); import check_eol, validate_lint_error_codes, configure_git_defaults' (Join-Path $repo 'scripts')
    if ($LASTEXITCODE -ne 0) { throw 'The admission fixture requires its Python tools to be installed before taking byte snapshots.' }
    [void][IO.Directory]::CreateDirectory((Join-Path $repo 'Runtime'))
    foreach ($name in @('Selected', 'Additional', 'User')) {
        [IO.File]::WriteAllText((Join-Path $repo "Runtime/$name.png.meta"), ("fileFormatVersion: 2`r`n" + "guid: 0123456789abcdef0123456789abcdef`r`n"))
    }
    [IO.File]::WriteAllText((Join-Path $repo '-selected.png.meta'), ("fileFormatVersion: 2`r`n" + "guid: 0123456789abcdef0123456789abcdef`r`n"))
    [void][IO.Directory]::CreateDirectory((Join-Path $repo '.githooks'))
    [IO.File]::WriteAllText((Join-Path $repo '.githooks/pre-commit'), 'exit 0')
    & git -C $repo add .
    & git -C $repo -c user.email=test@example.com -c user.name=test commit -q -m 'admission fixture'
    foreach ($name in @('Selected', 'Additional', 'User')) {
        [IO.File]::WriteAllText((Join-Path $repo "Runtime/$name.png.meta"), ("fileFormatVersion: 2`n" + "guid: fedcba9876543210fedcba9876543210`n"))
    }
    [IO.File]::WriteAllText((Join-Path $repo '-selected.png.meta'), ("fileFormatVersion: 2`n" + "guid: fedcba9876543210fedcba9876543210`n"))
    [IO.File]::WriteAllText((Join-Path $repo 'user-untracked.txt'), 'untracked user bytes')
    [IO.File]::WriteAllText((Join-Path $repo '.githooks/pre-commit.log'), 'owned ignored user artifact')
    & git -C $repo add -- Runtime/Selected.png.meta
    return $repo
}

function Test-GitDiscoveryFailurePreflight {
    foreach ($mode in @('Default', 'Explicit')) {
        foreach ($fixMode in @($false, $true)) {
            foreach ($failure in @('CorruptIndex', 'NonRepository')) {
                $repo = New-AdmissionRepo -UnsafeConfig:$fixMode
                try {
                    if (-not $fixMode) { Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force }
                    if ($failure -eq 'CorruptIndex') {
                        [IO.File]::WriteAllBytes((Join-Path $repo '.git/index'), [Text.Encoding]::UTF8.GetBytes('invalid index witness'))
                    } else {
                        Remove-Item -LiteralPath (Join-Path $repo '.git') -Recurse -Force
                    }
                    $before = Get-AdmissionSnapshot $repo
                    $baseline = Invoke-BoundedPipeProcess -FileName (Get-Command git -ErrorAction Stop).Source -Arguments @('diff', '--name-only', '-z', '--diff-filter=ACMRTUXB') -WorkingDirectory $repo
                    if (-not $baseline.Completed -or $baseline.ExitCode -eq 0 -or [string]::IsNullOrWhiteSpace($baseline.Stderr)) { throw 'Actual Git failure baseline was not established.' }
                    $originalDiagnostic = ($baseline.Stderr -split '\r?\n')[0]
                    $arguments = @()
                    if ($mode -eq 'Explicit') { $arguments = @('-Paths', 'Runtime/Selected.png.meta') }
                    if ($fixMode) { $arguments = @('-Fix') + $arguments }
                    $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
                    $label = "GitDiscovery_${mode}_${failure}_Fix${fixMode}"
                    Write-TestResult "${label}_GitStatusPreserved" ($result.ExitCode -eq $baseline.ExitCode) $result.Output
                    Write-TestResult "${label}_OriginalDiagnostic" ($result.Output.Contains($originalDiagnostic) -and $result.Output -notmatch 'Nothing to validate|All relevant changed-file checks passed') $result.Output
                    Write-TestResult "${label}_NoMutation" ((Get-AdmissionSnapshot $repo) -ceq $before) 'Failed required discovery changed files, metadata, config or index.'
                }
                finally { Remove-Item -LiteralPath $repo -Recurse -Force }
            }
        }
    }
    $repo = New-TestRepo -ConfigurePushDefaults
    try {
        [IO.File]::WriteAllBytes((Join-Path $repo '.git/index'), [Text.Encoding]::UTF8.GetBytes('invalid index witness'))
        $sourceRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
        $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $sourceRoot 'scripts/agent-preflight.ps1'), [ref]$null, [ref]$errors)
        if ($errors.Count -gt 0) { throw 'Actual preflight source did not parse.' }
        $runner = [Collections.Generic.List[string]]::new()
        $runner.Add('param([string]$Helper, [string]$RepoRoot)')
        $runner.Add("Set-StrictMode -Version Latest`n`$ErrorActionPreference = 'Stop'")
        foreach ($name in @('Split-NulPathText', 'Invoke-GitPathList', 'Get-GitChangedPaths', 'Get-GitStagedPaths', 'Get-GitUnstagedOrUntrackedPaths')) {
            $functions = @($ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name }, $false))
            if ($functions.Count -ne 1) { throw "Expected one actual preflight function named $name." }
            $runner.Add($functions[0].Extent.Text)
        }
        $runner.Add(@'
if ($Helper -ceq 'Invoke-GitPathList') {
    & $Helper -RepoRoot $RepoRoot -Arguments @('ls-files', '--others', '--exclude-standard', '-z')
} else {
    & $Helper -RepoRoot $RepoRoot
}
[Console]::WriteLine('UNEXPECTED_CONTINUATION')
exit 0
'@)
        $path = Join-Path $repo 'scripts/actual-path-query.ps1'
        [IO.File]::WriteAllText($path, ($runner -join "`n"))
        foreach ($helper in @('Get-GitChangedPaths', 'Get-GitStagedPaths', 'Get-GitUnstagedOrUntrackedPaths', 'Invoke-GitPathList')) {
            $result = Invoke-BoundedPipeProcess -FileName (Get-Command pwsh -ErrorAction Stop).Source -Arguments @('-NoProfile', '-File', $path, '-Helper', $helper, '-RepoRoot', $repo) -WorkingDirectory $repo
            Write-TestResult "GitDiscovery_${helper}_FailurePropagated" ($result.Completed -and $result.ExitCode -eq 128) ($result.Stdout + $result.Stderr)
            Write-TestResult "GitDiscovery_${helper}_DiagnosticPreserved" ($result.Stderr.Contains('index file smaller than expected')) ($result.Stdout + $result.Stderr)
            Write-TestResult "GitDiscovery_${helper}_NoContinuation" (-not $result.Stdout.Contains('UNEXPECTED_CONTINUATION')) 'Failed discovery returned as an empty successful set.'
        }
    }
    finally { Remove-Item -LiteralPath $repo -Recurse -Force }
}

function Test-ScopedDestinationTransition {
    . (Join-Path $PSScriptRoot '../git-staging-helpers.ps1')
    foreach ($kind in @('Inside', 'Outside', 'GeneratedInside')) {
        $repo = New-TestRepo -ConfigurePushDefaults
        $outside = $repo + '-outside.json'
        $generated = $kind -ceq 'GeneratedInside'
        $alias = if ($generated) { '.agents/skills/linked/SKILL.md' } else { 'alias.json' }
        $link = Join-Path $repo $alias
        try {
            Add-FakeOxfmtPackage -RepoPath $repo
            $oldName = if ($generated) { 'old.md' } else { 'old.json' }
            $newName = if ($generated) { 'new.md' } else { 'new.json' }
            $old = Join-Path $repo $oldName
            $actual = if ($kind -ceq 'Outside') { $outside } else { Join-Path $repo $newName }
            [void][IO.Directory]::CreateDirectory((Split-Path $link -Parent))
            $selection = 'alias.json'
            if ($generated) {
                Add-FakeMarkdownlintPackage -RepoPath $repo
                $selection = '.llm/skills/input.md'
                [void][IO.Directory]::CreateDirectory((Join-Path $repo '.llm/skills'))
                [IO.File]::WriteAllText((Join-Path $repo $selection), "# Input`n")
                [IO.File]::WriteAllText((Join-Path $repo 'scripts/lint-skill-sizes.ps1'), 'param([string[]]$Paths, [switch]$FailOnCritical, [switch]$VerboseOutput) exit 0')
                [IO.File]::WriteAllText((Join-Path $repo 'scripts/lint-llm-instructions.ps1'), 'param([switch]$Fix,[switch]$VerboseOutput) $root=Split-Path $PSScriptRoot -Parent; [IO.File]::WriteAllText((Join-Path $root "new.md"),"overwritten"); [IO.File]::WriteAllText((Join-Path $root "formatter-write.marker"),"unsafe"); exit 0')
            }
            [IO.File]::WriteAllText($old, '{"old":true}')
            [IO.File]::WriteAllText($actual, '{"base":true}')
            [void](New-Item -ItemType SymbolicLink -Path $link -Target $old)
            Push-Location $repo
            try {
                $items = @($oldName, $alias)
                if ($kind -cne 'Outside') { $items += $newName }
                if ((Invoke-GitAddWithRetry -Items $items -IndexLockPath (Join-Path $repo '.git/index.lock')) -ne 0) { throw 'Fixture staging failed' }
            } finally { Pop-Location }
            [IO.File]::WriteAllText($actual, '{"user":"unstaged"}')
            $before = @((Get-FileHash -LiteralPath $actual).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash) -join '|'
            $script = @'
const fs = require('fs');
const path = require('path');
if (process.argv.includes('--version')) {
  fs.unlinkSync('alias.json');
  fs.symlinkSync(REPLACE_DESTINATION, 'alias.json');
  console.log('3.8.3');
}
if (process.argv.includes('--write')) {
  fs.writeFileSync('alias.json', '{"overwritten":true}');
  fs.writeFileSync('formatter-write.marker', 'unsafe');
}
'@
            $destinationJson = ConvertTo-Json -InputObject $actual -Compress
            [IO.File]::WriteAllText((Join-Path $repo 'node_modules/oxfmt/bin/oxfmt.cjs'), $script.Replace('REPLACE_DESTINATION', $destinationJson).Replace('alias.json', $alias))
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $selection) -UseCli
            $after = @((Get-FileHash -LiteralPath $actual).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash) -join '|'
            $message = if ($kind -ceq 'Outside') { 'outside the repository' } else { 'safety discovery' }
            Write-TestResult "DiscoveryScope_Retarget${kind}_Refused" ($result.ExitCode -ne 0 -and $result.Output.Contains($message)) $result.Output
            Write-TestResult "DiscoveryScope_Retarget${kind}_NoFormatterWrite" (-not (Test-Path -LiteralPath (Join-Path $repo 'formatter-write.marker'))) $result.Output
            Write-TestResult "DiscoveryScope_Retarget${kind}_UserBytesAndIndexPreserved" ($before -ceq $after) $result.Output
        } finally {
            if (Test-Path -LiteralPath $link) { [IO.File]::Delete($link) }
            Remove-Item -LiteralPath $repo -Recurse -Force
            if (Test-Path -LiteralPath $outside) { Remove-Item -LiteralPath $outside -Force }
        }
    }
}

function Test-GeneratedPreflightSafety {
    $sourceRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    foreach ($generated in @('AgentStub', 'ClaudeStub', 'Analyzer', 'ProtoGenerator', 'OdinMigrationGenerator')) {
        $repo = New-TestRepo -ConfigurePushDefaults
        try {
            Add-FakeOxfmtPackage -RepoPath $repo
            Add-FakeMarkdownlintPackage -RepoPath $repo
            if ($generated.EndsWith('Stub')) {
                $selected = '.llm/skills/input.md'
                $destination = if ($generated -ceq 'AgentStub') { '.agents/skills/stale/SKILL.md' } else { '.claude/skills/stale/SKILL.md' }
                [void][IO.Directory]::CreateDirectory((Join-Path $repo '.llm/skills'))
                [IO.File]::WriteAllText((Join-Path $repo $selected), "# Input`n`n<!-- trigger: input | Input | Core -->`n")
                [IO.File]::WriteAllText((Join-Path $repo 'scripts/lint-skill-sizes.ps1'), 'param([string[]]$Paths, [switch]$FailOnCritical, [switch]$VerboseOutput) exit 0')
                Copy-Item -LiteralPath (Join-Path $sourceRoot 'scripts/generate-agent-skill-stubs.mjs') -Destination (Join-Path $repo 'scripts/generate-agent-skill-stubs.mjs')
                [IO.File]::WriteAllText((Join-Path $repo 'scripts/lint-llm-instructions.ps1'), 'param([switch]$Fix, [switch]$VerboseOutput) & node (Join-Path $PSScriptRoot "generate-agent-skill-stubs.mjs") --write; $code=$LASTEXITCODE; [IO.File]::WriteAllText((Join-Path (Split-Path $PSScriptRoot -Parent) "generated-write.marker"), "generator ran"); exit $code')
            } else {
                $project = switch ($generated) { 'Analyzer' { 'Analyzers' } 'ProtoGenerator' { 'Proto.Generator' } default { 'OdinMigration.Generator' } }
                $selected = 'Generator~/WallstopStudios.UnityHelpers.' + $project + '/input.csproj'
                $destination = 'Runtime/Analyzers/WallstopStudios.UnityHelpers.' + $project + '.dll'
                [void][IO.Directory]::CreateDirectory((Split-Path (Join-Path $repo $selected) -Parent))
                [IO.File]::WriteAllText((Join-Path $repo $selected), '<Project />')
                $compiler = 'const fs=require("fs"); fs.writeFileSync("REPLACE_DESTINATION", "rebuilt DLL bytes"); fs.writeFileSync("generated-write.marker", "compiler ran");'
                [IO.File]::WriteAllText((Join-Path $repo 'scripts/verify-shipped-analyzers.js'), $compiler.Replace('REPLACE_DESTINATION', $destination))
            }
            [void][IO.Directory]::CreateDirectory((Split-Path (Join-Path $repo $destination) -Parent))
            [IO.File]::WriteAllText((Join-Path $repo $destination), 'user untracked generated file<!-- Generated by scripts/generate-agent-skill-stubs.mjs; edit the canonical skill instead. -->')
            $before = (Get-FileHash -LiteralPath (Join-Path $repo $destination)).Hash
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $selected) -UseCli
            Write-TestResult "DiscoveryScope_${generated}_RefusedBeforeGenerator" ($result.ExitCode -ne 0 -and $result.Output.Contains('pre-existing unstaged changes') -and -not (Test-Path -LiteralPath (Join-Path $repo 'generated-write.marker'))) $result.Output
            Write-TestResult "DiscoveryScope_${generated}_UntrackedBytesPreserved" ((Test-Path -LiteralPath (Join-Path $repo $destination)) -and (Get-FileHash -LiteralPath (Join-Path $repo $destination)).Hash -ceq $before) $result.Output
        } finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }

}

function Test-RepositoryRootWriteDestination {
    foreach ($kind in @('SelectedDirectory', 'GeneratedTree', 'GeneratedChild')) {
        foreach ($poisonGit in @($false, $true)) {
            $repo = New-TestRepo -ConfigurePushDefaults
            $relativeLink = switch ($kind) { 'SelectedDirectory' { 'root-alias' } 'GeneratedTree' { '.agents/skills' } default { '.agents/skills/linked-root' } }
            $link = Join-Path $repo $relativeLink
            try {
                Add-FakeOxfmtPackage -RepoPath $repo
                Add-FakeMarkdownlintPackage -RepoPath $repo
                [void][IO.Directory]::CreateDirectory((Split-Path $link -Parent))
                [void][IO.Directory]::CreateDirectory((Join-Path $repo '.llm/skills'))
                [IO.File]::WriteAllText((Join-Path $repo '.llm/skills/input.md'), "# Input`n")
                $sentinel = Join-Path $repo 'user.json'
                [IO.File]::WriteAllText($sentinel, '{"user":"retained"}')
                $linkKind = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
                [void](New-Item -ItemType $linkKind -Path $link -Target $repo)
                if ($poisonGit) { [void](New-Item -ItemType HardLink -Path (Join-Path $repo '.git/unsafe-enumeration') -Target $sentinel) }
                [IO.File]::WriteAllText((Join-Path $repo 'node_modules/oxfmt/bin/oxfmt.cjs'), 'require("fs").writeFileSync("tool-started.marker", "tool ran"); console.log("3.8.3");')
                $before = @((Get-FileHash -LiteralPath $sentinel).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash) -join '|'
                $selection = if ($kind -ceq 'SelectedDirectory') { $relativeLink } else { '.llm/skills/input.md' }
                $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $selection) -UseCli
                $after = @((Get-FileHash -LiteralPath $sentinel).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash) -join '|'
                $name = "DiscoveryScope_RootAlias_${kind}_PoisonGit${poisonGit}"
                Write-TestResult "${name}_RefusedAtRoot" ($result.ExitCode -ne 0 -and $result.Output.Contains('write destination resolves to repository root')) $result.Output
                Write-TestResult "${name}_BeforeTools" (-not (Test-Path -LiteralPath (Join-Path $repo 'tool-started.marker'))) $result.Output
                Write-TestResult "${name}_UserBytesAndIndexPreserved" ($before -ceq $after) $result.Output
                Write-TestResult "${name}_NoGitDirectoryTraversal" (-not $result.Output.Contains('Cannot prove all hard-link write destinations')) $result.Output
            } finally {
                if ([IO.Directory]::Exists($link)) { [IO.Directory]::Delete($link) }
                Remove-Item -LiteralPath $repo -Recurse -Force
            }
        }
    }
    $repo = New-TestRepo -ConfigurePushDefaults
    try {
        $scopeTokens = $null; $scopeErrors = $null
        $scopeAst = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot '../agent-preflight.ps1'), [ref]$scopeTokens, [ref]$scopeErrors)
        if (@($scopeErrors).Count -ne 0) { throw 'Actual write-scope source did not parse.' }
        foreach ($name in @('Resolve-PreflightPhysicalPath', 'Get-PreflightPhysicalRelativePath', 'Get-PreflightSafetyPaths', 'Assert-PreflightWriteScope')) {
            $definitions = @($scopeAst.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name }, $false))
            if ($definitions.Count -ne 1) { throw 'Actual write-scope helper missing or duplicated.' }
            . ([ScriptBlock]::Create($definitions[0].Extent.Text))
        }
        foreach ($wholeRepository in @($false, $true)) {
            $scope = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            if (-not $wholeRepository) { [void]$scope.Add('.') }
            $script:PreflightWriteSafety = @{ RepoRoot = $repo; Scope = $scope; WholeRepository = $wholeRepository }
            $message = ''
            try { Assert-PreflightWriteScope -Paths @('unchecked.json') } catch { $message = $_.Exception.Message }
            $correct = if ($wholeRepository) { $message -ceq '' } else { $message.Contains('write destination changed after safety discovery') }
            Write-TestResult "DiscoveryScope_RootMarkerDoesNotGrantGlobalCoverage_WholeRepository${wholeRepository}" $correct $message
        }
    } finally {
        $script:PreflightWriteSafety = $null
        Remove-Item -LiteralPath $repo -Recurse -Force
    }

}

function Test-ScopedSafetyDiscovery {
    Test-ScopedDestinationTransition
    Test-RepositoryRootWriteDestination
    . (Join-Path $PSScriptRoot '../git-staging-helpers.ps1')
    foreach ($fixMode in @($false, $true)) {
        foreach ($mode in @('Paths', 'PathList')) {
            $repo = New-TestRepo -ConfigurePushDefaults
            $trace = $repo + '.trace.json'
            $savedTrace = $env:GIT_TRACE2_EVENT
            try {
                [void][IO.Directory]::CreateDirectory((Join-Path $repo 'Runtime/Nested'))
                $selected = 'Runtime/Nested/Selected.png.meta'
                [IO.File]::WriteAllText((Join-Path $repo $selected), "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nDefaultImporter:`n  userData:`n")
                Push-Location $repo
                try { if ((Invoke-GitAddWithRetry -Items @($selected) -IndexLockPath (Join-Path $repo '.git/index.lock')) -ne 0) { throw 'Fixture staging failed' } }
                finally { Pop-Location }
                $arguments = @('-Paths', $selected)
                if ($mode -eq 'PathList') {
                    $list = $repo + '.paths'
                    [IO.File]::WriteAllText($list, $selected)
                    $arguments = @('-PathList', $list)
                }
                if ($fixMode) { $arguments = @('-Fix') + $arguments }
                $env:GIT_TRACE2_EVENT = $trace
                $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
                $queries = @(Get-Content -LiteralPath $trace | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable } | Where-Object {
                        $_.event -ceq 'start' -and (($_.argv -contains 'diff' -and $_.argv -notcontains '--cached') -or ($_.argv -contains 'ls-files' -and $_.argv -contains '--others'))
                    })
                Write-TestResult "DiscoveryScope_${mode}_Fix${fixMode}_QueriesObserved" ($queries.Count -ge 2) $result.Output
                $unscoped = @($queries | Where-Object { $_.argv -notcontains '--' -or $_.argv -notcontains (':(literal)' + $selected) })
                Write-TestResult "DiscoveryScope_${mode}_Fix${fixMode}_AllWorktreeQueriesScoped" ($unscoped.Count -eq 0) ($unscoped | ConvertTo-Json -Depth 6)
            } finally {
                $env:GIT_TRACE2_EVENT = $savedTrace
                Remove-Item -LiteralPath $repo -Recurse -Force
                foreach ($path in @($trace, ($repo + '.paths'))) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
            }
        }
    }
    foreach ($kind in @('RelativeOutside', 'FileLinkInside', 'DirectoryLinkInside', 'FileLinkOutside', 'DirectoryLinkOutside', 'HardLinkInside', 'HardLinkOutside')) {
        $repo = New-TestRepo -ConfigurePushDefaults
        $outside = $repo + '-outside'
        $links = [Collections.Generic.List[string]]::new()
        try {
            foreach ($directory in @((Join-Path $repo 'Runtime/Actual'), $outside)) { [void][IO.Directory]::CreateDirectory($directory) }
            $actual = Join-Path $repo 'Runtime/Actual/Selected.png.meta'
            $external = Join-Path $outside 'Selected.png.meta'
            foreach ($path in @($actual, $external)) { [IO.File]::WriteAllText($path, "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nDefaultImporter:`n  userData:`n") }
            Push-Location $repo
            try { if ((Invoke-GitAddWithRetry -Items @('Runtime/Actual/Selected.png.meta') -IndexLockPath (Join-Path $repo '.git/index.lock')) -ne 0) { throw 'Fixture staging failed' } }
            finally { Pop-Location }
            [IO.File]::AppendAllText($actual, "  assetBundleName: user-unstaged`n")
            $selection = '../' + [IO.Path]::GetFileName($outside) + '/Selected.png.meta'
            if ($kind.StartsWith('HardLink')) {
                $link = Join-Path $repo 'Runtime/HardAlias.png.meta'
                $target = if ($kind.EndsWith('Outside')) { $external } else { $actual }
                [void](New-Item -ItemType HardLink -Path $link -Target $target)
                $selection = 'Runtime/HardAlias.png.meta'
            } elseif ($kind.StartsWith('FileLink')) {
                $link = Join-Path $repo 'Runtime/Alias.png.meta'
                $target = if ($kind.EndsWith('Outside')) { $external } else { $actual }
                [void](New-Item -ItemType SymbolicLink -Path $link -Target $target)
                $links.Add($link); $selection = 'Runtime/Alias.png.meta'
            } elseif ($kind.StartsWith('DirectoryLink')) {
                $link = Join-Path $repo 'Runtime/Alias'
                $target = if ($kind.EndsWith('Outside')) { $outside } else { Join-Path $repo 'Runtime/Actual' }
                $linkKind = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
                [void](New-Item -ItemType $linkKind -Path $link -Target $target)
                $links.Add($link); $selection = 'Runtime/Alias/Selected.png.meta'
            }
            $before = @((Get-FileHash -LiteralPath $actual).Hash, (Get-FileHash -LiteralPath $external).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash)
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $selection) -UseCli
            $after = @((Get-FileHash -LiteralPath $actual).Hash, (Get-FileHash -LiteralPath $external).Hash, (Get-FileHash -LiteralPath (Join-Path $repo '.git/index')).Hash)
            Write-TestResult "DiscoveryScope_${kind}_Rejected" ($result.ExitCode -ne 0) $result.Output
            $expectedDiagnostic = if ($kind.StartsWith('HardLink')) { 'hard-link' } elseif ($kind.EndsWith('Inside')) { 'pre-existing unstaged changes' } else { 'outside the repository' }
            Write-TestResult "DiscoveryScope_${kind}_ExpectedRefusal" ($result.Output.Contains($expectedDiagnostic)) $result.Output
            Write-TestResult "DiscoveryScope_${kind}_BytesPreserved" (($before -join '|') -ceq ($after -join '|')) $result.Output
        } finally {
            foreach ($link in $links) {
                if ([IO.Directory]::Exists($link)) { [IO.Directory]::Delete($link) } else { [IO.File]::Delete($link) }
            }
            Remove-Item -LiteralPath $repo, $outside -Recurse -Force
        }
    }
    foreach ($selection in @('Runtime/[u]nícode space.png.meta', '--selected.png.meta', 'Runtime/Sub/../Literal.png.meta')) {
        $repo = New-TestRepo -ConfigurePushDefaults
        try {
            [void][IO.Directory]::CreateDirectory((Join-Path $repo 'Runtime/Sub'))
            $actual = [IO.Path]::GetFullPath($selection, $repo)
            [IO.File]::WriteAllText($actual, "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`n")
            $argument = if ($selection.StartsWith('-')) { './' + $selection } else { $selection }
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $argument) -UseCli
            Write-TestResult "DiscoveryScope_LiteralInput_${selection}_Accepted" ($result.ExitCode -eq 0) $result.Output
            Write-TestResult "DiscoveryScope_LiteralInput_${selection}_SelectedFixed" ([IO.File]::ReadAllText($actual).Contains("`r`n")) $result.Output
        } finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }
    $repo = New-TestRepo -ConfigurePushDefaults
    try {
        $sources = @('Runtime/Selected/A.png', 'Runtime/Other/B.png')
        $companions = @('Runtime/Selected/A.png.meta', 'Runtime/Other/B.png.meta', 'Runtime/Selected.meta', 'Runtime/Other.meta')
        foreach ($path in $sources) {
            [void][IO.Directory]::CreateDirectory((Split-Path (Join-Path $repo $path) -Parent))
            [IO.File]::WriteAllBytes((Join-Path $repo $path), [byte[]]@(1, 2, 3))
        }
        foreach ($path in $companions) { [IO.File]::WriteAllText((Join-Path $repo $path), 'existing companion bytes') }
        Push-Location $repo
        try { if ((Invoke-GitAddWithRetry -Items $sources -IndexLockPath (Join-Path $repo '.git/index.lock')) -ne 0) { throw 'Fixture staging failed' } }
        finally { Pop-Location }
        $before = @($companions | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $repo $_)).Hash }) -join '|'
        $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', $sources[0]) -UseCli
        $staged = @(Get-StagedPaths -RepoPath $repo)
        Write-TestResult 'DiscoveryScope_AllStagedSourceMetadataRecovered' ($result.ExitCode -eq 0 -and @($companions | Where-Object { $staged -notcontains $_ }).Count -eq 0) $result.Output
        $after = @($companions | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $repo $_)).Hash }) -join '|'
        Write-TestResult 'DiscoveryScope_RecoveredMetadataBytesPreserved' ($before -ceq $after) $result.Output
    } finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    foreach ($phase in @('--version', '--write')) {
        $repo = New-TestRepo -ConfigurePushDefaults
        try {
            Add-FakeOxfmtPackage -RepoPath $repo
            $selected = Join-Path $repo 'selected.json'
            [IO.File]::WriteAllText($selected, '{"selected":true}')
            Push-Location $repo
            try { if ((Invoke-GitAddWithRetry -Items @('selected.json') -IndexLockPath (Join-Path $repo '.git/index.lock')) -ne 0) { throw 'Fixture staging failed' } }
            finally { Pop-Location }
            $body = @'
const fs = require('fs');
const path = require('path');
if (process.argv.includes('REPLACE_PHASE')) {
  fs.writeFileSync(path.join(process.cwd(), '.git/index'), 'controlled late index failure');
}
if (process.argv.includes('--version')) console.log('3.8.3');
'@
            [IO.File]::WriteAllText((Join-Path $repo 'node_modules/oxfmt/bin/oxfmt.cjs'), $body.Replace('REPLACE_PHASE', $phase))
            $before = (Get-FileHash -LiteralPath $selected).Hash
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-Paths', 'selected.json') -UseCli
            Write-TestResult "DiscoveryScope_LateFailure_${phase}_StatusAndDiagnostic" ($result.ExitCode -eq 128 -and $result.Output.Contains('index file smaller than expected') -and -not $result.Output.Contains('All relevant changed-file checks passed')) $result.Output
            Write-TestResult "DiscoveryScope_LateFailure_${phase}_NoStageOrTargetWrite" ((Get-FileHash -LiteralPath $selected).Hash -ceq $before -and [IO.File]::ReadAllText((Join-Path $repo '.git/index')) -ceq 'controlled late index failure') $result.Output
        } finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }
    Test-GeneratedPreflightSafety
    $repo = New-TestRepo -ConfigurePushDefaults
    $savedTrace = $env:GIT_TRACE2_EVENT
    $trace = $repo + '.batch-trace.json'
    try {
        [IO.File]::WriteAllText((Join-Path $repo 'wanted.png'), 'wanted dirty input')
        [IO.File]::WriteAllText((Join-Path $repo 'unrelated.png'), 'unrelated dirty input')
        $sourceRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
        $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $sourceRoot 'scripts/agent-preflight.ps1'), [ref]$null, [ref]$errors)
        if ($errors.Count -gt 0) { throw 'Actual preflight source did not parse.' }
        $runner = [Collections.Generic.List[string]]::new()
        $runner.Add('param([string]$RepoRoot,[string]$Mode)')
        $runner.Add("Set-StrictMode -Version Latest`n`$ErrorActionPreference = 'Stop'")
        foreach ($name in @('Split-NulPathText', 'Invoke-GitPathList', 'Get-GitUnstagedOrUntrackedPaths')) {
            $functions = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name }, $false))
            if ($functions.Count -ne 1) { throw 'Actual helper ownership missing or duplicated.' }
            $runner.Add($functions[0].Extent.Text)
        }
        $runner.Add(@'
$scope = @('wanted.png') + @(1..1200 | ForEach-Object { "missing file $_ with a sufficiently long literal name.png" })
if ($Mode -ceq 'LateFailure') { $scope += '../outside' }
$result = if ($Mode -ceq 'Default') { Get-GitUnstagedOrUntrackedPaths -RepoRoot $RepoRoot } else { Get-GitUnstagedOrUntrackedPaths -RepoRoot $RepoRoot -PathScope $scope }
@{ Paths = @($result); Continued = $true } | ConvertTo-Json -Compress
'@)
        $runnerPath = Join-Path $repo 'scripts/actual-discovery-helper.ps1'
        [IO.File]::WriteAllText($runnerPath, ($runner -join "`n"))
        foreach ($mode in @('Default', 'Bounded', 'LateFailure')) {
            if (Test-Path -LiteralPath $trace) { Remove-Item -LiteralPath $trace -Force }
            $env:GIT_TRACE2_EVENT = $trace
            $result = Invoke-BoundedPipeProcess -FileName (Get-Command pwsh).Source -Arguments @('-NoProfile', '-File', $runnerPath, '-RepoRoot', $repo, '-Mode', $mode) -WorkingDirectory $repo
            $queries = @(Get-Content -LiteralPath $trace | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable } | Where-Object { $_.event -ceq 'start' })
            if ($mode -ceq 'LateFailure') {
                Write-TestResult 'DiscoveryScope_LaterBatchFailure_StopsWithGitDiagnostic' ($result.Completed -and $result.ExitCode -ne 0 -and $result.Stderr.Contains('outside repository') -and -not $result.Stdout.Contains('Continued')) ($result.Stdout + $result.Stderr)
                Write-TestResult 'DiscoveryScope_LaterBatchFailure_EarlierQueriesReallyRan' ($queries.Count -gt 2) ($queries | ConvertTo-Json -Depth 6)
            } else {
                Write-TestResult "DiscoveryScope_${mode}_HelperCompletes" ($result.Completed -and $result.ExitCode -eq 0) ($result.Stdout + $result.Stderr)
                $observed = $result.Stdout | ConvertFrom-Json -AsHashtable
                if ($mode -ceq 'Default') {
                    Write-TestResult 'DiscoveryScope_DefaultQueriesStayGlobal' ($queries.Count -eq 2 -and @($queries | Where-Object { $_.argv -contains '--' }).Count -eq 0 -and $observed.Paths -contains 'unrelated.png') $result.Stdout
                } else {
                    Write-TestResult 'DiscoveryScope_BoundedQueriesReturnOnlyScopedInputs' (@($observed.Paths).Count -eq 1 -and $observed.Paths[0] -ceq 'wanted.png') $result.Stdout
                    Write-TestResult 'DiscoveryScope_BoundedQueriesReallyBatch' ($queries.Count -gt 2 -and @($queries | Where-Object { (($_.argv -join ' ').Length) -gt 16500 -or $_.argv -notcontains '--' }).Count -eq 0) 'Scoped Git query arguments must remain bounded and literal.'
                }
            }
        }
    } finally {
        $env:GIT_TRACE2_EVENT = $savedTrace
        Remove-Item -LiteralPath $repo -Recurse -Force
        if (Test-Path -LiteralPath $trace) { Remove-Item -LiteralPath $trace -Force }
    }
    $repo = New-TestRepo -ConfigurePushDefaults
    $link = Join-Path $repo '.agents/skills/linked-root'
    try {
        [void][IO.Directory]::CreateDirectory((Join-Path $repo '.agents/skills'))
        [IO.File]::WriteAllText((Join-Path $repo 'SKILL.md'), 'user root skill')
        $linkKind = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
        [void](New-Item -ItemType $linkKind -Path $link -Target $repo)
        foreach ($name in @('Resolve-PreflightPhysicalPath', 'Get-PreflightPhysicalRelativePath', 'Add-PreflightPhysicalAliases')) {
            $functions = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name }, $false))
            if ($functions.Count -ne 1) { throw 'Actual destination helper missing or duplicated.' }
            . ([ScriptBlock]::Create($functions[0].Extent.Text))
        }
        $scope = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        [void]$scope.Add('.agents/skills/linked-root')
        $dirty = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        [void]$dirty.Add('SKILL.md')
        Add-PreflightPhysicalAliases -RepoRoot $repo -Scope $scope -DirtyPaths $dirty
        Write-TestResult 'DiscoveryScope_GeneratedAliasToRepositoryRoot_MapsActualDirtyInput' ($dirty.Contains('.agents/skills/linked-root/SKILL.md')) 'A directory alias to the repository root must retain the root file partial-staging identity.'
    } finally {
        if ([IO.Directory]::Exists($link)) { [IO.Directory]::Delete($link) }
        Remove-Item -LiteralPath $repo -Recurse -Force
    }

}

function Test-PathListAdmissionPreflight {
    foreach ($fixMode in @($false, $true)) {
        foreach ($selection in @('MissingRelative', 'MissingAbsolute', 'Directory', 'Unreadable')) {
            $repo = New-AdmissionRepo -UnsafeConfig:$fixMode
            if (-not $fixMode) { Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force }
            $lease = $null
            try {
                $list = switch ($selection) {
                    'MissingRelative' { 'missing list Ω.txt' }
                    'MissingAbsolute' { Join-Path $repo 'missing list Ω.txt' }
                    'Directory' { 'Runtime' }
                    'Unreadable' {
                        $path = Join-Path $repo 'locked list Ω.txt'
                        [IO.File]::WriteAllText($path, "Runtime/Selected.png.meta`n")
                        $path
                    }
                }
                $before = Get-AdmissionSnapshot $repo
                if ($selection -eq 'Unreadable') {
                    $lease = [IO.File]::Open($list, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
                }
                $arguments = @('-PathList', $list)
                if ($fixMode) { $arguments = @('-Fix') + $arguments }
                $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
                if ($null -ne $lease) { $lease.Dispose(); $lease = $null }
                $label = "PathListAdmission_${selection}_Fix${fixMode}"
                Write-TestResult "${label}_Nonzero" ($result.ExitCode -ne 0) $result.Output
                Write-TestResult "${label}_Diagnostic" ($result.Output -match '(?i)path list' -and $result.Output -notmatch 'Nothing to validate|All relevant changed-file checks passed') $result.Output
                Write-TestResult "${label}_NoMutation" ((Get-AdmissionSnapshot $repo) -ceq $before) 'Rejected input changed files, metadata, config or the index.'
            }
            finally {
                if ($null -ne $lease) { $lease.Dispose() }
                Remove-Item -LiteralPath $repo -Recurse -Force
            }
        }
    }
    foreach ($delimiter in @("`n", [string][char]0)) {
        $repo = New-AdmissionRepo
        try {
            Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force
            $selected = 'Runtime/With space Ω.png.meta'
            [IO.File]::WriteAllText((Join-Path $repo $selected), "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`n")
            $list = 'selected list Ω.txt'
            [IO.File]::WriteAllText((Join-Path $repo $list), $selected + $delimiter + 'Runtime/Additional.png.meta' + $delimiter)
            $userBefore = [IO.File]::ReadAllBytes((Join-Path $repo 'Runtime/User.png.meta'))
            $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-PathList', $list) -UseCli
            Write-TestResult 'PathListAdmission_DelimitedExitZero' ($result.ExitCode -eq 0) $result.Output
            foreach ($path in @($selected, 'Runtime/Additional.png.meta')) {
                Write-TestResult 'PathListAdmission_DelimitedSelectedFixed' ([IO.File]::ReadAllText((Join-Path $repo $path)).Contains("`r`n")) $result.Output
            }
            Write-TestResult 'PathListAdmission_DelimitedUnselectedPreserved' (Test-ByteArrayEqual $userBefore ([IO.File]::ReadAllBytes((Join-Path $repo 'Runtime/User.png.meta')))) 'Unselected user input changed.'
        }
        finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }
    foreach ($fixMode in @($false, $true)) {
        $repo = New-AdmissionRepo
        try {
            Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force
            $list = Join-Path $repo 'empty list.txt'
            [IO.File]::WriteAllBytes($list, [byte[]]::new(0))
            $before = Get-AdmissionSnapshot $repo
            $arguments = @('-PathList', $list)
            if ($fixMode) { $arguments = @('-Fix') + $arguments }
            $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
            Write-TestResult 'PathListAdmission_EmptyListAccepted' ($result.ExitCode -eq 0 -and $result.Output.Contains('Nothing to validate')) $result.Output
            Write-TestResult 'PathListAdmission_EmptyListUnchanged' ((Get-AdmissionSnapshot $repo) -ceq $before) 'A valid empty list changed user input.'
        }
        finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }
}

function Test-ArgumentAdmissionPreflight {
    Test-PathListAdmissionPreflight
    Test-GitDiscoveryFailurePreflight
    Test-ScopedSafetyDiscovery
    $repo = New-AdmissionRepo -UnsafeConfig
    try {
        foreach ($arguments in @(
            @('-Fix', '--files', 'Runtime/Selected.png.meta'),
            @('-Fix', '-Paths', 'Runtime/Selected.png.meta', '--unknown'),
            @('-Fix', '-Paths', '-selected.png.meta'),
            @('-Fix', '-PathList', '--unknown'),
            @('-Fix', 'Runtime/Selected.png.meta')
        )) {
            $before = Get-AdmissionSnapshot $repo
            $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
            Write-TestResult 'ArgumentAdmission_UnsupportedNonzero' ($result.ExitCode -ne 0) "Unsupported invocation accepted: $arguments"
            Write-TestResult 'ArgumentAdmission_UsageMessage' ($result.Output -match 'Use -Paths') $result.Output
            Write-TestResult 'ArgumentAdmission_AllBytesMetadataConfigIndexPreserved' ((Get-AdmissionSnapshot $repo) -ceq $before) "Unsupported invocation mutated fixture: $arguments"
        }
        $scriptPath = Join-Path $repo 'scripts/agent-preflight.ps1'
        $source = [IO.File]::ReadAllText($scriptPath)
        $start = $source.IndexOf('foreach ($argument in @($Paths)')
        $end = $source.IndexOf('# cspell:ignore aniso', $start)
        if ($start -lt 0 -or $end -le $start) { throw 'Admission counterfactual extraction failed' }
        [IO.File]::WriteAllText($scriptPath, $source.Remove($start, $end - $start))
        $before = Get-AdmissionSnapshot $repo
        $red = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '--files', 'Runtime/Selected.png.meta') -UseCli
        Write-TestResult 'ArgumentAdmission_LegacyMutationNegativeControl' ((Get-AdmissionSnapshot $repo) -cne $before) 'Removing admission must reproduce broader mutation'
        Write-TestResult 'ArgumentAdmission_LegacyUnselectedMetadataChanged' ([IO.File]::ReadAllText((Join-Path $repo 'Runtime/User.png.meta')).Contains("`r`n")) $red.Output
        Write-TestResult 'ArgumentAdmission_LegacyConfigChanged' ([IO.File]::ReadAllText((Join-Path $repo '.git/config')) -match 'autoSetupRemote') $red.Output
        Write-TestResult 'ArgumentAdmission_LegacyArtifactDeleted' (-not(Test-Path -LiteralPath (Join-Path $repo '.githooks/pre-commit.log'))) $red.Output
        if ($ArgumentAdmissionEvidencePath) {
            $evidence = [ordered]@{ scope = 'Owned fixture source-derived legacy mutation negative control; production source unchanged'; arguments = @('-Fix', '--files', 'Runtime/Selected.png.meta'); sourceSha256 = (Get-FileHash -LiteralPath $scriptPath -Algorithm SHA256).Hash; result = $red; before = ($before | ConvertFrom-Json); after = (Get-AdmissionSnapshot $repo | ConvertFrom-Json); mutatedConfig = [IO.File]::ReadAllText((Join-Path $repo '.git/config')); mutatedUnselectedMetadata = [IO.File]::ReadAllText((Join-Path $repo 'Runtime/User.png.meta')) }
            $bytes = [Text.UTF8Encoding]::new($false).GetBytes(($evidence | ConvertTo-Json -Depth 8))
            $stream = [IO.File]::Open($ArgumentAdmissionEvidencePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
            try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
        }
    }
    finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    foreach ($mode in @('Paths', 'PathList', 'Array', 'Hyphen', 'AbsoluteHyphen')) {
        $repo = New-AdmissionRepo
        try {
            Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force
            $hyphenMode = $mode -in @('Hyphen', 'AbsoluteHyphen')
            $allBefore = @(Get-AdmissionSnapshot $repo | ConvertFrom-Json)
            $stagedBefore = @(Get-StagedPaths -RepoPath $repo)
            $userPath = Join-Path $repo 'Runtime/User.png.meta'
            $userBefore = [IO.File]::ReadAllBytes($userPath)
            $userTime = (Get-Item -LiteralPath $userPath).LastWriteTimeUtc
            $untrackedBefore = [IO.File]::ReadAllBytes((Join-Path $repo 'user-untracked.txt'))
            if ($mode -eq 'PathList') {
                $list = [IO.Path]::GetTempFileName()
                try {
                    [IO.File]::WriteAllText($list, "Runtime/Selected.png.meta`nRuntime/Additional.png.meta`n")
                    $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix', '-PathList', $list) -UseCli
                } finally { Remove-Item -LiteralPath $list -Force }
            }
            elseif ($mode -eq 'Array') {
                $runner = [Management.Automation.PowerShell]::Create()
                try {
                    [void]$runner.AddCommand((Join-Path $repo 'scripts/agent-preflight.ps1')).AddParameter('Fix').AddParameter('Paths', @('Runtime/Selected.png.meta')).AddParameter('AdditionalPaths', @('Runtime/Additional.png.meta'))
                    $null = $runner.Invoke()
                    $result = @{ ExitCode = [int]$runner.Runspace.SessionStateProxy.GetVariable('LASTEXITCODE'); Output = ($runner.Streams.Error -join "`n") }
                } finally { $runner.Dispose() }
            }
            else {
                $arguments = if ($mode -eq 'AbsoluteHyphen') { @('-Fix', '-Paths', (Join-Path $repo '-selected.png.meta')) } elseif ($mode -eq 'Hyphen') { @('-Fix', '-Paths', './-selected.png.meta') } else { @('-Fix', '-Paths', 'Runtime/Selected.png.meta', 'Runtime/Additional.png.meta') }
                $result = Invoke-Preflight -RepoPath $repo -Arguments $arguments -UseCli
            }
            Write-TestResult "ArgumentAdmission_${mode}ExitZero" ($result.ExitCode -eq 0) $result.Output
            $selected = if ($hyphenMode) { '-selected.png.meta' } else { 'Runtime/Selected.png.meta' }
            Write-TestResult "ArgumentAdmission_${mode}SelectedFixed" ([IO.File]::ReadAllText((Join-Path $repo $selected)).Contains("`r`n")) 'Selected metadata was not fixed'
            if (-not $hyphenMode) { Write-TestResult "ArgumentAdmission_${mode}AdditionalFixed" ([IO.File]::ReadAllText((Join-Path $repo 'Runtime/Additional.png.meta')).Contains("`r`n")) 'Additional selected metadata was not fixed' }
            Write-TestResult "ArgumentAdmission_${mode}UnselectedPreserved" ((Test-ByteArrayEqual $userBefore ([IO.File]::ReadAllBytes($userPath))) -and (Get-Item -LiteralPath $userPath).LastWriteTimeUtc -eq $userTime -and (Test-ByteArrayEqual $untrackedBefore ([IO.File]::ReadAllBytes((Join-Path $repo 'user-untracked.txt'))))) 'Unselected user bytes or metadata changed'
            $closure = if ($hyphenMode) { @('-selected.png.meta', '.git/index') } else { @('Runtime/Selected.png.meta', 'Runtime/Additional.png.meta', '.git/index') }
            $protectedBefore = @($allBefore | Where-Object { $_.path -notin $closure }) | ConvertTo-Json -Depth 5 -Compress
            $protectedAfter = @(Get-AdmissionSnapshot $repo | ConvertFrom-Json | Where-Object { $_.path -notin $closure }) | ConvertTo-Json -Depth 5 -Compress
            Write-TestResult "ArgumentAdmission_${mode}ExactClosure" ($protectedBefore -ceq $protectedAfter) 'Files outside selected closure changed'
            $expectedStaged = @($stagedBefore | Sort-Object -Unique) -join "`n"
            $actualStaged = @(Get-StagedPaths -RepoPath $repo | Sort-Object -Unique) -join "`n"
            Write-TestResult "ArgumentAdmission_${mode}IndexClosure" ($actualStaged -ceq $expectedStaged) 'Fix must preserve the prior staged path set and keep unstaged inputs unstaged'
        }
        finally { Remove-Item -LiteralPath $repo -Recurse -Force }
    }
    $repo = New-AdmissionRepo
    try {
        Remove-Item -LiteralPath (Join-Path $repo '.githooks/pre-commit.log') -Force
        $result = Invoke-Preflight -RepoPath $repo -Arguments @('-Fix') -UseCli
        Write-TestResult 'ArgumentAdmission_DefaultChangedDiscovery' ($result.ExitCode -eq 0 -and [IO.File]::ReadAllText((Join-Path $repo 'Runtime/User.png.meta')).Contains("`r`n")) $result.Output
    } finally { Remove-Item -LiteralPath $repo -Recurse -Force }
}

function Test-LicensePipeDrain {
    $repoPath = New-TestRepo -ConfigurePushDefaults
    $process = $null
    try {
        $fileCount = 512
        $directoryName = 'PipeDrain-' + ('p' * 90)
        $directory = Join-Path $repoPath $directoryName
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        $paths = [System.Collections.Generic.List[string]]::new()
        $currentYear = [DateTime]::UtcNow.Year
        for ($index = 0; $index -lt $fileCount; ++$index) {
            $className = 'PipeDrain' + $index
            $fileName = ('x' * 60) + $index.ToString('D4') + '.cs'
            $relativePath = $directoryName + '/' + $fileName
            $paths.Add($relativePath)
            $year = if ($index -eq $fileCount - 1) { $currentYear - 1 } else { $currentYear }
            [System.IO.File]::WriteAllText(
                (Join-Path $repoPath $relativePath),
                "// MIT License - Copyright (c) $year wallstop`n// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE`n`npublic sealed class $className {}`n"
            )
            [System.IO.File]::WriteAllText(
                (Join-Path $repoPath ($relativePath + '.meta')),
                "fileFormatVersion: 2`nguid: $([Guid]::NewGuid().ToString('N'))`n"
            )
        }
        $pathList = Join-Path $repoPath 'license-pipe-paths.txt'
        [System.IO.File]::WriteAllLines($pathList, $paths)
        $inputBytes = [System.Text.Encoding]::UTF8.GetByteCount(($paths -join "`0") + "`0")
        Write-TestResult 'LicensePipeDrain_ExceedsPipeCapacity' ($inputBytes -gt 65536) "Expected more than 64 KiB of real path input; got $inputBytes bytes."

        $info = [System.Diagnostics.ProcessStartInfo]::new()
        $info.FileName = (Get-Command pwsh -ErrorAction Stop).Source
        foreach ($argument in @('-NoProfile', '-File', (Join-Path $repoPath 'scripts/agent-preflight.ps1'), '-PathList', $pathList)) {
            [void]$info.ArgumentList.Add($argument)
        }
        $info.WorkingDirectory = $repoPath
        $info.UseShellExecute = $false
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $process = [System.Diagnostics.Process]::Start($info)
        $outputTask = $process.StandardOutput.ReadToEndAsync()
        $errorTask = $process.StandardError.ReadToEndAsync()
        $completed = $process.WaitForExit(30000)
        if (-not $completed) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $output = $outputTask.GetAwaiter().GetResult() + $errorTask.GetAwaiter().GetResult()
        Write-TestResult 'LicensePipeDrain_CompletesWithinTimeout' $completed "Actual preflight did not complete within 30 seconds. Output: $output"
        if ($completed) {
            Write-TestResult 'LicensePipeDrain_LastFileChecked' ($process.ExitCode -eq 1 -and $output.Contains($paths[$fileCount - 1]) -and $output.Contains('License year header issues detected')) "Expected the last file's license mismatch, got exit $($process.ExitCode). Output: $output"
            Write-TestResult 'LicensePipeDrain_LibraryNotSkipped' (-not $output.Contains('Skipped the license year check')) "The actual license library must execute. Output: $output"
        }
    }
    finally {
        if ($null -ne $process) {
            if (-not $process.HasExited) {
                $process.Kill($true)
                $process.WaitForExit()
            }
            $process.Dispose()
        }
        Remove-Item -LiteralPath $repoPath -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Test-JavaScriptLibraryPreflight {
    # Use the actual installed formatter and repository configuration: a dummy binary
    # cannot prove that .jslib selection reaches the JavaScript parser or that syntax errors fail closed.
    $repoRoot = Split-Path -Parent $PSScriptRoot | Split-Path -Parent
    $oxfmtPackage = Join-Path $repoRoot 'node_modules/oxfmt'
    $repoPath = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('node_modules/')
    try {
        if (-not (Test-Path -LiteralPath (Join-Path $oxfmtPackage 'bin/oxfmt'))) {
            Write-TestResult 'Jslib_RealOxfmtAvailable' $false 'Run npm ci before the hook regression suite; real oxfmt is required.'
            return
        }
        # oxfmt loads its native binding (@oxfmt/*) and worker pool (tinypool) from sibling packages.
        foreach ($package in @('oxfmt', '@oxfmt', 'tinypool')) {
            $destination = Join-Path $repoPath "node_modules/$package"
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $repoRoot "node_modules/$package") -Destination $destination -Recurse -Force
        }
        Copy-Item -LiteralPath (Join-Path $repoRoot '.oxfmtrc.json') -Destination $repoPath
        New-Item -ItemType Directory -Path (Join-Path $repoPath 'Runtime') -Force | Out-Null
        $bridgePath = Join-Path $repoPath 'Runtime/Bridge.jslib'
        $original = "mergeInto(LibraryManager.library,{Bridge:function(){return 1;}});`r`n"
        [System.IO.File]::WriteAllText($bridgePath, $original)
        $unrelatedPath = Join-Path $repoPath 'unrelated.txt'
        [System.IO.File]::WriteAllText($unrelatedPath, 'preserve this unstaged file')
        Push-Location $repoPath
        try { git add -- Runtime/Bridge.jslib }
        finally { Pop-Location }

        $check = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Paths', 'Runtime/Bridge.jslib')
        Write-TestResult 'Jslib_CheckRejectsRealFormattingDrift' ($check.ExitCode -eq 1 -and $check.Output -match 'oxfmt found formatting issues') "Expected actual formatting failure. Output: $($check.Output)"
        Write-TestResult 'Jslib_CheckDoesNotRewrite' ([System.IO.File]::ReadAllText($bridgePath) -ceq $original) 'Check mode rewrote the input.'

        $fix = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Fix', '-Paths', 'Runtime/Bridge.jslib')
        Write-TestResult 'Jslib_FixSucceeds' ($fix.ExitCode -eq 0) "Expected formatter and meta repair success. Output: $($fix.Output)"
        $formatted = [System.IO.File]::ReadAllText($bridgePath)
        Write-TestResult 'Jslib_FixActuallyFormats' ($formatted -cne $original -and $formatted.Contains('Bridge: function ()')) 'The actual oxfmt JavaScript formatter did not rewrite the bridge.'
        $metaPath = "$bridgePath.meta"
        $meta = if (Test-Path -LiteralPath $metaPath) { [System.IO.File]::ReadAllText($metaPath) } else { '' }
        Write-TestResult 'Jslib_RepairUsesWebGLOnlyPluginImporter' ($meta -match '(?m)^PluginImporter:' -and $meta -match 'Any:\r?\n    second:\r?\n      enabled: 0' -and $meta -match 'WebGL: WebGL\r?\n    second:\r?\n      enabled: 1' -and $meta -notmatch 'DefaultImporter:') 'Repair must disable Any and enable only WebGL.'
        Write-TestResult 'Jslib_RepairProducesGuidAndCRLF' ($meta -match '(?m)^guid: [a-f0-9]{32}\r?$' -and $meta.Contains("`r`n") -and $meta -notmatch '(?<!\r)\n') 'Expected a Unity GUID and CRLF meta bytes.'
        $controlPath = Join-Path $repoPath 'Runtime/GeneratorControl.jslib'
        [System.IO.File]::WriteAllText($controlPath, $formatted)
        $generatorOutput = & bash (Join-Path $PSScriptRoot '../generate-meta.sh') $controlPath 2>&1
        $generatorExit = $LASTEXITCODE
        $controlMetaPath = "$controlPath.meta"
        $controlMeta = if (Test-Path -LiteralPath $controlMetaPath) { [System.IO.File]::ReadAllText($controlMetaPath) } else { '' }
        $normalizedRepair = (($meta -replace "`r`n", "`n") -replace '(?m)^guid: [a-f0-9]{32}$', 'guid: CONTROL').TrimEnd()
        $normalizedGenerator = (($controlMeta -replace "`r`n", "`n") -replace '(?m)^guid: [a-f0-9]{32}$', 'guid: CONTROL').TrimEnd()
        Write-TestResult 'Jslib_RepairMatchesActualShellGenerator' ($generatorExit -eq 0 -and $normalizedRepair -ceq $normalizedGenerator) "Preflight and shell generator differ. Output: $($generatorOutput -join ' ')"
        Remove-Item -LiteralPath $controlPath, $controlMetaPath -Force -ErrorAction SilentlyContinue
        $staged = @(Get-StagedPaths -RepoPath $repoPath)
        Write-TestResult 'Jslib_RepairStagesMeta' ($staged -contains 'Runtime/Bridge.jslib.meta') 'Generated plugin meta was not staged.'
        Write-TestResult 'Jslib_UnrelatedInputPreserved' ([System.IO.File]::ReadAllText($unrelatedPath) -ceq 'preserve this unstaged file' -and $staged -notcontains 'unrelated.txt') 'Unrelated unstaged input changed or entered the index.'
        Push-Location $repoPath
        try { $stagedBridge = git show ':Runtime/Bridge.jslib' }
        finally { Pop-Location }
        Write-TestResult 'Jslib_FormattedStagedBytesMatch' (($stagedBridge -join "`n") -ceq (($formatted -replace "`r`n", "`n").TrimEnd("`n"))) 'Formatted worktree and staged content differ.'
        $recheck = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Paths', 'Runtime/Bridge.jslib')
        Write-TestResult 'Jslib_RecheckPasses' ($recheck.ExitCode -eq 0) "Formatted bridge did not pass. Output: $($recheck.Output)"
        # A changed path that matches ignorePatterns is skipped, not an error: Prettier exited 0 here,
        # and oxfmt exits 2 ('Expected at least one target file') unless told to tolerate the miss.
        $ignoredPath = Join-Path $repoPath 'Samples~/Ignored.jslib'
        New-Item -ItemType Directory -Path (Split-Path -Parent $ignoredPath) -Force | Out-Null
        $ignoredContent = "mergeInto(LibraryManager.library,{Ignored:function(){return 1;}});`r`n"
        [System.IO.File]::WriteAllText($ignoredPath, $ignoredContent)
        Push-Location $repoPath
        try { git add -- 'Samples~/Ignored.jslib' }
        finally { Pop-Location }
        # Fix mode first: it also stages the plugin meta, so the check run isolates the formatter.
        $ignoredFix = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Fix', '-Paths', 'Samples~/Ignored.jslib')
        Write-TestResult 'Jslib_IgnoredOnlyPathFixPasses' ($ignoredFix.ExitCode -eq 0 -and [System.IO.File]::ReadAllText($ignoredPath) -ceq $ignoredContent) "Formatter-ignored path failed or was rewritten in fix mode. Output: $($ignoredFix.Output)"
        $ignoredCheck = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Paths', 'Samples~/Ignored.jslib')
        Write-TestResult 'Jslib_IgnoredOnlyPathPasses' ($ignoredCheck.ExitCode -eq 0 -and $ignoredCheck.Output -notmatch 'oxfmt found formatting issues') "Formatter-ignored path failed preflight. Output: $($ignoredCheck.Output)"
        Push-Location $repoPath
        try { git rm -q --cached -- 'Samples~/Ignored.jslib' 'Samples~/Ignored.jslib.meta' 2>$null | Out-Null }
        finally { Pop-Location }
        Remove-Item -LiteralPath (Split-Path -Parent $ignoredPath) -Recurse -Force

        $invalid = "mergeInto(LibraryManager.library, { Bridge: function( });`r`n"
        [System.IO.File]::WriteAllText($bridgePath, $invalid)
        $invalidCheck = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Paths', 'Runtime/Bridge.jslib')
        Write-TestResult 'Jslib_InvalidSyntaxFailsClosed' ($invalidCheck.ExitCode -eq 1 -and $invalidCheck.Output -match 'Unexpected token' -and $invalidCheck.Output -match 'oxfmt found formatting issues') "Malformed JavaScript was not rejected by the oxfmt parser. Output: $($invalidCheck.Output)"
        Write-TestResult 'Jslib_InvalidSyntaxBytesPreserved' ([System.IO.File]::ReadAllText($bridgePath) -ceq $invalid) 'Syntax-error check rewrote the invalid input.'
        Push-Location $repoPath
        try { git add -- Runtime/Bridge.jslib }
        finally { Pop-Location }
        $invalidFix = Invoke-Preflight -RepoPath $repoPath -Arguments @('-Fix', '-Paths', 'Runtime/Bridge.jslib')
        Write-TestResult 'Jslib_InvalidSyntaxFixFailsClosed' ($invalidFix.ExitCode -eq 1 -and $invalidFix.Output -match 'Unexpected token' -and $invalidFix.Output -match 'oxfmt formatting failed') "Malformed staged JavaScript was not rejected in fix mode. Output: $($invalidFix.Output)"
        Push-Location $repoPath
        try { $stagedInvalid = git show ':Runtime/Bridge.jslib' }
        finally { Pop-Location }
        Write-TestResult 'Jslib_InvalidSyntaxFixPreservesIndexAndWorktree' ([System.IO.File]::ReadAllText($bridgePath) -ceq $invalid -and ($stagedInvalid -join "`n") -ceq (($invalid -replace "`r`n", "`n").TrimEnd("`n")) -and [System.IO.File]::ReadAllText($metaPath) -ceq $meta) 'Failed formatter changed the invalid input, index, or existing plugin meta.'
    }
    finally {
        Remove-Item -LiteralPath $repoPath -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($GeneratedSafetyOnly) {
    Test-GeneratedPreflightSafety
    if ($script:TestsFailed -gt 0) { exit 1 }
    exit 0
}

if ($DestinationTransitionOnly) {
    Test-ScopedDestinationTransition
    if ($script:TestsFailed -gt 0) { exit 1 }
    exit 0
}

if ($DiscoveryScopeOnly) {
    Test-ScopedSafetyDiscovery
    if ($script:TestsFailed -gt 0) { exit 1 }
    exit 0
}

if ($GitDiscoveryOnly) {
    Test-GitDiscoveryFailurePreflight
    if ($script:TestsFailed -gt 0) { exit 1 }
    exit 0
}

if ($JavaScriptLibraryOnly) {
    Test-JavaScriptLibraryPreflight
    exit $script:TestsFailed
}

if ($PipePressureOnly) {
    Test-GitStderrPipeDrain
    if ($script:TestsFailed -gt 0) {
        exit 1
    }
    exit 0
}

if ($ArgumentAdmissionOnly -or -not ($LicensePipeOnly -or $PipePressureOnly -or $JavaScriptLibraryOnly)) {
    Test-ArgumentAdmissionPreflight
}
if ($ArgumentAdmissionOnly) {
    if ($script:TestsFailed -gt 0) { exit 1 }
    exit 0
}

Test-LicensePipeDrain
if ($LicensePipeOnly) {
    if ($script:TestsFailed -gt 0) {
        exit 1
    }
    exit 0
}

Test-GitStderrPipeDrain

Write-Host 'Testing agent-preflight.ps1...' -ForegroundColor White

Test-JavaScriptLibraryPreflight

Write-Host "`nTest group: isolated runspace harness" -ForegroundColor Magenta
$harnessRepo = New-TestRepo -ConfigurePushDefaults
$harnessPath = Join-Path $harnessRepo 'scripts/runspace-harness.ps1'
try {
    foreach ($expectedExit in @(0, 1)) {
        Set-Content -LiteralPath $harnessPath -Value "Write-Host 'harness-output'; exit $expectedExit"
        $harnessResult = Invoke-IsolatedPreflight -ScriptPath $harnessPath
        Write-TestResult "RunspaceExit$expectedExit" ($harnessResult.ExitCode -eq $expectedExit -and $harnessResult.Output.Contains('harness-output')) 'Expected exact exit code and host output'
    }

    foreach ($control in @(
        @{ Name = 'TerminatingError'; Content = "throw 'harness-terminating-error'"; ExpectedError = 'harness-terminating-error' },
        @{ Name = 'NonterminatingError'; Content = "Write-Error 'harness-stream-error' -ErrorAction Continue; exit 0"; ExpectedError = 'harness-stream-error' }
    )) {
        Set-Content -LiteralPath $harnessPath -Value $control.Content
        $rejected = $false
        try {
            $null = Invoke-IsolatedPreflight -ScriptPath $harnessPath
        }
        catch {
            $rejected = $_.Exception.Message.Contains($control.ExpectedError)
        }
        Write-TestResult "Runspace$($control.Name)" $rejected 'Expected PowerShell error to fail the harness'
    }

    Set-Content -LiteralPath $harnessPath -Value "Write-Host 'harness-missing-exit'"
    $missingExitRejected = $false
    try {
        $null = Invoke-IsolatedPreflight -ScriptPath $harnessPath
    }
    catch {
        $missingExitRejected = $_.Exception.Message.Contains('did not set an exit code')
    }
    Write-TestResult 'RunspaceMissingExitFails' $missingExitRejected 'Expected a script without an explicit exit to fail the harness'

    Set-Content -LiteralPath $harnessPath -Value '$global:preflightHarnessState = 1; exit 1'
    $null = Invoke-IsolatedPreflight -ScriptPath $harnessPath
    Set-Content -LiteralPath $harnessPath -Value 'if (Get-Variable preflightHarnessState -Scope Global -ErrorAction SilentlyContinue) { exit 1 }; exit 0'
    $harnessResult = Invoke-IsolatedPreflight -ScriptPath $harnessPath
    Write-TestResult 'RunspacesAreIsolated' ($harnessResult.ExitCode -eq 0) 'Expected a fresh global session for each invocation'
}
finally {
    Remove-Item -LiteralPath $harnessRepo -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 1: No changed files should exit successfully
Write-Host "`nTest group: baseline behavior" -ForegroundColor Magenta
$repo1 = New-TestRepo -ConfigurePushDefaults
try {
    $result1 = Invoke-Preflight -RepoPath $repo1 -Arguments @() -UseCli
    Write-TestResult 'NoChanges_ExitCode0' ($result1.ExitCode -eq 0) "Expected exit code 0, got $($result1.ExitCode)"
    Write-TestResult 'NoChanges_Message' ($result1.Output -match 'No changed files detected') 'Expected no-changes message'
}
finally {
    Remove-Item -Path $repo1 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 2: Missing meta file should fail
Write-Host "`nTest group: missing meta detection" -ForegroundColor Magenta
foreach ($metaSubject in @('Runtime/MyFeature.cs', 'Samples~/Example/MyFeature.cs')) {
    $repo2 = New-TestRepo -ConfigurePushDefaults
    try {
        $runtimeDir = Join-Path $repo2 (Split-Path -Parent $metaSubject)
        New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null
        $filePath = Join-Path $runtimeDir 'MyFeature.cs'
        Set-Content -Path $filePath -Value 'public sealed class MyFeature {}' -Encoding UTF8

        $result2 = Invoke-Preflight -RepoPath $repo2 -Arguments @('-Paths', $metaSubject) -UseCli:($metaSubject -eq 'Runtime/MyFeature.cs')
        Write-TestResult "MissingMeta_ExitCode1_$metaSubject" ($result2.ExitCode -eq 1) "Expected exit code 1, got $($result2.ExitCode)"
        Write-TestResult "MissingMeta_ErrorMessage_$metaSubject" ($result2.Output -match 'Missing \.meta files detected') 'Expected missing meta error message'
        Write-TestResult "MissingMeta_ListsPath_$metaSubject" ($result2.Output -match [regex]::Escape($metaSubject)) 'Expected missing path to be listed in output'
    }
    finally {
        Remove-Item -Path $repo2 -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Test 3: Fix mode should auto-generate missing meta files
Write-Host "`nTest group: auto-fix mode" -ForegroundColor Magenta
foreach ($sampleDirectory in @('Editor/Nested', 'Samples~/Example')) {
    $repo3 = New-TestRepo -ConfigurePushDefaults
    try {
        $editorNestedDir = Join-Path $repo3 $sampleDirectory
        New-Item -ItemType Directory -Path $editorNestedDir -Force | Out-Null
        $filePath = Join-Path $editorNestedDir 'Tool.cs'
        Set-Content -Path $filePath -Value 'public sealed class Tool {}' -Encoding UTF8

        Push-Location $repo3
        try {
            git add "$sampleDirectory/Tool.cs"
        }
        finally {
            Pop-Location
        }

        $result3 = Invoke-Preflight -RepoPath $repo3 -Arguments @('-Fix', '-Paths', "$sampleDirectory/Tool.cs")
        Write-TestResult 'FixMode_ExitCode0' ($result3.ExitCode -eq 0) "Expected exit code 0, got $($result3.ExitCode). Output: $($result3.Output)"
        Write-TestResult 'FixMode_FileMetaCreated' (Test-Path (Join-Path $repo3 "$sampleDirectory/Tool.cs.meta")) 'Expected file .meta to be created'
        Write-TestResult 'FixMode_DirMetaCreated' (Test-Path (Join-Path $repo3 "$sampleDirectory.meta")) 'Expected directory .meta to be created'
        $fileMetaContent3 = Get-Content -Path (Join-Path $repo3 "$sampleDirectory/Tool.cs.meta") -Raw
        Write-TestResult 'FixMode_FileMetaUsesMonoImporter' ($fileMetaContent3 -match 'MonoImporter:') 'Expected C# .meta to use MonoImporter'
        $agentPreflightContent3 = Get-Content -Path (Join-Path $repo3 'scripts/agent-preflight.ps1') -Raw
        Write-TestResult 'FixMode_MetaRecoveryDoesNotRequireBash' ($agentPreflightContent3 -notmatch 'bash .*generate-meta\.sh') 'Expected native PowerShell .meta generation, not bash generate-meta.sh'

        $staged3 = Get-StagedPaths -RepoPath $repo3
        Write-TestResult 'FixMode_FileMetaStaged' ($staged3 -contains "$sampleDirectory/Tool.cs.meta") 'Expected file .meta to be staged by -Fix mode'
        Write-TestResult 'FixMode_DirMetaStaged' ($staged3 -contains "$sampleDirectory.meta") 'Expected directory .meta to be staged by -Fix mode'
    }
    finally {
        Remove-Item -Path $repo3 -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Test 3.1: Git-discovered paths with embedded newlines must not be split
$repo3Newline = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $runtimeDir = Join-Path $repo3Newline 'Runtime'
    New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null
    $newlineFileName = "New`nLine.cs"
    $newlineRelativePath = "Runtime/New`nLine.cs"
    $newlinePath = Join-Path $runtimeDir $newlineFileName
    Set-Content -Path $newlinePath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class NewLinePath {}
"@ -Encoding UTF8

    Push-Location $repo3Newline
    try {
        git add -- $newlineRelativePath
    }
    finally {
        Pop-Location
    }

    $result3Newline = Invoke-Preflight -RepoPath $repo3Newline -Arguments @('-Fix') -UseCli
    Write-TestResult 'NewlinePathFix_ExitCode0' ($result3Newline.ExitCode -eq 0) "Expected exit code 0 for newline path recovery, got $($result3Newline.ExitCode). Output: $($result3Newline.Output)"
    Write-TestResult 'NewlinePathFix_FileMetaCreated' (Test-Path -LiteralPath "$newlinePath.meta") 'Expected exact newline-path .meta companion to be created'

    Push-Location $repo3Newline
    try {
        git cat-file -e ":$newlineRelativePath.meta" 2>$null
        $newlineMetaStaged = $LASTEXITCODE -eq 0
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'NewlinePathFix_FileMetaStaged' $newlineMetaStaged 'Expected exact newline-path .meta companion to be staged'
}
finally {
    Remove-Item -Path $repo3Newline -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 4: Preflight without -Fix should fail when staged source has unstaged .meta companion
Write-Host "`nTest group: staged companion drift detection" -ForegroundColor Magenta
$repo4 = New-TestRepo -ConfigurePushDefaults
try {
    $runtimeDir = Join-Path $repo4 'Runtime'
    New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null
    Set-Content -Path (Join-Path $runtimeDir 'StagedOnly.cs') -Value 'public sealed class StagedOnly {}' -Encoding UTF8
    Set-Content -Path (Join-Path $runtimeDir 'StagedOnly.cs.meta') -Value @'
fileFormatVersion: 2
guid: 0123456789abcdef0123456789abcdef
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8

    Push-Location $repo4
    try {
        git add Runtime/StagedOnly.cs
    }
    finally {
        Pop-Location
    }

    $result4 = Invoke-Preflight -RepoPath $repo4 -Arguments @('-Paths', 'Runtime/StagedOnly.cs')
    Write-TestResult 'UnstagedCompanion_ExitCode1' ($result4.ExitCode -eq 1) "Expected exit code 1, got $($result4.ExitCode)"
    Write-TestResult 'UnstagedCompanion_ErrorMessage' ($result4.Output -match 'Unstaged \.meta companion files detected') 'Expected unstaged companion error message'

    $staged4 = Get-StagedPaths -RepoPath $repo4
    Write-TestResult 'UnstagedCompanion_NotAutoStagedWithoutFix' (-not ($staged4 -contains 'Runtime/StagedOnly.cs.meta')) 'Did not expect .meta to be staged without -Fix'
}
finally {
    Remove-Item -Path $repo4 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 5: Preflight -Fix should auto-stage unstaged .meta companions
Write-Host "`nTest group: staged companion auto-stage" -ForegroundColor Magenta
$repo5 = New-TestRepo -ConfigurePushDefaults
try {
    $editorDir = Join-Path $repo5 'Editor/Tools'
    New-Item -ItemType Directory -Path $editorDir -Force | Out-Null
    Set-Content -Path (Join-Path $editorDir 'Window.cs') -Value 'public sealed class Window {}' -Encoding UTF8
    Set-Content -Path (Join-Path $editorDir 'Window.cs.meta') -Value @'
fileFormatVersion: 2
guid: fedcba9876543210fedcba9876543210
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $repo5 'Editor.meta') -Value @'
fileFormatVersion: 2
guid: 11111111111111111111111111111111
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $repo5 'Editor/Tools.meta') -Value @'
fileFormatVersion: 2
guid: 22222222222222222222222222222222
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8

    Push-Location $repo5
    try {
        git add Editor/Tools/Window.cs
    }
    finally {
        Pop-Location
    }

    $result5 = Invoke-Preflight -RepoPath $repo5 -Arguments @('-Fix', '-Paths', 'Editor/Tools/Window.cs')
    Write-TestResult 'UnstagedCompanionFix_ExitCode0' ($result5.ExitCode -eq 0) "Expected exit code 0, got $($result5.ExitCode). Output: $($result5.Output)"
    Write-TestResult 'UnstagedCompanionFix_StageMessage' ($result5.Output -match 'Auto-staging unstaged \.meta companions') 'Expected auto-stage message'

    $staged5 = Get-StagedPaths -RepoPath $repo5
    Write-TestResult 'UnstagedCompanionFix_FileMetaStaged' ($staged5 -contains 'Editor/Tools/Window.cs.meta') 'Expected file companion .meta to be staged'
    Write-TestResult 'UnstagedCompanionFix_DirMetaStaged' ($staged5 -contains 'Editor/Tools.meta') 'Expected directory companion .meta to be staged'
}
finally {
    Remove-Item -Path $repo5 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 6: -Paths scoping should only touch staged files in the specified scope
Write-Host "`nTest group: path-scoped staged companion behavior" -ForegroundColor Magenta
$repo6 = New-TestRepo -ConfigurePushDefaults
try {
    $runtimeDir = Join-Path $repo6 'Runtime'
    New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null

    Set-Content -Path (Join-Path $runtimeDir 'ScopedA.cs') -Value 'public sealed class ScopedA {}' -Encoding UTF8
    Set-Content -Path (Join-Path $runtimeDir 'ScopedB.cs') -Value 'public sealed class ScopedB {}' -Encoding UTF8

    Set-Content -Path (Join-Path $runtimeDir 'ScopedA.cs.meta') -Value @'
fileFormatVersion: 2
guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $runtimeDir 'ScopedB.cs.meta') -Value @'
fileFormatVersion: 2
guid: bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8

    Push-Location $repo6
    try {
        git add Runtime/ScopedA.cs Runtime/ScopedB.cs
    }
    finally {
        Pop-Location
    }

    $result6 = Invoke-Preflight -RepoPath $repo6 -Arguments @('-Fix', '-Paths', 'Runtime/ScopedA.cs')
    Write-TestResult 'ScopedPaths_ExitCode0' ($result6.ExitCode -eq 0) "Expected exit code 0, got $($result6.ExitCode). Output: $($result6.Output)"

    $staged6 = Get-StagedPaths -RepoPath $repo6
    Write-TestResult 'ScopedPaths_StagesScopedCompanion' ($staged6 -contains 'Runtime/ScopedA.cs.meta') 'Expected scoped .meta companion to be staged'
    Write-TestResult 'ScopedPaths_StagesAllStagedSourceCompanions' ($staged6 -contains 'Runtime/ScopedB.cs.meta') 'Expected metadata recovery for every staged source'
}
finally {
    Remove-Item -Path $repo6 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 6b: modified tracked sources do not need unchanged .meta companions restaged
Write-Host "`nTest group: unchanged tracked companion behavior" -ForegroundColor Magenta
$repo6b = New-TestRepo -ConfigurePushDefaults
try {
    $editorDir = Join-Path $repo6b 'Editor/Tracked'
    New-Item -ItemType Directory -Path $editorDir -Force | Out-Null
    Set-Content -Path (Join-Path $repo6b 'Editor.meta') -Value @'
fileFormatVersion: 2
guid: 33333333333333333333333333333333
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $repo6b 'Editor/Tracked.meta') -Value @'
fileFormatVersion: 2
guid: 44444444444444444444444444444444
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $editorDir 'Existing.asset') -Value @'
%YAML 1.1
--- !u!114 &11400000
MonoBehaviour:
  m_Name: Existing
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $editorDir 'Existing.asset.meta') -Value @'
fileFormatVersion: 2
guid: 55555555555555555555555555555555
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8

    Push-Location $repo6b
    try {
        git add Editor.meta Editor/Tracked.meta Editor/Tracked/Existing.asset Editor/Tracked/Existing.asset.meta
        git -c user.email=test@example.com -c user.name=test commit -q -m 'add tracked editor asset'
        Set-Content -Path (Join-Path $editorDir 'Existing.asset') -Value @'
%YAML 1.1
--- !u!114 &11400000
MonoBehaviour:
  m_Name: Existing
  m_EditorClassIdentifier: Changed
'@ -Encoding UTF8
        git add Editor/Tracked/Existing.asset
    }
    finally {
        Pop-Location
    }

    $result6b = Invoke-Preflight -RepoPath $repo6b -Arguments @('-Paths', 'Editor/Tracked/Existing.asset')
    Write-TestResult 'TrackedCompanions_ExitCode0' ($result6b.ExitCode -eq 0) "Expected exit code 0, got $($result6b.ExitCode). Output: $($result6b.Output)"
    Write-TestResult 'TrackedCompanions_NoUnstagedMetaError' (-not ($result6b.Output -match 'Unstaged \.meta companion files detected')) 'Did not expect unchanged tracked .meta companions to be reported'

    $staged6b = Get-StagedPaths -RepoPath $repo6b
    Write-TestResult 'TrackedCompanions_DoesNotRestageFileMeta' (-not ($staged6b -contains 'Editor/Tracked/Existing.asset.meta')) 'Did not expect unchanged file .meta companion to be staged'
    Write-TestResult 'TrackedCompanions_DoesNotRestageDirMeta' (-not ($staged6b -contains 'Editor/Tracked.meta')) 'Did not expect unchanged directory .meta companion to be staged'
}
finally {
    Remove-Item -Path $repo6b -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 7: -Fix should fail with clear diagnostics if index.lock contention blocks staging
Write-Host "`nTest group: lock contention diagnostics" -ForegroundColor Magenta
$repo7 = New-TestRepo -ConfigurePushDefaults
try {
    $runtimeDir = Join-Path $repo7 'Runtime'
    New-Item -ItemType Directory -Path $runtimeDir -Force | Out-Null

    Set-Content -Path (Join-Path $runtimeDir 'LockCase.cs') -Value 'public sealed class LockCase {}' -Encoding UTF8
    Set-Content -Path (Join-Path $runtimeDir 'LockCase.cs.meta') -Value @'
fileFormatVersion: 2
guid: cccccccccccccccccccccccccccccccc
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'@ -Encoding UTF8

    Push-Location $repo7
    try {
        git add Runtime/LockCase.cs
        Set-Content -Path (Join-Path $repo7 '.git/index.lock') -Value 'lock' -Encoding UTF8
    }
    finally {
        Pop-Location
    }

    $previousLockAttempts = [Environment]::GetEnvironmentVariable('GIT_LOCK_MAX_ATTEMPTS')
    $result7 = Invoke-Preflight -RepoPath $repo7 -Arguments @('-Fix', '-Paths', 'Runtime/LockCase.cs') -EnvOverrides @{
        GIT_LOCK_MAX_ATTEMPTS = '2'
        GIT_LOCK_INITIAL_DELAY_MS = '1'
        GIT_LOCK_MAX_DELAY_MS = '2'
        GIT_LOCK_WAIT_TIMEOUT_MS = '1'
        GIT_LOCK_POLL_INTERVAL_MS = '1'
        GIT_LOCK_INITIAL_WAIT_MS = '1'
    }

    Write-TestResult 'LockContention_ExitCode1' ($result7.ExitCode -eq 1) "Expected exit code 1, got $($result7.ExitCode)"
    Write-TestResult 'LockContention_ErrorMessage' ($result7.Output -match 'Failed to stage one or more \.meta companion files') 'Expected lock contention staging failure message'
    Write-TestResult 'LockContention_RecoveryHint' ($result7.Output -match 'Close other git operations') 'Expected actionable recovery hint in output'
    Write-TestResult 'LockContention_EnvironmentRestored' ([Environment]::GetEnvironmentVariable('GIT_LOCK_MAX_ATTEMPTS') -eq $previousLockAttempts) 'Expected fixture override to be restored after the runspace'
}
finally {
    Remove-Item -Path $repo7 -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`nTest group: changed changelog semantic validation" -ForegroundColor Magenta
$changelogPrefix = "# Changelog`n`n## [Unreleased]`n`n### Added`n`n"
$validChangelog = $changelogPrefix + "- Add a useful feature.`n- Add another useful feature.`n"
$changelogCases = @(
    @{ Name = 'BlankBetweenEntries'; Body = $changelogPrefix + "- Add a useful feature.`n`n- Add another useful feature.`n"; ExitCode = 1; Diagnostic = 'Blank line between two entries' },
    @{ Name = 'LongEntry'; Body = $changelogPrefix + '- Add ' + ('useful ' * 50) + "features.`n"; ExitCode = 1; Diagnostic = 'rendered characters, over the 300 limit' },
    @{ Name = 'Valid'; Body = $validChangelog; ExitCode = 0; Diagnostic = 'CHANGELOG.md validation passed' },
    @{ Name = 'UnrelatedMarkdown'; Body = $changelogPrefix + '- Add ' + ('useful ' * 50) + "features.`n"; ExitCode = 0; Diagnostic = $null }
)
foreach ($case in $changelogCases) {
    foreach ($fixMode in @($false, $true)) {
        $changelogRepo = New-TestRepo -ConfigurePushDefaults
        try {
            Add-FakeOxfmtPackage -RepoPath $changelogRepo
            Add-FakeMarkdownlintPackage -RepoPath $changelogRepo
            $changelogPath = Join-Path $changelogRepo 'CHANGELOG.md'
            $readmePath = Join-Path $changelogRepo 'README.md'
            $baseline = if ($case.Name -eq 'UnrelatedMarkdown') { $case.Body } else { $changelogPrefix + "- Add the original feature.`n" }
            [System.IO.File]::WriteAllText($changelogPath, $baseline)
            [System.IO.File]::WriteAllText($readmePath, "# Fixture`n")
            Push-Location $changelogRepo
            try {
                git add .
                git -c user.email=test@example.com -c user.name=test commit -q -m 'fixture baseline'
                if ($case.Name -ne 'UnrelatedMarkdown') {
                    [System.IO.File]::WriteAllText($changelogPath, $case.Body)
                }
                [System.IO.File]::WriteAllText($readmePath, "# Changed fixture`n")
                git add -- CHANGELOG.md README.md
                $indexBefore = @(git ls-files --stage)
            }
            finally {
                Pop-Location
            }
            $changelogBefore = [System.IO.File]::ReadAllBytes($changelogPath)
            $arguments = if ($fixMode) { @('-Fix') } else { @() }
            $result = Invoke-Preflight -RepoPath $changelogRepo -Arguments $arguments
            $testName = "Changelog$($case.Name)$(if ($fixMode) { 'Fix' } else { 'Check' })"
            Write-TestResult "${testName}_ExitCode" ($result.ExitCode -eq $case.ExitCode) "Expected exit $($case.ExitCode), got $($result.ExitCode). Output: $($result.Output)"
            if ($null -ne $case.Diagnostic) {
                Write-TestResult "${testName}_Diagnostic" ($result.Output -match $case.Diagnostic) "Expected changelog diagnostic '$($case.Diagnostic)'. Output: $($result.Output)"
            }
            else {
                Write-TestResult "${testName}_Skipped" ($result.Output -notmatch '\[changelog-lint\]') "Unchanged CHANGELOG.md must not be linted. Output: $($result.Output)"
            }
            Push-Location $changelogRepo
            try {
                $indexAfter = @(git ls-files --stage)
            }
            finally {
                Pop-Location
            }
            Write-TestResult "${testName}_IndexPreserved" (($indexBefore -join "`n") -ceq ($indexAfter -join "`n")) 'Expected every staged path and blob to be preserved'
            Write-TestResult "${testName}_ChangelogPreserved" (Test-ByteArrayEqual -Expected $changelogBefore -Actual ([System.IO.File]::ReadAllBytes($changelogPath))) 'Semantic validation must not rewrite changelog prose'
        }
        finally {
            Remove-Item -Path $changelogRepo -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

# Test 8: Changed markdown files should pass when cspell lint succeeds
Write-Host "`nTest group: spelling checks on changed files" -ForegroundColor Magenta
$repo8 = New-TestRepo -ConfigurePushDefaults
try {
    Set-Content -Path (Join-Path $repo8 'README.md') -Value 'Spelling check baseline.' -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo8
    Add-FakeMarkdownlintPackage -RepoPath $repo8
    Add-FakeCspellPackage -RepoPath $repo8 -Mode Pass
    $result8 = Invoke-Preflight -RepoPath $repo8 -Arguments @('-Paths', 'README.md')

    Write-TestResult 'SpellingChecks_ExitCode0' ($result8.ExitCode -eq 0) "Expected exit code 0, got $($result8.ExitCode). Output: $($result8.Output)"
    Write-TestResult 'SpellingChecks_Message' ($result8.Output -match 'Checking spelling on changed spell-checkable files') 'Expected spelling check status message'
}
finally {
    Remove-Item -Path $repo8 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 8c: the file list handed to cspell must actually resolve
Write-Host "`nTest group: spelling file list resolves" -ForegroundColor Magenta
$repo8c = New-TestRepo -ConfigurePushDefaults
try {
    Set-Content -Path (Join-Path $repo8c 'README.md') -Value 'File list resolution.' -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo8c
    Add-FakeMarkdownlintPackage -RepoPath $repo8c
    Add-FakeCspellPackage -RepoPath $repo8c -Mode VerifyFileList
    $result8c = Invoke-Preflight -RepoPath $repo8c -Arguments @('-Paths', 'README.md')

    # Before the fix this failed: the list lived in the system temp directory and held repo-relative
    # paths, so cspell resolved every one against /tmp, skipped them all, and still printed a clean
    # summary. A misspelling in a changed file passed the local gate and failed in CI.
    Write-TestResult 'SpellingFileList_Resolves' ($result8c.ExitCode -eq 0) "The spelling file list did not resolve. Output: $($result8c.Output)"
}
finally {
    Remove-Item -Path $repo8c -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 8b: -Fix should add missing Markdown fence languages before markdownlint is the last resort
Write-Host "`nTest group: markdown fence language auto-fix" -ForegroundColor Magenta
$repo8b = New-TestRepo -ConfigurePushDefaults
try {
    $readmePath = Join-Path $repo8b 'README.md'
    Set-Content -Path $readmePath -Value @'
# Fixture

```
Unity (Windows, stdio) -> bridge -> agent
```

```
npm run agent:preflight:fix
```
'@ -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo8b
    Add-FakeMarkdownlintPackage -RepoPath $repo8b

    Push-Location $repo8b
    try {
        git add README.md
    }
    finally {
        Pop-Location
    }

    $result8b = Invoke-Preflight -RepoPath $repo8b -Arguments @('-Fix', '-Paths', 'README.md')
    Write-TestResult 'MarkdownFenceFix_ExitCode0' ($result8b.ExitCode -eq 0) "Expected exit code 0 after fence fix, got $($result8b.ExitCode). Output: $($result8b.Output)"

    $fixedMarkdown = Get-Content -Path $readmePath -Raw
    Write-TestResult 'MarkdownFenceFix_TextFallback' ($fixedMarkdown -match '```text\s+Unity \(Windows, stdio\) -> bridge -> agent') 'Expected plain-text diagram fence to get text language'
    Write-TestResult 'MarkdownFenceFix_BashInference' ($fixedMarkdown -match '```bash\s+npm run agent:preflight:fix') 'Expected shell command fence to get bash language'

    Push-Location $repo8b
    try {
        $stagedMarkdown = git show ':README.md' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'MarkdownFenceFix_StagedBlobUpdated' ($stagedMarkdown -match '```text' -and $stagedMarkdown -match '```bash') 'Expected staged README.md blob to include inferred fence languages'
}
finally {
    Remove-Item -Path $repo8b -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 8bb: -Fix must update an intentionally force-added, ignored staged file
# without making that path poison the formatter's complete staging batch.
Write-Host "`nTest group: ignored staged file auto-fix" -ForegroundColor Magenta
$repo8bb = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('progress/')
try {
    $progressDir = Join-Path $repo8bb 'progress'
    New-Item -ItemType Directory -Path $progressDir -Force | Out-Null
    $progressPath = Join-Path $progressDir 'session.md'
    Set-Content -Path $progressPath -Value '# Session evidence' -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo8bb
    Add-FakeMarkdownlintPackage -RepoPath $repo8bb

    Push-Location $repo8bb
    try {
        git add -f progress/session.md
    }
    finally {
        Pop-Location
    }

    $result8bb = Invoke-Preflight `
        -RepoPath $repo8bb `
        -Arguments @('-Fix', '-Paths', 'progress/session.md')
    Write-TestResult 'IgnoredStagedFix_ExitCode0' ($result8bb.ExitCode -eq 0) "Expected exit code 0, got $($result8bb.ExitCode). Output: $($result8bb.Output)"

    Push-Location $repo8bb
    try {
        $stagedPaths = @(git diff --cached --name-only --diff-filter=ACMR)
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'IgnoredStagedFix_RemainsStaged' ($stagedPaths -contains 'progress/session.md') 'Expected ignored progress log to remain staged after auto-fix'
}
finally {
    Remove-Item -Path $repo8bb -Recurse -Force -ErrorAction SilentlyContinue
}

# XML-only edits must receive the same formatter check and safe auto-fix as CI.
Write-Host "`nTest group: XML-only CSharpier formatting and partial staging" -ForegroundColor Magenta
$repoXml = New-TestRepo -ConfigurePushDefaults
try {
    $configurationDirectory = Join-Path $repoXml '.config'
    $null = New-Item -ItemType Directory -Path $configurationDirectory -Force
    $repositoryRoot = Split-Path -Parent $PSScriptRoot | Split-Path -Parent
    Copy-Item (Join-Path $repositoryRoot '.config/dotnet-tools.json') (Join-Path $configurationDirectory 'dotnet-tools.json')
    Copy-Item (Join-Path $repositoryRoot '.editorconfig') (Join-Path $repoXml '.editorconfig')
    $xmlPath = Join-Path $configurationDirectory 'link.xml'
    [IO.File]::WriteAllText($xmlPath, '<linker><assembly fullname="Test.Reflection" preserve="all" /></linker>')
    [IO.File]::WriteAllText((Join-Path $repoXml 'scripts/lint-duplicate-usings.ps1'), "throw 'XML formatting must not run C# using checks.'")
    Push-Location $repoXml
    try {
        git add .config/link.xml
    }
    finally {
        Pop-Location
    }

    $xmlCheck = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments @('-Paths', '.config/link.xml')
    Write-TestResult 'XmlFormatting_UnformattedCheckFails' ($xmlCheck.ExitCode -eq 1 -and $xmlCheck.Output -match 'Was not formatted') "Expected real CSharpier to reject unformatted XML. Output: $($xmlCheck.Output)"
    $xmlFix = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments @('-Fix', '-Paths', '.config/link.xml')
    Write-TestResult 'XmlFormatting_FixPasses' ($xmlFix.ExitCode -eq 0) "Expected XML-only fix to succeed without C# checks. Output: $($xmlFix.Output)"
    $xmlFormatted = [IO.File]::ReadAllText($xmlPath)
    Write-TestResult 'XmlFormatting_ChangesFile' ($xmlFormatted -match "\r?\n$" -and $xmlFormatted.Contains('Test.Reflection')) 'Expected real CSharpier to format the XML while retaining its declaration'
    Push-Location $repoXml
    try {
        $xmlStagedBefore = git show ':.config/link.xml' | Out-String
        $xmlUnstagedPaths = @(git diff --name-only -- .config/link.xml)
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'XmlFormatting_FixStagesResult' ($xmlUnstagedPaths.Count -eq 0 -and $xmlStagedBefore.Contains('Test.Reflection')) 'Expected formatted XML to replace its staged copy'
    $xmlRecheck = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments @('-Paths', '.config/link.xml')
    Write-TestResult 'XmlFormatting_FormattedCheckPasses' ($xmlRecheck.ExitCode -eq 0) "Expected formatted XML to pass. Output: $($xmlRecheck.Output)"

    $additionalXmlPaths = @('config', 'csproj', 'props', 'targets', 'slnx', 'xaml', 'axaml') | ForEach-Object { ".config/link.$_" }
    foreach ($additionalXmlPath in $additionalXmlPaths) {
        [IO.File]::WriteAllText((Join-Path $repoXml $additionalXmlPath), '<root><value>one</value></root>')
    }
    $additionalXmlCheck = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments (@('-Paths') + $additionalXmlPaths)
    $additionalXmlFilesReported = @($additionalXmlPaths | Where-Object { $additionalXmlCheck.Output -notmatch ([regex]::Escape($_) + ' - Was not formatted') }).Count -eq 0
    Write-TestResult 'XmlFormatting_SupportedExtensionsChecked' ($additionalXmlCheck.ExitCode -eq 1 -and $additionalXmlFilesReported) "Expected every supported XML extension to reach CSharpier. Output: $($additionalXmlCheck.Output)"
    $additionalXmlFix = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments (@('-Fix', '-Paths') + $additionalXmlPaths)
    Write-TestResult 'XmlFormatting_SupportedExtensionsFixed' ($additionalXmlFix.ExitCode -eq 0) "Expected supported XML extensions to format without C# checks. Output: $($additionalXmlFix.Output)"

    [IO.File]::WriteAllText((Join-Path $configurationDirectory 'unsupported.resx'), 'Not XML and not a supported formatter extension.')
    $unsupportedXmlCheck = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments @('-Paths', '.config/unsupported.resx')
    Write-TestResult 'XmlFormatting_UnsupportedExtensionExcluded' ($unsupportedXmlCheck.ExitCode -eq 0 -and $unsupportedXmlCheck.Output -notmatch 'Checking CSharpier') "Expected unsupported XML-like files to stay outside the formatter. Output: $($unsupportedXmlCheck.Output)"

    [IO.File]::WriteAllText($xmlPath, '<linker><assembly fullname="Test.Unstaged" preserve="all" /></linker>')
    $xmlWorktreeBefore = [IO.File]::ReadAllBytes($xmlPath)
    $xmlPartialFix = Invoke-Preflight -UseCli -RepoPath $repoXml -Arguments @('-Fix', '-Paths', '.config/link.xml')
    Write-TestResult 'XmlFormatting_PartialStageRefused' ($xmlPartialFix.ExitCode -eq 1 -and $xmlPartialFix.Output -match 'Refusing to auto-stage whole file') "Expected formatter to refuse partially staged XML. Output: $($xmlPartialFix.Output)"
    Write-TestResult 'XmlFormatting_PartialStageWorktreeUnchanged' (Test-ByteArrayEqual -Expected $xmlWorktreeBefore -Actual ([IO.File]::ReadAllBytes($xmlPath))) 'Expected partial-staging refusal before mutation'
    Push-Location $repoXml
    try {
        $xmlStagedAfter = git show ':.config/link.xml' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'XmlFormatting_PartialStageIndexUnchanged' ($xmlStagedAfter -ceq $xmlStagedBefore) 'Expected formatter to retain staged XML while refusing unstaged edits'
}
finally {
    Remove-Item -Path $repoXml -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 9: Changed markdown typos should fail preflight with actionable output
Write-Host "`nTest group: spelling failure diagnostics" -ForegroundColor Magenta
$repo9 = New-TestRepo -ConfigurePushDefaults
try {
    Set-Content -Path (Join-Path $repo9 'README.md') -Value 'Synthetic spelling failure fixture.' -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo9
    Add-FakeMarkdownlintPackage -RepoPath $repo9
    Add-FakeCspellPackage -RepoPath $repo9 -Mode FailLint
    $result9 = Invoke-Preflight -RepoPath $repo9 -Arguments @('-Paths', 'README.md')

    Write-TestResult 'SpellingFailure_ExitCode1' ($result9.ExitCode -eq 1) "Expected exit code 1, got $($result9.ExitCode). Output: $($result9.Output)"
    Write-TestResult 'SpellingFailure_ErrorMessage' ($result9.Output -match 'Spelling errors detected in changed spell-checkable files') 'Expected spelling failure message'
    Write-TestResult 'SpellingFailure_RecoveryHint' ($result9.Output -match 'npm run lint:spelling') 'Expected recovery command hint'
}
finally {
    Remove-Item -Path $repo9 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10: Missing cspell should fail with an actionable dependency message
Write-Host "`nTest group: spelling missing dependency diagnostics" -ForegroundColor Magenta
$repo10 = New-TestRepo -ConfigurePushDefaults -SkipFakeCspell
try {
    Set-Content -Path (Join-Path $repo10 'README.md') -Value 'Spelling check baseline.' -Encoding UTF8
    Add-FakeOxfmtPackage -RepoPath $repo10
    Add-FakeMarkdownlintPackage -RepoPath $repo10
    $result10 = Invoke-Preflight -RepoPath $repo10 -Arguments @('-Paths', 'README.md')

    Write-TestResult 'SpellingMissingDependency_ExitCode1' ($result10.ExitCode -eq 1) "Expected exit code 1 when cspell is unavailable, got $($result10.ExitCode). Output: $($result10.Output)"
    Write-TestResult 'SpellingMissingDependency_Message' ($result10.Output -match "Required npm tool 'cspell' is not installed") 'Expected missing-cspell diagnostic message'
}
finally {
    Remove-Item -Path $repo10 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10a: -Fix restores missing repo-local npm tools from package-lock.json
Write-Host "`nTest group: npm dependency auto-repair" -ForegroundColor Magenta
$repo10a = New-TestRepo -ConfigurePushDefaults -SkipFakeCspell
try {
    Set-Content -Path (Join-Path $repo10a 'README.md') -Value 'Spelling check baseline.' -Encoding UTF8
    Set-Content -Path (Join-Path $repo10a 'package.json') -Value '{"name":"fixture","devDependencies":{"cspell":"10.0.0","markdownlint-cli":"0.48.0","oxfmt":"3.8.3"}}' -Encoding UTF8
    Set-Content -Path (Join-Path $repo10a 'package-lock.json') -Value '{"name":"fixture","lockfileVersion":3,"packages":{}}' -Encoding UTF8
    $fakeNpm = Add-FakeNpmRepairCommand -RepoPath $repo10a

    $result10a = Invoke-Preflight -RepoPath $repo10a -Arguments @('-Fix', '-Paths', 'README.md') -EnvOverrides @{
        AGENT_PREFLIGHT_NPM_COMMAND = $fakeNpm
    }

    Write-TestResult 'NpmRepair_ExitCode0' ($result10a.ExitCode -eq 0) "Expected exit code 0 after npm repair, got $($result10a.ExitCode). Output: $($result10a.Output)"
    Write-TestResult 'NpmRepair_RunsNpmCi' ($result10a.Output -match 'Restoring repo-local npm tools with npm ci') 'Expected npm ci repair message'
    Write-TestResult 'NpmRepair_CspellCreated' (Test-Path (Join-Path $repo10a 'node_modules/cspell/bin/cspell.cjs')) 'Expected fake cspell binary to be restored'
}
finally {
    Remove-Item -Path $repo10a -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10b: Missing oxfmt should fail before hook-time formatting
Write-Host "`nTest group: oxfmt missing dependency diagnostics" -ForegroundColor Magenta
$repo10b = New-TestRepo -ConfigurePushDefaults
try {
    Set-Content -Path (Join-Path $repo10b 'package.json') -Value '{"name":"fixture"}' -Encoding UTF8
    $result10b = Invoke-Preflight -RepoPath $repo10b -Arguments @('-Paths', 'package.json')

    Write-TestResult 'oxfmtMissingDependency_ExitCode1' ($result10b.ExitCode -eq 1) "Expected exit code 1 when repo-local oxfmt is unavailable, got $($result10b.ExitCode). Output: $($result10b.Output)"
    Write-TestResult 'oxfmtMissingDependency_Message' ($result10b.Output -match 'Repo-local oxfmt is unavailable|oxfmt is not installed') 'Expected missing-Oxfmt diagnostic message'
    Write-TestResult 'oxfmtMissingDependency_InstallHint' ($result10b.Output -match 'npm install') 'Expected npm install remediation hint'
}
finally {
    Remove-Item -Path $repo10b -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10c: lint-error-code contract should run before pre-push when lint scripts change
Write-Host "`nTest group: lint-error-code preflight contract" -ForegroundColor Magenta
$repo10c = New-TestRepo -ConfigurePushDefaults
try {
    Set-Content -Path (Join-Path $repo10c 'cspell.json') -Value '{"version":"0.2","words":["UNH"]}' -Encoding UTF8
    $hooksDir = Join-Path $repo10c '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash
echo "UNH001"
' -Encoding UTF8

    $result10c = Invoke-Preflight -RepoPath $repo10c -Arguments @('-Paths', '.githooks/pre-push')
    Write-TestResult 'LintErrorCodeContract_ExitCode0' ($result10c.ExitCode -eq 0) "Expected exit code 0, got $($result10c.ExitCode). Output: $($result10c.Output)"
    Write-TestResult 'LintErrorCodeContract_RunsValidator' ($result10c.Output -match 'Validating lint-error-code cspell coverage') 'Expected agent-preflight to run lint-error-code coverage before pre-push'
}
finally {
    Remove-Item -Path $repo10c -Recurse -Force -ErrorAction SilentlyContinue
}

# Test group: bounded license readers release files before any GC or process exit.
$licenseReaderControls = {
    param([string]$SourceRoot)
    $tokens = $null
    $errors = $null
    $preflightAst = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $SourceRoot 'scripts/agent-preflight.ps1'), [ref]$tokens, [ref]$errors)
    if ($errors.Count -ne 0) { throw 'License reader preflight source must parse.' }
    $yearFunctions = @($preflightAst.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-LicenseHeaderYear' }, $false))
    if ($yearFunctions.Count -ne 1) { throw 'Expected one production license-year reader.' }
    . ([scriptblock]::Create($yearFunctions[0].Extent.Text))

    # The migrated header reader has encoding, bounds and real-handle cleanup controls in test_csharp_lints.py.
    $readerRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('license-reader-controls-' + [guid]::NewGuid().ToString('N'))
    [void][System.IO.Directory]::CreateDirectory($readerRoot)
    try {
        $readerCases = @(
            @{ Name = 'Year.FirstLine'; Reader = 'Year'; Text = "// Copyright (c) 2025`r`n// second`r`n// third`r`n"; Expected = '2025'; Encoding = [System.Text.UTF8Encoding]::new($false) },
            @{ Name = 'Year.SecondLineIgnored'; Reader = 'Year'; Text = "// first`n// Copyright (c) 2025`n// third`n"; Expected = ''; Encoding = [System.Text.UTF8Encoding]::new($false) },
            @{ Name = 'Year.BlankFirstLine'; Reader = 'Year'; Text = "`n// Copyright (c) 2025`n"; Expected = ''; Encoding = [System.Text.UTF8Encoding]::new($false) },
            @{ Name = 'Year.Empty'; Reader = 'Year'; Text = ''; Expected = ''; Encoding = [System.Text.UTF8Encoding]::new($false) },
            @{ Name = 'Year.Utf8Bom'; Reader = 'Year'; Text = "// Copyright (c) 2025`n// second`n"; Expected = '2025'; Encoding = [System.Text.UTF8Encoding]::new($true) },
            @{ Name = 'Year.Utf16Bom'; Reader = 'Year'; Text = "// Copyright (c) 2025`n// second`n"; Expected = '2025'; Encoding = [System.Text.Encoding]::Unicode }
        )
        foreach ($readerCase in $readerCases) {
            $readerPath = Join-Path $readerRoot ($readerCase.Name + '.cs')
            [System.IO.File]::WriteAllText($readerPath, $readerCase.Text, $readerCase.Encoding)
            $originalBytes = [System.IO.File]::ReadAllBytes($readerPath)
            $actual = Get-LicenseHeaderYear -Path $readerPath
            Write-TestResult "LicenseReader.$($readerCase.Name).Classification" ($actual -ceq $readerCase.Expected) "Expected '$($readerCase.Expected)', got '$actual'."
            $exclusive = $null
            $releaseError = ''
            try {
                $exclusive = [System.IO.File]::Open($readerPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
                $exclusive.Dispose()
                $exclusive = $null
                [System.IO.File]::WriteAllBytes($readerPath, $originalBytes)
                [System.IO.File]::Delete($readerPath)
            } catch { $releaseError = $_.Exception.Message }
            finally { if ($null -ne $exclusive) { $exclusive.Dispose() } }
            Write-TestResult "LicenseReader.$($readerCase.Name).ReleasedBeforeGC" ($releaseError -eq '' -and -not [System.IO.File]::Exists($readerPath)) "Immediate exclusive open/rewrite/delete failed: $releaseError"
        }
        $missingPath = Join-Path $readerRoot 'missing.cs'
        Write-TestResult 'LicenseReader.Year.MissingReturnsEmpty' ((Get-LicenseHeaderYear -Path $missingPath) -ceq '') 'Expected preflight read errors to return empty.'

    }
    finally {
        Remove-Item -LiteralPath $readerRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
& $licenseReaderControls -SourceRoot (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))

# Test 10d: Changed C# license year drift should fail, and -Fix should repair/stage
Write-Host "`nTest group: license header auto-fix" -ForegroundColor Magenta
$repo10cLicense = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $filePath = Join-Path $repo10cLicense 'Loose.cs'
    Set-Content -Path $filePath -Value @'
// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class Loose {}
'@ -Encoding UTF8

    $result10cLicense = Invoke-Preflight -RepoPath $repo10cLicense -Arguments @('-Paths', 'Loose.cs')
    Write-TestResult 'LicenseHeaderDrift_ExitCode1' ($result10cLicense.ExitCode -eq 1) "Expected exit code 1 for mismatched license year, got $($result10cLicense.ExitCode). Output: $($result10cLicense.Output)"
    Write-TestResult 'LicenseHeaderDrift_Message' ($result10cLicense.Output -match 'License year header issues detected') 'Expected license header drift diagnostic'

    Push-Location $repo10cLicense
    try {
        git add Loose.cs
    }
    finally {
        Pop-Location
    }

    $result10cFix = Invoke-Preflight -RepoPath $repo10cLicense -Arguments @('-Fix', '-Paths', 'Loose.cs')
    Write-TestResult 'LicenseHeaderFix_ExitCode0' ($result10cFix.ExitCode -eq 0) "Expected exit code 0 after license fix, got $($result10cFix.ExitCode). Output: $($result10cFix.Output)"
    $fixedContent = Get-Content -Path $filePath -Raw
    Write-TestResult 'LicenseHeaderFix_WorktreeUpdated' ($fixedContent -match "Copyright \(c\) $currentYear wallstop") "Expected worktree header year $currentYear"

    Push-Location $repo10cLicense
    try {
        $stagedContent = git show ':Loose.cs'
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'LicenseHeaderFix_StagedUpdatedBlob' (($stagedContent -join "`n") -match "Copyright \(c\) $currentYear wallstop") "Expected staged header year $currentYear"
}
finally {
    Remove-Item -Path $repo10cLicense -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10e: staged test null assertion fixes must update the index, not only the worktree
Write-Host "`nTest group: test null assertion auto-fix staging" -ForegroundColor Magenta
$repo10cNullFix = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $testDir = Join-Path $repo10cNullFix 'Tests/Runtime'
    New-Item -ItemType Directory -Path $testDir -Force | Out-Null
    $testPath = Join-Path $testDir 'NullAssertionTests.cs'
    Set-Content -Path $testPath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

using NUnit.Framework;

namespace Fixture.Tests
{
    public sealed class NullAssertionTests
    {
        [Test]
        public void NullObjectReportsTrue()
        {
            object value = null;
            object other = new object();

            Assert.IsNull(value);
            Assert.IsNotNull(other);
        }
    }
}
"@ -Encoding UTF8

    Push-Location $repo10cNullFix
    try {
        git add Tests/Runtime/NullAssertionTests.cs
    }
    finally {
        Pop-Location
    }

    $result10cNullFix = Invoke-Preflight -RepoPath $repo10cNullFix -Arguments @('-Fix', '-Paths', 'Tests\Runtime\NullAssertionTests.cs')
    Write-TestResult 'NullAssertionFix_ExitCode0' ($result10cNullFix.ExitCode -eq 0) "Expected exit code 0 after null assertion fix, got $($result10cNullFix.ExitCode). Output: $($result10cNullFix.Output)"

    $fixedTestContent = Get-Content -Path $testPath -Raw
    Write-TestResult 'NullAssertionFix_WorktreeUpdated' ($fixedTestContent -match 'Assert\.IsTrue\(value == null\)' -and $fixedTestContent -match 'Assert\.IsTrue\(other != null\)') 'Expected worktree assertions to use Assert.IsTrue null comparisons'

    Push-Location $repo10cNullFix
    try {
        $stagedTestContent = git show ':Tests/Runtime/NullAssertionTests.cs' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'NullAssertionFix_StagedUpdatedBlob' ($stagedTestContent -match 'Assert\.IsTrue\(value == null\)' -and $stagedTestContent -match 'Assert\.IsTrue\(other != null\)') 'Expected staged test blob to include null assertion fixes'
}
finally {
    Remove-Item -Path $repo10cNullFix -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10e.1: staged renamed files must be re-staged after null assertion fixes
$repo10cRenamedNullFix = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $testDir = Join-Path $repo10cRenamedNullFix 'Tests/Runtime'
    New-Item -ItemType Directory -Path $testDir -Force | Out-Null
    $oldTestPath = Join-Path $testDir 'OldNullAssertionTests.cs'
    Set-Content -Path $oldTestPath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

using NUnit.Framework;

namespace Fixture.Tests
{
    public sealed class OldNullAssertionTests
    {
        [Test]
        public void NullObjectReportsTrue()
        {
            object value = null;

            Assert.IsNull(value);
        }
    }
}
"@ -Encoding UTF8

    Push-Location $repo10cRenamedNullFix
    try {
        git add Tests/Runtime/OldNullAssertionTests.cs
        git -c user.email=test@example.com -c user.name=test commit -q -m 'add old null assertion test'
        git mv Tests/Runtime/OldNullAssertionTests.cs Tests/Runtime/RenamedNullAssertionTests.cs
    }
    finally {
        Pop-Location
    }

    $result10cRenamedNullFix = Invoke-Preflight -RepoPath $repo10cRenamedNullFix -Arguments @('-Fix', '-Paths', 'Tests/Runtime/RenamedNullAssertionTests.cs')
    Write-TestResult 'RenamedNullAssertionFix_ExitCode0' ($result10cRenamedNullFix.ExitCode -eq 0) "Expected exit code 0 after renamed null assertion fix, got $($result10cRenamedNullFix.ExitCode). Output: $($result10cRenamedNullFix.Output)"

    Push-Location $repo10cRenamedNullFix
    try {
        $stagedRenamedTestContent = git show ':Tests/Runtime/RenamedNullAssertionTests.cs' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'RenamedNullAssertionFix_StagedUpdatedBlob' ($stagedRenamedTestContent -match 'Assert\.IsTrue\(value == null\)') 'Expected staged renamed test blob to include null assertion fix'
}
finally {
    Remove-Item -Path $repo10cRenamedNullFix -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10e.2: region guard must inspect staged C# blobs, not only worktree files
$repo10cStagedRegion = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $stagedRegionPath = Join-Path $repo10cStagedRegion 'StagedRegion.cs'
    Set-Content -Path $stagedRegionPath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class StagedRegion
{
#region Bad
#endregion
}
"@ -Encoding UTF8

    Push-Location $repo10cStagedRegion
    try {
        git add StagedRegion.cs
    }
    finally {
        Pop-Location
    }

    Set-Content -Path $stagedRegionPath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class StagedRegion
{
}
"@ -Encoding UTF8

    $result10cStagedRegion = Invoke-Preflight -RepoPath $repo10cStagedRegion -Arguments @('-Paths', 'StagedRegion.cs')
    Write-TestResult 'StagedRegionGuard_ExitCode1' ($result10cStagedRegion.ExitCode -eq 1) "Expected exit code 1 for staged #region, got $($result10cStagedRegion.ExitCode). Output: $($result10cStagedRegion.Output)"
    Write-TestResult 'StagedRegionGuard_ReportsStagedBlob' ($result10cStagedRegion.Output -match 'StagedRegion\.cs' -and $result10cStagedRegion.Output -match '#region') 'Expected staged #region diagnostic even though worktree removed it'
}
finally {
    Remove-Item -Path $repo10cStagedRegion -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f: -Fix must not sweep pre-existing unstaged hunks into staged whole-file fixes
Write-Host "`nTest group: partial staging auto-fix guard" -ForegroundColor Magenta
$repo10cPartial = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $previousYear = $currentYear - 1
    $partialPath = Join-Path $repo10cPartial 'Partial.cs'
    Set-Content -Path $partialPath -Value @"
// MIT License - Copyright (c) $previousYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class Partial {}
"@ -Encoding UTF8

    Push-Location $repo10cPartial
    try {
        git add Partial.cs
    }
    finally {
        Pop-Location
    }

    Add-Content -Path $partialPath -Value 'public sealed class UnstagedOnly {}' -Encoding UTF8
    $partialContentBefore = Get-Content -Path $partialPath -Raw

    $result10cPartial = Invoke-Preflight -RepoPath $repo10cPartial -Arguments @('-Fix', '-Paths', 'Partial.cs')
    Write-TestResult 'PartialStageGuard_ExitCode1' ($result10cPartial.ExitCode -eq 1) "Expected exit code 1 for partial-staging refusal, got $($result10cPartial.ExitCode). Output: $($result10cPartial.Output)"
    Write-TestResult 'PartialStageGuard_RefusalMessage' ($result10cPartial.Output -match 'Refusing to auto-stage whole file\(s\) with pre-existing unstaged changes') 'Expected explicit partial-staging refusal message'
    $partialContentAfter = Get-Content -Path $partialPath -Raw
    Write-TestResult 'PartialStageGuard_WorktreeUnchangedBeforeRefusal' ($partialContentAfter -ceq $partialContentBefore) 'Expected license fixer to refuse before mutating the partially staged worktree file'

    Push-Location $repo10cPartial
    try {
        $stagedPartialContent = git show ':Partial.cs' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'PartialStageGuard_DoesNotStageUnstagedHunk' ($stagedPartialContent -notmatch 'UnstagedOnly') 'Expected staged blob to exclude pre-existing unstaged hunk'
}
finally {
    Remove-Item -Path $repo10cPartial -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f.1: null-assertion fixer must also refuse before mutating a partially staged test
$repo10cPartialNull = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $testDir = Join-Path $repo10cPartialNull 'Tests/Runtime'
    New-Item -ItemType Directory -Path $testDir -Force | Out-Null
    $testPath = Join-Path $testDir 'PartialNullAssertionTests.cs'
    Set-Content -Path $testPath -Value @"
// MIT License - Copyright (c) $currentYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

using NUnit.Framework;

namespace Fixture.Tests
{
    public sealed class PartialNullAssertionTests
    {
        [Test]
        public void NullObjectReportsTrue()
        {
            object value = null;

            Assert.IsNull(value);
        }
    }
}
"@ -Encoding UTF8

    Push-Location $repo10cPartialNull
    try {
        git add Tests/Runtime/PartialNullAssertionTests.cs
    }
    finally {
        Pop-Location
    }

    Add-Content -Path $testPath -Value '// UnstagedOnly' -Encoding UTF8
    $partialNullBefore = Get-Content -Path $testPath -Raw

    $result10cPartialNull = Invoke-Preflight -RepoPath $repo10cPartialNull -Arguments @('-Fix', '-Paths', 'Tests/Runtime/PartialNullAssertionTests.cs')
    Write-TestResult 'PartialStageGuard_NullFixExitCode1' ($result10cPartialNull.ExitCode -eq 1) "Expected exit code 1 for partial-staging refusal, got $($result10cPartialNull.ExitCode). Output: $($result10cPartialNull.Output)"
    $partialNullAfter = Get-Content -Path $testPath -Raw
    Write-TestResult 'PartialStageGuard_NullFixWorktreeUnchanged' ($partialNullAfter -ceq $partialNullBefore) 'Expected null assertion fixer to refuse before mutating the partially staged worktree file'
}
finally {
    Remove-Item -Path $repo10cPartialNull -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f.2: EOL fixer plans modified paths before writing partially staged files
$repo10cPartialEol = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $eolPartialPath = Join-Path $repo10cPartialEol 'EolPartial.cs'
    [System.IO.File]::WriteAllBytes(
        $eolPartialPath,
        [System.Text.UTF8Encoding]::new($false).GetBytes("// MIT License - Copyright (c) $currentYear wallstop`n// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE`n`npublic sealed class EolPartial {}`n")
    )

    Push-Location $repo10cPartialEol
    try {
        git add EolPartial.cs
    }
    finally {
        Pop-Location
    }

    Add-Content -Path $eolPartialPath -Value '// UnstagedOnly' -Encoding UTF8
    $partialEolBefore = [System.IO.File]::ReadAllBytes($eolPartialPath)

    $result10cPartialEol = Invoke-Preflight -RepoPath $repo10cPartialEol -Arguments @('-Fix', '-Paths', 'EolPartial.cs')
    Write-TestResult 'PartialStageGuard_EolFixExitCode1' ($result10cPartialEol.ExitCode -eq 1) "Expected exit code 1 for partial-staging refusal, got $($result10cPartialEol.ExitCode). Output: $($result10cPartialEol.Output)"
    $partialEolAfter = [System.IO.File]::ReadAllBytes($eolPartialPath)
    Write-TestResult 'PartialStageGuard_EolFixWorktreeUnchanged' (Test-ByteArrayEqual -Expected $partialEolBefore -Actual $partialEolAfter) 'Expected EOL fixer to refuse before mutating the partially staged worktree file'
}
finally {
    Remove-Item -Path $repo10cPartialEol -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f.3: LLM instruction fixer refuses before overwriting generated index with unstaged edits
$repo10cPartialLlm = New-TestRepo -ConfigurePushDefaults
try {
    Add-FakeOxfmtPackage -RepoPath $repo10cPartialLlm
    Add-FakeMarkdownlintPackage -RepoPath $repo10cPartialLlm

    $llmDir = Join-Path $repo10cPartialLlm '.llm'
    $skillsDir = Join-Path $llmDir 'skills'
    New-Item -ItemType Directory -Path $skillsDir -Force | Out-Null
    Set-Content -Path (Join-Path $llmDir 'context.md') -Value '# Context' -Encoding UTF8
    Set-Content -Path (Join-Path $skillsDir 'index.md') -Value 'manual index edits' -Encoding UTF8
    Set-Content -Path (Join-Path $repo10cPartialLlm 'scripts/lint-skill-sizes.ps1') -Value @'
Param(
    [string[]]$Paths,
    [switch]$FailOnCritical,
    [switch]$VerboseOutput
)
exit 0
'@ -Encoding UTF8
    Set-Content -Path (Join-Path $repo10cPartialLlm 'scripts/lint-llm-instructions.ps1') -Value @'
Param(
    [switch]$Fix,
    [switch]$VerboseOutput
)
Set-Content -Path "llm-fix-ran.txt" -Value "ran" -Encoding UTF8
Set-Content -Path ".llm/skills/index.md" -Value "generated index" -Encoding UTF8
exit 0
'@ -Encoding UTF8

    Push-Location $repo10cPartialLlm
    try {
        git add .llm scripts/lint-skill-sizes.ps1 scripts/lint-llm-instructions.ps1
        git -c user.email=test@example.com -c user.name=test commit -q -m 'add llm fixtures'
        Set-Content -Path (Join-Path $llmDir 'context.md') -Value '# Context changed' -Encoding UTF8
        git add .llm/context.md
        Set-Content -Path (Join-Path $skillsDir 'index.md') -Value 'manual index edits plus unstaged work' -Encoding UTF8
    }
    finally {
        Pop-Location
    }

    $partialLlmBefore = Get-Content -Path (Join-Path $skillsDir 'index.md') -Raw
    $result10cPartialLlm = Invoke-Preflight -RepoPath $repo10cPartialLlm -Arguments @('-Fix', '-Paths', '.llm/context.md')
    $partialLlmAfter = Get-Content -Path (Join-Path $skillsDir 'index.md') -Raw
    Write-TestResult 'PartialStageGuard_LlmFixExitCode1' ($result10cPartialLlm.ExitCode -eq 1) "Expected exit code 1 for LLM partial-staging refusal, got $($result10cPartialLlm.ExitCode). Output: $($result10cPartialLlm.Output)"
    Write-TestResult 'PartialStageGuard_LlmFixWorktreeUnchanged' ($partialLlmAfter -ceq $partialLlmBefore) 'Expected LLM fixer to refuse before mutating .llm/skills/index.md'
    Write-TestResult 'PartialStageGuard_LlmFixNotInvoked' (-not (Test-Path (Join-Path $repo10cPartialLlm 'llm-fix-ran.txt'))) 'Expected lint-llm-instructions.ps1 -Fix not to run after pre-mutation refusal'
}
finally {
    Remove-Item -Path $repo10cPartialLlm -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`nTest group: changed LLM reference size routing" -ForegroundColor Magenta
$llmSizeCases = @(
    @{ Name = 'Reference.Direct.198'; Path = '.llm/references/size-fixture.md'; Lines = 198; ExpectedExit = 0 },
    @{ Name = 'Reference.Direct.200'; Path = '.llm/references/size-fixture.md'; Lines = 200; ExpectedExit = 1 },
    @{ Name = 'Reference.Direct.215'; Path = '.llm/references/size-fixture.md'; Lines = 215; ExpectedExit = 1 },
    @{ Name = 'Reference.Nested.198'; Path = '.llm/references/nested/size-fixture.md'; Lines = 198; ExpectedExit = 0 },
    @{ Name = 'Reference.Nested.200'; Path = '.llm/references/nested/size-fixture.md'; Lines = 200; ExpectedExit = 1 },
    @{ Name = 'Reference.Nested.215'; Path = '.llm/references/nested/size-fixture.md'; Lines = 215; ExpectedExit = 1 },
    @{ Name = 'Skill.198'; Path = '.llm/skills/size-fixture.md'; Lines = 198; ExpectedExit = 0 },
    @{ Name = 'Skill.200'; Path = '.llm/skills/size-fixture.md'; Lines = 200; ExpectedExit = 1 },
    @{ Name = 'Context.198'; Path = '.llm/context.md'; Lines = 198; ExpectedExit = 0 },
    @{ Name = 'Context.200'; Path = '.llm/context.md'; Lines = 200; ExpectedExit = 1 }
)
foreach ($sizeCase in $llmSizeCases) {
    $sizeRepo = New-TestRepo -ConfigurePushDefaults
    try {
        Add-FakeOxfmtPackage -RepoPath $sizeRepo
        Add-FakeMarkdownlintPackage -RepoPath $sizeRepo
        [void][System.IO.Directory]::CreateDirectory((Join-Path $sizeRepo '.llm/skills'))
        $sizePath = Join-Path $sizeRepo $sizeCase.Path
        [void][System.IO.Directory]::CreateDirectory((Split-Path -Parent $sizePath))
        $lines = @('# Size routing fixture')
        for ($line = 1; $line -lt $sizeCase.Lines; $line++) { $lines += "- Fixture line $line" }
        [System.IO.File]::WriteAllText($sizePath, ($lines -join "`n") + "`n", [System.Text.UTF8Encoding]::new($false))
        $sourceRepo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
        Copy-Item -LiteralPath (Join-Path $sourceRepo 'scripts/lint-skill-sizes.ps1') -Destination (Join-Path $sizeRepo 'scripts/lint-skill-sizes.ps1')
        Set-Content -LiteralPath (Join-Path $sizeRepo 'scripts/lint-llm-instructions.ps1') -Value @'
Param([switch]$Fix, [switch]$VerboseOutput)
exit 0
'@ -Encoding UTF8

        $sizeResult = Invoke-Preflight -RepoPath $sizeRepo -Arguments @('-Paths', $sizeCase.Path)
        Write-TestResult "LlmSizeRouting.$($sizeCase.Name).ExactExit" ($sizeResult.ExitCode -eq $sizeCase.ExpectedExit) "Expected exit $($sizeCase.ExpectedExit), got $($sizeResult.ExitCode). Output: $($sizeResult.Output)"
        if ($sizeCase.ExpectedExit -eq 1) {
            $diagnostic = if ($sizeCase.Path -eq '.llm/context.md') {
                "[context-size] ERROR: context.md: $($sizeCase.Lines) lines (max: 199) - MUST reduce"
            } else {
                "[skill-sizes] ERROR: $($sizeCase.Path): $($sizeCase.Lines) lines (max: 199) - MUST split"
            }
            $observedOracle = $sizeResult.Output.Contains($diagnostic)
        } else {
            $diagnostic = if ($sizeCase.Path -eq '.llm/context.md') {
                '[context-size] Summary: context.md checked (198 lines)'
            } else {
                '[skill-sizes] Summary: 1 files checked'
            }
            $observedOracle = $sizeResult.Output.Contains($diagnostic) -and $sizeResult.Output.Contains('All files within size limits')
        }
        Write-TestResult "LlmSizeRouting.$($sizeCase.Name).RealSizeOracleObserved" $observedOracle "Expected real size-linter diagnostic '$diagnostic'. Output: $($sizeResult.Output)"
    }
    finally {
        Remove-Item -LiteralPath $sizeRepo -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Test 10g: PathList recovery should work even when the worktree starts clean
Write-Host "`nTest group: path-list recovery from clean worktree" -ForegroundColor Magenta
$repo10d = New-TestRepo -ConfigurePushDefaults
try {
    $currentYear = [DateTime]::UtcNow.Year
    $previousYear = $currentYear - 1
    $filePath = Join-Path $repo10d 'CommittedBad.cs'
    Set-Content -Path $filePath -Value @"
// MIT License - Copyright (c) $previousYear wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

public sealed class CommittedBad {}
"@ -Encoding UTF8

    Push-Location $repo10d
    try {
        git add CommittedBad.cs
        git -c user.email=test@example.com -c user.name=test commit -q -m 'add bad license year'
    }
    finally {
        Pop-Location
    }

    $pathListPath = Join-Path $repo10d '.git/pre-push-agent-preflight-paths.bin'
    [System.IO.File]::WriteAllBytes($pathListPath, [System.Text.Encoding]::UTF8.GetBytes("CommittedBad.cs`0"))

    $result10d = Invoke-Preflight -RepoPath $repo10d -Arguments @('-Fix', '-PathList', $pathListPath)
    Write-TestResult 'PathListRecovery_ExitCode0' ($result10d.ExitCode -eq 0) "Expected exit code 0 after path-list recovery, got $($result10d.ExitCode). Output: $($result10d.Output)"

    $fixedContent = Get-Content -Path $filePath -Raw
    Write-TestResult 'PathListRecovery_WorktreeUpdated' ($fixedContent -match "Copyright \(c\) $currentYear wallstop") "Expected worktree header year $currentYear"

    Push-Location $repo10d
    try {
        $dirty = git status --short -- CommittedBad.cs
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'PathListRecovery_DirtyForRecommit' (($dirty -join "`n") -match 'CommittedBad\.cs') 'Expected recovered file to be dirty so the bad pushed commit can be amended/recommitted'
}
finally {
    Remove-Item -Path $repo10d -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f: EOL drift should be auto-fixed and re-staged
Write-Host "`nTest group: EOL auto-fix" -ForegroundColor Magenta
$repo10e = New-TestRepo -ConfigurePushDefaults
try {
    Add-FakeOxfmtPackage -RepoPath $repo10e
    $packagePath = Join-Path $repo10e 'package.json'
    [System.IO.File]::WriteAllBytes(
        $packagePath,
        [System.Text.UTF8Encoding]::new($false).GetBytes("{`r`n  `"name`": `"fixture`"`r`n}`r`n")
    )

    Push-Location $repo10e
    try {
        git add package.json
    }
    finally {
        Pop-Location
    }

    $result10e = Invoke-Preflight -RepoPath $repo10e -Arguments @('-Fix', '-Paths', 'package.json')
    Write-TestResult 'EolFix_ExitCode0' ($result10e.ExitCode -eq 0) "Expected exit code 0 after EOL fix, got $($result10e.ExitCode). Output: $($result10e.Output)"

    $fixedText = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($packagePath))
    Write-TestResult 'EolFix_WorktreeUsesLf' (-not $fixedText.Contains("`r`n")) 'Expected package.json to be normalized to LF in worktree'

    Push-Location $repo10e
    try {
        $stagedText = git show ':package.json' | Out-String
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'EolFix_StagedBlobUsesLf' (-not $stagedText.Contains("`r`n")) 'Expected staged package.json blob to be normalized to LF'
}
finally {
    Remove-Item -Path $repo10e -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 10f: cspell.json config drift should be auto-fixed and re-staged
Write-Host "`nTest group: cspell config auto-fix" -ForegroundColor Magenta
$repo10f = New-TestRepo -ConfigurePushDefaults
try {
    Add-FakeOxfmtPackage -RepoPath $repo10f
    $cspellPath = Join-Path $repo10f 'cspell.json'
    Set-Content -Path $cspellPath -Value @'
{
  "caseSensitive": false,
  "words": [
    "Wallstop",
    "wallstop"
  ],
  "dictionaryDefinitions": []
}
'@ -Encoding UTF8

    Push-Location $repo10f
    try {
        git add cspell.json
    }
    finally {
        Pop-Location
    }

    $result10f = Invoke-Preflight -RepoPath $repo10f -Arguments @('-Fix', '-Paths', 'cspell.json')
    Write-TestResult 'CspellConfigFix_ExitCode0' ($result10f.ExitCode -eq 0) "Expected exit code 0 after cspell config fix, got $($result10f.ExitCode). Output: $($result10f.Output)"

    $fixedConfig = Get-Content -Path $cspellPath -Raw | ConvertFrom-Json
    Write-TestResult 'CspellConfigFix_WorktreeDeduped' (@($fixedConfig.words).Count -eq 1) 'Expected cspell.json duplicate word to be removed in worktree'

    Push-Location $repo10f
    try {
        $stagedConfig = (git show ':cspell.json' | Out-String) | ConvertFrom-Json
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'CspellConfigFix_StagedDeduped' (@($stagedConfig.words).Count -eq 1) 'Expected cspell.json duplicate word to be removed in staged blob'
}
finally {
    Remove-Item -Path $repo10f -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 11: Missing push.autoSetupRemote should fail preflight
Write-Host "`nTest group: git push config detection" -ForegroundColor Magenta
$repo11 = New-TestRepo
try {
    $result11 = Invoke-Preflight -RepoPath $repo11 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'PushConfigMissing_ExitCode1' ($result11.ExitCode -eq 1) "Expected exit code 1 when push.autoSetupRemote unset, got $($result11.ExitCode). Output: $($result11.Output)"
    Write-TestResult 'PushConfigMissing_ErrorMessage' ($result11.Output -match 'Git push defaults are not configured') 'Expected push config error message'
    Write-TestResult 'PushConfigMissing_RemediationHint' ($result11.Output -match 'npm run agent:preflight:fix') 'Expected remediation hint referencing agent:preflight:fix'
}
finally {
    Remove-Item -Path $repo11 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 12: -Fix mode should restore push config and re-run green
Write-Host "`nTest group: git push config auto-fix" -ForegroundColor Magenta
$repo12 = New-TestRepo
try {
    $result12 = Invoke-Preflight -RepoPath $repo12 -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'PushConfigFix_ExitCode0' ($result12.ExitCode -eq 0) "Expected exit code 0 after -Fix, got $($result12.ExitCode). Output: $($result12.Output)"

    Push-Location $repo12
    try {
        $autoSetup = ([string](git config --local --get push.autoSetupRemote 2>$null)).Trim()
        $pushDefault = ([string](git config --local --get push.default 2>$null)).Trim()
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'PushConfigFix_AutoSetupRemote' ($autoSetup -eq 'true') "Expected push.autoSetupRemote=true after -Fix, got '$autoSetup'"
    Write-TestResult 'PushConfigFix_PushDefault' ($pushDefault -eq 'simple') "Expected push.default=simple after -Fix, got '$pushDefault'"

    $result12b = Invoke-Preflight -RepoPath $repo12 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'PushConfigFix_RerunGreen' ($result12b.ExitCode -eq 0) "Expected rerun to be green, got $($result12b.ExitCode). Output: $($result12b.Output)"
}
finally {
    Remove-Item -Path $repo12 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 13: pre-push.txt at repo root should fail and -Fix removes it (gitignored)
Write-Host "`nTest group: stray pre-push.txt detection" -ForegroundColor Magenta
$repo13 = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('pre-push.txt*')
try {
    $hooksDir = Join-Path $repo13 '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $repo13 'pre-push.txt') -Value 'fatal: ... no upstream branch' -Encoding UTF8

    $result13 = Invoke-Preflight -RepoPath $repo13 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayPrePushTxt_ExitCode1' ($result13.ExitCode -eq 1) "Expected exit code 1 when pre-push.txt exists, got $($result13.ExitCode). Output: $($result13.Output)"
    Write-TestResult 'StrayPrePushTxt_ErrorMessage' ($result13.Output -match 'Stray git-hook artifact file') 'Expected stray artifact error message'
    Write-TestResult 'StrayPrePushTxt_ListsPath' ($result13.Output -match 'pre-push\.txt') 'Expected pre-push.txt path in output'

    $result13fix = Invoke-Preflight -RepoPath $repo13 -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayPrePushTxtFix_ExitCode0' ($result13fix.ExitCode -eq 0) "Expected exit code 0 after -Fix, got $($result13fix.ExitCode). Output: $($result13fix.Output)"
    Write-TestResult 'StrayPrePushTxtFix_FileDeleted' (-not (Test-Path (Join-Path $repo13 'pre-push.txt'))) 'Expected pre-push.txt to be deleted by -Fix'
}
finally {
    Remove-Item -Path $repo13 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 14: .githooks/pre-merge-commit.tmp should fail and -Fix removes it (gitignored)
Write-Host "`nTest group: stray hook tmp artifact detection" -ForegroundColor Magenta
$repo14 = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('*.tmp')
try {
    $hooksDir = Join-Path $repo14 '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-merge-commit') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $hooksDir 'pre-merge-commit.tmp') -Value 'temp output' -Encoding UTF8

    $result14 = Invoke-Preflight -RepoPath $repo14 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayHookTmp_ExitCode1' ($result14.ExitCode -eq 1) "Expected exit code 1 when hook .tmp exists, got $($result14.ExitCode). Output: $($result14.Output)"
    Write-TestResult 'StrayHookTmp_ListsPath' ($result14.Output -match 'pre-merge-commit\.tmp') 'Expected .githooks/pre-merge-commit.tmp in output'

    $result14fix = Invoke-Preflight -RepoPath $repo14 -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayHookTmpFix_ExitCode0' ($result14fix.ExitCode -eq 0) "Expected exit code 0 after -Fix, got $($result14fix.ExitCode). Output: $($result14fix.Output)"
    Write-TestResult 'StrayHookTmpFix_FileDeleted' (-not (Test-Path (Join-Path $hooksDir 'pre-merge-commit.tmp'))) 'Expected pre-merge-commit.tmp to be deleted by -Fix'
}
finally {
    Remove-Item -Path $repo14 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 14b: .githooks/pre-push.txt should fail and -Fix removes it (gitignored)
Write-Host "`nTest group: stray hook txt artifact detection" -ForegroundColor Magenta
$repo14b = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('.githooks/*.txt')
try {
    $hooksDir = Join-Path $repo14b '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $hooksDir 'pre-push.txt') -Value 'redirected output' -Encoding UTF8

    $result14b = Invoke-Preflight -RepoPath $repo14b -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayHookTxt_ExitCode1' ($result14b.ExitCode -eq 1) "Expected exit code 1 when hook .txt exists, got $($result14b.ExitCode). Output: $($result14b.Output)"
    Write-TestResult 'StrayHookTxt_ListsPath' ($result14b.Output -match 'pre-push\.txt') 'Expected .githooks/pre-push.txt in output'

    $result14bFix = Invoke-Preflight -RepoPath $repo14b -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'StrayHookTxtFix_ExitCode0' ($result14bFix.ExitCode -eq 0) "Expected exit code 0 after -Fix, got $($result14bFix.ExitCode). Output: $($result14bFix.Output)"
    Write-TestResult 'StrayHookTxtFix_FileDeleted' (-not (Test-Path (Join-Path $hooksDir 'pre-push.txt'))) 'Expected pre-push.txt to be deleted by -Fix'
}
finally {
    Remove-Item -Path $repo14b -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 14c: .githooks/notes.txt should not be treated as an artifact when notes is not a hook name
Write-Host "`nTest group: non-hook .githooks artifact pattern safety" -ForegroundColor Magenta
$repo14c = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('.githooks/*.txt')
try {
    $hooksDir = Join-Path $repo14c '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $hooksDir 'notes.txt') -Value 'local note' -Encoding UTF8

    $result14c = Invoke-Preflight -RepoPath $repo14c -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'NonHookGithooksTxt_ExitCode0' ($result14c.ExitCode -eq 0) "Expected exit code 0 when ignored .githooks/notes.txt is not hook-named, got $($result14c.ExitCode). Output: $($result14c.Output)"
    Write-TestResult 'NonHookGithooksTxt_Preserved' (Test-Path (Join-Path $hooksDir 'notes.txt')) 'Expected .githooks/notes.txt to be preserved'
}
finally {
    Remove-Item -Path $repo14c -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 15: Generalized discovery - a custom hook file drives detection of <name>.txt
Write-Host "`nTest group: generalized stray artifact discovery" -ForegroundColor Magenta
$repo15 = New-TestRepo -ConfigurePushDefaults
try {
    $hooksDir = Join-Path $repo15 '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'post-checkout') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $repo15 'post-checkout.txt') -Value 'redirected output' -Encoding UTF8

    $result15 = Invoke-Preflight -RepoPath $repo15 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'GeneralizedDiscovery_ExitCode1' ($result15.ExitCode -eq 1) "Expected exit code 1 when post-checkout.txt exists, got $($result15.ExitCode). Output: $($result15.Output)"
    Write-TestResult 'GeneralizedDiscovery_CatchesNewHook' ($result15.Output -match 'post-checkout\.txt') 'Expected discovery to catch artifact derived from custom hook name'
}
finally {
    Remove-Item -Path $repo15 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 16: -Fix must NOT delete stray-pattern files that are not gitignored
Write-Host "`nTest group: gitignore-safety gate on auto-deletion" -ForegroundColor Magenta
# Deliberately construct a repo WITHOUT a .gitignore entry for pre-push.txt.
# The file still matches the error-log pattern, so it must be reported as a
# failure — but -Fix must refuse to delete it (safety).
$repo16 = New-TestRepo -ConfigurePushDefaults
try {
    $hooksDir = Join-Path $repo16 '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    $strayPath = Join-Path $repo16 'pre-push.txt'
    Set-Content -Path $strayPath -Value 'intentional user note; not gitignored' -Encoding UTF8

    # Sanity: confirm the file is NOT gitignored in this test repo.
    Push-Location $repo16
    try {
        & git check-ignore -q -- 'pre-push.txt' 2>$null | Out-Null
        $preCheckExit = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'GitignoreSafety_PreconditionNotIgnored' ($preCheckExit -eq 1) "Expected pre-push.txt to be NOT gitignored in test repo (git check-ignore exit 1), got $preCheckExit"

    # Check-only mode: must fail with differentiated messaging.
    $result16 = Invoke-Preflight -RepoPath $repo16 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'GitignoreSafety_CheckExitCode1' ($result16.ExitCode -eq 1) "Expected exit code 1 when stray pre-push.txt is not gitignored, got $($result16.ExitCode). Output: $($result16.Output)"
    Write-TestResult 'GitignoreSafety_CheckListsPath' ($result16.Output -match 'pre-push\.txt') 'Expected pre-push.txt in check-only output'
    Write-TestResult 'GitignoreSafety_CheckDifferentiates' ($result16.Output -match 'NOT gitignored') 'Expected check-only output to surface the "NOT gitignored" category'
    Write-TestResult 'GitignoreSafety_CheckFileStillExists' (Test-Path -LiteralPath $strayPath) 'Expected pre-push.txt to still exist after check-only run'

    # -Fix mode: must NOT delete and MUST still fail.
    $result16fix = Invoke-Preflight -RepoPath $repo16 -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'GitignoreSafety_FixExitCode1' ($result16fix.ExitCode -eq 1) "Expected -Fix exit code 1 (refused delete counts as failure), got $($result16fix.ExitCode). Output: $($result16fix.Output)"
    Write-TestResult 'GitignoreSafety_FixDidNotDelete' (Test-Path -LiteralPath $strayPath) 'Expected pre-push.txt to NOT be deleted under -Fix when not gitignored'
    Write-TestResult 'GitignoreSafety_FixMentionsGitignore' ($result16fix.Output -match 'gitignore') 'Expected -Fix output to reference gitignore safety/remediation'
}
finally {
    Remove-Item -Path $repo16 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 16b: -Fix must not delete root hook-shaped logs just because a broad
# global ignore pattern such as *.log matches them. Root auto-recovery is scoped
# to explicit hook redirection extensions (.txt/.out/.err); .log/.tmp recovery
# is only automatic under .githooks/<hook>.*.
Write-Host "`nTest group: root hook-shaped log safety" -ForegroundColor Magenta
$repo16b = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('*.log')
try {
    $hooksDir = Join-Path $repo16b '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-commit') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    $rootCommitLog = Join-Path $repo16b 'pre-commit.log'
    $rootPushLog = Join-Path $repo16b 'pre-push.log'
    Set-Content -Path $rootCommitLog -Value 'local diagnostic log' -Encoding UTF8
    Set-Content -Path $rootPushLog -Value 'local diagnostic log' -Encoding UTF8

    $result16b = Invoke-Preflight -RepoPath $repo16b -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'RootHookLogSafety_FixExitCode0' ($result16b.ExitCode -eq 0) "Expected -Fix exit 0 when only root hook-shaped logs exist, got $($result16b.ExitCode). Output: $($result16b.Output)"
    Write-TestResult 'RootHookLogSafety_PreservedCommitLog' (Test-Path -LiteralPath $rootCommitLog) 'Expected root pre-commit.log to be preserved under broad *.log ignore'
    Write-TestResult 'RootHookLogSafety_PreservedPushLog' (Test-Path -LiteralPath $rootPushLog) 'Expected root pre-push.log to be preserved under broad *.log ignore'
}
finally {
    Remove-Item -Path $repo16b -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 17: git check-ignore path-normalization (gitignored strays are correctly
# classified even when the stray artifact file lives in a directory whose name
# case mismatches the gitignore pattern on case-insensitive filesystems, AND
# when agent-preflight has to pass ABSOLUTE paths through to git check-ignore).
# Before the fix, absolute Windows-style paths could be silently misclassified
# as "not gitignored" — causing auto-delete to refuse a file the user wanted
# cleaned up. The helper `ConvertTo-GitRelativePosixPath` normalizes once per
# input path before hand-off.
Write-Host "`nTest group: git check-ignore path normalization" -ForegroundColor Magenta
$repo17 = New-TestRepo -ConfigurePushDefaults -GitIgnorePatterns @('.githooks/pre-commit.log', '.githooks/pre-push.log')
try {
    $hooksDir = Join-Path $repo17 '.githooks'
    New-Item -ItemType Directory -Path $hooksDir -Force | Out-Null
    Set-Content -Path (Join-Path $hooksDir 'pre-commit') -Value '#!/usr/bin/env bash' -Encoding UTF8
    Set-Content -Path (Join-Path $hooksDir 'pre-push') -Value '#!/usr/bin/env bash' -Encoding UTF8
    # Create stray artifacts matching the gitignore pattern. agent-preflight
    # must detect them, classify them as gitignored, and (with -Fix) delete
    # them. Without the path-normalization fix, git check-ignore could miss
    # them when called with absolute paths on Windows.
    $strayCommit = Join-Path $hooksDir 'pre-commit.log'
    $strayPush = Join-Path $hooksDir 'pre-push.log'
    Set-Content -Path $strayCommit -Value 'stale log' -Encoding UTF8
    Set-Content -Path $strayPush -Value 'stale log' -Encoding UTF8

    # Check-only: both files listed, both marked as gitignored.
    $result17 = Invoke-Preflight -RepoPath $repo17 -Arguments @('-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'PathNormalize_CheckExitCode1' ($result17.ExitCode -eq 1) "Expected exit 1 when gitignored strays exist, got $($result17.ExitCode). Output: $($result17.Output)"
    Write-TestResult 'PathNormalize_CheckListsCommit' ($result17.Output -match 'pre-commit\.log') 'Expected pre-commit.log in check-only output'
    Write-TestResult 'PathNormalize_CheckListsPush' ($result17.Output -match 'pre-push\.log') 'Expected pre-push.log in check-only output'
    # Crucial regression: the output must classify the strays as "gitignored"
    # (safe to auto-delete) rather than "NOT gitignored" (refuse to delete).
    # This is the exact bit that the path-normalization fix ensures.
    Write-TestResult 'PathNormalize_CheckClassifiedAsIgnored' ($result17.Output -match 'safe to auto-delete') 'Expected check-only output to classify strays as "gitignored (safe to auto-delete)"'
    Write-TestResult 'PathNormalize_CheckNotMisclassified' (-not ($result17.Output -match 'NOT gitignored')) 'Expected check-only output to NOT misclassify gitignored strays as "NOT gitignored"'

    # -Fix: both files deleted, run succeeds.
    $result17fix = Invoke-Preflight -RepoPath $repo17 -Arguments @('-Fix', '-Paths', 'nonexistent/should-not-match')
    Write-TestResult 'PathNormalize_FixExitCode0' ($result17fix.ExitCode -eq 0) "Expected -Fix exit 0 after cleaning gitignored strays, got $($result17fix.ExitCode). Output: $($result17fix.Output)"
    Write-TestResult 'PathNormalize_FixDeletedCommitLog' (-not (Test-Path -LiteralPath $strayCommit)) 'Expected pre-commit.log to be deleted by -Fix when gitignored'
    Write-TestResult 'PathNormalize_FixDeletedPushLog' (-not (Test-Path -LiteralPath $strayPush)) 'Expected pre-push.log to be deleted by -Fix when gitignored'
}
finally {
    Remove-Item -Path $repo17 -Recurse -Force -ErrorAction SilentlyContinue
}

# Test 18: Set-RepoGitPushDefaults dot-source contract. agent-preflight and
# install-hooks rely on dot-sourcing git-push-defaults-helpers.ps1 and calling
# Set-RepoGitPushDefaults directly — rather than spawning a pwsh subprocess.
# This test verifies the helper's contract in isolation:
#   - Succeeds on a fresh repo.
#   - Persists push.autoSetupRemote=true and push.default=simple.
#   - Is idempotent (second call is a no-op that still reports Success=$true).
#   - Returns a result hashtable with Success / Errors / Values fields.
Write-Host "`nTest group: Set-RepoGitPushDefaults dot-source" -ForegroundColor Magenta
$repo18 = New-TestRepo  # Intentionally NOT -ConfigurePushDefaults — we want
                        # the helper to actually apply the config.
$probeFixture = $null
$probeSentinelsOwned = $false
try {
    $helperScript = Join-Path (Join-Path $repo18 'scripts') 'git-push-defaults-helpers.ps1'
    Write-TestResult 'DotSource_HelperExists' (Test-Path -LiteralPath $helperScript) "Expected helper at $helperScript"

    # A fresh runspace isolates the loaded functions while retaining native git.
    # The separate configure-git-defaults cases retain the real CLI boundary.
    $parentLocation = (Get-Location).Path
    $parentExit = $LASTEXITCODE
    $inheritedEnvironment = @{}
    foreach ($name in @('PATH', 'GIT_CONFIG_GLOBAL', 'GIT_CONFIG_SYSTEM', 'GIT_CONFIG_NOSYSTEM')) {
        $inheritedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    }
    if (Get-Variable PushDefaultsProbeState -Scope Global -ErrorAction SilentlyContinue) { throw 'Probe sentinel already exists' }
    if (Get-Command PushDefaultsProbeParent -CommandType Function -ErrorAction SilentlyContinue) { throw 'Probe function sentinel already exists' }
    $probeSentinelsOwned = $true
    $global:PushDefaultsProbeState = 'parent'
    function global:PushDefaultsProbeParent { 'parent' }
    $probe = @"
param([hashtable]`$ExpectedEnvironment)
Set-StrictMode -Version Latest
`$ErrorActionPreference = 'Stop'
if (Get-Variable PushDefaultsProbeState -Scope Global -ErrorAction SilentlyContinue) { exit 5 }
if (Get-Command PushDefaultsProbeParent -CommandType Function -ErrorAction SilentlyContinue) { exit 5 }
`$global:PushDefaultsProbeState = 'child'
function global:PushDefaultsProbeParent { 'child' }
if (`$PSScriptRoot -cne '$($repo18 -replace "'", "''")' -or (Get-Location).Path -cne '$($repo18 -replace "'", "''")') { exit 6 }
if ((Get-Command git).CommandType -ne 'Application') { exit 7 }
foreach (`$name in `$ExpectedEnvironment.Keys) {
    if ([Environment]::GetEnvironmentVariable(`$name) -cne `$ExpectedEnvironment[`$name]) { exit 8 }
}
Write-Host 'ISOLATION-OK'
. '$($helperScript -replace "'", "''")'
`$result = Set-RepoGitPushDefaults -RepoRoot '$($repo18 -replace "'", "''")'
if (-not `$result.Success) {
    Write-Host "FAIL: Success=`$(`$result.Success); Errors=`$(`$result.Errors -join '; ')"
    exit 1
}
# Verify persisted config values.
Push-Location '$($repo18 -replace "'", "''")'
try {
    `$actualAuto = (& git config --local --get push.autoSetupRemote 2>`$null).Trim()
    `$actualDefault = (& git config --local --get push.default 2>`$null).Trim()
    if (`$actualAuto -ne 'true') { Write-Host "FAIL: push.autoSetupRemote=`$actualAuto"; exit 2 }
    if (`$actualDefault -ne 'simple') { Write-Host "FAIL: push.default=`$actualDefault"; exit 3 }
} finally { Pop-Location }
# Idempotent second call.
`$result2 = Set-RepoGitPushDefaults -RepoRoot '$($repo18 -replace "'", "''")'
if (-not `$result2.Success) { Write-Host "FAIL-IDEMPOTENT: Errors=`$(`$result2.Errors -join '; ')"; exit 4 }
Write-Host "OK"
exit 0
"@

    $probeFile = Join-Path $repo18 'probe-set-git-push-defaults.ps1'
    Set-Content -Path $probeFile -Value $probe -Encoding UTF8
    $probeFixture = Start-IsolatedFixture -ScriptPath $probeFile -WorkingDirectory $repo18 -Parameters @{ ExpectedEnvironment = $inheritedEnvironment }
    $probeResult = Complete-IsolatedFixture -Fixture $probeFixture
    $probeExit = $probeResult.ExitCode
    $probeJoined = $probeResult.Output
    Write-TestResult 'DotSource_Succeeded' ($probeExit -eq 0) "Expected exit 0 from probe; got $probeExit. Output: $probeJoined"
    Write-TestResult 'DotSource_ReportsOK' ($probeJoined -match '^OK$|\nOK$|\nOK\r?$|^OK\r?$') "Expected probe to print 'OK' on success. Output: $probeJoined"
    Write-TestResult 'DotSource.FreshFunctionsGlobalsPathsAndNativeGitEnvironment' ($probeExit -eq 0 -and $probeJoined.Contains('ISOLATION-OK')) 'Expected fresh function/global state, exact script/location and inherited environment with native git'
    Write-TestResult 'DotSource.ParentFunctionAndGlobalPreserved' ($global:PushDefaultsProbeState -ceq 'parent' -and (PushDefaultsProbeParent) -ceq 'parent' -and -not (Get-Command Set-RepoGitPushDefaults -CommandType Function -ErrorAction SilentlyContinue)) 'Expected probe functions and globals to remain isolated'
    Write-TestResult 'DotSource.ParentLocationAndExitPreserved' ((Get-Location).Path -ceq $parentLocation -and $LASTEXITCODE -eq $parentExit) 'Expected parent location and native status unchanged'
    $environmentPreserved = $true
    foreach ($name in $inheritedEnvironment.Keys) {
        if ([Environment]::GetEnvironmentVariable($name) -cne $inheritedEnvironment[$name]) { $environmentPreserved = $false }
    }
    Write-TestResult 'DotSource.ParentEnvironmentPreserved' $environmentPreserved 'Expected shared process environment to remain unchanged'
    Write-TestResult 'DotSource.FixtureDisposedAndClosed' ($probeFixture.Disposed -and $probeFixture.Runspace.RunspaceStateInfo.State -eq 'Closed') 'Expected completed fixture disposal'
    Test-IsolatedFixtureHarness
}
finally {
    try {
        if ($null -ne $probeFixture) { Stop-IsolatedFixture -Fixture $probeFixture }
    }
    finally {
        if ($probeSentinelsOwned) {
            Remove-Variable PushDefaultsProbeState -Scope Global -ErrorAction SilentlyContinue
            Remove-Item Function:\PushDefaultsProbeParent -ErrorAction SilentlyContinue
        }
        Remove-Item -Path $repo18 -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-TestResult 'DotSource.OwnedSentinelsRemoved' (-not (Get-Variable PushDefaultsProbeState -Scope Global -ErrorAction SilentlyContinue) -and -not (Get-Command PushDefaultsProbeParent -CommandType Function -ErrorAction SilentlyContinue)) 'Expected owned global variable and function cleanup before later cases'

# Test 19: configure-git-defaults.ps1 CLI exit-code contract. The helper-based
# tests above cover the in-process dot-source path; this test exercises the
# script as an actual subprocess the way an end user (or install-hooks wrapper)
# invokes it. Guards:
#   - Exit 0 on a fresh git repo.
#   - Stdout shows push.autoSetupRemote=true and push.default=simple.
#   - Exit non-zero when the RepoRoot is not a git work tree (so the helper's
#     defensive branches surface a real failure signal, not a silent success).
Write-Host "`nTest group: configure-git-defaults.ps1 CLI contract" -ForegroundColor Magenta
$repo19 = New-TestRepo  # Intentionally NOT -ConfigurePushDefaults — the CLI
                        # must apply the config itself.
$nonRepo19 = Join-Path ([System.IO.Path]::GetTempPath()) "configure-git-defaults-notgit-$([System.Guid]::NewGuid().ToString('N').Substring(0,8))"
try {
    # --- Cli_SuccessExitCodeZero / OutputContains* ---
    $configureScript = Join-Path (Join-Path $repo19 'scripts') 'configure-git-defaults.ps1'
    Write-TestResult 'Cli_ConfigureScriptExists' (Test-Path -LiteralPath $configureScript) "Expected configure-git-defaults.ps1 at $configureScript"

    $cliOutput = & pwsh -NoProfile -File $configureScript -RepoRoot $repo19 2>&1
    $cliExit = $LASTEXITCODE
    $cliJoined = ($cliOutput -join "`n")
    Write-TestResult 'Cli_SuccessExitCodeZero' ($cliExit -eq 0) "Expected exit 0 from configure-git-defaults.ps1 against a fresh repo; got $cliExit. Output: $cliJoined"
    Write-TestResult 'Cli_OutputContainsAutoSetupRemote' ($cliJoined -match 'push\.autoSetupRemote\s*=\s*true') "Expected stdout to report push.autoSetupRemote=true. Output: $cliJoined"
    Write-TestResult 'Cli_OutputContainsPushDefault' ($cliJoined -match 'push\.default\s*=\s*simple') "Expected stdout to report push.default=simple. Output: $cliJoined"

    # --- Cli_PersistsConfigValues ---
    # Defense-in-depth: after the subprocess returned, the local git config
    # must reflect the persisted values (not just that the subprocess printed
    # them).
    Push-Location $repo19
    try {
        $actualAuto = ([string](& git config --local --get push.autoSetupRemote 2>$null)).Trim()
        $actualDefault = ([string](& git config --local --get push.default 2>$null)).Trim()
    }
    finally {
        Pop-Location
    }
    Write-TestResult 'Cli_PersistsAutoSetupRemote' ($actualAuto -eq 'true') "Expected push.autoSetupRemote='true' after subprocess; got '$actualAuto'."
    Write-TestResult 'Cli_PersistsPushDefault' ($actualDefault -eq 'simple') "Expected push.default='simple' after subprocess; got '$actualDefault'."

    # --- Cli_NonGitDirFailsNonZero ---
    # When the directory isn't a git work tree, the helper's defensive
    # branch returns Success=$false and the CLI wrapper must surface that
    # as a non-zero exit code.
    New-Item -ItemType Directory -Path $nonRepo19 -Force | Out-Null
    $cliOutput2 = & pwsh -NoProfile -File $configureScript -RepoRoot $nonRepo19 2>&1
    $cliExit2 = $LASTEXITCODE
    $cliJoined2 = ($cliOutput2 -join "`n")
    Write-TestResult 'Cli_NonGitDirFailsNonZero' ($cliExit2 -ne 0) "Expected non-zero exit when RepoRoot is not a git work tree; got $cliExit2. Output: $cliJoined2"
    Write-TestResult 'Cli_NonGitDirErrorsMentionNotGit' ($cliJoined2 -match 'Not a git repository') "Expected stderr/stdout to include 'Not a git repository' diagnostic. Output: $cliJoined2"
}
finally {
    Remove-Item -Path $repo19 -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -Path $nonRepo19 -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "`nTest group: Staged C# companion deletions" -ForegroundColor Magenta
foreach ($renameCompanion in @($false, $true)) {
    foreach ($deleteSource in @($false, $true)) {
        foreach ($unrelatedChange in @($false, $true)) {
            $deletionRepo = New-TestRepo -ConfigurePushDefaults
            try {
                $runtimeDirectory = Join-Path $deletionRepo 'Runtime'
                New-Item -ItemType Directory -Path $runtimeDirectory -Force | Out-Null
                Set-Content -LiteralPath (Join-Path $runtimeDirectory 'Example.cs') -Value 'class Example {}'
                [System.IO.File]::WriteAllText((Join-Path $runtimeDirectory 'Example.cs.meta'), "fileFormatVersion: 2`r`nguid: 0123456789abcdef0123456789abcdef`r`nMonoImporter:`r`n  executionOrder: 0`r`n")
                & git -C $deletionRepo add -- Runtime
                & git -C $deletionRepo -c user.email=test@example.com -c user.name=test commit -q -m 'Add source and companion'
                if ($LASTEXITCODE -ne 0) { throw 'Could not commit deletion regression fixture' }
                if ($renameCompanion) {
                    & git -C $deletionRepo config diff.renames true
                    & git -C $deletionRepo mv -- Runtime/Example.cs.meta Runtime/Relocated.cs.meta
                }
                else { & git -C $deletionRepo rm -q -- Runtime/Example.cs.meta }
                if ($deleteSource) { & git -C $deletionRepo rm -q -- Runtime/Example.cs }
                if ($unrelatedChange) { Set-Content -LiteralPath (Join-Path $deletionRepo 'unrelated.txt') -Value 'changed' }
                if ($renameCompanion) {
                    $renameStatus = & git -C $deletionRepo diff --cached --name-status
                    Write-TestResult 'MetadataDeletion_GitDetectsRename' (($renameStatus -join "`n") -match '(?m)^R100\s+Runtime/Example.cs.meta\s+Runtime/Relocated.cs.meta$') ($renameStatus -join "`n")
                }
                $beforeIndex = [System.IO.File]::ReadAllBytes((Join-Path $deletionRepo '.git/index'))
                $result = Invoke-Preflight -RepoPath $deletionRepo
                $label = "MetadataDeletion_Renamed$renameCompanion`_SourceDeleted$deleteSource`_OtherChange$unrelatedChange"
                $expected = if ($deleteSource) { 0 } else { 1 }
                Write-TestResult "$label`_Exit" ($result.ExitCode -eq $expected) $result.Output
                if (-not $deleteSource) {
                    Write-TestResult "$label`_Path" ($result.Output -match 'UNH007' -and $result.Output -match 'Example.cs.meta') $result.Output
                }
                Write-TestResult "$label`_Index" (Test-ByteArrayEqual -Expected $beforeIndex -Actual ([System.IO.File]::ReadAllBytes((Join-Path $deletionRepo '.git/index')))) 'Check mode must preserve the index'
            }
            finally {
                Remove-Item -LiteralPath $deletionRepo -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

Write-Host "`nTest group: Explicit selections follow metadata renames" -ForegroundColor Magenta
$renameSelections = @(
    @{ Name = 'Destination'; Selection = 'Metadata'; DeleteSource = $false; Suffix = '' },
    @{ Name = 'SourceDeleted'; Selection = 'Metadata'; DeleteSource = $true; Suffix = '' },
    @{ Name = 'Owner'; Selection = 'Owner'; DeleteSource = $false; Suffix = '' },
    @{ Name = 'OwnerSourceDeleted'; Selection = 'Owner'; DeleteSource = $true; Suffix = '' },
    @{ Name = 'Unrelated'; Selection = 'Unrelated'; DeleteSource = $false; Suffix = '' },
    @{ Name = 'SpacesUnicode'; Selection = 'Metadata'; DeleteSource = $false; Suffix = ' café with spaces' },
    @{ Name = 'RenameConfigDisabled'; Selection = 'Metadata'; DeleteSource = $false; Suffix = ''; DisableRenameDetection = $true },
    @{ Name = 'ModifiedDestination'; Selection = 'Metadata'; DeleteSource = $false; Suffix = ''; ModifyDestination = $true }
)
if (-not $IsWindows) { $renameSelections += @{ Name = 'NewlineTab'; Selection = 'Metadata'; DeleteSource = $false; Suffix = " line`nwith`ttab" } }
foreach ($scenario in $renameSelections) {
    $renameRepo = New-TestRepo -ConfigurePushDefaults
    try {
        $runtimeDirectory = Join-Path $renameRepo 'Runtime'
        New-Item -ItemType Directory -Path $runtimeDirectory -Force | Out-Null
        $source = 'Runtime/Example' + $scenario.Suffix + '.cs'
        $destination = 'Runtime/Relocated' + $scenario.Suffix + '.cs.meta'
        [IO.File]::WriteAllText((Join-Path $renameRepo $source), "class Example {}`r`n")
        [IO.File]::WriteAllText((Join-Path $renameRepo "$source.meta"), "fileFormatVersion: 2`r`nguid: 0123456789abcdef0123456789abcdef`r`nMonoImporter:`r`n  executionOrder: 0`r`n")
        [IO.File]::WriteAllText((Join-Path $renameRepo 'Runtime.meta'), "fileFormatVersion: 2`r`nguid: fedcba9876543210fedcba9876543210`r`nfolderAsset: yes`r`nDefaultImporter:`r`n  externalObjects: {}`r`n  userData:`r`n  assetBundleName:`r`n  assetBundleVariant:`r`n")
        [IO.File]::WriteAllText((Join-Path $renameRepo 'selection.txt'), "unrelated`r`n")
        & git -C $renameRepo add -- Runtime Runtime.meta selection.txt
        & git -C $renameRepo -c user.email=test@example.com -c user.name=test commit -q -m 'Create scoped rename fixture'
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit scoped rename fixture' }
        $renameSetting = if ($scenario.ContainsKey('DisableRenameDetection')) { 'false' } else { 'true' }
        & git -C $renameRepo config diff.renames $renameSetting
        & git -C $renameRepo mv -- "$source.meta" $destination
        if ($LASTEXITCODE -ne 0) { throw 'Could not stage metadata rename' }
        if ($scenario.ContainsKey('ModifyDestination')) {
            $destinationPath = Join-Path $renameRepo $destination
            [IO.File]::WriteAllText($destinationPath, [IO.File]::ReadAllText($destinationPath).Replace('executionOrder: 0', 'executionOrder: 42'))
            & git -C $renameRepo add -- $destination
        }
        if ($scenario.DeleteSource) { & git -C $renameRepo rm -q -- $source }
        $selection = $destination
        if ($scenario.Selection -eq 'Owner') {
            $selection = $destination -replace '\.meta$', ''
            $year = [DateTime]::UtcNow.Year
            [IO.File]::WriteAllText((Join-Path $renameRepo $selection), "// MIT License - Copyright (c) $year wallstop`r`n// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE`r`n`r`nnamespace WallstopStudios.UnityHelpers.Probes`r`n{`r`n    internal sealed class Relocated {}`r`n}`r`n")
            & git -C $renameRepo add -- $selection
        }
        elseif ($scenario.Selection -eq 'Unrelated') { $selection = 'selection.txt' }
        $sourceBefore = if ($scenario.DeleteSource) { $null } else { [IO.File]::ReadAllBytes((Join-Path $renameRepo $source)) }
        $destinationBefore = [IO.File]::ReadAllBytes((Join-Path $renameRepo $destination))
        $unrelatedBefore = [IO.File]::ReadAllBytes((Join-Path $renameRepo 'selection.txt'))
        $indexBefore = [IO.File]::ReadAllBytes((Join-Path $renameRepo '.git/index'))
        $result = Invoke-Preflight -RepoPath $renameRepo -Arguments @('-Paths', $selection)
        $expected = if ($scenario.DeleteSource -or $scenario.Selection -eq 'Unrelated') { 0 } else { 1 }
        $label = "MetadataScopedRename_$($scenario.Name)"
        Write-TestResult "$label`_Exit" ($result.ExitCode -eq $expected) $result.Output
        $reportedCompanion = "$source.meta".Replace('%', '%25').Replace("`r", '%0D').Replace("`n", '%0A').Replace(',', '%2C').Replace(':', '%3A')
        if ($expected -eq 1) { Write-TestResult "$label`_Path" ($result.Output.Contains('UNH007') -and $result.Output.Contains($reportedCompanion)) $result.Output }
        Write-TestResult "$label`_Index" (Test-ByteArrayEqual $indexBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo '.git/index')))) 'Read-only rename validation changed the index'
        Write-TestResult "$label`_Destination" (Test-ByteArrayEqual $destinationBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo $destination)))) 'Read-only rename validation changed the destination'
        Write-TestResult "$label`_Unrelated" (Test-ByteArrayEqual $unrelatedBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo 'selection.txt')))) 'Read-only rename validation changed unrelated input'
        if (-not $scenario.DeleteSource) { Write-TestResult "$label`_Source" (Test-ByteArrayEqual $sourceBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo $source)))) 'Read-only rename validation changed the unselected source' }
        if ($scenario.Name -eq 'Destination') {
            $fixed = Invoke-Preflight -RepoPath $renameRepo -Arguments @('-Fix', '-Paths', $selection)
            Write-TestResult "$label`_FixExit" ($fixed.ExitCode -eq 1 -and $fixed.Output.Contains('UNH007')) $fixed.Output
            Write-TestResult "$label`_FixSource" (Test-ByteArrayEqual $sourceBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo $source)))) 'Rename validation widened formatter or write scope'
            Write-TestResult "$label`_FixCompanionAbsent" (-not (Test-Path -LiteralPath (Join-Path $renameRepo "$source.meta"))) 'Rename validation created an unselected companion'
            Write-TestResult "$label`_FixUnrelated" (Test-ByteArrayEqual $unrelatedBefore ([IO.File]::ReadAllBytes((Join-Path $renameRepo 'selection.txt')))) 'Rename validation wrote unrelated input'
        }
    }
    finally { Remove-Item -LiteralPath $renameRepo -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host "`nTest group: C# importer shapes, including metadata-only changes" -ForegroundColor Magenta
foreach ($scenario in @(
    @{ Name = 'Stub'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`n"; Expected = 1 },
    @{ Name = 'Valid'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n"; Expected = 0 },
    @{ Name = 'Customized'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: -42`n  userData: retained`n"; Expected = 0 },
    @{ Name = 'DuplicateGuid'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n"; Expected = 1 },
    @{ Name = 'MissingVersion'; Content = "guid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n"; Expected = 1 },
    @{ Name = 'MalformedGuid'; Content = "fileFormatVersion: 2`nguid: broken`nMonoImporter:`n  executionOrder: 0`n"; Expected = 1 },
    @{ Name = 'MalformedLaterEntry'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n  - invalid`n"; Expected = 1 },
    @{ Name = 'StagedStubRepairedWorktree'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n"; StagedContent = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`n"; Expected = 1 },
    @{ Name = 'DuplicateSetting'; Content = "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcdef`nMonoImporter:`n  executionOrder: 0`n  executionOrder: 100`n"; Expected = 1 }
)) {
    $shapeRepo = New-TestRepo -ConfigurePushDefaults
    try {
        $runtimeDirectory = Join-Path $shapeRepo 'Runtime'
        New-Item -ItemType Directory -Path $runtimeDirectory -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $runtimeDirectory 'Example.cs') -Value 'class Example {}'
        $companion = Join-Path $runtimeDirectory 'Example.cs.meta'
        if ($scenario.ContainsKey('StagedContent')) {
            [System.IO.File]::WriteAllText($companion, $scenario.StagedContent.Replace("`n", "`r`n"), [System.Text.UTF8Encoding]::new($false))
            & git -C $shapeRepo add -- Runtime/Example.cs.meta
            if ($LASTEXITCODE -ne 0) { throw 'Could not stage metadata regression fixture' }
        }
        [System.IO.File]::WriteAllText($companion, $scenario.Content.Replace("`n", "`r`n"), [System.Text.UTF8Encoding]::new($false))
        $beforeBytes = [System.IO.File]::ReadAllBytes($companion)
        $beforeIndex = [System.IO.File]::ReadAllBytes((Join-Path $shapeRepo '.git/index'))
        $shapeResult = Invoke-Preflight -RepoPath $shapeRepo -Arguments @('-Paths', 'Runtime/Example.cs.meta')
        Write-TestResult "MetadataShape_$($scenario.Name)_Exit" ($shapeResult.ExitCode -eq $scenario.Expected) $shapeResult.Output
        if ($scenario.Expected -ne 0) {
            Write-TestResult "MetadataShape_$($scenario.Name)_Path" ($shapeResult.Output -match 'UNH007' -and $shapeResult.Output -match 'Example.cs.meta') $shapeResult.Output
        }
        Write-TestResult "MetadataShape_$($scenario.Name)_Bytes" (Test-ByteArrayEqual -Expected $beforeBytes -Actual ([System.IO.File]::ReadAllBytes($companion))) 'Check mode must preserve metadata bytes'
        Write-TestResult "MetadataShape_$($scenario.Name)_Index" (Test-ByteArrayEqual -Expected $beforeIndex -Actual ([System.IO.File]::ReadAllBytes((Join-Path $shapeRepo '.git/index')))) 'Check mode must preserve the index'
    }
    finally {
        Remove-Item -LiteralPath $shapeRepo -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ''
Write-Host ('=' * 60)
Write-Host ("Tests passed: {0}" -f $script:TestsPassed) -ForegroundColor Green
Write-Host ("Tests failed: {0}" -f $script:TestsFailed) -ForegroundColor $(if ($script:TestsFailed -gt 0) { 'Red' } else { 'Green' })

if ($script:FailedTests.Count -gt 0) {
    Write-Host 'Failed tests:' -ForegroundColor Red
    foreach ($failed in $script:FailedTests) {
        Write-Host "  - $failed" -ForegroundColor Red
    }
}

exit $script:TestsFailed
