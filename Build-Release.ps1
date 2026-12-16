param(
    [switch]$SkipTests,
    [switch]$CopyToDesktop,
    [string]$OutputDir = ""
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $root 'artifacts'
}

function Resolve-DotNet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'NetSwitch.Dev\dotnet\dotnet.exe'),
        'C:\Program Files\dotnet\dotnet.exe'
    )
    foreach ($path in $candidates) {
        if (Test-Path -LiteralPath $path -PathType Leaf) { return $path }
    }
    throw 'Could not locate dotnet.exe (.NET 10 SDK). Install .NET 10 SDK or add it to PATH.'
}

$dotnet = Resolve-DotNet
[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$version = $props.Project.PropertyGroup.Version.Trim()
if ([string]::IsNullOrWhiteSpace($version)) { throw 'Could not read <Version> from Directory.Build.props.' }

Write-Host "=== NetSwitch Release Pipeline v$version ===" -ForegroundColor Cyan
Write-Host "SDK: $dotnet ($(& $dotnet --version))"

if (-not $SkipTests) {
    Write-Host "`n[1/5] Running Core Tests..." -ForegroundColor Yellow
    & $dotnet run --project (Join-Path $root 'Tests') -c Release
    if ($LASTEXITCODE -ne 0) { throw "Core Tests failed with exit code $LASTEXITCODE." }

    Write-Host "`n[2/5] Running Windows & UI Tests..." -ForegroundColor Yellow
    & $dotnet run --project (Join-Path $root 'WindowsTests') -c Release
    if ($LASTEXITCODE -ne 0) { throw "WindowsTests failed with exit code $LASTEXITCODE." }
} else {
    Write-Host "`n[1-2/5] Skipping tests (-SkipTests specified)." -ForegroundColor DarkYellow
}

$releaseDir = Join-Path $OutputDir 'release'
Write-Host "`n[3/5] Publishing self-contained single-file win-x64 binary..." -ForegroundColor Yellow
& $dotnet publish (Join-Path $root 'App') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false `
    -o $releaseDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

$exeSource = Join-Path $releaseDir 'NetSwitch.exe'
$portableDir = Join-Path $OutputDir "NetSwitch-$version-Portable"
$zipPath = Join-Path $OutputDir "NetSwitch-$version-win-x64.zip"
$sumsPath = Join-Path $OutputDir 'SHA256SUMS.txt'

Write-Host "`n[4/5] Staging portable folder, ZIP archive, and SHA256SUMS..." -ForegroundColor Yellow
if (Test-Path $portableDir) { Remove-Item -Recurse -Force $portableDir }
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null

foreach ($file in @('Restore-Network.cmd', 'Restore-Network.ps1', 'README.md', 'USER_GUIDE.md', 'CHANGELOG.md')) {
    $src = Join-Path $root $file
    if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination $portableDir -Force }
}
Copy-Item -LiteralPath $exeSource -Destination $portableDir -Force

Compress-Archive -Path "$portableDir\*" -DestinationPath $zipPath -CompressionLevel Optimal -Force

$exeHash = (Get-FileHash -LiteralPath (Join-Path $portableDir 'NetSwitch.exe') -Algorithm SHA256).Hash
$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
@(
    "$exeHash  NetSwitch-$version-Portable/NetSwitch.exe"
    "$zipHash  NetSwitch-$version-win-x64.zip"
) | Set-Content -LiteralPath $sumsPath -Encoding UTF8

Write-Host "`n[5/5] Running read-only --diagnose smoke verification..." -ForegroundColor Yellow
$diagOut = Join-Path $env:TEMP "netswitch-$version-build-diagnose.json"
$proc = Start-Process -FilePath (Join-Path $portableDir 'NetSwitch.exe') -ArgumentList '--diagnose', $diagOut -Wait -PassThru
if ($proc.ExitCode -ne 0) { throw "--diagnose smoke check failed with exit code $($proc.ExitCode)." }
$diag = Get-Content -LiteralPath $diagOut -Raw | ConvertFrom-Json
$passed = ($diag.Checks | Where-Object Https).Count
$total = ($diag.Checks | Measure-Object).Count
Write-Host "Diagnose OK: Checks=$passed/$total, OverlayManaged=$($diag.OverlayManaged), Findings=$(($diag.Findings | Measure-Object).Count)" -ForegroundColor Green

if ($CopyToDesktop) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $deskPortable = Join-Path $desktop "NetSwitch-$version-Portable"
    $deskZip = Join-Path $desktop "NetSwitch-$version-win-x64.zip"
    if (Test-Path $deskPortable) { Remove-Item -Recurse -Force $deskPortable }
    Copy-Item -Recurse -Force $portableDir $deskPortable
    Copy-Item -Force $zipPath $deskZip
    $deskLegacyDir = Join-Path $desktop 'NetSwitch'
    if (Test-Path $deskLegacyDir) { Copy-Item -Force $zipPath (Join-Path $deskLegacyDir "NetSwitch-$version-win-x64.zip") }
    Write-Host "`nDelivered to Desktop:" -ForegroundColor Cyan
    Write-Host "  Folder: $deskPortable"
    Write-Host "  ZIP:    $deskZip"
}

Write-Host "`nRelease v$version complete." -ForegroundColor Green
Write-Host "  EXE: $exeSource ($([math]::Round((Get-Item $exeSource).Length / 1MB, 2)) MB)"
Write-Host "  ZIP: $zipPath ($([math]::Round((Get-Item $zipPath).Length / 1MB, 2)) MB)"
Write-Host "  SHA256 (ZIP): $zipHash"
