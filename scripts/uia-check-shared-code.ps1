<#
.SYNOPSIS
  Spec 13: checks shared code in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the Shared code sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with
  a scratch library, settings file and browser folder (never the user's own), opening the world in
  design mode (untrusted). It selects the Money file under the explorer's Shared code heading, checks
  the Shared code tab shows its text, edits the text through the editor's ValuePattern, invokes Apply
  and reads the status. The app is always closed before the script ends. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-shared-code.ps1 -Exe <path> -Sample <shared-code.oworld.json> -Work <folder in %TEMP%>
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
$worldFile = Join-Path $Work 'shared-code.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$browser`"", "`"$worldFile`"")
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
    $money = @(Find-All 'Money' $CT::ListItem 1 60)
    if ($money.Count -eq 0) { $money = @(Find-All 'Money' $CT::Text 1 5) }
    Check ($money.Count -ge 1) 'the explorer lists the Money code file under Shared code'
    Check (@(Find-All 'Shared code' $CT::Text 1 5).Count -ge 1) 'the explorer has a Shared code heading'
    if ($money.Count -ge 1) {
        $item = $money[0]
        while ($item -and -not $item.GetSupportedPatterns().Contains([Windows.Automation.SelectionItemPattern]::Pattern)) {
            $item = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item)
        }
        Check ($null -ne $item) 'the Money row can be selected'
        if ($item) { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
        Start-Sleep -Milliseconds 1500

        $editor = @(Find-All 'Shared code editor' $CT::Edit 1 10)
        if ($editor.Count -eq 0) { $editor = @(Find-All 'Shared code editor' $CT::Document 1 5) }
        Check ($editor.Count -ge 1) 'selecting the file shows the Shared code editor'
        if ($editor.Count -ge 1) {
            $value = $editor[0].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern)
            Check ($value.Current.Value -like '*public static class Money*') 'the editor holds the file'
            $apply = @(Find-All 'Apply shared code' $CT::Button 1 5)[0]
            Check (-not $apply.Current.IsEnabled) 'Apply is disabled until the text changes'
            $value.SetValue($value.Current.Value + "`n// edited`n")
            Start-Sleep -Milliseconds 800
            Check ($apply.Current.IsEnabled) 'editing enables Apply'
            Invoke-Element $apply
            $status = @(Find-All 'Shared code status' $CT::Edit 1 5)
            Check ($status.Count -ge 1 -and $status[0].GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -like 'Applied*') 'Apply reports the result'
            Check (-not $apply.Current.IsEnabled) 'Apply is disabled again after applying'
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
