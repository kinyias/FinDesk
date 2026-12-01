<#
.SYNOPSIS
    Đóng gói self-contained FinDesk Server & Client (API + React wwwroot + DesktopShell)
    và biên dịch bộ cài đặt ServerSetup.exe / ClientSetup.exe bằng Inno Setup 6 (nếu có ISCC.exe).
#>
param(
    [switch]$DownloadWebView2Bootstrapper,
    [switch]$SkipFrontend,
    [switch]$SkipInnoSetup,
    [string]$RuntimeIdentifier = "win-x64"
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Path $PSScriptRoot -Parent
$webRoot = Join-Path $repoRoot "src\accounting-web"
$apiProj = Join-Path $repoRoot "src\Accounting.Api\Accounting.Api.csproj"
$shellProj = Join-Path $repoRoot "src\Accounting.DesktopShell\Accounting.DesktopShell.csproj"

$stagingRoot = Join-Path $PSScriptRoot "staging"
$serverApiDir = Join-Path $stagingRoot "Server\Api"
$serverAppDir = Join-Path $stagingRoot "Server\App"
$clientAppDir = Join-Path $stagingRoot "Client\App"
$redistDir = Join-Path $PSScriptRoot "redist"
$outputDir = Join-Path $PSScriptRoot "Output"

Write-Host "=== FinDesk Release Builder ($RuntimeIdentifier) ===" -ForegroundColor Cyan

# Dọn sạch thư mục staging
if (Test-Path $stagingRoot) {
    Remove-Item -Path $stagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $serverApiDir, $serverAppDir, $clientAppDir, $redistDir, $outputDir -Force | Out-Null

# 1. Build accounting-web (React + Vite)
if (-not $SkipFrontend) {
    Write-Host "[1/5] Building accounting-web static assets..." -ForegroundColor Yellow
    Push-Location $webRoot
    try {
        npm run build
        if ($LASTEXITCODE -ne 0) { throw "Frontend vite build thất bại." }
    }
    finally {
        Pop-Location
    }
}

$distDir = Join-Path $webRoot "dist"
if (-not (Test-Path (Join-Path $distDir "index.html"))) {
    throw "Không tìm thấy '$distDir\index.html'. Hãy chạy npm run build trước."
}

# 2. Publish Accounting.Api (Self-contained .NET 10 + SPA wwwroot)
Write-Host "[2/5] Publishing Accounting.Api ($RuntimeIdentifier, self-contained)..." -ForegroundColor Yellow
dotnet publish $apiProj -c Release -r $RuntimeIdentifier --self-contained true -o $serverApiDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish Accounting.Api thất bại." }

# Loại bỏ file cấu hình Development khỏi gói Release
$devConfig = Join-Path $serverApiDir "appsettings.Development.json"
if (Test-Path $devConfig) {
    Remove-Item $devConfig -Force
}

$wwwrootDir = Join-Path $serverApiDir "wwwroot"
New-Item -ItemType Directory -Path $wwwrootDir -Force | Out-Null
Copy-Item -Path (Join-Path $distDir "*") -Destination $wwwrootDir -Recurse -Force
Write-Host "    Copied static SPA bundle into '$wwwrootDir'." -ForegroundColor Gray

# 3. Publish Accounting.DesktopShell (Self-contained .NET 10 WPF + WebView2)
Write-Host "[3/5] Publishing Accounting.DesktopShell ($RuntimeIdentifier, self-contained)..." -ForegroundColor Yellow
dotnet publish $shellProj -c Release -r $RuntimeIdentifier --self-contained true -o $serverAppDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish Accounting.DesktopShell thất bại." }

# Nhân bản sang Client staging rồi ghi cấu hình chuẩn Production (tắt Dev UiUrl localhost:5173)
Copy-Item -Path (Join-Path $serverAppDir "*") -Destination $clientAppDir -Recurse -Force

$serverShellConfig = [ordered]@{
    Mode = "Server"
    ServerUrl = "http://localhost:5000"
    UiUrl = ""
    DeliveryPrinterName = ""
    InvoicePrinterName = ""
    DeliveryPaperSize = "A5"
    InvoicePaperSize = "A4"
    IsConfigured = $true
}
$serverShellConfig | ConvertTo-Json -Depth 3 | Set-Content -Path (Join-Path $serverAppDir "appsettings.json") -Encoding UTF8

$clientShellConfig = [ordered]@{
    Mode = "Client"
    ServerUrl = "http://192.168.1.100:5000"
    UiUrl = ""
    DeliveryPrinterName = ""
    InvoicePrinterName = ""
    DeliveryPaperSize = "A5"
    InvoicePaperSize = "A4"
    IsConfigured = $false
}
$clientShellConfig | ConvertTo-Json -Depth 3 | Set-Content -Path (Join-Path $clientAppDir "appsettings.json") -Encoding UTF8

# 4. Tùy chọn tải WebView2 Runtime Evergreen Bootstrapper
if ($DownloadWebView2Bootstrapper) {
    $wv2Path = Join-Path $redistDir "MicrosoftEdgeWebview2Setup.exe"
    if (-not (Test-Path $wv2Path)) {
        Write-Host "[4/5] Downloading Microsoft Edge WebView2 Evergreen Bootstrapper..." -ForegroundColor Yellow
        Invoke-WebRequest -Uri "https://go.microsoft.com/fwlink/p/?LinkId=2124703" -OutFile $wv2Path
    }
}
else {
    Write-Host "[4/5] Skipping WebView2 download (dùng -DownloadWebView2Bootstrapper nếu cần tải mới)." -ForegroundColor Gray
}

# 5. Biên dịch Inno Setup 6 (nếu có ISCC.exe)
if (-not $SkipInnoSetup) {
    $isccCandidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )
    $isccCmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($isccCmd) { $isccCandidates = @($isccCmd.Source) + $isccCandidates }

    $isccPath = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($isccPath) {
        Write-Host "[5/5] Compiling ServerSetup.iss & ClientSetup.iss via '$isccPath'..." -ForegroundColor Yellow
        & $isccPath (Join-Path $PSScriptRoot "ServerSetup.iss")
        if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed for ServerSetup.iss." }

        & $isccPath (Join-Path $PSScriptRoot "ClientSetup.iss")
        if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed for ClientSetup.iss." }

        Write-Host "Đã tạo thành công bộ cài đặt tại '$outputDir':" -ForegroundColor Green
        Get-ChildItem $outputDir -Filter "*.exe" | ForEach-Object { Write-Host "  - $($_.FullName)" }
    }
    else {
        Write-Warning "[5/5] Không tìm thấy Inno Setup 6 (ISCC.exe). Thư mục staging Server & Client đã sẵn sàng tại '$stagingRoot'. Hãy cài Inno Setup 6 rồi chạy lại script này để xuất ServerSetup.exe & ClientSetup.exe."
    }
}

Write-Host "Hoàn tất build release staging tại '$stagingRoot'." -ForegroundColor Green
