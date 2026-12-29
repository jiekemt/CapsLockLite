# Builds CapsLockLite from the rolled-back pre-seamless C# sources.
# The source tree was reconstructed by ILSpy and uses modern C# syntax, so this
# script invokes the Roslyn compiler bundled with a locally installed .NET SDK.
param([string]$OutputDir = 'dist')
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = if ([IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }
$out = Join-Path $outDir 'CapsLockLite.exe'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$sources = @(Get-ChildItem (Join-Path $root 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) { throw 'No source files found.' }

# Locate a dotnet host that actually has an SDK. A bare dotnet on PATH can be
# only a runtime host, so validate each candidate with --list-sdks.
$dotnetCandidates = @()
if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_EXE)) { $dotnetCandidates += $env:DOTNET_EXE }
foreach ($name in @('dotnet.exe','dotnet')) {
    $command = Get-Command $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $command -and -not [string]::IsNullOrWhiteSpace($command.Source)) { $dotnetCandidates += $command.Source }
}
if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) { $dotnetCandidates += (Join-Path $env:USERPROFILE '.dotnet\dotnet.exe') }
if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) { $dotnetCandidates += (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe') }

$dotnet = $null
$sdk = $null
foreach ($candidate in ($dotnetCandidates | Where-Object { $_ } | Select-Object -Unique)) {
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
    $versionLines = @(& $candidate --list-sdks 2>$null)
    if ($LASTEXITCODE -ne 0) { continue }
    $found = @()
    foreach ($line in $versionLines) {
        if ([string]$line -match '^(\d+\.\d+\.\d+)\s+\[(.+)\]\s*$') {
            $found += [pscustomobject]@{ Version = [version]$Matches[1]; Directory = $Matches[2] }
        }
    }
    if ($found.Count -gt 0) {
        $dotnet = $candidate
        $sdk = $found | Sort-Object Version -Descending | Select-Object -First 1
        break
    }
}
if ($null -eq $dotnet -or $null -eq $sdk) { throw 'Cannot find a dotnet host with an SDK. Install the .NET SDK or set DOTNET_EXE.' }
$csc = Join-Path (Join-Path $sdk.Directory ([string]$sdk.Version)) 'Roslyn\bincore\csc.dll'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw ('Cannot find the SDK Roslyn compiler: ' + $csc) }

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'mscorlib.dll'))) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$refs = @('mscorlib.dll','System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Web.dll','System.Xml.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll')

$arguments = @(
    $csc,
    '/nologo',
    '/target:winexe',
    '/langversion:12',
    '/optimize+',
    '/debug-',
    '/deterministic+',
    '/nowarn:0649',
    ('/out:' + $out),
    ('/win32icon:' + (Join-Path $root 'assets\app.ico')),
    ('/win32manifest:' + (Join-Path $root 'app.manifest')),
    ('/resource:' + (Join-Path $root 'assets\app.ico') + ',CapsLockLite.app.ico'),
    ('/resource:' + (Join-Path $root 'assets\app-dark.ico') + ',CapsLockLite.app-dark.ico'),
    ('/resource:' + (Join-Path $root 'assets\logo.png') + ',CapsLockLite.logo.png'),
    ('/resource:' + (Join-Path $root 'assets\logo-dark.png') + ',CapsLockLite.logo-dark.png')
 )
foreach ($reference in $refs) { $arguments += ('/r:' + (Join-Path $framework $reference)) }
$arguments += $sources

Write-Output ('Compiling rolled-back source with Roslyn from SDK ' + $sdk.Version + ' -> ' + $out)
& $dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw ('Compilation failed with exit code ' + $LASTEXITCODE) }

if (-not [string]::IsNullOrWhiteSpace($env:SIGN_CERT_SHA1)) {
    & (Join-Path $root 'sign.ps1') -File $out
    if ($LASTEXITCODE -ne 0) { throw 'Code signing failed with exit code ' + $LASTEXITCODE }
}

# A Low mandatory label inherited from the output folder makes Windows start
# the program at Low integrity. A Low-integrity host cannot write plugin data,
# compiler scratch files or logs (all plugins then fail with CS1567). Always
# give the produced executable an explicit Medium label.
$icacls = Join-Path $env:SystemRoot 'System32\icacls.exe'
if (-not (Test-Path -LiteralPath $icacls)) { $icacls = 'icacls.exe' }
try { & $icacls $out /setintegritylevel Medium | Out-Null } catch { }

$info = Get-Item -LiteralPath $out
Write-Output ('Built: {0} ({1:N0} bytes)' -f $info.FullName, $info.Length)
# icacls can leave a non-zero $LASTEXITCODE even when it succeeds; callers such as
# package.ps1 rely on this script's exit code to know whether the build succeeded.
exit 0
