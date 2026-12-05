<#
.SYNOPSIS
  Spec 3: checks run mode in the running app through Windows UI Automation.

.DESCRIPTION
  Copies samples\counter.oworld.json into a scratch folder under %TEMP% and starts ObjectWorld.Desktop
  with `--run <that file>`, a scratch library and a scratch settings file (never the user's own).
  It checks that the editor is hidden, that the world opens untrusted with Trust offered, that
  trusting makes the counter's behaviors run, and that closing never writes the world file. A
  second start with `--run "Counter sample" --locked` checks that Edit this world is gone. The app is
  operated only through UI Automation patterns: no keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-run-mode.ps1 -Exe <path> -Sample <counter.oworld.json> -Work <folder in %TEMP%>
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
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'counter.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

function Start-App([string[]]$extra) {
    $argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"") + $extra
    Start-Process -FilePath $Exe -ArgumentList $argList -PassThru
}

function Get-Windows($proc) {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}

function Find($proc, [string]$name, $type = $null, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    $cond = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    if ($type) {
        $cond = New-Object Windows.Automation.AndCondition($cond, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    }
    do {
        foreach ($w in Get-Windows $proc) {
            $found = $w.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}

function Invoke-Element($element) { $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }

function Close-App($proc) {
    $main = Get-Windows $proc | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}

function Hash-World {
    $file = Get-ChildItem -Path (Join-Path $library 'Worlds') -Filter '*.oworld.json' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($file) { (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash } else { $null }
}

# 1. --run <file>: imported untrusted, run mode, trust, behaviors run, nothing written.
$proc = Start-App @('--run', "`"$worldFile`"")
try {
    Check ($null -ne (Find $proc 'Untrusted: behaviors are off' $null 60)) 'opens in run mode, untrusted'
    Check ($null -eq (Find $proc 'Controls' $null 2)) 'the editor ribbon is hidden'
    Check ($null -ne (Find $proc 'Counter sample' $CT::Text 5)) 'the thin bar shows the title'
    $before = Hash-World
    Check ($null -ne $before) 'the file was imported into the scratch library'

    Invoke-Element (Find $proc 'Trust' $CT::Button)
    Check ($null -ne (Find $proc 'Trusted' $null 5)) 'Trust trusts the world'

    $increment = Find $proc 'Increment' $CT::Button
    Invoke-Element $increment
    Invoke-Element $increment
    Check ($null -ne (Find $proc '2' $CT::Text 10)) 'behaviors run: the counter shows 2'
    Close-App $proc
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}
Check ((Hash-World) -eq $before) 'run mode never wrote the world file'

# 2. --run by title, --locked: no way back to the editor.
$proc = Start-App @('--run', '"Counter sample"', '--locked')
try {
    Check ($null -ne (Find $proc 'Menu' $CT::Button 60)) 'opens a library world by title in run mode'
    Invoke-Element (Find $proc 'Menu' $CT::Button)
    Check ($null -ne (Find $proc 'Exit' $CT::MenuItem 5)) 'the menu offers Exit'
    Check ($null -eq (Find $proc 'Edit this world' $CT::MenuItem 2)) 'locked: Edit this world is hidden'
    Check ($null -eq (Find $proc 'Open…' $CT::MenuItem 1)) 'locked: Open… is hidden'
    Close-App $proc
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
}
Check ((Hash-World) -eq $before) 'still never written'

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
