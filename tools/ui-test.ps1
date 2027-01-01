# Starts the published app with its own data folder, drives it with UI Automation and saves screenshots.
# Made for CI: it changes the wallpaper and resolution, so do not run it on your own desktop.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This script is for CI only.' }
$root = Split-Path $PSScriptRoot
$out = New-Item -ItemType Directory -Force "$root/artifacts"
$dataDir = New-Item -ItemType Directory -Force "$env:RUNNER_TEMP/deskbar"
$env:DESKBAR_HOME = $dataDir.FullName

Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(int a, int b, string c, int d);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
[Win]::SetProcessDPIAware() | Out-Null
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { Write-Host "Resolution unchanged: $_" }
Start-Sleep 2
$w = [Win]::GetSystemMetrics(0); $h = [Win]::GetSystemMetrics(1)
Write-Host "Screen $w x $h"

function Rgb($r, $g, $b, $a = 255) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }
$paper = [System.Drawing.Bitmap]::new($w, $h)
$g = [System.Drawing.Graphics]::FromImage($paper); $g.SmoothingMode = 'AntiAlias'
$g.FillRectangle([System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.Point]::new(0, 0), [System.Drawing.Point]::new($w, $h), (Rgb 18 32 74), (Rgb 122 58 128)), 0, 0, $w, $h)
foreach ($i in 0..5) { $g.FillEllipse([System.Drawing.SolidBrush]::new((Rgb (60 + 30 * $i) (110 + 12 * $i) 230 34)), $w * 0.16 * $i - 200, $h * 0.55 - 90 * $i, 900, 900) }
$g.Dispose(); $paper.Save("$env:RUNNER_TEMP/wall.bmp", 'Bmp')
[Win]::SystemParametersInfo(20, 0, "$env:RUNNER_TEMP/wall.bmp", 3) | Out-Null
(New-Object -ComObject Shell.Application).MinimizeAll()

@{
  Items = @(
    @{ Id = 'clock'; Type = 'clock'; Zone = 'Center' }
    @{ Id = 'weather'; Type = 'weather'; Zone = 'Right'; Settings = @{ city = 'London' } }
    @{ Id = 'perf'; Type = 'performance'; Zone = 'Right' }
    @{ Id = 'caps'; Type = 'capslock'; Zone = 'Right' }
    @{ Id = 'gear'; Type = 'settings'; Zone = 'Right' }
  )
  KnownTypes = @('clock', 'weather', 'performance', 'capslock', 'settings')
} | ConvertTo-Json -Depth 6 | Set-Content "$dataDir/config.json"

$failures = [System.Collections.Generic.List[string]]::new()
$auto = [System.Windows.Automation.AutomationElement]
function Check($name, [scriptblock]$test, $seconds = 10) {
  $end = (Get-Date).AddSeconds($seconds)
  do { if (& $test) { Write-Host "PASS  $name"; return }; Start-Sleep -Milliseconds 300 } while ((Get-Date) -lt $end)
  Write-Host "FAIL  $name"; $failures.Add($name)
}
# Only real windows: the settings window also shows the text "DeskBar".
function Windows($title) {
  $c = [System.Windows.Automation.AndCondition]::new(
    [System.Windows.Automation.PropertyCondition]::new($auto::ProcessIdProperty, $app.Id),
    [System.Windows.Automation.PropertyCondition]::new($auto::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window),
    [System.Windows.Automation.PropertyCondition]::new($auto::NameProperty, $title))
  $auto::RootElement.FindFirst('Descendants', $c)
}
function Find($name) {
  $all = $auto::RootElement.FindAll('Descendants', [System.Windows.Automation.PropertyCondition]::new($auto::ProcessIdProperty, $app.Id))
  foreach ($e in $all) { try { if ($e.Current.Name -like $name -and $e.Current.ControlType.ProgrammaticName -ne 'ControlType.Text') { return $e } } catch { } }
}
function Press($name) {
  $e = Find $name
  if (-not $e) { Write-Host "FAIL  no control named '$name'"; $failures.Add("find $name"); return }
  $p = $null
  if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() }
  elseif ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $p.Toggle() }
  else { $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
  Start-Sleep -Milliseconds 700
}
function Shot($file, $x = 0, $y = 0, $width = $w, $height = $h) {
  $b = [System.Drawing.Bitmap]::new([int]$width, [int]$height)
  $q = [System.Drawing.Graphics]::FromImage($b)
  $q.CopyFromScreen([int]$x, [int]$y, 0, 0, $b.Size)
  $b.Save("$out/$file.png", 'Png'); $q.Dispose(); $b.Dispose()
}
function ShotWindow($file, $title) {
  $r = (Windows $title).Current.BoundingRectangle
  Shot $file $r.X $r.Y $r.Width $r.Height
}

$app = Start-Process "$root/dist/DeskBar.exe" -PassThru
try {
  Check 'bar opens' { Windows 'DeskBar' } 25
  Check 'weather loads' { Find 'London*' } 25
  Start-Sleep 20 # let the charts fill
  Shot 'bar' 0 0 $w 64
  Shot 'desktop'

  Press 'Performance'
  Check 'performance flyout opens' { Windows 'DeskBar flyout' }
  Shot 'performance' ($w - 720) 0 720 460
  Press 'Performance'
  Check 'second click closes the flyout' { -not (Windows 'DeskBar flyout') }
  Press 'London*'; Shot 'weather' ($w - 720) 0 720 460; Press 'London*'
  Press 'Calendar'; Shot 'calendar' ($w / 2 - 360) 0 720 460; Press 'Calendar'

  $before = (Find 'Caps Lock is*').Current.Name
  Press 'Caps Lock is*'
  Check 'caps lock indicator follows the key' { (Find 'Caps Lock is*').Current.Name -ne $before }
  Shot 'capslock' ($w - 720) 0 720 64
  Press 'Caps Lock is*'

  # Plug and play: drop files in while the app runs
  New-Item -ItemType Directory -Force "$dataDir/Plugins" | Out-Null
  Copy-Item "$root/dist/SamplePlugins/FocusTimer" "$dataDir/Plugins/FocusTimer" -Recurse
  Copy-Item "$root/dist/SamplePlugins/downloads.bar.json" "$dataDir/Plugins"
  Check 'DLL plugin appears without a restart' { Find 'Start or pause the focus timer' }
  Check 'JSON plugin appears without a restart' { Find 'Open Downloads' }
  Remove-Item "$dataDir/Plugins/downloads.bar.json"
  Check 'removed plugin disappears' { -not (Find 'Open Downloads') }

  Press 'DeskBar settings'
  Check 'settings open' { Windows 'DeskBar settings' }
  foreach ($page in 'Displays', 'Items', 'Appearance', 'Behavior', 'Shortcuts', 'Plugins') {
    Press $page; Start-Sleep 1
    ShotWindow "settings-$($page.ToLower())" 'DeskBar settings'
  }
  Press 'Appearance'
  foreach ($theme in 'aurora', 'frost') {
    $list = $auto::RootElement.FindAll('Descendants', [System.Windows.Automation.PropertyCondition]::new($auto::ProcessIdProperty, $app.Id)) |
      Where-Object { $_.Current.ControlType.ProgrammaticName -eq 'ControlType.ListItem' -and $_.Current.Name -eq $theme }
    if (-not $list) { $failures.Add("theme $theme"); continue }
    @($list)[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep 1
    Shot "theme-$theme"
  }
  Press 'Behavior'; Press 'Dock'; Start-Sleep 1; Shot 'shape-dock'
  Press 'Full width'; Start-Sleep 1; Shot 'shape-full' 0 0 $w 64

  # Turning the only display off must close the bar, and on again bring it back
  Press 'Displays'
  Press 'Display 1*'
  Check 'display off closes its bar' { -not (Windows 'DeskBar') }
  Press 'Display 1*'
  Check 'display on opens its bar' { Windows 'DeskBar' }
  Check 'still running' { -not $app.HasExited } 1
}
finally {
  if (Test-Path "$dataDir/deskbar.log") { Write-Host '--- log ---'; Get-Content "$dataDir/deskbar.log"; $failures.Add('errors in the log') }
  if (-not $app.HasExited) { Stop-Process -Id $app.Id }
}
if ($failures.Count) { throw "Failed: $($failures -join '; ')" }
