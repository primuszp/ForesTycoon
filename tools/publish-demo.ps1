<#
Builds the demo package: a self-contained win-x64 game in artifacts/demo/ForesTycoon-<version>-win-x64 and a zip of it,
then unpacks the zip outside the repository and runs the game's smoke test there. It uploads and publishes nothing.

-WithLibrary makes a second kind of package, ...-win-x64-library: the same game plus the purchased models and sounds the
game itself lists (--list-content), taken from FORESTYCOON_CONTENT_DIR and ForesTycoon/Assets/Licensed. Whether those files
may be given to others is the owner's decision; the script only gathers them and says which were found.
#>
param([switch]$WithLibrary, [string]$Output)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

$version = "$(([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version)".Trim()
$name = "ForesTycoon-$version-win-x64" + $(if ($WithLibrary) { '-library' } else { '' })
$out = if ($Output) { $Output } else { Join-Path $root 'artifacts/demo' }
$package = Join-Path $out $name
# The package takes its scenes, models and sounds from the working tree: only what git holds may go out.
$strays = @(git -C $root status --porcelain -- ForesTycoon/Content ForesTycoon/Assets)
if ($LASTEXITCODE -ne 0) { throw 'git status failed; the package content cannot be checked against git.' }
if ($strays.Count -gt 0) { throw "Content that is not committed would go into the package:`n$($strays -join "`n")" }
if (Test-Path $package) { Remove-Item -Recurse -Force $package }
if (Test-Path "$package.zip") { Remove-Item -Force "$package.zip" }

dotnet publish (Join-Path $root 'ForesTycoon') -c Release -r win-x64 --self-contained -p:PackLicensed=false -p:DebugType=none -o $package
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

# OpenTK asks Windows for openal32.dll; the OpenAL Soft package names the same library soft_oal.dll.
Copy-Item (Join-Path $package 'soft_oal.dll') (Join-Path $package 'openal32.dll')

foreach ($folder in 'Assets/Licensed', 'Library') {
    if (Test-Path (Join-Path $package $folder)) { throw "The published game holds $folder, which is not in git." }
}
Copy-Item (Join-Path $PSScriptRoot 'demo/OLVASSEL.txt') $package

$copied = @(); $absent = @()
if ($WithLibrary) {
    # The game says which purchased files it can load; each is looked up the way the game finds it (ContentFiles.Find).
    $list = Join-Path ([IO.Path]::GetTempPath()) "forestycoon-content-$([Guid]::NewGuid().ToString('N')).txt"
    $asked = Start-Process (Join-Path $package 'ForesTycoon.exe') '--list-content' -Wait -PassThru -RedirectStandardOutput $list
    if ($asked.ExitCode -ne 0) { throw "The game could not list its content ($($asked.ExitCode))." }
    $files = @(Get-Content $list | ForEach-Object { $_.Trim() } | Where-Object { $_ }); Remove-Item $list
    if ($files.Count -eq 0) { throw 'The game listed no content.' }
    $library = $env:FORESTYCOON_CONTENT_DIR
    $licensed = Join-Path $root 'ForesTycoon/Assets/Licensed'
    function Find-Content([string]$file) {
        if ($file -match '(^|[\\/])\.\.([\\/]|$)' -or $file -match ':' -or [IO.Path]::IsPathRooted($file)) { throw "Not a relative content path: $file" }
        $places = if ($file.StartsWith('Library/')) { if ($library) { , (Join-Path $library $file.Substring(8)) } else { @() } }
        elseif ($file.StartsWith('Assets/Licensed/')) {
            $rest = $file.Substring(16)
            @(if ($library -and $rest -notmatch '/') { (Join-Path $library "derived/$rest"); (Join-Path $library "models/glb/Separate_assets_glb/$rest") }) + (Join-Path $licensed $rest)
        }
        else { throw "Not a library path: $file" }
        $places | Where-Object { Test-Path $_ -PathType Leaf } | Select-Object -First 1
    }
    # The ambient sound pack is a manifest and the clips it names.
    $manifest = Find-Content 'Assets/Licensed/Audio/manifest.json'
    if ($manifest) { $files += (Get-Content $manifest -Raw | ConvertFrom-Json).PSObject.Properties.Value | ForEach-Object { "Assets/Licensed/Audio/$_" } }
    foreach ($file in $files | Sort-Object -Unique) {
        $source = Find-Content $file
        if (-not $source) { $absent += $file; continue }
        $target = Join-Path $package $file
        New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
        Copy-Item $source $target; $copied += $file
    }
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

if ($WithLibrary) {
    Write-Host "Library content: $($copied.Count) copied, $($absent.Count) not found."
    $copied | ForEach-Object { Write-Host "  copied   $_" }
    $absent | ForEach-Object { Write-Host "  missing  $_" }
}
$size = [math]::Round((Get-Item "$package.zip").Length / 1MB, 1)
Write-Host "Package: $package.zip ($size MB). Smoke test outside the repository passed; sound library: $("$sound".Trim() | Split-Path -Leaf)."
