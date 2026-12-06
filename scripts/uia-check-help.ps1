<#
.SYNOPSIS
  Spec 5: checks the help pane in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with a scratch library and a scratch settings file under %TEMP% (never
  the user's own), opens Help > Help topics through the menu's UIA patterns (the same command as F1),
  searches by setting the search box's value, opens a hit, follows a help link inside the topic and
  goes Back. The app is operated only through UI Automation patterns: no keystrokes, no SendKeys.
  Finally it checks that the open help pane was written to the scratch settings file.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-help.ps1 -Exe <path> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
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

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$proc = Start-Process -FilePath $Exe -ArgumentList @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"") -PassThru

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
    Start-Sleep -Milliseconds 400
}

function Open-Menu($item) {
    $pattern = $null
    if ($item.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$pattern)) { $pattern.Expand() }
    else { Invoke-Element $item }
    Start-Sleep -Milliseconds 400
}

try {
    Check ($null -ne (Find 'Controls' $null 60)) 'ribbon is ready'
    Check ($null -eq (Find 'Search help' $CT::Edit 1)) 'the help pane is hidden at first'

    $helpMenu = Find 'Help' $CT::MenuItem
    Check ($null -ne $helpMenu) 'the Help menu is there'
    if ($helpMenu) {
        Open-Menu $helpMenu
        $topics = Find 'Help topics' $CT::MenuItem 5
        Check ($null -ne $topics) 'Help > Help topics is there'
        if ($topics) { Invoke-Element $topics }
    }

    $search = Find 'Search help' $CT::Edit 10
    Check ($null -ne $search) 'the help pane opened with its search box'
    Check ($null -ne (Find 'Welcome to ObjectWorld' $CT::Text 5)) 'it shows the welcome topic'

    if ($search) {
        $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('keyboard shortcuts')
        Start-Sleep -Milliseconds 600
        $results = Find 'Search results' $CT::List 5
        Check ($null -ne $results) 'search shows a results list'
        if ($results) {
            $first = $results.FindFirst([Windows.Automation.TreeScope]::Descendants,
                (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ListItem)))
            Check ($null -ne $first) 'there is at least one hit'
            if ($first) {
                $first.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Start-Sleep -Milliseconds 500
                Check ($null -ne (Find 'Keyboard shortcuts' $CT::Text 5)) 'opening the first hit shows Keyboard shortcuts'
            }
        }

        # A help: link inside a topic.
        $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('first behavior')
        Start-Sleep -Milliseconds 600
        $results = Find 'Search results' $CT::List 5
        $hit = if ($results) { $results.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ListItem))) }
        if ($hit) {
            $hit.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Milliseconds 500
        }
        Check ($null -ne (Find 'Your first behavior' $CT::Text 5)) 'searching "first behavior" opens that topic'
        $link = Find 'Scripting' $CT::Hyperlink 5
        if (-not $link) { $link = Find 'Scripting' $CT::Button 2 }
        Check ($null -ne $link) 'the topic has a Scripting link'
        if ($link) {
            Invoke-Element $link
            # The hit list still names the topic, so look at the topic's own links instead.
            function Has-Link([string]$name, [int]$timeoutSec) { $null -ne (Find $name $CT::Hyperlink $timeoutSec) -or $null -ne (Find $name $CT::Button 1) }
            Check (-not (Has-Link 'Scripting' 1)) 'the link navigated away (no Scripting link any more)'
            Check (Has-Link 'Globals' 3) 'the Scripting topic is shown (it links to Globals)'
            Invoke-Element (Find 'Back' $CT::Button)
            Check ((Has-Link 'Scripting' 3) -and -not (Has-Link 'Globals' 1)) 'Back returns to the previous topic'
        }
    }

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

$json = if (Test-Path -LiteralPath $settings) { Get-Content -Raw -LiteralPath $settings } else { '' }
Check ($json -match '"helpCollapsed"\s*:\s*false') 'the open help pane was saved in the scratch settings file'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
