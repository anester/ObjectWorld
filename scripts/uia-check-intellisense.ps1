<#
.SYNOPSIS
  Spec 4 §8: checks the code editor's completion in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with a scratch library and a scratch settings file under %TEMP% (never
  the user's own). Shows the developer tools if they are hidden (View > Developer tools, through the
  menu's UIA patterns), then sets the workspace editor's text to "World." with its ValuePattern
  (the caret goes to the end), opens the completion list with its ExpandCollapsePattern (the same as
  Ctrl+Space), checks the popup's items, and closes the list again. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-intellisense.ps1 -Exe <path> -Work <folder in %TEMP%>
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

function Pattern($element, $pattern) { $element.GetCurrentPattern($pattern) }

try {
    Check ($null -ne (Find 'Controls' $null 60)) 'ribbon is ready'

    $editor = Find 'Workspace code' $CT::Edit 3
    if (-not $editor) {
        $view = Find 'View' $CT::MenuItem
        if ($view) {
            Open-Menu $view
            $dev = Find 'Developer tools' $CT::MenuItem 5
            if ($dev) { Invoke-Element $dev }
        }
        $editor = Find 'Workspace code' $CT::Edit 10
    }
    Check ($null -ne $editor) 'the workspace editor is an Edit control named "Workspace code"'

    if ($editor) {
        $value = Pattern $editor ([Windows.Automation.ValuePattern]::Pattern)
        $value.SetValue('World.')
        Start-Sleep -Milliseconds 300
        Check ($value.Current.Value -eq 'World.') 'ValuePattern sets and reads the text'

        $expand = Pattern $editor ([Windows.Automation.ExpandCollapsePattern]::Pattern)
        Check ($expand.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Collapsed) 'no list at first'
        $expand.Expand()
        # The first request builds the Roslyn workspace, so allow it some time.
        # The list is virtualized, so check members near the top of it.
        $item = Find 'FindAll' $CT::Text 30
        Check ($null -ne $item) 'Expand opens the completion list with World members (FindAll)'
        Check ($null -ne (Find 'Create' $CT::Text 3)) 'the list has Create too'
        Check ($expand.Current.ExpandCollapseState -eq [Windows.Automation.ExpandCollapseState]::Expanded) 'the editor reports the list as expanded'

        $expand.Collapse()
        Start-Sleep -Milliseconds 500
        Check ($null -eq (Find 'FindAll' $CT::Text 1)) 'Collapse closes the list'
        Check ($value.Current.Value -eq 'World.') 'the text is unchanged'
        $value.SetValue('')
    }

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
