# Run after a Release build, on a machine with an interactive graphics session.
param([string]$OutputDirectory = 'artifacts/engine-validation/oak-cycle')

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    $stages = @('01-standing', '02-stump-and-ground', '03-processor', '04-forest-stack',
        '05-grapple', '06-forwarder', '07-road-stack', '08-truck', '09-mill')
    $traces = @{}
    $diagnostics = 'ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll'
    foreach ($project in @('ForesTycoon', 'ForesTycoon.Editor')) {
        $directory = Join-Path $OutputDirectory $project
        $null = New-Item -ItemType Directory -Path $directory -Force
        $log = Join-Path $directory 'trace.log'
        $arguments = @(if ($project -eq 'ForesTycoon.Editor') { '--editor' }) + '--verify-oak-cycle', $directory
        & dotnet $diagnostics @arguments > $log
        if ($LASTEXITCODE -ne 0) { throw "$project exited with code $LASTEXITCODE. See $log" }
        $rows = @(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\d\d-\S+ tick=' })
        if ($rows.Count -ne $stages.Count) { throw "$project recorded $($rows.Count) stages. See $log" }
        for ($i = 0; $i -lt $rows.Count; $i++) {
            $stage = $stages[$i]
            if (-not $rows[$i].StartsWith("$stage tick=", [StringComparison]::Ordinal)) {
                throw "$project expected $stage at row $($i + 1). See $log"
            }
            $image = Get-Item -LiteralPath (Join-Path $directory "$stage.png")
            if ($image.Length -eq 0) { throw "$project produced an empty image for $stage" }
        }
        $traces[$project] = $rows
    }
    for ($i = 0; $i -lt $stages.Count; $i++) {
        if ($traces['ForesTycoon'][$i] -cne $traces['ForesTycoon.Editor'][$i]) {
            throw "Game and editor disagree at $($stages[$i]). Compare the two trace logs in $OutputDirectory."
        }
    }
    Write-Output "Game and editor matched at all nine oak haul stages. Evidence: $OutputDirectory"
}
finally { Pop-Location }
