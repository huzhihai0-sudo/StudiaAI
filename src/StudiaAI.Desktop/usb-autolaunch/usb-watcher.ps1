<#>
.SYNOPSIS
    StudiaAI USB 实时监听器
    检测 U 盘插入事件，自动启动 StudiaAI

.DESCRIPTION
    无需管理员权限，用户级运行。
    使用 WMI 事件监听 USB 设备插入，检测到 STUDIAI_USB 标签的卷时自动启动 StudiaAI.exe

.EXAMPLE
    .\usb-watcher.ps1
    # 启动监听，按 Ctrl+C 停止
#>

[CmdletBinding()]
param(
    [Parameter()]
    [string]$AppPath = "StudiaAI.exe",

    [Parameter()]
    [switch]$Minimized,

    [Parameter()]
    [int]$PollIntervalMs = 2000
)

function Write-Log {
    param([string]$Message, [string]$Level = "INFO")
    $timestamp = Get-Date -Format "HH:mm:ss"
    $prefix = switch ($Level) {
        "ERROR" { "[❌]" }
        "WARN"  { "[⚠️]" }
        "OK"    { "[✅]" }
        default { "[ℹ️]" }
    }
    Write-Host "$timestamp $prefix $Message"
}

$minimizedArgs = if ($Minimized) { "--auto-bypass --minimized" } else { "--auto-bypass" }

Write-Log "=== StudiaAI USB 监听器启动 ==="
Write-Log "监听间隔: ${PollIntervalMs}ms"
Write-Log "启动参数: $minimizedArgs"
Write-Log "按 Ctrl+C 停止监听"

# 已启动的进程记录 (避免重复启动)
$startedDrives = @{}

# WMI 查询：监听卷挂载事件
$wmiQuery = "SELECT * FROM __InstanceCreationEvent WITHIN 2 WHERE TargetInstance ISA 'Win32_Volume' AND TargetInstance.DriveType = 2"

Write-Log "启动 WMI 事件监听..."
try {
    Register-WmiEvent -Query $wmiQuery -SourceIdentifier "StudiaAI_USB_Insert" -ErrorAction Stop | Out-Null
    Write-Log "WMI 事件监听已启动 (Win32_Volume 挂载事件)"
}
catch {
    Write-Log "WMI 事件注册失败，回退到轮询模式: $_" "WARN"
    $usePolling = $true
}

if (-not $usePolling) {
    # WMI 事件处理器
    $action = {
        $volume = $Event.SourceEventArgs.NewEvent.TargetInstance
        if ($volume.DriveType -eq 2 -and $volume.FileSystemLabel -eq "STUDIAI_USB") {
            $drive = $volume.DriveLetter + ":"
            if (-not $global:startedDrives.ContainsKey($drive)) {
                $appPath = Join-Path $drive "StudiaAI.exe"
                if (Test-Path $appPath) {
                    Write-Log "检测到 STUDIAI_USB 卷: $drive，启动 StudiaAI..."
                    try {
                        $proc = Start-Process -FilePath $appPath -ArgumentList "--auto-bypass --minimized" -WorkingDirectory $drive -PassThru
                        $global:startedDrives[$drive] = $proc.Id
                        Write-Log "已启动: $appPath (PID: $($proc.Id))" "OK"
                    }
                    catch {
                        Write-Log "启动失败: $_" "ERROR"
                    }
                }
                else {
                    Write-Log "未找到 StudiaAI.exe: $appPath" "WARN"
                }
            }
        }
    }
    Register-ObjectEvent -SourceIdentifier "StudiaAI_USB_Insert" -Action $action | Out-Null
    Write-Log "事件处理器已注册，等待 U 盘插入..."
}

# 轮询备用方案
function Poll-UsbDrives {
    Get-Volume | Where-Object { $_.DriveType -eq 'Removable' -and $_.FileSystemLabel -eq "STUDIAI_USB" } | ForEach-Object {
        $drive = $_.DriveLetter + ":"
        if (-not $global:startedDrives.ContainsKey($drive)) {
            $appPath = Join-Path $drive "StudiaAI.exe"
            if (Test-Path $appPath) {
                Write-Log "轮询检测到 STUDIAI_USB 卷: $drive，启动 StudiaAI..."
                try {
                    $proc = Start-Process -FilePath $appPath -ArgumentList $global:minimizedArgs -WorkingDirectory $drive -PassThru
                    $global:startedDrives[$drive] = $proc.Id
                    Write-Log "已启动: $appPath (PID: $($proc.Id))" "OK"
                }
                catch {
                    Write-Log "启动失败: $_" "ERROR"
                }
            }
        }
    }
}

# 清理已移除的驱动器
function Cleanup-RemovedDrives {
    $currentDrives = Get-Volume | Where-Object { $_.DriveType -eq 'Removable' -and $_.FileSystemLabel -eq "STUDIAI_USB" } | ForEach-Object { $_.DriveLetter + ":" }
    $toRemove = $global:startedDrives.Keys | Where-Object { $_ -notin $currentDrives }
    foreach ($drive in $toRemove) {
        $global:startedDrives.Remove($drive)
        Write-Log "检测到 U 盘移除: $drive"
    }
}

Write-Log "=== StudiaAI USB 监听器运行中 ==="
Write-Log "请插入标签为 STUDIAI_USB 的 U 盘"
Write-Log "按 Ctrl+C 停止"

try {
    while ($true) {
        if ($usePolling) {
            Poll-UsbDrives
        }
        Cleanup-RemovedDrives
        Start-Sleep -Milliseconds $PollIntervalMs
    }
}
finally {
    Write-Log "正在停止监听器..."
    Unregister-Event -SourceIdentifier "StudiaAI_USB_Insert" -ErrorAction SilentlyContinue
    Remove-Event -SourceIdentifier "StudiaAI_USB_Insert" -ErrorAction SilentlyContinue
    Write-Log "监听器已停止"
}