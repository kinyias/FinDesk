<#
.SYNOPSIS
    Gỡ bỏ Windows Service LanAccountingServer và rule Firewall khi gỡ cài đặt FinDesk Server.
    Giữ nguyên dữ liệu PostgreSQL và thư mục sao lưu C:\ProgramData\FinDesk\Backups để tránh mất dữ liệu kế toán.
#>
param(
    [int]$ApiPort = 5000
)

$ErrorActionPreference = 'Continue'
$serviceName = "LanAccountingServer"
$ruleName = "FinDesk Accounting LAN API (TCP $ApiPort)"

$svc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20))
    }
    & sc.exe delete $serviceName | Out-Null
}

try {
    Remove-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
}
catch {
    & netsh advfirewall firewall delete rule "name=$ruleName" | Out-Null
}
