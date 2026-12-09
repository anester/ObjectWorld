<#
.SYNOPSIS
  Spec 9 §8: checks docking in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the App layout sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with
  `--run <that file>`, a scratch library and a scratch settings file (never the user's own). The world
  stays untrusted, so its behaviors don't run. Through the automation bounds it checks that the status
  bar docked bottom sits at the bottom of the desktop across its width, and the navigation docked
  left at its left; then it maximizes the window (WindowPattern) and checks they followed the new
  size, and restores it. The app is always closed before the script ends. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-docking.ps1 -Exe <path> -Sample <app-layout.oworld.json> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# The scratch folder must be strictly inside %TEMP%: a mangled argument once made the app use a drive root.
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$library = Join-Path $Work 'library'
$settings = Join-Path $Work 'settings.json'
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'app-layout.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--run', "`"$worldFile`"")
$proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}

function Find([string]$name, $type = $null, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    $cond = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    if ($type) {
        $cond = New-Object Windows.Automation.AndCondition($cond, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    }
    do {
        foreach ($w in Get-Windows) {
            $found = $w.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 600
}

function Near([double]$a, [double]$b, [double]$tolerance = 16) { [Math]::Abs($a - $b) -le $tolerance }

$statusText = 'Resize the window: docked objects follow it.'

function Check-Layout([string]$when) {
    $desktop = Find 'Desktop' $null 10
    $status = Find $statusText $null 10
    $nav = Find 'Overview' $null 10
    $script:lastDesktop = $null
    if (-not ($desktop -and $status -and $nav)) { Check $false "$when`: the desktop, status bar and navigation are found"; return }
    $d = $desktop.Current.BoundingRectangle
    $s = $status.Current.BoundingRectangle
    $n = $nav.Current.BoundingRectangle
    Write-Output "      $when`: desktop $($d.Width) x $($d.Height), status at $($s.Y)..$($s.Bottom), navigation at x $($n.X)"
    Check ((Near $s.Bottom $d.Bottom) -and $s.Bottom -le $d.Bottom + 1) "$when`: the status bar is docked at the bottom of the desktop"
    Check ($s.Width -ge $d.Width * 0.8) "$when`: the status bar spans the desktop"
    Check ((Near $n.X $d.X 24)) "$when`: the navigation is docked at the left"
    $script:lastDesktop = $d
}

try {
    Check ($null -ne (Find 'Desktop' $null 60)) 'the app starts in run mode'
    Start-Sleep -Milliseconds 800
    $main = Get-Windows | Select-Object -First 1
    $window = $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern)
    $window.SetWindowVisualState([Windows.Automation.WindowVisualState]::Normal)
    Start-Sleep -Milliseconds 800
    Check-Layout 'normal'
    $before = $script:lastDesktop

    $window.SetWindowVisualState([Windows.Automation.WindowVisualState]::Maximized)
    Start-Sleep -Milliseconds 1200
    Check-Layout 'maximized'
    $after = $script:lastDesktop
    if ($before -and $after) {
        Check ($after.Width -gt $before.Width -or $after.Height -gt $before.Height) 'maximizing made the stretched desktop bigger'
    }

    $window.SetWindowVisualState([Windows.Automation.WindowVisualState]::Normal)
    Start-Sleep -Milliseconds 800
    $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
