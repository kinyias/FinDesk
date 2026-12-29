<#
.SYNOPSIS
    Đóng gói self-contained FinDesk Server & Client (API + React wwwroot + DesktopShell)
    và biên dịch bộ cài đặt ServerSetup.exe / ClientSetup.exe bằng Inno Setup 6 (nếu có ISCC.exe).
#>
param(
    [switch]$DownloadWebView2Bootstrapper,
    [switch]$SkipFrontend,
    [switch]$SkipInnoSetup,
    [switch]$InstallInnoSetup,
    [switch]$SkipRedist,
    [switch]$ServerOnly,
    [string]$RuntimeIdentifier = "win-x64",
    [string]$Version = "1.0.0",
    [string]$MinClientVersion = "1.0.0",
    [string]$ReleaseNotes = "",
    [string]$GitHubRepo = "kinyias/FinDesk"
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

function Find-IsccPath {
    $isccCmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $candidates = @()
    if ($isccCmd) { $candidates += $isccCmd.Source }

    $candidates += @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    )

    return ($candidates | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) } | Select-Object -First 1)
}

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
Write-Host "[2/5] Publishing Accounting.Api ($RuntimeIdentifier, self-contained, v$Version)..." -ForegroundColor Yellow
dotnet publish $apiProj -c Release -r $RuntimeIdentifier --self-contained true -p:Version=$Version -o $serverApiDir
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
Write-Host "[3/5] Publishing Accounting.DesktopShell ($RuntimeIdentifier, self-contained, v$Version)..." -ForegroundColor Yellow
dotnet publish $shellProj -c Release -r $RuntimeIdentifier --self-contained true -p:Version=$Version -o $serverAppDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish Accounting.DesktopShell thất bại." }

# Nhân bản sang Client staging rồi ghi cấu hình chuẩn Production (tắt Dev UiUrl localhost:5173)
Copy-Item -Path (Join-Path $serverAppDir "*") -Destination $clientAppDir -Recurse -Force

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

$serverShellConfig = [ordered]@{
    Mode = "Server"
    ServerUrl = "http://localhost:5000"
    UiUrl = ""
    DeliveryPrinterName = ""
    InvoicePrinterName = ""
    DeliveryPaperSize = "A5"
    InvoicePaperSize = "A4"
    SilentPrint = $true
    IsConfigured = $true
}
$serverShellJson = $serverShellConfig | ConvertTo-Json -Depth 3
[System.IO.File]::WriteAllText((Join-Path $serverAppDir "appsettings.json"), $serverShellJson, $utf8NoBom)

$clientShellConfig = [ordered]@{
    Mode = "Client"
    ServerUrl = "http://192.168.1.100:5000"
    UiUrl = ""
    DeliveryPrinterName = ""
    InvoicePrinterName = ""
    DeliveryPaperSize = "A5"
    InvoicePaperSize = "A4"
    SilentPrint = $true
    IsConfigured = $false
}
$clientShellJson = $clientShellConfig | ConvertTo-Json -Depth 3
[System.IO.File]::WriteAllText((Join-Path $clientAppDir "appsettings.json"), $clientShellJson, $utf8NoBom)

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
    $isccPath = Find-IsccPath

    if (-not $isccPath -and $InstallInnoSetup) {
        $wingetCmd = Get-Command winget.exe -ErrorAction SilentlyContinue
        if (-not $wingetCmd) {
            throw "Không tìm thấy winget.exe để tự động cài Inno Setup 6. Vui lòng cài thủ công từ https://jrsoftware.org/isdl.php"
        }

        Write-Host "[5/5] Đang cài đặt Inno Setup 6 qua winget (JRSoftware.InnoSetup)..." -ForegroundColor Yellow
        & $wingetCmd.Source install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
        if ($LASTEXITCODE -ne 0) {
            throw "Cài đặt Inno Setup 6 qua winget thất bại (mã lỗi $LASTEXITCODE)."
        }
        $isccPath = Find-IsccPath
    }

    if ($isccPath) {
        $isccArgs = @("/DMyAppVersion=$Version")
        if ($SkipRedist) {
            $isccArgs += "/DSkipRedist=1"
            Write-Host "[5/5] SkipRedist enabled — bỏ qua nhúng redist\ để giảm dung lượng bộ cài." -ForegroundColor Cyan
        }

        Write-Host "[5/5] Compiling ServerSetup.iss (v$Version) via '$isccPath'..." -ForegroundColor Yellow
        & $isccPath @isccArgs (Join-Path $PSScriptRoot "ServerSetup.iss")
        if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed for ServerSetup.iss." }

        if (-not $ServerOnly) {
            Write-Host "[5/5] Compiling ClientSetup.iss (v$Version) via '$isccPath'..." -ForegroundColor Yellow
            & $isccPath @isccArgs (Join-Path $PSScriptRoot "ClientSetup.iss")
            if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed for ClientSetup.iss." }
        }

        $serverExePath = Join-Path $outputDir "ServerSetup.exe"
        $clientExePath = Join-Path $outputDir "ClientSetup.exe"
        $manifestPath = Join-Path $outputDir "latest.json"
        if (Test-Path $serverExePath) {
            $serverHash = (Get-FileHash -Path $serverExePath -Algorithm SHA256).Hash
            $serverSize = (Get-Item -Path $serverExePath).Length
            $tagName = "v$Version"
            $baseUrl = "https://github.com/$GitHubRepo/releases/download/$tagName"
            $notes = if ([string]::IsNullOrWhiteSpace($ReleaseNotes)) {
                "FinDesk $tagName - Cập nhật hệ thống."
            }
            else {
                $ReleaseNotes
            }

            $clientManifest = $null
            if ($ServerOnly -and (Test-Path $manifestPath)) {
                try {
                    $prevManifest = Get-Content -Path $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
                    if ($prevManifest.client) {
                        $clientManifest = $prevManifest.client
                        Write-Host "    Giữ nguyên thông tin client v$($clientManifest.version) từ latest.json cũ." -ForegroundColor Gray
                    }
                }
                catch {
                    Write-Warning "Không đọc được latest.json cũ để giữ mục client."
                }
            }
            elseif ((-not $ServerOnly) -and (Test-Path $clientExePath)) {
                $clientHash = (Get-FileHash -Path $clientExePath -Algorithm SHA256).Hash
                $clientSize = (Get-Item -Path $clientExePath).Length
                $clientManifest = [ordered]@{
                    version            = $Version
                    minRequiredVersion = $MinClientVersion
                    fileName           = "ClientSetup.exe"
                    url                = "$baseUrl/ClientSetup.exe"
                    sha256             = $clientHash
                    sizeBytes          = $clientSize
                }
            }

            $manifest = [ordered]@{
                version      = $Version
                releasedAt   = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
                releaseNotes = $notes
                server       = [ordered]@{
                    fileName  = "ServerSetup.exe"
                    url       = "$baseUrl/ServerSetup.exe"
                    sha256    = $serverHash
                    sizeBytes = $serverSize
                }
                client       = $clientManifest
            }
            $utf8NoBomManifest = [System.Text.UTF8Encoding]::new($false)
            [System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 4), $utf8NoBomManifest)
            Write-Host "Đã tạo manifest update tại '$manifestPath'." -ForegroundColor Green
        }

        Write-Host "Đã tạo thành công bộ cài đặt tại '$outputDir':" -ForegroundColor Green
        Get-ChildItem $outputDir | Where-Object { $_.Extension -in ".exe", ".json" } | ForEach-Object { Write-Host "  - $($_.FullName)" }
    }
    else {
        Write-Warning "[5/5] Không tìm thấy Inno Setup 6 (ISCC.exe). Thư mục staging Server & Client đã sẵn sàng tại '$stagingRoot'."
        Write-Host "    Để cài Inno Setup 6 và xuất file .exe tự động, chạy:" -ForegroundColor Cyan
        Write-Host "      winget install --id JRSoftware.InnoSetup -e" -ForegroundColor Gray
        Write-Host "    Hoặc chạy trực tiếp:" -ForegroundColor Cyan
        Write-Host "      .\installer\build-release.ps1 -InstallInnoSetup -DownloadWebView2Bootstrapper" -ForegroundColor Gray
    }
}

Write-Host "Hoàn tất build release staging tại '$stagingRoot'." -ForegroundColor Green
