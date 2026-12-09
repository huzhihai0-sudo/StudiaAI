# 在当前电脑（当前用户）上安装 StudiaAI U 盘插入自动启动监听
# 不需要管理员权限；仅对你自己安装过本脚本的电脑生效；随时可运行 uninstall-autolaunch.ps1 卸载。

$ErrorActionPreference = 'Stop'
$taskName = "StudiaAI-UsbAutoLaunch"
$installDir = Join-Path $env:LOCALAPPDATA "StudiaAI-UsbWatcher"
New-Item -ItemType Directory -Force $installDir | Out-Null

$src = Join-Path $PSScriptRoot "usb-watcher.ps1"
$dst = Join-Path $installDir "usb-watcher.ps1"
Copy-Item $src $dst -Force

$action = New-ScheduledTaskAction -Execute "powershell.exe" `
    -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$dst`""
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Days 365)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
Start-ScheduledTask -TaskName $taskName

Write-Host "已安装并启动本机 U 盘插入监听 ($taskName)。"
Write-Host "现在插入包含 StudiaAI.exe 与 .studiaai-usb 的 U 盘时，会自动打开 StudiaAI。"
Write-Host "如需卸载，请运行 uninstall-autolaunch.ps1。"
