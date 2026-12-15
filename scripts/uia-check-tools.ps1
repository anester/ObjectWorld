<#
.SYNOPSIS
  Spec 28: checks the Tools panel, the swap with the explorer, the ribbon and the menus in the running app
  through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with scratch folders and files under %TEMP% (never the user's own). Switches the left
  dock to the Tools tab, filters the tree, checks the default ribbon's dropdowns, opens the Mode and Tools menus,
  and checks the choice of tab was saved. Drag and drop can't be driven through UI Automation and is not checked here.
  Operated only through UI Automation patterns: no keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-tools.ps1 -Exe <path> -Work <folder in %TEMP%>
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
$data = Join-Path $Work 'data'
$browser = Join-Path $Work 'browser'
$secrets = Join-Path $Work 'secrets.json'
New-Item -ItemType Directory -Force -Path $library | Out-Null

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$proc = Start-Process -FilePath $Exe -ArgumentList @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--data', "`"$data`"", '--browser-data', "`"$browser`"", '--secrets', "`"$secrets`"") -PassThru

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

# All buttons whose name matches a wildcard pattern, e.g. 'Collapse *'.
function Find-Buttons([string]$like) {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Button)
    foreach ($w in Get-Windows) {
        foreach ($b in $w.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)) {
            if ($b.Current.Name -like $like) { $b }
        }
    }
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}

function Create([string]$group, [string]$label) {
    $button = Find $group
    if (-not $button) { Check $false "ribbon group '$group' found"; return }
    Invoke-Element $button
    $item = Find $label $CT::MenuItem
    if (-not $item) { Check $false "menu item '$label' found"; return }
    Invoke-Element $item
}

try {
    Check ($null -ne (Find 'Controls' $null 60)) 'ribbon is ready: the default ribbon has a Controls dropdown'
    foreach ($name in 'Time & logic', 'Data views', 'Queries') {
        Check ($null -ne (Find $name $CT::Button 3)) "default ribbon: the $name dropdown"
    }
    Check ($null -eq (Find 'Arrange' $CT::Button 1)) 'the Arrange group is no longer on the ribbon'

    # Swap to the Tools tab.
    $tools = Find 'Tools' $CT::TabItem 10
    Check ($null -ne $tools) 'the left dock has a Tools tab'
    $tools.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600
    Check ($null -ne (Find 'Search tools' $CT::Edit 5)) 'the Tools panel shows its search box'
    Check ($null -eq (Find 'Objects (0)' $CT::Button 1)) 'the explorer is hidden while Tools is shown'
    Check ($null -ne (Find 'Controls' $CT::TreeItem 5)) 'the tree has a Controls category'
    Check ($null -ne (Find 'Label' $CT::TreeItem 5)) 'the Controls category lists Label'

    # Search keeps the matching tools.
    $search = Find 'Search tools' $CT::Edit 5
    $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('counter')
    Start-Sleep -Milliseconds 600
    Check ($null -ne (Find 'Counter' $CT::TreeItem 5)) 'search "counter" finds Counter'
    Check ($null -eq (Find 'Label' $CT::TreeItem 1)) 'search "counter" hides Label'
    $search.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('')
    Start-Sleep -Milliseconds 600

    # Back to the explorer.
    (Find 'Explorer' $CT::TabItem 5).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600
    Check ($null -ne (Find 'Objects (0)' $CT::Button 5)) 'the Explorer tab shows the explorer again'

    # The menus that took over from the ribbon groups.
    $mode = Find 'Mode' $CT::MenuItem 10
    Check ($null -ne $mode) 'there is a Mode menu'
    $mode.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    Check ($null -ne (Find 'Safe mode' $CT::MenuItem 5)) 'Mode menu: Safe mode'
    Check ($null -ne (Find 'Trust this world' $CT::MenuItem 5)) 'Mode menu: Trust this world'
    $mode.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    Start-Sleep -Milliseconds 300

    $toolsMenu = Find 'Tools' $CT::MenuItem 10
    $toolsMenu.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    Check ($null -ne (Find 'Bring to front' $CT::MenuItem 5)) 'Tools menu: Bring to front'
    Check ($null -ne (Find 'Snap to grid' $CT::MenuItem 5)) 'Tools menu: Snap to grid'
    $toolsMenu.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    Start-Sleep -Milliseconds 300

    # The ribbon still creates objects from its dropdowns.
    Create 'Controls' '+ Label'
    Check ($null -ne (Find 'Objects (1)' $CT::Button 5)) 'creating Label from the ribbon: Objects (1)'

    # Leave the Tools tab chosen, to check it is remembered.
    (Find 'Tools' $CT::TabItem 5).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

$json = if (Test-Path -LiteralPath $settings) { Get-Content -Raw -LiteralPath $settings } else { '' }
Check ($json -match '"leftTools": true') 'the Tools tab choice was saved in the scratch settings file'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
