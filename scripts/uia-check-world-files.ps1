<#
.SYNOPSIS
  Spec 41: checks the world's files in the running app through Windows UI Automation.

.DESCRIPTION
  Starts ObjectWorld.Desktop with scratch folders and files under %TEMP% (never the user's own). In the Files pane it makes a folder
  and a text file, writes in the file, renames it, deletes it, restores it from the recycle bin, then closes the app, starts it again
  and looks for the same file with the same text. Operated only through UI Automation patterns: no keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-world-files.ps1 -Exe <path> -Work <folder in %TEMP%>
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
    if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what"; $failures.Add($what) }
}

function Start-App {
    $script:proc = Start-Process -FilePath $Exe -ArgumentList @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--data', "`"$data`"", '--browser-data', "`"$browser`"", '--secrets', "`"$secrets`"") -PassThru
}

function Stop-App {
    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    Check ($proc.WaitForExit(30000)) 'the app exits after closing its window'
}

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

function Need([string]$name, $type, [string]$what) {
    $found = Find $name $type 10
    Check ($null -ne $found) $what
    if (-not $found) { throw "Can't go on without: $what" }
    return $found
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
}

function Select-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 500
}

function Value-Of($element) { $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }

# A command of the button that offers what a right-click does.
function Do-Action([string]$label) {
    Invoke-Element (Need 'Actions for the selected files' $CT::Button "the Files pane has its actions button ($label)")
    Invoke-Element (Need $label $CT::MenuItem "the actions have $label")
}

function New-Named([string]$kind, [string]$name) {
    Invoke-Element (Need 'New' $CT::Button "the Files pane has New ($kind)")
    Invoke-Element (Need $kind $CT::MenuItem "New has $kind")
    Give-Name $name
}

# The Rename prompt: its box is labelled by the prompt, so it is found as the only text box of that window.
function Give-Name([string]$name) {
    $prompt = $null
    foreach ($i in 1..40) {
        $prompt = Find 'Rename' $CT::Window 1
        if ($prompt) { break }
    }
    if (-not $prompt) { throw 'The name prompt did not open.' }
    $box = $prompt.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))
    (Value-Of $box).SetValue($name)
    $ok = $prompt.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($AE::NameProperty, 'OK')))
    Invoke-Element $ok
}

function Open-FilesPane { Select-Element (Need 'Files' $CT::TabItem 'the left dock has a Files tab') }

function Close-FileWindow([string]$name) {
    $window = Need $name $CT::Window "the window of $name is open"
    $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Milliseconds 500
}

$text = 'Written through UI Automation'
$proc = $null
try {
    Start-App
    Check ($null -ne (Find 'Controls' $null 60)) 'the app is ready'
    Open-FilesPane

    New-Named 'Folder' 'Papers'
    Select-Element (Need 'Papers, Folder' $CT::ListItem 'the new folder is in the list')
    Do-Action 'Open'
    New-Named 'Text' 'first.txt'
    Select-Element (Need 'first.txt, Text' $CT::ListItem 'the new file is in the folder')
    Do-Action 'Open'
    $editor = Need 'File text' $null 'the file opens in an editor'
    (Value-Of $editor).SetValue($text)
    Start-Sleep -Milliseconds 1500
    Close-FileWindow 'first.txt'

    Do-Action "Rename$([char]0x2026)"
    Give-Name 'second.txt'
    Select-Element (Need 'second.txt, Text' $CT::ListItem 'the file has its new name')
    Do-Action 'Delete'
    Check ($null -eq (Find 'second.txt, Text' $CT::ListItem 1)) 'a deleted file leaves the folder'
    Invoke-Element (Need 'Recycle bin' $CT::Button 'there is a recycle bin')
    Select-Element (Need 'second.txt, Text' $CT::ListItem 'the deleted file is in the recycle bin')
    Do-Action 'Restore'
    Invoke-Element (Need 'Recycle bin' $CT::Button 'back to the files')
    Check ($null -ne (Find 'second.txt, Text' $CT::ListItem 10)) 'the restored file is in its folder again'
    Stop-App

    # The same library again: the world opens as it was left.
    Start-App
    Check ($null -ne (Find 'Controls' $null 60)) 'the app starts again'
    Open-FilesPane
    if (-not (Find 'second.txt, Text' $CT::ListItem 3)) {
        Select-Element (Need 'Papers, Folder' $CT::ListItem 'the folder is there after a restart')
        Do-Action 'Open'
    }
    Select-Element (Need 'second.txt, Text' $CT::ListItem 'the file is there after a restart')
    Do-Action 'Open'
    $editor = Need 'File text' $null 'the file opens again'
    Check ((Value-Of $editor).Current.Value -eq $text) 'its text is what was written'
    Close-FileWindow 'second.txt'
    Stop-App
}
catch { Check $false $_.Exception.Message }
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

$stored = @(Get-ChildItem -LiteralPath (Join-Path $library 'Files') -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^[0-9a-f]{64}$' })
Check ($stored.Count -gt 0) 'the contents are in the scratch library, under their hashes'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
