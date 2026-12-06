<#
.SYNOPSIS
  Spec 6: checks the collapsible explorer in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with a scratch library and a scratch settings file under %TEMP% (never
  the user's own), creates a group box with a check box inside it from the ribbon, then collapses
  and expands the group box's row and the Screen heading through their chevron buttons and checks
  the rows that are shown. The app is operated only through UI Automation patterns: no keystrokes,
  no SendKeys. Finally it checks that the collapsed state was written to the scratch settings file.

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

    # The group box is selected after it is created, so the check box goes inside it.
    Create 'Controls' '+ Group box'
    Create 'Controls' '+ Check box'

    $chevron = Find-Buttons 'Collapse *' | Where-Object { $_.Current.Name -notin 'Collapse all', 'Collapse Screen' } | Select-Object -First 1
    Check ($null -ne $chevron) 'the group box row has a chevron'
    if ($chevron) {
        $label = $chevron.Current.Name.Substring('Collapse '.Length)
        Write-Output "      group box row: '$label'"

        Invoke-Element $chevron
        Check ($null -ne (Find "$label (1)" $CT::Text 5)) 'collapsed: the row shows its count, (1)'
        Check ($null -ne (Find "Expand $label" $CT::Button 5)) 'collapsed: the chevron now expands'

        Invoke-Element (Find "Expand $label" $CT::Button)
        Check ($null -eq (Find "$label (1)" $CT::Text 2)) 'expanded: no count'
        Check ($null -ne (Find "Collapse $label" $CT::Button 5)) 'expanded: the chevron collapses again'

        Invoke-Element (Find 'Collapse Screen' $CT::Button)
        Check ($null -ne (Find 'Screen (2)' $CT::Text 5)) 'the Screen heading collapses to Screen (2)'
        Check ($null -eq (Find "Collapse $label" $CT::Button 2)) 'the rows under Screen are hidden'

        Invoke-Element (Find 'Expand all' $CT::Button)
        Check ($null -ne (Find "Collapse $label" $CT::Button 5)) 'Expand all shows the rows again'

        Invoke-Element (Find 'Collapse all' $CT::Button)
        Check ($null -ne (Find 'Screen (2)' $CT::Text 5)) 'Collapse all collapses the heading'
    }

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

$json = if (Test-Path -LiteralPath $settings) { Get-Content -Raw -LiteralPath $settings } else { '' }
Check ($json -match '"explorerCollapsed"' -and $json -match '#Screen') 'the collapsed rows were saved in the scratch settings file'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
