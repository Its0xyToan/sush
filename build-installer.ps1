<#
.SYNOPSIS
    Builds the Release binaries and compiles the Sush MSI installer using WiX v5.
#>

$ErrorActionPreference = "Stop"

$ProjectRoot = $PSScriptRoot
$PublishDir = Join-Path $ProjectRoot "publish"
$InstallerWxs = Join-Path $ProjectRoot "installer\Package.wxs"
$MsiOutput = Join-Path $ProjectRoot "Sush-Setup.msi"

Write-Host "==> [1/4] Stopping any existing Sush instances..." -ForegroundColor Cyan
Stop-Process -Name QuickLauncher -Force -ErrorAction SilentlyContinue

Write-Host "==> [2/4] Publishing Release (win-x64, self-contained)..." -ForegroundColor Cyan
dotnet publish "$ProjectRoot\QuickLauncher.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o "$PublishDir"

if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet publish failed!"
    exit 1
}

# Ensure compiled XAML resources (.pri and .xbf) are present in publish dir
$ReleaseOutDir = Join-Path $ProjectRoot "bin\Release\net10.0-windows10.0.26100.0\win-x64"
$PriFile = Join-Path $ReleaseOutDir "QuickLauncher.pri"
if (Test-Path $PriFile) {
    Copy-Item $PriFile $PublishDir -Force
    Write-Host "Copied QuickLauncher.pri to publish directory." -ForegroundColor Gray
}
Get-ChildItem $ReleaseOutDir -Filter "*.xbf" -ErrorAction SilentlyContinue | ForEach-Object {
    Copy-Item $_.FullName $PublishDir -Force
}

Write-Host "==> [3/4] Checking WiX v5 installation..." -ForegroundColor Cyan
$wixCmd = Get-Command wix -ErrorAction SilentlyContinue
if (-not $wixCmd) {
    Write-Host "Installing WiX v5..." -ForegroundColor Yellow
    dotnet tool install --global wix --version 5.0.2
}

# Ensure UI extension is installed
try {
    wix extension add -g WixToolset.UI.wixext/5.0.2 2>$null
} catch {}

Write-Host "==> [4/4] Building MSI installer ($MsiOutput)..." -ForegroundColor Cyan
wix build "$InstallerWxs" `
    -ext WixToolset.UI.wixext `
    -d "ProjectDir=$ProjectRoot" `
    -d "PublishDir=$PublishDir" `
    -arch x64 `
    -o "$MsiOutput"

if ($LASTEXITCODE -eq 0 -and (Test-Path $MsiOutput)) {
    $item = Get-Item $MsiOutput
    $sizeMb = [Math]::Round($item.Length / 1MB, 2)
    Write-Host "`nSUCCESS! MSI Created at: $MsiOutput ($sizeMb MB)" -ForegroundColor Green
} else {
    Write-Error "WiX build failed to generate the MSI."
}
