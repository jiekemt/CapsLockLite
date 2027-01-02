param(
    [string]$Version = 'v1.34.10',
    [string]$Suffix = '',
    [switch]$SkipBuild,
    [string]$OutputDir = 'dist',
    [string]$UpdateManifest = 'update.json'
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# Hand-authored update summary shipped as the update.json Release asset.
# It is never derived from the Release body; package.ps1 validates it and
# copies it to the output directory. See PACKAGING.md.
$manifestPath = Join-Path $root $UpdateManifest
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw ("Missing release update manifest: " + $manifestPath + " (copy update.example.json to update.json and edit it; see PACKAGING.md)")
}
try {
    $manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
}
catch { throw ("Invalid update manifest JSON: " + $manifestPath) }
$manifestSummary = [string]$manifest.summary
if ([string]::IsNullOrWhiteSpace($manifestSummary)) { throw ("update manifest summary must not be empty: " + $manifestPath) }
$manifestVersion = ([string]$manifest.version).Trim() -replace '^[vV]', ''
$packageVersion = $Version.Trim() -replace '^[vV]', ''
if ($manifestVersion -ne $packageVersion) {
    throw ("update manifest version " + $manifestVersion + " does not match package version " + $packageVersion)
}

if (-not $SkipBuild) {
    & (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed with exit code $LASTEXITCODE" }
}

$exe = Join-Path $root 'dist\CapsLockLite.exe'
if (-not (Test-Path $exe)) { throw "Missing executable: $exe" }

# Optional driver backend: the user-mode DLL ships next to the exe so "driver
# injection" works as soon as the user installs the Interception driver. The
# kernel driver and its installer are deliberately not bundled (see PACKAGING.md).
$thirdParty = Join-Path $root 'third_party\interception'
$driverDll = Join-Path $thirdParty 'x64\interception.dll'
$driverLicense = Join-Path $thirdParty 'interception-LICENSE-LGPL-3.0.txt'
if (-not (Test-Path $driverDll)) { throw "Missing third-party driver DLL: $driverDll (see PACKAGING.md)" }
if (-not (Test-Path $driverLicense)) { throw "Missing third-party license: $driverLicense (see PACKAGING.md)" }

$dist = Join-Path $root $OutputDir
New-Item -ItemType Directory -Path $dist -Force | Out-Null

$releaseZip = Join-Path $dist ("CapsLockLite-$Version-win64$Suffix.zip")
$sourceZip = Join-Path $dist ("CapsLockLite-$Version-source$Suffix.zip")
$pluginZip = Join-Path $dist ("CapsLockLite-$Version-plugin-ime-tools$Suffix.zip")
$exeSums = Join-Path $dist 'CapsLockLite-SHA256.txt'
$zipSums = Join-Path $dist 'SHA256SUMS.txt'
$manifestOut = Join-Path $dist 'update.json'

# Older packages are archived, never deleted: dist\archive\vX.Y.Z\ keeps every
# build reproducible (the exe in dist root is overwritten by each build, but the
# archived zips still hold it). Only the current version stays in dist root so a
# user cannot accidentally run an old build.
$archiveRoot = Join-Path $dist 'archive'
$oldZips = @(Get-ChildItem -LiteralPath $dist -Filter 'CapsLockLite-v*-*.zip' -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notlike ("CapsLockLite-$Version-*") })
if ($oldZips.Count -gt 0) {
    $newest = $oldZips | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $newestVersion = 'unversioned'
    if ($newest.Name -match '^CapsLockLite-(v[0-9][^-]*)-') { $newestVersion = $matches[1] }
    foreach ($old in $oldZips) {
        $oldVersion = 'unversioned'
        if ($old.Name -match '^CapsLockLite-(v[0-9][^-]*)-') { $oldVersion = $matches[1] }
        $target = Join-Path $archiveRoot $oldVersion
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Move-Item -LiteralPath $old.FullName -Destination (Join-Path $target $old.Name) -Force
    }
    # The checksum files belong to the build that was just archived.
    foreach ($name in @('CapsLockLite-SHA256.txt', 'SHA256SUMS.txt', 'update.json')) {
        $sumPath = Join-Path $dist $name
        if (Test-Path -LiteralPath $sumPath) {
            $sumTarget = Join-Path $archiveRoot $newestVersion
            New-Item -ItemType Directory -Path $sumTarget -Force | Out-Null
            Move-Item -LiteralPath $sumPath -Destination (Join-Path $sumTarget $name) -Force
        }
    }
    Write-Output ("Archived previous packages: " + $archiveRoot)
}

# Fail fast when an existing artifact is still open elsewhere. Deleting the other
# files first used to leave dist/ half packaged (and the checksum list missing)
# just because Explorer had a preview of one archive open.
foreach ($existing in @($releaseZip, $sourceZip, $pluginZip)) {
    if (-not (Test-Path -LiteralPath $existing)) { continue }
    try {
        $probe = [IO.File]::Open($existing, [IO.FileMode]::Open,
            [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        $probe.Close()
    }
    catch {
        throw ("Package file is open in another program: " + $existing +
            ". Close it (Explorer preview, archiver, antivirus) and run package.ps1 again.")
    }
}

Remove-Item -LiteralPath $releaseZip -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $sourceZip -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $pluginZip -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $exeSums -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $zipSums -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $manifestOut -Force -ErrorAction SilentlyContinue

# Hash the executable before it is archived. Users can compare this value with
# a separately published SHA-256 or with the signed file's digest.
$exeHash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
("$exeHash  CapsLockLite.exe") | Set-Content -LiteralPath $exeSums -Encoding ASCII
Copy-Item -LiteralPath $manifestPath -Destination $manifestOut -Force

# Release package intentionally contains no preview screenshots.
# It ships PLUGIN.md plus a ready-to-import sample plugin so users can try the
# plugin system without downloading anything else.
Compress-Archive -Path $exe, $exeSums, $driverDll, $driverLicense, (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE'), `
    (Join-Path $root 'PLUGIN.md'), (Join-Path $root 'samples\plugins\CapsLockLiteImeTools.cs') `
    -DestinationPath $releaseZip -CompressionLevel Optimal -Force

$stageRoot = Join-Path $env:TEMP ('CapsLockLite-package-' + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $stageRoot 'CapsLockLite-source'
try {
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Copy-Item (Join-Path $root 'src') $stage -Recurse
    Copy-Item (Join-Path $root 'samples') $stage -Recurse
    Copy-Item (Join-Path $root 'third_party') $stage -Recurse
    New-Item -ItemType Directory -Path (Join-Path $stage 'assets') -Force | Out-Null
    foreach ($name in @('app.ico', 'app-dark.ico', 'logo.png', 'logo-dark.png', 'logo-option-1.png', 'make_final_icon.py')) {
        Copy-Item (Join-Path $root ('assets\' + $name)) (Join-Path $stage ('assets\' + $name))
    }
    foreach ($name in @('app.manifest', 'build.ps1', 'package.ps1', 'sign.ps1', 'PACKAGING.md', 'LICENSE', 'README.md', 'README.en.md', 'SOURCE.md', 'PLUGIN.md', 'CONTRIBUTING.md', 'CHANGELOG.md', 'SECURITY.md', 'CODE_OF_CONDUCT.md', 'ROLLBACK.md', 'REAPPLIED-CHANGES.md', 'update.example.json', '.gitignore')) {
        $path = Join-Path $root $name
        if (Test-Path $path) { Copy-Item $path $stage }
    }
    if (Test-Path (Join-Path $root 'docs')) {
        Copy-Item (Join-Path $root 'docs') $stage -Recurse
    }

    if (Test-Path (Join-Path $stage 'preview')) { throw 'Source staging unexpectedly contains preview.' }
    Compress-Archive -Path $stage -DestinationPath $sourceZip -CompressionLevel Optimal -Force
}
finally {
    Remove-Item -LiteralPath $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# Plugin package: importable ImeTools source file, the authoring spec and install notes.
# This script stays pure ASCII: Windows PowerShell decodes .ps1 as ANSI, so any
# non-ASCII literal here would be mis-read. The notes live in a UTF-8 data file.
$pluginStageRoot = Join-Path $env:TEMP ('CapsLockLite-plugin-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path $pluginStageRoot -Force | Out-Null
    Copy-Item (Join-Path $root 'samples\plugins\CapsLockLiteImeTools.cs') (Join-Path $pluginStageRoot 'CapsLockLiteImeTools.cs')
    Copy-Item (Join-Path $root 'PLUGIN.md') (Join-Path $pluginStageRoot 'PLUGIN.md')

    $pluginReadme = [IO.File]::ReadAllText(
        (Join-Path $root 'samples\plugins\README.txt'),
        [Text.Encoding]::UTF8)
    [IO.File]::WriteAllText((Join-Path $pluginStageRoot 'README.txt'), $pluginReadme,
        (New-Object System.Text.UTF8Encoding($true)))

    Compress-Archive -Path (Join-Path $pluginStageRoot '*') -DestinationPath $pluginZip -CompressionLevel Optimal -Force
}
finally {
    Remove-Item -LiteralPath $pluginStageRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($zip in @($releaseZip, $sourceZip, $pluginZip)) {
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -match '(^|\\)preview(\\|$)') {
                throw "Package contains preview data: $($entry.FullName)"
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}

$sumLines = @()
foreach ($zip in @($releaseZip, $sourceZip, $pluginZip)) {
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $sumLines += ("{0}  {1}" -f $hash, [IO.Path]::GetFileName($zip))
}
$sumLines | Set-Content -LiteralPath $zipSums -Encoding ASCII

Get-Item $releaseZip, $sourceZip, $pluginZip, $zipSums, $manifestOut | ForEach-Object {
    Write-Output ("{0}  {1:N0} bytes" -f $_.FullName, $_.Length)
}
