<#>
.SYNOPSIS
    StudiaAI USB 自启动安装脚本
    安装后插入 U 盘自动启动 StudiaAI 绕过模式

.DESCRIPTION
    该脚本会：
    1. 生成 autorun.inf 到 U 盘根目录
    2. 注册任务计划程序 (登录触发 + U盘插入事件触发)
    3. 可选：安装为 Windows 服务

.PARAMETER UsbDriveLetter
    U 盘盘符 (例如 E:)，不指定则自动检测带 STUDIAI_USB 标签的卷

.PARAMETER AppPath
    StudiaAI.exe 完整路径，不指定则默认 U 盘根目录

.PARAMETER AsService
    是否安装为 Windows 服务 (需管理员)

.PARAMETER Uninstall
    卸载已安装的自启动配置

.EXAMPLE
    # 自动检测 U 盘并安装
    .\install-autolaunch.ps1

.EXAMPLE
    # 指定盘符安装
    .\install-autolaunch.ps1 -UsbDriveLetter E:

.EXAMPLE
    # 安装为服务 (需管理员)
    .\install-autolaunch.ps1 -AsService

.EXAMPLE
    # 卸载
    .\install-autolaunch.ps1 -Uninstall
#>

[CmdletBinding()]
param(
    [Parameter()]
    [string]$UsbDriveLetter,

    [Parameter()]
    [string]$AppPath,

    [Parameter()]
    [switch]$AsService,

    [Parameter()]
    [switch]$Uninstall
)

# 需要管理员权限的操作
function Test-Admin {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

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

# 检测 U 盘
function Get-UsbDrive {
    param([string]$PreferredLetter)

    if ($PreferredLetter) {
        $drive = Get-Volume -DriveLetter $PreferredLetter.TrimEnd(':') -ErrorAction SilentlyContinue
        if ($drive -and $drive.DriveType -eq 'Removable') {
            return $drive.DriveLetter + ":"
        }
    }

    # 自动检测标签为 STUDIAI_USB 的卷
    $volumes = Get-Volume | Where-Object { $_.DriveType -eq 'Removable' -and $_.FileSystemLabel -eq 'STUDIAI_USB' }
    if ($volumes.Count -eq 1) {
        return $volumes[0].DriveLetter + ":"
    }
    elseif ($volumes.Count -gt 1) {
        Write-Log "检测到多个 STUDIAI_USB 标签的 U 盘，请指定 -UsbDriveLetter" "WARN"
        return $null
    }

    Write-Log "未检测到 STUDIAI_USB 标签的 U 盘，请插入 U 盘或指定 -UsbDriveLetter" "WARN"
    return $null
}

# 生成 autorun.inf
function New-AutorunInf {
    param([string]$UsbDrive, [string]$AppPath)
    $content = @"
[AutoRun]
open=$AppPath --auto-bypass --minimized
icon=$AppPath,0
label=StudiaAI 智能学习助手
action=启动 StudiaAI (绕过模式)
shell\bypass=StudiaAI 绕过模式
shell\bypass\command=$AppPath --auto-bypass
shell\normal=StudiaAI 普通模式
shell\normal\command=$AppPath
"@
    $autorunPath = Join-Path $UsbDrive "autorun.inf"
    $content | Out-File $autorunPath -Encoding ASCII
    Write-Log "生成 autorun.inf: $autorunPath" "OK"
}

# 注册任务计划程序
function Register-TaskScheduler {
    param([string]$UsbDrive, [string]$AppPath)
    $taskName = "StudiaAI_AutoBypass"
    $workingDir = $UsbDrive

    $taskXml = @"
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Author>StudiaAI</Author>
    <Description>StudiaAI USB 自启动绕过任务</Description>
    <Date>$(Get-Date -Format "yyyy-MM-dd")</Date>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
    </LogonTrigger>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="System"&gt;&lt;Select Path="System"&gt;*[System[Provider[@Name='Microsoft-Windows-DriverFrameworks-UserMode'] and EventID=20001]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>$AppPath</Command>
      <Arguments>--auto-bypass --minimized</Arguments>
      <WorkingDirectory>$UsbDrive</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"@
    $tempXml = [IO.Path]::GetTempFileName()
    $taskXml | Out-File $tempXml -Encoding UTF8

    try {
        # 删除旧任务
        schtasks /Delete /TN "StudiaAI_AutoBypass" /F 2>$null
        # 创建新任务
        schtasks /Create /TN "StudiaAI_AutoBypass" /XML $tempXml /F
        Write-Log "任务计划程序注册成功: StudiaAI_AutoBypass" "OK"
    }
    catch {
        Write-Log "任务计划程序注册失败: $_" "ERROR"
    }
    finally {
        Remove-Item $tempXml -ErrorAction SilentlyContinue
    }
}

# 安装 Windows 服务
function Install-WindowsService {
    param([string]$AppPath, [string]$UsbDrive)
    if (-not (Test-Admin)) {
        Write-Log "安装服务需要管理员权限，请以管理员运行 PowerShell" "WARN"
        return
    }
    $serviceName = "StudiaAI_Bypass"
    $displayName = "StudiaAI Bypass Service"
    $description = "StudiaAI USB 自启动绕过服务"

    # 删除旧服务
    if (Get-Service $serviceName -ErrorAction SilentlyContinue) {
        Stop-Service $serviceName -Force -ErrorAction SilentlyContinue
        sc.exe delete $serviceName 2>$null
    }

    New-Service -Name "StudiaAI_Bypass" `
        -BinaryPathName "`"$AppPath`" --service" `
        -DisplayName $displayName `
        -Description "StudiaAI USB 自启动绕过服务" `
        -StartupType Automatic
    Set-Service -Name "StudiaAI_Bypass" -StartupType Automatic
    Start-Service "StudiaAI_Bypass" -ErrorAction SilentlyContinue
    Write-Log "Windows 服务安装成功: $serviceName" "OK"
}

# 卸载
function Uninstall-All {
    Write-Log "开始卸载 StudiaAI 自启动配置..."

    # 删除任务计划
    schtasks /Delete /TN "StudiaAI_AutoBypass" /F 2>$null
    Write-Log "任务计划程序已删除" "OK"

    # 删除服务
    if (Get-Service "StudiaAI_Bypass" -ErrorAction SilentlyContinue) {
        Stop-Service "StudiaAI_Bypass" -Force -ErrorAction SilentlyContinue
        sc.exe delete "StudiaAI_Bypass" 2>$null
        Write-Log "Windows 服务已删除" "OK"
    }

    # 删除 autorun.inf (所有可移动磁盘)
    Get-Volume | Where-Object { $_.DriveType -eq 'Removable' } | ForEach-Object {
        $autorun = Join-Path ($_.DriveLetter + ":") "autorun.inf"
        if (Test-Path $autorun) {
            Remove-Item $autorun -Force -ErrorAction SilentlyContinue
            Write-Log "删除 $autorun" "OK"
        }
    }

    Write-Log "卸载完成" "OK"
}

# ============ 主流程 ============
Write-Log "=== StudiaAI USB 自启动安装程序 ==="

if ($Uninstall) {
    Uninstall-All
    exit 0
}

$usbDrive = Get-UsbDrive -PreferredLetter $UsbDriveLetter
if (-not $usbDrive) { exit 1 }

$appPath = $AppPath
if (-not $appPath) {
    $appPath = Join-Path $usbDrive "StudiaAI.exe"
}
$appPath = Resolve-Path $appPath -ErrorAction SilentlyContinue
if (-not $appPath) {
    Write-Log "未找到 StudiaAI.exe: $appPath" "ERROR"
    exit 1
}

Write-Log "U 盘: $usbDrive"
Write-Log "程序路径: $appPath"

# 1. 生成 autorun.inf
New-AutorunInf -UsbDrive $usbDrive -AppPath $appPath

# 2. 注册任务计划程序
Register-TaskScheduler -UsbDrive $usbDrive -AppPath $appPath

# 3. 可选：安装服务
if ($AsService) {
    Install-WindowsService -AppPath $appPath -UsbDrive $usbDrive
}

Write-Log "=== 安装完成 ==="
Write-Log "使用方式："
Write-Log "  1. 插入 U 盘 -> 自动启动绕过模式"
Write-Log "  2. 开机/登录 -> 自动后台运行 (任务计划程序)"
Write-Log "  3. 按 Ctrl+Alt+Shift+S -> 手动触发 (全局热键)"