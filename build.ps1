# Publishes DeskBar and the sample plugin to .\dist
param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$dist = Join-Path $PSScriptRoot 'dist'
# Stop before deleting half of a copy that is in use.
if (Get-Process DeskBar -ErrorAction Ignore | Where-Object { $_.Path -and $_.Path.StartsWith("$dist\", "OrdinalIgnoreCase") }) {
  throw "DeskBar is running from $dist. Right-click the bar, choose Exit DeskBar, then run this again."
}
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
dotnet publish "$PSScriptRoot/src/DeskBar" -c Release -r win-x64 --self-contained $SelfContained.IsPresent.ToString().ToLower() -o $dist
dotnet build "$PSScriptRoot/plugins/FocusTimer" -c Release
$sample = New-Item -ItemType Directory -Force "$dist/SamplePlugins/FocusTimer"
Copy-Item "$PSScriptRoot/plugins/FocusTimer/bin/Release/*/FocusTimer.dll" $sample
Copy-Item "$PSScriptRoot/plugins/examples/*.bar.json" "$dist/SamplePlugins"
Write-Host "Ready: $dist\DeskBar.exe"
