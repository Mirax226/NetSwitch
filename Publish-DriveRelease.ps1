param(
    [Parameter(Mandatory = $true)]
    [string]$ZipPath,
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Notes = "",
    [string]$FolderId = "1ZQqI_LxjuJwaYAlyf1PHuZuI_WaOLH7N",
    [string]$ManifestId = "1kzSK30Ty5ATLH7qwJUFugQstRp4PHqQ0",
    [string]$ExistingZipFileId = "",
    [switch]$SkipVerify
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ZipPath)) {
    throw "Release ZIP not found: $ZipPath"
}

function Invoke-GDrive {
    param([string[]]$Arguments)
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        $prevPref = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        try {
            $out = & gdrive @Arguments 2>&1
            $code = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $prevPref
        }
        $text = ($out | Out-String).Trim()
        if ($code -eq 0) { return $text }
        if ($text -match "RATE_LIMIT_EXCEEDED|Quota exceeded|403|429|500|502|503|504|connection reset|EOF" -and $attempt -lt 5) {
            Write-Host "  [gdrive] transient rate limit (attempt $attempt/5), waiting 15s..." -ForegroundColor Yellow
            Start-Sleep -Seconds 15
            continue
        }
        throw "gdrive $($Arguments -join ' ') failed (exit $code): $text"
    }
}

$resolvedZip = (Resolve-Path $ZipPath).Path
$fileName = [System.IO.Path]::GetFileName($resolvedZip)
$sha256 = (Get-FileHash -Path $resolvedZip -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeBytes = (Get-Item $resolvedZip).Length

Write-Host "=== Publishing NetSwitch v$Version to Google Drive ===" -ForegroundColor Cyan
Write-Host "  File:   $fileName ($([Math]::Round($sizeBytes / 1MB, 2)) MB)"
Write-Host "  SHA256: $sha256"

if (-not [string]::IsNullOrWhiteSpace($ExistingZipFileId)) {
    Write-Host "`n[1/4] Using existing uploaded ZIP File ID: $ExistingZipFileId" -ForegroundColor Cyan
    $zipFileId = $ExistingZipFileId.Trim()
} else {
    Write-Host "`n[1/4] Uploading $fileName to Drive folder $FolderId..." -ForegroundColor Cyan
    $uploadOut = Invoke-GDrive @("mutate", "upload", $resolvedZip, "--parent", $FolderId)
    Write-Host "  $uploadOut"
    if ($uploadOut -match '\(ID:\s*([A-Za-z0-9_-]+)\)') {
        $zipFileId = $Matches[1]
    } else {
        throw "Could not parse uploaded file ID from gdrive output: $uploadOut"
    }
    Write-Host "  ZIP File ID: $zipFileId"
}

Write-Host "`n[2/4] Sharing ZIP publicly (Anyone with the link -> Viewer)..." -ForegroundColor Cyan
$shareOut = Invoke-GDrive @("mutate", "share", $zipFileId, "--type", "anyone", "--role", "reader")
Write-Host "  $shareOut"

Write-Host "`n[3/4] Updating netswitch-update.json ($ManifestId) in-place..." -ForegroundColor Cyan
$downloadUrl = "https://drive.usercontent.google.com/download?id=$zipFileId&export=download&confirm=t"
$manifestObj = [ordered]@{
    version     = $Version
    downloadUrl = $downloadUrl
    fileName    = $fileName
    sha256      = $sha256
    sizeBytes   = $sizeBytes
    publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    notes       = if ([string]::IsNullOrWhiteSpace($Notes)) { "NetSwitch v$Version" } else { $Notes }
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
$tempManifest = Join-Path $env:TEMP "netswitch-update-$Version.json"
[System.IO.File]::WriteAllText($tempManifest, $manifestJson, [System.Text.UTF8Encoding]::new($false))

try {
    $updOut = Invoke-GDrive @("mutate", "update", $ManifestId, $tempManifest, "--mime-type", "application/json")
    Write-Host "  $updOut"
} finally {
    Remove-Item $tempManifest -Force -ErrorAction SilentlyContinue
}

if (-not $SkipVerify) {
    Write-Host "`n[4/4] Running live anonymous end-to-end download & SHA-256 verification..." -ForegroundColor Cyan
    $manifestUrl = "https://drive.usercontent.google.com/download?id=$ManifestId&export=download&confirm=t"
    $wc = New-Object System.Net.WebClient
    $wc.Encoding = [System.Text.Encoding]::UTF8
    $liveJson = $wc.DownloadString($manifestUrl)
    $parsed = $liveJson | ConvertFrom-Json
    if ($parsed.version -ne $Version) {
        throw "Manifest version mismatch: expected $Version, got $($parsed.version)"
    }
    Write-Host "  Manifest HTTP 200 OK -> version=$($parsed.version)"

    $verifyZip = Join-Path $env:TEMP "netswitch-verify-$Version.zip"
    try {
        & curl.exe -fSL --ssl-no-revoke --retry 2 --max-time 240 -o $verifyZip $parsed.downloadUrl
        if ($LASTEXITCODE -ne 0) {
            throw "Anonymous ZIP download failed (curl exit $LASTEXITCODE)"
        }
        $dlHash = (Get-FileHash -Path $verifyZip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($dlHash -ne $sha256) {
            throw "Downloaded ZIP SHA-256 mismatch! Expected $sha256, got $dlHash"
        }
        Write-Host "  Anonymous ZIP download OK -> SHA-256 verified ($dlHash)" -ForegroundColor Green
    } finally {
        $wc.Dispose()
        Remove-Item $verifyZip -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "`nPublished NetSwitch v$Version to Google Drive successfully!" -ForegroundColor Green
Write-Host "  Folder:   https://drive.google.com/drive/folders/$FolderId"
Write-Host "  Manifest: https://drive.google.com/file/d/$ManifestId/view"
Write-Host "  ZIP File: https://drive.google.com/file/d/$zipFileId/view"
