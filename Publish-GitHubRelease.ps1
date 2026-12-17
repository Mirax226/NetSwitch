param(
    [Parameter(Mandatory = $true)]
    [string]$ZipPath,
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Notes = "",
    [string]$Repo = "Mirax226/NetSwitch",
    [switch]$SkipVerify
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ZipPath)) {
    throw "Release ZIP not found: $ZipPath"
}

function Get-GitHubToken {
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_TOKEN)) { return $env:GITHUB_TOKEN.Trim() }
    $psi = New-Object System.Diagnostics.ProcessStartInfo("git", "credential fill")
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.StandardInput.Write("protocol=https`nhost=github.com`n`n")
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    foreach ($line in ($out -split "`r?`n")) {
        if ($line -match "^password=(.+)$") { return $Matches[1].Trim() }
    }
    throw "No GitHub token found via GITHUB_TOKEN or git credential fill."
}

$token = Get-GitHubToken
$headers = @{
    Authorization          = "Bearer $token"
    "User-Agent"           = "NetSwitch-Publisher/$Version"
    Accept                 = "application/vnd.github+json"
    "X-GitHub-Api-Version" = "2022-11-28"
}

$resolvedZip = (Resolve-Path $ZipPath).Path
$fileName = [System.IO.Path]::GetFileName($resolvedZip)
$sha256Upper = (Get-FileHash -Path $resolvedZip -Algorithm SHA256).Hash.ToUpperInvariant()
$sha256Lower = $sha256Upper.ToLowerInvariant()
$sizeBytes = (Get-Item $resolvedZip).Length
$tag = "v$Version"

Write-Host "=== Publishing NetSwitch $tag to GitHub Releases ($Repo) ===" -ForegroundColor Cyan
Write-Host "  File:   $fileName ($([Math]::Round($sizeBytes / 1MB, 2)) MB)"
Write-Host "  SHA256: $sha256Lower"

# Create or fetch release
Write-Host "`n[1/4] Creating or updating GitHub Release $tag..." -ForegroundColor Cyan
$release = $null
try {
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/tags/$tag" -Headers $headers -Method Get
    Write-Host "  Found existing release ID: $($release.id)"
} catch {
    $bodyObj = @{
        tag_name   = $tag
        name       = "NetSwitch $tag"
        body       = if ([string]::IsNullOrWhiteSpace($Notes)) { "NetSwitch $tag self-contained Windows x64 release." } else { $Notes }
        draft      = $false
        prerelease = $false
    } | ConvertTo-Json -Depth 4
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases" -Headers $headers -Method Post -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($bodyObj))
    Write-Host "  Created release ID: $($release.id)"
}

# Remove existing assets with matching names if re-uploading
$assetNames = @($fileName, "SHA256SUMS.txt")
if ($release.assets) {
    foreach ($existing in $release.assets) {
        if ($assetNames -contains $existing.name) {
            Write-Host "  Removing previous asset $($existing.name) (ID $($existing.id))..."
            Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/assets/$($existing.id)" -Headers $headers -Method Delete | Out-Null
        }
    }
}

$uploadBase = ($release.upload_url -replace '\{\?name,label\}$', '')

Write-Host "`n[2/4] Uploading $fileName..." -ForegroundColor Cyan
$zipUploadUrl = "$uploadBase`?name=$([Uri]::EscapeDataString($fileName))"
$zipResp = & curl.exe -fsS --http1.1 --ssl-no-revoke --retry 2 --max-time 300 -X POST `
    -H "Authorization: Bearer $token" `
    -H "Accept: application/vnd.github+json" `
    -H "Content-Type: application/zip" `
    --data-binary "@$resolvedZip" `
    $zipUploadUrl
if ($LASTEXITCODE -ne 0) { throw "Failed to upload $fileName to GitHub Releases (curl exit $LASTEXITCODE)." }
$zipAsset = $zipResp | ConvertFrom-Json
Write-Host "  Uploaded asset: $($zipAsset.name) ($($zipAsset.size) bytes)"

Write-Host "`n[3/4] Uploading SHA256SUMS.txt..." -ForegroundColor Cyan
$tempSums = Join-Path $env:TEMP "netswitch-SHA256SUMS-$Version.txt"
[System.IO.File]::WriteAllText($tempSums, "$sha256Upper  $fileName`n", [System.Text.UTF8Encoding]::new($false))
try {
    $sumsUploadUrl = "$uploadBase`?name=SHA256SUMS.txt"
    $sumsResp = & curl.exe -fsS --ssl-no-revoke -X POST `
        -H "Authorization: Bearer $token" `
        -H "Accept: application/vnd.github+json" `
        -H "Content-Type: text/plain" `
        --data-binary "@$tempSums" `
        $sumsUploadUrl
    if ($LASTEXITCODE -ne 0) { throw "Failed to upload SHA256SUMS.txt (curl exit $LASTEXITCODE)." }
    $sumsAsset = $sumsResp | ConvertFrom-Json
    Write-Host "  Uploaded asset: $($sumsAsset.name)"
} finally {
    Remove-Item $tempSums -Force -ErrorAction SilentlyContinue
}

if (-not $SkipVerify) {
    Write-Host "`n[4/4] Running live anonymous GitHub API & ZIP SHA-256 verification..." -ForegroundColor Cyan
    $anonHeaders = @{ "User-Agent" = "NetSwitch/$Version"; Accept = "application/vnd.github+json" }
    $latest = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $anonHeaders -Method Get
    if ($latest.tag_name -ne $tag) {
        throw "Latest GitHub release tag mismatch: expected $tag, got $($latest.tag_name)"
    }
    $dlAsset = $latest.assets | Where-Object { $_.name -eq $fileName } | Select-Object -First 1
    if (-not $dlAsset) { throw "Asset $fileName not found on latest GitHub release." }
    Write-Host "  GitHub API anonymous HTTP 200 OK -> tag=$($latest.tag_name), asset=$($dlAsset.name)"

    $verifyZip = Join-Path $env:TEMP "netswitch-gh-verify-$Version.zip"
    try {
        & curl.exe -fSL --ssl-no-revoke --retry 2 --max-time 240 -o $verifyZip $dlAsset.browser_download_url
        if ($LASTEXITCODE -ne 0) { throw "Anonymous GitHub ZIP download failed (curl exit $LASTEXITCODE)." }
        $dlHash = (Get-FileHash -Path $verifyZip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($dlHash -ne $sha256Lower) {
            throw "GitHub ZIP SHA-256 mismatch! Expected $sha256Lower, got $dlHash"
        }
        Write-Host "  Anonymous GitHub ZIP download OK -> SHA-256 verified ($dlHash)" -ForegroundColor Green
    } finally {
        Remove-Item $verifyZip -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "`nPublished NetSwitch $tag to GitHub Releases successfully!" -ForegroundColor Green
Write-Host "  Repo:    https://github.com/$Repo"
Write-Host "  Release: $($release.html_url)"
