# Publishes DeskBar and the sample plugin to .\dist
param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$dist = Join-Path $PSScriptRoot 'dist'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
dotnet publish "$PSScriptRoot/src/DeskBar" -c Release -r win-x64 --self-contained $SelfContained.IsPresent.ToString().ToLower() -o $dist
dotnet build "$PSScriptRoot/plugins/FocusTimer" -c Release
$sample = New-Item -ItemType Directory -Force "$dist/SamplePlugins/FocusTimer"
Copy-Item "$PSScriptRoot/plugins/FocusTimer/bin/Release/*/FocusTimer.dll" $sample
Copy-Item "$PSScriptRoot/plugins/examples/*.bar.json" "$dist/SamplePlugins"
Write-Host "Ready: $dist\DeskBar.exe"
