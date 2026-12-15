<#
.SYNOPSIS
  Spec 7: checks the Photo folder sample in the running app through Windows UI Automation.

.DESCRIPTION
  Everything lives in a scratch folder under %TEMP%: the library, the settings file, a copy of the
  files extension (loaded with --trust-extension-folder, so nothing needs approving), and a fake
  profile whose Pictures folder holds two test images. The app is started with USERPROFILE pointing
  at that fake profile, so the sample's %USERPROFILE%\Pictures is the scratch folder and never the
  user's own. The script opens the sample from the File menu, switches to Interact mode, selects a
  file in the list and checks that the image shows it. It operates the app only through UI
  Automation patterns: no keystrokes, no SendKeys. Finally it checks the test images were not changed.

  Run with Windows PowerShell:
    powershell.exe -NoProfile -File uia-check-files.ps1 -Exe <ObjectWorld.Desktop.exe> -Extension <files extension build folder> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Extension,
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
$extensions = Join-Path $Work 'extensions'
$profileDir = Join-Path $Work 'profile'
$pictures = Join-Path $profileDir 'Pictures'
New-Item -ItemType Directory -Force -Path $library, (Join-Path $extensions 'objectworld.files'), $pictures | Out-Null
Copy-Item -Path (Join-Path $Extension '*') -Destination (Join-Path $extensions 'objectworld.files') -Recurse

# Two small PNGs (1x1), written by this script.
$png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==')
[IO.File]::WriteAllBytes((Join-Path $pictures 'alpha.png'), $png)
[IO.File]::WriteAllBytes((Join-Path $pictures 'beta.png'), $png)
$before = (Get-ChildItem $pictures | Get-FileHash -Algorithm SHA256 | ForEach-Object Hash) -join ','

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

# USERPROFILE only for the app this script starts; restored right after.
$savedProfile = $env:USERPROFILE
$env:USERPROFILE = $profileDir
try {
    $argList = @('--library', "`"$library`"", '--settings', "`"$settings`"",
                 '--extensions', "`"$extensions`"", '--trust-extension-folder', "`"$extensions`"")
    $proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru
}
finally {
    $env:USERPROFILE = $savedProfile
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

function Open-Menu($item) {
    $item.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 400
}

try {
    Check ($null -ne (Find 'Controls' $null 60)) 'ribbon is ready'

    $file = Find 'File' $CT::MenuItem 10
    Check ($null -ne $file) 'File menu found'
    Open-Menu $file
    $samples = Find 'Open sample world' $CT::MenuItem 5
    Check ($null -ne $samples) 'Open sample world is offered'
    Open-Menu $samples
    $photo = Find 'Photo folder sample' $CT::MenuItem 5
    Check ($null -ne $photo) 'the Photo folder sample is offered with the files extension loaded'
    Invoke-Element $photo

    # The sample is trusted, so the folder lists itself: both test images appear in the list.
    Check ($null -ne (Find 'alpha.png' $CT::ListItem 20)) 'the list shows alpha.png from the scratch Pictures folder'
    Check ($null -ne (Find 'beta.png' $CT::ListItem 5)) 'the list shows beta.png'
    Check ($null -ne (Find 'No image file set' $CT::Text 5)) 'before selecting, the image shows its placeholder'

    # Interact mode, from the Mode menu.
    $modeMenu = Find 'Mode' $CT::MenuItem 10
    $modeMenu.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 400
    $interact = Find 'Interact mode' $CT::MenuItem 10
    $interact.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500

    $beta = Find 'beta.png' $CT::ListItem 5
    $beta.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 1500
    Check ($null -eq (Find 'No image file set' $CT::Text 3)) 'selecting a file shows it in the image (the placeholder is gone)'
    Check ($null -eq (Find 'Image not found' $CT::Text 1)) 'the image found the selected file'

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

$after = (Get-ChildItem $pictures | Get-FileHash -Algorithm SHA256 | ForEach-Object Hash) -join ','
Check ($after -eq $before) 'the test images were not changed (read-only)'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
