# StudiaAI 本机 U 盘插入监听脚本（完全透明、用户级、一键可卸载）
# 原理：监听 Windows 原生 Win32_VolumeChangeEvent (EventType=2 表示卷到达/插入)。
# 仅当新插入的盘符下同时存在 .studiaai-usb 标记文件和 StudiaAI.exe，且 StudiaAI 未运行时启动。

$ErrorActionPreference = 'SilentlyContinue'
$query = "SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2"
Register-WmiEvent -Query $query -SourceIdentifier "StudiaAI.UsbArrival" | Out-Null

function Try-LaunchFromDrive([string]$drive) {
    if (-not $drive) { return }
    $root = $drive.TrimEnd('\') + '\'
    $candidates = @(
        (Join-Path $root "StudiaAI.exe"),
        (Join-Path $root "StudiaAI\StudiaAI.exe")
    )
    foreach ($exe in $candidates) {
        $dir = Split-Path $exe -Parent
        $marker = Join-Path $dir ".studiaai-usb"
        if ((Test-Path $exe) -and (Test-Path $marker)) {
            if (-not (Get-Process -Name "StudiaAI" -ErrorAction SilentlyContinue)) {
                Start-Process -FilePath $exe -WorkingDirectory $dir
            }
            return
        }
    }
}

try {
    while ($true) {
        $ev = Wait-Event -SourceIdentifier "StudiaAI.UsbArrival" -Timeout 5
        if ($ev) {
            $drive = $ev.SourceEventArgs.NewEvent.DriveName
            Remove-Event -EventIdentifier $ev.EventIdentifier
            Start-Sleep -Milliseconds 600
            Try-LaunchFromDrive $drive
        }
    }
}
finally {
    Unregister-Event -SourceIdentifier "StudiaAI.UsbArrival" -ErrorAction SilentlyContinue
}
