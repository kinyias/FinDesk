<#
.SYNOPSIS
    Cài đặt & cấu hình máy chủ FinDesk LAN: PostgreSQL 16, DB/User, EF Core Migration,
    Windows Service (LanAccountingServer) và Windows Firewall (Private/Domain TCP 5000).
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$InstallDir,
    [string]$PgSuperPassword = "root",
    [string]$AppDbName = "findesk_prod",
    [string]$AppDbUser = "findesk",
    [string]$AppDbPassword = "",
    [int]$PgPort = 5432,
    [int]$ApiPort = 5000,
    [string]$RedistDir = "",
    [string]$SecretsFile = ""
)

$ErrorActionPreference = 'Stop'

$logDir = "C:\ProgramData\FinDesk\logs"
if (-not (Test-Path $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}
$logFile = Join-Path $logDir "setup-server.log"
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

function Write-Log([string]$Msg) {
    $ts = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
    $line = "[$ts] $Msg"
    Write-Host $line
    try {
        [System.IO.File]::AppendAllText($logFile, $line + [Environment]::NewLine, $utf8NoBom)
    }
    catch {
        # Không chặn luồng chính nếu không ghi được file log
    }
}

function Find-PsqlPath {
    $cmd = Get-Command psql.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    foreach ($ver in @('16', '17', '18', '15')) {
        $candidate = "C:\Program Files\PostgreSQL\$ver\bin\psql.exe"
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

function New-RandomHex([int]$ByteCount = 32) {
    $bytes = New-Object byte[] $ByteCount
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    }
    finally {
        $rng.Dispose()
    }
    return ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
}

function Escape-SqlLiteral([string]$Value) {
    if ($null -eq $Value) { return "" }
    return $Value.Replace("'", "''")
}

function Format-ConnectionStringValue([string]$Value) {
    if ($null -eq $Value) { return "" }
    if ($Value -match '[;"''\s]' -and ($Value.Contains(';') -or $Value.Contains('"') -or $Value.Contains("'") -or $Value.StartsWith(' ') -or $Value.EndsWith(' '))) {
        return '"' + $Value.Replace('"', '""') + '"'
    }
    return $Value
}

function Find-PostgresService([string]$PsqlPath) {
    if ($PsqlPath -match '\\PostgreSQL\\(\d+)\\') {
        $majorVer = $Matches[1]
        $matched = Get-Service -Name "postgresql*${majorVer}*" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($matched) { return $matched }
    }

    return (Get-Service -Name "postgresql*" -ErrorAction SilentlyContinue |
        Sort-Object @{ Expression = { $_.Status -ne 'Running' } }, Name |
        Select-Object -First 1)
}

function Wait-PostgresReady([int]$Port, [int]$TimeoutSeconds = 20) {
    for ($i = 0; $i -lt $TimeoutSeconds; $i++) {
        $client = New-Object System.Net.Sockets.TcpClient
        try {
            $async = $client.BeginConnect('127.0.0.1', $Port, $null, $null)
            if ($async.AsyncWaitHandle.WaitOne(500, $false)) {
                $client.EndConnect($async)
                return $true
            }
        }
        catch {
            # Cổng chưa sẵn sàng, chờ thử lại
        }
        finally {
            $client.Dispose()
        }
        Start-Sleep -Seconds 1
    }
    return $false
}

function Get-PostgresDataDirFromService([string]$ServiceName, [string]$PsqlPath) {
    try {
        $escapedSvc = $ServiceName.Replace("'", "''")
        $svcInfo = Get-CimInstance -ClassName Win32_Service -Filter "Name='$escapedSvc'" -ErrorAction SilentlyContinue
        if ($svcInfo -and -not [string]::IsNullOrWhiteSpace($svcInfo.PathName)) {
            if ($svcInfo.PathName -match '(?i)-D\s+"([^"]+)"') {
                return $Matches[1].Trim()
            }
            if ($svcInfo.PathName -match '(?i)-D\s+(\S+)') {
                return $Matches[1].Trim()
            }
        }
    }
    catch {
        # Fallback xuống thư mục data cạnh bin\
    }

    if (-not [string]::IsNullOrWhiteSpace($PsqlPath)) {
        $binDir = Split-Path -Path $PsqlPath -Parent
        $pgRoot = Split-Path -Path $binDir -Parent
        $candidate = Join-Path $pgRoot "data"
        if (Test-Path $candidate) { return $candidate }
    }

    return $null
}

function Write-PostgresRecentLog([string]$DataDir) {
    if ([string]::IsNullOrWhiteSpace($DataDir)) { return }
    $pgLogDir = Join-Path $DataDir "log"
    if (-not (Test-Path $pgLogDir)) { return }

    try {
        $latestLog = Get-ChildItem -Path $pgLogDir -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 1
        if ($latestLog) {
            Write-Log "Trích xuất log PostgreSQL ($($latestLog.Name)):"
            $tailLines = Get-Content -Path $latestLog.FullName -Tail 15 -ErrorAction SilentlyContinue
            foreach ($l in $tailLines) {
                Write-Log "[PG-LOG] $l"
            }
        }
    }
    catch {
        # Không chặn luồng lỗi chính
    }
}

try {
    if (-not [string]::IsNullOrWhiteSpace($SecretsFile) -and (Test-Path $SecretsFile)) {
        $secretLines = [System.IO.File]::ReadAllLines($SecretsFile, [System.Text.Encoding]::UTF8)
        if ($secretLines.Length -ge 1 -and -not [string]::IsNullOrWhiteSpace($secretLines[0])) {
            $PgSuperPassword = $secretLines[0]
        }
        if ($secretLines.Length -ge 2 -and -not [string]::IsNullOrWhiteSpace($secretLines[1])) {
            $AppDbPassword = $secretLines[1]
        }
    }

    if ($AppDbUser -notmatch '^[a-zA-Z_][a-zA-Z0-9_]*$') {
        throw "Tên user PostgreSQL '$AppDbUser' không hợp lệ."
    }
    if ($AppDbName -notmatch '^[a-zA-Z_][a-zA-Z0-9_]*$') {
        throw "Tên database '$AppDbName' không hợp lệ."
    }

    if ([string]::IsNullOrWhiteSpace($AppDbPassword)) {
        $AppDbPassword = "FinDesk_" + (New-RandomHex -ByteCount 12)
    }

    Write-Log "================ FinDesk Server Setup (Windows PG-Safe v2) ================"
    Write-Log "Bắt đầu thiết lập FinDesk Server tại '$InstallDir'..."

    $apiDir = Join-Path $InstallDir "Api"
    $apiExe = Join-Path $apiDir "Accounting.Api.exe"
    if (-not (Test-Path $apiExe)) {
        throw "Không tìm thấy '$apiExe'. Vui lòng kiểm tra lại thư mục cài đặt."
    }

    # 1. Kiểm tra hoặc cài đặt PostgreSQL 16 Silent
    $psqlPath = Find-PsqlPath
    if (-not $psqlPath -and -not [string]::IsNullOrWhiteSpace($RedistDir) -and (Test-Path $RedistDir)) {
        $pgSetup = Get-ChildItem -Path $RedistDir -Filter "postgresql*windows-x64.exe" -ErrorAction SilentlyContinue |
            Select-Object -First 1 -ExpandProperty FullName
        if ($pgSetup -and (Test-Path $pgSetup)) {
            Write-Log "Chưa thấy PostgreSQL trên máy. Đang chạy bộ cài silent: $pgSetup"
            $pgArgs = @(
                "--mode", "unattended",
                "--unattendedmodeui", "none",
                "--superpassword", $PgSuperPassword,
                "--servicename", "postgresql-x64-16",
                "--serverport", "$PgPort",
                "--locale", "C"
            )
            $proc = Start-Process -FilePath $pgSetup -ArgumentList $pgArgs -Wait -PassThru -NoNewWindow
            if ($proc.ExitCode -ne 0) {
                throw "Cài đặt PostgreSQL thất bại với mã lỗi $($proc.ExitCode)."
            }
            $psqlPath = Find-PsqlPath
        }
    }

    if (-not $psqlPath) {
        throw "Không tìm thấy PostgreSQL (psql.exe) trên máy chủ và không có file cài đặt PostgreSQL 16 trong redist\. Vui lòng cài PostgreSQL 16 rồi chạy lại setup-server.ps1."
    }

    Write-Log "Đã phát hiện PostgreSQL CLI: $psqlPath"

    # Đảm bảo dịch vụ PostgreSQL đang chạy nếu có service cục bộ
    $pgService = Find-PostgresService -PsqlPath $psqlPath
    $preDataDir = if ($pgService) { Get-PostgresDataDirFromService -ServiceName $pgService.Name -PsqlPath $psqlPath } else { $null }
    $preTuningPath = if (-not [string]::IsNullOrWhiteSpace($preDataDir)) { Join-Path (Join-Path $preDataDir "conf.d") "findesk-tuning.conf" } else { $null }

    if ($preTuningPath -and (Test-Path $preTuningPath)) {
        $existingPreTuning = [System.IO.File]::ReadAllText($preTuningPath)
        if ($existingPreTuning -match 'effective_io_concurrency') {
            Write-Log "Phát hiện cấu hình tinh chỉnh cũ không tương thích Windows tại '$preTuningPath'. Đang xóa trước khi khởi động PostgreSQL..."
            Remove-Item -Path $preTuningPath -Force -ErrorAction SilentlyContinue
        }
    }

    if ($pgService -and $pgService.Status -ne 'Running') {
        Write-Log "Khởi động service $($pgService.Name)..."
        try {
            Start-Service -Name $pgService.Name
            $pgService.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
        }
        catch {
            if ($preTuningPath -and (Test-Path $preTuningPath)) {
                Write-Log "Cảnh báo: Không thể khởi động $($pgService.Name) ($($_.Exception.Message)). Thử xóa '$preTuningPath' và khởi động lại..."
                Remove-Item -Path $preTuningPath -Force -ErrorAction SilentlyContinue
                try {
                    Start-Service -Name $pgService.Name
                    $pgService.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
                }
                catch {
                    Write-PostgresRecentLog -DataDir $preDataDir
                    throw
                }
            }
            else {
                Write-PostgresRecentLog -DataDir $preDataDir
                throw
            }
        }
    }

    if (-not (Wait-PostgresReady -Port $PgPort -TimeoutSeconds 20)) {
        throw "PostgreSQL chưa lắng nghe trên cổng 127.0.0.1:$PgPort sau 20 giây."
    }

    # 1b. Tự động tinh chỉnh PostgreSQL theo RAM máy chủ (conf.d/findesk-tuning.conf)
    $tuningPath = $null
    $hadExistingTuning = $false
    $existingTuning = ""
    try {
        $env:PGPASSWORD = $PgSuperPassword
        $pgDataDir = (& $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -tAc "SHOW data_directory;" 2>$null | Out-String).Trim()
        if (-not [string]::IsNullOrWhiteSpace($pgDataDir) -and (Test-Path $pgDataDir)) {
            $totalRamBytes = (Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction SilentlyContinue).TotalPhysicalMemory
            $ramMb = if ($totalRamBytes -gt 0) { [int][math]::Floor($totalRamBytes / 1MB) } else { 4096 }

            $sharedBuffersMb = [int][math]::Min(1024, [math]::Max(128, [math]::Floor($ramMb * 0.125)))
            $effectiveCacheMb = [int][math]::Min(8192, [math]::Max(512, [math]::Floor($ramMb * 0.50)))
            $maintenanceWorkMb = [int][math]::Min(512, [math]::Max(64, [math]::Floor($ramMb * 0.08)))
            $workMemMb = if ($ramMb -ge 8192) { 16 } else { 8 }

            $confDDir = Join-Path $pgDataDir "conf.d"
            if (-not (Test-Path $confDDir)) {
                New-Item -ItemType Directory -Path $confDDir -Force | Out-Null
            }

            $tuningPath = Join-Path $confDDir "findesk-tuning.conf"
            $tuningContent = @"
# FinDesk LAN Server PostgreSQL Auto-Tuning (Windows, RAM: ${ramMb}MB)
shared_buffers = '${sharedBuffersMb}MB'
effective_cache_size = '${effectiveCacheMb}MB'
work_mem = '${workMemMb}MB'
maintenance_work_mem = '${maintenanceWorkMb}MB'
random_page_cost = 1.1
checkpoint_completion_target = 0.9
autovacuum_naptime = 30s
autovacuum_vacuum_scale_factor = 0.05
autovacuum_analyze_scale_factor = 0.02
"@
            $needsRestart = $false

            $hadExistingTuning = Test-Path $tuningPath
            $existingTuning = if ($hadExistingTuning) { [System.IO.File]::ReadAllText($tuningPath) } else { "" }
            if ($existingTuning -ne $tuningContent) {
                [System.IO.File]::WriteAllText($tuningPath, $tuningContent, $utf8NoBom)
                $needsRestart = $true
            }

            $pgConfPath = Join-Path $pgDataDir "postgresql.conf"
            if (Test-Path $pgConfPath) {
                $pgConfText = [System.IO.File]::ReadAllText($pgConfPath)
                if ($pgConfText -notmatch "(?m)^\s*include_dir\s*=\s*'conf\.d'") {
                    $pgConfText = $pgConfText.TrimEnd() + "`r`ninclude_dir = 'conf.d'`r`n"
                    [System.IO.File]::WriteAllText($pgConfPath, $pgConfText, $utf8NoBom)
                    $needsRestart = $true
                }
            }

            if ($needsRestart -and $pgService) {
                Write-Log "Áp dụng tinh chỉnh PostgreSQL (RAM=${ramMb}MB, shared_buffers=${sharedBuffersMb}MB, effective_cache_size=${effectiveCacheMb}MB) và khởi động lại $($pgService.Name)..."
                Restart-Service -Name $pgService.Name -Force
                $pgService.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
                if (-not (Wait-PostgresReady -Port $PgPort -TimeoutSeconds 20)) {
                    throw "PostgreSQL không sẵn sàng sau khi khởi động lại với cấu hình tinh chỉnh."
                }
            }
        }
    }
    catch {
        Write-Log "Cảnh báo: Không thể tự động tinh chỉnh PostgreSQL ($($_.Exception.Message)). Khôi phục cấu hình trước đó và tiếp tục..."
        Write-PostgresRecentLog -DataDir $pgDataDir
        try {
            if (-not [string]::IsNullOrWhiteSpace($tuningPath)) {
                if ($hadExistingTuning) {
                    [System.IO.File]::WriteAllText($tuningPath, $existingTuning, $utf8NoBom)
                }
                elseif (Test-Path $tuningPath) {
                    Remove-Item -Path $tuningPath -Force -ErrorAction SilentlyContinue
                }
            }

            if ($pgService) {
                $pgService.Refresh()
                if ($pgService.Status -ne 'Running') {
                    Start-Service -Name $pgService.Name
                    $pgService.WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
                }
                [void](Wait-PostgresReady -Port $PgPort -TimeoutSeconds 20)
            }
        }
        catch {
            Write-Log "Cảnh báo khi khôi phục service PostgreSQL: $($_.Exception.Message)"
        }
    }
    finally {
        $env:PGPASSWORD = ""
    }

    # 2. Khởi tạo role và database findesk_prod
    $localConfigPath = Join-Path $apiDir "appsettings.Local.json"
    if (-not (Test-Path $localConfigPath)) {
        if (-not (Wait-PostgresReady -Port $PgPort -TimeoutSeconds 20)) {
            throw "Dịch vụ PostgreSQL không sẵn sàng trên cổng 127.0.0.1:$PgPort."
        }

        Write-Log "Khởi tạo user '$AppDbUser' và database '$AppDbName' trong PostgreSQL..."
        $escapedDbUserLiteral = Escape-SqlLiteral $AppDbUser
        $escapedDbNameLiteral = Escape-SqlLiteral $AppDbName
        $escapedDbPasswordLiteral = Escape-SqlLiteral $AppDbPassword

        $env:PGPASSWORD = $PgSuperPassword
        try {
            $roleExists = (& $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -tAc "SELECT 1 FROM pg_roles WHERE rolname = '$escapedDbUserLiteral'" 2>$null | Out-String).Trim()
            if ($LASTEXITCODE -ne 0) {
                throw "Không thể kết nối PostgreSQL với tài khoản postgres. Kiểm tra lại mật khẩu quản trị hoặc dịch vụ PostgreSQL."
            }

            if ($roleExists -ne "1") {
                & $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -v ON_ERROR_STOP=1 -c "CREATE ROLE $AppDbUser WITH LOGIN PASSWORD '$escapedDbPasswordLiteral';"
                if ($LASTEXITCODE -ne 0) { throw "Không thể tạo role PostgreSQL '$AppDbUser'." }
            }
            else {
                & $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -v ON_ERROR_STOP=1 -c "ALTER ROLE $AppDbUser WITH LOGIN PASSWORD '$escapedDbPasswordLiteral';"
                if ($LASTEXITCODE -ne 0) { throw "Không thể cập nhật mật khẩu role '$AppDbUser'." }
            }

            $dbExists = (& $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$escapedDbNameLiteral'" 2>$null | Out-String).Trim()
            if ($dbExists -ne "1") {
                & $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $AppDbName OWNER $AppDbUser;"
                if ($LASTEXITCODE -ne 0) { throw "Không thể tạo database '$AppDbName'." }
            }

            & $psqlPath -h 127.0.0.1 -p $PgPort -U postgres -d $AppDbName -v ON_ERROR_STOP=1 -c "CREATE EXTENSION IF NOT EXISTS pg_trgm; CREATE EXTENSION IF NOT EXISTS unaccent;"
            if ($LASTEXITCODE -ne 0) { throw "Không thể kích hoạt extension pg_trgm/unaccent trên '$AppDbName'." }
        }
        finally {
            $env:PGPASSWORD = ""
        }

        $jwtSecret = New-RandomHex -ByteCount 32
        $connPassword = Format-ConnectionStringValue $AppDbPassword
        $localConfig = [ordered]@{
            Urls = "http://0.0.0.0:$ApiPort"
            ConnectionStrings = @{
                DefaultConnection = "Host=localhost;Port=$PgPort;Database=$AppDbName;Username=$AppDbUser;Password=$connPassword"
            }
            Jwt = @{
                Issuer = "FinDesk.LanServer"
                Audience = "FinDesk.Clients"
                SecretKey = $jwtSecret
                AccessTokenMinutes = 60
            }
            Cors = @{
                AllowAnyLanOrigin = $true
            }
            Database = @{
                AutoMigrateAndSeed = $true
            }
        }

        $localConfigJson = $localConfig | ConvertTo-Json -Depth 5
        [System.IO.File]::WriteAllText($localConfigPath, $localConfigJson, $utf8NoBom)
        Write-Log "Đã tạo tệp cấu hình bảo mật '$localConfigPath'."
    }
    else {
        Write-Log "Giữ nguyên tệp cấu hình hiện có '$localConfigPath' (chế độ nâng cấp an toàn)."
    }

    # Tạo thư mục sao lưu mặc định
    $backupRoot = "C:\ProgramData\FinDesk\Backups"
    if (-not (Test-Path $backupRoot)) {
        New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    }

    # 3. Chạy EF Core Migration & Seeding (--migrate-only)
    Write-Log "Đang chạy EF Core migration và khởi tạo dữ liệu gốc..."
    $migrateProc = Start-Process -FilePath $apiExe -ArgumentList "--migrate-only" -WorkingDirectory $apiDir -Wait -PassThru -NoNewWindow
    if ($migrateProc.ExitCode -ne 0) {
        throw "EF Core Migration (--migrate-only) thất bại với mã lỗi $($migrateProc.ExitCode). Kiểm tra logs tại '$apiDir\logs'."
    }

    # 4. Đăng ký hoặc cập nhật Windows Service LanAccountingServer (Automatic + Auto Recovery)
    # Lưu ý: KHÔNG dùng sc.exe delete trên service đang tồn tại để tránh lỗi 1072 (ERROR_SERVICE_MARKED_FOR_DELETE)
    # khi nâng cấp tự động từ chính service đó.
    $serviceName = "LanAccountingServer"
    $binPathArg = "`"$apiExe`""
    $existingSvc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existingSvc) {
        Write-Log "Cập nhật cấu hình Windows Service '$serviceName'..."
        if ($existingSvc.Status -ne 'Stopped') {
            Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
            $existingSvc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(25))
        }
        & sc.exe config $serviceName "binPath=" $binPathArg "start=" "auto" "DisplayName=" "FinDesk Accounting LAN Server" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Không thể cập nhật cấu hình Windows Service '$serviceName' (mã lỗi $LASTEXITCODE)." }
    }
    else {
        Write-Log "Đăng ký mới Windows Service '$serviceName'..."
        & sc.exe create $serviceName "binPath=" $binPathArg "start=" "auto" "DisplayName=" "FinDesk Accounting LAN Server" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Không thể tạo Windows Service '$serviceName' (mã lỗi $LASTEXITCODE)." }
    }

    & sc.exe description $serviceName "Máy chủ API, SignalR và sao lưu tự động trên mạng LAN cho phần mềm kế toán FinDesk." | Out-Null
    & sc.exe failure $serviceName "reset=" 86400 "actions=" "restart/5000/restart/15000/restart/30000" | Out-Null
    & sc.exe failureflag $serviceName 1 | Out-Null

    Write-Log "Đang khởi động Windows Service '$serviceName'..."
    Start-Service -Name $serviceName

    $healthOk = $false
    $healthUrl = "http://127.0.0.1:$ApiPort/api/health"
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $resp = Invoke-RestMethod -Uri $healthUrl -TimeoutSec 2 -ErrorAction Stop
            if ($resp.status -eq 'Healthy') {
                $healthOk = $true
                break
            }
        }
        catch {
            Start-Sleep -Seconds 1
        }
    }

    if (-not $healthOk) {
        throw "Windows Service '$serviceName' không phản hồi /api/health sau 30 giây."
    }
    Write-Log "Service '$serviceName' đã khởi động thành công trên cổng TCP $ApiPort."

    # 5. Mở Windows Firewall chỉ cho dải mạng nội bộ (Private & Domain)
    $ruleName = "FinDesk Accounting LAN API (TCP $ApiPort)"
    try {
        Remove-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
        New-NetFirewallRule `
            -DisplayName $ruleName `
            -Description "Cho phép các máy trạm LAN truy cập FinDesk Server cổng $ApiPort trong mạng Private/Domain (chặn Public)." `
            -Direction Inbound `
            -Protocol TCP `
            -LocalPort $ApiPort `
            -Profile Private, Domain `
            -Action Allow | Out-Null
        Write-Log "Đã cấu hình Windows Firewall Inbound Rule '$ruleName' (Profile: Private, Domain)."
    }
    catch {
        Write-Log "Thử fallback netsh advfirewall cho rule '$ruleName'..."
        & netsh advfirewall firewall delete rule "name=$ruleName" | Out-Null
        & netsh advfirewall firewall add rule "name=$ruleName" "dir=in" "action=allow" "protocol=TCP" "localport=$ApiPort" "profile=private,domain" | Out-Null
    }

    # 6. Lưu địa chỉ IP LAN hiện tại để hiển thị sau khi cài xong
    $detectScript = Join-Path $PSScriptRoot "detect-lan-ip.ps1"
    $lanInfoPath = "C:\ProgramData\FinDesk\server-lan-info.txt"
    if (Test-Path $detectScript) {
        $urls = & $detectScript -ApiPort $ApiPort -OutFile $lanInfoPath
        Write-Log "Địa chỉ truy cập LAN:`n$urls"
    }

    Write-Log "Hoàn tất thiết lập FinDesk Server."
}
catch {
    Write-Log "ERROR: $($_.Exception.Message)"
    if ($_.ScriptStackTrace) {
        Write-Log $_.ScriptStackTrace
    }
    exit 1
}
finally {
    $env:PGPASSWORD = ""
    if (-not [string]::IsNullOrWhiteSpace($SecretsFile) -and (Test-Path $SecretsFile)) {
        Remove-Item -Path $SecretsFile -Force -ErrorAction SilentlyContinue
    }
}
