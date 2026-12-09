# 卸载本机 StudiaAI U 盘插入自动启动监听并清理本地脚本
$ErrorActionPreference = 'SilentlyContinue'
$taskName = "StudiaAI-UsbAutoLaunch"
$installDir = Join-Path $env:LOCALAPPDATA "StudiaAI-UsbWatcher"

Stop-ScheduledTask -TaskName $taskName
Unregister-ScheduledTask -TaskName $taskName -Confirm:$false

Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object {
    $_.CommandLine -like "*StudiaAI-UsbWatcher*usb-watcher.ps1*"
} | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
Write-Host "已卸载 $taskName 并清理本地监听脚本。"
