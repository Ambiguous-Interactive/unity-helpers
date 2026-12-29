function Get-UnityIdleEditorIsolationFixtures {
    param([string]$UnityVersion)

    if ($UnityVersion -match '^([0-9]+)\.' -and [long]$Matches[1] -ge 6000) {
        'WallstopStudios.UnityHelpers.Tests.Editor.Tools.BuildProfileSceneSyncTests'
    }
}

function Get-UnityMigrationIsolationFixtures {
    $namespace = 'WallstopStudios.UnityHelpers.Tests.Tools.OdinMigration.'
    foreach ($name in @('OdinMigrationApiTests', 'OdinMigrationBackupRecoveryTests',
            'OdinMigrationDictionaryImportVerificationTests', 'OdinMigrationDictionaryApplyIntegrationTests',
            'OdinMigrationApplyRecordTests')) {
        $namespace + $name
    }
}

function Get-UnityMigrationIsolationGroups {
    $reloadFixture = 'WallstopStudios.UnityHelpers.Tests.Tools.OdinMigration.OdinMigrationDictionaryApplyIntegrationTests'
    [pscustomobject]@{
        Name = 'Contracts'
        Fixtures = @(Get-UnityMigrationIsolationFixtures | Where-Object { $_ -cne $reloadFixture })
    }
    [pscustomobject]@{
        Name = 'OdinMigrationDictionaryApplyIntegrationTests'
        Fixtures = @($reloadFixture)
    }
}

function Assert-UnityCompilationFixtureResults {
    param([string]$Path, [string[]]$FixtureName)

    $arguments = @(
        'run', '--quiet', '--project', (Join-Path $PSScriptRoot '../../python~'), '--locked', '--no-dev',
        'python', (Join-Path $PSScriptRoot '../nunit_results.py'), '--isolated-fixtures', $Path
    ) + @($FixtureName)
    . (Join-Path $PSScriptRoot 'test-result-evidence.ps1')
    $uv = (Get-Command uv -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $verdict = Invoke-UnityEvidenceProcess -FilePath $uv -Arguments $arguments
    if ($verdict.ExitCode -ne 0) {
        if ([string]::IsNullOrWhiteSpace($verdict.StandardOutput)) {
            . (Join-Path $PSScriptRoot 'credential-redaction.ps1')
            $diagnostic = ConvertTo-UnitySafeLogText -Text $verdict.StandardError.TrimEnd()
            if ($diagnostic) { throw "$diagnostic (verifier exit $($verdict.ExitCode))" }
            throw "The isolated fixture verdict exited $($verdict.ExitCode)."
        }
        throw $verdict.StandardOutput.TrimEnd()
    }
}
