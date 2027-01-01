# PositionalBinding = $false so a stray value cannot be captured by a named parameter before
# the ValueFromRemainingArguments sibling sees it. With it on -- the default -- the sibling
# only works when every other parameter is a switch, which is an accident of this param list
# rather than a property of it (#556).
[CmdletBinding(PositionalBinding = $false)]
Param(
    [string[]]$Paths,
    [string]$PathList,
    [switch]$Fix,
    [switch]$AllowCriticalSkillSize,
    [switch]$VerboseOutput,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$AdditionalPaths
)

foreach ($argument in @($Paths) + @($AdditionalPaths) + @($PathList)) {
    if ($null -ne $argument -and $argument -match '^[-\u2013\u2014\u2015]') {
        [Console]::Error.WriteLine("[agent-preflight] Unsupported argument or ambiguous path '$argument'. Use -Paths or -PathList; prefix filenames starting with a hyphen with './' (or use an absolute path).")
        exit 2
    }
}
if ($null -ne $AdditionalPaths -and $AdditionalPaths.Count -gt 0 -and ($null -eq $Paths -or $Paths.Count -eq 0)) {
    [Console]::Error.WriteLine('[agent-preflight] Trailing paths require -Paths. Use -Paths <path> [additional paths] or -PathList <list file>.')
    exit 2
}

# cspell:ignore aniso dxf fnt hlsl iff

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'git-staging-helpers.ps1')
. (Join-Path $PSScriptRoot 'git-push-defaults-helpers.ps1')
. (Join-Path $PSScriptRoot 'git-path-helpers.ps1')
$script:PreflightWriteSafety = $null

function Write-Info($Message) {
    if ($VerboseOutput) {
        Write-Host "[agent-preflight] $Message" -ForegroundColor Cyan
    }
}

function Write-ErrorMsg($Message) {
    Write-Host "[agent-preflight] ERROR: $Message" -ForegroundColor Red
}

function Write-WarningMsg($Message) {
    Write-Host "[agent-preflight] WARNING: $Message" -ForegroundColor Yellow
}

function Invoke-GitPathList {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [AllowNull()][string[]]$PathScope = $null
    )

    if ($null -ne $PathScope) {
        if ($PathScope.Count -eq 0) { return @() }
        $Arguments += @('--') + @($PathScope | ForEach-Object { ":(literal)$_" })
    }

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = 'git'
    foreach ($argument in $Arguments) {
        [void]$startInfo.ArgumentList.Add($argument)
    }
    $startInfo.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.UseShellExecute = $false
    $startInfo.WorkingDirectory = $RepoRoot

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $process.WaitForExit()

        if ($process.ExitCode -ne 0) {
            $diagnostic = $stderr.Trim()
            $maximumDiagnosticCharacters = 4096
            if ($diagnostic.Length -gt $maximumDiagnosticCharacters) {
                $diagnostic = $diagnostic.Substring(0, $maximumDiagnosticCharacters) + ' [truncated]'
            }
            [Console]::Error.WriteLine("[agent-preflight] git $($Arguments -join ' ') failed with exit code $($process.ExitCode): $diagnostic")
            exit $process.ExitCode
        }

        return @(Split-NulPathText -Text $stdout)
    }
    finally {
        $process.Dispose()
    }
}

function Get-GitChangedPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot
    )

    $results = New-Object System.Collections.Generic.List[string]
    $commands = @(
        @('diff', '--name-only', '-z', '--diff-filter=ACMRTUXB'),
        @('diff', '--cached', '--name-only', '-z', '--diff-filter=ACMRTUXB'),
        @('ls-files', '--others', '--exclude-standard', '-z')
    )

    foreach ($command in $commands) {
        foreach ($path in @(Invoke-GitPathList -RepoRoot $RepoRoot -Arguments $command)) {
            $results.Add($path) | Out-Null
        }
    }

    return @($results)
}

function Get-GitStagedPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot
    )

    $stagedPaths = [System.Collections.Generic.HashSet[string]]::new($(if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }))

    foreach ($path in @(Invoke-GitPathList -RepoRoot $RepoRoot -Arguments @('diff', '--cached', '--name-only', '-z', '--diff-filter=ACMR'))) {
        $stagedPaths.Add($path) | Out-Null
    }

    return ,$stagedPaths
}

function Get-GitUnstagedOrUntrackedPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [AllowNull()][string[]]$PathScope = $null
    )

    $paths = [System.Collections.Generic.HashSet[string]]::new($(if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }))
    $commands = @(
        @('diff', '--name-only', '-z', '--diff-filter=ACMRTUXB'),
        @('ls-files', '--others', '--exclude-standard', '-z')
    )

    $scopes = [Collections.Generic.List[object]]::new()
    if ($null -eq $PathScope) { $scopes.Add($null) }
    else {
        $batch = [Collections.Generic.List[string]]::new()
        $characters = 0
        foreach ($path in $PathScope) {
            $length = $path.Length + 16
            if ($length -gt 16000) { throw 'Preflight path exceeds the Git query argument budget.' }
            if ($characters + $length -gt 16000 -and $batch.Count -gt 0) {
                $scopes.Add($batch.ToArray()); $batch.Clear(); $characters = 0
            }
            $batch.Add($path); $characters += $length
        }
        if ($batch.Count -gt 0) { $scopes.Add($batch.ToArray()) }
    }
    foreach ($scope in $scopes) {
        foreach ($command in $commands) {
            foreach ($path in @(Invoke-GitPathList -RepoRoot $RepoRoot -Arguments $command -PathScope $scope)) {
                $paths.Add($path) | Out-Null
            }
        }
    }

    return ,$paths
}

function Resolve-PreflightPhysicalPath {
    param([string]$Path, [string]$BaseDirectory)
    $full = [IO.Path]::GetFullPath($Path)
    $current = if ($BaseDirectory) { $BaseDirectory } else { [IO.Path]::GetPathRoot($full) }
    $relative = if ($BaseDirectory) { [IO.Path]::GetRelativePath($BaseDirectory, $full) } else { $full.Substring($current.Length) }
    foreach ($part in $relative.Split([IO.Path]::DirectorySeparatorChar, [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($part -eq '.') { continue }
        if ($part -eq '..') { $current = [IO.Directory]::GetParent($current).FullName; continue }
        $current = Join-Path $current $part
        try { $entry = Get-Item -LiteralPath $current -Force -ErrorAction Stop }
        catch [System.Management.Automation.ItemNotFoundException] { continue }
        if ($entry.LinkType -eq 'HardLink') { throw "Cannot prove all hard-link write destinations: $current" }
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            $target = $entry.ResolveLinkTarget($true)
            if ($null -eq $target) { throw "Cannot resolve preflight write destination: $current" }
            if ($target.LinkType -eq 'HardLink') { throw "Cannot prove all hard-link write destinations: $current" }
            $current = $target.FullName
        }
    }
    return $current
}

function Get-PreflightPhysicalRelativePath {
    param([string]$RepoRoot, [string]$Path, [string]$PhysicalRoot)
    $root = if ($PhysicalRoot) { $PhysicalRoot } else { Resolve-PreflightPhysicalPath $RepoRoot }
    $actual = Resolve-PreflightPhysicalPath -Path (Join-Path $root $Path) -BaseDirectory $root
    $relative = [IO.Path]::GetRelativePath($root, $actual).Replace('\', '/')
    if ($relative -eq '..' -or $relative.StartsWith('../') -or [IO.Path]::IsPathRooted($relative)) {
        throw "Preflight write destination is outside the repository: $Path"
    }
    return $relative
}

function Get-PreflightSafetyPaths {
    param([string]$RepoRoot, [string[]]$Paths, [switch]$IncludeGenerated, [switch]$CheckDestinations, [bool]$IncludeCompanions = $true)
    $scope = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $Paths) {
        [void]$scope.Add($path)
        if ($IncludeCompanions -and (Test-MetaRequiredPath -RelativePath $path)) {
            [void]$scope.Add($path + '.meta')
            $parent = (Split-Path $path -Parent).Replace('\', '/')
            while ($parent -and $parent -ne '.' -and $parent -notin @('Runtime', 'Editor', 'Tests', 'Samples~', 'Shaders', 'Styles', 'URP', 'docs', 'scripts')) {
                [void]$scope.Add($parent + '.meta')
                $parent = (Split-Path $parent -Parent).Replace('\', '/')
            }
        }
    }
    if ($IncludeGenerated) {
        if (@($Paths | Where-Object { $_ -like '.llm/*' }).Count -gt 0) {
            foreach ($path in @('.llm/context.md', '.llm/skills/index.md', '.agents/skills', '.claude/skills')) { [void]$scope.Add($path) }
        }
        if (@($Paths | Where-Object { $_ -like 'Generator~/WallstopStudios.UnityHelpers.Analyzers/*' -or $_ -like 'Generator~/WallstopStudios.UnityHelpers.Proto.Generator/*' -or $_ -like 'Generator~/WallstopStudios.UnityHelpers.OdinMigration.Generator/*' -or $_ -like 'Generator~/WallstopStudios.UnityHelpers.Enum.Generator/*' }).Count -gt 0) {
            [void]$scope.Add('Runtime/Analyzers')
        }
    }
    if ($CheckDestinations) {
        $physicalRoot = Resolve-PreflightPhysicalPath $RepoRoot
        $pending = [Collections.Generic.Queue[string]]::new()
        foreach ($path in @($scope)) { $pending.Enqueue($path) }
        $visited = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        while ($pending.Count -gt 0) {
            $path = $pending.Dequeue()
            $physical = Get-PreflightPhysicalRelativePath -RepoRoot $RepoRoot -Path $path -PhysicalRoot $physicalRoot
            if ($physical -eq '.') { throw "Preflight write destination resolves to repository root: $path" }
            if ($physical -cne $path) { [void]$scope.Add($physical) }
            if (-not $visited.Add($physical)) { continue }
            $full = Join-Path $RepoRoot $physical
            if (Test-Path -LiteralPath $full -PathType Container) {
                foreach ($entry in Get-ChildItem -LiteralPath $full -Force -ErrorAction Stop) {
                    $pending.Enqueue(($physical.TrimEnd('/') + '/' + $entry.Name))
                }
            }
        }
    }
    return ,$scope
}

function Add-PreflightPhysicalAliases {
    param([string]$RepoRoot, [Collections.Generic.HashSet[string]]$Scope, [Collections.Generic.HashSet[string]]$DirtyPaths)
    $physicalRoot = Resolve-PreflightPhysicalPath $RepoRoot
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    foreach ($path in $Scope) {
        $physical = Get-PreflightPhysicalRelativePath -RepoRoot $RepoRoot -Path $path -PhysicalRoot $physicalRoot
        if ($physical -ceq $path) { continue }
        foreach ($dirty in @($DirtyPaths)) {
            if ($physical -eq '.') { [void]$DirtyPaths.Add($path.TrimEnd('/') + '/' + $dirty) }
            elseif ([string]::Equals($dirty, $physical, $comparison)) { [void]$DirtyPaths.Add($path) }
            elseif ($dirty.StartsWith($physical.TrimEnd('/') + '/', $comparison)) {
                [void]$DirtyPaths.Add($path.TrimEnd('/') + $dirty.Substring($physical.Length))
            }
        }
    }
}

function Assert-PreflightWriteScope {
    param([string[]]$Paths)
    if ($null -eq $script:PreflightWriteSafety -or $null -eq $Paths -or $Paths.Count -eq 0) { return }
    $safety = $script:PreflightWriteSafety
    $current = Get-PreflightSafetyPaths -RepoRoot $safety.RepoRoot -Paths $Paths -CheckDestinations -IncludeCompanions:$false
    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    foreach ($path in $current) {
        $covered = $safety.WholeRepository
        foreach ($checked in $safety.Scope) {
            if ([string]::Equals($path, $checked, $comparison) -or $path.StartsWith($checked.TrimEnd('/') + '/', $comparison)) { $covered = $true; break }
        }
        if (-not $covered) { throw "Preflight write destination changed after safety discovery: $path" }
    }
}

function Get-PathListEntries {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string]$PathList
    )

    if ([string]::IsNullOrWhiteSpace($PathList)) {
        return @()
    }

    $pathListPath = if ([System.IO.Path]::IsPathRooted($PathList)) {
        $PathList
    }
    else {
        Join-Path -Path $RepoRoot -ChildPath $PathList
    }

    if (-not (Test-Path -LiteralPath $pathListPath -PathType Leaf)) {
        Write-ErrorMsg "Path list file not found: $pathListPath"
        exit 2
    }

    try {
        $bytes = [System.IO.File]::ReadAllBytes($pathListPath)
    }
    catch {
        Write-ErrorMsg "Cannot read path list file '$pathListPath': $($_.Exception.Message)"
        exit 2
    }
    if ($bytes.Length -eq 0) {
        return @()
    }

    $text = [System.Text.Encoding]::UTF8.GetString($bytes)
    if ($text.Contains([string][char]0)) {
        return @($text -split ([string][char]0) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }

    return @($text -split '\r?\n' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

function Get-NormalizedUniquePaths {
    param(
        [AllowNull()]
        [string[]]$Paths
    )

    if ($null -eq $Paths -or $Paths.Count -eq 0) {
        return @()
    }

    return @(
        $Paths |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { ([string]$_).Replace('\', '/') } |
            Sort-Object -Unique
    )
}

function Split-NulPathText {
    param([AllowNull()][string]$Text)

    if ([string]::IsNullOrEmpty($Text)) {
        return @()
    }

    return @(
        $Text -split ([string][char]0) |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            ForEach-Object { ([string]$_).Replace('\', '/') }
    )
}

function Invoke-GitRawText {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = 'git'
    foreach ($argument in $Arguments) {
        [void]$startInfo.ArgumentList.Add($argument)
    }
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.UseShellExecute = $false
    $startInfo.WorkingDirectory = $RepoRoot

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        [void]$process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        [void]$stderrTask.GetAwaiter().GetResult()
        $process.WaitForExit()

        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            Stdout   = $stdout
        }
    }
    finally {
        $process.Dispose()
    }
}

function ConvertTo-LiteralPathspec {
    param([Parameter(Mandatory = $true)][string]$Path)

    return ":(literal)$Path"
}

function ConvertFrom-GitGrepRegionOutput {
    param([AllowNull()][string]$Text)

    $violations = [System.Collections.Generic.List[string]]::new()
    if ([string]::IsNullOrEmpty($Text)) {
        return $violations
    }

    $cursor = 0
    while ($cursor -lt $Text.Length) {
        $pathEnd = $Text.IndexOf([char]0, $cursor)
        if ($pathEnd -lt 0) {
            break
        }

        $lineEnd = $Text.IndexOf([char]0, $pathEnd + 1)
        if ($lineEnd -lt 0) {
            break
        }

        $textEnd = $Text.IndexOf("`n", $lineEnd + 1)
        if ($textEnd -lt 0) {
            $textEnd = $Text.Length
        }

        $path = $Text.Substring($cursor, $pathEnd - $cursor)
        $lineNumber = $Text.Substring($pathEnd + 1, $lineEnd - $pathEnd - 1)
        $lineText = $Text.Substring($lineEnd + 1, $textEnd - $lineEnd - 1).TrimEnd("`r")
        $violations.Add("${path}:$($lineNumber): $lineText") | Out-Null

        $cursor = $textEnd + 1
    }

    return $violations
}

function Get-StagedRegionViolations {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [AllowNull()]
        [string[]]$Paths
    )

    $violations = [System.Collections.Generic.List[string]]::new()
    $pathspecs = @(
        $Paths |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            Sort-Object -Unique |
            ForEach-Object { ConvertTo-LiteralPathspec -Path $_ }
    )
    if ($pathspecs.Count -eq 0) {
        return $violations
    }

    $pattern = '^[[:space:]]*#[[:space:]]*(region|endregion)'
    $chunkSize = 200
    for ($offset = 0; $offset -lt $pathspecs.Count; $offset += $chunkSize) {
        $end = [Math]::Min($offset + $chunkSize - 1, $pathspecs.Count - 1)
        $chunk = @($pathspecs[$offset..$end])
        $grep = Invoke-GitRawText -RepoRoot $RepoRoot -Arguments (@('grep', '--cached', '-n', '-I', '-E', '-z', $pattern, '--') + $chunk)
        if ($grep.ExitCode -eq 0) {
            foreach ($violation in @(ConvertFrom-GitGrepRegionOutput -Text $grep.Stdout)) {
                $violations.Add($violation) | Out-Null
            }
        }
        elseif ($grep.ExitCode -gt 1) {
            throw 'git grep failed while checking staged C# regions.'
        }
    }

    return $violations
}

function Get-UnsafeWholeFileAutoFixPaths {
    param(
        [AllowNull()]
        [string[]]$Paths,
        [AllowNull()]
        [System.Collections.Generic.HashSet[string]]$InitiallyUnstagedPaths = $null
    )

    if ($null -eq $InitiallyUnstagedPaths) {
        return @()
    }

    $comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    $unsafePaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in @(Get-NormalizedUniquePaths -Paths $Paths)) {
        foreach ($dirty in $InitiallyUnstagedPaths) {
            if ([string]::Equals($dirty, $path, $comparison) -or $dirty.StartsWith($path.TrimEnd('/') + '/', $comparison)) { [void]$unsafePaths.Add($path) }
        }
    }
    return @($unsafePaths)
}

function Write-WholeFileAutoFixRefusal {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Paths,
        [string]$Context = 'auto-fix',
        [ValidateSet('before', 'after')]
        [string]$Phase = 'before'
    )

    Write-ErrorMsg "Refusing to auto-stage whole file(s) with pre-existing unstaged changes ${Phase} ${Context}:"
    foreach ($path in $Paths) {
        Write-Host "  $path" -ForegroundColor Yellow
    }
    Write-Host 'Commit or stash the unstaged hunks, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
}

function Test-CanRunWholeFileAutoFix {
    param(
        [AllowNull()]
        [string[]]$Paths,
        [AllowNull()]
        [System.Collections.Generic.HashSet[string]]$InitiallyUnstagedPaths = $null,
        [string]$Context = 'auto-fix',
        [ValidateSet('before', 'after')]
        [string]$Phase = 'before'
    )

    Assert-PreflightWriteScope -Paths $Paths
    $unsafePaths = @(Get-UnsafeWholeFileAutoFixPaths -Paths $Paths -InitiallyUnstagedPaths $InitiallyUnstagedPaths)
    if ($unsafePaths.Count -eq 0) {
        return $true
    }

    Write-WholeFileAutoFixRefusal -Paths $unsafePaths -Context $Context -Phase $Phase
    return $false
}

function Test-CanRunWholeFileAutoFixOnStagedTargets {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [AllowNull()]
        [string[]]$Paths,
        [AllowNull()]
        [System.Collections.Generic.HashSet[string]]$InitiallyUnstagedPaths = $null,
        [string]$Context = 'auto-fix'
    )

    Assert-PreflightWriteScope -Paths $Paths
    $stagedPaths = Get-GitStagedPaths -RepoRoot $RepoRoot
    $physicalRoot = Resolve-PreflightPhysicalPath $RepoRoot
    $stagedTargets = @(
        foreach ($path in @(Get-NormalizedUniquePaths -Paths $Paths)) {
            $physical = Get-PreflightPhysicalRelativePath -RepoRoot $RepoRoot -Path $path -PhysicalRoot $physicalRoot
            if ($stagedPaths.Contains($path) -or $stagedPaths.Contains($physical)) { $path; $physical }
        }
    )

    return (Test-CanRunWholeFileAutoFix `
            -Paths $stagedTargets `
            -InitiallyUnstagedPaths $InitiallyUnstagedPaths `
            -Context $Context `
            -Phase 'before')
}

function Add-PathsToGitIndexWithRetry {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Paths,
        [AllowNull()]
        [System.Collections.Generic.HashSet[string]]$InitiallyUnstagedPaths = $null,
        [string]$Context = 'auto-fix',
        [switch]$AllowInitiallyUnstaged
    )

    if ($null -eq $Paths -or $Paths.Count -eq 0) {
        return $true
    }

    $uniquePaths = @(Get-NormalizedUniquePaths -Paths $Paths)
    if ($uniquePaths.Count -eq 0) {
        return $true
    }

    if (
        -not $AllowInitiallyUnstaged -and
        -not (Test-CanRunWholeFileAutoFix `
            -Paths $uniquePaths `
            -InitiallyUnstagedPaths $InitiallyUnstagedPaths `
            -Context $Context `
            -Phase 'after')
    ) {
        return $false
    }

    Push-Location $RepoRoot
    try {
        $indexLockPath = (Get-GitRepositoryInfo).IndexLockPath
        $exitCode = Invoke-GitAddWithRetry `
            -Items $uniquePaths `
            -IndexLockPath $indexLockPath `
            -UpdateOnly:(-not $AllowInitiallyUnstaged)
        return ($exitCode -eq 0)
    }
    finally {
        Pop-Location
    }
}

function Test-GitPushConfig {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [ref]$FailureCount,
        [switch]$Fix
    )

    $expected = @{
        'push.autoSetupRemote' = 'true'
        'push.default' = 'simple'
    }

    $mismatches = New-Object System.Collections.Generic.List[string]

    Push-Location $RepoRoot
    try {
        foreach ($key in $expected.Keys) {
            $actual = & git config --local --get $key 2>$null
            if ($LASTEXITCODE -ne 0) { $actual = '' }
            # Trim defensively — git may emit trailing CR/whitespace
            # (especially on Windows / MSYS mounts) and we compare against
            # bare literals.
            $actual = ([string]$actual).Trim()
            if ($actual -ne $expected[$key]) {
                $display = if ([string]::IsNullOrWhiteSpace($actual)) { 'unset' } else { $actual }
                $mismatches.Add("$key is '$display' (expected '$($expected[$key])')") | Out-Null
            }
        }
    }
    finally {
        Pop-Location
    }

    if ($mismatches.Count -eq 0) {
        Write-Info 'Git push defaults OK (push.autoSetupRemote=true, push.default=simple).'
        return
    }

    if ($Fix) {
        Write-Host '[agent-preflight] Fixing git push defaults via Set-RepoGitPushDefaults...' -ForegroundColor Blue

        # Use the dot-sourced helper directly instead of spawning a subprocess
        # (`pwsh -NoProfile -File scripts/configure-git-defaults.ps1`). The
        # subprocess form breaks on Windows PowerShell 5.1 hosts that do not
        # have pwsh on PATH; the in-process form reuses whichever shell
        # already loaded agent-preflight.ps1.
        $helperResult = Set-RepoGitPushDefaults -RepoRoot $RepoRoot
        if (-not $helperResult.Success) {
            Write-ErrorMsg 'Set-RepoGitPushDefaults failed; git push defaults were NOT applied.'
            foreach ($err in $helperResult.Errors) {
                Write-Host "  $err" -ForegroundColor Yellow
            }
            $FailureCount.Value++
            return
        }

        # Defense-in-depth: re-read both local config values one more time.
        # The helper already verified persistence internally, but this extra
        # check catches anything weird that could happen between the helper's
        # verify pass and this point (e.g., a concurrent external edit).
        $verifyMismatches = New-Object System.Collections.Generic.List[string]
        Push-Location $RepoRoot
        try {
            foreach ($key in $expected.Keys) {
                $verified = & git config --local --get $key 2>$null
                if ($LASTEXITCODE -ne 0) { $verified = '' }
                $verified = ([string]$verified).Trim()
                if ($verified -ne $expected[$key]) {
                    $display = if ([string]::IsNullOrWhiteSpace($verified)) { 'unset' } else { $verified }
                    $verifyMismatches.Add("$key is '$display' (expected '$($expected[$key])')") | Out-Null
                }
            }
        }
        finally {
            Pop-Location
        }

        if ($verifyMismatches.Count -gt 0) {
            Write-ErrorMsg 'Set-RepoGitPushDefaults reported success but git push defaults did NOT persist:'
            foreach ($item in $verifyMismatches) {
                Write-Host "  $item" -ForegroundColor Yellow
            }
            Write-Host 'Inspect .git/config for permission or wrapper issues. You can also invoke scripts/configure-git-defaults.ps1 directly to reproduce.' -ForegroundColor Cyan
            $FailureCount.Value++
            return
        }

        Write-Host '[agent-preflight] Git push defaults applied and verified.' -ForegroundColor Green
        return
    }

    Write-ErrorMsg 'Git push defaults are not configured for this repository:'
    foreach ($item in $mismatches) {
        Write-Host "  $item" -ForegroundColor Yellow
    }
    Write-Host 'Run: npm run agent:preflight:fix, or manually: git config --local push.autoSetupRemote true && git config --local push.default simple' -ForegroundColor Cyan
    $FailureCount.Value++
}

function Test-StrayArtifactFiles {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [ref]$FailureCount,
        [switch]$Fix
    )

    $hooksDir = Join-Path $RepoRoot '.githooks'
    if (-not (Test-Path -LiteralPath $hooksDir -PathType Container)) {
        return
    }

    $hookNames = @(
        Get-ChildItem -LiteralPath $hooksDir -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -notlike '*.sample' -and $_.Extension -notin @('.txt', '.log', '.out', '.err', '.tmp') } |
            ForEach-Object {
                if ($_.Name -like '*.*') {
                    [System.IO.Path]::GetFileNameWithoutExtension($_.Name)
                }
                else {
                    $_.Name
                }
            } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            Sort-Object -Unique
    )

    $rootArtifactExtensions = @('txt', 'out', 'err')
    $hookArtifactExtensions = @('txt', 'log', 'out', 'err', 'tmp')
    $artifactExtensions = @($rootArtifactExtensions + $hookArtifactExtensions | Sort-Object -Unique)
    $strayFiles = New-Object System.Collections.Generic.List[string]

    foreach ($hook in $hookNames) {
        foreach ($ext in $rootArtifactExtensions) {
            $candidate = Join-Path $RepoRoot "$hook.$ext"
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $strayFiles.Add($candidate) | Out-Null
            }
        }

        foreach ($ext in $hookArtifactExtensions) {
            $hookCandidate = Join-Path $hooksDir "$hook.$ext"
            if (Test-Path -LiteralPath $hookCandidate -PathType Leaf) {
                $strayFiles.Add($hookCandidate) | Out-Null
            }
        }
    }

    $uniqueStrayFiles = @($strayFiles | Sort-Object -Unique)
    if ($uniqueStrayFiles.Count -eq 0) {
        return
    }

    # Safety gate: only delete files that git confirms are gitignored. A file
    # matching the error-log pattern that is NOT gitignored may be a legitimate
    # user artifact (e.g. a committed or intentionally-tracked "pre-commit.log"
    # note) and must not be silently removed.
    #
    # IMPORTANT: git check-ignore expects REPO-RELATIVE paths with POSIX
    # forward-slash separators. On Windows, the absolute paths we build via
    # `Join-Path $RepoRoot ...` and `.FullName` contain backslashes, which
    # git check-ignore may silently MISCLASSIFY (reporting "not ignored"
    # for a file that is in fact gitignored). A misclassification here
    # would cause the safety gate below to refuse auto-delete of legitimate
    # stray files. Use ConvertTo-GitRelativePosixPath (from
    # scripts/git-path-helpers.ps1) to normalize before every call.
    #
    # git check-ignore exit codes:
    #   0   -> ignored
    #   1   -> not ignored
    #   128 -> error (e.g. not a git repo, IO failure)
    $ignoredFiles = New-Object System.Collections.Generic.List[string]
    $unignoredFiles = New-Object System.Collections.Generic.List[string]
    $checkIgnoreErrors = New-Object System.Collections.Generic.List[string]
    foreach ($file in $uniqueStrayFiles) {
        $relative = ConvertTo-GitRelativePosixPath -Path $file -RepoRoot $RepoRoot
        if ([string]::IsNullOrWhiteSpace($relative) -or $relative -eq '.') {
            # File is outside the repo root (should not happen for strays that
            # we discovered under $RepoRoot or .githooks/) or normalization
            # failed — refuse to delete without a clean ignore confirmation.
            $checkIgnoreErrors.Add("${file}: cannot resolve repo-relative path") | Out-Null
            $unignoredFiles.Add($file) | Out-Null
            continue
        }

        & git -C $RepoRoot check-ignore -q -- "$relative" 2>$null
        $checkExit = $LASTEXITCODE
        switch ($checkExit) {
            0 { $ignoredFiles.Add($file) | Out-Null }
            1 { $unignoredFiles.Add($file) | Out-Null }
            default {
                # Treat check-ignore failures as "unsafe to delete". The file is
                # still a match for an error-log pattern so we surface it, but
                # we refuse to delete it without a clean ignore confirmation.
                $checkIgnoreErrors.Add("${file}: git check-ignore exit $checkExit") | Out-Null
                $unignoredFiles.Add($file) | Out-Null
            }
        }
    }

    if ($Fix) {
        if ($ignoredFiles.Count -gt 0) {
            Write-Host '[agent-preflight] Removing stray git-hook artifact file(s) (verified gitignored):' -ForegroundColor Blue
            foreach ($file in $ignoredFiles) {
                try {
                    Remove-Item -LiteralPath $file -Force -ErrorAction Stop
                    Write-Host "  removed: $file" -ForegroundColor Green
                }
                catch {
                    Write-ErrorMsg "Failed to remove ${file}: $($_.Exception.Message)"
                    $FailureCount.Value++
                }
            }
        }

        if ($unignoredFiles.Count -gt 0) {
            Write-WarningMsg 'Skipped deletion of stray artifact file(s) not confirmed as gitignored:'
            foreach ($file in $unignoredFiles) {
                Write-Host "  $file" -ForegroundColor Yellow
            }
            if ($checkIgnoreErrors.Count -gt 0) {
                Write-Host 'git check-ignore encountered errors on:' -ForegroundColor Yellow
                foreach ($entry in $checkIgnoreErrors) {
                    Write-Host "  $entry" -ForegroundColor Yellow
                }
            }
            Write-Host 'These files match an error-log pattern but are not gitignored. Delete manually if stale, or add a .gitignore entry and re-run.' -ForegroundColor Cyan
            $FailureCount.Value++
        }
        return
    }

    Write-ErrorMsg 'Stray git-hook artifact file(s) detected (likely redirected hook output):'
    if ($ignoredFiles.Count -gt 0) {
        Write-Host '  gitignored (safe to auto-delete with -Fix):' -ForegroundColor Yellow
        foreach ($file in $ignoredFiles) {
            Write-Host "    $file" -ForegroundColor Yellow
        }
    }
    if ($unignoredFiles.Count -gt 0) {
        Write-Host '  NOT gitignored (manual review required):' -ForegroundColor Yellow
        foreach ($file in $unignoredFiles) {
            Write-Host "    $file" -ForegroundColor Yellow
        }
    }
    if ($checkIgnoreErrors.Count -gt 0) {
        Write-Host '  git check-ignore errors:' -ForegroundColor Yellow
        foreach ($entry in $checkIgnoreErrors) {
            Write-Host "    $entry" -ForegroundColor Yellow
        }
    }
    if ($ignoredFiles.Count -gt 0) {
        Write-Host 'Run with -Fix to delete the gitignored files (npm run agent:preflight:fix). Never redirect git command output to files in the working tree.' -ForegroundColor Cyan
    }
    if ($unignoredFiles.Count -gt 0) {
        Write-Host 'Files matching an error-log pattern but not gitignored will NOT be auto-deleted - delete manually if stale, or add a .gitignore entry and re-run.' -ForegroundColor Cyan
    }
    $FailureCount.Value++
}

function Test-MetaRequiredPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RelativePath
    )

    if ($RelativePath -notmatch '^(Runtime|Editor|Tests|Samples~|Shaders|Styles|URP|docs|scripts)/') {
        return $false
    }

    # Package Manager imports sample children into Assets, where their committed GUIDs matter.
    $assetPath = $RelativePath -replace '^Samples~/', ''
    foreach ($segment in ($assetPath -split '/')) {
        if ($segment -like '*~') {
            return $false
        }
    }

    $leaf = Split-Path -Path $RelativePath -Leaf
    if ($RelativePath -like '*.meta') { return $false }
    if ($leaf -eq 'package-lock.json') { return $false }
    if ($leaf -eq 'Gemfile.lock') { return $false }
    if ($RelativePath -like '*.tmp') { return $false }
    if ($leaf -eq '.gitkeep') { return $false }
    if ($leaf -eq '.DS_Store') { return $false }
    if ($leaf -eq 'Thumbs.db') { return $false }
    if ($RelativePath -like '*.pyc') { return $false }
    if ($RelativePath -like '*.pyo') { return $false }
    if ($RelativePath -like '*.swp') { return $false }
    if ($RelativePath -like '*.swo') { return $false }

    return $true
}

function New-UnityMetaContent {
    param(
        [Parameter(Mandatory = $true)]
        [string]$TargetPath,
        [Parameter(Mandatory = $true)]
        [string]$Guid
    )

    $targetName = Split-Path -Leaf $TargetPath
    $extension = [System.IO.Path]::GetExtension($targetName).TrimStart('.').ToLowerInvariant()
    $unixTime = [int][DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

    if (Test-Path -LiteralPath $TargetPath -PathType Container) {
        return @"
fileFormatVersion: 2
guid: $Guid
folderAsset: yes
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
    }

    switch ($extension) {
        'cs' {
            return @"
fileFormatVersion: 2
guid: $Guid
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'jslib' {
            return @"
fileFormatVersion: 2
guid: $Guid
PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any:
    second:
      enabled: 0
      settings: {}
  - first:
      WebGL: WebGL
    second:
      enabled: 1
      settings: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'asmdef' {
            return @"
fileFormatVersion: 2
guid: $Guid
AssemblyDefinitionImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'asmref' {
            return @"
fileFormatVersion: 2
guid: $Guid
AssemblyDefinitionReferenceImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'shader' {
            return @"
fileFormatVersion: 2
guid: $Guid
ShaderImporter:
  externalObjects: {}
  defaultTextures: []
  nonModifiableTextures: []
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('shadergraph', 'shadersubgraph', 'hlsl', 'cginc') } {
            return @"
fileFormatVersion: 2
guid: $Guid
ScriptedImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 2
  userData:
  assetBundleName:
  assetBundleVariant:
  script: {fileID: 11500000, guid: 625f186215c104763be7675aa2d941aa, type: 3}
"@
        }
        'compute' {
            return @"
fileFormatVersion: 2
guid: $Guid
ComputeShaderImporter:
  externalObjects: {}
  currentAPIMask: 0
  currentBuildTarget: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('uss', 'uxml', 'rsp') } {
            return @"
fileFormatVersion: 2
guid: $Guid
timeCreated: $unixTime
"@
        }
        'mat' {
            return @"
fileFormatVersion: 2
guid: $Guid
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 2100000
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'asset' {
            return @"
fileFormatVersion: 2
guid: $Guid
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 11400000
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'anim' {
            return @"
fileFormatVersion: 2
guid: $Guid
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 7400000
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'controller' {
            return @"
fileFormatVersion: 2
guid: $Guid
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 9100000
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'prefab' {
            return @"
fileFormatVersion: 2
guid: $Guid
PrefabImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        'json' {
            $importer = if ($targetName -eq 'package.json') { 'PackageManifestImporter' } else { 'TextScriptImporter' }
            return @"
fileFormatVersion: 2
guid: $Guid
${importer}:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('md', 'txt', 'xml', 'yaml', 'yml', 'html', 'htm', 'css', 'js', 'ts', 'log', 'cfg', 'ini', 'conf', 'gitignore', 'gitattributes') } {
            return @"
fileFormatVersion: 2
guid: $Guid
TextScriptImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('png', 'jpg', 'jpeg', 'tga', 'psd', 'gif', 'bmp', 'tif', 'tiff', 'iff', 'pict', 'exr', 'hdr') } {
            return @"
fileFormatVersion: 2
guid: $Guid
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  spriteMode: 1
  textureType: 8
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('wav', 'mp3', 'ogg', 'aiff', 'aif', 'flac') } {
            return @"
fileFormatVersion: 2
guid: $Guid
AudioImporter:
  externalObjects: {}
  serializedVersion: 7
  defaultSettings:
    loadType: 0
    sampleRateSetting: 0
    sampleRateOverride: 44100
    compressionFormat: 1
    quality: 1
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('fbx', 'obj', 'dae', '3ds', 'blend', 'dxf', 'max', 'mb', 'ma') } {
            return @"
fileFormatVersion: 2
guid: $Guid
ModelImporter:
  serializedVersion: 22200
  internalIDToNameTable: []
  externalObjects: {}
  materials:
    materialImportMode: 2
    materialName: 0
    materialSearch: 1
    materialLocation: 1
  animations:
    importAnimatedCustomProperties: 0
    importConstraints: 0
    animationCompression: 1
  meshes:
    globalScale: 1
    meshCompression: 0
    addColliders: 0
    importBlendShapes: 1
  importAnimation: 1
  animationType: 2
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        { $_ -in @('ttf', 'otf', 'fnt') } {
            return @"
fileFormatVersion: 2
guid: $Guid
TrueTypeFontImporter:
  externalObjects: {}
  serializedVersion: 4
  fontSize: 16
  includeFontData: 1
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
        default {
            return @"
fileFormatVersion: 2
guid: $Guid
DefaultImporter:
  externalObjects: {}
  userData:
  assetBundleName:
  assetBundleVariant:
"@
        }
    }
}

function New-UnityMetaFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string]$RelativePath
    )

    $targetPath = Join-Path -Path $RepoRoot -ChildPath $RelativePath
    if (-not (Test-Path -LiteralPath $targetPath)) {
        return $false
    }

    $metaPath = "$targetPath.meta"
    if (Test-Path -LiteralPath $metaPath) {
        return $true
    }

    $guid = [guid]::NewGuid().ToString('N')

    # CRLF, because .gitattributes declares '*.meta text eol=crlf' and check-eol.ps1 -- which
    # validate:local runs -- enforces that in the WORKING TREE. A file written here never passes
    # through git's smudge filter, so writing LF leaves a failure that agent:preflight:fix cannot
    # clear: its EOL normalization runs before this step, so the file it just created is not in the
    # set it already normalized.
    $content = (New-UnityMetaContent -TargetPath $targetPath -Guid $guid).TrimEnd()
    $content = ($content -replace "`r`n", "`n") -replace "`n", "`r`n"
    [System.IO.File]::WriteAllText(
        $metaPath,
        $content + "`r`n",
        [System.Text.UTF8Encoding]::new($false)
    )
    Write-Info "Generated meta for $RelativePath"
    return $true
}

function Invoke-NodeDependencyRepair {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot
    )

    if ($script:NodeDependencyRepairAttempted) {
        return $script:NodeDependencyRepairSucceeded
    }

    $script:NodeDependencyRepairAttempted = $true
    $script:NodeDependencyRepairSucceeded = $false

    if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot 'package-lock.json') -PathType Leaf)) {
        Write-WarningMsg 'Cannot auto-repair npm dependencies without package-lock.json; refusing non-deterministic install.'
        return $false
    }

    $npmCommand = [Environment]::GetEnvironmentVariable('AGENT_PREFLIGHT_NPM_COMMAND')
    if ([string]::IsNullOrWhiteSpace($npmCommand)) {
        $npmCommand = 'npm'
    }

    if (-not (Get-Command $npmCommand -ErrorAction SilentlyContinue)) {
        Write-WarningMsg "Cannot auto-repair npm dependencies because '$npmCommand' was not found."
        return $false
    }

    Write-Host '[agent-preflight] Restoring repo-local npm tools with npm ci...' -ForegroundColor Blue
    Push-Location $RepoRoot
    try {
        $output = & $npmCommand ci --ignore-scripts 2>&1
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            Write-ErrorMsg "npm ci failed with exit code $exitCode."
            foreach ($line in $output) {
                Write-Host $line -ForegroundColor DarkGray
            }
            return $false
        }

        foreach ($line in $output) {
            Write-Info $line
        }
    }
    finally {
        Pop-Location
    }

    $script:NodeDependencyRepairSucceeded = $true
    return $true
}

function Test-NodeToolAvailable {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string]$ToolName,
        [Parameter(Mandatory = $true)]
        [string]$Purpose,
        [Parameter(Mandatory = $true)]
        [switch]$Fix,
        [Parameter(Mandatory = $true)]
        [ref]$FailureCount
    )

    if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
        Write-ErrorMsg "Node.js is required for $Purpose. Install Node.js/npm and run npm install."
        $FailureCount.Value++
        return $false
    }

    Push-Location $RepoRoot
    try {
        $toolOutput = & node (Join-Path $RepoRoot 'scripts/run-node-bin.js') $ToolName --check-install 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Info "npm tool available for ${Purpose}: $ToolName"
            return $true
        }
    }
    finally {
        Pop-Location
    }

    if ($Fix) {
        if (Invoke-NodeDependencyRepair -RepoRoot $RepoRoot) {
            Push-Location $RepoRoot
            try {
                $toolOutput = & node (Join-Path $RepoRoot 'scripts/run-node-bin.js') $ToolName --check-install 2>&1
                if ($LASTEXITCODE -eq 0) {
                    Write-Info "npm tool available for ${Purpose} after dependency repair: $ToolName"
                    return $true
                }
            }
            finally {
                Pop-Location
            }
        }
    }

    Write-ErrorMsg "Required npm tool '$ToolName' is not installed for $Purpose."
    foreach ($line in $toolOutput) {
        Write-Host $line -ForegroundColor DarkGray
    }
    if ($Fix) {
        Write-Host 'Automatic npm dependency repair failed. Run: npm ci' -ForegroundColor Cyan
    }
    else {
        Write-Host 'Run: npm install' -ForegroundColor Cyan
    }
    $rerunScript = if ($Fix) { 'agent:preflight:fix' } else { 'agent:preflight' }
    Write-Host "Then re-run: npm run $rerunScript" -ForegroundColor Cyan
    $FailureCount.Value++
    return $false
}

function Invoke-NodeToolOnPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string]$ToolName,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [Parameter(Mandatory = $true)]
        [string[]]$Paths,
        [switch]$SuppressOutput
    )

    $existingPaths = @()
    foreach ($path in $Paths) {
        $fullPath = Join-Path -Path $RepoRoot -ChildPath $path
        if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
            $existingPaths += $path
        }
    }

    if ($existingPaths.Count -eq 0) {
        return 0
    }

    Push-Location $RepoRoot
    try {
        $output = & node (Join-Path $RepoRoot 'scripts/run-node-bin.js') $ToolName @Arguments -- $existingPaths 2>&1
        $exitCode = $LASTEXITCODE
        if (-not $SuppressOutput) {
            foreach ($line in $output) {
                Write-Host $line
            }
        }
        return $exitCode
    }
    finally {
        Pop-Location
    }
}

function Invoke-Oxfmt {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [switch]$SuppressOutput
    )

    $oxfmtCommand = [Environment]::GetEnvironmentVariable('AGENT_PREFLIGHT_OXFMT_COMMAND')
    Push-Location $RepoRoot
    try {
        if (-not [string]::IsNullOrWhiteSpace($oxfmtCommand)) {
            $output = & $oxfmtCommand @Arguments 2>&1
        }
        else {
            $output = & node (Join-Path $RepoRoot 'scripts/run-oxfmt.js') @Arguments 2>&1
        }

        $exitCode = $LASTEXITCODE
        if (-not $SuppressOutput) {
            foreach ($line in $output) {
                Write-Host $line
            }
        }
        return $exitCode
    }
    finally {
        Pop-Location
    }
}

function Test-OxfmtAvailable {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [switch]$Fix,
        [Parameter(Mandatory = $true)]
        [ref]$FailureCount
    )

    $oxfmtCommand = [Environment]::GetEnvironmentVariable('AGENT_PREFLIGHT_OXFMT_COMMAND')
    if ([string]::IsNullOrWhiteSpace($oxfmtCommand) -and -not (Get-Command node -ErrorAction SilentlyContinue)) {
        Write-ErrorMsg 'Node.js is required to run the repo-local oxfmt launcher.'
        Write-Host 'Install Node.js/npm, then run: npm install' -ForegroundColor Cyan
        $FailureCount.Value++
        return $false
    }

    if ((-not [string]::IsNullOrWhiteSpace($oxfmtCommand)) -and -not (Get-Command $oxfmtCommand -ErrorAction SilentlyContinue)) {
        Write-ErrorMsg "Configured oxfmt command '$oxfmtCommand' was not found."
        $FailureCount.Value++
        return $false
    }

    $exitCode = Invoke-Oxfmt -RepoRoot $RepoRoot -Arguments @('--version') -SuppressOutput
    if ($exitCode -eq 0) {
        Write-Info 'repo-local oxfmt launcher is available.'
        return $true
    }

    if ($Fix -and [string]::IsNullOrWhiteSpace($oxfmtCommand)) {
        if (Invoke-NodeDependencyRepair -RepoRoot $RepoRoot) {
            $exitCode = Invoke-Oxfmt -RepoRoot $RepoRoot -Arguments @('--version') -SuppressOutput
            if ($exitCode -eq 0) {
                Write-Info 'repo-local oxfmt launcher is available after dependency repair.'
                return $true
            }
        }
    }

    Write-ErrorMsg 'Repo-local oxfmt is unavailable.'
    if ($Fix) {
        Write-Host 'Automatic npm dependency repair failed. Run: npm ci' -ForegroundColor Cyan
    }
    else {
        Write-Host 'Run: npm install' -ForegroundColor Cyan
    }
    $rerunScript = if ($Fix) { 'agent:preflight:fix' } else { 'agent:preflight' }
    Write-Host "Then re-run: npm run $rerunScript" -ForegroundColor Cyan
    $FailureCount.Value++
    return $false
}

function Invoke-OxfmtOnPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,
        [Parameter(Mandatory = $true)]
        [string[]]$Paths
    )

    $existingPaths = @()
    foreach ($path in $Paths) {
        $fullPath = Join-Path -Path $RepoRoot -ChildPath $path
        if (Test-Path -LiteralPath $fullPath -PathType Leaf) {
            $existingPaths += $path
        }
    }

    if ($existingPaths.Count -eq 0) {
        return 0
    }

    # Paths that match ignorePatterns are skipped; without this flag oxfmt exits 2 when every
    # changed path is ignored (generated skill files, PLAN.md), where Prettier reported success.
    return Invoke-Oxfmt -RepoRoot $RepoRoot -Arguments (@($Arguments) + @('--no-error-on-unmatched-pattern', '--') + @($existingPaths))
}

function New-LicenseYearCache {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot
    )

    $cachePath = Join-Path -Path (Join-Path -Path $RepoRoot -ChildPath '.git') -ChildPath 'license-year-cache-utc'
    Push-Location $RepoRoot
    try {
        $gitCachePath = & git rev-parse --git-path license-year-cache-utc 2>$null
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($gitCachePath)) {
            $gitCachePath = ([string]$gitCachePath).Trim()
            $cachePath = if ([System.IO.Path]::IsPathRooted($gitCachePath)) {
                $gitCachePath
            }
            else {
                Join-Path -Path $RepoRoot -ChildPath $gitCachePath
            }
        }
    }
    finally {
        Pop-Location
    }

    $items = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    if (Test-Path -LiteralPath $cachePath -PathType Leaf) {
        foreach ($line in Get-Content -LiteralPath $cachePath -ErrorAction SilentlyContinue) {
            if ([string]::IsNullOrWhiteSpace($line)) {
                continue
            }

            $parts = ([string]$line) -split "`t", 2
            if ($parts.Count -eq 2 -and -not [string]::IsNullOrWhiteSpace($parts[0]) -and $parts[1] -match '^\d{4}$') {
                $items[$parts[0]] = $parts[1]
            }
        }
    }

    return [pscustomobject]@{
        Path = $cachePath
        Items = $items
        Dirty = $false
    }
}

function Save-LicenseYearCache {
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Cache
    )

    if (-not $Cache.Dirty) {
        return
    }

    $cacheDirectory = Split-Path -Parent $Cache.Path
    if (-not (Test-Path -LiteralPath $cacheDirectory -PathType Container)) {
        return
    }

    $lines = foreach ($key in ($Cache.Items.Keys | Sort-Object)) {
        "$key`t$($Cache.Items[$key])"
    }

    $content = ($lines -join "`n") + "`n"
    [System.IO.File]::WriteAllText($Cache.Path, $content, [System.Text.UTF8Encoding]::new($false))
}

function Resolve-LicenseYearsWithLibrary {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Paths
    )

    # scripts/license-year-lib.sh is the ONE resolver. Preflight used to run its own
    # `git log --follow --diff-filter=A` per changed file, plus its own staged-rename map -- the same
    # question asked a third way, in a language the shell contract test could not see, so a header
    # preflight wrote could be one the audit rejects (#681). One fork per run replaces the
    # fork-per-file loop and removes the divergence rather than documenting it.
    #
    # No --prime: the walk answers for every tracked path at a fixed cost, which is a win for a full
    # sweep and a loss for the handful of files preflight looks at.
    #
    # Returns $null when the library could not answer, so the caller reports that rather than
    # quietly substituting a second implementation.
    $resolved = [System.Collections.Generic.Dictionary[string, pscustomobject]]::new([System.StringComparer]::Ordinal)
    if ($Paths.Count -eq 0) {
        return $resolved
    }

    $bash = Get-Command bash -ErrorAction SilentlyContinue
    if ($null -eq $bash) {
        return $null
    }

    # $PSScriptRoot, not $RepoRoot: the library is this script's SIBLING and travels with it, while
    # $RepoRoot is the repository being inspected. Anchoring it to the subject made preflight
    # unusable against any tree that is not this one -- which is exactly what
    # scripts/tests/test-agent-preflight.ps1 does, in a temp fixture repository holding no scripts/.
    $library = Join-Path -Path $PSScriptRoot -ChildPath 'license-year-lib.sh'
    if (-not (Test-Path -LiteralPath $library -PathType Leaf)) {
        return $null
    }

    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $bash.Source
    foreach ($argument in @($library, '--repo-root', $RepoRoot, '--start-year', '2023', '--current-year', [string]([DateTime]::UtcNow.Year))) {
        $info.ArgumentList.Add($argument) | Out-Null
    }
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $RepoRoot
    $info.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)

    $process = $null
    $standardOutput = ''
    try {
        $process = [System.Diagnostics.Process]::Start($info)
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $encoding = [System.Text.UTF8Encoding]::new($false)
        $stream = $process.StandardInput.BaseStream
        foreach ($path in $Paths) {
            $bytes = $encoding.GetBytes([string]$path)
            $stream.Write($bytes, 0, $bytes.Length)
            $stream.WriteByte(0)
        }
        $stream.Flush()
        $process.StandardInput.Close()
        $standardOutput = $stdoutTask.GetAwaiter().GetResult()
        [void]$stderrTask.GetAwaiter().GetResult()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            return $null
        }
    }
    catch {
        return $null
    }
    finally {
        if ($null -ne $process) {
            $process.Dispose()
        }
    }

    foreach ($record in ([string]$standardOutput -split "`0")) {
        if ([string]::IsNullOrEmpty($record)) {
            continue
        }

        $fields = $record -split "`t"
        if ($fields.Count -lt 3 -or $fields[1] -notmatch '^\d{4}$') {
            continue
        }

        $resolved[$fields[0]] = [pscustomobject]@{
            Year   = $fields[1]
            Source = $fields[2]
        }
    }

    return $resolved
}

function Get-LicenseCreationYear {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RelativePath,
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Cache,
        [Parameter(Mandatory = $true)]
        [System.Collections.Generic.Dictionary[string, pscustomobject]]$Resolved
    )

    if ($Cache.Items.ContainsKey($RelativePath)) {
        return $Cache.Items[$RelativePath]
    }

    if (-not $Resolved.ContainsKey($RelativePath)) {
        return [string]([DateTime]::UtcNow.Year)
    }

    $answer = $Resolved[$RelativePath]

    # Only a COMMITTED answer belongs in the persistent cache, for the reason spelled out in
    # scripts/audit-license-years.sh: a staged rename can be reset, and the cache is keyed by path
    # and outlives the index. The library reports which of the three sources it used, so this is
    # read rather than inferred.
    if ($answer.Source -eq 'history') {
        $Cache.Items[$RelativePath] = $answer.Year
        $Cache.Dirty = $true
    }

    return $answer.Year
}

function Get-LicenseHeaderYear {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $firstLine = ''
    $reader = $null
    try {
        $reader = [System.IO.StreamReader]::new($Path, [System.Text.Encoding]::UTF8, $true)
        $firstLine = $reader.ReadLine()
    }
    catch {
        return ''
    }
    finally {
        if ($null -ne $reader) { $reader.Dispose() }
    }

    if ([string]::IsNullOrEmpty($firstLine)) { return '' }

    $match = [regex]::Match([string]$firstLine, 'Copyright \(c\) (?<year>\d{4})')
    if (-not $match.Success) {
        return ''
    }

    return $match.Groups['year'].Value
}

function Set-LicenseHeader {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,
        [Parameter(Mandatory = $true)]
        [string]$Year
    )

    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $text = [System.Text.Encoding]::UTF8.GetString($bytes)
    $newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
    $normalized = $text -replace "`r`n", "`n" -replace "`r", "`n"
    $lineArray = [regex]::Split($normalized, "`n")
    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($line in $lineArray) {
        $lines.Add($line) | Out-Null
    }

    if ($lines.Count -eq 1 -and $lines[0] -eq '') {
        $lines.Clear()
    }

    $headerLine1 = "// MIT License - Copyright (c) $Year wallstop"
    $headerLine2 = '// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE'

    if ($lines.Count -gt 0 -and $lines[0].Contains('MIT License')) {
        $lines[0] = $headerLine1
        if ($lines.Count -gt 1 -and $lines[1].Contains('Full license text:')) {
            $lines[1] = $headerLine2
        }
        else {
            $lines.Insert(1, $headerLine2)
        }
    }
    else {
        $lines.Insert(0, $headerLine1)
        $lines.Insert(1, $headerLine2)
        $lines.Insert(2, '')
    }

    $updated = [string]::Join($newline, $lines)
    if ($updated -eq $text) {
        return $false
    }

    [System.IO.File]::WriteAllBytes($Path, [System.Text.UTF8Encoding]::new($false).GetBytes($updated))
    return $true
}

function Test-LicenseYearHeaders {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepoRoot,
        [Parameter(Mandatory = $true)]
        [string[]]$Paths,
        [Parameter(Mandatory = $true)]
        [ref]$FailureCount,
        [AllowNull()]
        [System.Collections.Generic.HashSet[string]]$InitiallyUnstagedPaths = $null,
        [switch]$Fix
    )

    $targets = @($Paths | Where-Object {
        $_ -like '*.cs' -and (Test-Path -LiteralPath (Join-Path -Path $RepoRoot -ChildPath $_) -PathType Leaf)
    } | Sort-Object -Unique)

    if ($targets.Count -eq 0) {
        return
    }

    Write-Host '[agent-preflight] Checking license year headers on changed C# files...' -ForegroundColor Blue
    $cache = New-LicenseYearCache -RepoRoot $RepoRoot
    $resolved = Resolve-LicenseYearsWithLibrary -RepoRoot $RepoRoot -Paths $targets
    if ($null -eq $resolved) {
        # Skipped rather than failed, and never answered a second way: substituting another resolver
        # is the divergence #681 removed, and failing here would break a host that legitimately has
        # no bash -- the same shape lint-csharp-format already uses when its tool manifest is
        # absent. The authoritative gate is audit-license-years.sh in CI, which does have bash.
        Write-WarningMsg 'Skipped the license year check: scripts/license-year-lib.sh did not answer (bash missing?).'
        return
    }

    $issues = New-Object System.Collections.Generic.List[string]
    $updatedPaths = New-Object System.Collections.Generic.List[string]

    foreach ($path in $targets) {
        $fullPath = Join-Path -Path $RepoRoot -ChildPath $path
        $actualYear = Get-LicenseHeaderYear -Path $fullPath
        $expectedYear = Get-LicenseCreationYear -RelativePath $path -Cache $cache -Resolved $resolved

        if ([string]::IsNullOrWhiteSpace($actualYear)) {
            $issues.Add("${path}: missing copyright year, expected $expectedYear") | Out-Null
        }
        elseif ($actualYear -ne $expectedYear) {
            $issues.Add("${path}: has $actualYear, expected $expectedYear") | Out-Null
        }
    }

    if ($Fix -and $issues.Count -gt 0) {
        if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                    -RepoRoot $RepoRoot `
                    -Paths $targets `
                    -InitiallyUnstagedPaths $InitiallyUnstagedPaths `
                    -Context 'license header fixes')) {
            $FailureCount.Value++
        }
        else {
            foreach ($path in $targets) {
                $fullPath = Join-Path -Path $RepoRoot -ChildPath $path
                $expectedYear = Get-LicenseCreationYear -RelativePath $path -Cache $cache -Resolved $resolved
                if (Set-LicenseHeader -Path $fullPath -Year $expectedYear) {
                    $updatedPaths.Add($path) | Out-Null
                }
            }

            if ($updatedPaths.Count -gt 0) {
                Write-Host "[agent-preflight] Updated $($updatedPaths.Count) license header(s)." -ForegroundColor Green

                $stagedPaths = Get-GitStagedPaths -RepoRoot $RepoRoot
                $stagedUpdatedPaths = @($updatedPaths | Where-Object { $stagedPaths.Contains($_) })
                if (
                    $stagedUpdatedPaths.Count -gt 0 -and
                    -not (Add-PathsToGitIndexWithRetry `
                        -RepoRoot $RepoRoot `
                        -Paths $stagedUpdatedPaths `
                        -InitiallyUnstagedPaths $InitiallyUnstagedPaths `
                        -Context 'license header fixes')
                ) {
                    Write-ErrorMsg 'Failed to stage license header fixes. Git index.lock contention or another git error is likely.'
                    foreach ($path in $stagedUpdatedPaths) {
                        Write-Host "  $path" -ForegroundColor Yellow
                    }
                    Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                    $FailureCount.Value++
                }
            }
        }

        $issues.Clear()
        foreach ($path in $targets) {
            $fullPath = Join-Path -Path $RepoRoot -ChildPath $path
            $actualYear = Get-LicenseHeaderYear -Path $fullPath
            $expectedYear = Get-LicenseCreationYear -RelativePath $path -Cache $cache -Resolved $resolved
            if ($actualYear -ne $expectedYear) {
                $issues.Add("${path}: has $actualYear, expected $expectedYear") | Out-Null
            }
        }
    }

    Save-LicenseYearCache -Cache $cache

    if ($issues.Count -gt 0) {
        Write-ErrorMsg 'License year header issues detected in changed C# files:'
        foreach ($issue in $issues) {
            Write-Host "  $issue" -ForegroundColor Yellow
        }
        Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
        $FailureCount.Value++
    }
}

$repoRoot = (Get-Item $PSScriptRoot).Parent.FullName
$sourceRoots = @('Runtime', 'Editor', 'Tests', 'Samples~', 'Shaders', 'Styles', 'URP', 'docs', 'scripts')

if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-ErrorMsg 'git is required to compute changed files.'
    exit 1
}

$failureCount = 0
$availableNodeTools = @{}
$oxfmtAvailable = $false
$script:NodeDependencyRepairAttempted = $false
$script:NodeDependencyRepairSucceeded = $false

$candidatePaths = if (-not [string]::IsNullOrWhiteSpace($PathList)) {
    Get-PathListEntries -RepoRoot $repoRoot -PathList $PathList
}
elseif ($null -ne $Paths -and $Paths.Count -gt 0) {
    $resolved = @($Paths)
    if ($null -ne $AdditionalPaths -and $AdditionalPaths.Count -gt 0) {
        $resolved += $AdditionalPaths
    }
    $resolved
}
else {
    Get-GitChangedPaths -RepoRoot $repoRoot
}

$dedupedPaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$relativePaths = New-Object System.Collections.Generic.List[string]

foreach ($candidate in $candidatePaths) {
    $fullCandidate = [IO.Path]::GetFullPath($candidate, $repoRoot)
    $relative = ConvertTo-GitRelativePosixPath -Path $fullCandidate -RepoRoot $repoRoot
    if ($null -eq $relative) { throw "Preflight target is outside the repository: $candidate" }
    if ($null -eq $relative -or [string]::IsNullOrWhiteSpace($relative) -or $relative -eq '.') {
        continue
    }

    if ($dedupedPaths.Add($relative)) {
        $relativePaths.Add($relative) | Out-Null
    }
}

$explicitSelection = (-not [string]::IsNullOrWhiteSpace($PathList)) -or ($null -ne $Paths -and $Paths.Count -gt 0)
$initiallyUnstagedPaths = $null
if ($relativePaths.Count -gt 0) {
    $safetyScope = Get-PreflightSafetyPaths -RepoRoot $repoRoot -Paths @($relativePaths) -IncludeGenerated -CheckDestinations:$Fix
    $queryScope = if ($explicitSelection) { @($safetyScope) } else { $null }
    $initiallyUnstagedPaths = Get-GitUnstagedOrUntrackedPaths -RepoRoot $repoRoot -PathScope $queryScope
    if ($Fix) { Add-PreflightPhysicalAliases -RepoRoot $repoRoot -Scope $safetyScope -DirtyPaths $initiallyUnstagedPaths }
    $null = Get-GitStagedPaths -RepoRoot $repoRoot
    $script:PreflightWriteSafety = @{ RepoRoot = $repoRoot; Scope = $safetyScope; WholeRepository = -not $explicitSelection }
}

$selectedRenameMetadataSources = [System.Collections.Generic.HashSet[string]]::new($dedupedPaths.Comparer)
if ($explicitSelection -and $dedupedPaths.Count -gt 0) {
    $renameFields = @(Invoke-GitPathList -RepoRoot $repoRoot -Arguments @('diff', '--cached', '--name-status', '-z', '--find-renames', '--diff-filter=R'))
    if ($renameFields.Count % 3 -ne 0) { throw 'Git returned an incomplete staged rename record.' }
    for ($renameIndex = 0; $renameIndex -lt $renameFields.Count; $renameIndex += 3) {
        if ($renameFields[$renameIndex] -notmatch '^R[0-9]{1,3}$') { throw 'Git returned an invalid staged rename status.' }
        $renameSource = $renameFields[$renameIndex + 1]
        $renameDestination = $renameFields[$renameIndex + 2]
        $selectedDestination = $dedupedPaths.Contains($renameDestination) -or
            ($renameDestination -match '\.meta$' -and $dedupedPaths.Contains(($renameDestination -replace '\.meta$', '')))
        if (-not $selectedDestination) { continue }
        if ($renameSource -match '\.cs\.meta$') { [void]$selectedRenameMetadataSources.Add($renameSource) }
    }
}

$deletedCsharpMetaPaths = @(Invoke-GitPathList -RepoRoot $repoRoot -Arguments @('diff', '--cached', '--no-renames', '--name-only', '-z', '--diff-filter=D') | Where-Object {
        $_ -match '\.cs\.meta$' -and
        (Test-MetaRequiredPath -RelativePath ($_ -replace '\.meta$', '')) -and
        (-not $explicitSelection -or $dedupedPaths.Contains($_) -or $dedupedPaths.Contains(($_ -replace '\.meta$', '')) -or $selectedRenameMetadataSources.Contains($_))
    })

Test-GitPushConfig -RepoRoot $repoRoot -FailureCount ([ref]$failureCount) -Fix:$Fix
Test-StrayArtifactFiles -RepoRoot $repoRoot -FailureCount ([ref]$failureCount) -Fix:$Fix

if ($relativePaths.Count -eq 0 -and $deletedCsharpMetaPaths.Count -eq 0) {
    if ($failureCount -gt 0) {
        Write-Host "[agent-preflight] Failed with $failureCount check group(s) reporting issues." -ForegroundColor Red
        exit 1
    }
    Write-Host '[agent-preflight] No changed files detected. Nothing to validate.' -ForegroundColor Green
    exit 0
}

Write-Info "Detected $($relativePaths.Count) changed path(s)."

$llmFiles = @($relativePaths | Where-Object { $_ -like '.llm/*' })
$llmSizeTargets = @(
    $relativePaths | Where-Object {
        $_ -eq '.llm/context.md' -or $_ -like '.llm/skills/*.md' -or $_ -like '.llm/references/*.md'
    }
)
$oxfmtTargets = @(
    $relativePaths | Where-Object {
        $_ -like '*.md' -or
        $_ -like '*.markdown' -or
        $_ -like '*.json' -or
        $_ -like '*.jsonc' -or
        $_ -like '*.asmdef' -or
        $_ -like '*.asmref' -or
        $_ -like '*.yml' -or
        $_ -like '*.yaml' -or
        $_ -like '*.js' -or
        $_ -like '*.jslib'
    }
)
$markdownTargets = @(
    $relativePaths | Where-Object {
        $_ -like '*.md' -or $_ -like '*.markdown'
    }
)
$spellingTargets = @(
    $relativePaths | Where-Object {
        $_ -like '*.md' -or
        $_ -like '*.markdown' -or
        $_ -like '*.json' -or
        $_ -like '*.jsonc' -or
        $_ -like '*.asmdef' -or
        $_ -like '*.asmref' -or
        $_ -like '*.yml' -or
        $_ -like '*.yaml' -or
        $_ -like '*.js' -or
        $_ -like '*.cs'
    }
)
$csharpTargets = @($relativePaths | Where-Object { $_ -like '*.cs' })
# CSharpier also formats XML and MSBuild files; CI checks the whole repository.
# Keep formatter targets separate because C# source checks must not receive XML paths.
$csharpierTargets = @($relativePaths | Where-Object {
        $_ -match '\.(cs|xml|config|csproj|props|targets|slnx|xaml|axaml)$'
    })
$testFiles = @($csharpTargets | Where-Object { $_ -like 'Tests/*.cs' })
$metaRelevantPaths = @($relativePaths | Where-Object { Test-MetaRequiredPath -RelativePath $_ })
$eolTargets = @($relativePaths)
$cspellConfigChanged = $dedupedPaths.Contains('cspell.json')
$lintErrorCodeContractTargets = @(
    $relativePaths | Where-Object {
        $_ -match '^(scripts/lint-[^/]+\.(ps1|js)|scripts/tests/test-lint-[^/]+\.(ps1|js|sh)|\.githooks/[^/]+|scripts/validate-lint-error-codes\.ps1|scripts/tests/test-validate-lint-error-codes\.ps1|cspell\.json)$'
    }
)

$requiredNodeTools = [ordered]@{}
if ($markdownTargets.Count -gt 0) {
    $requiredNodeTools['markdownlint'] = 'markdownlint validation for changed Markdown files'
}
if ($spellingTargets.Count -gt 0) {
    $requiredNodeTools['cspell'] = 'spelling validation for changed Markdown/JSON/YAML/JavaScript/C# files'
}

if ($oxfmtTargets.Count -gt 0) {
    Write-Host '[agent-preflight] Verifying repo-local oxfmt...' -ForegroundColor Blue
    $oxfmtAvailable = Test-OxfmtAvailable -RepoRoot $repoRoot -Fix:$Fix -FailureCount ([ref]$failureCount)
}

if ($requiredNodeTools.Count -gt 0) {
    Write-Host '[agent-preflight] Verifying local npm hook tools...' -ForegroundColor Blue
    foreach ($toolName in $requiredNodeTools.Keys) {
        $availableNodeTools[$toolName] = Test-NodeToolAvailable `
            -RepoRoot $repoRoot `
            -ToolName $toolName `
            -Purpose $requiredNodeTools[$toolName] `
            -Fix:$Fix `
            -FailureCount ([ref]$failureCount)
    }
}

if ($metaRelevantPaths.Count -gt 0 -and -not (Invoke-EnsureNoIndexLock)) {
    if ($Fix) {
        Write-WarningMsg 'index.lock still held after waiting; auto-stage operations may fail if contention persists.'
    }
    else {
        Write-WarningMsg 'index.lock is currently held by another process. Read-only checks can pass while commit-time auto-stage fails. Close competing git tools and run npm run agent:preflight:fix before committing.'
    }
}

if ($llmSizeTargets.Count -gt 0) {
    Write-Host '[agent-preflight] Checking changed skill/reference/context file sizes...' -ForegroundColor Blue
    $failOnCritical = -not $AllowCriticalSkillSize
    & (Join-Path $repoRoot 'scripts/lint-skill-sizes.ps1') -Paths $llmSizeTargets -FailOnCritical:$failOnCritical -VerboseOutput:$VerboseOutput
    if ($LASTEXITCODE -ne 0) {
        $failureCount++
    }
}

if ($llmFiles.Count -gt 0) {
    Write-Host '[agent-preflight] Validating LLM instruction consistency...' -ForegroundColor Blue
    $canRunLlmFix = $true
    if ($Fix) {
        $canRunLlmFix = Test-CanRunWholeFileAutoFix `
            -Paths @('.llm/context.md', '.llm/skills/index.md', '.agents/skills', '.claude/skills') `
            -InitiallyUnstagedPaths $initiallyUnstagedPaths `
            -Context 'LLM instruction auto-fix' `
            -Phase 'before'
    }

    if (-not $canRunLlmFix) {
        $failureCount++
    }
    else {
        & (Join-Path $repoRoot 'scripts/lint-llm-instructions.ps1') -Fix:$Fix -VerboseOutput:$VerboseOutput
        if ($LASTEXITCODE -ne 0) {
            $failureCount++
        }
        elseif ($Fix) {
            if (-not (Add-PathsToGitIndexWithRetry `
                        -RepoRoot $repoRoot `
                        -Paths @('.llm/context.md', '.llm/skills/index.md') `
                        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                        -Context 'LLM instruction auto-fix')) {
                $failureCount++
            }
        }
    }
}

if ($csharpTargets.Count -gt 0) {
    Test-LicenseYearHeaders `
        -RepoRoot $repoRoot `
        -Paths $csharpTargets `
        -FailureCount ([ref]$failureCount) `
        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
        -Fix:$Fix
}

if ($oxfmtTargets.Count -gt 0) {
    if ($oxfmtAvailable) {
        if ($Fix) {
            Write-Host '[agent-preflight] Formatting changed Markdown/JSON/YAML/JavaScript files with oxfmt...' -ForegroundColor Blue
            if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                        -RepoRoot $repoRoot `
                        -Paths $oxfmtTargets `
                        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                        -Context 'oxfmt formatting')) {
                $failureCount++
            }
            else {
                $oxfmtExit = Invoke-OxfmtOnPaths `
                    -RepoRoot $repoRoot `
                    -Arguments @('--write') `
                    -Paths $oxfmtTargets
                if ($oxfmtExit -ne 0) {
                    Write-ErrorMsg "oxfmt formatting failed with exit code $oxfmtExit."
                    $failureCount++
                }
                else {
                    $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                    $stagedOxfmtTargets = @($oxfmtTargets | Where-Object { $stagedPaths.Contains($_) })
                    if ($stagedOxfmtTargets.Count -gt 0) {
                        if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedOxfmtTargets -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'oxfmt formatting')) {
                            Write-ErrorMsg 'Failed to stage oxfmt-formatted files. Git index.lock contention or another git error is likely.'
                            foreach ($path in $stagedOxfmtTargets) {
                                Write-Host "  $path" -ForegroundColor Yellow
                            }
                            Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                            $failureCount++
                        }
                    }
                }
            }
        }
        else {
            Write-Host '[agent-preflight] Checking changed Markdown/JSON/YAML/JavaScript formatting with oxfmt...' -ForegroundColor Blue
            $oxfmtExit = Invoke-OxfmtOnPaths `
                -RepoRoot $repoRoot `
                -Arguments @('--check') `
                -Paths $oxfmtTargets
            if ($oxfmtExit -ne 0) {
                Write-ErrorMsg 'oxfmt found formatting issues in changed files.'
                Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
                $failureCount++
            }
        }
    }
}

if ($markdownTargets.Count -gt 0) {
    if ($availableNodeTools.ContainsKey('markdownlint') -and $availableNodeTools['markdownlint']) {
        if ($Fix) {
            if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                        -RepoRoot $repoRoot `
                        -Paths $markdownTargets `
                        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                        -Context 'Markdown fixes')) {
                $failureCount++
            }
            else {
                Write-Host '[agent-preflight] Adding missing Markdown fence languages where inferable...' -ForegroundColor Blue
                $markdownFenceFixExit = 0
                & (Join-Path $repoRoot 'scripts/fix-markdown-fence-languages.ps1') -Paths $markdownTargets -VerboseOutput:$VerboseOutput
                $markdownFenceFixExit = $LASTEXITCODE
                if ($markdownFenceFixExit -ne 0) {
                    Write-ErrorMsg "Markdown fence language auto-fix failed with exit code $markdownFenceFixExit."
                    $failureCount++
                }
                else {
                    $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                    $stagedMarkdownTargets = @($markdownTargets | Where-Object { $stagedPaths.Contains($_) })
                    if ($stagedMarkdownTargets.Count -gt 0) {
                        if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedMarkdownTargets -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'Markdown fence language fixes')) {
                            Write-ErrorMsg 'Failed to stage Markdown fence language fixes. Git index.lock contention or another git error is likely.'
                            foreach ($path in $stagedMarkdownTargets) {
                                Write-Host "  $path" -ForegroundColor Yellow
                            }
                            Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                            $failureCount++
                        }
                    }
                }

                Write-Host '[agent-preflight] Auto-fixing changed Markdown files with markdownlint...' -ForegroundColor Blue
                $markdownFixExit = Invoke-NodeToolOnPaths `
                    -RepoRoot $repoRoot `
                    -ToolName 'markdownlint' `
                    -Arguments @('--fix', '--config', '.markdownlint.json', '--ignore-path', '.markdownlintignore') `
                    -Paths $markdownTargets `
                    -SuppressOutput
                if ($markdownFixExit -ne 0) {
                    Write-Info "markdownlint --fix exited $markdownFixExit; final validation will report remaining issues."
                }

                $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                $stagedMarkdownTargets = @($markdownTargets | Where-Object { $stagedPaths.Contains($_) })
                if ($stagedMarkdownTargets.Count -gt 0) {
                    if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedMarkdownTargets -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'markdownlint fixes')) {
                        Write-ErrorMsg 'Failed to stage markdownlint-fixed files. Git index.lock contention or another git error is likely.'
                        foreach ($path in $stagedMarkdownTargets) {
                            Write-Host "  $path" -ForegroundColor Yellow
                        }
                        Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                        $failureCount++
                    }
                }
            }
        }

        Write-Host '[agent-preflight] Linting changed Markdown files with markdownlint...' -ForegroundColor Blue
        $markdownLintExit = Invoke-NodeToolOnPaths `
            -RepoRoot $repoRoot `
            -ToolName 'markdownlint' `
            -Arguments @('--config', '.markdownlint.json', '--ignore-path', '.markdownlintignore') `
            -Paths $markdownTargets
        if ($markdownLintExit -ne 0) {
            Write-ErrorMsg 'markdownlint found issues in changed Markdown files.'
            Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
            $failureCount++
        }
    }
}

if ($dedupedPaths.Contains('CHANGELOG.md')) {
    Write-Host '[agent-preflight] Validating changed CHANGELOG.md semantics...' -ForegroundColor Blue
    & (Join-Path $repoRoot 'scripts/lint-changelog.ps1') -ChangelogPath (Join-Path $repoRoot 'CHANGELOG.md') -VerboseOutput:$VerboseOutput
    if ($LASTEXITCODE -ne 0) {
        Write-ErrorMsg 'CHANGELOG.md semantic validation failed. Correct the reported entries and re-run preflight.'
        $failureCount++
    }
}

if ($spellingTargets.Count -gt 0) {
    Write-Host '[agent-preflight] Checking spelling on changed spell-checkable files...' -ForegroundColor Blue
    if (-not $availableNodeTools.ContainsKey('cspell') -or -not $availableNodeTools['cspell']) {
        Write-Info 'Skipping cspell execution because the required npm tool availability check already failed.'
    }
    else {
        $spellingFileList = $null
        try {
            $spellingFileList = [System.IO.Path]::GetTempFileName()
            # ABSOLUTE paths, deliberately. cspell resolves --file-list entries relative to the
            # LIST FILE's directory, not the working directory, and this list lives in the system
            # temp directory -- so repo-relative entries became /tmp/<path>, every one was reported
            # "File not found", and the step checked zero files while printing a clean summary.
            # Measured: a misspelling in a changed C# file passed here and failed in CI.
            $spellingAbsolute = @(
                $spellingTargets | ForEach-Object { Join-Path -Path $repoRoot -ChildPath $_ }
            )
            Set-Content -LiteralPath $spellingFileList -Value $spellingAbsolute -Encoding UTF8
        }
        catch {
            Write-ErrorMsg "Failed to prepare temporary spelling file list: $($_.Exception.Message)"
            $failureCount++
        }

        if ($null -ne $spellingFileList) {
            try {
                Push-Location $repoRoot
                try {
                    # Capture cspell output so we can (a) surface it
                    # verbatim to the caller and (b) extract lint-error-
                    # code-shaped unknown tokens and print a copy-pasteable
                    # cspell.json patch. This makes the agent preflight
                    # the EARLIEST point at which a new lint-error-code
                    # family without a cspell entry is caught — before
                    # any hook runs.
                    $spellingOutput = & node (Join-Path $repoRoot 'scripts/run-node-bin.js') cspell lint --no-must-find-files --no-progress --show-suggestions --file-list $spellingFileList 2>&1
                    $spellingExit = $LASTEXITCODE
                    foreach ($line in $spellingOutput) { Write-Host $line }
                    if ($spellingExit -ne 0) {
                        Write-ErrorMsg 'Spelling errors detected in changed spell-checkable files.'
                        $unknownPrefixes = @()
                        foreach ($line in $spellingOutput) {
                            $text = [string]$line
                            # Width: unbounded (>=2) because cspell never
                            # emits monster tokens and a narrow upper
                            # bound (originally 5) let prefixes longer
                            # than 5 chars slip past the patch emitter —
                            # the exact fragility reviewed in P0-3.
                            $codeMatch = [regex]::Match($text, 'Unknown word \(([A-Z]{2,})\)')
                            if ($codeMatch.Success) {
                                $unknownPrefixes += $codeMatch.Groups[1].Value
                            }
                        }
                        $unknownPrefixes = @($unknownPrefixes | Sort-Object -Unique)
                        if ($unknownPrefixes.Count -gt 0) {
                            Write-Host ''
                            Write-Host '=== Detected unregistered lint-error-code prefix(es) ===' -ForegroundColor Red
                            Write-Host 'Copy-paste this patch into the root "words" array in cspell.json' -ForegroundColor Yellow
                            Write-Host '(append each quoted prefix as a new array element):' -ForegroundColor Yellow
                            Write-Host ''
                            foreach ($prefix in $unknownPrefixes) {
                                Write-Host ('    "{0}",' -f $prefix) -ForegroundColor White
                            }
                            Write-Host ''
                            Write-Host 'See scripts/validate-lint-error-codes.ps1 for the contract that' -ForegroundColor Cyan
                            Write-Host 'enforces this requirement once the prefix is registered.' -ForegroundColor Cyan
                            Write-Host ''
                        }
                        Write-Host 'Run: npm run lint:spelling' -ForegroundColor Cyan
                        $failureCount++
                    }
                }
                finally {
                    Pop-Location
                }
            }
            finally {
                Remove-Item -LiteralPath $spellingFileList -ErrorAction SilentlyContinue
            }
        }
    }
}

if ($cspellConfigChanged) {
    Write-Host '[agent-preflight] Validating cspell.json configuration...' -ForegroundColor Blue
    if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
        Write-ErrorMsg 'Node.js is required to validate cspell.json. Install Node.js/npm and run npm install.'
        $failureCount++
    }
    else {
        if ($Fix) {
            if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                        -RepoRoot $repoRoot `
                        -Paths @('cspell.json') `
                        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                        -Context 'cspell.json configuration fixes')) {
                $failureCount++
            }
            else {
                Push-Location $repoRoot
                try {
                    $cspellFixOutput = & node (Join-Path $repoRoot 'scripts/lint-cspell-config.js') --fix 2>&1
                    $cspellFixExit = $LASTEXITCODE
                    foreach ($line in $cspellFixOutput) { Write-Host $line }
                }
                finally {
                    Pop-Location
                }

                if ($cspellFixExit -ne 0) {
                    Write-ErrorMsg "cspell.json configuration auto-fix failed with exit code $cspellFixExit."
                    $failureCount++
                }
                else {
                    if ($oxfmtAvailable) {
                        $cspellOxfmtExit = Invoke-OxfmtOnPaths `
                            -RepoRoot $repoRoot `
                            -Arguments @('--write') `
                            -Paths @('cspell.json')
                        if ($cspellOxfmtExit -ne 0) {
                            Write-ErrorMsg "oxfmt formatting failed for cspell.json after configuration auto-fix with exit code $cspellOxfmtExit."
                            $failureCount++
                        }
                    }

                    $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                    if ($stagedPaths.Contains('cspell.json')) {
                        if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths @('cspell.json') -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'cspell.json configuration fixes')) {
                            Write-ErrorMsg 'Failed to stage cspell.json after configuration auto-fix. Git index.lock contention or another git error is likely.'
                            Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                            $failureCount++
                        }
                    }
                }
            }
        }

        Push-Location $repoRoot
        try {
            $cspellConfigOutput = & node (Join-Path $repoRoot 'scripts/lint-cspell-config.js') 2>&1
            $cspellConfigExit = $LASTEXITCODE
            foreach ($line in $cspellConfigOutput) { Write-Host $line }
        }
        finally {
            Pop-Location
        }

        if ($cspellConfigExit -ne 0) {
            Write-ErrorMsg 'cspell.json configuration issues detected.'
            Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
            $failureCount++
        }
    }
}

if ($lintErrorCodeContractTargets.Count -gt 0) {
    Write-Host '[agent-preflight] Validating lint-error-code cspell coverage...' -ForegroundColor Blue
    & (Join-Path $repoRoot 'scripts/validate-lint-error-codes.ps1') -VerboseOutput:$VerboseOutput
    if ($LASTEXITCODE -ne 0) {
        $failureCount++
    }
}

if ($eolTargets.Count -gt 0) {
    if ($Fix) {
        Write-Host '[agent-preflight] Normalizing line endings on changed files...' -ForegroundColor Blue
        $plannedEolPathList = [System.IO.Path]::GetTempFileName()
        Push-Location $repoRoot
        try {
            & (Join-Path $repoRoot 'scripts/normalize-eol.ps1') -DryRun -ModifiedPathList $plannedEolPathList -Paths $eolTargets
            $normalizeEolDryRunExit = $LASTEXITCODE
        }
        finally {
            Pop-Location
        }

        if ($normalizeEolDryRunExit -ne 0 -and $normalizeEolDryRunExit -ne 2) {
            $failureCount++
        }
        elseif ($normalizeEolDryRunExit -eq 2) {
            $plannedEolText = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($plannedEolPathList))
            $plannedEolTargets = @(Split-NulPathText -Text $plannedEolText)
            if ($plannedEolTargets.Count -eq 0) {
                Write-ErrorMsg 'EOL normalization reported changes without identifying any paths.'
                $failureCount++
            }
            elseif (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                        -RepoRoot $repoRoot `
                        -Paths $plannedEolTargets `
                        -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                        -Context 'EOL normalization')) {
                $failureCount++
            }
            else {
                Push-Location $repoRoot
                try {
                    & (Join-Path $repoRoot 'scripts/normalize-eol.ps1') -Paths $plannedEolTargets
                    $normalizeEolExit = $LASTEXITCODE
                }
                finally {
                    Pop-Location
                }

                if ($normalizeEolExit -ne 0) {
                    $failureCount++
                }
                else {
                    $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                    $stagedEolTargets = @($plannedEolTargets | Where-Object { $stagedPaths.Contains($_) })
                    if ($stagedEolTargets.Count -gt 0) {
                        if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedEolTargets -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'EOL normalization')) {
                            Write-ErrorMsg 'Failed to stage EOL-normalized files. Git index.lock contention or another git error is likely.'
                            foreach ($path in $stagedEolTargets) {
                                Write-Host "  $path" -ForegroundColor Yellow
                            }
                            Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                            $failureCount++
                        }
                    }
                }
            }
        }

        Remove-Item -LiteralPath $plannedEolPathList -ErrorAction SilentlyContinue
    }

    Write-Host '[agent-preflight] Checking line endings on changed files...' -ForegroundColor Blue
    Push-Location $repoRoot
    try {
        & (Join-Path $repoRoot 'scripts/check-eol.ps1') -VerboseOutput:$VerboseOutput -Paths $eolTargets
        $checkEolExit = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($checkEolExit -ne 0) {
        Write-ErrorMsg 'Line ending issues detected in changed files.'
        Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
        $failureCount++
    }
}

if ($testFiles.Count -gt 0) {
    if ($Fix) {
        Write-Host '[agent-preflight] Auto-fixing Unity null assertions in changed tests...' -ForegroundColor Blue
        if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                    -RepoRoot $repoRoot `
                    -Paths $testFiles `
                    -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                    -Context 'Unity null assertion fixes')) {
            $failureCount++
        }
        else {
            & (Join-Path $repoRoot 'scripts/lint-tests.ps1') -FixNullChecks -Paths $testFiles
            if ($LASTEXITCODE -ne 0) {
                $failureCount++
            }
            else {
                $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                $stagedTestFiles = @($testFiles | Where-Object { $stagedPaths.Contains($_) })
                if ($stagedTestFiles.Count -gt 0) {
                    if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedTestFiles -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'Unity null assertion fixes')) {
                        Write-ErrorMsg 'Failed to stage Unity null assertion fixes. Git index.lock contention, pre-existing unstaged hunks, or another git error is likely.'
                        foreach ($path in $stagedTestFiles) {
                            Write-Host "  $path" -ForegroundColor Yellow
                        }
                        Write-Host 'Close other git operations or commit/stash unstaged hunks, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                        $failureCount++
                    }
                }
            }
        }
    }

    Write-Host '[agent-preflight] Running test linter on changed tests...' -ForegroundColor Blue
    & (Join-Path $repoRoot 'scripts/lint-tests.ps1') -Paths $testFiles -VerboseOutput:$VerboseOutput
    if ($LASTEXITCODE -ne 0) {
        $failureCount++
    }
}

if ($csharpierTargets.Count -gt 0) {
    if ($Fix) {
        Write-Host '[agent-preflight] Formatting changed C#/MSBuild/XML files with CSharpier...' -ForegroundColor Blue
        if (-not (Test-CanRunWholeFileAutoFixOnStagedTargets `
                    -RepoRoot $repoRoot `
                    -Paths $csharpierTargets `
                    -InitiallyUnstagedPaths $initiallyUnstagedPaths `
                    -Context 'CSharpier formatting')) {
            $failureCount++
        }
        else {
            & (Join-Path $repoRoot 'scripts/lint-csharp-format.ps1') -Fix -SkipWhenUnavailable -Paths $csharpierTargets -VerboseOutput:$VerboseOutput
            if ($LASTEXITCODE -ne 0) {
                $failureCount++
            }
            else {
                $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
                # $csharpierTargets, not $csharpTargets: CSharpier just reformatted the MSBuild
                # project files too, and re-staging only the .cs ones left a reformatted .csproj
                # out of the index -- so the next commit would push the unformatted copy and fail
                # the very CI format leg this scope widening was meant to catch.
                $stagedCSharpFiles = @($csharpierTargets | Where-Object { $stagedPaths.Contains($_) })
                if ($stagedCSharpFiles.Count -gt 0) {
                    if (-not (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $stagedCSharpFiles -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'CSharpier formatting')) {
                        Write-ErrorMsg 'Failed to stage CSharpier formatting fixes. Git index.lock contention, pre-existing unstaged hunks, or another git error is likely.'
                        foreach ($path in $stagedCSharpFiles) {
                            Write-Host "  $path" -ForegroundColor Yellow
                        }
                        Write-Host 'Close other git operations or commit/stash unstaged hunks, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                        $failureCount++
                    }
                }
            }
        }
    }

    Write-Host '[agent-preflight] Checking CSharpier formatting on changed C#/MSBuild/XML files...' -ForegroundColor Blue
    & (Join-Path $repoRoot 'scripts/lint-csharp-format.ps1') -SkipWhenUnavailable -Paths $csharpierTargets -VerboseOutput:$VerboseOutput
    if ($LASTEXITCODE -ne 0) {
        $failureCount++
    }

    if ($csharpTargets.Count -gt 0) {
        Write-Host '[agent-preflight] Checking duplicate using directives on changed C# files...' -ForegroundColor Blue
        Push-Location $repoRoot
        try {
            & (Join-Path $repoRoot 'scripts/lint-duplicate-usings.ps1') -Paths $csharpTargets
            if ($LASTEXITCODE -ne 0) {
                $failureCount++
            }
        }
        finally {
            Pop-Location
        }
    }

    # The compiler-input DLLs are committed and CI compares them byte-for-byte against a Release build
    # of the sources beside them, so an analyzer edit without a rebuild is a ~10 minute round trip to
    # discover -- and CSharpier reformatting the source is enough to trigger it. Gated on the sources
    # actually changing, because the check costs a Release build of the compiler-input projects.
    # $relativePaths, not $csharpTargets: the latter is *.cs only, so a .csproj edit -- a package
    # pin, a payload setting -- changes the built assembly while never entering this gate
    # (Bugbot, PR #555). Anything under a compiler-input project counts.
    $analyzerSourceTargets = @($relativePaths | Where-Object {
            $_ -like 'Generator~/WallstopStudios.UnityHelpers.Analyzers/*' -or
            $_ -like 'Generator~/WallstopStudios.UnityHelpers.Proto.Generator/*' -or
            $_ -like 'Generator~/WallstopStudios.UnityHelpers.OdinMigration.Generator/*' -or
            $_ -like 'Generator~/WallstopStudios.UnityHelpers.Enum.Generator/*'
        })
    if ($analyzerSourceTargets.Count -gt 0 -and $Fix -and -not (Test-CanRunWholeFileAutoFix -Paths @('Runtime/Analyzers') -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'shipped analyzer rebuild')) {
        $failureCount++
    }
    elseif ($analyzerSourceTargets.Count -gt 0) {
        Write-Host '[agent-preflight] Rebuilding the shipped analyzer assemblies (their sources changed)...' -ForegroundColor Blue
        Push-Location $repoRoot
        try {
            $analyzerArgs = @('scripts/verify-shipped-analyzers.js')
            if ($Fix) {
                $analyzerArgs += '--fix'
            }
            & node @analyzerArgs
            if ($LASTEXITCODE -ne 0) {
                $failureCount++
            }
            elseif ($Fix) {
                # --name-only -z, not --porcelain: the helper splits on NUL and porcelain would
                # hand back " M <path>" rather than a path.
                $rebuilt = @(Invoke-GitPathList -RepoRoot $repoRoot -Arguments @('diff', '--name-only', '-z', '--', 'Runtime/Analyzers'))
                if ($rebuilt.Count -gt 0) {
                    $null = Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $rebuilt -InitiallyUnstagedPaths $initiallyUnstagedPaths -Context 'shipped analyzer rebuild'
                }
            }
        }
        finally {
            Pop-Location
        }
    }

    $regionViolations = New-Object System.Collections.Generic.List[string]
    $regionViolationSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
    $stagedCSharpTargets = @($csharpTargets | Where-Object { $stagedPaths.Contains($_) })
    foreach ($violation in @(Get-StagedRegionViolations -RepoRoot $repoRoot -Paths $stagedCSharpTargets)) {
        if ($regionViolationSet.Add($violation)) {
            $regionViolations.Add($violation) | Out-Null
        }
    }

    foreach ($path in $csharpTargets) {
        $fullPath = Join-Path -Path $repoRoot -ChildPath $path
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            continue
        }

        $matches = Select-String -LiteralPath $fullPath -Pattern '^\s*#\s*(region|endregion)' -CaseSensitive:$false
        foreach ($match in $matches) {
            $violation = "${path}:$($match.LineNumber): $($match.Line.Trim())"
            if ($regionViolationSet.Add($violation)) {
                $regionViolations.Add($violation) | Out-Null
            }
        }
    }

    if ($regionViolations.Count -gt 0) {
        Write-ErrorMsg 'Forbidden #region/#endregion directives detected in changed C# files:'
        foreach ($violation in $regionViolations) {
            Write-Host "  $violation" -ForegroundColor Yellow
        }
        $failureCount++
    }
}

if ($metaRelevantPaths.Count -gt 0) {
    Write-Host '[agent-preflight] Checking Unity .meta coverage for changed paths...' -ForegroundColor Blue

    $missingMetaTargets = New-Object System.Collections.Generic.List[string]
    $dirSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

    foreach ($path in $metaRelevantPaths) {
        $fullPath = Join-Path -Path $repoRoot -ChildPath $path
        if (-not (Test-Path -LiteralPath $fullPath)) {
            continue
        }

        if (-not (Test-Path -LiteralPath "$fullPath.meta")) {
            $missingMetaTargets.Add($path) | Out-Null
        }

        $directory = if (Test-Path -LiteralPath $fullPath -PathType Container) {
            $path
        }
        else {
            Split-Path -Path $path -Parent
        }

        while (-not [string]::IsNullOrWhiteSpace($directory) -and $directory -ne '.') {
            if ($sourceRoots -contains $directory) {
                break
            }

            $dirSet.Add($directory) | Out-Null
            $directory = Split-Path -Path $directory -Parent
        }
    }

    foreach ($directory in $dirSet) {
        $dirPath = Join-Path -Path $repoRoot -ChildPath $directory
        if (-not (Test-Path -LiteralPath $dirPath -PathType Container)) {
            continue
        }

        if (-not (Test-Path -LiteralPath "$dirPath.meta")) {
            $missingMetaTargets.Add($directory) | Out-Null
        }
    }

    if ($missingMetaTargets.Count -gt 0 -and $Fix) {
        foreach ($target in ($missingMetaTargets | Sort-Object -Unique)) {
            Assert-PreflightWriteScope -Paths @($target + '.meta')
            if (-not (New-UnityMetaFile -RepoRoot $repoRoot -RelativePath $target)) {
                Write-ErrorMsg "Failed to auto-generate .meta for: $target"
                $failureCount++
            }
        }

        # Re-check after generation
        $remaining = @()
        foreach ($target in ($missingMetaTargets | Sort-Object -Unique)) {
            $targetPath = Join-Path -Path $repoRoot -ChildPath $target
            if (-not (Test-Path -LiteralPath "$targetPath.meta")) {
                $remaining += $target
            }
        }

        $missingMetaTargets = New-Object System.Collections.Generic.List[string]
        foreach ($target in $remaining) {
            $missingMetaTargets.Add($target) | Out-Null
        }
    }

    if ($missingMetaTargets.Count -gt 0) {
        Write-ErrorMsg 'Missing .meta files detected for changed paths:'
        foreach ($target in ($missingMetaTargets | Sort-Object -Unique)) {
            Write-Host "  $target" -ForegroundColor Yellow
        }
        Write-Host 'Run: npm run agent:preflight:fix' -ForegroundColor Cyan
        $failureCount++
    }

        $stagedPaths = Get-GitStagedPaths -RepoRoot $repoRoot
    if ($stagedPaths.Count -gt 0) {
        $metaSafetyScope = Get-PreflightSafetyPaths -RepoRoot $repoRoot -Paths @($stagedPaths)
        $metaQueryScope = if ($explicitSelection) { @($metaSafetyScope) } else { $null }
        $unstagedOrUntrackedPaths = Get-GitUnstagedOrUntrackedPaths -RepoRoot $repoRoot -PathScope $metaQueryScope
        $unstagedMetaCompanionsSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)

        foreach ($stagedPath in $stagedPaths) {
            if (-not (Test-MetaRequiredPath -RelativePath $stagedPath)) {
                continue
            }

            $stagedFullPath = Join-Path -Path $repoRoot -ChildPath $stagedPath
            if (-not (Test-Path -LiteralPath $stagedFullPath)) {
                continue
            }

            $fileMetaPath = "$stagedPath.meta"
            $fileMetaFullPath = Join-Path -Path $repoRoot -ChildPath $fileMetaPath
            if (
                (Test-Path -LiteralPath $fileMetaFullPath) -and
                -not $stagedPaths.Contains($fileMetaPath) -and
                $unstagedOrUntrackedPaths.Contains($fileMetaPath)
            ) {
                $unstagedMetaCompanionsSet.Add($fileMetaPath) | Out-Null
            }

            $directory = if (Test-Path -LiteralPath $stagedFullPath -PathType Container) {
                $stagedPath
            }
            else {
                (Split-Path -Path $stagedPath -Parent).Replace('\', '/')
            }

            while (-not [string]::IsNullOrWhiteSpace($directory) -and $directory -ne '.') {
                if ($sourceRoots -contains $directory) {
                    break
                }

                $directoryMetaPath = "$directory.meta"
                $directoryMetaFullPath = Join-Path -Path $repoRoot -ChildPath $directoryMetaPath
                if (
                    (Test-Path -LiteralPath $directoryMetaFullPath) -and
                    -not $stagedPaths.Contains($directoryMetaPath) -and
                    $unstagedOrUntrackedPaths.Contains($directoryMetaPath)
                ) {
                    $unstagedMetaCompanionsSet.Add($directoryMetaPath) | Out-Null
                }

                $directory = Split-Path -Path $directory -Parent
                if (-not [string]::IsNullOrWhiteSpace($directory)) {
                    $directory = $directory.Replace('\', '/')
                }
            }
        }

        $unstagedMetaCompanions = @($unstagedMetaCompanionsSet | Sort-Object)
        if ($unstagedMetaCompanions.Count -gt 0) {
            if ($Fix) {
                Write-Host '[agent-preflight] Auto-staging unstaged .meta companions for staged files...' -ForegroundColor Blue
                if (Add-PathsToGitIndexWithRetry -RepoRoot $repoRoot -Paths $unstagedMetaCompanions -AllowInitiallyUnstaged -Context '.meta companion recovery') {
                    Write-Host "[agent-preflight] Staged $($unstagedMetaCompanions.Count) .meta companion file(s)." -ForegroundColor Green
                }
                else {
                    Write-ErrorMsg 'Failed to stage one or more .meta companion files. Git index.lock contention or another git error is likely.'
                    foreach ($metaPath in $unstagedMetaCompanions) {
                        Write-Host "  $metaPath" -ForegroundColor Yellow
                    }
                    Write-Host 'Close other git operations, then re-run npm run agent:preflight:fix.' -ForegroundColor Cyan
                    $failureCount++
                }
            }
            else {
                Write-ErrorMsg 'Unstaged .meta companion files detected for staged paths:'
                foreach ($metaPath in $unstagedMetaCompanions) {
                    Write-Host "  $metaPath" -ForegroundColor Yellow
                }
                Write-Host 'Run with -Fix to auto-stage these files (npm run agent:preflight:fix).' -ForegroundColor Cyan
                $failureCount++
            }
        }
    }
}

$csharpMetaShapePaths = @(@($relativePaths) + @($deletedCsharpMetaPaths) | Where-Object {
        $_ -match '\.cs(\.meta)?$' -and
        (Test-MetaRequiredPath -RelativePath ($_ -replace '\.meta$', ''))
    })
if ($csharpMetaShapePaths.Count -gt 0) {
    Write-Host '[agent-preflight] Checking C# Unity importer metadata...' -ForegroundColor Blue
    $shapePathsJson = ConvertTo-Json -InputObject @($csharpMetaShapePaths) -Compress -EscapeHandling EscapeNonAscii
    $shapeStartInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $shapeStartInfo.FileName = 'uv'
    $shapeStartInfo.UseShellExecute = $false
    $shapeStartInfo.WorkingDirectory = $repoRoot
    $shapeStartInfo.RedirectStandardInput = $true
    $shapeStartInfo.RedirectStandardOutput = $true
    $shapeStartInfo.RedirectStandardError = $true
    $shapeStartInfo.StandardInputEncoding = [System.Text.UTF8Encoding]::new($false)
    $shapeStartInfo.StandardOutputEncoding = [System.Text.UTF8Encoding]::new($false)
    $shapeStartInfo.StandardErrorEncoding = [System.Text.UTF8Encoding]::new($false)
    $shapeStartInfo.Environment['PYTHONIOENCODING'] = 'utf-8'
    foreach ($shapeArgument in @('run', '--quiet', '--project', (Join-Path $repoRoot 'scripts/python~'), '--locked', '--no-dev', '--group', 'metadata', 'python', (Join-Path $repoRoot 'scripts/lint_meta_files.py'), '--root', $repoRoot, '--stdin-paths', '--staged')) {
        [void]$shapeStartInfo.ArgumentList.Add($shapeArgument)
    }
    $shapeProcess = [System.Diagnostics.Process]::new()
    $shapeProcess.StartInfo = $shapeStartInfo
    try {
        [void]$shapeProcess.Start()
        $shapeOutputTask = $shapeProcess.StandardOutput.ReadToEndAsync()
        $shapeErrorTask = $shapeProcess.StandardError.ReadToEndAsync()
        $shapeProcess.StandardInput.WriteLine($shapePathsJson)
        $shapeProcess.StandardInput.Close()
        $shapeOutput = $shapeOutputTask.GetAwaiter().GetResult()
        $shapeError = $shapeErrorTask.GetAwaiter().GetResult()
        $shapeProcess.WaitForExit()
        if ($shapeOutput) { Write-Host -NoNewline $shapeOutput }
        if ($shapeError) { Write-Host -NoNewline $shapeError }
        $global:LASTEXITCODE = $shapeProcess.ExitCode
        if ($shapeProcess.ExitCode -ne 0) { $failureCount++ }
    }
    finally { $shapeProcess.Dispose() }
}


if ($failureCount -gt 0) {
    Write-Host "[agent-preflight] Failed with $failureCount check group(s) reporting issues." -ForegroundColor Red
    exit 1
}

Write-Host '[agent-preflight] All relevant changed-file checks passed.' -ForegroundColor Green
exit 0
