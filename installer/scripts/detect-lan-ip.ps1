<#
.SYNOPSIS
    Dò danh sách địa chỉ IPv4 mạng LAN hoạt động trên máy chủ FinDesk.
#>
param(
    [int]$ApiPort = 5000,
    [string]$OutFile = ""
)

$ErrorActionPreference = 'Stop'

$ips = @()
try {
    $candidates = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
        Where-Object {
            $_.IPAddress -ne '127.0.0.1' -and
            $_.IPAddress -notlike '169.254.*' -and
            $_.PrefixOrigin -ne 'WellKnown' -and
            $_.InterfaceAlias -notmatch 'vEthernet|Loopback|WSL|Docker|VMware|VirtualBox|Hyper-V|Teredo|isatap'
        } |
        Sort-Object @{ Expression = {
            if ($_.IPAddress -like '192.168.*') { 0 }
            elseif ($_.IPAddress -like '10.*') { 1 }
            else { 2 }
        }}, InterfaceMetric

    $ips = @($candidates | Select-Object -ExpandProperty IPAddress -Unique)
}
catch {
    $ips = @([System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName()) |
        Where-Object { $_.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork -and -not [System.Net.IPAddress]::IsLoopback($_) } |
        ForEach-Object { $_.ToString() } |
        Where-Object { $_ -notlike '169.254.*' } |
        Select-Object -Unique)
}

if ($ips.Count -eq 0) {
    $lines = @("http://localhost:$ApiPort (Chưa phát hiện card mạng LAN khả dụng — kiểm tra lại Wi-Fi/Ethernet)")
}
else {
    $lines = $ips | ForEach-Object { "http://${_}:$ApiPort" }
}

$outputText = ($lines -join [Environment]::NewLine)
if (-not [string]::IsNullOrWhiteSpace($OutFile)) {
    $parentDir = Split-Path -Path $OutFile -Parent
    if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path $parentDir)) {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }
    $utf8WithBom = [System.Text.UTF8Encoding]::new($true)
    [System.IO.File]::WriteAllText($OutFile, $outputText, $utf8WithBom)
}

Write-Output $outputText
