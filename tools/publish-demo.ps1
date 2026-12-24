<#
Builds the demo package: a self-contained win-x64 game in artifacts/demo/ForesTycoon-<version>-win-x64 and a zip of it,
then unpacks the zip outside the repository and runs the game's smoke test there. It uploads and publishes nothing.
#>
param([switch]$WithLibrary, [string]$Output)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($WithLibrary) { throw 'The -WithLibrary package is not built yet.' }

$version = "$(([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version)".Trim()
$name = "ForesTycoon-$version-win-x64"
$out = if ($Output) { $Output } else { Join-Path $root 'artifacts/demo' }
$package = Join-Path $out $name
if (Test-Path $package) { Remove-Item -Recurse -Force $package }
if (Test-Path "$package.zip") { Remove-Item -Force "$package.zip" }

dotnet publish (Join-Path $root 'ForesTycoon') -c Release -r win-x64 --self-contained -p:PackLicensed=false -p:DebugType=none -o $package
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

# OpenTK asks Windows for openal32.dll; the OpenAL Soft package names the same library soft_oal.dll.
Copy-Item (Join-Path $package 'soft_oal.dll') (Join-Path $package 'openal32.dll')

foreach ($folder in 'Assets/Licensed', 'Library') {
    if (Test-Path (Join-Path $package $folder)) { throw "The base package holds $folder, which is not in git." }
}

Compress-Archive -Path $package -DestinationPath "$package.zip"

# The trial: outside the repository, without a content library, with the package's own sound library.
$trial = Join-Path ([IO.Path]::GetTempPath()) "forestycoon-trial-$([Guid]::NewGuid().ToString('N'))"
Expand-Archive "$package.zip" $trial
$library = $env:FORESTYCOON_CONTENT_DIR
try {
    $env:FORESTYCOON_CONTENT_DIR = $null
    $log = Join-Path $trial 'smoke.log'
    $game = Start-Process (Join-Path $trial "$name/ForesTycoon.exe") '--smoke-test' -WorkingDirectory $trial -Wait -PassThru `
        -RedirectStandardOutput $log -RedirectStandardError "$log.err"
    $text = (Get-Content $log -Raw) + (Get-Content "$log.err" -Raw)
    if ($game.ExitCode -ne 0) { throw "The unpacked game's smoke test exited with $($game.ExitCode):`n$text" }
    $sound = ($text -split "`n" | Where-Object { $_ -like 'Game smoke: sound library=*' }) -replace '^.*=', '' | Select-Object -First 1
    if (-not "$sound".Trim().StartsWith((Resolve-Path $trial).Path, [StringComparison]::OrdinalIgnoreCase)) {
        throw "The game did not open the package's own sound library (it reported '$sound')."
    }
}
finally {
    $env:FORESTYCOON_CONTENT_DIR = $library
    Remove-Item -Recurse -Force $trial -ErrorAction SilentlyContinue
}

$size = [math]::Round((Get-Item "$package.zip").Length / 1MB, 1)
Write-Host "Package: $package.zip ($size MB). Smoke test outside the repository passed; sound library: $("$sound".Trim() | Split-Path -Leaf)."
