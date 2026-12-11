<#
.SYNOPSIS
  Spec 14: checks the Bus pane in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the Message bus sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with a
  scratch library, settings file, browser folder and data folder (never the user's own). It opens
  Developer tools from the View menu, selects the Bus tab and the orders queue, and checks the queue list,
  the publisher found in code and the buttons. The app is always closed before the script ends. No
  keystrokes, no SendKeys; everything goes through InvokePattern, SelectionItemPattern and ExpandCollapsePattern.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-bus.ps1 -Exe <path> -Sample <message-bus.oworld.json> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$library = Join-Path $Work 'library'
$settings = Join-Path $Work 'settings.json'
$browser = Join-Path $Work 'browser'
$data = Join-Path $Work 'data'
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'message-bus.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$browser`"", '--data', "`"$data`"", "`"$worldFile`"")
$proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}
function Condition([string]$name, $type) {
    $byName = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    New-Object Windows.Automation.AndCondition($byName, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
}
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
# Elements whose name starts with a prefix.
function Find-Prefix([string]$prefix, $type, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        $found = @()
        foreach ($w in Get-Windows) {
            $found += @($w.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) | Where-Object { $_.Current.Name -like "$prefix*" })
        }
        if ($found.Count -ge 1) { return $found }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $found
}
function Select-Item($element) {
    $item = $element
    while ($item -and -not $item.GetSupportedPatterns().Contains([Windows.Automation.SelectionItemPattern]::Pattern)) {
        $item = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item)
    }
    if ($item) { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 800 }
    return $null -ne $item
}

try {
    $viewMenu = @(Find-All 'View' $CT::MenuItem 1 60)
    Check ($viewMenu.Count -ge 1) 'the View menu is there'
    if ($viewMenu.Count -ge 1) {
        $viewMenu[0].GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        Start-Sleep -Milliseconds 600
        $dev = @(Find-All 'Developer tools' $CT::MenuItem 1 5)
        Check ($dev.Count -ge 1) 'View has Developer tools'
        if ($dev.Count -ge 1) {
            $already = @(Find-All 'Bus' $CT::TabItem 1 1).Count -ge 1 -and (@(Find-All 'Bus' $CT::TabItem 1 1)[0].Current.IsOffscreen -eq $false)
            if (-not $already) { $dev[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
            else { $viewMenu[0].GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse() }
        }
    }
    Start-Sleep -Milliseconds 800
    $tab = @(Find-All 'Bus' $CT::TabItem 1 10)
    Check ($tab.Count -ge 1) 'the developer pane has a Bus tab'
    if ($tab.Count -ge 1) {
        Check (Select-Item $tab[0]) 'the Bus tab can be selected'
        $queues = @(Find-All 'Queues' $CT::List 1 10)
        Check ($queues.Count -ge 1) 'the Bus tab lists queues'
        $orders = @(Find-Prefix 'orders (standard' $CT::ListItem 10)
        Check ($orders.Count -ge 1) 'orders is listed as a standard queue'
        Check (@(Find-Prefix 'announce (message' $CT::ListItem 5).Count -ge 1) 'announce is listed as a message queue'
        Check (@(Find-Prefix 'prices (stream' $CT::ListItem 5).Count -ge 1) 'prices is listed as a stream'
        if ($orders.Count -ge 1) {
            Check (Select-Item $orders[0]) 'orders can be selected'
            $pubs = @(Find-All 'Publishers' $CT::List 1 5)
            Check ($pubs.Count -ge 1 -and @(Find-Prefix 'Place order.Click' $CT::ListItem 5).Count -ge 1) 'the publisher in code is found'
            Check (@(Find-All 'Send test message' $CT::Button 1 5).Count -ge 1) 'Send test message is there'
            Check (@(Find-All 'Purge queue' $CT::Button 1 5).Count -ge 1) 'Purge is there'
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
