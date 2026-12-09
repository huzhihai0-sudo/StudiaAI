# 旧版 Windows 兼容构建(独立脚本:可单独拷贝到任意 checkout 的 scripts/ 下使用,不依赖 build.ps1)
#
# 背景:自 .NET 9 起运行时默认启用 CET(硬件控制流保护)。补丁级别较低的 Windows 10
# (例如 19045.2006)对 CET 支持不完整,程序会启动即退出,事件查看器报
# `Application Error` / KERNELBASE.dll / 0x80131506,以及 `.NET Runtime` 事件 1023。
# 本脚本用 -p:CetCompat=false 关闭 apphost 的 CET 标记来规避该问题。
#
#   ./scripts/build-legacy.ps1                 文件夹版 artifacts/legacy/StudiaAI
#   ./scripts/build-legacy.ps1 -SingleFile     单文件 exe artifacts/legacy-single/StudiaAI
#   ./scripts/build-legacy.ps1 -Version 0.3.0 -Runtime win-x64
#
# 注意:CETCompat=false 会把该程序排除在硬件影子栈保护之外。能装 Windows 更新就优先更新,
# 然后用默认的 build.ps1 构建。
param(
    [string]$Version = '',
    [switch]$SingleFile,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '未找到 dotnet;请先安装 .NET 10 SDK(https://dot.net/download)'
}

function Get-DefaultVersion {
    foreach ($file in @('Directory.Build.props', 'src/StudiaAI.Desktop/StudiaAI.Desktop.csproj')) {
        $path = Join-Path $root $file
        if (-not (Test-Path $path)) { continue }
        $node = ([xml](Get-Content $path)).Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1
        if ($node) { return [string]$node.Version }
    }
    return '0.2.0'
}

if (-not $Version) { $Version = Get-DefaultVersion }

if (-not $OutDir) {
    $OutDir = if ($SingleFile) { 'artifacts/legacy-single/StudiaAI' } else { 'artifacts/legacy/StudiaAI' }
}
if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }

# CetCompat 会改写 apphost 的 PE 标记;必须让宿主程序重新生成,
# 否则增量构建会直接复用旧 exe,开关看起来"不生效"。
Get-ChildItem -Path (Join-Path $root 'src/StudiaAI.Desktop/obj') -Recurse -Include 'apphost.exe', 'singlefilehost.exe' -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue

$pubArgs = @(
    'publish', 'src/StudiaAI.Desktop',
    '-c', 'Release',
    '-r', $Runtime,
    '--self-contained', 'true',
    '-p:PublishTrimmed=false',          # WPF 不支持裁剪
    '-p:PublishReadyToRun=false',
    '-p:CetCompat=false',               # 关键:关闭 CET 标记
    "-p:Version=$Version",
    '-o', $OutDir
)
if ($SingleFile) {
    $pubArgs += @(
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:DebugType=none'
    )
}

Write-Host ("旧版 Windows 兼容构建 {0}({1},{2})..." -f $Version, $Runtime, $(if ($SingleFile) { '单文件' } else { '文件夹' }))
& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败(退出码 $LASTEXITCODE)" }

New-Item -ItemType Directory -Force "$OutDir/data", "$OutDir/models", "$OutDir/logs", "$OutDir/docs", "$OutDir/usb-autolaunch" | Out-Null
if (Test-Path 'browser-extension') {
    Copy-Item browser-extension "$OutDir/browser-extension" -Recurse -Exclude node_modules,package-lock.json
}
if (Test-Path 'scripts/usb-autolaunch') {
    Copy-Item scripts/usb-autolaunch/* -Destination "$OutDir/usb-autolaunch" -Force
    if (Test-Path 'scripts/usb-autolaunch/autorun.inf') {
        Copy-Item scripts/usb-autolaunch/autorun.inf -Destination "$OutDir/autorun.inf" -Force
    }
}
Set-Content "$OutDir/.studiaai-usb" 'StudiaAI portable drive marker' -Encoding UTF8
Copy-Item README.md, THIRD_PARTY_NOTICES.md, LICENSE -Destination $OutDir -Force -ErrorAction SilentlyContinue
foreach ($doc in @('USER_GUIDE.md', 'KNOWN_LIMITATIONS.md', 'ARCHITECTURE.md')) {
    if (Test-Path (Join-Path 'docs' $doc)) { Copy-Item (Join-Path 'docs' $doc) "$OutDir/docs" -Force }
}
Set-Content "$OutDir/VERSION.txt" $Version -Encoding UTF8

@'
旧版 Windows 兼容构建说明
==========================
本包使用 -p:CetCompat=false 构建,用于未安装全部 Windows 更新的 Windows 10(如 19045.2006)。
自 .NET 9 起运行时默认启用 CET(硬件控制流保护);旧版 Windows 的 CET 支持不完整会导致
程序启动即退出,事件查看器报 0x80131506(KERNELBASE.dll)与 .NET Runtime 事件 1023。

代价:本程序不启用硬件强制影子栈。如果这台电脑可以安装 Windows 更新,建议改用默认构建
(scripts/build.ps1),或在更新后重新构建。
'@ | Set-Content "$OutDir/LEGACY-COMPAT.txt" -Encoding UTF8

@'
启动方式:
1. 直接打开本目录双击 StudiaAI.exe。
2. 如希望在自己常用电脑上[插入 U 盘自动打开],请右键用 PowerShell 运行 usb-autolaunch\install-autolaunch.ps1(一次安装,随时可卸载)。
3. Windows 10/11 禁止未安装监听器的电脑静默自动运行 U 盘 EXE,陌生电脑请通过自动播放提示或手动双击启动。
'@ | Set-Content "$OutDir/启动说明.txt" -Encoding UTF8

Get-ChildItem $OutDir -Recurse -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Get-FileHash -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash)  $($_.Path.Substring((Resolve-Path $OutDir).Path.Length + 1))" } |
    Set-Content "$OutDir/SHA256SUMS.txt" -Encoding ASCII

Write-Host ("完成: {0}" -f $OutDir)
Write-Host '本产物已关闭 CET 标记(旧版 Windows 兼容),详情见 LEGACY-COMPAT.txt'
