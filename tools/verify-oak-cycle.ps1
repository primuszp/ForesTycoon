# Run after a Release build, on a machine with an interactive graphics session.
param([string]$OutputDirectory = 'artifacts/engine-validation/oak-cycle')

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    $stages = @('01-standing', '02-stump-and-ground', '03-processor', '04-forest-stack',
        '05-grapple', '06-forwarder', '07-road-stack', '08-truck', '09-mill')
    $null = New-Item -ItemType Directory -Path $OutputDirectory -Force
    $log = Join-Path $OutputDirectory 'trace.log'
    & dotnet 'ForesTycoon.Diagnostics/bin/Release/net8.0/ForesTycoon.Diagnostics.dll' --verify-oak-cycle $OutputDirectory > $log
    if ($LASTEXITCODE -ne 0) { throw "The oak cycle probe exited with code $LASTEXITCODE. See $log" }
    $rows = @(Get-Content -LiteralPath $log | Where-Object { $_ -match '^\d\d-\S+ tick=' })
    if ($rows.Count -ne $stages.Count) { throw "Recorded $($rows.Count) stages instead of $($stages.Count). See $log" }
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $stage = $stages[$i]
        if (-not $rows[$i].StartsWith("$stage tick=", [StringComparison]::Ordinal)) { throw "Expected $stage at row $($i + 1). See $log" }
        $image = Get-Item -LiteralPath (Join-Path $OutputDirectory "$stage.png")
        if ($image.Length -eq 0) { throw "Empty image for $stage" }
    }
    Write-Output "The game window passed all nine oak haul stages. Evidence: $OutputDirectory"
}
finally { Pop-Location }
