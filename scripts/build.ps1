# 构建并生成便携目录 artifacts/portable/StudiaAI(需在 Windows x64 + .NET 10 SDK 上运行)
param([string]$Version = "0.1.0")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent; Set-Location $root
$out = "artifacts/portable/StudiaAI"
if (Test-Path artifacts/portable) { Remove-Item artifacts/portable -Recurse -Force }
dotnet publish src/StudiaAI.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:Version=$Version -o $out
New-Item -ItemType Directory -Force "$out/data","$out/models","$out/logs","$out/docs" | Out-Null
Copy-Item browser-extension "$out/browser-extension" -Recurse -Exclude node_modules,package-lock.json
Copy-Item README.md,THIRD_PARTY_NOTICES.md -Destination $out
Copy-Item docs/USER_GUIDE.md,docs/KNOWN_LIMITATIONS.md -Destination "$out/docs"
Set-Content "$out/VERSION.txt" $Version
"启动方式:打开本目录,双击 StudiaAI.exe。Windows 不保证插入U盘后自动运行。" | Set-Content "$out/启动说明.txt" -Encoding UTF8
Get-ChildItem $out -Recurse -File | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path.Substring((Resolve-Path $out).Path.Length+1))" } | Set-Content "$out/SHA256SUMS.txt"
Write-Host "完成: $out"
