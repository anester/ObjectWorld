<#
.SYNOPSIS
  Spec 15: checks the taskbar in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the Mini apps sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with
  `--run <that file> --trust`, a scratch library, settings file, browser folder and data folder (never the
  user's own). It opens the Counter app from the Start menu, minimizes and restores it with its taskbar
  button, and closes it through its window's ValuePattern. The app is always closed before the script ends.
  No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-taskbar.ps1 -Exe <path> -Sample <mini-apps.oworld.json> -Work <folder in %TEMP%>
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
$browser = Join-Path $Work 'browser'
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'mini-apps.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$browser`"", '--data', "`"$(Join-Path $Work 'data')`"", '--run', "`"$worldFile`"", '--trust')
$proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}

function Condition([string]$name, $type) {
    $byName = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    New-Object Windows.Automation.AndCondition($byName, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
}

# Every element of this app with this name and control type, waiting until there are at least $count.
function Find-All([string]$name, $type, [int]$count = 1, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        $found = @()
        foreach ($w in Get-Windows) { $found += @($w.FindAll($Descendants, (Condition $name $type))) }
        if ($found.Count -ge $count) { return $found }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $found
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 800
}

# Whether an element named $text appears inside $parent.
function Shows($parent, [string]$text, [int]$timeoutSec = 10) {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $text)
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        if ($parent.FindFirst($Descendants, $cond)) { return $true }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $false
}

function Dump($parent) {
    foreach ($e in $parent.FindAll($Descendants, [Windows.Automation.Condition]::TrueCondition)) {
        Write-Output "      $($e.Current.ControlType.ProgrammaticName) '$($e.Current.Name)'"
    }
}

# Window buttons on the bar are the only buttons whose help text says Active, Open or Minimized.
function Taskbar-Buttons {
    $all = @()
    foreach ($w in Get-Windows) { $all += @($w.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)))) }
    return @($all | Where-Object { $_.Current.HelpText -in @('Active', 'Open', 'Minimized') })
}

try {
    $start = @(Find-All 'Start' $CT::Button 1 60)
    Check ($start.Count -eq 1) 'the Mini apps sample shows a Start button on its taskbar'
    if ($start.Count -eq 1) {
        Invoke-Element $start[0]
        $item = @(Find-All 'Counter' $CT::MenuItem 1)
        Check ($item.Count -eq 1) 'the Start menu lists the Counter app'
        if ($item.Count -eq 1) {
            Invoke-Element $item[0]
            $win = @(Find-All 'Counter' $CT::Window 1)
            Check ($win.Count -eq 1) 'clicking it launches a Counter window'
            $buttons = @(Taskbar-Buttons | Where-Object { $_.Current.Name -eq 'Counter' })
            Check ($buttons.Count -eq 1) 'the taskbar has a Counter button'
            if ($buttons.Count -eq 1) {
                Invoke-Element $buttons[0]
                $b = @(Taskbar-Buttons | Where-Object { $_.Current.Name -eq 'Counter' })
                Check ($b.Count -eq 1 -and $b[0].Current.HelpText -eq 'Minimized') 'clicking the active window button minimizes the window'
                Invoke-Element $b[0]
                $b = @(Taskbar-Buttons | Where-Object { $_.Current.Name -eq 'Counter' })
                Check ($b.Count -eq 1 -and $b[0].Current.HelpText -ne 'Minimized') 'clicking it again restores the window'
            }
            if ($win.Count -eq 1) {
                $win[0].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('closed')
                Start-Sleep -Milliseconds 1500
                Check (@(Taskbar-Buttons | Where-Object { $_.Current.Name -eq 'Counter' }).Count -eq 0) 'closing the window removes its button'
            }
        }
    }

    $main = Get-Windows | Select-Object -First 1
    $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
