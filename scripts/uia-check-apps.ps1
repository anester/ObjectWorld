<#
.SYNOPSIS
  Spec 12 §9: checks apps in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the Mini apps sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with
  `--run <that file> --trust`, a scratch library and a scratch settings file (never the user's own).
  It invokes the Counter launcher twice, clicks + three times in the first instance, checks the first
  shows 3 and the second 0, closes the first through its window's ValuePattern (Avalonia has no
  WindowPattern for controls), and checks the second still counts. The app is always closed before
  the script ends. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-apps.ps1 -Exe <path> -Sample <mini-apps.oworld.json> -Work <folder in %TEMP%>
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

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$browser`"", '--run', "`"$worldFile`"", '--trust')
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

try {
    $launcher = @(Find-All 'Counter' $CT::Button 1 60)
    Check ($launcher.Count -eq 1) 'the app starts in run mode with the Counter launcher'
    if ($launcher.Count -ge 1) {
        $launcher = $launcher[0]
        Invoke-Element $launcher
        Invoke-Element $launcher
        $instances = @(Find-All 'Counter' $CT::Window 2)
        Check ($instances.Count -eq 2) 'invoking the launcher twice opens two Counter windows'
        if ($instances.Count -eq 2) {
            $first = $instances[0]
            $second = $instances[1]
            $plus = $first.FindFirst($Descendants, (Condition '+' $CT::Button))
            Check ($null -ne $plus) 'the first instance has a + button'
            if ($plus) { 1..3 | ForEach-Object { Invoke-Element $plus } }
            else { Dump $first }
            Check (Shows $first '3') 'the first instance shows 3'
            Check (Shows $second '0') 'the second instance still shows 0'

            $first.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('closed')
            Start-Sleep -Milliseconds 1500
            $left = @(Find-All 'Counter' $CT::Window 1)
            Check ($left.Count -eq 1) 'closing the first leaves one Counter window'
            if ($left.Count -eq 1) {
                $plus = $left[0].FindFirst($Descendants, (Condition '+' $CT::Button))
                if ($plus) { Invoke-Element $plus }
                Check (Shows $left[0] '1') 'the second instance still runs'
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
