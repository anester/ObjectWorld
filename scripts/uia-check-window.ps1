<#
.SYNOPSIS
  Spec 10 §8: checks Window objects in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the Desktop sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with
  `--run <that file>`, a scratch library and a scratch settings file (never the user's own). It finds
  the Notes window (a UIA Window element whose ValuePattern is its state), minimizes it with its
  title-bar button, checks the desktop icon appears, restores it by invoking the icon, maximizes it
  through ValuePattern, restores it, and checks the Clock window starts minimized as an icon. The app
  is always closed before the script ends. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-window.ps1 -Exe <path> -Sample <desktop.oworld.json> -Work <folder in %TEMP%>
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
$worldFile = Join-Path $Work 'desktop.oworld.json'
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

function Value($element) { $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }

function Child($parent, [string]$name) {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    $parent.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
}

try {
    $notes = Find 'Notes' $CT::Window 60
    Check ($null -ne $notes) 'the app starts in run mode with the Notes window'
    if ($notes) {
        Check ((Value $notes) -eq 'normal') 'Notes reports its state normal'
        $minimize = Child $notes 'Minimize'
        Check ($null -ne $minimize) 'Notes has a Minimize button'
        if ($minimize) { Invoke-Element $minimize }
        Check ((Value $notes) -eq 'minimized') 'the Minimize button minimizes Notes'
        $icon = Find 'Notes' $CT::Button 10
        Check ($null -ne $icon) 'minimized Notes shows a desktop icon'
        if ($icon) { Invoke-Element $icon }
        Check ((Value $notes) -eq 'normal') 'invoking the icon restores Notes'

        $notes.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('maximized')
        Start-Sleep -Milliseconds 600
        Check ((Value $notes) -eq 'maximized') 'ValuePattern maximizes Notes'
        $notes.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('normal')
        Start-Sleep -Milliseconds 600
        Check ((Value $notes) -eq 'normal') 'ValuePattern restores Notes'
    }
    $clock = Find 'Clock' $CT::Window 10
    Check ($clock -and (Value $clock) -eq 'minimized') 'the Clock window starts minimized'
    Check ($null -ne (Find 'Clock' $CT::Button 10)) 'the Clock desktop icon is shown'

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
