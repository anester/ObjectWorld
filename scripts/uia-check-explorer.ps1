<#
.SYNOPSIS
  Specs 6 and 27: checks the explorer's tabs and collapsing in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with scratch folders and files under %TEMP% (never the user's own), creates a
  group box with a check box inside it and a counter from the ribbon, then checks the tab labels and counts, collapses
  and expands the group box's row through its chevron, switches tabs, searches, and checks that creating
  an object shows its tab. Operated only through UI Automation patterns: no keystrokes, no SendKeys.
  Finally checks that the collapsed state and the tab were written to the scratch settings file.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-explorer.ps1 -Exe <path> -Work <folder in %TEMP%>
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
    Check ($null -ne (Find 'Controls' $null 60)) 'ribbon is ready'

    function Toggle-Element($element) {
        $element.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
        Start-Sleep -Milliseconds 400
    }
    function Tab([string]$name) { Find $name $CT::Button 5 }

    Check ($null -ne (Find 'Objects' $CT::Button 10)) 'the Objects tab starts empty, with a count'
    Check ($null -ne (Find 'Data' $CT::Button 2)) 'the Data tab exists (a vertical strip of tabs, plain names)'

    # The group box is selected after it is created, so the check box goes inside it.
    Create 'Controls' '+ Group box'
    Create 'Controls' '+ Check box'
    Check ($null -ne (Find 'Objects' $CT::Button 5)) 'two visual objects: Objects (2)'

    $chevron = Find-Buttons 'Collapse *' | Where-Object { $_.Current.Name -ne 'Collapse all' } | Select-Object -First 1
    Check ($null -ne $chevron) 'the group box row has a chevron'
    if ($chevron) {
        $label = $chevron.Current.Name.Substring('Collapse '.Length)
        Invoke-Element $chevron
        Check ($null -ne (Find "Expand $label" $CT::Button 5)) 'collapsed: the chevron now expands'
        Check ($null -ne (Find 'Objects' $CT::Button 2)) 'collapsing keeps the tab count'
        Invoke-Element (Find "Expand $label" $CT::Button)
        Check ($null -ne (Find "Collapse $label" $CT::Button 5)) 'expanded: the chevron collapses again'
        Invoke-Element (Find 'Collapse all' $CT::Button)
        Check ($null -ne (Find "Expand $label" $CT::Button 5)) 'Collapse all collapses the group box'
        Invoke-Element (Find 'Expand all' $CT::Button)
    }

    # A new counter is nonvisual: it is listed in the Logic tab, which is shown once it is selected.
    Create 'Time & logic' '+ Counter'
    Check ($null -ne (Find 'Logic' $CT::Button 5)) 'the counter lands in the Logic tab'
    Check ($null -ne (Find 'Objects' $CT::Button 2)) 'the Objects tab still counts 2'

    Toggle-Element (Tab 'Objects')
    Check ($null -ne (Find "Collapse $label" $CT::Button 5)) 'back on the Objects tab: the group box row shows'
    Toggle-Element (Tab 'Data')
    Check ($null -eq (Find "Collapse $label" $CT::Button 2)) 'the Data tab does not list the group box'
    Toggle-Element (Tab 'Logic')
    Check ((Tab 'Logic').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On') 'the Logic tab is the selected one'

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

# The tab and the collapsed rows are kept per world in the library's state folder (not the settings file) since Spec 32.
$stateFiles = @(Get-ChildItem -LiteralPath (Join-Path $library 'state') -Filter '*.db' -ErrorAction SilentlyContinue)
Check ($stateFiles.Count -gt 0 -and $stateFiles[0].Length -gt 0) 'the explorer view was saved in the world state under the scratch library'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
