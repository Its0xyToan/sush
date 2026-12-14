<#
.SYNOPSIS
    Generates all required Sush / Windows App SDK icon assets and AppIcon.ico from a single source image using FFmpeg.

.DESCRIPTION
    Accepts any image format supported by FFmpeg (PNG, JPG, WEBP, SVG, BMP, etc.).
    Generates all 9 assets used by Sush:
      - AppIcon.ico (multi-resolution: 256, 128, 64, 48, 32, 16)
      - Square150x150Logo.scale-200.png (300x300)
      - Square44x44Logo.scale-200.png (88x88)
      - Square44x44Logo.targetsize-48_altform-lightunplated.png (48x48)
      - Square44x44Logo.targetsize-24_altform-unplated.png (24x24)
      - StoreLogo.png (50x50)
      - LockScreenLogo.scale-200.png (48x48)
      - Wide310x150Logo.scale-200.png (620x300)
      - SplashScreen.scale-200.png (1240x600)

.EXAMPLE
    .\generate-icons.ps1 -ImagePath "C:\path\to\my-logo.png"
    or drag and drop your image directly onto generate-icons.bat!
#>

[CmdletBinding()]
param(
    [Parameter(Position = 0, ValueFromPipeline = $true)]
    [string]$ImagePath,

    [Parameter(Position = 1)]
    [string]$OutputDir
)

# Resolve default output directory reliably across all PowerShell versions
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
    if (-not $scriptDir) { $scriptDir = (Get-Location).Path }
    $OutputDir = Join-Path $scriptDir "Assets"
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)

# If no path was provided on command line, prompt interactively
if ([string]::IsNullOrWhiteSpace($ImagePath)) {
    Write-Host "==========================================================" -ForegroundColor Cyan
    Write-Host "       Sush Icon Generator (Powered by FFmpeg)            " -ForegroundColor Cyan
    Write-Host "==========================================================" -ForegroundColor Cyan
    Write-Host ""
    $ImagePath = Read-Host "Drag & drop an image file here or enter its path"
}

# Clean path (strip quotes if dragged and dropped in Windows terminal)
$ImagePath = $ImagePath.Trim().Trim('"').Trim("'")

if (-not (Test-Path -LiteralPath $ImagePath)) {
    Write-Error "File not found: '$ImagePath'"
    exit 1
}

# Check FFmpeg
$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpegCmd) {
    Write-Error "ffmpeg was not found in PATH. Please ensure FFmpeg is installed."
    exit 1
}

# Ensure destination directory exists
if (-not (Test-Path -LiteralPath $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

Write-Host "`nSource Image: $ImagePath" -ForegroundColor Green
Write-Host "Output Directory: $OutputDir`n" -ForegroundColor Green

# 1. Multi-resolution Windows AppIcon.ico
Write-Host "[1/9] Generating multi-size AppIcon.ico (256, 128, 64, 48, 32, 16)..." -ForegroundColor Yellow
$icoOutput = Join-Path $OutputDir "AppIcon.ico"
& ffmpeg -y -v error -i "$ImagePath" `
    -filter_complex "[0:v]scale=256:256[s256];[0:v]scale=128:128[s128];[0:v]scale=64:64[s64];[0:v]scale=48:48[s48];[0:v]scale=32:32[s32];[0:v]scale=16:16[s16]" `
    -map "[s256]" -map "[s128]" -map "[s64]" -map "[s48]" -map "[s32]" -map "[s16]" `
    "$icoOutput"

# 2. Square150x150Logo.scale-200.png (300x300)
Write-Host "[2/9] Generating Square150x150Logo.scale-200.png (300x300)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=300:300" (Join-Path $OutputDir "Square150x150Logo.scale-200.png")

# 3. Square44x44Logo.scale-200.png (88x88)
Write-Host "[3/9] Generating Square44x44Logo.scale-200.png (88x88)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=88:88" (Join-Path $OutputDir "Square44x44Logo.scale-200.png")

# 4. Square44x44Logo.targetsize-48_altform-lightunplated.png (48x48)
Write-Host "[4/9] Generating Square44x44Logo.targetsize-48_altform-lightunplated.png (48x48)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=48:48" (Join-Path $OutputDir "Square44x44Logo.targetsize-48_altform-lightunplated.png")

# 5. Square44x44Logo.targetsize-24_altform-unplated.png (24x24)
Write-Host "[5/9] Generating Square44x44Logo.targetsize-24_altform-unplated.png (24x24)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=24:24" (Join-Path $OutputDir "Square44x44Logo.targetsize-24_altform-unplated.png")

# 6. StoreLogo.png (50x50)
Write-Host "[6/9] Generating StoreLogo.png (50x50)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=50:50" (Join-Path $OutputDir "StoreLogo.png")

# 7. LockScreenLogo.scale-200.png (48x48)
Write-Host "[7/9] Generating LockScreenLogo.scale-200.png (48x48)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=48:48" (Join-Path $OutputDir "LockScreenLogo.scale-200.png")

# 8. Wide310x150Logo.scale-200.png (620x300, icon centered with transparent padding)
Write-Host "[8/9] Generating Wide310x150Logo.scale-200.png (620x300)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=300:300,pad=620:300:(620-iw)/2:(300-ih)/2:color=black@0.0" (Join-Path $OutputDir "Wide310x150Logo.scale-200.png")

# 9. SplashScreen.scale-200.png (1240x600, icon centered with transparent padding)
Write-Host "[9/9] Generating SplashScreen.scale-200.png (1240x600)..." -ForegroundColor Yellow
& ffmpeg -y -v error -i "$ImagePath" -vf "scale=300:300,pad=1240:600:(1240-iw)/2:(600-ih)/2:color=black@0.0" (Join-Path $OutputDir "SplashScreen.scale-200.png")

Write-Host "`nAll 9 icon assets successfully generated in: $OutputDir" -ForegroundColor Green
