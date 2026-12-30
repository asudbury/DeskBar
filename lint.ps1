# Checks formatting, code style and analyzers. Use -Fix to repair what can be repaired.
param([switch]$Fix)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$solution = Join-Path $PSScriptRoot 'DeskBar.slnx'
if ($Fix) { dotnet format $solution } else { dotnet format $solution --verify-no-changes }
dotnet build $solution --no-incremental -v quiet
