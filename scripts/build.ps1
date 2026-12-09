# 构建并生成便携目录 artifacts/portable/StudiaAI(需在 Windows x64 + .NET 10 SDK 上运行)
param([string]$Version = "0.2.0")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent; Set-Location $root
$out = "artifacts/portable/StudiaAI"
if (Test-Path artifacts/portable) { Remove-Item artifacts/portable -Recurse -Force }
dotnet publish src/StudiaAI.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:Version=$Version -o $out
New-Item -ItemType Directory -Force "$out/data","$out/models","$out/logs","$out/docs","$out/usb-autolaunch" | Out-Null
Copy-Item browser-extension "$out/browser-extension" -Recurse -Exclude node_modules,package-lock.json
Copy-Item scripts/usb-autolaunch/* -Destination "$out/usb-autolaunch" -Force
Copy-Item scripts/usb-autolaunch/autorun.inf -Destination "$out/autorun.inf" -Force
Set-Content "$out/.studiaai-usb" "StudiaAI portable drive marker" -Encoding UTF8
Copy-Item README.md,THIRD_PARTY_NOTICES.md,LICENSE -Destination $out
Copy-Item docs/USER_GUIDE.md,docs/KNOWN_LIMITATIONS.md -Destination "$out/docs"
Set-Content "$out/VERSION.txt" $Version
@'
启动方式：
1. 直接打开本目录双击 StudiaAI.exe。
2. 如希望在自己常用电脑上[插入 U 盘自动打开]，请右键用 PowerShell 运行 usb-autolaunch\install-autolaunch.ps1（一次安装，随时可卸载）。
3. Windows 10/11 禁止未安装监听器的电脑静默自动运行 U 盘 EXE，陌生电脑请通过自动播放提示或手动双击启动。
'@ | Set-Content "$out/启动说明.txt" -Encoding UTF8
Get-ChildItem $out -Recurse -File | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path.Substring((Resolve-Path $out).Path.Length+1))" } | Set-Content "$out/SHA256SUMS.txt"
Write-Host "完成: $out"
