<#>
.SYNOPSIS
    StudiaAI USB 自启动卸载脚本
    完全移除所有自启动配置
#>

[CmdletBinding()]
param()

function Write-Log {
    param([string]$Message, [string]$Level = "INFO")
    $timestamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
    $prefix = switch ($Level) {
        "ERROR" { "[❌ ERROR]" }
        "WARN"  { "[⚠️ WARN]" }
        "OK"    { "[✅ OK]" }
        default { "[ℹ️ INFO]" }
    }
    Write-Host "$timestamp $prefix $Message"
}

Write-Log "=== StudiaAI USB 自启动卸载程序 ==="

# 1. 删除任务计划程序
Write-Log "删除任务计划程序..."
schtasks /Delete /TN "StudiaAI_AutoBypass" /F 2>$null
if ($LASTEXITCODE -eq 0) {
    Write-Log "任务计划程序已删除" "OK"
} else {
    Write-Log "任务计划程序不存在或删除失败" "WARN"
}

# 2. 删除 Windows 服务
Write-Log "删除 Windows 服务..."
$serviceName = "StudiaAI_Bypass"
if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
    try {
        Stop-Service $serviceName -Force -ErrorAction Stop
        sc.exe delete $serviceName 2>$null
        Write-Log "Windows 服务已删除: $serviceName" "OK"
    }
    catch {
        Write-Log "服务删除失败: $_" "ERROR"
    }
} else {
    Write-Log "服务不存在" "WARN"
}

# 3. 删除所有可移动磁盘上的 autorun.inf
Write-Log "清理所有可移动磁盘上的 autorun.inf..."
Get-Volume | Where-Object { $_.DriveType -eq 'Removable' } | ForEach-Object {
    $driveLetter = $_.DriveLetter + ":"
    $autorunPath = Join-Path $driveLetter "autorun.inf"
    if (Test-Path $autorunPath) {
        try {
            Remove-Item $autorunPath -Force -ErrorAction Stop
            Write-Log "删除 $driveLetter\autorun.inf" "OK"
        }
        catch {
            Write-Log "删除 $driveLetter\autorun.inf 失败: $_" "WARN"
        }
    }
}

# 4. 清理注册表 (可选，清理可能的 Run 键)
$regPaths = @(
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run",
    "HKLM:\Software\Microsoft\Windows\CurrentVersion\Run"
)
foreach ($regPath in $regPaths) {
    if (Test-Path $regPath) {
        $value = Get-ItemProperty -Path $regPath -Name "StudiaAI_AutoBypass" -ErrorAction SilentlyContinue
        if ($value) {
            Remove-ItemProperty -Path $regPath -Name "StudiaAI_AutoBypass" -ErrorAction SilentlyContinue
            Write-Log "删除注册表启动项: $regPath\StudiaAI_AutoBypass" "OK"
        }
    }
}

Write-Log "=== 卸载完成 ===" -Level "OK"