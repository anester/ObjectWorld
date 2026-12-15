<#
.SYNOPSIS
  Spec 2 §5: checks the built-in controls in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with a scratch library and settings file under %TEMP% (never the user's
  own), creates every Spec 2 control from the ribbon, switches to interact mode, and operates the
  controls only through UI Automation patterns (no keystrokes, no SendKeys). It then closes the
  window, which saves the world, and checks the values in the saved file. The hyperlink is never
  clicked, because that would start the browser.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-controls.ps1 -Exe <path> -Work <folder in %TEMP%>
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

# Finds an element by name (and optionally control type) in any window of the app, popups included.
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

function Pattern($element, $pattern) { $element.GetCurrentPattern($pattern) }

function Create([string]$group, [string]$label) {
    $button = Find $group
    if (-not $button) { Check $false "ribbon group '$group' found"; return }
    (Pattern $button ([Windows.Automation.InvokePattern]::Pattern)).Invoke()
    $item = Find $label $CT::MenuItem
    if (-not $item) { Check $false "menu item '$label' found"; return }
    (Pattern $item ([Windows.Automation.InvokePattern]::Pattern)).Invoke()
    Start-Sleep -Milliseconds 400
}

try {
    $main = $null
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while (-not $main -and [DateTime]::UtcNow -lt $deadline) {
        $main = Get-Windows | Select-Object -First 1
        if (-not $main) { Start-Sleep -Milliseconds 500 }
    }
    Check ($null -ne $main) 'main window appeared'
    if (-not $main) { throw 'The app did not open a window.' }
    Check ($null -ne (Find 'Controls' $null 30)) 'ribbon is ready'

    # Containers last: a selected container would receive the controls created after it.
    foreach ($label in '+ Check box', '+ Dropdown', '+ Radio group', '+ Number box', '+ Slider', '+ Date picker',
                       '+ Progress bar', '+ Hyperlink', '+ Image', '+ Text box') {
        Create 'Controls' $label
    }
    Create 'Data views' '+ Stat tile'
    Create 'Data views' '+ List'
    Create 'Controls' '+ Group box'
    Create 'Controls' '+ Tabs'

    # Every control is on the canvas with its automation name.
    $expected = @(
        @('Check box', $CT::CheckBox), @('dropdown', $CT::ComboBox), @('Option 1', $CT::RadioButton),
        @('slider', $CT::Slider), @('datepicker', $null), @('progressbar', $CT::ProgressBar),
        @('Link', $CT::Button), @('image', $CT::Image), @('textbox', $CT::Edit), @('numberbox', $null),
        @('Total', $CT::Text), @('list', $CT::List), @('Group', $null), @('Page 2', $CT::ListItem)
    )
    foreach ($e in $expected) {
        Check ($null -ne (Find $e[0] $e[1] 5)) "control '$($e[0])' is exposed to UI Automation"
    }

    # Interact mode, from the Mode menu.
    $modeMenu = Find 'Mode' $CT::MenuItem 10
    $modeMenu.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    $interact = Find 'Interact mode' $CT::MenuItem 10
    $interact.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500

    $check = Find 'Check box' $CT::CheckBox
    (Pattern $check ([Windows.Automation.TogglePattern]::Pattern)).Toggle()
    Check ((Pattern $check ([Windows.Automation.TogglePattern]::Pattern)).Current.ToggleState -eq 'On') 'check box toggles'

    $slider = Find 'slider' $CT::Slider
    (Pattern $slider ([Windows.Automation.RangeValuePattern]::Pattern)).SetValue(40)
    Check ((Pattern $slider ([Windows.Automation.RangeValuePattern]::Pattern)).Current.Value -eq 40) 'slider takes a value'

    # The radio group before the dropdown, whose popup would also list "Option ..." items.
    $radio = Find 'Option 3' $CT::RadioButton
    if ($radio) { (Pattern $radio ([Windows.Automation.SelectionItemPattern]::Pattern)).Select() }
    Check ($null -ne $radio) 'radio group options are exposed'

    $combo = Find 'dropdown' $CT::ComboBox
    (Pattern $combo ([Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand()
    $option = Find 'Option 2' $CT::ListItem
    if ($option) { (Pattern $option ([Windows.Automation.SelectionItemPattern]::Pattern)).Select() }
    Check ($null -ne $option) 'dropdown opens and lists its items'
    Start-Sleep -Milliseconds 300
    try { (Pattern $combo ([Windows.Automation.ExpandCollapsePattern]::Pattern)).Collapse() } catch { }

    $text = Find 'textbox' $CT::Edit
    $text.SetFocus()
    (Pattern $text ([Windows.Automation.ValuePattern]::Pattern)).SetValue('Ada')
    $check.SetFocus() # leaving the box commits it

    $page = Find 'Page 2' $CT::ListItem
    if ($page) { (Pattern $page ([Windows.Automation.SelectionItemPattern]::Pattern)).Select() }
    Check ($null -ne $page) 'tab headers are exposed'
    Start-Sleep -Milliseconds 500

    # Closing saves the world (the library autosaves and saves on leaving).
    (Pattern $main ([Windows.Automation.WindowPattern]::Pattern)).Close()
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

# The saved world holds what the user did.
$file = Get-ChildItem -Path (Join-Path $library 'Worlds') -Filter '*.oworld.json' -ErrorAction SilentlyContinue | Select-Object -First 1
Check ($null -ne $file) 'the world was saved in the scratch library'
if ($file) {
    $world = Get-Content -Raw -Path $file.FullName | ConvertFrom-Json
    function Prop([string]$type, [string]$key) { (($world.objects | Where-Object { $_.type -eq $type } | Select-Object -First 1).properties.$key).value }
    Check ((Prop 'checkbox' 'checked') -eq $true) 'saved: check box is checked'
    Check ((Prop 'slider' 'value') -eq 40) 'saved: slider value is 40'
    Check ((Prop 'dropdown' 'selected') -eq 'Option 2') 'saved: dropdown selection'
    Check ((Prop 'radiogroup' 'selected') -eq 'Option 3') 'saved: radio group selection'
    Check ((Prop 'textbox' 'text') -eq 'Ada') 'saved: text box committed on leaving it'
    Check ((Prop 'tabs' 'selectedIndex') -eq 1) 'saved: tabs show page 2'
    Check ((Prop 'hyperlink' 'url') -eq 'https://example.com') 'saved: hyperlink untouched'
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
