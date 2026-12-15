$script:UnityEditorPhaseOrdinal = 0

function Get-UnityEditorPhaseName {
    param([string[]]$Arguments = @())

    if ($Arguments -contains 'UhCiTestConfigurator.Apply') {
        return 'configure'
    }
    if ($Arguments -contains 'UnityHelpersPackageExporter.Export') {
        return 'export'
    }
    if ($Arguments -contains '-runTests') {
        return 'test'
    }
    return 'editor'
}

function New-UnityEditorPhaseContext {
    param(
        [Parameter(Mandatory = $true)][string]$Phase,
        [switch]$RequiresUdsStartup
    )

    $script:UnityEditorPhaseOrdinal++
    return [pscustomobject]@{
        Ordinal = $script:UnityEditorPhaseOrdinal
        InvocationId = [guid]::NewGuid().ToString('N')
        Phase = $Phase
        RequiresUdsStartup = [bool]$RequiresUdsStartup
    }
}

function Write-UnityEditorPhaseLine {
    param([Parameter(Mandatory = $true)][string]$Line)

    try {
        [Console]::Out.WriteLine($Line)
        [Console]::Out.Flush()
    } catch {
        Write-Host $Line
    }
}

function Write-UnityEditorPhaseBegin {
    param([Parameter(Mandatory = $true)]$Context)

    $uds = if ($Context.RequiresUdsStartup) { 'required' } else { 'none' }
    $line = '[uh-editor-phase-v1] begin ordinal={0} id={1} phase={2} uds={3}' -f `
        $Context.Ordinal, $Context.InvocationId, $Context.Phase, $uds
    Write-UnityEditorPhaseLine -Line $line
}

function Write-UnityEditorPhaseEnd {
    param([Parameter(Mandatory = $true)]$Context)

    $line = '[uh-editor-phase-v1] end ordinal={0} id={1} phase={2}' -f `
        $Context.Ordinal, $Context.InvocationId, $Context.Phase
    Write-UnityEditorPhaseLine -Line $line
}

function Wait-UnityEditorPhaseGate {
    param([Parameter(Mandatory = $true)]$Context)

    $gateDirectory = $env:UH_EDITOR_PHASE_GATE_DIR
    if ([string]::IsNullOrWhiteSpace($gateDirectory)) {
        return
    }
    $permitPath = Join-Path $gateDirectory ($Context.InvocationId + '.go')
    while (-not (Test-Path -LiteralPath $permitPath -PathType Leaf)) {
        Start-Sleep -Milliseconds 50
    }
    Remove-Item -LiteralPath $permitPath -Force -ErrorAction SilentlyContinue
}

function Invoke-UnityEditorPhase {
    param(
        [Parameter(Mandatory = $true)][string]$Phase,
        [switch]$RequiresUdsStartup,
        [Parameter(Mandatory = $true)][scriptblock]$Action
    )

    $context = New-UnityEditorPhaseContext -Phase $Phase -RequiresUdsStartup:$RequiresUdsStartup
    Write-UnityEditorPhaseBegin -Context $context
    try {
        if ($context.RequiresUdsStartup) {
            Wait-UnityEditorPhaseGate -Context $context
        }
        $result = & $Action
        return $result
    } finally {
        Write-UnityEditorPhaseEnd -Context $context
    }
}
