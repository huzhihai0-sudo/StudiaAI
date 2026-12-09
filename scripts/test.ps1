# 运行全部自动化测试(.NET + 扩展)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
dotnet test tests/StudiaAI.Tests -c Release
Push-Location browser-extension; npm install --silent; npm test; Pop-Location
